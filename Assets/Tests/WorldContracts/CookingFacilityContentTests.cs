using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CookingFacilityContentTests
    {
        private static WorldContentCatalogSO Catalog => AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
            "Assets/Settings/World/Demo/DemoCatalog.asset");

        [Test]
        public void ConstructionMenuHidesRetiredStoveButKeepsItsLabel()
        {
            var catalog = Catalog;
            Assert.That(catalog.TryReadConstructionLabel("water-boiling-stove", out _, out _), Is.False);
            Assert.That(catalog.TryReadFacilityLabel("water-boiling-stove", out var oldLabel, out _), Is.True);
            Assert.That(oldLabel, Is.Not.Empty);
            Assert.That(catalog.TryReadConstructionLabel("restaurant-kitchen", out var label, out _), Is.True);
            Assert.That(label, Is.EqualTo("조리대"));
            Assert.That(catalog.TryReadConstructionLabel("missing-facility", out _, out _), Is.False);
        }

        [Test]
        public void KitchenPublishesBoilingAndFurnacesKeepDistinctStaffing()
        {
            var world = Catalog.CreateWorld(36, 10, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            var kitchen = world.Facilities.Definitions.Single(d => d.Id == "restaurant-kitchen");
            Assert.That(kitchen.ProductionOptions.Any(r => r.Key == "boil-drinking-water" && r.Product == "drinking-water"), Is.True);
            Assert.That(kitchen.RequiresProductionResident, Is.True);
            Assert.That(world.Facilities.Definitions.Any(d => d.Id == "water-boiling-stove"), Is.True);
            Assert.That(world.Facilities.Definitions.Single(d => d.Id == "smelting-kiln").RequiresProductionResident, Is.False);
            Assert.That(world.Facilities.Definitions.Single(d => d.Id == "staffed-smelting-kiln").RequiresProductionResident, Is.True);
        }

        [Test]
        public void MenuReservationYieldsBetweenProcessingBatches()
        {
            const string path = "Assets/Settings/World/SandboxContent/Restaurant kitchen.asset";
            var dependencies = AssetDatabase.GetDependencies(path, true)
                .Select(AssetDatabase.LoadMainAssetAtPath).ToArray();
            var items = dependencies.OfType<WorldItemSO>().ToHashSet();
            var tags = dependencies.OfType<WorldTagSO>().ToHashSet();
            var simulation = new FacilitySimulation(new Space(), _ => false, (_, _, _) => true,
                productionWorkerExists: _ => true);
            foreach (var item in items)
            {
                var value = item.Compile(tags.Contains);
                Assert.That(simulation.TryRegisterItem(item.Id, value.tags, value.unitMassGrams, value.requiresIdentity), Is.True);
            }
            var relations = new ContentRelations(simulation.Facilities.AcceptsCountedItem, (_, _, _) => { }, items,
                dependencies.OfType<EnvironmentChannelSO>().ToHashSet(), new(), new(), tags, new(),
                dependencies.OfType<ConstructionSkillSO>().ToHashSet(), new(), _ => "cooking-contract");
            AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(path).Register(simulation, relations);
            var facilities = simulation.Facilities;
            Assert.That(facilities.TryPlaceForSetup("k", "restaurant-kitchen", new CellCoord(2, 0), 0, out var error), Is.True, error);
            foreach (var recipe in facilities.Definitions.Single(d => d.Id == "restaurant-kitchen").ProductionOptions)
                if (facilities.TryReadProductionPlan("k", recipe.Key, out _))
                    Assert.That(facilities.TryPauseProductionPlan("k", recipe.Key), Is.True);
            Assert.That(facilities.TryDepositItem("k", "raw-water", 8), Is.True);
            Assert.That(facilities.TryDepositItem("k", "wood", 2), Is.True);
            Assert.That(facilities.TryDepositItem("k", "drinking-water", 1), Is.True);
            Assert.That(facilities.TryDepositItem("k", "survival:preserved_food", 1), Is.True);
            Assert.That(facilities.TryQueueProduction("k", "boil-drinking-water", 8), Is.True);
            var shop = simulation.CreateShopAccess();
            IResidentStationWork work = simulation.ProductionStations;
            Assert.That(work.TryClaimStation("cook", ResidentWorkKinds.Production, _ => true), Is.True);
            work.ReportPresence("cook", "k", new CellCoord(2, 0));
            simulation.Step(.1);
            Assert.That(shop.CookingPowerFraction("k"), Is.Zero);
            Assert.That(shop.TryReserveMeal("k", "stew", "guest", out var meal), Is.True);
            // Current batch finishes; the reserved menu gets the next turn.
            simulation.Step(20);
            Assert.That(facilities.TryGetSnapshot("k", out var state), Is.True);
            Assert.That(state.Inventory.Count("drinking-water"), Is.EqualTo(5));
            Assert.That(shop.CookingPowerFraction("k"), Is.EqualTo(1));
            Assert.That(work.TryClaimStation("cook", ResidentWorkKinds.Production, _ => true), Is.False);
            simulation.Step(20);
            Assert.That(facilities.TryGetSnapshot("k", out state), Is.True);
            Assert.That(state.Inventory.Count("drinking-water"), Is.EqualTo(5));
            Assert.That(meal.TryPrepare(new StockInventory(4)), Is.True);
            Assert.That(work.TryClaimStation("cook", ResidentWorkKinds.Production, _ => true), Is.True);
            work.ReportPresence("cook", "k", new CellCoord(2, 0));
            simulation.Step(20);
            Assert.That(facilities.TryGetSnapshot("k", out state), Is.True);
            Assert.That(state.Inventory.Count("drinking-water"), Is.EqualTo(8));
            Assert.That(state.Inventory.Count("raw-water"), Is.Zero);
            Assert.That(state.Inventory.Count("wood"), Is.Zero);
            // Cancellation releases the same menu reservations without consuming them.
            Assert.That(facilities.TryDepositItem("k", "survival:preserved_food", 1), Is.True);
            Assert.That(shop.TryReserveMeal("k", "stew", "guest-2", out var cancelled), Is.True);
            cancelled.Release();
            Assert.Throws<InvalidOperationException>(() => cancelled.Release());
            Assert.That(facilities.TryGetSnapshot("k", out state), Is.True);
            Assert.That(state.Inventory.Count("drinking-water"), Is.EqualTo(8));
            Assert.That(state.Inventory.Count("survival:preserved_food"), Is.EqualTo(1));
        }

        private sealed class Space : IFacilityWorld
        {
            private readonly WorldGridSimulation grid = new(12, 6, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => grid.Environment.TryGetChannel(channel, out _);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => grid.TryRemove(id, out change, out failure);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => grid.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => grid.TryPlace(request, out change, out failure);
            public void Publish(GridChange change) { }
        }
    }
}
