using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PowerDemandContractTests
    {
        private sealed class Node : FacilityNetworkNode<Node>
        {
            private readonly FacilityConnections<Node> connections;
            private int requested;
            protected override int RequestedDemand => requested;
            public Node(FacilityConnections<Node> connections, int x, int generation, int demand, int priority = 0)
                : base(new FacilityNetworkLayout("test-node", new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure),
                    15, 0, 0, 0, 0, null, generation, demand, priority), new CellCoord(x, 0), 0)
            { this.connections = connections; requested = demand; connections.Attach(this); }
            public void Request(int demand) { requested = demand; connections.MarkPowerChanged(this); }
            protected override void OnPowerChanged() { }
        }

        [Test]
        public void TurningOffOneConsumerRedistributesTheConnectedSupply()
        {
            var network = new FacilityConnections<Node>();
            var generator = new Node(network, 0, 60, 0);
            var first = new Node(network, 1, 0, 60);
            var second = new Node(network, 2, 0, 60);
            network.RefreshPower();
            Assert.That(first.PowerFraction, Is.EqualTo(.5f));
            Assert.That(second.PowerFraction, Is.EqualTo(.5f));
            first.Request(0); network.RefreshPower();
            Assert.That(second.PowerFraction, Is.EqualTo(1));
            Assert.That(generator.Next(PortMedium.Power, 0), Is.SameAs(first));
            Assert.That(first.Next(PortMedium.Power, 0), Is.SameAs(second));
            first.Request(60); network.RefreshPower();
            Assert.That(first.PowerFraction, Is.EqualTo(.5f));
            Assert.That(second.PowerFraction, Is.EqualTo(.5f));
        }

        [Test]
        public void DisabledHighPriorityConsumerDoesNotTakeLowerPriorityPower()
        {
            var network = new FacilityConnections<Node>();
            _ = new Node(network, 0, 60, 0);
            var high = new Node(network, 1, 0, 60, 2);
            var low = new Node(network, 2, 0, 60, 1);
            network.RefreshPower();
            Assert.That(high.PowerFraction, Is.EqualTo(1));
            Assert.That(low.PowerFraction, Is.Zero);
            high.Request(0); network.RefreshPower();
            Assert.That(low.PowerFraction, Is.EqualTo(1));
        }

        [TestCase(-1)]
        [TestCase(61)]
        public void RequestOutsideTheRatedRangeIsRejected(int demand)
        {
            var network = new FacilityConnections<Node>();
            _ = new Node(network, 0, 60, 0);
            var consumer = new Node(network, 1, 0, 60);
            network.RefreshPower();
            consumer.Request(demand);
            Assert.Throws<InvalidOperationException>(() => network.RefreshPower());
            consumer.Request(60); network.RefreshPower();
            Assert.That(consumer.PowerFraction, Is.EqualTo(1));
        }
    }
}
