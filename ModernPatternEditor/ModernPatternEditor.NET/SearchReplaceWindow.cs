using BuzzGUI.Common;
using BuzzGUI.Common.Actions;
using BuzzGUI.Common.InterfaceExtensions;
using BuzzGUI.Interfaces;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WDE.ModernPatternEditor.Actions;
using WDE.ModernPatternEditor.MPEStructures;

namespace WDE.ModernPatternEditor
{
    public enum SearchReplaceScope { Selection, Pattern, Machine }

    /// <summary>
    /// Finds the values of one parameter in a selection, a pattern or all patterns of the machine,
    /// and builds the undoable actions that replace one value with another.
    /// </summary>
    internal static class SearchReplace
    {
        internal sealed class SearchRange
        {
            public MPEPattern Pattern;
            public MPEPatternColumn Column;
            public int Start;   // inclusive, PatternEvent time
            public int End;     // exclusive

            public SearchRange(MPEPattern pattern, MPEPatternColumn column, int start, int end)
            {
                Pattern = pattern; Column = column; Start = start; End = end;
            }

            public IEnumerable<PatternEvent> Events => Column.GetEvents(Start, End);
        }

        public const int ClearValue = -1;

        static readonly int BeatDuration = PatternControl.BUZZ_TICKS_PER_BEAT * PatternEvent.TimeBase;

        static bool SameParameter(MPEPatternColumn c, MPEPatternColumn target)
        {
            if (c.Machine != target.Machine || c.GroupType != target.GroupType)
                return false;

            if (ReferenceEquals(c.Parameter, target.Parameter))
                return true;

            // Internal (MIDI) columns can have their own parameter objects per track.
            return c.Parameter != null && target.Parameter != null &&
                   c.Parameter.Name == target.Parameter.Name &&
                   c.Parameter.Type == target.Parameter.Type &&
                   c.Parameter.IndexInGroup == target.Parameter.IndexInGroup;
        }

        static bool Matches(MPEPatternColumn c, MPEPatternColumn target, bool allTracks)
        {
            return SameParameter(c, target) && (allTracks || c.ParamTrack == target.ParamTrack);
        }

        static int DigitTime(Digit d)
        {
            return d.Beat * BeatDuration + d.TimeInBeat;
        }

        // End of the last selected row, so events on finer rows of other columns are included.
        static int RowEndTime(Digit d)
        {
            if (d.IsLastRowInBeat)
                return (d.Beat + 1) * BeatDuration;
            return d.Beat * BeatDuration + d.NextRowInBeat.TimeInBeat;
        }

        internal static List<SearchRange> GetRanges(PatternEditor editor, PatternVM pvm, Selection selection,
            MPEPatternColumn target, bool allTracks, SearchReplaceScope scope)
        {
            var result = new List<SearchRange>();

            switch (scope)
            {
                case SearchReplaceScope.Selection:
                    {
                        if (!selection.Active)
                            break;

                        var mpePattern = editor.MPEPatternsDB.GetMPEPattern(pvm.Pattern);
                        var bounds = selection.Bounds;
                        int start = DigitTime(bounds.Item1);
                        int end = RowEndTime(bounds.Item2);

                        var seen = new HashSet<MPEPatternColumn>();
                        var cd = bounds.Item1;
                        for (int guard = 0; guard < 100000; guard++)
                        {
                            var pc = cd.ParameterColumn?.PatternColumn;
                            var mc = pc != null ? mpePattern.GetColumn(pc) : null;
                            if (mc != null && Matches(mc, target, allTracks) && seen.Add(mc))
                                result.Add(new SearchRange(mpePattern, mc, start, end));

                            if (cd.ColumnSet == bounds.Item2.ColumnSet && cd.Column == bounds.Item2.Column)
                                break;

                            var next = cd.RightColumn;
                            if (next.ColumnSet == cd.ColumnSet && next.Column == cd.Column)
                                break;
                            cd = next;
                        }
                    }
                    break;

                case SearchReplaceScope.Pattern:
                    AddWholePattern(result, editor.MPEPatternsDB.GetMPEPattern(pvm.Pattern), target, allTracks);
                    break;

                case SearchReplaceScope.Machine:
                    foreach (var p in pvm.Pattern.Machine.Patterns)
                        AddWholePattern(result, editor.MPEPatternsDB.GetMPEPattern(p), target, allTracks);
                    break;
            }

            return result;
        }

