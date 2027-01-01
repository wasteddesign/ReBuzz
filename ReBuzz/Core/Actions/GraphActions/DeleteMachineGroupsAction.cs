using BuzzGUI.Common;
using BuzzGUI.Common.Actions;
using BuzzGUI.Common.Templates;
using BuzzGUI.Interfaces;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace ReBuzz.Core.Actions.GraphActions
{


    internal class DeleteMachineGroupsAction : BuzzAction
    {
        private readonly ReBuzzCore buzz;
        private readonly List<GroupData> groups;

        class GroupData
        {
            public string Name;
            public Tuple<float, float> Position;
            public bool IsGrouped;
            public bool HideConnections;
            public string MainInputMachine;
            public string MainOutputMachine;
            public List<MachinePos> Machines;
        }

        struct MachinePos
        {
            public string Name;
            public Tuple<float, float> Position;
        }

        public DeleteMachineGroupsAction(ReBuzzCore buzz, IEnumerable<IMachineGroup> g)
        {
            this.buzz = buzz;

            // Copied now: removing a group empties its machine list, so nothing here may be evaluated later
            groups = g.Select(s => new GroupData()
            {
                Name = s.Name,
                Position = s.Position,
                IsGrouped = s.IsGrouped,
                HideConnections = s.HideConnections,
                MainInputMachine = s.MainInputMachine?.Name,
                MainOutputMachine = s.MainOutputMachine?.Name,
                // The machines of a closed group are at the group's position. Keep the ones they open to.
                Machines = s.Machines.Select(m => new MachinePos() { Name = m.Name, Position = s.IsGrouped ? s.GetMachinePosition(m) : m.Position }).ToList()
            }).ToList();
        }

        protected override void DoAction()
        {
            var song = buzz.SongCore;
            foreach (var data in groups)
            {
                var group = buzz.SongCore.MachineGroups.FirstOrDefault(g => g.Name == data.Name) as MachineGroupCore;

                buzz.RemoveMachineGroup(group);
            }
        }

        protected override void UndoAction()
        {
            var song = buzz.SongCore;

            foreach (var data in groups)
            {
                var group = new MachineGroupCore(song);
                group.Position = data.Position;
                group.Name = data.Name;
                song.MachineGroupsList.Add(group);
                song.InvokeMachineGroupAdded(group);

                foreach (var v in data.Machines)
                {   
                    
                    var machine = song.Machines.FirstOrDefault(m => m.Name == v.Name);
                    if (machine != null)
                    {
                        buzz.SongCore.AddMachineToGroup(machine, group);
                        buzz.SongCore.UpdateGroupedMachinesPositions([new Tuple<IMachine, Tuple<float, float>>(machine, v.Position)]);
                        buzz.SongCore.InvokeImportGroupedMachinePositions(machine, v.Position.Item1, v.Position.Item2);
                    }
                }

                group.MainInputMachine = song.Machines.FirstOrDefault(m => m.Name == data.MainInputMachine);
                group.MainOutputMachine = song.Machines.FirstOrDefault(m => m.Name == data.MainOutputMachine);

                // Last, so that the view applies them to the machines added above
                group.HideConnections = data.HideConnections;
                group.IsGrouped = data.IsGrouped;
            }
        }
    }
}
