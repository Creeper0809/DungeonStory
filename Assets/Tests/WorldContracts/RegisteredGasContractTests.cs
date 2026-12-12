using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RegisteredGasContractTests
    {
        private const string First = "gas.copper-mist", Second = "gas.amber-vapour";
        private readonly List<UnityEngine.Object> content = new();
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        private T New<T>() where T : ScriptableObject
        { var value = ScriptableObject.CreateInstance<T>(); content.Add(value); return value; }
        private static void Edit(UnityEngine.Object value, Action<SerializedObject> change)
        { using var data = new SerializedObject(value); change(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private static void List(SerializedObject data, string field, params UnityEngine.Object[] values)
        {
            var list = data.FindProperty(field); list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        private EnvironmentChannelSO Gas(string id)
        {
            var gas = New<EnvironmentChannelSO>();
            Edit(gas, data =>
            {
                data.FindProperty("id").stringValue = id;
                data.FindProperty("displayName").stringValue = id;
                data.FindProperty("registerGas").boolValue = true;
                data.FindProperty("diffusion").floatValue = .5f;
                data.FindProperty("airQualityPenalty").floatValue = 2;
                data.FindProperty("halfLifeSeconds").floatValue = 0;
            });
            return gas;
        }
        private WorldContentCatalogSO Catalog(params EnvironmentChannelSO[] gases)
        { var catalog = New<WorldContentCatalogSO>(); Edit(catalog, data => List(data, "channels", gases)); return catalog; }
        private static GridWorld Create(WorldContentCatalogSO catalog) => catalog.CreateWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        private static float Read(GridWorld world, string channel, int x = 0)
        { Assert.That(world.Environment.Query.TryGetValue(channel, new CellCoord(x, 0), out float value), Is.True); return value; }
        private static float Total(GridWorld world, string channel) => Enumerable.Range(0, 3).Sum(x => Read(world, channel, x));
        private static GridWorldSaveData Save(GridWorld world) => JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        private static GridWorld Reload(GridWorld world, GridWorldSaveData saved)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        private static void NoBuiltins(GridWorld world)
        {
            Assert.That(world.Environment.TryGetChannel(EnvironmentChannels.Smoke, out _), Is.False);
            Assert.That(world.Environment.TryGetChannel(EnvironmentChannels.ToxicGas, out _), Is.False);
        }
        [TearDown] public void Cleanup()
        { foreach (var value in content) UnityEngine.Object.DestroyImmediate(value); content.Clear(); }

        [Test]
        public void RegisteredGasesDiffuseAffectAirAndRestoreWithoutImplicitSpecies()
        {
            var first = Gas(First); var second = Gas(Second);
            var catalog = Catalog(first, second); var world = Create(catalog);
            NoBuiltins(world);
            Assert.That(world.Environment.GasDefinitions.Select(gas => gas.Channel), Is.EquivalentTo(new[] { First, Second }));
            world.Environment.Emissions.Deposit(new[] { new EnvironmentEmission(First, default, 32), new EnvironmentEmission(Second, default, 16) });
            world.Tick(1, Air);
            Assert.That(Read(world, First, 1), Is.GreaterThan(0));
            Assert.That(Read(world, Second, 1), Is.GreaterThan(0));
            Assert.That(Read(world, EnvironmentChannels.AirQuality), Is.LessThan(100));
            float original = Read(world, First), originalSecond = Read(world, Second);
            var duplicate = Gas(First);
            Edit(catalog, data => List(data, "channels", first, second, duplicate));
            Assert.Throws<ArgumentException>(() => Create(catalog));
            Assert.That(Read(world, First), Is.EqualTo(original));
            Assert.That(Read(world, Second), Is.EqualTo(originalSecond));
            Edit(catalog, data => List(data, "channels", first, second));
            var malformed = Save(world);
            malformed.environment.Single(row => row.id == "gas").payload = "{\"version\":-1,\"gases\":[]}";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(malformed, world, out var rejected, out var reason), Is.False);
            Assert.That(rejected, Is.Null); Assert.That(reason, Is.Not.Empty);
            Assert.That(Read(world, First), Is.EqualTo(original));
            Assert.That(Read(world, Second), Is.EqualTo(originalSecond));
            var restored = Reload(world, Save(world));
            NoBuiltins(restored);
            Assert.That(Read(restored, First), Is.EqualTo(original).Within(.51f));
            Assert.That(Read(restored, Second), Is.EqualTo(originalSecond).Within(.51f));
            var baseline = Reload(world, Save(world));
            restored.Environment.Emissions.Deposit(new[] { new EnvironmentEmission(First, default, 8) });
            restored.Tick(1, Air); baseline.Tick(1, Air);
            // The open world edge vents gas during both steps; compare equal boundaries and elapsed time.
            Assert.That(Total(restored, First), Is.GreaterThan(Total(baseline, First)));
        }

        [Test]
        public void EmptyGasCatalogCreatesAndRestoresWithNoGasSpecies()
        {
            var world = Create(Catalog());
            Assert.That(world.Environment.GasDefinitions, Is.Empty); NoBuiltins(world);
            var restored = Reload(world, Save(world));
            Assert.That(restored.Environment.GasDefinitions, Is.Empty); NoBuiltins(restored);
        }

        [Test]
        public void AuthoredCombustibleEmitsOnlyItsRegisteredGasAcrossReload()
        {
            var first = Gas(First); var second = Gas(Second); var catalog = Catalog(first, second);
            var wood = New<WorldItemSO>();
            Edit(wood, data => data.FindProperty("id").stringValue = "material:wood");
            var material = New<CombustionProfileSO>();
            Edit(material, data =>
            {
                data.FindProperty("id").stringValue = "fire:wood";
                data.FindProperty("gasChannel").objectReferenceValue = first;
                data.FindProperty("fuel").doubleValue = 20;
                data.FindProperty("smokePerFuel").floatValue = 4;
            });
            var combustible = New<FacilityCombustibleSO>();
            Edit(combustible, data => data.FindProperty("material").objectReferenceValue = material);
            var blueprint = New<FacilityBlueprintSO>();
            Edit(blueprint, data =>
            {
                data.FindProperty("id").stringValue = "facility:burnable";
                data.FindProperty("buildSeconds").floatValue = 1;
                List(data, "features", combustible);
                var materials = data.FindProperty("materials"); materials.arraySize = 1;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = wood;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
            });
            Edit(catalog, data => { List(data, "items", wood); List(data, "facilities", blueprint); });
            var world = Create(catalog);
            Assert.That(world.Facilities.Definitions.Single().Construction.Quantity(wood.Id), Is.EqualTo(1));
            Assert.That(world.Facilities.TryPlaceForSetup("burner", blueprint.Id, default, 0, out var reason), Is.True, reason);
            Assert.That(world.TryIgnite("burner", 1), Is.True);
            for (int i = 0; i < 6; i++) world.Tick(.2, Air);
            Assert.That(Total(world, First), Is.GreaterThan(0));
            Assert.That(Total(world, Second), Is.Zero); NoBuiltins(world);
            var restored = Reload(world, Save(world));
            float before = Total(restored, First);
            for (int i = 0; i < 6; i++) restored.Tick(.2, Air);
            Assert.That(Total(restored, First), Is.GreaterThan(before));
            Assert.That(Total(restored, Second), Is.Zero); NoBuiltins(restored);
        }
    }
}
