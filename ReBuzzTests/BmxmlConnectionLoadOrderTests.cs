using AwesomeAssertions;
using ReBuzz.FileOps;
using System.Collections.Generic;
using System.Linq;

namespace ReBuzzTests
{
    /// <summary>
    /// Saved connections are written in machine-list order, not in destination-channel
    /// order, and the load rebuilds each destination's Input parameter group by
    /// appending one track per connection as it is created. A multi-channel machine
    /// therefore came back with its Amp/Pan rows in a different order than it was
    /// wired. OrderConnectionsForLoad puts each destination's connections back into
    /// channel order before they are recreated.
    /// </summary>
    public class BmxmlConnectionLoadOrderTests
    {
        private static BMXMLMachineConnection Conn(string source, string destination, params int[] destinationChannels)
        {
            return new BMXMLMachineConnection
            {
                Source = source,
                Destination = destination,
                DestinationChannel = destinationChannels.Length > 0 ? destinationChannels.Min() : 0,
                DestinationChannels = destinationChannels.ToList(),
                SourceChannel = 0,
                SourceChannels = new List<int> { 0 }
            };
        }

        [Test]
        public void OrdersOneDestinationsConnectionsByChannel()
        {
            // The reported case: four sources sit together in the machine list and one
            // sits far below them, so the kick on channel 0 was written last.
            var saved = new[]
            {
                Conn("snare", "mixer", 1),
                Conn("hat", "mixer", 2),
                Conn("tom", "mixer", 3),
                Conn("clap", "mixer", 4),
                Conn("kick", "mixer", 0)
            };

            var ordered = BMXMLFile.OrderConnectionsForLoad(saved).ToList();

            ordered.Select(c => c.Source)
                .Should().Equal("kick", "snare", "hat", "tom", "clap");
        }

        [Test]
        public void KeepsFileOrderForSingleChannelDestinations()
        {
            // Everything ties on channel 0, and the sort is stable, so ordinary
            // machines keep exactly the order they have today.
            var saved = new[]
            {
                Conn("c", "master", 0),
                Conn("a", "master", 0),
                Conn("b", "master", 0)
            };

            var ordered = BMXMLFile.OrderConnectionsForLoad(saved).ToList();

            ordered.Select(c => c.Source).Should().Equal("c", "a", "b");
        }

        [Test]
        public void KeepsEachDestinationsConnectionsTogether()
        {
            var saved = new[]
            {
                Conn("snare", "mixerA", 1),
                Conn("kick", "mixerB", 1),
                Conn("kick", "mixerA", 0),
                Conn("snare", "mixerB", 0)
            };

            var ordered = BMXMLFile.OrderConnectionsForLoad(saved).ToList();

            ordered.Select(c => c.Destination + ":" + c.Source)
                .Should().Equal("mixerA:kick", "mixerA:snare", "mixerB:snare", "mixerB:kick");
        }

        [Test]
        public void FallsBackToDestinationChannelWhenTheChannelListIsMissing()
        {
            // Older files, and any connection saved without the channel list.
            var withList = Conn("snare", "mixer", 1);
            var nullList = new BMXMLMachineConnection
            {
                Source = "kick",
                Destination = "mixer",
                DestinationChannel = 0,
                DestinationChannels = null
            };
            var emptyList = new BMXMLMachineConnection
            {
                Source = "hat",
                Destination = "mixer",
                DestinationChannel = 2,
                DestinationChannels = new List<int>()
            };

            var ordered = BMXMLFile.OrderConnectionsForLoad(
                new[] { emptyList, withList, nullList }).ToList();

            ordered.Select(c => c.Source).Should().Equal("kick", "snare", "hat");
        }

        [Test]
        public void UsesTheLowestChannelWhenAConnectionFeedsSeveral()
        {
            var saved = new[]
            {
                Conn("pad", "mixer", 3, 4),
                Conn("bass", "mixer", 1, 2)
            };

            var ordered = BMXMLFile.OrderConnectionsForLoad(saved).ToList();

            ordered.Select(c => c.Source).Should().Equal("bass", "pad");
        }

        [Test]
        public void HandlesAnEmptyConnectionList()
        {
            BMXMLFile.OrderConnectionsForLoad(new BMXMLMachineConnection[0])
                .Should().BeEmpty();
        }
    }
}
