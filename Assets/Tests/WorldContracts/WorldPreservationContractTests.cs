using System;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using DungeonStory.World.Expeditions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WorldPreservationContractTests
    {
        private const string Food = "food:preservation-test";
        private const string OtherFood = "food:other-preservation-test";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        private static GridWorld Create(bool withCaravan = false, bool withDisposal = false, bool withReplenishment = false, bool selling = false)
        {
            var profile = ScriptableObject.CreateInstance<PerishabilityProfileSO>();
            var item = ScriptableObject.CreateInstance<WorldItemSO>();
            var otherItem = ScriptableObject.CreateInstance<WorldItemSO>();
            var catalog = ScriptableObject.CreateInstance<WorldContentCatalogSO>();
            var caravan = ScriptableObject.CreateInstance<TradeCaravanSO>();
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            var disposal = ScriptableObject.CreateInstance<FacilityDisposalSO>();
            var blueprint = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            try
            {
                // Authored definitions use the same Inspector inputs as content assets. Runtime state stays private.
                var p = new SerializedObject(profile);
                p.FindProperty("id").stringValue = "preservation:test";
                p.FindProperty("lifetimeSeconds").doubleValue = 10;
                p.ApplyModifiedPropertiesWithoutUndo();
                var i = new SerializedObject(item);
                i.FindProperty("id").stringValue = Food;
                i.FindProperty("preservation").objectReferenceValue = profile;
                i.ApplyModifiedPropertiesWithoutUndo();
                var c = new SerializedObject(catalog);
                c.FindProperty("items").arraySize = withDisposal ? 2 : 1;
                c.FindProperty("items").GetArrayElementAtIndex(0).objectReferenceValue = item;
                if (withDisposal || withReplenishment)
                {
                    if (withDisposal)
                    {
                        var other = new SerializedObject(otherItem);
                        other.FindProperty("id").stringValue = OtherFood;
                        other.FindProperty("preservation").objectReferenceValue = profile;
                        other.ApplyModifiedPropertiesWithoutUndo();
                        c.FindProperty("items").GetArrayElementAtIndex(1).objectReferenceValue = otherItem;
                    }
                    var storage = new SerializedObject(inventory);
                    storage.FindProperty("capacity").intValue = withReplenishment ? 10 : 4;
                    storage.FindProperty("transport").enumValueIndex = 0;
                    if (withReplenishment)
                    {
                        storage.FindProperty("replenishmentTargets").arraySize = 1;
                        storage.FindProperty("replenishmentTargets").GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = item;
                        storage.FindProperty("replenishmentTargets").GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 4;
                    }
                    storage.ApplyModifiedPropertiesWithoutUndo();
                    var pit = new SerializedObject(disposal);
                    var accepts = pit.FindProperty("accepted"); accepts.arraySize = withDisposal ? 2 : 1;
                    accepts.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = item;
                    accepts.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 4;
                    if (withDisposal)
                    {
                        accepts.GetArrayElementAtIndex(1).FindPropertyRelative("item").objectReferenceValue = otherItem;
                        accepts.GetArrayElementAtIndex(1).FindPropertyRelative("units").intValue = 4;
                    }
                    pit.ApplyModifiedPropertiesWithoutUndo();
                    var b = new SerializedObject(blueprint);
                    b.FindProperty("id").stringValue = withDisposal ? "waste-pit" : "food-buffer";
                    b.FindProperty("materials").arraySize = 1;
                    b.FindProperty("materials").GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = item;
                    b.FindProperty("materials").GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                    b.FindProperty("features").arraySize = withDisposal ? 2 : 1;
                    b.FindProperty("features").GetArrayElementAtIndex(0).objectReferenceValue = inventory;
                    if (withDisposal) b.FindProperty("features").GetArrayElementAtIndex(1).objectReferenceValue = disposal;
                    b.ApplyModifiedPropertiesWithoutUndo();
                    c.FindProperty("facilities").arraySize = 1;
                    c.FindProperty("facilities").GetArrayElementAtIndex(0).objectReferenceValue = blueprint;
                }
                if (withCaravan)
                {
                    var t = new SerializedObject(caravan);
                    t.FindProperty("id").stringValue = "food-trader";
                    t.FindProperty("label").stringValue = "식량 상단";
                    t.FindProperty("offers").arraySize = 1;
                    var offer = t.FindProperty("offers").GetArrayElementAtIndex(0);
                    offer.FindPropertyRelative("item").objectReferenceValue = item;
                    offer.FindPropertyRelative("direction").enumValueIndex = (int)(selling ? TradeDirection.Sell : TradeDirection.Buy);
                    offer.FindPropertyRelative("units").intValue = selling ? 4 : 3;
                    offer.FindPropertyRelative("unitPrice").intValue = 1;
                    t.ApplyModifiedPropertiesWithoutUndo();
                    c.FindProperty("caravans").arraySize = 1;
                    c.FindProperty("caravans").GetArrayElementAtIndex(0).objectReferenceValue = caravan;
                }
                c.ApplyModifiedPropertiesWithoutUndo();
                return catalog.CreateWorld(12, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            }
            finally { Object.DestroyImmediate(blueprint); Object.DestroyImmediate(disposal); Object.DestroyImmediate(inventory); Object.DestroyImmediate(caravan); Object.DestroyImmediate(catalog); Object.DestroyImmediate(otherItem); Object.DestroyImmediate(item); Object.DestroyImmediate(profile); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SpoiledShipment_KeepsAgreementAcrossReload_AndFreshReplacementSettlesOnlyOnHandoff(bool collectFirst)
        {
            var world = Create(withCaravan: true, selling: true);
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(8, 0), 8, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("store", Food, 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("carrier", new CellCoord(0, 0), 2), Is.True);
            Assert.That(world.Trade.TryRequestVisit("food-trader", new CellCoord(0, 0), out reason), Is.True, reason);
            Assert.That(world.Trade.TrySell(Food, 4, "store", out reason), Is.True, reason);
            if (collectFirst)
            {
                bool carried = false;
                for (int n = 0; n < 90; n++)
                {
                    world.Tick(.1, Ambient);
                    if (world.Construction.Workforce.WorkerSnapshots[0].Bag.Count(Food) != 2) continue;
                    carried = true; break;
                }
                Assert.That(carried, Is.True);
            }
            Assert.That(world.Construction.Workforce.SetPaused("carrier", true), Is.True);
            world.Tick(11, Ambient);
            Assert.That(world.Trade.Balance, Is.Zero);
            Assert.That(world.Trade.Pending(Food), Is.EqualTo(4));
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(save.construction.shipments[0].unsecured, Is.EqualTo(4));
            Assert.That(save.construction.shipments[0].loads, Is.Empty);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out reason), Is.True, reason);
            world = restored;
            Assert.That(world.Trade.Pending(Food), Is.EqualTo(4));
            int waste = world.Construction.SupplySnapshots[0].Inventory.SpoiledCount(Food) +
                world.Construction.Workforce.WorkerSnapshots[0].Bag.SpoiledCount(Food);
            Assert.That(waste, Is.EqualTo(4));
            var cancelled = world;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out cancelled, out reason), Is.True, reason);
            Assert.That(cancelled.Trade.TryDepart(out reason), Is.True, reason);
            Assert.That(cancelled.Trade.Pending(Food), Is.Zero);
            Assert.That(cancelled.Trade.Balance, Is.Zero);

            Assert.That(world.Construction.TryDepositSupply("store", Food, 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("replacement", new CellCoord(7, 0), 4), Is.True);
            for (int n = 0; n < 95 && world.Trade.Pending(Food) != 0; n++) world.Tick(.1, Ambient);
            Assert.That(world.Trade.Pending(Food), Is.Zero);
            Assert.That(world.Trade.Balance, Is.EqualTo(4));
            var final = GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(final, world, out restored, out reason), Is.True, reason);
            Assert.That(restored.Trade.Balance, Is.EqualTo(4));
            Assert.That(restored.Trade.Pending(Food), Is.Zero);
            Assert.That(restored.Construction.SupplySnapshots[0].Inventory.SpoiledCount(Food) +
                restored.Construction.Workforce.WorkerSnapshots[0].Bag.SpoiledCount(Food), Is.EqualTo(4));
        }

        [Test]
        public void CompletedSite_DropsItsOriginalWasteAfterReplacementAndReload()
        {
            var world = Create(withDisposal: true);
            var stages = new BuildSpecification(new[]
            {
                new ConstructionStage("frame", 1, new[] { new ConstructionMaterial(OtherFood, 4) }),
                new ConstructionStage("finish", 6, new[] { new ConstructionMaterial(Food, 2) })
            });
            Assert.That(world.Facilities.TryDefineTable("staged-table", 1, 2, stages), Is.True);
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(2, 0), 8, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("store", OtherFood, 4), Is.True);
            Assert.That(world.Construction.TryDepositSupply("store", Food, 2), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("builder", new CellCoord(0, 0), 6), Is.True);
            Assert.That(world.Construction.TryStart("site", "staged-table", new CellCoord(6, 0), 0, out reason), Is.True, reason);
            for (int n = 0; n < 90 && world.Construction.SiteSnapshots[0].WorkDone < 3; n++) world.Tick(.1, Ambient);
            Assert.That(world.Construction.SiteSnapshots[0].WorkDone, Is.InRange(3, 10));
            Assert.That(world.Construction.Workforce.SetPaused("builder", true), Is.True);
            world.Tick(11, Ambient);
            Assert.That(world.Construction.SiteSnapshots[0].Delivered.SpoiledCount(Food), Is.EqualTo(2));
            long original = GridWorldPersistence.Capture(world).construction.sites[0].food[0].id;
            Assert.That(world.Construction.TryDepositSupply("store", Food, 2), Is.True);
            Assert.That(world.Construction.Workforce.SetPaused("builder", false), Is.True);
            for (int n = 0; n < 90 && world.Construction.SiteSnapshots[0].Delivered.UsableCount(Food) != 2; n++) world.Tick(.1, Ambient);
            Assert.That(world.Construction.SiteSnapshots[0].Delivered.Count(Food), Is.EqualTo(4));
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out reason), Is.True, reason);
            world = restored;
            for (int n = 0; n < 90 && world.Construction.SiteSnapshots.Count != 0; n++) world.Tick(.1, Ambient);
            Assert.That(world.Construction.SiteSnapshots.Count, Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot("site", out _), Is.True);
            Assert.That(world.Construction.Ground.PileSnapshots.Count, Is.EqualTo(1));
            Assert.That(world.Construction.Ground.PileSnapshots[0].Inventory.SpoiledCount(Food), Is.EqualTo(2));
            var after = GridWorldPersistence.Capture(world);
            Assert.That(after.construction.groundStock[0].food[0].id, Is.EqualTo(original));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(after, world, out _, out reason), Is.True, reason);
        }

        [Test]
        public void NormalReplenishmentCountsOnlyUsableFood_WhileWasteStillOccupiesPhysicalSpace()
        {
            var world = Create(withReplenishment: true);
            Assert.That(world.Facilities.TryPlaceForSetup("buffer", "food-buffer", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("buffer", Food, 3), Is.True);
            world.Tick(11, Ambient);
            Assert.That(world.Facilities.TryDepositItem("buffer", Food, 1), Is.True);
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(2, 0), 3, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("store", Food, 3), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("carrier", new CellCoord(0, 0), 3), Is.True);
            for (int n = 0; n < 80; n++)
            {
                world.Tick(.1, Ambient);
                world.Facilities.TryGetSnapshot("buffer", out var current);
                if (current.Inventory.UsableCount(Food) == 4) break;
            }
            Assert.That(world.Facilities.TryGetSnapshot("buffer", out var buffer), Is.True);
            Assert.That(buffer.Inventory.UsableCount(Food), Is.EqualTo(4));
            Assert.That(buffer.Inventory.SpoiledCount(Food), Is.EqualTo(3));
            Assert.That(buffer.Inventory.Total, Is.EqualTo(7));
        }

        [Test]
        public void ResidentsHaulWasteFromStockpileFloorAndFacility_ReloadCarriedWaste_AndLeaveFreshFoodAlone()
        {
            var world = Create(withDisposal: true);
            Assert.That(world.Facilities.TryPlaceForSetup("pit", "waste-pit", new CellCoord(10, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(3, 0), 4, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("store", Food, 4), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(1, 0), OtherFood, 2), Is.True);
            Assert.That(world.Facilities.TryDefineTable("food-table", 1, 2,
                new BuildSpecification(1, new[] { new ConstructionMaterial(OtherFood, 1) })), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("table", "food-table", new CellCoord(6, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("table", OtherFood, 2), Is.True);
            world.Tick(11, Ambient);
            Assert.That(world.Construction.Workforce.TryAdd("carrier-a", new CellCoord(0, 0), 3), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("carrier-b", new CellCoord(5, 0), 3), Is.True);
            bool restoredInTransit = false;
            for (int n = 0; n < 600; n++)
            {
                world.Tick(.1, Ambient);
                Assert.That(world.Facilities.TryGetSnapshot("pit", out var pit), Is.True);
                Assert.That(pit.Inventory.Total, Is.Zero, "Waste is destroyed only at the actual pit handoff.");
                if (pit.DisposedUnits == 8) break;
                if (restoredInTransit) continue;
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                    if (worker.Bag.SpoiledCount(Food) + worker.Bag.SpoiledCount(OtherFood) > 0)
                    {
                        var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
                        world = restored; restoredInTransit = true; break;
                    }
            }
            Assert.That(restoredInTransit, Is.True, "A resident must actually carry the spoiled lot before reload.");
            Assert.That(world.Facilities.TryGetSnapshot("pit", out var finished), Is.True);
            Assert.That(finished.DisposedUnits, Is.EqualTo(8));
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.Total, Is.Zero);
            Assert.That(world.Construction.Ground.PileSnapshots.Count, Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot("table", out var table), Is.True);
            Assert.That(table.Inventory.Total, Is.Zero);
            Assert.That(world.Construction.TryDepositSupply("store", Food, 1), Is.True);
            for (int n = 0; n < 50; n++) world.Tick(.1, Ambient);
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.UsableCount(Food), Is.EqualTo(1));
            var final = GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(final, world, out var reloaded, out reason), Is.True, reason);
            Assert.That(reloaded.Facilities.TryGetSnapshot("pit", out finished), Is.True);
            Assert.That(finished.DisposedUnits, Is.EqualTo(8));
        }

        [Test]
        public void ActualCaravanCargo_ReloadKeepsAge_AndDepartureClosesItsStorageLifetime()
        {
            var world = Create(true);
            Assert.That(world.Trade.TryRequestVisit("food-trader", new CellCoord(1, 0), out var reason), Is.True, reason);
            world.Tick(6, Ambient);
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(data.trade.cargo, Is.Empty);
            Assert.That(data.trade.food[0].units, Is.EqualTo(3));
            Assert.That(data.trade.food[0].remaining, Is.InRange(399, 401));
            long originalLot = data.trade.food[0].id;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out reason), Is.True, reason);
            world = restored;
            world.Tick(5, Ambient);
            var aged = GridWorldPersistence.Capture(world).trade;
            Assert.That(aged.food[0].spoiled, Is.True);
            Assert.That(aged.food[0].units, Is.EqualTo(3));
            Assert.That(world.Trade.Available(Food, TradeDirection.Buy), Is.Zero);
            Assert.That(world.Trade.TryDepart(out reason), Is.True, reason);
            world.Tick(1, Ambient);
            Assert.That(world.Trade.TryRequestVisit("food-trader", new CellCoord(1, 0), out reason), Is.True, reason);
            var next = GridWorldPersistence.Capture(world).trade;
            Assert.That(next.food[0].id, Is.Not.EqualTo(originalLot));
            Assert.That(next.food[0].remaining, Is.EqualTo(1000));
            var broken = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(data));
            broken.trade.food = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(broken, world, out _, out reason), Is.False);
        }

        [Test]
        public void ActualOutfitting_ReloadKeepsFoodAge_AndSpoiledRallySuppliesCannotDepart()
        {
            var profile = ScriptableObject.CreateInstance<PerishabilityProfileSO>();
            WorldItemSO food = null;
            Object previousProfile = null;
            string profilePath = "Assets/Tests/WorldContracts/qa-preservation-" + Guid.NewGuid().ToString("N") + ".asset";
            bool savedProfile = false;
            try
            {
                var p = new SerializedObject(profile);
                p.FindProperty("id").stringValue = "preservation:outfit-test";
                p.FindProperty("lifetimeSeconds").doubleValue = 20;
                p.ApplyModifiedPropertiesWithoutUndo();
                // A persistent item asset cannot reference a transient SO. This temporary authored profile is
                // removed after restoring the original item input, including on a failed assertion.
                AssetDatabase.CreateAsset(profile, profilePath);
                savedProfile = true;
                var world = WorldJourneySupplyTests.NewGame(catalog =>
                {
                    var content = new SerializedObject(catalog);
                    var items = content.FindProperty("items");
                    for (int i = 0; i < items.arraySize; i++)
                    {
                        var row = items.GetArrayElementAtIndex(i);
                        if (row.objectReferenceValue is not WorldItemSO item || item.Id != WorldJourneySupplyTests.Food) continue;
                        // Keep the authored relational graph intact. Restore this one Inspector input after compilation;
                        // no asset is saved, and the running world only holds the compiled immutable profile.
                        food = item;
                        var settings = new SerializedObject(food);
                        previousProfile = settings.FindProperty("preservation").objectReferenceValue;
                        settings.FindProperty("preservation").objectReferenceValue = profile;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                        Assert.That(food.Preservation, Is.SameAs(profile), "The fixture must apply its preservation profile.");
                    }
                });
                Assert.That(food, Is.Not.Null);
                Assert.That(food.Preservation, Is.SameAs(profile), "The authored profile must remain connected during world compilation.");
                var initial = GridWorldPersistence.Capture(world);
                var savedWarehouse = Array.Find(initial.industry.facilities, row => row.id == WorldJourneySupplyTests.Store);
                Assert.That(savedWarehouse.food, Is.Not.Empty, "The fixture warehouse must hold real food lots before dispatch.");
                Assert.That(world.Outfitting.TryPrepare(HexCampaignTests.Fort, WorldJourneySupplyTests.Crew,
                    ExpeditionMode.Reconnaissance, new[] { new ProvisionRequest(WorldJourneySupplyTests.Store, WorldJourneySupplyTests.Food, 1) },
                    WorldJourneySupplyTests.Rally, out var reason), Is.True, reason);
                for (int i = 0; i < 190 && !world.Outfitting.View.Ready; i++) world.Tick(.1, Ambient);
                Assert.That(world.Outfitting.View.Ready, Is.True);
                var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                Assert.That(data.outfitting.stock, Is.Empty, "Rally save must contain lots; food rows=" + data.outfitting.food.Length);
                Assert.That(data.outfitting.food[0].units, Is.EqualTo(1));
                Assert.That(data.outfitting.food[0].remaining, Is.LessThan(1000));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out reason), Is.True, reason);
                world = restored;
                world.Tick(21, Ambient);
                Assert.That(world.Outfitting.View.Stock.SpoiledCount(WorldJourneySupplyTests.Food), Is.EqualTo(1));
                Assert.That(world.Outfitting.View.Ready, Is.False);
                Assert.That(world.Outfitting.TryDepart(out _), Is.False);
                Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
                Assert.That(world.Outfitting.TryCancel(out reason), Is.True, reason);
                int waste = 0;
                foreach (var pile in world.Construction.Ground.PileSnapshots) waste += pile.Inventory.SpoiledCount(WorldJourneySupplyTests.Food);
                Assert.That(waste, Is.EqualTo(1), "Canceled spoiled supplies must remain as physical waste at the rally.");
            }
            finally
            {
                if (food != null)
                {
                    var settings = new SerializedObject(food);
                    settings.FindProperty("preservation").objectReferenceValue = previousProfile;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                if (savedProfile)
                {
                    if (!AssetDatabase.DeleteAsset(profilePath)) throw new InvalidOperationException("Cannot remove the temporary preservation fixture.");
                }
                else Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void AuthoredProfile_AgesStockpileAndFloorOnTheActualWorldClock()
        {
            var world = Create();
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(4, 0), 4, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("store", Food, 4), Is.True);
            world.Tick(6, Ambient);
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.UsableCount(Food), Is.EqualTo(4));
            world.Tick(5, Ambient);
            var stored = world.Construction.SupplySnapshots[0].Inventory;
            Assert.That(stored.Count(Food), Is.EqualTo(4));
            Assert.That(stored.SpoiledCount(Food), Is.EqualTo(4));
            Assert.That(stored.Available(Food), Is.Zero);
            Assert.That(world.Construction.TryDepositSupply("store", Food, 1), Is.False);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(2, 0), Food, 2), Is.True);
            world.Tick(6, Ambient);
            Assert.That(world.Construction.Ground.PileSnapshots[0].Inventory.UsableCount(Food), Is.EqualTo(2));
            world.Tick(5, Ambient);
            Assert.That(world.Construction.Ground.PileSnapshots[0].Inventory.SpoiledCount(Food), Is.EqualTo(2));
        }

        [Test]
        public void ActualWorkerHaul_DoesNotRestartFoodLifetimeAtPickupOrDelivery()
        {
            var world = Create();
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(3, 0), 4, out var reason), Is.True, reason);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(1, 0), Food, 4), Is.True);
            world.Tick(6, Ambient);
            Assert.That(world.Construction.Workforce.TryAdd("carrier", new CellCoord(0, 0), 4), Is.True);
            bool carried = false, reloaded = false;
            for (int n = 0; n < 30 && world.Construction.SupplySnapshots[0].Inventory.Count(Food) != 4; n++)
            {
                world.Tick(.1, Ambient);
                Assert.That(world.Construction.Workforce.TryReadWorker("carrier", out var worker), Is.True);
                carried |= worker.Bag.Count(Food) > 0;
                if (!reloaded && worker.Bag.Count(Food) > 0)
                {
                    var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                    Assert.That(data.construction.workers[0].bag, Is.Empty);
                    Assert.That(data.construction.workers[0].food[0].units, Is.EqualTo(4));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out reason), Is.True, reason);
                    world = restored; reloaded = true;
                }
            }
            Assert.That(carried, Is.True, "The original worker bag must carry the physical food.");
            Assert.That(reloaded, Is.True, "Reload must occur while food is physically carried.");
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.Count(Food), Is.EqualTo(4));
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.UsableCount(Food), Is.EqualTo(4));
            world.Tick(5, Ambient);
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.SpoiledCount(Food), Is.EqualTo(4));
        }

        [Test]
        public void WorldJsonRestore_KeepsFoodAgeWithoutDuplicatingQuantity_AndRejectsBrokenOwnership()
        {
            var world = Create();
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(4, 0), 4, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("store", Food, 2), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(2, 0), Food, 2), Is.True);
            world.Tick(6, Ambient);
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(data.construction.piles[0].stock, Is.Empty, "Food quantity has exactly one saved source.");
            Assert.That(data.construction.piles[0].food[0].units, Is.EqualTo(2));
            Assert.That(data.construction.groundStock[0].units, Is.Zero);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out reason), Is.True, reason);
            restored.Tick(5, Ambient);
            Assert.That(restored.Construction.SupplySnapshots[0].Inventory.SpoiledCount(Food), Is.EqualTo(2));
            Assert.That(restored.Construction.Ground.PileSnapshots[0].Inventory.SpoiledCount(Food), Is.EqualTo(2));
            var broken = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(data));
            broken.construction.groundStock[0].food[0].id = broken.construction.piles[0].food[0].id;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(broken, world, out _, out reason), Is.False);
            broken = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(data));
            broken.construction.piles[0].stock = new[] { new SavedFacilityStack { item = Food, count = 2 } };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(broken, world, out _, out reason), Is.False);
            broken = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(data));
            broken.construction.piles[0].food = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(broken, world, out _, out reason), Is.False);
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.UsableCount(Food), Is.EqualTo(2));
        }

        [Test]
        public void LegacyWorldFoodRejectsWithoutChangingAgedLotsAndModernJsonPreservesThem()
        {
            var world = Create();
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(4, 0), 4, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("store", Food, 2), Is.True);
            world.Tick(6, Ambient);
            var modern = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            var original = modern.construction.piles[0].food[0];
            Assert.That(original.remaining, Is.InRange(399, 401));
            var legacy = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(modern));
            legacy.version = 76;
            legacy.construction.piles[0].food = null;
            legacy.construction.piles[0].stock = new[] { new SavedFacilityStack { item = Food, count = 2 } };
            // D1 explicitly rejects old schemas; quantity-only food is not migrated or reset to fresh.
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null); Assert.That(reason, Is.Not.Empty);
            var unchanged = GridWorldPersistence.Capture(world).construction.piles[0].food[0];
            Assert.That(unchanged.id, Is.EqualTo(original.id)); Assert.That(unchanged.units, Is.EqualTo(original.units));
            Assert.That(unchanged.remaining, Is.EqualTo(original.remaining));
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.UsableCount(Food), Is.EqualTo(2));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(modern, world, out var restored, out reason), Is.True, reason);
            var current = GridWorldPersistence.Capture(restored);
            Assert.That(current.version, Is.EqualTo(WorldCheckpoint.CurrentVersion)); Assert.That(current.construction.piles[0].stock, Is.Empty);
            var preserved = current.construction.piles[0].food[0];
            Assert.That(preserved.id, Is.EqualTo(original.id)); Assert.That(preserved.units, Is.EqualTo(2));
            Assert.That(preserved.remaining, Is.InRange(original.remaining, original.remaining + 1));
        }

        [TestCase(77)]
        [TestCase(78)]
        public void OldQuantityOnlyFoodRejectsWithoutChangingEitherAgedSupply(int version)
        {
            var world = Create();
            Assert.That(world.Construction.TryAddSupply("old-quantity", new CellCoord(2, 0), 4, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryAddSupply("aged-lot", new CellCoord(4, 0), 4, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("old-quantity", Food, 2), Is.True);
            Assert.That(world.Construction.TryDepositSupply("aged-lot", Food, 1), Is.True);
            world.Tick(2, Ambient);
            var modern = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            var originals = modern.construction.piles;
            var legacy = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(modern)); legacy.version = version;
            var old = Array.Find(legacy.construction.piles, p => p.id == "old-quantity");
            old.food = Array.Empty<DungeonStory.World.Inventory.SavedStockLot>();
            old.stock = new[] { new SavedFacilityStack { item = Food, count = 2 } };
            // D1 keeps old-schema rejection explicit, including the former 77/78 migration inputs.
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null); Assert.That(reason, Is.Not.Empty); OriginalUnchanged();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(modern, world, out var restored, out reason), Is.True, reason);
            var preserved = GridWorldPersistence.Capture(restored);
            foreach (var original in originals)
            {
                var lot = Array.Find(preserved.construction.piles, p => p.id == original.id).food[0];
                Assert.That(lot.id, Is.EqualTo(original.food[0].id)); Assert.That(lot.units, Is.EqualTo(original.food[0].units));
                Assert.That(lot.remaining, Is.InRange(original.food[0].remaining, original.food[0].remaining + 1));
            }
            restored.Tick(1, Ambient);
            var continued = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(restored)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(continued, restored, out var again, out reason), Is.True, reason);
            foreach (var original in originals)
            {
                var lot = Array.Find(GridWorldPersistence.Capture(again).construction.piles, p => p.id == original.id).food[0];
                Assert.That(lot.id, Is.EqualTo(original.food[0].id)); Assert.That(lot.units, Is.EqualTo(original.food[0].units));
                Assert.That(lot.remaining, Is.InRange(original.food[0].remaining - 101, original.food[0].remaining - 99));
            }
            legacy.version = WorldCheckpoint.CurrentVersion;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out rejected, out reason), Is.False,
                "현재 버전의 수량만 있는 식품은 필수 메타데이터 누락으로 거절합니다.");
            Assert.That(rejected, Is.Null); Assert.That(reason, Is.Not.Empty); OriginalUnchanged();

            void OriginalUnchanged()
            {
                var current = GridWorldPersistence.Capture(world);
                foreach (var original in originals)
                {
                    var actual = Array.Find(current.construction.piles, p => p.id == original.id);
                    Assert.That(actual.food.Length, Is.EqualTo(original.food.Length));
                    for (int i = 0; i < actual.food.Length; i++)
                    {
                        Assert.That(actual.food[i].id, Is.EqualTo(original.food[i].id));
                        Assert.That(actual.food[i].units, Is.EqualTo(original.food[i].units));
                        Assert.That(actual.food[i].remaining, Is.EqualTo(original.food[i].remaining));
                    }
                }
            }
        }

        [Test]
        public void InstalledFacilityStock_UsesTheSamePreservationAuthority()
        {
            var world = Create();
            Assert.That(world.Facilities.TryDefineTable("test-table", 1, 4,
                new BuildSpecification(1, new[] { new ConstructionMaterial(Food, 1) })), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("table", "test-table", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("table", Food, 3), Is.True);
            world.Tick(6, Ambient);
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(data.industry.facilities[0].stock, Is.Empty);
            Assert.That(data.industry.facilities[0].food[0].units, Is.EqualTo(3));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out reason), Is.True, reason);
            world = restored;
            world.Tick(5, Ambient);
            Assert.That(world.Facilities.TryGetSnapshot("table", out var table), Is.True);
            Assert.That(table.Inventory.Count(Food), Is.EqualTo(3));
            Assert.That(table.Inventory.UsableCount(Food), Is.Zero);
            Assert.That(table.Inventory.SpoiledCount(Food), Is.EqualTo(3));
        }
    }
}