        static void AddWholePattern(List<SearchRange> result, MPEPattern mpePattern, MPEPatternColumn target, bool allTracks)
        {
            if (mpePattern == null)
                return;

            foreach (var mc in mpePattern.MPEPatternColumns)
                if (Matches(mc, target, allTracks))
                    result.Add(new SearchRange(mpePattern, mc, 0, int.MaxValue));
        }

        internal static SortedDictionary<int, int> CountValues(IEnumerable<SearchRange> ranges)
        {
            var counts = new SortedDictionary<int, int>();
            foreach (var r in ranges)
                foreach (var e in r.Events)
                    counts[e.Value] = counts.TryGetValue(e.Value, out int n) ? n + 1 : 1;
            return counts;
        }

        /// <summary>One action per pattern that has matches. replaceValue == ClearValue deletes the matches.</summary>
        internal static List<MPEReplaceEventsAction> BuildActions(IEnumerable<SearchRange> ranges, int findValue, int replaceValue)
        {
            var actions = new List<MPEReplaceEventsAction>();
            if (findValue == replaceValue)
                return actions;

            foreach (var group in ranges.GroupBy(r => r.Pattern))
            {
                var changes = new List<(MPEPatternColumn, PatternEvent[], PatternEvent[])>();

                foreach (var r in group)
                {
                    var oldEvents = r.Events.Where(e => e.Value == findValue).ToArray();
                    if (oldEvents.Length == 0)
                        continue;

                    var newEvents = replaceValue == ClearValue
                        ? Array.Empty<PatternEvent>()
                        : oldEvents.Select(e => new PatternEvent(e.Time, replaceValue, e.Duration)).ToArray();

                    changes.Add((r.Column, oldEvents, newEvents));
                }

                if (changes.Count > 0)
                    actions.Add(new MPEReplaceEventsAction(group.Key, changes));
            }

            return actions;
        }

        internal static string FormatValue(PatternEditor editor, IParameter p, int v)
        {
            if (v == ClearValue)
                return "(clear: delete the matches)";

            if (p.Type == ParameterType.Note)
                return BuzzNote.TryToString(v) ?? v.ToString("X2");

            string hex = p.GetHexValueString(v);

            if (p.Flags.HasFlag(ParameterFlags.Wave))
            {
                var waves = editor.Song?.Wavetable?.Waves;
                if (waves != null && v >= 1 && v <= waves.Count && waves[v - 1] != null)
                    return hex + "  " + waves[v - 1].Name;
                return hex;
            }

            string description = null;
            try { description = p.DescribeValue(v); } catch { }
            return string.IsNullOrWhiteSpace(description) || description == hex ? hex : hex + "  (" + description + ")";
        }

        internal static bool IsValidValue(IParameter p, int v)
        {
            if (v == ClearValue)
                return true;

            if (p.Type == ParameterType.Note)
                return v == BuzzNote.Off || BuzzNote.TryToString(v) != null;

            return v >= p.MinValue && v <= p.MaxValue;
        }

        internal static IEnumerable<int> CandidateValues(PatternEditor editor, IParameter p)
        {
            if (p.Type == ParameterType.Note)
            {
                for (int midi = 0; midi <= 119; midi++)
                {
                    int n = BuzzNote.FromMIDINote(midi);
                    if (n >= BuzzNote.Min && n <= BuzzNote.Max)
                        yield return n;
                }
                yield return BuzzNote.Off;
            }
            else if (p.Flags.HasFlag(ParameterFlags.Wave))
            {
                var waves = editor.Song?.Wavetable?.Waves;
                if (waves != null)
                    for (int i = 0; i < waves.Count; i++)
                        if (waves[i] != null && i + 1 >= p.MinValue && i + 1 <= p.MaxValue)
                            yield return i + 1;
            }
            else if (p.MaxValue - p.MinValue <= 1024)
            {
                for (int v = p.MinValue; v <= p.MaxValue; v++)
                    yield return v;
            }
            // Wider ranges: the value is typed in hex.
        }

