using BuzzGUI.Common.Actions;
using BuzzGUI.Interfaces;
using System.Linq;

namespace ReBuzz.Core.Actions.GraphActions
{
    internal class HideMachineGroupConnectionsAction : BuzzAction
    {
        private readonly ReBuzzCore buzz;
        private readonly string name;
        private readonly bool hide;
        private readonly bool oldHide;

        public HideMachineGroupConnectionsAction(ReBuzzCore buzz, IMachineGroup mg, bool hide)
        {
            this.buzz = buzz;
            this.name = mg.Name;
            this.hide = hide;
            this.oldHide = mg.HideConnections;
        }

        protected override void DoAction()
        {
            Set(hide);
        }

        protected override void UndoAction()
        {
            Set(oldHide);
        }

        private void Set(bool value)
        {
            var mg = buzz.SongCore.MachineGroups.FirstOrDefault(g => g.Name == name);
            if (mg != null)
            {
                mg.HideConnections = value;
            }
        }
    }
}
