using System.IO;
using DungeonStory.World.Runtime;
using DungeonStory.World.Liquids;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Presentation;
using DungeonStory.World.Production;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        // Controlled public-contract fixture. Does not claim resident production or natural acquisition.
        private static void VerifyHuntingSupply(DemoScenarioSO scenario, TextWriter log)
        {
            var world = scenario.Grid.Content.CreateWorld(48, 4, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water"), null, null, null));
            var smith = world.Facilities.Definitions.Single(d => d.Id == "blacksmith-workbench");
            var field = world.Facilities.Definitions.Single(d => d.Id == "quest:furnishing-bench");
            var tailor = world.Facilities.Definitions.Single(d => d.Id == "tailoring-workbench");
            var store = world.Facilities.Definitions.Single(d => d.Id == "demo-start-storage");
            var arrow = smith.ProductionOptions.Single(r => r.Key == "make-hunting-arrows");
            var harpoon = field.ProductionOptions.Single(r => r.Key == "make-line-harpoon");
            var bow = smith.ProductionOptions.Single(r => r.Key == "outfitting:shortbow");
            var cloth = tailor.ProductionOptions.Single(r => r.Key == "outfitting:cloth");
            Recipe(arrow, "ammo:arrow", 6, ("wood", 1), ("stone", 1));
            Recipe(harpoon, "tool:line-harpoon", 1, ("wood", 2), ("resource:grass-straw", 4));
            Recipe(bow, "equipment-item:weapon:shortbow", 1, ("wood", 3), ("material:cloth", 1));
            Recipe(cloth, "material:cloth", 2, ("resource:grass-straw", 4));
            Assert.That(arrow.AcceptsTarget(0), Is.False);
            Assert.That(harpoon.AcceptsTarget(0), Is.False);

            Assert.That(world.Facilities.TryPlaceForSetup("hunting-supply-smith", smith.Id, new CellCoord(2, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("hunting-supply-field", field.Id, new CellCoord(12, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("hunting-supply-store", store.Id, new CellCoord(24, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryQueueProduction("hunting-supply-smith", arrow.Key, 6), Is.False, "Locked arrow recipe must not queue.");
            Assert.That(world.Facilities.TryQueueProduction("hunting-supply-field", harpoon.Key, 1), Is.False, "Locked line harpoon recipe must not queue.");
            foreach (string research in new[] { "shelter", "trade", "defense" })
            {
                string id = "research:core-" + research;
                Assert.That(world.Research.TryGrantUnlock("hunting-supply-fixture:" + research, id, out reason), Is.True, reason);
                Assert.That(world.Facilities.IsRecipeUnlocked(field.Id, harpoon.Key), Is.True);
                Assert.That(world.Facilities.IsRecipeUnlocked(tailor.Id, cloth.Key), Is.EqualTo(research != "shelter"));
                Assert.That(world.Facilities.IsRecipeUnlocked(smith.Id, arrow.Key), Is.EqualTo(research == "defense"));
                Assert.That(world.Facilities.IsRecipeUnlocked(smith.Id, bow.Key), Is.EqualTo(research == "defense"));
            }
            foreach (var row in new[] { (smith.Id, arrow.Key), (smith.Id, bow.Key), (field.Id, harpoon.Key), (tailor.Id, cloth.Key) })
                Assert.That(world.Facilities.IsRecipeUnlocked(row.Item1, row.Item2), Is.True, row.Item2);
            foreach (var row in arrow.Inputs)
                Assert.That(world.Facilities.TryDepositItem("hunting-supply-smith", row.item, row.units), Is.True, "Arrow input accepted: " + row.item);
            foreach (var row in harpoon.Inputs)
                Assert.That(world.Facilities.TryDepositItem("hunting-supply-field", row.item, row.units), Is.True, "Harpoon input accepted: " + row.item);
            Assert.That(world.Facilities.TryQueueProduction("hunting-supply-smith", arrow.Key, 6), Is.True);
            Assert.That(world.Facilities.TryQueueProduction("hunting-supply-field", harpoon.Key, 1), Is.True);

            // Explicit physical supply input, then real inventory commands. These are not manufactured outputs.
            foreach (var row in new[] { ("ammo:arrow", 6), ("tool:line-harpoon", 1) })
            {
                Assert.That(world.Facilities.TryDepositItem("hunting-supply-store", row.Item1, row.Item2), Is.True);
                Assert.That(world.Facilities.TryGetSnapshot("hunting-supply-store", out var inventory), Is.True);
                Assert.That(inventory.Inventory.Count(row.Item1), Is.EqualTo(row.Item2));
                Assert.That(inventory.Inventory.IndividualCount, Is.Zero, "Arrows and reusable harpoons remain counted goods.");
                string receiverId = row.Item1 == "ammo:arrow" ? "hunting-supply-smith" : "hunting-supply-field";
                Assert.That(world.Facilities.TryTransferItemForSetup("hunting-supply-store", receiverId, row.Item1, row.Item2), Is.True);
                Assert.That(world.Facilities.TryGetSnapshot("hunting-supply-store", out inventory), Is.True);
                Assert.That(inventory.Inventory.Count(row.Item1), Is.Zero);
                Assert.That(world.Facilities.TryGetSnapshot(receiverId, out var receiver), Is.True);
                Assert.That(receiver.Inventory.Count(row.Item1), Is.EqualTo(row.Item2));
                Assert.That(world.Facilities.TryTransferItemForSetup(receiverId, "hunting-supply-store", row.Item1, row.Item2), Is.True);
                Assert.That(world.Facilities.TryGetSnapshot("hunting-supply-store", out inventory), Is.True);
                Assert.That(inventory.Inventory.Count(row.Item1), Is.EqualTo(row.Item2), "Supply return preserves quantity.");
            }
            log.WriteLine("PASS hunting supply public contracts: actual Demo recipes and exact material/output quantities; research lock and explicit fixture unlock; workbench ingredient acceptance; counted arrow6/line-harpoon1 storage, transfer and return without duplication. Resident manufacturing, natural acquisition and hunting use were not exercised by this fixture.");

            void Recipe(ProductionRecipeOption recipe, string product, int units, params (string item, int units)[] inputs)
            {
                Assert.That(recipe.Product, Is.EqualTo(product));
                Assert.That(recipe.UnitsPerBatch, Is.EqualTo(units));
                Assert.That(recipe.AcceptsTarget(units), Is.True);
                CollectionAssert.AreEquivalent(inputs, recipe.Inputs.Select(row => (row.item, row.units)).ToArray());
                CollectionAssert.AreEqual(new[] { (product, units) }, recipe.Outputs.Select(row => (row.item, row.units)).ToArray());
            }
        }
    }
}
