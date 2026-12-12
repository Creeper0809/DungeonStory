using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class CustomerWaterNavigationContractTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private sealed class Medium : ITraversalMedium
        {
            private readonly Dictionary<CellCoord, float> depths = new();
            private readonly List<CellCoord> cells = new();
            private readonly ReadOnlyCollection<CellCoord> view;
            internal Medium() => view = cells.AsReadOnly();
            public IReadOnlyList<CellCoord> OccupiedCells => view;
            public long TraversalRevision { get; private set; }
            public float DepthAt(CellCoord cell) => depths.TryGetValue(cell, out float depth) ? depth : 0;
            internal void Set(CellCoord cell, float depth)
            {
                if (depth == 0) { depths.Remove(cell); cells.Remove(cell); }
                else { if (!depths.ContainsKey(cell)) cells.Add(cell); depths[cell] = depth; }
                TraversalRevision++;
            }
        }
        private static GridWorld World(out Medium water)
        {
            var world = CustomerRestContractTests.Create();
            water = new Medium();
            world.Navigation.BindMedium(water);
            Assert.That(world.Facilities.TryPlaceForSetup("water-test-bed", "bed", new CellCoord(8, 0), 0, out var error), Is.True, error);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            return world;
        }
        private static CustomerSnapshot BeginMoving(GridWorld world)
        {
            for (int i = 0; i < 100; i++)
            {
                world.Tick(.1, Ambient);
                var customer = world.Shops.Customers.Single();
                if (customer.TravelFraction > .05f && customer.TravelFraction < .8f) return customer;
            }
            throw new AssertionException("Customer never began its route to the booked bed.");
        }
        private static double Position(CustomerSnapshot customer) => customer.Cell.X +
            (customer.NextCell.X - customer.Cell.X) * customer.TravelFraction;

        [Test]
        public void DistantDepthChangesPreserveCustomerProgressUntilActualDestinationArrival()
        {
            var world = World(out var water);
            var previous = BeginMoving(world);
            Assert.That(previous.RestServiceId, Is.EqualTo("water-test-bed"));
            bool arrived = false;
            for (int i = 0; i < 200; i++)
            {
                water.Set(new CellCoord(18, 0), i % 2 == 0 ? .7f : 0);
                world.Tick(.1, Ambient);
                var current = world.Shops.Customers.Single();
                Assert.That(current.RestServiceId, Is.EqualTo(previous.RestServiceId));
                Assert.That(Position(current), Is.GreaterThan(Position(previous)), "Remote water must not restart the admitted step.");
                if (current.IsResting) { arrived = true; break; }
                previous = current;
            }
            Assert.That(arrived, Is.True);
            Assert.That(world.Facilities.TryGetSnapshot("water-test-bed", out var bed), Is.True);
            Assert.That(bed.OccupiedSeats, Is.EqualTo(1));
        }

        [Test]
        public void FloodingTheCurrentEntryRejectsItBeforeArrivalAndReleasesTheBookedDestination()
        {
            var world = World(out var water);
            var moving = BeginMoving(world);
            var flooded = moving.NextCell;
            water.Set(flooded, 1);
            world.Tick(.1, Ambient);
            var refused = world.Shops.Customers.Single();
            Assert.That(refused.Cell, Is.EqualTo(moving.Cell));
            Assert.That(refused.NextCell, Is.EqualTo(moving.NextCell),"The refused edge remains the physical observation until valid movement can resume.");
            Assert.That(Position(refused),Is.EqualTo(Position(moving)).Within(1e-7),"A flooded entry cannot rewind a partway customer to its logical origin.");
            Assert.That(refused.TravelFraction,Is.EqualTo(moving.TravelFraction).Within(1e-7));
            Assert.That(refused.IsResting, Is.False);
            Assert.That(world.Facilities.TryGetSnapshot("water-test-bed", out var bed), Is.True);
            Assert.That(bed.OccupiedSeats, Is.Zero);
            for (int i = 0; i < 20; i++)
            {
                world.Tick(.1, Ambient);
                foreach (var customer in world.Shops.Customers)
                    Assert.That(customer.Cell, Is.Not.EqualTo(flooded));
            }
        }
    }
}
