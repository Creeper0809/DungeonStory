using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    internal static class FacilityVerification
    {
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        internal static void Verify()
        {
            RecipeStorageUsesTheFacilityDeliveryRules();
            PreviewAndStartRecheckNetworkAndFootprint();
            PowerNetwork();
            PoweredSmoke();
            FluidBranch("water", true);
            FluidBranch("wastewater", false);
            EjectionAndRestore();
            BlockedBeltBranch();
            Processor();
            Dining("table", 2);
            Dining("banquet-table", 4);
            Dining("tea-counter", 3, 9);
            MaterialTransportTests.TwoEjectorsShareOneMergeAndDeductExistingCargo();
            MaterialTransportTests.FilterChangeReleasesPromiseAndRetainsTheDispatchedUnit();
            MaterialTransportTests.FluidMovesOneSegmentPerTickAndRetainsTheRemainder();
        }

        private static GridWorld World(int width, int height = 2) =>
            DungeonStory.Tests.WorldContracts.ContractFacilityContent.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior));

        private static void RecipeStorageUsesTheFacilityDeliveryRules()
        {
            var inputs = new[] { new ConstructionMaterial("grain", 2) };
            var recipe = new FacilityRecipe(1, inputs, new[] { new ConstructionMaterial("flour", 3) });
            var workshop = new PrisonWorkshop(1, 1, 1, .5, "imp", recipe, null, null, null);
            var build = new BuildSpecification(1, new[] { new ConstructionMaterial("wood", 1) });
            Assert.DoesNotThrow(() => new FacilityDefinition("mill", build: build, capacity: 3, recipe: recipe));
            Assert.Throws<ArgumentException>(() => new FacilityDefinition("small-mill", build: build, capacity: 2, recipe: recipe));
            Assert.Throws<ArgumentException>(() => new FacilityDefinition("small-workshop", build: build, capacity: 2, prison: workshop));
            var grainsOnly = new[] { "grain" };
            Assert.That(Assert.Throws<ArgumentException>(() => new FacilityDefinition("workshop", build: build, capacity: 3,
                prison: workshop, allowedItems: grainsOnly)).Message, Does.Contain("flour"));

            var wetRecipe = new FacilityRecipe(1, inputs, new[] { new ConstructionMaterial("dough", 1) }, "water", 2);
            Assert.Throws<ArgumentException>(() => new FacilityDefinition("small-tank", build: build, capacity: 2, fluidCapacity: 1, recipe: wetRecipe));
            var meal = new FacilityRecipe(1, inputs, new[] { new ConstructionMaterial("porridge", 1) });
            KitchenRecipes Menu(int target) => new KitchenRecipes(new[] { (new DiningMenu("breakfast", "porridge", 1, 1, 1, target), meal) });
            Assert.DoesNotThrow(() => new FacilityDefinition("direct-serving", build: build, capacity: 2,
                kitchen: Menu(0), allowedItems: grainsOnly));
            Assert.Throws<ArgumentException>(() => new FacilityDefinition("buffet", build: build, seats: 1, capacity: 2,
                kitchen: Menu(1), allowedItems: grainsOnly));
        }

        private static void PreviewAndStartRecheckNetworkAndFootprint()
        {
            var world = World(6);
            var cell = new CellCoord(2, 0);
            Assert.That(world.Construction.CanStart("order", "wire", cell, 1, out var error), Is.True, error);
            Assert.That(world.Grid.TryGetPlacement("order", out _), Is.False);
            Assert.That(world.Facilities.TryPlaceForSetup("wire-in-between", "wire", cell, 0, out error), Is.True, error);
            Reject("wire", cell, 1, "port");
            Reject("table", new CellCoord(20, 0), 0, null);
            Assert.That(world.Construction.SiteSnapshots.Count, Is.Zero);

            void Reject(string kind, CellCoord at, int rotation, string expectedReason)
            {
                Assert.That(world.Construction.CanStart("order", kind, at, rotation, out var preview), Is.False);
                Assert.That(world.Construction.TryStart("order", kind, at, rotation, out var start), Is.False);
                Assert.That(start, Is.Not.Null.And.EqualTo(preview));
                if (expectedReason != null) Assert.That(start, Does.Contain(expectedReason));
                Assert.That(world.Grid.TryGetPlacement("order", out _), Is.False);
            }
        }

        private static FacilityNode Place(GridWorld world, string id, string definition, int x, int y = 0, int rotation = 0)
        {
            Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, y), rotation, out string error), Is.True, id + ": " + error);
            Assert.That(world.Grid.TryGetPlacement(id, out _), Is.True, id);
            return Get(world, id);
        }
        private static FacilityNode Get(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGet(id, out var node), Is.True, id);
            return node;
        }
        private static void Advance(GridWorld world, int steps)
        {
            for (int i = 0; i < steps; i++) world.Tick(.125, Ambient);
        }
        private static GridWorld Reload(GridWorld world)
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "facility-qa-" + Guid.NewGuid().ToString("N") + ".gz");
            try
            {
                GridSandboxSaveFile.Write(path, new GridSandboxSaveData { version = 2, world = GridWorldPersistence.Capture(world) });
                var saved = GridSandboxSaveFile.Read(path).world;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var failure), Is.True, failure);
                return restored;
            }
            finally { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); }
        }
        private static void PoweredSmoke()
        {
            var world = World(3, 1);
            GridEnvironmentTests.Enclose(world);
            Place(world, "power", "generator", 0);
            Place(world, "smoke", "smoke-emitter", 2);
            float Total()
            {
                float sum = 0;
                for (int x = 0; x < 3; x++)
                {
                    Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Smoke, new CellCoord(x, 0), out float value), Is.True);
                    sum += value;
                }
                return sum;
            }
            Advance(world, 16); Assert.That(Total(), Is.Zero);
            Place(world, "wire", "wire", 1);
            Advance(world, 16); float powered = Total(); Assert.That(powered, Is.GreaterThan(0));
            Assert.That(world.TryRemove("wire", out _, out _), Is.True);
            Advance(world, 16); Assert.That(Total(), Is.LessThan(powered));
        }

        private static void PowerNetwork()
        {
            var world = World(20);
            Assert.That(world.Facilities.TryPlaceForSetup("unsupported", "generator", new CellCoord(0, 1), 0, out _), Is.False);
            Assert.That(world.Grid.TryGetPlacement("unsupported", out _), Is.False);
            Place(world, "generator", "generator", 0);
            for (int x = 0; x <= 18; x++) Place(world, "wire-" + x, "wire", x, 1);
            var lamps = new List<FacilityNode>();
            for (int x = 2; x <= 18; x += 2) lamps.Add(Place(world, "lamp-" + x, "lamp", x));
            Advance(world, 4);
            foreach (var lamp in lamps) Assert.That(lamp.PowerFraction, Is.EqualTo(8f / 9).Within(.001), lamp.Id);
            Assert.That(world.TryRemove("wire-9", out _, out _), Is.True);
            Advance(world, 4);
            foreach (var lamp in lamps) Assert.That(lamp.PowerFraction, Is.EqualTo(lamp.Cell.X < 9 ? 1f : 0f).Within(.001), lamp.Id);
            Place(world, "repaired", "wire", 9, 1, 1);
            Advance(world, 4);
            foreach (var lamp in lamps) Assert.That(lamp.PowerFraction, Is.EqualTo(8f / 9).Within(.001), lamp.Id);
        }

        private static void FluidBranch(string kind, bool matches)
        {
            var world = World(4);
            GridEnvironmentTests.Edge(world, 2, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            var source = Place(world, "source", "source-tank", 0);
            Place(world, "reversed", "pipe", 1, rotation: 2);
            var sorter = Place(world, "routing", "pipe-sorter", 2);
            var forward = Place(world, "forward", "tank", 3);
            var branch = Place(world, "branch", "tank", 2, 1);
            Assert.That(world.Facilities.ConfigureFilter(sorter.Id, "water"), Is.True);
            Assert.That(world.Facilities.TryFillFluid(source.Id, kind, 23), Is.True);
            Assert.That(world.Facilities.TryFillFluid(source.Id, matches ? "wastewater" : "water", 1), Is.False);
            Advance(world, 16);
            Assert.That(source.FluidUnits, Is.EqualTo(23), "A reversed output must not accept the incoming flow.");
            Assert.That(world.TryRemove("reversed", out _, out _), Is.True);
            var pipe = Place(world, "pipe", "pipe", 1);
            Advance(world, 48);
            Assert.That((matches ? branch : forward).FluidUnits, Is.EqualTo(23), kind);
            Assert.That((matches ? forward : branch).FluidUnits, Is.Zero);
            Assert.That(source.FluidUnits + pipe.FluidUnits + sorter.FluidUnits + forward.FluidUnits + branch.FluidUnits, Is.EqualTo(23));
            Assert.That(world.TryRemove((matches ? branch : forward).Id, out _, out _), Is.False, "Stored fluid must survive a rejected dismantle.");
        }

        private static void EjectionAndRestore()
        {
            var world = World(6);
            var source = Place(world, "source", "warehouse", 0);
            var ejector = Place(world, "out", "ejector", 1);
            var belt = Place(world, "belt-a", "belt", 2);
            Place(world, "belt-b", "belt", 3);
            Place(world, "destination", "warehouse", 4);
            Assert.That(world.Facilities.TryDepositItem(source.Id, "ore", 17), Is.True);
            Assert.That(world.Facilities.TryDepositItem(source.Id, "crate", 2), Is.True);
            Assert.That(world.Facilities.ConfigureEjector(ejector.Id, "destination", "ore", 5, 2), Is.True);
            for (int i = 0; i < 32 && belt.Inventory.Total == 0 && Get(world, "belt-b").Inventory.Total == 0; i++) Advance(world, 1);
            Assert.That(belt.Inventory.Total + Get(world, "belt-b").Inventory.Total, Is.GreaterThan(0), "Capture the demand shipment in transit.");
            world = Reload(world);
            source = Get(world, "source");
            var destination = Get(world, "destination");
            Advance(world, 80);
            Assert.That(destination.Inventory.Count("ore"), Is.EqualTo(5));
            Assert.That(source.Inventory.Count("ore"), Is.EqualTo(12));
            Assert.That(source.Inventory.Count("crate"), Is.EqualTo(2));
            Assert.That(world.Facilities.TryWithdrawItem(destination.Id, "ore", 2), Is.True);
            Advance(world, 48);
            Assert.That(destination.Inventory.Count("ore"), Is.EqualTo(5));
            Assert.That(source.Inventory.Count("ore"), Is.EqualTo(10));
            Assert.That(world.Facilities.ConfigureEjector("out", null, "ore", 0, 1), Is.True);
            Advance(world, 16);
            Assert.That(10 - source.Inventory.Count("ore"), Is.InRange(1, 2), "Fixed one-unit-per-second ejection.");
            Advance(world, 96);
            Assert.That(destination.Inventory.Count("ore"), Is.EqualTo(15));
            Assert.That(source.Inventory.Count("ore"), Is.Zero);
            Assert.That(source.Inventory.Count("crate"), Is.EqualTo(2));
        }

        private static void Processor()
        {
            var world = World(5);
            GridEnvironmentTests.Edge(world, 1, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            var water = Place(world, "water", "source-tank", 0);
            var processor = Place(world, "processor", "processor", 1);
            var belt = Place(world, "out", "belt", 2);
            var store = Place(world, "store", "warehouse", 3);
            Assert.That(world.Facilities.TryFillFluid(water.Id, "water", 16), Is.True);
            Advance(world, 32);
            Assert.That(store.Inventory.Total + belt.Inventory.Total + processor.Inventory.Total, Is.Zero, "Unpowered recipe consumed water.");
            Assert.That(water.FluidUnits + processor.FluidUnits, Is.EqualTo(16));
            Place(world, "power", "generator", 1, 1);
            Advance(world, 160);
            Assert.That(store.Inventory.Count("meal"), Is.EqualTo(16));
            Assert.That(water.FluidUnits + processor.FluidUnits + belt.Inventory.Total + processor.Inventory.Total, Is.Zero);
        }

        private static void BlockedBeltBranch()
        {
            var world = World(4);
            GridEnvironmentTests.Edge(world, 2, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            var source = Place(world, "source", "warehouse", 0);
            Place(world, "out", "ejector", 1);
            var sorter = Place(world, "sort", "belt-sorter", 2);
            var forward = Place(world, "forward", "warehouse", 3);
            var branch = Place(world, "food", "warehouse", 2, 1);
            Assert.That(world.Facilities.TryDepositItem(branch.Id, "crate", branch.Inventory.Capacity), Is.True);
            Assert.That(world.Facilities.TryDepositItem(source.Id, "meal", 4), Is.True);
            Assert.That(world.Facilities.TryDepositItem(source.Id, "ore", 3), Is.True);
            Assert.That(world.Facilities.ConfigureFilter(sorter.Id, "#food"), Is.True);
            Assert.That(world.Facilities.ConfigureEjector("out", null, "meal", 0, 2), Is.True);
            Advance(world, 32);
            Assert.That(forward.Inventory.Total, Is.Zero, "A full selected branch must not divert food.");
            Assert.That(sorter.Inventory.Count("meal") + source.Inventory.Count("meal"), Is.EqualTo(4));
            world = Reload(world);
            source = Get(world, "source"); sorter = Get(world, "sort");
            branch = Get(world, "food"); forward = Get(world, "forward");
            Assert.That(sorter.Inventory.Count("meal"), Is.EqualTo(1));
            Assert.That(branch.Inventory.Total, Is.EqualTo(branch.Inventory.Capacity));
            Assert.That(world.Facilities.TryWithdrawItem(branch.Id, "crate", 4), Is.True);
            Advance(world, 48);
            Assert.That(branch.Inventory.Count("meal"), Is.EqualTo(4));
            Assert.That(world.Facilities.ConfigureEjector("out", null, "ore", 0, 2), Is.True);
            Advance(world, 40);
            Assert.That(forward.Inventory.Count("ore"), Is.EqualTo(3));
            Assert.That(source.Inventory.Total + sorter.Inventory.Total, Is.Zero);
        }

        private static void Dining(string definition, int seats, int authoredCapacity = 0)
        {
            var world = World(3);
            if (authoredCapacity > 0)
                Assert.That(world.Facilities.TryDefineTable(definition, seats, authoredCapacity, new BuildSpecification(seats, new[] { new ConstructionMaterial("wood", seats * 2) }), new[] { "#food" }), Is.True);
            var pantry = Place(world, "pantry", "warehouse", 0);
            var table = Place(world, "table", definition, 2);
            var staging = Place(world, "staging", "warehouse", 1);
            var facilities = world.Facilities;
            int crates = staging.Inventory.Capacity - 2;
            Assert.That(facilities.TryDepositItem(staging.Id, "crate", crates), Is.True);
            Assert.That(world.Facilities.TryDepositItem(pantry.Id, "meal", 3), Is.True);
            Assert.That(facilities.TryTransferItemForSetup(pantry.Id, staging.Id, "meal", 3), Is.False);
            Assert.That(pantry.Inventory.Count("meal"), Is.EqualTo(3));
            Assert.That(staging.Inventory.Count("meal"), Is.Zero);
            Assert.That(facilities.TryTransferItemForSetup(pantry.Id, staging.Id, "meal", 2), Is.True);
            Assert.That(staging.Inventory.Count("meal"), Is.EqualTo(2));
            Assert.That(pantry.Inventory.Count("meal"), Is.EqualTo(1));
            Assert.That(facilities.TryTransferItemForSetup(staging.Id, table.Id, "meal", 2), Is.True);
            Assert.That(staging.Inventory.Count("meal"), Is.Zero);
            Assert.That(staging.Inventory.Total, Is.EqualTo(crates));
            Assert.That(table.Inventory.Count("meal"), Is.EqualTo(2));
            Assert.That(world.Facilities.TryEat(table.Id, "visitor", "meal"), Is.False);
            var occupied = new HashSet<int>();
            for (int i = 0; i < seats; i++)
            {
                Assert.That(world.Facilities.TryReserveSeat(table.Id, "diner-" + i, out int slot), Is.True);
                Assert.That(occupied.Add(slot), Is.True);
            }
            world = Reload(world); table = Get(world, "table");
            if (authoredCapacity > 0) Assert.That(table.Inventory.Capacity, Is.EqualTo(authoredCapacity));
            Assert.That(world.Facilities.TryReserveSeat(table.Id, "visitor", out _), Is.False);
            Assert.That(world.Facilities.TryEat(table.Id, "diner-0", "meal"), Is.True);
            Assert.That(table.Inventory.Count("meal"), Is.EqualTo(1));
            Assert.That(table.OccupiedSeats, Is.EqualTo(seats));
            Assert.That(world.Facilities.TryReleaseSeat(table.Id, "diner-0"), Is.True);
            Assert.That(world.Facilities.TryReserveSeat(table.Id, "visitor", out _), Is.True);
            Assert.That(world.Facilities.TryEat(table.Id, "visitor", "meal"), Is.True);
            Assert.That(world.Facilities.TryEat(table.Id, "visitor", "meal"), Is.False);
            Assert.That(table.Inventory.Total, Is.Zero);
            Assert.That(world.TryRemove(table.Id, out _, out _), Is.False, "Dismantling an occupied table must fail.");
        }
    }
}