        /// <summary>Reads a typed value: a note name (C-4, C#4, off) for note columns, otherwise hex.</summary>
        internal static bool TryParseValue(IParameter p, string text, out int value)
        {
            value = 0;
            text = (text ?? "").Trim();
            if (text.Length == 0)
                return false;

            if (p.Type == ParameterType.Note)
            {
                if (text.Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    value = BuzzNote.Off;
                    return true;
                }

                string s = text.ToUpperInvariant();
                if (s.Length == 2) s = s[0] + "-" + s[1];   // C4 -> C-4
                try
                {
                    value = BuzzNote.Parse(s);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                text = text.Substring(2);

            return int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }
    }

    /// <summary>Search and Replace dialog for one parameter of the Modern Pattern Editor.</summary>
    internal class SearchReplaceWindow : Window
    {
        sealed class ValueItem
        {
            public int Value { get; }
            public string Text { get; }
            public ValueItem(int value, string text) { Value = value; Text = text; }
            public override string ToString() => Text;
        }

        sealed class ScopeItem
        {
            public SearchReplaceScope Scope { get; }
            public string Text { get; }
            public ScopeItem(SearchReplaceScope scope, string text) { Scope = scope; Text = text; }
            public override string ToString() => Text;
        }

        readonly PatternEditor editor;
        readonly PatternVM pvm;
        readonly Selection selection;
        readonly MPEPatternColumn target;
        readonly IParameter parameter;

        readonly ComboBox scopeBox;
        readonly CheckBox allTracksBox;
        readonly ComboBox findBox;
        readonly ComboBox replaceBox;
        readonly TextBlock statusText;

        List<SearchReplace.SearchRange> ranges = new List<SearchReplace.SearchRange>();

        public List<MPEReplaceEventsAction> ReplaceActions { get; private set; } = new List<MPEReplaceEventsAction>();
        public int ReplacedCount { get; private set; }

        public SearchReplaceWindow(PatternEditor editor, PatternVM pvm, Selection selection, MPEPatternColumn target, int cursorValue)
        {
            this.editor = editor;
            this.pvm = pvm;
            this.selection = selection;
            this.target = target;
            this.parameter = target.Parameter;

            Style = editor.TryFindResource("ThemeWindowStyle") as Style;
            Title = "Search and Replace";
            WindowStyle = WindowStyle.ToolWindow;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.Height;
            Width = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var grid = new Grid { Margin = new Thickness(10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 7; i++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            bool isTrackParameter = target.GroupType == ParameterGroupType.Track;
            string columnText = parameter.Name + (isTrackParameter ? "  (track " + target.ParamTrack + ")" : "");
            AddRow(grid, 0, "Column", new TextBlock { Text = columnText, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Bold });

            scopeBox = new ComboBox { Margin = new Thickness(0, 3, 0, 3) };
            if (selection.Active)
                scopeBox.Items.Add(new ScopeItem(SearchReplaceScope.Selection, "Selection"));
            scopeBox.Items.Add(new ScopeItem(SearchReplaceScope.Pattern, "This pattern"));
            scopeBox.Items.Add(new ScopeItem(SearchReplaceScope.Machine, "All patterns of this machine"));
            scopeBox.SelectedIndex = 0;
            AddRow(grid, 1, "Scope", scopeBox);

            allTracksBox = new CheckBox
            {
                Content = "All tracks",
                IsChecked = isTrackParameter,
                IsEnabled = isTrackParameter,
                Margin = new Thickness(0, 3, 0, 3),
                ToolTip = "Search this parameter in every track, not only the track under the cursor"
            };
            AddRow(grid, 2, "", allTracksBox);

            findBox = new ComboBox { Margin = new Thickness(0, 3, 0, 3), MaxDropDownHeight = 400 };
            AddRow(grid, 3, "Find", findBox);

            replaceBox = new ComboBox
            {
                Margin = new Thickness(0, 3, 0, 3),
                IsEditable = true,
                IsTextSearchEnabled = true,
                MaxDropDownHeight = 400,
                ToolTip = parameter.Type == ParameterType.Note ? "Pick a note, or type one such as C-4 or off" : "Pick a value, or type it in hex"
            };
            replaceBox.Items.Add(new ValueItem(SearchReplace.ClearValue, SearchReplace.FormatValue(editor, parameter, SearchReplace.ClearValue)));
            foreach (var v in SearchReplace.CandidateValues(editor, parameter))
                replaceBox.Items.Add(new ValueItem(v, SearchReplace.FormatValue(editor, parameter, v)));
            AddRow(grid, 4, "Replace with", replaceBox);

            statusText = new TextBlock { Margin = new Thickness(0, 6, 0, 6), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(statusText, 5);
            Grid.SetColumn(statusText, 0);
            Grid.SetColumnSpan(statusText, 2);
            grid.Children.Add(statusText);

            var replaceButton = new Button { Content = "Replace", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 4, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
            var cancelButton = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
            replaceButton.Click += (s, e) => DoReplace();

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(replaceButton);
            buttons.Children.Add(cancelButton);
            Grid.SetRow(buttons, 6);
            Grid.SetColumn(buttons, 0);
            Grid.SetColumnSpan(buttons, 2);
            grid.Children.Add(buttons);

            Content = grid;

            scopeBox.SelectionChanged += (s, e) => Refresh(SelectedFindValue());
            allTracksBox.Checked += (s, e) => Refresh(SelectedFindValue());
            allTracksBox.Unchecked += (s, e) => Refresh(SelectedFindValue());

            Refresh(cursorValue);

            Loaded += (s, e) => findBox.Focus();
        }

        static void AddRow(Grid grid, int row, string label, UIElement element)
        {
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 8, 3) };
            Grid.SetRow(l, row);
            Grid.SetColumn(l, 0);
            grid.Children.Add(l);

            Grid.SetRow(element, row);
            Grid.SetColumn(element, 1);
            grid.Children.Add(element);
        }

        int? SelectedFindValue()
        {
            return (findBox.SelectedItem as ValueItem)?.Value;
        }

        void Refresh(int? preferredValue)
        {
            var scope = (scopeBox.SelectedItem as ScopeItem)?.Scope ?? SearchReplaceScope.Pattern;
            ranges = SearchReplace.GetRanges(editor, pvm, selection, target, allTracksBox.IsChecked == true, scope);
            var counts = SearchReplace.CountValues(ranges);

            findBox.Items.Clear();
            ValueItem select = null;
            foreach (var kv in counts)
            {
                var item = new ValueItem(kv.Key, SearchReplace.FormatValue(editor, parameter, kv.Key) + "    ×" + kv.Value);
                findBox.Items.Add(item);
                if (preferredValue.HasValue && kv.Key == preferredValue.Value)
                    select = item;
            }

            if (findBox.Items.Count == 0)
            {
                statusText.Text = "No values of " + parameter.Name + " in this scope.";
            }
            else
            {
                findBox.SelectedItem = select ?? findBox.Items[0];
                int columns = ranges.Count(r => r.Events.Any());
                statusText.Text = counts.Values.Sum() + " values in " + columns + (columns == 1 ? " column." : " columns.");
            }
        }

        void DoReplace()
        {
            var find = findBox.SelectedItem as ValueItem;
            if (find == null)
            {
                statusText.Text = "Nothing to find in this scope.";
                return;
            }

            int replaceValue;
            var picked = replaceBox.SelectedItem as ValueItem;
            if (picked != null && picked.Text == replaceBox.Text)
            {
                replaceValue = picked.Value;
            }
            else if (!SearchReplace.TryParseValue(parameter, replaceBox.Text, out replaceValue))
            {
                statusText.Text = parameter.Type == ParameterType.Note
                    ? "Type a note such as C-4, C#4 or off, or pick one from the list."
                    : "Type the new value in hex, or pick one from the list.";
                return;
            }

            if (!SearchReplace.IsValidValue(parameter, replaceValue))
            {
                statusText.Text = parameter.Type == ParameterType.Note
                    ? "That is not a valid note."
                    : "The value must be between " + parameter.GetHexValueString(parameter.MinValue) + " and " + parameter.GetHexValueString(parameter.MaxValue) + ".";
                return;
            }

            if (replaceValue == find.Value)
            {
                statusText.Text = "The new value is the same as the one to find.";
                return;
            }

            ReplaceActions = SearchReplace.BuildActions(ranges, find.Value, replaceValue);
            ReplacedCount = ReplaceActions.Sum(a => a.EventCount);
            DialogResult = true;
        }
    }
}
