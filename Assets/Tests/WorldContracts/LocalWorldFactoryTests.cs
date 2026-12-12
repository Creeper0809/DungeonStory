using System;
using DungeonStory.World;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class LocalWorldFactoryTests
    {
        [Test]
        public void CreationCopiesLayoutInputAndNeedsNoPresentationObject()
        {
            var regions = new[] { new LocalCellRegion(new RectInt(1, 1, 2, 1), new CellData(TerrainKind.Ground, CellArea.Interior)) };
            var factory = Factory(regions);
            regions[0] = new LocalCellRegion(new RectInt(0, 0, 9, 9), new CellData(TerrainKind.DeepWater, CellArea.Blocked));
            var world = factory.Create(6, 4, new CellData(TerrainKind.Ground, CellArea.Exterior), null, out var inputs);
            Assert.That(world.Grid.TryGetCell(new CellCoord(1, 1), out var inside), Is.True);
            Assert.That(inside.Area, Is.EqualTo(CellArea.Interior));
            Assert.That(world.Grid.TryGetCell(new CellCoord(0, 0), out var outside), Is.True);
            Assert.That(outside.Area, Is.EqualTo(CellArea.Exterior));
            Assert.That(world.Grid.CellCount, Is.EqualTo(24));
            world.Environment.ValidateStep(0, inputs);
        }

        [Test]
        public void InvalidRegionRejectsAndTheSameFactoryCanCreateAValidSize()
        {
            var factory = Factory(new[] { new LocalCellRegion(new RectInt(2, 1, 3, 1), new CellData(TerrainKind.Ground, CellArea.Interior)) });
            Assert.Throws<ArgumentException>(() => factory.Create(4, 3, new CellData(TerrainKind.Ground, CellArea.Exterior), null, out _));
            var world = factory.Create(6, 3, new CellData(TerrainKind.Ground, CellArea.Exterior), null, out _);
            Assert.That(world.Grid.TryGetCell(new CellCoord(4, 1), out var value), Is.True);
            Assert.That(value.Area, Is.EqualTo(CellArea.Interior));
        }

        [Test]
        public void EmptyFactoryDoesNotPublishImplicitContent()
        {
            var world = Factory(Array.Empty<LocalCellRegion>()).Create(6, 3,
                new CellData(TerrainKind.Ground, CellArea.Interior), null, out _);
            Assert.That(world.Facilities.Definitions, Is.Empty);
            Assert.That(world.Facilities.ItemIds, Is.Empty);
            Assert.That(world.Construction.Ground.HarvestDefinitions, Is.Empty);
            Assert.That(world.Facilities.TryPlaceForSetup("implicit", "warehouse", default, 0, out _), Is.False);
        }

        private static LocalWorldFactory Factory(LocalCellRegion[] regions) => new(null, null,
            Array.Empty<BuilderProfileSO>(), regions, Array.Empty<LocalOutdoorGas>(), "contract");
    }
}
