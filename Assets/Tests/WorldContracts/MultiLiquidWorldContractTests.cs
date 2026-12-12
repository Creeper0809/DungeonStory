using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class MultiLiquidWorldContractTests
    {
        public const int Width = 16, Height = 10;
        public const string OilKind = "contract-oil";
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        // Controlled basin input for contracts/rendering, without residents, automatic
        // sources or precipitation. Initial liquid pollution is explicitly zero.
        public sealed class Fixture : IDisposable
        {
            private readonly WorldContentCatalogSO catalog;
            private readonly CellData[] cells;
            public readonly GridWorld World;
            public readonly WorldItemSO Oil;
            public readonly WorldItemSO Water;
            public readonly WorldItemSO RawWater;
            internal Fixture(int basinLeft, int basinRight)
            {
                if (basinLeft < 1 || basinRight > Width - 2 || basinLeft > 5 || basinRight < 8)
                    throw new ArgumentOutOfRangeException(nameof(basinLeft), "The basin must stay inside the world and include every initial liquid column x5..8.");
                catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                Oil = ScriptableObject.CreateInstance<WorldItemSO>(); Oil.name = "Contract basin oil";
                Water = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset");
                cells = new CellData[Width * Height];
                for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++)
                    cells[y * Width + x] = new CellData(TerrainKind.Ground,
                        x < basinLeft || x > basinRight || y == 0 ? CellArea.Blocked : CellArea.Interior, isNaturalTerrain: true);
                try
                {
                    using (var item = new SerializedObject(Oil))
                    {
                        item.FindProperty("id").stringValue = OilKind; item.FindProperty("displayName").stringValue = "Contract oil";
                        item.FindProperty("handling").enumValueIndex = (int)WorldItemHandling.Counted;
                        item.FindProperty("unitMassGrams").intValue = 700; item.ApplyModifiedPropertiesWithoutUndo();
                    }
                    using (var settings = new SerializedObject(catalog))
                    {
                        RawWater = (WorldItemSO)settings.FindProperty("naturalDrinkingWater").objectReferenceValue;
                        Assert.That(RawWater, Is.Not.Null, "Keep the catalog's explicitly authored counted intake output.");
                        var items = settings.FindProperty("items"); bool registeredWater = false;
                        for (int i = 0; i < items.arraySize; i++)
                        {
                            var known = (WorldItemSO)items.GetArrayElementAtIndex(i).objectReferenceValue;
                            Assert.That(known.Id, Is.Not.EqualTo(OilKind)); registeredWater |= known == Water;
                        }
                        Assert.That(registeredWater, Is.True);
                        items.GetArrayElementAtIndex(items.arraySize++).objectReferenceValue = Oil;
                        settings.FindProperty("naturalDrinkingFluid").objectReferenceValue = Water;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                    }
                    var volumes = new List<LiquidCellVolume>();
                    for (int x = 5; x <= 8; x++) volumes.Add(new LiquidCellVolume(new CellCoord(x, 5), Water.Id, 1000));
                    for (int x = 6; x <= 8; x++) volumes.Add(new LiquidCellVolume(new CellCoord(x, 3), Oil.Id, 1000));
                    World = CreateCandidate(new LiquidDefinition(new[] {
                        new LiquidMaterialDefinition(Water.Id, 1), new LiquidMaterialDefinition(Oil.Id, .7) }), volumes);
                }
                catch { Dispose(); throw; }
            }
            internal GridWorld CreateCandidate(LiquidDefinition definition, IReadOnlyList<LiquidCellVolume> volumes)
            {
                var environment = new NaturalEnvironmentSetup(definition, volumes,
                    Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>());
                return catalog.CreateWorld(Width, Height, new CellData(TerrainKind.Ground, CellArea.Interior),
                    moduleFactories: null, builderProfiles: Array.Empty<BuilderProfileSO>(), initialCells: cells, naturalEnvironment: environment);
            }
            public void Dispose() { if (catalog != null) Object.DestroyImmediate(catalog); if (Oil != null) Object.DestroyImmediate(Oil); }
        }
        public static Fixture CreateFixture(int basinLeft = 1, int basinRight = Width - 2) => new Fixture(basinLeft, basinRight);
        private static long Units(GridWorld world, string kind) => world.Liquids.OccupiedCells.Sum(cell =>
            world.Liquids.FluidAt(cell) == kind ? (long)world.Liquids.UnitsAt(cell) : 0L);
        private static GridWorldSaveData Save(GridWorld world) => JsonUtility.FromJson<GridWorldSaveData>(
            JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        private static string LiquidPayload(GridWorldSaveData save) => save.environment.Single(e => e.id == LiquidSimulation.ModuleId).payload;
        private static void AssertState(GridWorld world, Fixture fixture)
        {
            Assert.That(Units(world, fixture.Water.Id), Is.EqualTo(4000)); Assert.That(Units(world, fixture.Oil.Id), Is.EqualTo(3000));
            Assert.That(world.Liquids.TotalUnits, Is.EqualTo(7000)); Assert.That(world.Liquids.Materials.Count, Is.EqualTo(2));
            Assert.That(world.Liquids.TryReadMaterial(fixture.Water.Id, out var water), Is.True); Assert.That(water.Density, Is.EqualTo(1));
            Assert.That(world.Liquids.TryReadMaterial(fixture.Oil.Id, out var oil), Is.True); Assert.That(oil.Density, Is.EqualTo(.7));
            Assert.That(world.Liquids, Is.InstanceOf<ILiquidPollutionQuery>());
            Assert.That(((ILiquidPollutionQuery)world.Liquids).TotalPollutionMass, Is.Zero);
            var metadata = Save(world).naturalEnvironment;
            Assert.That(metadata.naturalDrinkingWater, Is.EqualTo(fixture.RawWater.Id));
            Assert.That(metadata.naturalDrinkingFluid, Is.EqualTo(fixture.Water.Id));
            Assert.That(metadata.naturalDrinkingWater, Is.Not.EqualTo(metadata.naturalDrinkingFluid));
            Assert.That(metadata.resources.definitions, Is.Empty); Assert.That(metadata.resources.sites, Is.Empty);
        }
        [Test]
        public void CatalogAddsCountedOilAndPreservesTypedFlowAndIntakeMetadataAcrossWorldJson()
        {
            using var fixture = CreateFixture(); var world = fixture.World;
            Assert.That(world.Facilities.AcceptsCountedItem(fixture.Oil.Id), Is.True);
            AssertState(world, fixture); string initial = LiquidPayload(Save(world));
            for (int i = 0; i < 20; i++) world.Tick(.1, Air);
            AssertState(world, fixture);
            var saved = Save(world); Assert.That(LiquidPayload(saved), Is.Not.EqualTo(initial), "Actual gravity/lateral flow changes occupied parcels.");
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var resumed, out var reason), Is.True, reason);
            AssertState(resumed, fixture);
            for (int i = 0; i < 20; i++) resumed.Tick(.1, Air);
            AssertState(resumed, fixture);
        }
        [Test]
        public void InvalidMaterialAndJsonDefinitionsRejectWithoutChangingWorldQuantitiesOrHeldPickup()
        {
            using var fixture = CreateFixture(); var world = fixture.World;
            var stockCell = new CellCoord(2, 1);
            Assert.That(world.Construction.Ground.TryDrop(stockCell, "wood", 6), Is.True);
            Assert.That(world.Construction.Ground.TryReservePickup(stockCell, "wood", "contract-hauler", 2, out var pickup), Is.True);
            string before = LiquidPayload(Save(world));
            Assert.Throws<ArgumentException>(() => fixture.CreateCandidate(new LiquidDefinition(new[] {
                new LiquidMaterialDefinition(fixture.Water.Id, 1), new LiquidMaterialDefinition("unregistered-oil", .7) }),
                new[] { new LiquidCellVolume(new CellCoord(6, 5), "unregistered-oil", 1000) }));
            for (int invalid = 0; invalid < 4; invalid++)
            {
                var saved = Save(world);
                if (invalid == 0)
                {
                    string original = LiquidPayload(saved);
                    string corrupted = original.Replace("\"kind\":\"" + fixture.Oil.Id + "\"", "\"kind\":\"unregistered-kind\"");
                    Assert.That(corrupted, Is.Not.EqualTo(original), "The malformed-kind case must alter the actual liquid payload.");
                    saved.environment.Single(e => e.id == LiquidSimulation.ModuleId).payload = corrupted;
                }
                if (invalid == 1) saved.naturalEnvironment.materials[1].fluidKind = saved.naturalEnvironment.materials[0].fluidKind;
                if (invalid == 2) saved.naturalEnvironment.materials[1].density = 0;
                if (invalid == 3) saved.naturalEnvironment.materials[1].density = .9;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out var reason), Is.False, "Malformed material case " + invalid);
                Assert.That(reason, Is.Not.Empty);
                Assert.That(LiquidPayload(Save(world)), Is.EqualTo(before)); AssertState(world, fixture);
                Assert.That(pickup.IsUsable, Is.True); Assert.That(world.Construction.Ground.ReadPilesAt(stockCell).Single().Inventory.Count("wood"), Is.EqualTo(6));
                Assert.That(world.Construction.Ground.ReadPilesAt(stockCell).Single().Inventory.Available("wood"), Is.EqualTo(4));
            }
            pickup.Release(); Assert.That(world.Construction.Ground.ReadPilesAt(stockCell).Single().Inventory.Available("wood"), Is.EqualTo(6));
        }
    }
}
