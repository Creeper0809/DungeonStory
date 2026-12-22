using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class EquipmentWorldTests
    {
        public const string Actor = "equipment-worker", Other = "equipment-other", Storage = "equipment-stock";
        public const string Shirt = "equipment-item:clothing:shirt";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static GridWorld Create() => CreateWithBounds(16, 3);
        public static GridWorld CreateWithBounds(int width, int height, string storageDefinition = null)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior));
            // This fixture needs the ordinary, unrestricted warehouse, not the first
            // dispatch-capable definition (which may be the ration-only dungeon core).
            var storage = world.Facilities.Definitions.Single(d => d.Id == (storageDefinition ?? "warehouse"));
            Assert.That(world.Facilities.TryPlaceForSetup(Storage, storage.Id, new CellCoord(12, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.TryAdd(Actor, new CellCoord(0, 0), 32), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(Other, new CellCoord(0, 0), 32), Is.True);
            Assert.That(world.Residents.TryEnroll(Actor), Is.True);
            Assert.That(world.Residents.TryEnroll(Other), Is.True);
            return world;
        }

        public static string CreateShirt(GridWorld world)
        {
            Assert.That(world.TryCreateIndividualItemForSetup(Storage, Shirt, out var id), Is.True);
            return id;
        }
        [Test]
        public static void LosingEars_DoesNotRedirectHitsOutsideTheHead()
        {
            var world = Create();
            // Compare the same actor: independently generated residents may have different torso organs.
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var copy, out var reason), Is.True, reason);
            Assert.That(copy.Bodies.TrySever(Actor, "ear:left"), Is.True);
            Assert.That(copy.Bodies.TrySever(Actor, "ear:right"), Is.True);
            bool earHit = false, otherHit = false;
            for (uint seed = 0; seed < 256 && !(earHit && otherHit); seed++)
            {
                Assert.That(world.TryApplyCombatHitForSetup(Actor, seed, .005, out var intact), Is.True);
                Assert.That(copy.TryApplyCombatHitForSetup(Actor, seed, .005, out var missing), Is.True);
                bool ear = intact.Id == "ear:left" || intact.Id == "ear:right";
                Assert.That(missing.Id, Is.EqualTo(ear ? "head" : intact.Id));
                earHit |= ear;
                otherHit |= missing.Id != "head";
            }
            Assert.That(earHit && otherHit, Is.True);
        }

        [Test]
        public static void EarGuard_OnlyShieldsWornEar()
        {
            var world = Create();
            Assert.That(world.TryGrantStartingEquipmentForSetup(Actor, new[] { "equipment-item:armor:ear-guard" }), Is.True);
            var slot = world.EquipmentQuery.ReadLoadout(Actor).Single().Bindings.Single().Slot;
            Assert.That(slot, Is.EqualTo("ear:left"));
            bool covered = false, bare = false;
            for (uint seed = 0; seed < 256 && !(covered && bare); seed++)
            {
                Assert.That(world.TryApplyCombatHitForSetup(Other, seed, .005, out var exposed), Is.True);
                if (exposed.Id != "ear:left" && exposed.Id != "ear:right") continue;
                Assert.That(world.TryApplyCombatHitForSetup(Actor, seed, .005, out var hit), Is.True);
                Assert.That(hit.Id, Is.EqualTo(exposed.Id));
                if (hit.Id == slot)
                {
                    Assert.That(hit.Health, Is.GreaterThan(exposed.Health));
                    covered = true;
                }
                else
                {
                    Assert.That(hit.Health, Is.EqualTo(exposed.Health).Within(1e-6));
                    bare = true;
                }
            }
            Assert.That(covered && bare, Is.True, "Expected a hit on each ear.");
        }

        [Test]
        public static void PairedEars_HearingAndMountsFollowEachSurvivingSide()
        {
            const string left = "ear:left", right = "ear:right", hearing = "capacity:auditory-sensing";
            const string guard = "equipment-item:armor:ear-guard", ring = "equipment-item:accessory:earring";
            var world = Create();
            double Hearing()
            {
                Assert.That(world.Bodies.TryReadCapacity(Actor, hearing, out var value), Is.True);
                return value;
            }
            Assert.That(Hearing(), Is.EqualTo(1).Within(1e-6));
            Assert.That(world.Bodies.TryReadPart(Actor, left, out var ear), Is.True);
            Assert.That(ear.ParentId, Is.EqualTo("head"));
            Assert.That(world.Bodies.TryInjure(Actor, left, ear.MaxHealth / 2), Is.True);
            Assert.That(Hearing(), Is.EqualTo(.75).Within(1e-6));
            Assert.That(world.Bodies.TryTreat(Actor, left, ear.MaxHealth / 2), Is.True);
            Assert.That(Hearing(), Is.EqualTo(1).Within(1e-6));
            var sound = new DungeonStory.World.Expeditions.AssaultNoise(hearing, 3);
            var sentry = new CellCoord(4, 0);
            var approach = new CellCoord(2, 0);
            Assert.That(sound.IsAudible(sentry, approach, Hearing()), Is.True);
            Assert.That(world.Bodies.TrySever(Actor, left), Is.True);
            Assert.That(Hearing(), Is.EqualTo(.5).Within(1e-6));
            Assert.That(sound.IsAudible(sentry, approach, Hearing()), Is.False);
            Assert.That(sound.IsAudible(sentry, new CellCoord(3, 0), Hearing()), Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(Actor, new[] { guard }), Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(Other, new[] { guard, ring }), Is.True);
            Assert.That(world.TryCreateIndividualItemForSetup(Storage, ring, out var extra), Is.True);
            Assert.That(world.Equipment.TryRequestEquip(Actor, extra, out _), Is.False);
            Assert.That(Read(world, extra).Reserved, Is.False);
            world = Reload(world);
            Assert.That(world.Bodies.TryReadPart(Actor, left, out var gone) && gone.Missing, Is.True);
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Single().Bindings.Single().Slot, Is.EqualTo(right));
            Assert.That(world.EquipmentQuery.ReadLoadout(Other).Select(i => i.Bindings.Single().Slot), Is.EquivalentTo(new[] { left, right }));
            Assert.That(Hearing(), Is.EqualTo(.5).Within(1e-6));
            Assert.That(world.Bodies.TrySever(Actor, right), Is.True);
            Assert.That(Hearing(), Is.Zero);
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Single().Usable, Is.False);
            Assert.That(world.Equipment.TryUnequip(Actor, world.EquipmentQuery.ReadLoadout(Actor).Single().Instance, out _), Is.True);
            Assert.That(world.EquipmentQuery.EvaluateEquip(Actor, extra).Allowed, Is.False);
        }

        [Test]
        public static void SpeciesAnatomy_TailArmorOnlyProtectsAnExistingTail()
        {
            const string guard = "equipment-item:armor:tail-guard", tail = "tail", human = "visitor-without-tail";
            var world = Create();
            var origin = new DungeonStory.World.Residents.CharacterOriginProfile(17,
                Array.Empty<DungeonStory.World.Residents.InitialProficiency>(), human, "human");
            Assert.That(world.Construction.Workforce.TryAdd(human, new CellCoord(2, 0), 32, origin: origin), Is.True);
            Assert.That(world.Residents.TryEnroll(human), Is.True);
            Assert.That(world.Bodies.TryReadPart(human, tail, out _), Is.False);
            Assert.That(world.Bodies.TryReadPart(Actor, tail, out var start), Is.True);
            Assert.That(start.Missing, Is.False);
            Assert.That(world.Bodies.TryInjure(Actor, "hand:left", 4), Is.True);
            Assert.That(world.Bodies.TryReadPart(Actor, "hand:left", out var hand), Is.True);
            // Unmodified tissue is absent from the sparse save, including pre-extension bodies.
            world = Reload(world);
            Assert.That(world.Bodies.TryReadPart(Actor, tail, out var healthy), Is.True);
            Assert.That(healthy.Health, Is.EqualTo(start.MaxHealth));
            Assert.That(world.Bodies.TryReadPart(Actor, hand.Id, out var restoredHand), Is.True);
            Assert.That(restoredHand.Health, Is.EqualTo(hand.Health));
            Assert.That(world.Bodies.TryReadPart(human, tail, out _), Is.False);
            Assert.That(world.TryCreateIndividualItemForSetup(Storage, guard, out var candidate), Is.True);
            Assert.That(world.EquipmentQuery.EvaluateEquip(human, candidate).Allowed, Is.False);
            Assert.That(world.Equipment.TryRequestEquip(human, candidate, out _), Is.False);
            Assert.That(Read(world, candidate).Reserved, Is.False);
            Assert.That(world.EquipmentQuery.EvaluateEquip(Actor, candidate).Allowed, Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(Actor, new[] { "equipment-item:armor:cuirass", guard }), Is.True);
            var item = world.EquipmentQuery.ReadLoadout(Actor).Single(i => i.Definition.Item == guard);
            Assert.That(item.Bindings.Single().Slot, Is.EqualTo(tail));
            bool testedTail = false;
            for (uint seed = 0; seed < 256 && !testedTail; seed++)
            {
                Assert.That(world.TryApplyCombatHitForSetup(Other, seed, .005, out var exposed), Is.True);
                if (exposed.Id != tail) continue;
                Assert.That(world.TryApplyCombatHitForSetup(Actor, seed, .005, out var protectedPart), Is.True);
                Assert.That(protectedPart.Id, Is.EqualTo(tail));
                Assert.That(protectedPart.Health, Is.GreaterThan(exposed.Health));
                Assert.That(protectedPart.Health, Is.LessThan(start.MaxHealth));
                testedTail = true;
            }
            Assert.That(testedTail, Is.True, "No tail hit among surviving tissue");
            Assert.That(world.Bodies.TryReadPart(Actor, tail, out var injured), Is.True);
            world = Reload(world);
            Assert.That(world.Bodies.TryReadPart(Actor, tail, out var restored), Is.True);
            Assert.That(restored.Health, Is.EqualTo(injured.Health).Within(.00001));
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Single(i => i.Instance == item.Instance)
                .Bindings.Single().Slot, Is.EqualTo(tail));
            Assert.That(world.Bodies.TrySever(Other, tail), Is.True);
            Assert.That(world.EquipmentQuery.EvaluateEquip(Other, candidate).Allowed, Is.False);
            world = Reload(world);
            Assert.That(world.Bodies.TryReadPart(Other, tail, out var gone) && gone.Missing, Is.True);
            Assert.That(world.EquipmentQuery.EvaluateEquip(Other, candidate).Allowed, Is.False);
        }

        [Test]
        public static void TailGuard_CancelAndRetryRecordsOnlyTheCompletedEquip()
        {
            var world = Create();
            Assert.That(world.TryCreateIndividualItemForSetup(Storage, "equipment-item:armor:tail-guard", out var guard), Is.True);
            Assert.That(world.Equipment.TryRequestEquip(Actor, guard, out var reason), Is.True, reason);
            Assert.That(world.Equipment.TryCancelEquipOrder(Actor, out reason), Is.True, reason);
            Assert.That(EquipmentLogs(world), Is.Zero);
            Assert.That(world.Equipment.TryRequestEquip(Actor, guard, out reason), Is.True, reason);
            Advance(world, () => !world.EquipmentQuery.TryReadTask(Actor, out _));
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Single().Instance, Is.EqualTo(guard));
            Assert.That(EquipmentLogs(world), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Single().Bindings.Single().Slot, Is.EqualTo("tail"));
            Assert.That(EquipmentLogs(world), Is.EqualTo(1));
        }

        [Test]
        public static void CarriedGear_UsesCatalogMassOnceWhetherWornOrStored()
        {
            var world = Create();
            long Carried()
            {
                Assert.That(world.Construction.Workforce.TryReadCarryLoad(Actor, out var grams, out _), Is.True);
                return grams;
            }

            long original = Carried();
            int unit = world.Facilities.GetItemMassGrams(Shirt);
            Assert.That(unit, Is.Positive);
            Assert.Throws<ArgumentException>(() => world.Facilities.GetItemMassGrams("invalid:missing-item"));
            Assert.That(world.TryGrantStartingEquipmentForSetup(Actor, new[] { Shirt }), Is.True);
            var shirt = world.EquipmentQuery.ReadLoadout(Actor).Single();
            Assert.That(Carried(), Is.EqualTo(original + unit));
            Assert.That(world.Equipment.TryUnequip(Actor, shirt.Instance, out var reason), Is.True, reason);
            Assert.That(Carried(), Is.EqualTo(original + unit));
            Assert.That(Read(world, shirt.Instance).Container, Is.EqualTo(IndividualContainerKey.Character(Actor)));
        }

        [Test]
        public static void WornResident_DepartsReloadsAndReturns_WithTheSamePhysicalOutfit()
        {
            var world = ExpeditionContractTests.CreateWorld(); var actor = ExpeditionContractTests.ScoutCompany[0];
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor, new[] { Shirt }), Is.True);
            var id = world.EquipmentQuery.ReadLoadout(actor).Single().Instance;
            Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort, ExpeditionContractTests.ScoutCompany,
                DungeonStory.World.Expeditions.ExpeditionMode.Direct, out var reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Any(w => w.Id == actor), Is.False);
            world = Reload(world);
            Assert.That(world.EquipmentQuery.ReadLoadout(actor).Single().Instance, Is.EqualTo(id));
            Assert.That(world.IndividualItems.TryRead(id, out var item) && item.Container == IndividualContainerKey.Character(actor), Is.True);
            Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            Advance(world, () => world.Campaign.Phase == DungeonStory.World.Expeditions.ExpeditionPhase.Home);
            world = Reload(world);
            Assert.That(world.EquipmentQuery.ReadLoadout(actor).Single().Instance, Is.EqualTo(id));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Any(w => w.Id == actor), Is.True);
        }
        [TestCase(false)]
        [TestCase(true)]
        public static void Replacement_AfterPickupAndJsonRestore_CancelsOrFinishesWithoutLosingEitherItem(bool cancel)
        {
            var world = Create(); var old = CreateShirt(world);
            Assert.That(world.Equipment.TryRequestEquip(Actor, old, out var reason), Is.True, reason);
            Advance(world, () => !world.EquipmentQuery.TryReadTask(Actor, out _));
            var next = CreateShirt(world);
            Assert.That(world.Equipment.TryRequestEquip(Actor, next, out reason, old), Is.True, reason);
            Advance(world, () => Read(world, next).Container == IndividualContainerKey.Character(Actor));
            Assert.That(world.EquipmentQuery.TryReadTask(Actor, out _), Is.True);
            world = Reload(world);
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Single().Instance, Is.EqualTo(old));
            if (cancel) Assert.That(world.Equipment.TryCancelEquipOrder(Actor, out reason), Is.True, reason);
            else Advance(world, () => !world.EquipmentQuery.TryReadTask(Actor, out _));
            world = Reload(world);
            AssertSinglePhysicalItem(world, old, IndividualContainerKey.Character(Actor));
            AssertSinglePhysicalItem(world, next, IndividualContainerKey.Character(Actor));
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Single().Instance, Is.EqualTo(cancel ? old : next));
            Assert.That(Read(world, old).Reserved, Is.EqualTo(cancel));
            Assert.That(Read(world, next).Reserved, Is.EqualTo(!cancel));
            Assert.That(EquipmentLogs(world), Is.EqualTo(cancel ? 1 : 2));
        }
        [Test]
        public static void UnsupportedEquipmentSaveIsRejectedAndCurrentCargoKeepsOnePhysicalIdentity()
        {
            var world = Create();
            var hands = new System.Collections.Generic.List<DungeonStory.World.Residents.BodyAttachmentPoint>();
            world.Bodies.CollectCompatibleAttachments(Actor, "attachment:hand", .25, hands);
            Assert.That(hands.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(world.Bodies.TryReadPart(Actor, hands[0].Slot, out var hand), Is.True);
            Assert.That(world.Bodies.TryInjure(Actor, hand.Id, hand.MaxHealth), Is.True);
            Assert.That(world.Bodies.TryReadPart(Actor, hands[1].Slot, out var otherHand), Is.True);
            Assert.That(world.Bodies.TryInjure(Actor, otherHand.Id, otherHand.MaxHealth), Is.True);
            var save = GridWorldPersistence.CaptureForSceneReload(world); save.version = 70;
            save.itemInstances = null; save.loadout = null;
            save.equipment = new[] { new SavedEquipment { character = Actor, items = new[] { "equipment-item:weapon:longsword" } } };
            save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(save));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out var reason), Is.False);
            Assert.That(reason, Does.Contain("version"));
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor), Is.Empty);
            Assert.That(world.TryGrantStartingEquipmentForSetup(Actor, save.equipment.Single().items), Is.True);
            var restored = Reload(world);
            var physical = new System.Collections.Generic.List<ItemInstanceView>();
            restored.IndividualItems.Collect(IndividualContainerKey.Character(Actor), physical);
            Assert.That(physical.Count, Is.EqualTo(1));
            Assert.That(physical[0].Item, Is.EqualTo("equipment-item:weapon:longsword"));
            Assert.That(restored.EquipmentQuery.ReadLoadout(Actor), Is.Empty);
            var id = physical[0].Id; restored = Reload(restored);
            Assert.That(restored.IndividualItems.TryRead(id, out _), Is.True);
        }

        public static void Advance(GridWorld world, Func<bool> finished)
        {
            for (int step = 0; step < 1800 && !finished(); step++) world.Tick(0.05, Ambient);
            Assert.That(finished(), Is.True, "Equipment action did not reach the expected stage within 90 simulated seconds.");
        }

        public static GridWorld Reload(GridWorld world)
        {
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }

        private static ItemInstanceView Read(GridWorld world, string id)
        {
            Assert.That(world.IndividualItems.TryRead(id, out var value), Is.True);
            return value;
        }
        private static int EquipmentLogs(GridWorld world) => world.Residents.GetRecentActivity(Actor)
            .Where(row => row.KindId == "journal:equipment-changed").Sum(row => row.Count);
        private static void AssertSinglePhysicalItem(GridWorld world, string id, string container)
        {
            var all = new List<ItemInstanceView>();
            world.IndividualItems.Collect(null, all);
            Assert.That(all.Count(row => row.Id == id), Is.EqualTo(1));
            Assert.That(Read(world, id).Container, Is.EqualTo(container));
        }

        [Test]
        public static void WorldTick_WalksToSharedStockCollectsAndEquips_RejectsCompetingOwnerAndSameClothingLayer()
        {
            var world = Create();
            var id = CreateShirt(world);
            Assert.That(world.Equipment.TryRequestEquip(Actor, id, out var reason), Is.True, reason);
            Assert.That(world.Equipment.TryRequestEquip(Other, id, out _), Is.False);
            Assert.That(Read(world, id).Container, Is.EqualTo(IndividualContainerKey.Facility(Storage)));
            Assert.That(EquipmentLogs(world), Is.Zero);
            Advance(world, () => world.EquipmentQuery.ReadLoadout(Actor).Any(row => row.Instance == id));
            AssertSinglePhysicalItem(world, id, IndividualContainerKey.Character(Actor));
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor, out var worker), Is.True);
            Assert.That(worker.Cell.X, Is.GreaterThan(0), "Collection must run through real navigation.");
            Assert.That(EquipmentLogs(world), Is.EqualTo(1));
            var second = CreateShirt(world);
            Assert.That(world.EquipmentQuery.EvaluateEquip(Actor, second).Allowed, Is.False);
            Assert.That(world.Equipment.TryRequestEquip(Actor, second, out _), Is.False);
            world = Reload(world);
            Advance(world, () => !world.EquipmentQuery.TryReadTask(Actor, out _));
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Single().Instance, Is.EqualTo(id));
            Assert.That(EquipmentLogs(world), Is.EqualTo(1));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public static void WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(bool collected, bool cancel)
        {
            var world = Create();
            var id = CreateShirt(world);
            Assert.That(world.Equipment.TryRequestEquip(Actor, id, out var reason), Is.True, reason);
            Assert.That(world.EquipmentQuery.TryReadTask(Actor, out var requested), Is.True);
            Assert.That(requested.NeedsTransport, Is.True);
            if (collected)
                Advance(world, () => Read(world, id).Container == IndividualContainerKey.Character(Actor));
            Assert.That(world.EquipmentQuery.TryReadTask(Actor, out var before), Is.True, "Save must happen before wear completes.");
            Assert.That(before.Id, Is.EqualTo(requested.Id));
            Assert.That(before.NeedsTransport, Is.EqualTo(!collected));
            Assert.That(world.Residents.TryRead(Actor, out var resident), Is.True);
            Assert.That(EquipmentLogs(world), Is.Zero);
            var container = Read(world, id).Container;
            world = Reload(world);
            AssertSinglePhysicalItem(world, id, container);
            Assert.That(Read(world, id).Reserved, Is.True);
            Assert.That(world.EquipmentQuery.TryReadTask(Actor, out var restored), Is.True);
            Assert.That(restored.Id, Is.EqualTo(before.Id));
            Assert.That(restored.NeedsTransport, Is.EqualTo(!collected));
            Assert.That(restored.Progress, Is.EqualTo(before.Progress).Within(1e-9));
            if (collected && !cancel)
            {
                Assert.That(resident.ActivityId, Is.Not.Null);
                Advance(world, () => world.Residents.TryRead(Actor, out var active) && active.ActivityId == resident.ActivityId);
                Assert.That(world.Residents.TryRead(Actor, out var resumed), Is.True);
                Assert.That(resumed.Action, Is.EqualTo(resident.Action), "Resuming with the item in hand must immediately show the wear action.");
            }
            if (cancel)
            {
                Assert.That(world.Equipment.TryCancelEquipOrder(Actor, out reason), Is.True, reason);
                Assert.That(world.EquipmentQuery.TryReadTask(Actor, out _), Is.False);
                Assert.That(Read(world, id).Reserved, Is.False);
                AssertSinglePhysicalItem(world, id, container);
                Assert.That(world.EquipmentQuery.ReadLoadout(Actor), Is.Empty);
                Assert.That(EquipmentLogs(world), Is.Zero);
                world = Reload(world);
                AssertSinglePhysicalItem(world, id, container);
                Assert.That(Read(world, id).Reserved, Is.False);
            }
            else
            {
                Advance(world, () => world.EquipmentQuery.ReadLoadout(Actor).Any(row => row.Instance == id));
                AssertSinglePhysicalItem(world, id, IndividualContainerKey.Character(Actor));
                Assert.That(EquipmentLogs(world), Is.EqualTo(1));
                world = Reload(world);
                Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Single().Instance, Is.EqualTo(id));
                Assert.That(EquipmentLogs(world), Is.EqualTo(1));
            }
        }
    }
}

