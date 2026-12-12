using TerrainGenerationTestProfiles = DungeonStory.Tests.WorldContracts.TerrainGenerationTestProfiles;
using System;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using NUnit.Framework;

namespace DungeonStory.World.Contracts.Tests
{
    public sealed class TerrainStartLandContractTests
    {
        [TestCase(61429, 128)]
        [TestCase(73911, 128)]
        [TestCase(61429, 192)]
        [TestCase(73911, 192)]
        public void DryLandMargin_ReservesConnectedBuildingGroundAndNearbyWater(int seed, int width)
        {
            var start = new TerrainStartFootprint(2, 9, 9, 3, CellArea.Interior, true, 18);
            var settings = TerrainGenerationTestProfiles.Settings(4, 1, 3, 0, 3, 3, 3, 100, 100);
            var profile = TerrainGenerationTestProfiles.Profile(24, 4, 4, 2, 1000, "spring", "ore",
                caves: new LocalCaveProfile(1, 10, 3, 3), distribution: settings);
            var result = LocalTerrainGenerator.Generate(seed, "home/land", width, 40, profile, start);
            var cells = result.CopyCells();
            int left = start.X + result.StartOffset.X, right = left + start.Width;
            Assert.AreEqual((width - start.Width) / 2, left);
            Assert.AreEqual(24 - start.Y, result.StartOffset.Y);
            CollectionAssert.AreEqual(cells, LocalTerrainGenerator.Generate(seed, "home/land", width, 40, profile, start).CopyCells());
            for (int x = left - 18; x < right + 18; x++)
            {
                Assert.AreEqual(CellArea.Blocked, cells[23 * width + x].Area, "Building ground needs continuous support.");
                for (int y = 24; y < 27; y++)
                    Assert.AreEqual(x >= left && x < right ? CellArea.Interior : CellArea.Exterior,
                        cells[y * width + x].Area, "Only the authored footprint becomes interior.");
            }
            int firstWater = width;
            foreach (var water in result.Lakes)
            {
                if (water.Cell.Y < 23) continue; // Underground reservoirs remain independent.
                Assert.IsFalse(water.Cell.X >= left - 18 && water.Cell.X < right + 18);
                if (water.Cell.X >= right + 18) firstWater = Math.Min(firstWater, water.Cell.X);
            }
            Assert.Less(firstWater, right + 18 + profile.Relief + 5, "The first enabled basin stays beside the protected land.");
            int previous = 24;
            for (int x = right + 18; x <= firstWater; x++)
            {
                int top = 0;
                for (int y = 39; y >= 0; y--)
                    if (cells[y * width + x].Area == CellArea.Blocked) { top = y + 1; break; }
                Assert.LessOrEqual(Math.Abs(top - previous), 1, "Water access must have one-cell steps.");
                previous = top;
            }
        }

        [Test]
        public void DryLandMargin_RejectsInsufficientLandAndLakeSpace()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new TerrainStartFootprint(2, 9, 9, 3, dryLandMargin: -1));
            var start = new TerrainStartFootprint(2, 9, 9, 3, CellArea.Exterior, true, 18);
            var settings = TerrainGenerationTestProfiles.Settings(4, 1, 0, 0, 0, 0, 0, 100, 100);
            var profile = TerrainGenerationTestProfiles.Profile(24, 4, 4, 2, 1000, "spring", "ore", distribution: settings);
            Assert.Throws<ArgumentException>(() => LocalTerrainGenerator.Generate(61429, "home/land", 44, 40, profile, start));
            Assert.Throws<ArgumentException>(() => LocalTerrainGenerator.Generate(61429, "home/land", 48, 40, profile, start));
            var none = TerrainGenerationTestProfiles.Profile(24, 4, 4, 2, 1000, "spring", "ore",
                distribution: TerrainGenerationTestProfiles.Settings(4, 0, 0, 0, 0, 0, 0, 100, 100));
            Assert.IsEmpty(LocalTerrainGenerator.Generate(61429, "home/land", 48, 40, none, start).Lakes);
        }
    }
}
