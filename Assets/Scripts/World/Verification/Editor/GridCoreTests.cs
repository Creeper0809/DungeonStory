using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Editor
{
    public sealed class GridCoreTests
    {
        [Test]
        public static void WorldAssembliesKeepWriteAccessWithTheirOwners()
        {
            var grid = typeof(WorldGrid).Assembly;
            var composition = typeof(GridWorld).Assembly;
            var actors = typeof(Residents.ResidentBodySystem).Assembly;
            var residents = typeof(Residents.ResidentSystem).Assembly;
            var shops = typeof(Industry.ShopSystem).Assembly;
            var saveFiles = typeof(Persistence.GridSandboxSaveFile).Assembly;
            var contentDefinitions = typeof(Content.WorldTagSO).Assembly;
            var view = typeof(Presentation.GridWorldBehaviour).Assembly;
            var contracts = typeof(DungeonStory.Tests.WorldContracts.SpatialAuditTests).Assembly;
            foreach (var owner in new[] { typeof(Industry.FacilitySystem).Assembly, typeof(Construction.ConstructionSystem).Assembly,
                         typeof(Persistence.WorldCheckpoint).Assembly, typeof(MedicalOperations).Assembly,
                         typeof(WorldAdmissions).Assembly, typeof(Production.ProductionOrder).Assembly })
            {
                Assert.That(owner, Is.Not.SameAs(composition));
                Assert.That(owner.GetReferencedAssemblies().Select(a => a.Name), Does.Not.Contain(composition.GetName().Name));
            }
            Assert.That(typeof(Industry.IFacilityWorld).IsAssignableFrom(typeof(GridWorld)), Is.False);
            Assert.That(typeof(Construction.IConstructionSpace).IsAssignableFrom(typeof(GridWorld)), Is.False);
            Assert.That(grid.GetName().Name, Is.EqualTo("DungeonStory.World.Grid"));
            Assert.That(composition.GetName().Name, Is.EqualTo("DungeonStory.World.Composition"));
            Assert.That(view.GetName().Name, Is.EqualTo("DungeonStory.World.Presentation"));
            Assert.That(actors.GetName().Name, Is.EqualTo("DungeonStory.World.Actors"));
            Assert.That(residents.GetName().Name, Is.EqualTo("DungeonStory.World.Residents"));
            Assert.That(shops.GetName().Name, Is.EqualTo("DungeonStory.World.Shops"));
            Assert.That(saveFiles.GetName().Name, Is.EqualTo("DungeonStory.World.SaveFiles"));
            Assert.That(typeof(Persistence.GridWorldPersistence).Assembly, Is.SameAs(saveFiles));
            Assert.That(typeof(Industry.ShopCheckpoint).Assembly, Is.SameAs(shops));
            Assert.That(typeof(GridWorld).GetProperty(nameof(GridWorld.Shops)).PropertyType, Is.EqualTo(typeof(Industry.ShopSystem)));
            Assert.That(typeof(Residents.IResidentStationWork).IsAssignableFrom(typeof(Industry.ShopSystem)), Is.False);
            Assert.That(typeof(Content.ResidentRoutineSO).Assembly, Is.SameAs(residents));
            Assert.That(contentDefinitions.GetName().Name, Is.EqualTo("DungeonStory.World.ContentDefinitions"));
            Assert.That(typeof(Residents.IResidentWork).Assembly, Is.SameAs(residents));
            Assert.That(typeof(Residents.IResidentServices).Assembly, Is.SameAs(residents));
            Assert.That(typeof(Residents.IResidentServices).IsAssignableFrom(typeof(Industry.FacilitySystem)), Is.False);
            foreach (var dependency in residents.GetReferencedAssemblies())
                Assert.That(dependency.Name, Is.Not.EqualTo(composition.GetName().Name).And.Not.EqualTo(view.GetName().Name));
            var actorReferences = actors.GetReferencedAssemblies().Select(a => a.Name);
            Assert.That(actorReferences, Does.Contain(grid.GetName().Name));
            Assert.That(actorReferences, Does.Not.Contain(composition.GetName().Name));
            Assert.That(actorReferences, Does.Not.Contain(view.GetName().Name));
            Assert.That(grid.GetReferencedAssemblies().Select(a => a.Name), Does.Not.Contain(actors.GetName().Name));
            Assert.That(typeof(Navigation.NavigationService).Assembly, Is.SameAs(grid));
            Assert.That(typeof(DungeonStory.World.Environment.EnvironmentSimulation).Assembly, Is.SameAs(grid));
            Assert.That(typeof(Authoring.GridDefinitionSO).Assembly, Is.SameAs(view));

            foreach (var owner in new[] { typeof(Inventory.StockInventory).Assembly, typeof(Hauling.HaulPlanner).Assembly,
                         typeof(Construction.BuildSpecification).Assembly, typeof(Industry.FacilityNetworkLayout).Assembly,
                         typeof(Medicine.MedicalProcedure).Assembly, typeof(Industry.DefenseSystem).Assembly,
                         typeof(CustodySimulation).Assembly })
            {
                Assert.That(owner, Is.Not.SameAs(composition));
                var references = owner.GetReferencedAssemblies().Select(name => name.Name);
                Assert.That(references, Does.Not.Contain(composition.GetName().Name));
                Assert.That(references, Does.Not.Contain(view.GetName().Name));
                Assert.That(owner.GetCustomAttributes<InternalsVisibleToAttribute>(), Is.Empty, owner.GetName().Name);
            }

            Assert.That(grid.GetReferencedAssemblies().Select(a => a.Name), Does.Not.Contain(composition.GetName().Name));
            Assert.That(composition.GetReferencedAssemblies().Select(a => a.Name), Does.Not.Contain(view.GetName().Name));
            Assert.That(grid.GetReferencedAssemblies().Select(a => a.Name), Does.Not.Contain(view.GetName().Name));
            var shopReferences = shops.GetReferencedAssemblies().Select(a => a.Name);
            Assert.That(shopReferences, Does.Not.Contain(composition.GetName().Name));
            Assert.That(shopReferences, Does.Not.Contain(view.GetName().Name));
            Assert.That(saveFiles.GetReferencedAssemblies().Select(a => a.Name), Does.Contain(composition.GetName().Name));
            Assert.That(composition.GetReferencedAssemblies().Select(a => a.Name), Does.Not.Contain(saveFiles.GetName().Name));
            foreach (var owner in new[] { grid, actors, residents, contentDefinitions, shops, saveFiles, composition, view })
            {
                var friends = owner.GetCustomAttributes<InternalsVisibleToAttribute>()
                    .Select(a => new AssemblyName(a.AssemblyName).Name);
                Assert.That(friends, Does.Not.Contain(contracts.GetName().Name), owner.GetName().Name);
                if (owner != view) Assert.That(friends, Does.Not.Contain(view.GetName().Name));
                Assert.That(friends, Does.Not.Contain(shops.GetName().Name));
                Assert.That(friends, Does.Not.Contain(saveFiles.GetName().Name));
                if (owner == shops || owner == saveFiles) Assert.That(friends, Is.Empty, owner.GetName().Name);
                if (owner == grid || owner == actors || owner == residents || owner == contentDefinitions)
                    Assert.That(friends, Does.Not.Contain(composition.GetName().Name));
            }
        }

        [Test]
        public static void BoundsRejectNegativeAndUpperEdges()
        {
            var grid = new GridWorld(7, 4, new CellData(TerrainKind.ShallowWater, CellArea.Exterior)).Grid;
            Assert.That(grid.CellCount, Is.EqualTo(28));
            Assert.That(grid.TryGetCell(new CellCoord(6, 3), out var cell), Is.True);
            Assert.That(cell.Terrain, Is.EqualTo(TerrainKind.ShallowWater));
            Assert.That(cell.Area, Is.EqualTo(CellArea.Exterior));
            foreach (var p in new[] { new CellCoord(-1, 0), new CellCoord(0, -1), new CellCoord(7, 0), new CellCoord(0, 4) })
            {
                Assert.That(grid.Contains(p), Is.False);
                Assert.That(grid.TryGetCell(p, out _), Is.False);
            }
        }

        [Test]
        public static void InvalidDefinitionsFailWithoutClamping()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new GridWorld(0, 3, default));
            Assert.Throws<ArgumentOutOfRangeException>(() => new GridWorld(3, -1, default));
            Assert.Throws<OverflowException>(() => new GridWorld(int.MaxValue, 2, default));
            Assert.Throws<ArgumentException>(() => new GridWorld(3, 2, new CellData((TerrainKind)99, CellArea.Interior)));
        }

        [Test]
        public static void FloorPitchAndNegativeCoordinatesAreNotRoundedOrClamped()
        {
            var map = new GridCoordinates(2, 3, Matrix4x4.identity);
            Assert.That(map.WorldToCell(new Vector3(3.99f, 5.99f)), Is.EqualTo(new CellCoord(1, 1)));
            Assert.That(map.WorldToCell(new Vector3(4, 6)), Is.EqualTo(new CellCoord(2, 2)));
            Assert.That(map.WorldToCell(new Vector3(-0.01f, -0.01f)), Is.EqualTo(new CellCoord(-1, -1)));
            Assert.That(map.GetCellOriginWorld(new CellCoord(2, 1)), Is.EqualTo(new Vector3(4, 3)));
            Assert.That(map.GetCellCenterWorld(new CellCoord(2, 1)), Is.EqualTo(new Vector3(5, 4.5f)));
        }

        [Test]
        public static void TranslatedRotatedScaledCentersRoundTrip()
        {
            var matrix = Matrix4x4.TRS(new Vector3(-17, 9, 2), Quaternion.Euler(0, 0, 28), new Vector3(2, 0.75f, 1));
            var map = new GridCoordinates(1.25f, 2.5f, matrix);
            foreach (var cell in new[] { new CellCoord(0, 0), new CellCoord(13, 4), new CellCoord(-3, -2) })
                Assert.That(map.WorldToCell(map.GetCellCenterWorld(cell)), Is.EqualTo(cell));
        }

        [Test]
        public static void InvalidMappingAndWorldPointFailExplicitly()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new GridCoordinates(float.NaN, 3, Matrix4x4.identity));
            Assert.Throws<ArgumentOutOfRangeException>(() => new GridCoordinates(1, 0, Matrix4x4.identity));
            Assert.Throws<ArgumentException>(() => new GridCoordinates(1, 3, Matrix4x4.zero));
            var map = new GridCoordinates(1, 3, Matrix4x4.identity);
            Assert.Throws<ArgumentOutOfRangeException>(() => map.WorldToCell(new Vector3(float.PositiveInfinity, 0)));
        }

        [Test]
        public static void WorldsOwnIndependentStateAndCoordinateIdentity()
        {
            var first = new GridWorld(2, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            var second = new GridWorld(5, 2, new CellData(TerrainKind.DeepWater, CellArea.Exterior));
            Assert.That(first.Grid, Is.Not.SameAs(second.Grid));
            Assert.That(first.Grid.TryGetCell(new CellCoord(1, 1), out var a), Is.True);
            Assert.That(second.Grid.TryGetCell(new CellCoord(1, 1), out var b), Is.True);
            Assert.That(a.Terrain, Is.Not.EqualTo(b.Terrain));
            Assert.That(new CellCoord(1, 2) == new CellCoord(1, 2), Is.True);
            Assert.That(new CellCoord(1, 2) == new CellCoord(2, 1), Is.False);
        }
    }
}
