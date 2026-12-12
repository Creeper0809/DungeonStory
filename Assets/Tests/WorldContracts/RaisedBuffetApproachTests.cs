using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RaisedBuffetApproachTests
    {
        public static void Verify() => RaisedThreeCellBuffetPreparesAndServesCustomer();

        [Test]
        public static void RaisedThreeCellBuffetPreparesAndServesCustomer()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 45).ToArray();
            for (int x = 3; x <= 5; x++) cells[x] = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var world = catalog.CreateWorld(9, 5, new CellData(TerrainKind.Ground, CellArea.Interior), null,
                Array.Empty<BuilderProfileSO>(), cells);
            const string buffet = "raised-buffet", menu = "buffet-ration-plate", input = "survival:preserved_food";
            Assert.That(world.Facilities.TryPlaceForSetup(buffet, "unattended-buffet", new CellCoord(3, 1), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryGetSnapshot(buffet, out var placed), Is.True);
            Assert.That(placed.Definition.ShapeAt(0).Count, Is.EqualTo(3));
            Assert.That(world.Facilities.TryDepositItem(buffet, input, 1), Is.True);
            Assert.That(world.Shops.TrySetMenuOffer(buffet, menu, true, 2), Is.True);
            Assert.That(world.Shops.TrySetBuffetPlan(buffet, menu, 0, 1), Is.True);
            var ambient = new EnvironmentStepInputs(20, 70);
            bool ready = false;
            for (int i = 0; i < 100 && !ready; i++)
            {
                world.Tick(.1, ambient);
                ready = world.Shops.TryReadBuffetPlan(buffet, menu, out var plan) && plan.Ready == 1;
            }
            Assert.That(ready, Is.True, "The raised counter must finish preparing its real ingredient.");
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 10, buffet, menu), Is.True,
                "Customer admission must include the lower body-height approach to the raised counter.");
            for (int i = 0; i < 500 && world.Shops.TotalExited == 0; i++) world.Tick(.1, ambient);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.TotalExited, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(2));
            Assert.That(world.Facilities.TryGetSnapshot(buffet, out var finished), Is.True);
            Assert.That(finished.Inventory.Count(input), Is.Zero);
            Assert.That(finished.Inventory.Count("ration-plate"), Is.Zero);
            Assert.That(finished.OccupiedSeats, Is.Zero);
        }
    }
}
