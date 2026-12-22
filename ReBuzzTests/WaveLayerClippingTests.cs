using AwesomeAssertions;
using BuzzGUI.Common;
using BuzzGUI.Interfaces;
using ReBuzz.Core;

namespace ReBuzzTests
{
    /// <summary>
    /// Writing a sample of +1.0 or more to an Int16 or Int24 wave layer used to wrap around,
    /// so a positive peak at full level was stored as a negative one.
    /// </summary>
    public class WaveLayerClippingTests
    {
        private static readonly float[] Input = [0.5f, 1.0f, 1.2f, 0.25f, -0.5f, -1.0f, -1.2f, 0.0f];

        [TestCase(WaveFormat.Int16)]
        [TestCase(WaveFormat.Int24)]
        [TestCase(WaveFormat.Int32)]
        public void IntegerWaveLayerClipsSamplesBeyondFullLevel(WaveFormat format)
        {
            float[] expected = [0.5f, 1.0f, 1.0f, 0.25f, -0.5f, -1.0f, -1.0f, 0.0f];

            var output = WriteAndReadBack(format);

            for (int i = 0; i < expected.Length; i++)
                output[i].Should().BeApproximately(expected[i], 1e-4f);
        }

        [Test]
        public void FloatWaveLayerKeepsSamplesBeyondFullLevel()
        {
            var output = WriteAndReadBack(WaveFormat.Float32);

            for (int i = 0; i < Input.Length; i++)
                output[i].Should().BeApproximately(Input[i], 1e-6f);
        }

        private static float[] WriteAndReadBack(WaveFormat format)
        {
            // Larger than any of the formats needs for these samples
            const int size16Bit = 64;
            var layer = new WaveLayerCore(null, "test.wav", format, BuzzNote.FromMIDINote(60), false, size16Bit);
            try
            {
                var output = new float[Input.Length];
                layer.SetDataAsFloat(Input, 0, 1, 0, 0, Input.Length);
                layer.GetDataAsFloat(output, 0, 1, 0, 0, output.Length);
                return output;
            }
            finally
            {
                layer.Release();
            }
        }
    }
}
