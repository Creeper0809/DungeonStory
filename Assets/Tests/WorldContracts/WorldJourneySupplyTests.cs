using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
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
    public static class WorldJourneySupplyTests
    {
        public const string Food = "survival:preserved_food", Water = "drinking-water", Dressing = "item:wound-dressing";
        public const string Store = "journey-store", First = "보급 원정대 A", Second = "보급 원정대 B", Courier = "보급 운반자";
        public static readonly string[] Crew = { First, Second };
        public static readonly CellCoord Rally = new(2, 0);
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        public static ProvisionRequest[] Request => new[] { new ProvisionRequest(Store, Food, 2), new ProvisionRequest(Store, Water, 2), new ProvisionRequest(Store, Dressing, 2) };
        public static GridWorld NewGame(Action<WorldContentCatalogSO> configure = null)
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            try
            {
                var settings = new SerializedObject(routine); ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, "need:hunger", .4f, 0);
                ResidentNeedTests.ConfigureNeed(settings, "need:thirst", .4f, 0);
                settings.ApplyModifiedPropertiesWithoutUndo();
                var content = new SerializedObject(catalog); content.FindProperty("residentRoutine").objectReferenceValue = routine; content.ApplyModifiedPropertiesWithoutUndo();
                configure?.Invoke(catalog);
                var world = catalog.CreateNewGame(20, 9, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111);
                foreach (var id in new[] { First, Second, Courier })
                {
                    Assert.That(world.Construction.Workforce.TryAdd(id, id == Courier ? new CellCoord(9, 0) : Rally, id == Courier ? 2 : 8), Is.True);
                    Assert.That(world.Residents.TryEnroll(id), Is.True);
                    Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Hauling, id == Courier ? 1 : 0), Is.True);
                }
                Assert.That(world.Facilities.TryPlaceForSetup(Store, "warehouse", new CellCoord(10, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem(Store, Food, 4), Is.True);
                Assert.That(world.Facilities.TryDepositItem(Store, Water, 4), Is.True);
                Assert.That(world.Facilities.TryDepositItem(Store, Dressing, 2), Is.True);
                return world;
            }
            finally { Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }
        private static void Until(GridWorld world, Func<bool> ready, string problem)
        { for (int i = 0; i < 3000 && !ready(); i++) world.Tick(.1, Air); Assert.That(ready(), Is.True, problem); }
        private static int Warehouse(GridWorld world, string item)
        { Assert.That(world.Facilities.TryGetSnapshot(Store, out var snapshot), Is.True); return snapshot.Inventory.Count(item); }
        private static int Available(GridWorld world, string item)
        { Assert.That(world.Facilities.TryGetSnapshot(Store, out var snapshot), Is.True); return snapshot.Inventory.Available(item); }
        private static int Carried(GridWorld world, string item)
        { int total = 0; foreach (var id in new[] { First, Second, Courier }) if (world.Construction.Workforce.TryReadWorker(id, out var view)) total += view.Bag.Count(item); return total; }
        private static int TotalAtHome(GridWorld world, string item)
        {
            int total = Warehouse(world, item) + Carried(world, item) + (world.Outfitting.View?.Stock.Count(item) ?? 0);
            foreach (var stack in world.Construction.Ground.PileSnapshots) if (stack.Item == item) total += stack.Inventory.Total;
            return total;
        }
        public static void ActualMixedShipmentsLoadOriginalBagsAndCareSurvivesReload() { foreach (var step in Frames()) { } }
        public static IEnumerable<(GridWorld world, string moment)> Frames(Action<GridWorld> prepare = null, Action<GridWorld> depart = null, Action<GridWorld> camp = null)
        {
            var world = NewGame(); string reason;
            yield return (world, "prepare-ready");
            if (prepare == null) Assert.That(world.Outfitting.TryPrepare(HexCampaignTests.Fort, Crew, ExpeditionMode.Reconnaissance, Request, Rally, out reason), Is.True, reason); else prepare(world);
            Assert.That(world.Outfitting.IsPreparing, Is.True);
            Assert.That(world.Outfitting.TryDepart(out _), Is.False);
            yield return (world, "warehouse-reserved");
            bool restored = false;
            for (int i = 0; i < 3000 && !world.Outfitting.View.Ready; i++)
            {
                world.Tick(.1, Air);
                if (!restored && world.Outfitting.View.Stock.Total > 0 && !world.Outfitting.View.Ready)
                { world = HexCampaignTests.Reload(world); restored = true; yield return (world, "partial-delivery-restored"); }
                if (i % 12 == 0) yield return (world, "hauling-" + i);
            }
            Assert.That(world.Outfitting.View.Ready, Is.True, "Existing outbound hauling must finish the preparation.");
            Assert.That(restored, Is.True, "The controlled courier must make several physical trips.");
            foreach (var row in Request) Assert.That(world.Outfitting.View.Stock.Count(row.Item), Is.EqualTo(row.Units));
            yield return (world, "ready-to-depart");
            if (depart == null) Assert.That(world.Outfitting.TryDepart(out reason), Is.True, reason); else depart(world);
            Assert.That(world.Outfitting.IsPreparing, Is.False);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Outbound));
            Assert.That(world.CaptureCheckpoint(false).construction.workers.Where(w => Crew.Contains(w.id))
                .Sum(w => w.bag.Sum(s => s.count) + w.food.Sum(lot => lot.units)), Is.EqualTo(6));
            world.Tick(.1, Air);
            Assert.That(world.JourneyCare.TryRead(world.Campaign.TravelPartyId, out var supplies), Is.True);
            Assert.That(supplies.Supplies.Single(s => s.Item == Food).Count, Is.Zero);
            Assert.That(supplies.Supplies.Single(s => s.Item == Water).Count, Is.Zero);
            Assert.That(ResidentNeedTests.Read(world, First, "need:hunger"), Is.GreaterThan(.4));
            Assert.That(ResidentNeedTests.Read(world, Second, "need:thirst"), Is.GreaterThan(.4));
            yield return (world, "food-and-water-consumed");
            world = HexCampaignTests.Reload(world);
            Assert.That(world.JourneyCare.TryRead(world.Campaign.TravelPartyId, out supplies), Is.True);
            Assert.That(supplies.Supplies.Single(s => s.Item == Food).Count, Is.Zero);
            Assert.That(world.TryApplyCombatHitForSetup(Second, 7, .08, out _), Is.True);
            yield return (world, "ready-to-camp");
            if (camp == null) Assert.That(world.JourneyCare.TryCamp(world.Campaign.TravelPartyId, out reason), Is.True, reason); else camp(world);
            Assert.That(world.JourneyCare.TryRead(world.Campaign.TravelPartyId, out supplies) && supplies.Camping, Is.True);
            string party = world.Campaign.TravelPartyId; double fraction = world.Campaign.TravelFraction;
            for (int i = 0; i < 15; i++) world.Tick(.1, Air);
            Assert.That(world.Campaign.TravelFraction, Is.EqualTo(fraction).Within(1e-9));
            world = HexCampaignTests.Reload(world);
            yield return (world, "camp-restored");
            for (int i = 0; i < 2000 && world.JourneyCare.TryRead(party, out supplies) && supplies.Camping; i++)
            { world.Tick(.1, Air); if (i % 20 == 0) yield return (world, "camping-" + i); }
            Assert.That(world.JourneyCare.TryRead(party, out supplies) && supplies.Camping, Is.False);
            Assert.That(supplies.Supplies.Single(s => s.Item == Dressing).Count, Is.LessThan(2), "The existing field-aid procedure must actually spend a dressing.");
            Assert.That(world.Residents.GetRecentActivity(Second).Any(e => e.Description.Contains("야영 치료") && e.Description.Contains("완료")), Is.True);
            int completed = world.Residents.GetRecentActivity(First).Where(e => e.Description.Contains("야영에서 수면을 마쳤다")).Sum(e => e.Count);
            Assert.That(completed, Is.EqualTo(1));
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Residents.GetRecentActivity(First).Where(e => e.Description.Contains("야영에서 수면을 마쳤다")).Sum(e => e.Count), Is.EqualTo(completed));
            yield return (world, "camp-finished-once");
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "The supplied expedition must actually return.");
            yield return (world, "returned-home");
        }
        public static void OtherShipmentReservationsAndMassLimitRejectWithoutStartingPreparation()
        {
            var world = NewGame();
            Assert.That(world.Facilities.TryDepositItem(Store, "ingot", 4), Is.True);
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(0, 0), out var reason), Is.True, reason);
            Until(world, () => world.Trade.ActiveId != null, "The real caravan must arrive before taking an order.");
            Assert.That(world.Trade.TrySell("ingot", 3, Store, out reason), Is.True, reason);
            Assert.That(Available(world, "ingot"), Is.EqualTo(1));
            Assert.That(world.Outfitting.TryPrepare(HexCampaignTests.Fort, Crew, ExpeditionMode.Direct, new[] { new ProvisionRequest(Store, "ingot", 2) }, Rally, out _), Is.False);
            Assert.That(world.Outfitting.IsPreparing, Is.False); Assert.That(Available(world, Water), Is.EqualTo(4));
            world = NewGame();
            Assert.That(world.Facilities.TryDepositItem(Store, Water, 16), Is.True);
            Assert.That(world.Outfitting.TryPrepare(HexCampaignTests.Fort, Crew, ExpeditionMode.Direct, new[] { new ProvisionRequest(Store, Water, 17) }, Rally, out _), Is.False);
            Assert.That(Available(world, Water), Is.EqualTo(20));
        }
        public static void CancelPartialPreparationPreservesDeliveredAndCarriedGoods()
        {
            var world = NewGame();
            Assert.That(world.Outfitting.TryPrepare(HexCampaignTests.Fort, Crew, ExpeditionMode.Direct, Request, Rally, out var reason), Is.True, reason);
            Until(world, () => world.Outfitting.View.Stock.Total > 0 && !world.Outfitting.View.Ready, "Partial delivery must occur.");
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Outfitting.TryCancel(out reason), Is.True, reason);
            Assert.That(world.Outfitting.IsPreparing, Is.False);
            Assert.That(TotalAtHome(world, Food), Is.EqualTo(4)); Assert.That(TotalAtHome(world, Water), Is.EqualTo(4)); Assert.That(TotalAtHome(world, Dressing), Is.EqualTo(2));
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Outfitting.IsPreparing, Is.False);
            Assert.That(TotalAtHome(world, Food), Is.EqualTo(4));
        }
        public static void InvalidPreparationStockAndOrphanCampRejectWithoutAlteringLiveWorld()
        {
            var world = NewGame();
            Assert.That(world.Outfitting.TryPrepare(HexCampaignTests.Fort, Crew, ExpeditionMode.Direct, Request, Rally, out var reason), Is.True, reason);
            Until(world, () => world.Outfitting.View.Stock.Total > 0, "Partial delivery must occur.");
            var saved = ResidentNeedTests.Save(world); saved.outfitting.stock[0].units++;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
            Assert.That(world.Outfitting.View.Stock.Total, Is.LessThanOrEqualTo(6));
        }
        public static void AlternateFoodUsesTheSamePreparationAndServingContracts()
        {
            var world = NewGame();
            Assert.That(world.Facilities.TryDepositItem(Store, "ration-plate", 2), Is.True);
            Assert.That(world.Outfitting.TryPrepare(HexCampaignTests.Fort, Crew, ExpeditionMode.Reconnaissance,
                new[] { new ProvisionRequest(Store, "ration-plate", 2) }, Rally, out var reason), Is.True, reason);
            Until(world, () => world.Outfitting.View.Ready, "Alternate food must use the existing delivery jobs.");
            Assert.That(world.Outfitting.TryDepart(out reason), Is.True, reason);
            world.Tick(.1, Air);
            Assert.That(ResidentNeedTests.Read(world, First, "need:hunger"), Is.GreaterThan(.4));
            Assert.That(ResidentNeedTests.Read(world, Second, "need:hunger"), Is.GreaterThan(.4));
            Assert.That(world.JourneyCare.TryRead(world.Campaign.TravelPartyId, out var view), Is.True);
            Assert.That(view.Supplies.Single(s => s.Item == "ration-plate").Count, Is.Zero);
        }
    }
}
