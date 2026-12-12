using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityMaintenanceWorldTests
    {
        private const string Cabinet = "maintenance-store", Generator = "maintenance-source";
        private const string CabinetType = "wooden-fire-cabinet", GeneratorType = "maintenance-generator";
        private const int Materials = 20;
        private const double BuildSeconds = 30;

        public static void Verify()
        {
            RequestsRejectWrongFacilityStateAndDuplicateProjectsWithoutMutation();
            RepairUsesScaledMaterialsAndResumesConsumedWorkThroughJsonOnce();
            RepairCompletionKeepsTheSameFacilityRestockCargoAndReservation();
            CancellationBeforeAndAfterPickupReturnsOnlyPhysicalUnconsumedStock();
            CancellingPartiallyConsumedRepairPreservesDamageAndConsumedCost();
            AutomaticRepairKeepsAuthoredPriorityAndSelectsHigherPriorityWork();
            RebuildPreservesWarehouseStockFluidSettingsAndIdentityThroughJson();
            RebuiltGeneratorRestoresItsActualConnectedConsumer();
            IndividualRuinStockBlocksDemolitionAndKeepsItsIdentityAcrossRebuild();
            DemolitionRejectsHotOrWetRubbleAndRecoversStockBeforeRemovalOnce();
        }

        [Test]
        public static void RequestsRejectWrongFacilityStateAndDuplicateProjectsWithoutMutation()
        {
            var world = Create();
            var original = Read(world);
            Assert.That(original.AutomaticRepair, Is.False);
            Assert.That(original.RepairPriority, Is.InRange(1, 4));
            Assert.That(world.Construction.TryRequestRepair("missing", out var error), Is.False);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Assert.That(world.Construction.TryRequestRepair(Cabinet, out error), Is.False);
            Assert.That(world.Construction.TryRequestRebuild(Cabinet, out error), Is.False);
            Assert.That(world.Construction.TryRequestDemolition(Cabinet, out error), Is.False);
            Assert.That(world.Facilities.TryConfigureRepair(Cabinet, true, 0, out error), Is.False);
            Assert.That(world.Facilities.TryConfigureRepair(Cabinet, true, 5, out error), Is.False);
            Assert.That(Read(world).AutomaticRepair, Is.False);
            Assert.That(Read(world).RepairPriority, Is.EqualTo(original.RepairPriority));
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            DamageAndExtinguish(world);
            Assert.That(world.Construction.TryRequestRepair(Cabinet, out error), Is.True, error);
            var site = Site(world);
            Assert.That(site.Kind, Is.EqualTo(ConstructionProjectKind.Repair));
            Assert.That(Read(world).UnderMaintenance, Is.True);
            Assert.That(world.Construction.TryRequestRepair(Cabinet, out error), Is.False);
            Assert.That(world.Construction.TryRequestRebuild(Cabinet, out error), Is.False);
            Assert.That(world.Construction.TryRequestDemolition(Cabinet, out error), Is.False);
            Assert.That(world.Construction.SiteSnapshots.Count, Is.EqualTo(1));
            Assert.That(world.Construction.TryCancel(site.Id, out error), Is.True, error);
            Assert.That(Read(world).UnderMaintenance, Is.False);
            Assert.That(Records(world, "수리 ·"), Is.Zero);
        }

        [Test]
        public static void RepairUsesScaledMaterialsAndResumesConsumedWorkThroughJsonOnce()
        {
            var world = Create(); DamageAndExtinguish(world);
            var damaged = Read(world);
            double fraction = (damaged.Definition.Durability.Capacity - damaged.Durability) / damaged.Definition.Durability.Capacity;
            int expected = (int)Math.Ceiling(Materials * fraction);
            Assert.That(expected, Is.GreaterThan(1), "The fixture must exercise partial material consumption.");
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "stone", 4), Is.True);
            Assert.That(world.Construction.TryRequestRepair(Cabinet, out var error), Is.True, error);
            Assert.That(Site(world).RemainingNeed("wood"), Is.EqualTo(expected));
            Assert.That(Site(world).WorkRequired, Is.EqualTo(BuildSeconds * fraction).Within(1e-8));
            Work(world, true); Tick(world, 100);
            Assert.That(Site(world).WorkDone, Is.Zero, "Unrelated stone cannot replace the specified wood.");
            Assert.That(Supply(world).Inventory.Count("stone"), Is.EqualTo(4));
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", Materials), Is.True);
            Until(world, () => Site(world).Consumed("wood") > 0 && Site(world).WorkDone < Site(world).WorkRequired,
                "Repair did not reach partially consumed work.");
            int consumed = Site(world).Consumed("wood");
            double work = Site(world).WorkDone;
            var invalid = ResidentNeedTests.Save(world);
            invalid.construction.sites.Single().stock = new[] { new SavedFacilityStack { item = "stone", count = 1 } };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out error), Is.False,
                "A repair checkpoint must reject cargo outside its construction specification.");
            Assert.That(Site(world).Consumed("wood"), Is.EqualTo(consumed));
            world = FireWorldTests.Reload(world);
            Assert.That(Site(world).WorkDone, Is.EqualTo(work).Within(1e-8));
            Assert.That(Site(world).Consumed("wood"), Is.EqualTo(consumed));
            Until(world, () => !Read(world).UnderMaintenance, "Loaded repair did not complete.");
            Assert.That(Read(world).Durability, Is.EqualTo(damaged.Definition.Durability.Capacity).Within(1e-8));
            Assert.That(Physical(world, "wood"), Is.EqualTo(Materials - expected));
            Assert.That(Records(world, "수리 ·"), Is.EqualTo(1));
            world = FireWorldTests.Reload(world); Tick(world, 20);
            Assert.That(Physical(world, "wood"), Is.EqualTo(Materials - expected));
            Assert.That(Records(world, "수리 ·"), Is.EqualTo(1));
        }

        [Test]
        public static void RepairCompletionKeepsTheSameFacilityRestockCargoAndReservation()
        {
            var world = Create(); DamageAndExtinguish(world);
            var damaged = Read(world);
            double damageFraction = (damaged.Definition.Durability.Capacity - damaged.Durability) / damaged.Definition.Durability.Capacity;
            int repairCost = (int)Math.Ceiling(Materials * damageFraction);
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", Materials), Is.True);
            Assert.That(world.Construction.TryRequestRepair(Cabinet, out var error), Is.True, error);
            Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Construction, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Hauling, 1), Is.True);

            // Stop the repairer within two observed labour steps of completion. Pausing deliberately releases
            // that worker's assignment; the already accepted site progress and delivered materials remain.
            bool prepared = false;
            for (int i = 0; i < 1800 && !prepared; i++)
            {
                double before = Site(world).WorkDone;
                Tick(world, 1);
                Assert.That(Read(world).UnderMaintenance, Is.True, "The fixture completed before its last labour steps could be observed.");
                var site = Site(world);
                double accepted = site.WorkDone - before;
                prepared = accepted > 0 && site.WorkRequired - site.WorkDone <= 2 * accepted + 1e-8;
            }
            Assert.That(prepared, Is.True, "Repair did not reach the intended concurrent-delivery setup.\n" + Describe(world));
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
            double retainedWork = Site(world).WorkDone;
            Assert.That(Site(world).RemainingNeed("wood"), Is.Zero);

            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "stone", 4), Is.True);
            Assert.That(world.Facilities.TryRequestStock(Cabinet, "stone", 2), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(FireWorldTests.Other, ResidentWorkKinds.Hauling, 1), Is.True);
            Until(world, () => world.Construction.Workforce.WorkerSnapshots.Any(actor =>
                actor.Id == FireWorldTests.Other && actor.Stage == ConstructionWorkerStage.ToRestockDestination &&
                actor.SiteId == Cabinet && actor.Item == "stone" && actor.Bag.Count("stone") == 2),
                "The second resident did not collect the actual facility replenishment cargo.");
            var promised = world.Construction.Workforce.WorkerSnapshots.Single(actor => actor.Id == FireWorldTests.Other);
            Assert.That(promised.Paused, Is.False);
            Assert.That(promised.SourceId, Is.EqualTo(FireWorldTests.Stock));
            Assert.That(promised.Units, Is.EqualTo(2));
            Assert.That(Site(world).WorkDone, Is.EqualTo(retainedWork));
            Assert.That(Read(world).Inventory.Count("stone"), Is.Zero);
            Assert.That(Supply(world).Inventory.Count("stone"), Is.EqualTo(2));

            // The porter keeps moving. Only the repairer resumes, beside the nearly finished site.
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, false), Is.True);
            Until(world, () => !Read(world).UnderMaintenance, "The original repairer did not finish the remaining labour.");
            var retained = world.Construction.Workforce.WorkerSnapshots.Single(actor => actor.Id == FireWorldTests.Other);
            Assert.That(retained.Stage, Is.EqualTo(ConstructionWorkerStage.ToRestockDestination),
                "Finishing a construction project must preserve this facility's separate replenishment destination.");
            Assert.That(retained.SiteId, Is.EqualTo(promised.SiteId));
            Assert.That(retained.SourceId, Is.EqualTo(promised.SourceId));
            Assert.That(retained.Item, Is.EqualTo(promised.Item));
            Assert.That(retained.Units, Is.EqualTo(promised.Units));
            Assert.That(retained.Bag.Count("stone"), Is.EqualTo(2));
            Assert.That(Read(world).Inventory.Count("stone"), Is.Zero);
            Assert.That(Supply(world).Inventory.Count("stone"), Is.EqualTo(2));
            Assert.That(Supply(world).Inventory.Available("stone"), Is.EqualTo(2));
            Assert.That(world.Facilities.RequestedStock(Cabinet, "stone"), Is.EqualTo(2));
            Assert.That(Read(world).Durability, Is.EqualTo(damaged.Definition.Durability.Capacity).Within(1e-8));
            Assert.That(Physical(world, "wood"), Is.EqualTo(Materials - repairCost));
            Assert.That(Physical(world, "stone"), Is.EqualTo(4));
            Assert.That(Records(world, "수리 ·"), Is.EqualTo(1));

            Until(world, () => Read(world).Inventory.Count("stone") == 2 &&
                world.Construction.Workforce.WorkerSnapshots.All(actor => actor.Bag.Count("stone") == 0),
                "The preserved replenishment promise did not deliver its original physical cargo.");
            Assert.That(Supply(world).Inventory.Count("stone"), Is.EqualTo(2));
            Assert.That(Physical(world, "stone"), Is.EqualTo(4));
            Assert.That(Records(world, "수리 ·"), Is.EqualTo(1));
        }

        [Test]
        public static void CancellationBeforeAndAfterPickupReturnsOnlyPhysicalUnconsumedStock()
        {
            foreach (bool pickedUp in new[] { false, true })
            {
                var world = Create(); DamageAndExtinguish(world);
                double damage = Read(world).Durability;
                Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", Materials), Is.True);
                Assert.That(world.Construction.TryRequestRepair(Cabinet, out var error), Is.True, error);
                string id = Site(world).Id;
                Work(world, true);
                Until(world, () => pickedUp ? CarriedWood(world) > 0 :
                    Supply(world).Inventory.Available("wood") < Materials, "No actual construction stock claim/pickup.");
                Assert.That(world.Construction.TryRequestRepair(Cabinet, out error), Is.False);
                Assert.That(Physical(world, "wood"), Is.EqualTo(Materials));
                Assert.That(world.Construction.TryCancel(id, out error), Is.True, error);
                Assert.That(world.Construction.TryCancel(id, out error), Is.False);
                Assert.That(Read(world).Durability, Is.EqualTo(damage));
                Assert.That(Read(world).UnderMaintenance, Is.False);
                Assert.That(Physical(world, "wood"), Is.EqualTo(Materials));
                world = FireWorldTests.Reload(world);
                Until(world, () => CarriedWood(world) == 0 && world.Construction.SiteSnapshots.Count == 0,
                    "Cancelled repair cargo was not returned after load.");
                Assert.That(Physical(world, "wood"), Is.EqualTo(Materials));
                Assert.That(Supply(world).Inventory.Available("wood"), Is.EqualTo(Supply(world).Inventory.Count("wood")));
                Assert.That(Records(world, "수리 ·"), Is.Zero);
            }
        }

        [Test]
        public static void CancellingPartiallyConsumedRepairPreservesDamageAndConsumedCost()
        {
            var world = Create(); DamageAndExtinguish(world);
            double damage = Read(world).Durability;
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", Materials), Is.True);
            Assert.That(world.Construction.TryRequestRepair(Cabinet, out var error), Is.True, error);
            Work(world, true);
            Until(world, () => Site(world).Consumed("wood") > 0 && Site(world).WorkDone < Site(world).WorkRequired,
                "Repair did not consume its first physical material.");
            int consumed = Site(world).Consumed("wood");
            Assert.That(world.Construction.TryCancel(Site(world).Id, out error), Is.True, error);
            world = FireWorldTests.Reload(world);
            Until(world, () => world.Construction.SiteSnapshots.Count == 0 && CarriedWood(world) == 0,
                "Partially completed repair did not recover unused cargo.");
            Assert.That(Physical(world, "wood"), Is.EqualTo(Materials - consumed));
            Assert.That(Read(world).Durability, Is.EqualTo(damage));
            Assert.That(Records(world, "수리 ·"), Is.Zero);
        }

        [Test]
        public static void AutomaticRepairKeepsAuthoredPriorityAndSelectsHigherPriorityWork()
        {
            const string high = "maintenance-priority";
            var world = Create(); DamageAndExtinguish(world);
            FireSafetyWorldTests.Place(world, high, CabinetType, 16);
            // The second fire needs a real nearby water source before its twelve fuel units expire.
            Assert.That(world.Construction.TryAddSupply("maintenance-east-water", new CellCoord(14, 0), 16, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("maintenance-east-water", FireWorldTests.Water, 8), Is.True);
            DamageAndExtinguish(world, high);
            Assert.That(world.Facilities.TryConfigureRepair(Cabinet, true, 4, out error), Is.True, error);
            Assert.That(world.Facilities.TryConfigureRepair(high, true, 1, out error), Is.True, error);
            Tick(world, 2);
            Assert.That(world.Construction.SiteSnapshots.Count, Is.EqualTo(2));
            Tick(world, 20);
            Assert.That(world.Construction.SiteSnapshots.Count, Is.EqualTo(2), "Repeated evaluation must retain one project per facility.");
            world = FireWorldTests.Reload(world);
            Assert.That(Read(world).AutomaticRepair, Is.True);
            Assert.That(Read(world).RepairPriority, Is.EqualTo(4));
            Assert.That(Read(world, high).RepairPriority, Is.EqualTo(1));
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", Materials), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Construction, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Hauling, 1), Is.True);
            Until(world, () => world.Construction.SiteSnapshots.Any(site => site.WorkDone > 0), "No automatic repair began work.");
            Assert.That(Site(world, high).WorkDone, Is.GreaterThan(0));
            Assert.That(Site(world).WorkDone, Is.Zero, "The same construction worker must choose the facility's higher repair priority.");
        }

        [Test]
        public static void RebuildPreservesWarehouseStockFluidSettingsAndIdentityThroughJson()
        {
            var world = Create(.01);
            Assert.That(world.Facilities.TryDepositItem(Cabinet, "stone", 3), Is.True);
            Assert.That(world.Facilities.TryFillFluid(Cabinet, "water", 4), Is.True);
            Assert.That(world.Facilities.TryConfigureRepair(Cabinet, false, 3, out var error), Is.True, error);
            Ruin(world);
            var ruined = Read(world);
            Assert.That(world.Construction.TryRequestRepair(Cabinet, out error), Is.False);
            Assert.That(world.Construction.TryRequestRebuild(Cabinet, out error), Is.True, error);
            Assert.That(Site(world).Kind, Is.EqualTo(ConstructionProjectKind.Rebuild));
            Assert.That(Site(world).WorkRequired, Is.GreaterThan(BuildSeconds), "Rebuilding includes rubble preparation and full construction.");
            Assert.That(Site(world).RemainingNeed("wood"), Is.EqualTo(Materials));
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", Materials), Is.True);
            Work(world, true);
            Until(world, () => Site(world).Consumed("wood") > 0, "Rebuild did not enter actual material consumption.");
            world = FireWorldTests.Reload(world);
            Assert.That(Read(world).Inventory.Count("stone"), Is.EqualTo(3));
            Assert.That(Read(world).FluidUnits, Is.EqualTo(4));
            Until(world, () => !Read(world).Ruined && !Read(world).UnderMaintenance, "Restored rebuild did not resume.");
            var rebuilt = Read(world);
            Assert.That(rebuilt.Id, Is.EqualTo(ruined.Id));
            Assert.That(rebuilt.Definition.Id, Is.EqualTo(ruined.Definition.Id));
            Assert.That(rebuilt.Cell, Is.EqualTo(ruined.Cell));
            Assert.That(rebuilt.Rotation, Is.EqualTo(ruined.Rotation));
            Assert.That(rebuilt.Inventory.Count("stone"), Is.EqualTo(3));
            Assert.That(rebuilt.FluidKind, Is.EqualTo("water"));
            Assert.That(rebuilt.FluidUnits, Is.EqualTo(4));
            Assert.That(rebuilt.RepairPriority, Is.EqualTo(3));
            Assert.That(rebuilt.AutomaticRepair, Is.False);
            Assert.That(Physical(world, "wood"), Is.Zero);
            Assert.That(Records(world, "재건 ·"), Is.EqualTo(1));
            world = FireWorldTests.Reload(world); Tick(world, 20);
            Assert.That(Read(world).Inventory.Count("stone"), Is.EqualTo(3));
            Assert.That(Read(world).FluidUnits, Is.EqualTo(4));
            Assert.That(Records(world, "재건 ·"), Is.EqualTo(1));
        }

        [Test]
        public static void RebuiltGeneratorRestoresItsActualConnectedConsumer()
        {
            const string lamp = "maintenance-lamp";
            var world = Create(.01);
            FireSafetyWorldTests.Place(world, Generator, GeneratorType, 6);
            FireSafetyWorldTests.Place(world, lamp, "lamp", 7);
            Tick(world, 1);
            Assert.That(Read(world, lamp).PowerFraction, Is.EqualTo(1));
            Ruin(world, Generator);
            Assert.That(Read(world, lamp).PowerFraction, Is.Zero);
            Assert.That(world.Construction.TryRequestRebuild(Generator, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", Materials), Is.True);
            Work(world, true);
            Until(world, () => Site(world, Generator).WorkDone > 0, "Generator rebuild did not start.");
            world = FireWorldTests.Reload(world);
            Until(world, () => !Read(world, Generator).Ruined && !Read(world, Generator).UnderMaintenance, "Generator rebuild did not finish.");
            Tick(world, 1);
            Assert.That(Read(world, lamp).PowerFraction, Is.EqualTo(1));
            Assert.That(Records(world, "재건 ·"), Is.EqualTo(1));
        }

        [Test]
        public static void IndividualRuinStockBlocksDemolitionAndKeepsItsIdentityAcrossRebuild()
        {
            var world = Create(.01);
            Assert.That(world.TryCreateIndividualItemForSetup(Cabinet, EquipmentWorldTests.Shirt, out var instance), Is.True);
            Ruin(world);
            Assert.That(world.Construction.TryRequestDemolition(Cabinet, out var error), Is.False);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            world = FireWorldTests.Reload(world);
            Assert.That(world.IndividualItems.TryRead(instance, out var savedItem), Is.True);
            Assert.That(savedItem.Container, Is.EqualTo(IndividualContainerKey.Facility(Cabinet)));
            Assert.That(Read(world).Inventory.IndividualCount, Is.EqualTo(1));
            Assert.That(world.Construction.TryRequestRebuild(Cabinet, out error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, "wood", Materials), Is.True);
            Work(world, true);
            Until(world, () => !Read(world).Ruined && !Read(world).UnderMaintenance, "Warehouse containing an individual item did not rebuild.");
            Assert.That(world.IndividualItems.TryRead(instance, out var rebuiltItem), Is.True);
            Assert.That(rebuiltItem.Container, Is.EqualTo(savedItem.Container));
            Assert.That(Read(world).Inventory.IndividualCount, Is.EqualTo(1));
            Assert.That(world.Equipment.TryRequestEquip(ResidentNeedTests.Person, instance, out error), Is.True, error);
            Until(world, () => world.EquipmentQuery.ReadLoadout(ResidentNeedTests.Person).Any(item => item.Instance == instance),
                "The rebuilt warehouse did not expose its preserved physical equipment to the actual resident.");
            Assert.That(world.IndividualItems.TryRead(instance, out var carried), Is.True);
            Assert.That(carried.Container, Is.EqualTo(IndividualContainerKey.Character(ResidentNeedTests.Person)));
            Assert.That(Records(world, "재건 ·"), Is.EqualTo(1));
            Assert.That(Records(world, "잔해 철거 ·"), Is.Zero);
        }

        [Test]
        public static void DemolitionRejectsHotOrWetRubbleAndRecoversStockBeforeRemovalOnce()
        {
            var world = Create(.01);
            Assert.That(world.Facilities.TryDepositItem(Cabinet, "stone", 3), Is.True);
            Assert.That(world.Facilities.TryFillFluid(Cabinet, "water", 2), Is.True);
            FireSafetyWorldTests.Ignite(world, Cabinet); Tick(world, 1);
            Assert.That(Read(world).Ruined, Is.True);
            Assert.That(world.Construction.TryRequestDemolition(Cabinet, out var error), Is.False);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Until(world, () => world.Fire.TryRead(Cabinet, out var fire) && !fire.Burning, "Rubble did not cool.");
            Assert.That(world.Construction.TryRequestDemolition(Cabinet, out error), Is.False, "Fluid must be removed explicitly.");
            Assert.That(world.Facilities.TryDrainFluid(Cabinet, "water", 2), Is.True);
            Assert.That(world.Construction.TryRequestDemolition(Cabinet, out error), Is.True, error);
            Assert.That(Site(world).Kind, Is.EqualTo(ConstructionProjectKind.Demolish));
            Assert.That(world.Construction.TryRequestRebuild(Cabinet, out error), Is.False);
            Work(world, true);
            // Keep the recovered ground stock observable until the explicit hauling step below.
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Hauling, 0), Is.True);
            Until(world, () => Site(world).WorkDone > 0, "Demolition did not start.");
            Assert.That(world.Construction.TryCancel(Site(world).Id, out error), Is.True, error);
            Assert.That(Read(world).Inventory.Count("stone"), Is.EqualTo(3));
            Assert.That(Records(world, "잔해 철거 ·"), Is.Zero);
            world = FireWorldTests.Reload(world);
            Assert.That(world.Construction.TryRequestDemolition(Cabinet, out error), Is.True, error);
            Until(world, () => !world.Facilities.TryGetSnapshot(Cabinet, out _), "Demolition did not remove the emptied rubble.");
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count("stone")), Is.EqualTo(3),
                "The physical remainder must reach ground storage before its facility disappears.");
            Assert.That(Physical(world, "stone"), Is.EqualTo(3));
            Assert.That(Records(world, "잔해 철거 ·"), Is.EqualTo(1));
            world = FireWorldTests.Reload(world); Tick(world, 20);
            Assert.That(Physical(world, "stone"), Is.EqualTo(3));
            Assert.That(Records(world, "잔해 철거 ·"), Is.EqualTo(1));
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Hauling, 1), Is.True);
            Until(world, () => Supply(world).Inventory.Count("stone") == 3, "Existing ground hauling did not recover demolition stock.");
            Assert.That(Physical(world, "stone"), Is.EqualTo(3));
        }

        public static GridWorld Create(double capacity = 20)
        {
            var owned = new List<Object>();
            GridWorld world;
            try
            {
                world = FireWorldTests.Create(configureCatalog: catalog =>
                {
                    var list = catalog.FindProperty("facilities");
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var original = (FacilityBlueprintSO)list.GetArrayElementAtIndex(i).objectReferenceValue;
                        if (original.Id != CabinetType) continue;
                        var blueprint = Copy(original); Configure(blueprint, CabinetType, false);
                        list.GetArrayElementAtIndex(i).objectReferenceValue = blueprint;
                        var generator = Copy(original); Configure(generator, GeneratorType, true);
                        int slot = list.arraySize++;
                        list.GetArrayElementAtIndex(slot).objectReferenceValue = generator;
                        return;
                    }
                    Assert.Fail("Missing authored combustible warehouse blueprint.");

                    T Copy<T>(T source) where T : Object
                    { var copy = Object.Instantiate(source); owned.Add(copy); return copy; }
                    void Configure(FacilityBlueprintSO blueprint, string id, bool power)
                    {
                        using var data = new SerializedObject(blueprint);
                        data.FindProperty("id").stringValue = id;
                        data.FindProperty("buildSeconds").floatValue = (float)BuildSeconds;
                        data.FindProperty("materials").GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = Materials;
                        var features = data.FindProperty("features");
                        for (int n = 0; n < features.arraySize; n++)
                        {
                            var feature = (FacilityFeatureSO)features.GetArrayElementAtIndex(n).objectReferenceValue;
                            if (feature is FacilityInventorySO)
                            {
                                var copy = Copy(feature);
                                using var settings = new SerializedObject(copy);
                                settings.FindProperty("capacity").intValue = 128;
                                settings.FindProperty("fluidCapacity").intValue = 16;
                                settings.FindProperty("offersHauling").boolValue = !power;
                                settings.ApplyModifiedPropertiesWithoutUndo();
                                features.GetArrayElementAtIndex(n).objectReferenceValue = copy;
                            }
                            else if (feature.GetType().Name == "FacilityDurabilitySO")
                            {
                                var copy = Copy(feature);
                                using var settings = new SerializedObject(copy);
                                settings.FindProperty("capacity").doubleValue = capacity;
                                settings.FindProperty("fireDamagePerFuel").doubleValue = 1;
                                settings.ApplyModifiedPropertiesWithoutUndo();
                                features.GetArrayElementAtIndex(n).objectReferenceValue = copy;
                            }
                            else if (feature is FacilityCombustibleSO)
                            {
                                var copy = Copy(feature);
                                using var settings = new SerializedObject(copy);
                                var material = Copy((CombustionProfileSO)settings.FindProperty("material").objectReferenceValue);
                                using (var values = new SerializedObject(material))
                                {
                                    values.FindProperty("fuel").doubleValue = 12;
                                    values.FindProperty("burnPerSecond").doubleValue = 1;
                                    values.FindProperty("heatPerFuel").doubleValue = 0;
                                    values.FindProperty("smokePerFuel").doubleValue = 0;
                                    values.ApplyModifiedPropertiesWithoutUndo();
                                }
                                settings.FindProperty("material").objectReferenceValue = material;
                                settings.ApplyModifiedPropertiesWithoutUndo();
                                features.GetArrayElementAtIndex(n).objectReferenceValue = copy;
                            }
                        }
                        if (power)
                        {
                            var source = ScriptableObject.CreateInstance<FacilityPowerSO>(); owned.Add(source);
                            using (var settings = new SerializedObject(source))
                            { settings.FindProperty("generation").intValue = 8; settings.ApplyModifiedPropertiesWithoutUndo(); }
                            int slot = features.arraySize++;
                            features.GetArrayElementAtIndex(slot).objectReferenceValue = source;
                        }
                        data.ApplyModifiedPropertiesWithoutUndo();
                    }
                });
            }
            finally { foreach (var asset in owned) Object.DestroyImmediate(asset); }
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                foreach (var kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(actor.Id, kind, 0), Is.True);
            FireSafetyWorldTests.Place(world, Cabinet, CabinetType, 10);
            return world;
        }

        public static void DamageAndExtinguish(GridWorld world, string id = Cabinet)
        {
            int before = FireWorldTests.PhysicalWater(world);
            FireSafetyWorldTests.Ignite(world, id);
            Tick(world, 15);
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Firefighting, 1), Is.True);
            Until(world, () => world.Fire.TryRead(id, out var fire) && !fire.Burning, "Actual resident water suppression did not finish.");
            Assert.That(FireWorldTests.PhysicalWater(world), Is.LessThan(before),
                "The fire ended without consuming physical suppression water.\n" + Describe(world));
            Assert.That(Read(world, id).Ruined, Is.False);
            Assert.That(Read(world, id).Durability, Is.LessThan(Read(world, id).Definition.Durability.Capacity));
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Firefighting, 0), Is.True);
        }
        public static void Ruin(GridWorld world, string id = Cabinet)
        {
            FireSafetyWorldTests.Ignite(world, id); Tick(world, 1);
            Assert.That(Read(world, id).Ruined, Is.True);
            Until(world, () => world.Fire.TryRead(id, out var fire) && !fire.Burning, "Ruined facility did not consume its remaining fuel.");
        }
        private static FacilitySnapshot Read(GridWorld world, string id = Cabinet) => FireSafetyWorldTests.Read(world, id);
        private static ConstructionSiteSnapshot Site(GridWorld world, string facility = Cabinet)
        {
            var cell = Read(world, facility).Cell;
            return world.Construction.SiteSnapshots.Single(site => !site.IsCancelled && site.Cell == cell);
        }
        private static ConstructionSupplySnapshot Supply(GridWorld world) =>
            world.Construction.SupplySnapshots.Single(source => source.Id == FireWorldTests.Stock);
        private static int CarriedWood(GridWorld world) => world.Construction.Workforce.WorkerSnapshots.Sum(actor => actor.Bag.Count("wood"));
        private static int Physical(GridWorld world, string item) =>
            world.Facilities.Snapshots.Sum(node => node.Inventory.Count(item)) +
            world.Construction.SupplySnapshots.Where(source => !world.Facilities.Contains(source.Id)).Sum(source => source.Inventory.Count(item)) +
            world.Construction.Workforce.WorkerSnapshots.Sum(actor => actor.Bag.Count(item)) +
            world.Construction.SiteSnapshots.Sum(site => site.Delivered.Count(item)) +
            world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(item));
        private static int Records(GridWorld world, string prefix) => world.Construction.Workforce.WorkerSnapshots.Sum(actor =>
            world.Residents.GetRecentActivity(actor.Id).Where(entry => entry.Description.Contains(prefix)).Sum(entry => entry.Count));
        public static void Work(GridWorld world, bool enabled)
        {
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
            {
                // Construction permits labour; Hauling separately permits delivery and cancelled-site recovery.
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Construction, enabled ? 1 : 0), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(actor.Id, ResidentWorkKinds.Hauling, enabled ? 1 : 0), Is.True);
            }
        }
        private static void Tick(GridWorld world, int ticks) => FireSafetyWorldTests.Tick(world, ticks);
        private static void Until(GridWorld world, Func<bool> done, string error)
        {
            try { FireWorldTests.AdvanceUntil(world, done, error); }
            catch (AssertionException)
            { Assert.Fail(error + "\n" + Describe(world)); }
        }
        private static string Describe(GridWorld world)
        {
            var text = new StringBuilder();
            foreach (var site in world.Construction.SiteSnapshots)
            {
                text.Append("site ").Append(site.Id).Append(' ').Append(site.Kind)
                    .Append(" cancelled=").Append(site.IsCancelled).Append(" work=").Append(site.WorkDone)
                    .Append('/').Append(site.WorkRequired).Append(" delivered=").Append(Inventory(site.Delivered));
                foreach (var item in site.MaterialItems)
                    text.Append(' ').Append(item).Append(" need=").Append(site.RemainingNeed(item))
                        .Append(" consumed=").Append(site.Consumed(item));
                text.AppendLine();
            }
            foreach (var actor in world.Construction.Workforce.WorkerSnapshots)
            {
                text.Append("worker ").Append(actor.Id).Append(' ').Append(actor.Stage).Append(" cell=").Append(actor.Cell)
                    .Append(" bag=").Append(Inventory(actor.Bag)).Append(" site=").Append(actor.SiteId)
                    .Append(" source=").Append(actor.SourceId).Append(" item=").Append(actor.Item).Append(" units=").Append(actor.Units);
                if (world.Residents.TryRead(actor.Id, out var resident))
                    text.Append(" action=").Append(resident.Action).Append(" target=").Append(resident.TargetId);
                foreach (var need in new[] { "need:hunger", "need:thirst", "need:sleep" })
                    if (world.Residents.TryReadNeed(actor.Id, need, out double value)) text.Append(' ').Append(need).Append('=').Append(value);
                text.AppendLine();
            }
            foreach (var source in world.Construction.SupplySnapshots)
                text.Append("supply ").Append(source.Id).Append(" cell=").Append(source.Cell)
                    .Append(" stock=").Append(Inventory(source.Inventory)).AppendLine();
            for (int i = 0; i < world.Fire.Count; i++)
            {
                var fire = world.Fire.ReadAt(i);
                text.Append("fire ").Append(fire.Id).Append(" fuel=").Append(fire.Fuel)
                    .Append(" intensity=").Append(fire.Intensity).AppendLine();
            }
            return text.ToString();
        }
        private static string Inventory(InventorySnapshot inventory)
        {
            var stacks = new string[inventory.StackCount];
            for (int i = 0; i < stacks.Length; i++)
            {
                var stack = inventory.GetStack(i);
                stacks[i] = stack.Item + ":" + stack.Count + " available=" + stack.Available;
            }
            return "[" + string.Join(",", stacks) + "]";
        }
    }
}
