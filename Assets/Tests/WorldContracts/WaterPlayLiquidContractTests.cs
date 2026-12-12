using System;
using System.Collections.Generic;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WaterPlayLiquidContractTests
    {
        private const string Person = "액체 놀이 주민", Oil = "test:play-oil";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [TestCase(false)]
        [TestCase(true)]
        public void WaterPermissionControlsPlayWhileOilStillAllowsSwimming(bool emptyPermission)
        {
            using var fixture = new Fixture(Oil, emptyPermission);
            var world = fixture.World;
            Assert.That(world.TryReadSwimming(Person, new CellCoord(7, 7), out _, out _), Is.True, "Oil remains a physical swimming medium.");
            double before = Fun(world);
            for (int i = 0; i < 120; i++)
            {
                world.Tick(.1, Air);
                Assert.That(Action(world), Is.Not.EqualTo("Water play"));
            }
            Assert.That(Fun(world), Is.EqualTo(before).Within(1e-9));
        }

        [Test]
        public void WaterPlayStartsOnlyWithItsAuthoredLiquidAndEmptyPermissionStaysIdle()
        {
            using var allowed = new Fixture("water", false);
            UntilPlaying(allowed.World);
            Assert.That(allowed.World.TryReadSwimming(Person, Position(allowed.World), out _, out _), Is.True);
            using var empty = new Fixture("water", true);
            for (int i = 0; i < 120; i++) { empty.World.Tick(.1, Air); Assert.That(Action(empty.World), Is.Not.EqualTo("Water play")); }
        }

        [Test]
        public void SameDepthOilReplacementStopsPlayAndJsonCannotResumeItsReward()
        {
            using var fixture = new Fixture("water", false);
            var world = fixture.World; UntilPlaying(world);
            CellCoord cell = Position(world); float depth = world.Liquids.DepthAt(cell);
            Assert.That(world.Facilities.TryPlaceForSetup("play:drain", "test:play-drain", cell, 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup("play:outlet", "test:play-outlet", cell, 0, out error), Is.True, error);
            Assert.That(world.Facilities.TryFillFluid("play:outlet", Oil, 1000), Is.True);
            world.Tick(.1, Air);
            Assert.That(world.Liquids.FluidAt(cell), Is.EqualTo(Oil));
            Assert.That(world.Liquids.DepthAt(cell), Is.EqualTo(depth).Within(.001));
            Assert.That(world.TryReadSwimming(Person, cell, out _, out _), Is.True, "Changing kind must preserve physical swimming.");
            double before = Fun(world);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out error), Is.True, error);
            Assert.That(Fun(restored), Is.EqualTo(before).Within(1e-9));
            world.Tick(.1, Air); restored.Tick(.1, Air);
            Assert.That(Action(world), Is.Not.EqualTo("Water play"));
            Assert.That(Action(restored), Is.Not.EqualTo("Water play"));
            Assert.That(Fun(world), Is.EqualTo(before).Within(1e-9));
            Assert.That(Fun(restored), Is.EqualTo(before).Within(1e-9));
        }

        [Test]
        public void UnregisteredAllowedLiquidReferenceRejectsCompilation()
        {
            using var fixture = new Fixture("water", false, false);
            var foreign = ScriptableObject.CreateInstance<WorldItemSO>();
            try
            {
                Edit(foreign, data => data.FindProperty("id").stringValue = "water");
                Edit(fixture.ActionDefinition, data => Refs(data.FindProperty("allowedLiquids"), foreign));
                Assert.Throws<ArgumentException>(() => fixture.Create("water"));
            }
            finally { Object.DestroyImmediate(foreign); }
        }

        private static string Action(GridWorld world) { Assert.That(world.Residents.TryRead(Person, out var resident), Is.True); return resident.Action; }
        private static CellCoord Position(GridWorld world) { Assert.That(world.Construction.Workforce.TryReadWorker(Person, out var worker), Is.True); return worker.Cell; }
        private static double Fun(GridWorld world) { Assert.That(world.Residents.TryReadNeed(Person, "need:fun", out double value), Is.True); return value; }
        private static void UntilPlaying(GridWorld world)
        {
            for (int i = 0; i < 200 && Action(world) != "Water play"; i++) world.Tick(.1, Air);
            Assert.That(Action(world), Is.EqualTo("Water play"));
        }
        private static void Edit(Object target, System.Action<SerializedObject> configure)
        { using var data = new SerializedObject(target); configure(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private static void Refs(SerializedProperty list, params Object[] values)
        { list.arraySize = values.Length; for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }

        private sealed class Fixture : IDisposable
        {
            private readonly List<Object> owned = new();
            private readonly WorldContentCatalogSO catalog;
            internal readonly ResidentWaterPlaySO ActionDefinition;
            internal GridWorld World;
            internal Fixture(string fluid, bool empty, bool create = true)
            {
                catalog = Clone(Load<WorldContentCatalogSO>("Demo/DemoCatalog.asset"));
                var routine = Clone(Load<ResidentRoutineSO>("Demo/Swimming/Swimming routine.asset"));
                var activity = Clone(Load<ResidentActivitySO>("Demo/Swimming/Water play.asset"));
                ActionDefinition = Clone(Load<ResidentWaterPlaySO>("Demo/Swimming/Water play action.asset"));
                var water = Load<WorldItemSO>("SandboxContent/Water.asset");
                var oil = New<WorldItemSO>(); Edit(oil, data => { data.FindProperty("id").stringValue = Oil; data.FindProperty("unitMassGrams").intValue = 1000; });
                Edit(ActionDefinition, data => { Refs(data.FindProperty("allowedLiquids"), empty ? Array.Empty<Object>() : new Object[] { water }); data.FindProperty("seconds").floatValue = 120; data.FindProperty("minimumTemperature").floatValue = -50; data.FindProperty("maximumTemperature").floatValue = 80; });
                Edit(activity, data => { data.FindProperty("action").objectReferenceValue = ActionDefinition; data.FindProperty("baseScore").floatValue = 10; });
                Edit(routine, data =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(data, .95f); ResidentNeedTests.ConfigureNeed(data, "need:fun", .2f, 0);
                    data.FindProperty("workSeconds").floatValue = 0; data.FindProperty("freeSeconds").floatValue = 120;
                    var schedule = data.FindProperty("dailySchedule"); schedule.arraySize = 24;
                    for (int i = 0; i < schedule.arraySize; i++) schedule.GetArrayElementAtIndex(i).intValue = (int)ResidentScheduleSlot.Leisure;
                    var activities = data.FindProperty("activities"); int replaced = 0;
                    for (int i = 0; i < activities.arraySize; i++)
                        if (activities.GetArrayElementAtIndex(i).objectReferenceValue is ResidentActivitySO original && original.Id == activity.Id)
                        { activities.GetArrayElementAtIndex(i).objectReferenceValue = activity; replaced++; }
                    Assert.That(replaced, Is.EqualTo(1));
                });
                var drain = Transfer("test:play-drain", water, false, OccupancyLayer.Utility);
                var outlet = Transfer("test:play-outlet", oil, true, OccupancyLayer.FloorOverlay);
                Edit(catalog, data =>
                {
                    data.FindProperty("residentRoutine").objectReferenceValue = routine;
                    data.FindProperty("defaultTraversal").objectReferenceValue = Load<TraversalProfileSO>("Demo/Swimming/Swimming traversal.asset");
                    var items = data.FindProperty("items"); items.GetArrayElementAtIndex(items.arraySize++).objectReferenceValue = oil;
                    var facilities = data.FindProperty("facilities"); facilities.GetArrayElementAtIndex(facilities.arraySize++).objectReferenceValue = drain; facilities.GetArrayElementAtIndex(facilities.arraySize++).objectReferenceValue = outlet;
                });
                if (create) World = Create(fluid);
            }
            internal GridWorld Create(string fluid)
            {
                const int width = 16, height = 14;
                var cells = new CellData[width * height]; var volumes = new List<LiquidCellVolume>();
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                {
                    int ground = x >= 5 && x <= 9 ? 4 : 7;
                    cells[y * width + x] = new CellData(TerrainKind.Ground, y <= ground ? CellArea.Blocked : CellArea.Exterior, isNaturalTerrain: y <= ground);
                    if (y > ground && y <= 7) volumes.Add(new LiquidCellVolume(new CellCoord(x, y), fluid, 1000));
                }
                var liquids = new LiquidDefinition(new[] { new LiquidMaterialDefinition("water", 1), new LiquidMaterialDefinition(Oil, .8) });
                var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior),
                    moduleFactories: null, builderProfiles: Array.Empty<BuilderProfileSO>(), initialCells: cells,
                    naturalEnvironment: new NaturalEnvironmentSetup(liquids, volumes, Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                var start = new CellCoord(4, 8);
                var policy = Load<TraversalProfileSO>("Demo/Swimming/Swimming traversal.asset").CreatePolicy(world.Environment);
                Assert.That(world.Grid.TryGetCell(new CellCoord(4, 7), out var support) && support.Area == CellArea.Blocked, Is.True, "The authored shoreline must be present below the spawn.");
                Assert.That(world.Navigation.CanOccupy(start, policy), Is.True, "The swimmer must have a standable shoreline spawn before creating its body.");
                Assert.That(world.Construction.Workforce.TryAdd(Person, start, 8, bodyPlanId: "body:human", origin: new CharacterOriginProfile(42, Array.Empty<InitialProficiency>(), Person, "beastfolk")), Is.True, "The registered human body and beastfolk origin must spawn on the verified shoreline.");
                Assert.That(world.Residents.TryEnroll(Person), Is.True); return world;
            }
            private FacilityBlueprintSO Transfer(string id, WorldItemSO fluid, bool outlet, OccupancyLayer layer)
            {
                var inventory = New<FacilityInventorySO>(); Edit(inventory, data => { data.FindProperty("transport").intValue = (int)TransportRole.None; data.FindProperty("capacity").intValue = 0; data.FindProperty("fluidCapacity").intValue = 1000; });
                var transfer = New<FacilityLiquidTransferSO>(); Edit(transfer, data => { data.FindProperty("fluid").objectReferenceValue = fluid; data.FindProperty("unitsPerSecond").floatValue = 1000000; data.FindProperty("terrainOutlet").boolValue = outlet; data.FindProperty("source").intValue = (int)(outlet ? FacilityLiquidSource.Tank : FacilityLiquidSource.Terrain); });
                var result = New<FacilityBlueprintSO>();
                Edit(result, data =>
                {
                    data.FindProperty("id").stringValue = id;
                    data.FindProperty("layer").intValue = (int)layer;
                    data.FindProperty("support").intValue = (int)SupportRequirement.None;
                    data.FindProperty("allowsWaterPlacement").boolValue = true;
                    data.FindProperty("buildSeconds").floatValue = 1;
                    var materials = data.FindProperty("materials"); materials.arraySize = 1;
                    var material = materials.GetArrayElementAtIndex(0);
                    material.FindPropertyRelative("item").objectReferenceValue = Load<WorldItemSO>("SandboxContent/Stone.asset");
                    material.FindPropertyRelative("units").intValue = 1;
                    Refs(data.FindProperty("features"), inventory, transfer);
                });
                return result;
            }
            private T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); owned.Add(value); return value; }
            private T Clone<T>(T source) where T : Object { var value = Object.Instantiate(source); owned.Add(value); return value; }
            private static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>("Assets/Settings/World/" + path) ?? throw new InvalidOperationException(path);
            public void Dispose() { for (int i = owned.Count - 1; i >= 0; i--) Object.DestroyImmediate(owned[i]); }
        }
    }
}
