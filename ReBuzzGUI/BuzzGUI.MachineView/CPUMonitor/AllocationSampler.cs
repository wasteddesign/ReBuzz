using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace BuzzGUI.MachineView.CPUMonitor
{
    /// <summary>
    /// Finds out what the process allocates: which types, and on which threads.
    ///
    /// The runtime raises an allocation tick event roughly once per 100 KB allocated, naming the
    /// type of the object that crossed the mark and how much was allocated since the last tick.
    /// Summed per type and per thread this gives a fair picture of where the garbage comes from,
    /// at the price of a few hundred events per second. It only listens while the CPU Monitor is
    /// open.
    ///
    /// The figures are samples: a type that allocates little can be missing or overstated, the
    /// large ones are reliable.
    /// </summary>
    internal sealed class AllocationSampler : EventListener
    {
        const string RuntimeSourceName = "Microsoft-Windows-DotNETRuntime";
        const EventKeywords GCKeyword = (EventKeywords)0x1;
        const int AllocationTickEventId = 10;

        // Field initializers run before the EventListener constructor, which can already call
        // OnEventSourceCreated, so these are safe to use there.
        readonly object gate = new object();
        readonly Dictionary<(string Type, long Thread), long> bytesByTypeAndThread = new Dictionary<(string, long), long>();
        EventSource runtimeSource;
        bool listening;
        long samples;
        long startTimestamp = Stopwatch.GetTimestamp();

        public void Start()
        {
            lock (gate)
            {
                listening = true;
                if (runtimeSource != null)
                    EnableEvents(runtimeSource, EventLevel.Verbose, GCKeyword);
            }
        }

        public void Stop()
        {
            lock (gate)
            {
                listening = false;
                if (runtimeSource != null)
                    DisableEvents(runtimeSource);
            }
        }

        public void Reset()
        {
            lock (gate)
            {
                bytesByTypeAndThread.Clear();
                samples = 0;
                startTimestamp = Stopwatch.GetTimestamp();
            }
        }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name != RuntimeSourceName)
                return;

            lock (gate)
            {
                runtimeSource = eventSource;
                if (listening)
                    EnableEvents(runtimeSource, EventLevel.Verbose, GCKeyword);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.EventId != AllocationTickEventId || e.Payload == null)
                return;

            long amount = 0;
            string type = null;
            var names = e.PayloadNames;
            for (int i = 0; i < e.Payload.Count; i++)
            {
                string name = names != null && i < names.Count ? names[i] : null;
                object value = e.Payload[i];
                if (name == "AllocationAmount64" && value != null)
                    amount = Convert.ToInt64(value);
                else if (name == "AllocationAmount" && amount == 0 && value != null)
                    amount = Convert.ToInt64(value);
                else if (name == "TypeName")
                    type = value as string;
            }

            if (amount <= 0)
                return;
            if (string.IsNullOrEmpty(type))
                type = "(unknown type)";

            lock (gate)
            {
                var key = (type, e.OSThreadId);
                bytesByTypeAndThread.TryGetValue(key, out long sum);
                bytesByTypeAndThread[key] = sum + amount;
                samples++;
            }
        }

        /// <summary>Appends the tables to a text report.</summary>
        public void AppendReport(StringBuilder sb, long uiThreadId, int maxTypes = 30, int maxThreads = 16)
        {
            KeyValuePair<(string Type, long Thread), long>[] snapshot;
            long sampleCount;
            double seconds;
            lock (gate)
            {
                snapshot = bytesByTypeAndThread.ToArray();
                sampleCount = samples;
                seconds = (Stopwatch.GetTimestamp() - startTimestamp) / (double)Stopwatch.Frequency;
            }

            sb.AppendLine();
            if (sampleCount == 0 || seconds <= 0)
            {
                sb.AppendLine("Allocation by type: no samples yet");
                return;
            }

            double total = snapshot.Sum(p => (double)p.Value);
            double toMBs = 1.0 / (1024.0 * 1024.0) / seconds;
            var threadNames = new Dictionary<long, string>();
            string ThreadLabel(long id)
            {
                if (!threadNames.TryGetValue(id, out string label))
                {
                    string name = id == uiThreadId ? "GUI thread" : ThreadDescription(id);
                    label = string.IsNullOrEmpty(name) ? "thread " + id : name + " (" + id + ")";
                    threadNames[id] = label;
                }
                return label;
            }

            sb.AppendLine(string.Format("Allocation by type, sampled: {0} samples in {1:F0} s, {2:F1} MB/s seen", sampleCount, seconds, total * toMBs));
            sb.AppendLine(string.Format("{0,8} {1,6}  {2,-72} {3}", "MB/s", "%", "Type", "Mostly on"));
            var byType = snapshot.GroupBy(p => p.Key.Type)
                .Select(g => new { Type = g.Key, Bytes = g.Sum(p => (double)p.Value), Top = g.OrderByDescending(p => p.Value).First() })
                .OrderByDescending(t => t.Bytes).Take(maxTypes);
            foreach (var t in byType)
            {
                sb.AppendLine(string.Format("{0,8:F2} {1,5:F1}%  {2,-72} {3} {4:F0}%",
                    t.Bytes * toMBs, 100.0 * t.Bytes / total, Shorten(t.Type, 72), ThreadLabel(t.Top.Key.Thread), 100.0 * t.Top.Value / t.Bytes));
            }

            sb.AppendLine();
            sb.AppendLine("Allocation by thread, sampled");
            sb.AppendLine(string.Format("{0,8} {1,6}  {2,-40} {3}", "MB/s", "%", "Thread", "Mostly"));
            var byThread = snapshot.GroupBy(p => p.Key.Thread)
                .Select(g => new { Thread = g.Key, Bytes = g.Sum(p => (double)p.Value), Top = g.OrderByDescending(p => p.Value).First() })
                .OrderByDescending(t => t.Bytes).Take(maxThreads);
            foreach (var t in byThread)
            {
                sb.AppendLine(string.Format("{0,8:F2} {1,5:F1}%  {2,-40} {3} {4:F0}%",
                    t.Bytes * toMBs, 100.0 * t.Bytes / total, Shorten(ThreadLabel(t.Thread), 40), Shorten(t.Top.Key.Type, 60), 100.0 * t.Top.Value / t.Bytes));
            }
        }

        static string Shorten(string s, int max)
        {
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        // The runtime passes a managed thread's Name on to Windows, so this gives names such as
        // ".NET TP Worker" or whatever the engine called its threads.
        static string ThreadDescription(long osThreadId)
        {
            if (!OperatingSystem.IsWindows())
                return null;

            try
            {
                const uint ThreadQueryLimitedInformation = 0x0800;
                IntPtr handle = OpenThread(ThreadQueryLimitedInformation, false, (uint)osThreadId);
                if (handle == IntPtr.Zero)
                    return null;
                try
                {
                    if (GetThreadDescription(handle, out IntPtr text) < 0 || text == IntPtr.Zero)
                        return null;
                    try { return Marshal.PtrToStringUni(text); }
                    finally { LocalFree(text); }
                }
                finally
                {
                    CloseHandle(handle);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static long CurrentOSThreadId()
        {
            try { return OperatingSystem.IsWindows() ? GetCurrentThreadId() : 0; }
            catch (Exception) { return 0; }
        }

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenThread(uint desiredAccess, bool inheritHandle, uint threadId);

        [DllImport("kernel32.dll")]
        static extern int GetThreadDescription(IntPtr thread, out IntPtr description);

        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr memory);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
    }
}
