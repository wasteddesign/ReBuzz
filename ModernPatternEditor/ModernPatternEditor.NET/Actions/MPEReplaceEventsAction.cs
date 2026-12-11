using BuzzGUI.Common.Actions;
using BuzzGUI.Interfaces;
using System.Collections.Generic;
using System.Linq;
using WDE.ModernPatternEditor.MPEStructures;

namespace WDE.ModernPatternEditor.Actions
{
    /// <summary>
    /// Swaps a set of events for another set, in one or more columns of one MPE pattern.
    /// The exact events removed and added are kept, so undo restores the original values
    /// even where the replacement value already existed in the column.
    /// </summary>
    public class MPEReplaceEventsAction : PatternAction
    {
        readonly MPEPattern mpePattern;
        readonly List<(int ColumnIndex, PatternEvent[] OldEvents, PatternEvent[] NewEvents)> changes;

        public MPEReplaceEventsAction(MPEPattern mpePattern, IEnumerable<(MPEPatternColumn Column, PatternEvent[] OldEvents, PatternEvent[] NewEvents)> columnChanges)
            : base(mpePattern.Pattern)
        {
            this.mpePattern = mpePattern;
            changes = new List<(int, PatternEvent[], PatternEvent[])>();

            foreach (var c in columnChanges)
            {
                int index = mpePattern.MPEPatternColumns.IndexOf(c.Column);
                if (index >= 0 && c.OldEvents.Length > 0)
                    changes.Add((index, c.OldEvents.ToArray(), c.NewEvents.ToArray()));
            }
        }

        public int EventCount => changes.Sum(c => c.OldEvents.Length);

        protected override void DoAction()
        {
            Apply(false);
        }

        protected override void UndoAction()
        {
            Apply(true);
        }

        void Apply(bool undo)
        {
            foreach (var c in changes)
            {
                var mpeColumn = mpePattern.MPEPatternColumns[c.ColumnIndex];
                var remove = undo ? c.NewEvents : c.OldEvents;
                var add = undo ? c.OldEvents : c.NewEvents;

                // SetEvents may rewrite note values in the array it is given, so pass copies.
                mpeColumn.SetEvents(remove.ToArray(), false);
                mpeColumn.SetEvents(add.ToArray(), true);
            }

            var pattern = mpePattern.Pattern;
            if (pattern != null)
                mpePattern.Editor.PatternChanged(pattern);

            mpePattern.Editor.SetModifiedFlag();
        }
    }
}
