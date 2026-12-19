using System;
using System.Linq;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        // Paused, isolated Demo only. Keep starting supplies and residents' equipped instances intact.
        private static int SeedStockFixture()
        {
            var world = host.World;
            var stone = world.Facilities.Snapshots.Single(f => f.Id == "demo-dungeon-stone");
            var additions = world.Facilities.ItemIds.Where(id => stone.Inventory.Count(id) == 0)
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var counted = additions.Where(world.Facilities.AcceptsCountedItem)
                .Select((id, index) => (id, units: 1 + (index * 37 + 13) % 113)).ToArray();
            var individual = additions.Where(id => world.Facilities.RequiresIdentity(id)).ToArray();
            Assert.That(counted.Length + individual.Length, Is.EqualTo(additions.Length));
            Assert.That(individual.Length, Is.LessThanOrEqualTo(stone.Inventory.Capacity - stone.Inventory.Total));

            // Divide the sample stock among nearby ground stores, as each distinct material has a world sprite.
            const int perPile = 10;
            var cells = Enumerable.Range(0, world.Grid.Width).OrderBy(x => Math.Abs(x - stone.Cell.X)).ToArray();
            int cursor = 0;
            for (int begin = 0; begin < counted.Length; begin += perPile)
            {
                string pile = "stock-hud-ground-store-" + begin;
                var batch = counted.Skip(begin).Take(perPile).ToArray();
                int capacity = batch.Sum(row => row.units);
                string failure = null;
                bool placed = false;
                while (cursor < cells.Length)
                {
                    var cell = new CellCoord(cells[cursor++], stone.Cell.Y);
                    if (!world.Construction.TryAddSupply(pile, cell, capacity, out failure)) continue;
                    placed = true;
                    break;
                }
                Assert.That(placed, Is.True, failure);
                foreach (var row in batch)
                    Assert.That(world.Construction.TryDepositSupply(pile, row.id, row.units), Is.True, row.id);
                var ground = world.Construction.SupplySnapshots.Single(s => s.IsStockpile && s.Id == pile).Inventory;
                foreach (var row in batch)
                    Assert.That(ground.Available(row.id), Is.EqualTo(row.units), row.id);
            }
            foreach (string id in individual)
                Assert.That(world.TryCreateIndividualItemForSetup(stone.Id, id, out _), Is.True, id);
            var current = world.Facilities.Snapshots.Single(f => f.Id == stone.Id).Inventory;
            Assert.That(current.IndividualCount, Is.EqualTo(stone.Inventory.IndividualCount + individual.Length));
            return additions.Length;
        }
    }
}
