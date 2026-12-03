using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace ReBuzz
{
    /// <summary>
    /// A Border that hosts one of the main views and shows up in the UI Automation tree as a
    /// single pane without children.
    /// </summary>
    /// <remarks>
    /// When a UI Automation client is attached (on a touch screen PC the Windows touch
    /// keyboard always is), WPF walks the automation tree of every window after each layout
    /// pass and builds the list of children of each element again. The machine view, the
    /// pattern editor and the sequence editor stay in the main window while hidden, and
    /// between them hold thousands of elements that all end up as children of a few
    /// containers. With a large song that walk was about half of everything the GUI thread
    /// allocated during playback, whichever view was showing.
    ///
    /// The contents of these views are drawn graphics (machines, connections, pattern and
    /// sequence data), not controls a screen reader can make sense of. The toolbar, menus,
    /// status bar and all other windows keep their normal automation trees.
    /// </remarks>
    public class AutomationLeafBorder : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new LeafPeer(this);
        }

        sealed class LeafPeer : FrameworkElementAutomationPeer
        {
            public LeafPeer(FrameworkElement owner) : base(owner) { }

            protected override List<AutomationPeer> GetChildrenCore()
            {
                return null;
            }

            protected override AutomationControlType GetAutomationControlTypeCore()
            {
                return AutomationControlType.Pane;
            }

            protected override string GetClassNameCore()
            {
                return "Pane";
            }
        }
    }
}
