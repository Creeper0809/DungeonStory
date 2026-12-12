using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityNetworkContractTests
    {
        private sealed class Node : FacilityNetworkNode<Node>
        {
            public Node(FacilityNetworkLayout layout, CellCoord cell, int rotation) : base(layout, cell, rotation) { }
            protected override void OnPowerChanged() { }
        }

        [Test]
        public static void RotatedPortRejectsOverlapAndSuppliesItsConnectedLoad()
        {
            var shape = new Footprint(new[] { new CellCoord(0, 0), new CellCoord(1, 0) }, OccupancyLayer.Structure);
            var source = new FacilityNetworkLayout("generator", shape, 1, 0, 0, 0, 0, null, 4, 0, 0);
            var oneCell = new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Utility);
            var sink = new FacilityNetworkLayout("lamp", oneCell, 8, 0, 0, 0, 0, null, 0, 8, 0);
            var network = new FacilityConnections<Node>();
            var generator = new Node(source, new CellCoord(2, 1), 1);
            var lamp = new Node(sink, new CellCoord(2, 3), 0);
            network.Attach(generator);
            Assert.That(network.HasBuildConnection(sink, lamp.Cell, lamp.Rotation, PortMedium.Power), Is.True);

            network.Reserve(lamp.Cell, sink, lamp.Rotation);
            Assert.Throws<InvalidOperationException>(() => network.Attach(lamp));
            network.Release(lamp.Cell, sink, lamp.Rotation);
            network.Attach(lamp);
            network.RefreshPower();
            Assert.That(lamp.Next(PortMedium.Power, 3), Is.SameAs(generator));
            Assert.That(lamp.PowerFraction, Is.EqualTo(.5f));

            network.Detach(generator);
            network.RefreshPower();
            Assert.That(lamp.Next(PortMedium.Power, 3), Is.Null);
            Assert.That(lamp.PowerFraction, Is.Zero);
        }
    }
}
