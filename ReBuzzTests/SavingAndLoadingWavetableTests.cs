using AwesomeAssertions;
using BuzzGUI.Common;
using BuzzGUI.Interfaces;
using ReBuzz.Core;
using ReBuzzTests.Automation;
using ReBuzzTests.Automation.TestMachinesControllers;
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace ReBuzzTests
{
    /// <summary>
    /// The .bmxml loader used to size non-Int16 wave layers from the already-adjusted sample count,
    /// so every load cut such a layer to about half its length. After enough load/save cycles the
    /// count went negative and loading or saving threw "Arithmetic operation resulted in an overflow".
    /// </summary>
    public class SavingAndLoadingWavetableTests
    {
        private const int WaveIndex = 3;

        // Loading a .bmxml creates WPF objects, which need an STA thread
        [Apartment(ApartmentState.STA)]
        [TestCase(WaveFormat.Int16, 1001, true)]
        [TestCase(WaveFormat.Int32, 1001, true)]
        [TestCase(WaveFormat.Float32, 1001, true)]
        [TestCase(WaveFormat.Int24, 1001, true)]
        [TestCase(WaveFormat.Int24, 1000, true)]
        [TestCase(WaveFormat.Int16, 1001, false)]
        [TestCase(WaveFormat.Int32, 1001, false)]
        [TestCase(WaveFormat.Float32, 1001, false)]
        [TestCase(WaveFormat.Int24, 1001, false)]
        [TestCase(WaveFormat.Int24, 1000, false)]
        public void BmxmlSongKeepsEveryWaveSampleOverRepeatedLoadAndSave(WaveFormat format, int sampleCount, bool stereo)
        {
            var song = SaveSongWithWave(format, sampleCount, stereo);

            for (int cycle = 0; cycle < 3; cycle++)
            {
                using var driver = new Driver();
                driver.Start();

                var songPath = driver.RandomSongPath(".bmxml");
                File.WriteAllBytes(songPath.ToString(), song);
                driver.DawCommands.LoadSong(DialogChoices.Select(songPath));
                driver.AssertNoErrorsReportedToUser();

                var layer = LoadedLayer(driver);
                layer.Format.Should().Be(format);
                layer.ChannelCount.Should().Be(stereo ? 2 : 1);
                layer.SampleCount.Should().Be(sampleCount);
                layer.LoopEnd.Should().Be(sampleCount);
                for (int channel = 0; channel < layer.ChannelCount; channel++)
                    LastSample(layer, channel).Should().BeApproximately(ExpectedSample(sampleCount - 1, sampleCount), 1e-3f);

                // The loaded song already has a file name, so a plain save would not ask for one.
                var resavedPath = driver.RandomSongPath(".bmxml");
                driver.DawCommands.SaveCurrentSongAs(DialogChoices.Select(resavedPath));
                driver.AssertNoErrorsReportedToUser();
                song = File.ReadAllBytes(resavedPath.ToString());
            }
        }

        /// <summary>
        /// A .bmx written by Buzz sets wave flag 0x80 on a wave that has envelopes. WaveFlags has no member
        /// for that bit, so saving such a song as .bmxml failed with
        /// "Instance validation error: '136' is not a valid value for BuzzGUI.Interfaces.WaveFlags".
        /// </summary>
        [Apartment(ApartmentState.STA)]
        [Test]
        public void BmxmlSongSavesWaveWithFlagBitsUnknownToWaveFlags()
        {
            const int sampleCount = 100;
            byte[] song;
            using (var driver = new Driver())
            {
                driver.Start();

                driver.MachineGraph.ExecuteMachineCommand(new CoreCommand(core =>
                {
                    var wavetable = core.SongCore.WavetableCore;
                    wavetable.AllocateWave(WaveIndex, "test.wav", "test", sampleCount, WaveFormat.Int16, true, BuzzNote.FromMIDINote(60), false, false);
                    wavetable.WavesList[WaveIndex].Flags |= (WaveFlags)0x80;
                }));

                var savedPath = driver.RandomSongPath(".bmxml");
                driver.DawCommands.SaveCurrentSongForTheFirstTime(DialogChoices.Select(savedPath));
                driver.AssertNoErrorsReportedToUser();
                song = File.ReadAllBytes(savedPath.ToString());
            }

            using var loadingDriver = new Driver();
            loadingDriver.Start();
            var songPath = loadingDriver.RandomSongPath(".bmxml");
            File.WriteAllBytes(songPath.ToString(), song);
            loadingDriver.DawCommands.LoadSong(DialogChoices.Select(songPath));
            loadingDriver.AssertNoErrorsReportedToUser();

            WaveFlags loadedFlags = 0;
            loadingDriver.MachineGraph.ExecuteMachineCommand(new CoreCommand(core =>
                loadedFlags = core.SongCore.WavetableCore.WavesList[WaveIndex].Flags));
            loadedFlags.Should().Be(WaveFlags.Stereo);
            LoadedLayer(loadingDriver).SampleCount.Should().Be(sampleCount);
        }

        /// <summary>
        /// Saves a song whose wavetable holds one layer filled with a ramp, and returns the file's bytes.
        /// </summary>
        private static byte[] SaveSongWithWave(WaveFormat format, int sampleCount, bool stereo)
        {
            using var driver = new Driver();
            driver.Start();

            driver.MachineGraph.ExecuteMachineCommand(new CoreCommand(core =>
            {
                var wavetable = core.SongCore.WavetableCore;
                wavetable.AllocateWave(WaveIndex, "test.wav", "test", sampleCount, format, stereo, BuzzNote.FromMIDINote(60), false, false);
                var layer = wavetable.WavesList[WaveIndex].LayersList.Single();
                layer.SampleRate = 44100;
                layer.LoopStart = 0;
                layer.LoopEnd = sampleCount;

                var data = new float[sampleCount];
                for (int i = 0; i < sampleCount; i++)
                    data[i] = ExpectedSample(i, sampleCount);
                for (int channel = 0; channel < layer.ChannelCount; channel++)
                    layer.SetDataAsFloat(data, 0, 1, channel, 0, sampleCount);
            }));

            var songPath = driver.RandomSongPath(".bmxml");
            driver.DawCommands.SaveCurrentSongForTheFirstTime(DialogChoices.Select(songPath));
            driver.AssertNoErrorsReportedToUser();

            return File.ReadAllBytes(songPath.ToString());
        }

        private static float ExpectedSample(int index, int sampleCount) => -0.5f + index / (float)sampleCount;

        private static WaveLayerCore LoadedLayer(Driver driver)
        {
            WaveLayerCore layer = null;
            driver.MachineGraph.ExecuteMachineCommand(new CoreCommand(core =>
                layer = core.SongCore.WavetableCore.WavesList[WaveIndex].LayersList.Single()));
            return layer;
        }

        private static float LastSample(WaveLayerCore layer, int channel)
        {
            var output = new float[1];
            layer.GetDataAsFloat(output, 0, 1, channel, layer.SampleCount - 1, 1);
            return output[0];
        }

        /// <summary>
        /// Runs an action on the ReBuzz core.
        /// </summary>
        private class CoreCommand(Action<ReBuzzCore> action) : ITestMachineInstanceCommand
        {
            public void Execute(ReBuzzCore buzzCore, ReBuzzMachines machineCores)
            {
                action(buzzCore);
            }
        }
    }
}
