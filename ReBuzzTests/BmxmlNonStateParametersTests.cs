using AtmaFileSystem;
using AwesomeAssertions;
using BuzzGUI.Interfaces;
using ReBuzz.Core;
using ReBuzzTests.Automation;
using ReBuzzTests.Automation.TestMachines;
using ReBuzzTests.Automation.TestMachinesControllers;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

namespace ReBuzzTests
{
    /// <summary>
    /// A non-state parameter (a note, a trigger) carries events, not state. Its current value is only
    /// the last event it was sent, so a .bmxml song must not save it, and loading a song that has one
    /// saved (older builds saved every parameter) must not send it to the machine: the machine would
    /// act on it, e.g. play its last note, as soon as the song has loaded.
    /// </summary>
    public class BmxmlNonStateParametersTests
    {
        private const string BypassDecl = "public bool Bypass { get; set; }";
        private const string TriggerDecl = "[ParameterDecl(IsStateless = true, MaxValue = 127)] public int Trigger { get; set; }";
        private const int TriggerValue = 5;

        // Saving and loading a .bmxml creates WPF objects, which need an STA thread
        [Test]
        [Apartment(ApartmentState.STA)]
        public void SavesNoValueForANonStateParameter()
        {
            var song = XDocument.Load(new MemoryStream(SaveSongWithTriggeredEffect()));

            var trigger = SavedParameter(song, "Trigger");
            SavedValues(trigger).Should().Equal((int)trigger.Element("NoValue")!);
            SavedValues(SavedParameter(song, "Bypass")).Should().Equal(1);
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void DoesNotSendASavedNonStateParameterValueToTheMachineOnLoad()
        {
            // The song as a build that saved every parameter's last value wrote it
            var song = XDocument.Load(new MemoryStream(SaveSongWithTriggeredEffect()));
            foreach (var value in SavedParameter(song, "Trigger").Element("Values")!.Elements("Value"))
            {
                value.Element("Value")!.Value = TriggerValue.ToString();
            }

            using var driver = new Driver();
            driver.Gear.AddDynamicEffect(new EffectWithTriggerInfo());
            driver.Start();

            var songPath = driver.RandomSongPath(".bmxml");
            song.Save(songPath.ToString());
            driver.DawCommands.LoadSong(DialogChoices.Select(songPath));

            driver.AssertNoErrorsReportedToUser();
            GlobalParameterValue(driver, "Trigger").Should().NotBe(TriggerValue);
            GlobalParameterValue(driver, "Bypass").Should().Be(1);
        }

        /// <summary>
        /// Saves a .bmxml song containing the Effect with Bypass set and Trigger sent, and returns the
        /// file's bytes. The driver's test directory is removed on dispose, so the song is carried over
        /// in memory.
        /// </summary>
        private static byte[] SaveSongWithTriggeredEffect()
        {
            using var driver = new Driver();
            var controller = EffectController.NewInstance();
            driver.Gear.AddDynamicEffect(new EffectWithTriggerInfo());
            driver.Start();

            driver.MachineGraph.InsertMachineInstanceConnectedToMasterFor(controller);
            driver.MachineGraph.ExecuteMachineCommand(new SetGlobalParameterCommand(controller, "Bypass", 1));
            driver.MachineGraph.ExecuteMachineCommand(new SetGlobalParameterCommand(controller, "Trigger", TriggerValue));

            var songPath = driver.RandomSongPath(".bmxml");
            driver.DawCommands.SaveCurrentSongForTheFirstTime(DialogChoices.Select(songPath));
            driver.AssertNoErrorsReportedToUser();

            return File.ReadAllBytes(songPath.ToString());
        }

        /// <summary>
        /// The Effect's saved parameter. Pattern editor machines in the song have a Bypass of their own.
        /// </summary>
        private static XElement SavedParameter(XDocument song, string parameterName) =>
            song.Root!.Element("Machines")!.Elements("Machine")
                .Single(m => (string?)m.Element("Name") == EffectController.NewInstance().InstanceName)
                .Descendants("Parameter").Single(p => (string?)p.Element("Name") == parameterName);

        private static int[] SavedValues(XElement parameter) =>
            parameter.Element("Values")!.Elements("Value").Select(v => (int)v.Element("Value")!).ToArray();

        private static int GlobalParameterValue(Driver driver, string parameterName)
        {
            int value = 0;
            driver.MachineGraph.ExecuteMachineCommand(new MachineCoreCommand(EffectController.NewInstance().InstanceName,
                machine => value = machine.ParameterGroups.Single(g => g.Type == ParameterGroupType.Global)
                    .Parameters.Single(p => p.Name == parameterName).GetValue(0)));
            return value;
        }

        /// <summary>
        /// Runs an action on the song's machine instance with the given name.
        /// </summary>
        private class MachineCoreCommand(string instanceName, Action<MachineCore> action) : ITestMachineInstanceCommand
        {
            public void Execute(ReBuzzCore buzzCore, ReBuzzMachines machineCores)
            {
                action(machineCores.GetSongCoreMachineInstance(instanceName));
            }
        }

        /// <summary>
        /// The Effect test machine with a non-state global parameter, Trigger, added after Bypass.
        /// </summary>
        private class EffectWithTriggerInfo : IDynamicTestMachineInfo
        {
            MachineDLL ITestMachineInfo.GetMachineDll(ReBuzzCore buzz, AbsoluteFilePath location) =>
                EffectInfo.Instance.GetMachineDll(buzz, location);

            string ITestMachineInfo.DllName => EffectInfo.Instance.DllName;
            string ITestMachineInfo.RealDllName => EffectInfo.Instance.RealDllName;

            string IDynamicTestMachineInfo.SourceCode
            {
                get
                {
                    var source = EffectInfo.Instance.SourceCode;
                    source.Should().Contain(BypassDecl);
                    return source.Replace(BypassDecl, BypassDecl + Environment.NewLine + TriggerDecl);
                }
            }
        }
    }
}
