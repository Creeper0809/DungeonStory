using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WeatherWorldContractTests
    {
        private readonly List<Object> assets = new();
        private T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); assets.Add(value); return value; }
        [TearDown] public void Dispose() { foreach (var value in assets) Object.DestroyImmediate(value); assets.Clear(); }
        private static void Edit(Object value, Action<SerializedObject> action)
        { using var data = new SerializedObject(value); action(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private static void References(SerializedObject data, string key, params Object[] values)
        {
            var list = data.FindProperty(key); list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        private (WorldContentCatalogSO catalog, WeatherEventSO fog, EnvironmentChannelSO gas) Content()
        {
            var gas = New<EnvironmentChannelSO>();
            Edit(gas, d => { d.FindProperty("id").stringValue = "gas:weather-mist"; d.FindProperty("registerGas").boolValue = true;
                d.FindProperty("displayName").stringValue = "안개"; d.FindProperty("diffusion").floatValue = .5f; });
            var clear = New<WeatherEventSO>();
            Edit(clear, d => { d.FindProperty("id").stringValue = "weather:clear"; d.FindProperty("displayName").stringValue = "맑음"; });
            var fog = New<WeatherEventSO>();
            Edit(fog, d => {
                d.FindProperty("id").stringValue = "weather:mist"; d.FindProperty("displayName").stringValue = "독안개";
                d.FindProperty("temperatureOffset").floatValue = 5; d.FindProperty("lightMultiplier").floatValue = .5f;
                d.FindProperty("fogOpacity").floatValue = .4f; d.FindProperty("windMultiplier").floatValue = 2;
                var gases = d.FindProperty("outdoorGases"); gases.arraySize = 1;
                gases.GetArrayElementAtIndex(0).FindPropertyRelative("channel").objectReferenceValue = gas;
                gases.GetArrayElementAtIndex(0).FindPropertyRelative("concentration").floatValue = 25;
            });
            var weather = New<WeatherProfileSO>();
            Edit(weather, d => {
                d.FindProperty("clearWeather").objectReferenceValue = clear;
                d.FindProperty("cycleMinutes").intValue = 4;
                d.FindProperty("minimumPrecipitationMinutes").intValue = 4; d.FindProperty("maximumPrecipitationMinutes").intValue = 4;
                d.FindProperty("transitionMinutes").intValue = 1; d.FindProperty("precipitationProbability").floatValue = 1;
                d.FindProperty("minimumIntensity").floatValue = 1; d.FindProperty("maximumIntensity").floatValue = 1;
                var choices = d.FindProperty("choices"); choices.arraySize = 1;
                choices.GetArrayElementAtIndex(0).FindPropertyRelative("warmWeather").objectReferenceValue = fog;
                choices.GetArrayElementAtIndex(0).FindPropertyRelative("coldWeather").objectReferenceValue = fog;
                choices.GetArrayElementAtIndex(0).FindPropertyRelative("weight").doubleValue = 1;
            });
            var calendar = New<WorldCalendarSO>();
            Edit(calendar, d => { d.FindProperty("secondsPerDay").floatValue = 1440;
                d.FindProperty("startHour").floatValue = 0; d.FindProperty("dailyTemperatureSwing").floatValue = 0; });
            var catalog = New<WorldContentCatalogSO>();
            Edit(catalog, d => { References(d, "channels", gas); d.FindProperty("calendar").objectReferenceValue = calendar;
                d.FindProperty("weather").objectReferenceValue = weather; });
            return (catalog, fog, gas);
        }
        private static GridWorld Create(WorldContentCatalogSO catalog) => catalog.CreateNewGame(3, 3,
            new CellData(TerrainKind.Ground, CellArea.Exterior), seed: 41);

        [Test]
        public void AuthoredDryFogChangesActualClimateAndGasAndResumesAfterJson()
        {
            var content = Content(); var world = Create(content.catalog);
            var air = new EnvironmentStepInputs(30, 80, outdoorGases: new[] { new OutdoorGas(content.gas.Id, 3) });
            world.Tick(2.25, air);
            Assert.That(world.Weather.Id, Is.EqualTo("weather:mist"));
            Assert.That(world.Weather.PrecipitationIntensity, Is.Zero);
            var projected = world.ReadEnvironmentInputs(air);
            Assert.That(projected.OutdoorTemperature, Is.EqualTo(world.Calendar.OutdoorTemperature + 5));
            Assert.That(projected.OutdoorLight, Is.EqualTo(MathF.Round(world.Calendar.OutdoorLight * .5f * 10) / 10));
            Assert.That(projected.OutdoorGases.Single().Concentration, Is.EqualTo(25));
            Assert.That(air.OutdoorGases.Single().Concentration, Is.EqualTo(3));
            Assert.That(ReferenceEquals(projected, world.ReadEnvironmentInputs(air)), Is.True);
            Assert.That(world.Environment.Query.TryGetValue(content.gas.Id, default, out float exposure), Is.True);
            Assert.That(exposure, Is.GreaterThan(0));
            var saved = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            Assert.That(restored.Weather.Id, Is.EqualTo(world.Weather.Id));
            Assert.That(restored.ReadEnvironmentInputs(air).OutdoorGases.Single().Concentration, Is.EqualTo(25));
            world.Tick(.25, air); restored.Tick(.25, air);
            Assert.That(restored.Weather.Intensity, Is.EqualTo(world.Weather.Intensity));
            Assert.That(restored.Environment.Query.TryGetValue(content.gas.Id, default, out float resumed), Is.True);
            Assert.That(world.Environment.Query.TryGetValue(content.gas.Id, default, out float uninterrupted), Is.True);
            Assert.That(resumed, Is.EqualTo(uninterrupted).Within(.51f));
            var invalid = ResidentNeedTests.Save(restored);
            invalid.weather.events.Single(e => e.id == "weather:mist").outdoorGases[0].channel = "gas:missing";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, restored, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null); Assert.That(restored.Weather.Id, Is.EqualTo("weather:mist"));
        }

        [Test]
        public void WeatherRequiresTheActualRegisteredGasAssetAndAnAllowedTemperatureRange()
        {
            var content = Content(); var impostor = Object.Instantiate(content.gas); assets.Add(impostor);
            Edit(content.fog, d => d.FindProperty("outdoorGases").GetArrayElementAtIndex(0)
                .FindPropertyRelative("channel").objectReferenceValue = impostor);
            Assert.Throws<ArgumentException>(() => Create(content.catalog));
            Edit(content.fog, d => { d.FindProperty("outdoorGases").GetArrayElementAtIndex(0)
                .FindPropertyRelative("channel").objectReferenceValue = content.gas; d.FindProperty("temperatureOffset").floatValue = 10000; });
            Assert.Throws<ArgumentException>(() => Create(content.catalog));
        }

        [Test]
        public void LocalFactoryUsesAuthoredBaseClimateAndCalendarWeatherWithoutChangingSavedRoomState()
        {
            var blank = new LocalWorldFactory(null, null, Array.Empty<BuilderProfileSO>(), Array.Empty<LocalCellRegion>(),
                Array.Empty<LocalOutdoorGas>(), "base-climate", 7, 43);
            var world = blank.Create(3, 3, new CellData(TerrainKind.Ground, CellArea.Exterior), null, out var inputs);
            Assert.That(inputs.OutdoorTemperature, Is.EqualTo(7)); Assert.That(inputs.OutdoorLight, Is.EqualTo(43));
            var content = Content();
            var factory = new LocalWorldFactory(content.catalog, null, Array.Empty<BuilderProfileSO>(), Array.Empty<LocalCellRegion>(),
                Array.Empty<LocalOutdoorGas>(), "calendar-climate", 7, 43);
            world = factory.Create(3, 3, new CellData(TerrainKind.Ground, CellArea.Exterior), null, out inputs, seed: 41);
            Assert.That(inputs.OutdoorTemperature, Is.EqualTo(world.Calendar.OutdoorTemperature));
            Assert.That(inputs.OutdoorLight, Is.EqualTo(world.Calendar.OutdoorLight));
        }
    }
}
