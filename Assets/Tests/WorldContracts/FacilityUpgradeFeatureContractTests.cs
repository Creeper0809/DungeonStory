using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityUpgradeFeatureContractTests
    {
        [Test]
        public static void UpgradePermissionIsExplicitReusableAndSurvivesDefinitionCopy()
        {
            using var fixture = new Fixture();
            var simulation = fixture.CreateSimulation();
            var plain = fixture.Blueprint("ordinary-laboratory", fixture.Station);
            var first = fixture.Blueprint("upgrade-core", fixture.Station, fixture.Upgrade);
            var second = fixture.Blueprint("upgrade-relay", fixture.Upgrade, fixture.Station);
            foreach (var blueprint in new[] { plain, first, second }) blueprint.Register(simulation, fixture.Relations(simulation));
            Assert.That(simulation.Facilities.Definitions.Single(d => d.Id == plain.Id).SupportsStageUpgrade, Is.False);
            Assert.That(simulation.Facilities.Definitions.Single(d => d.Id == first.Id).SupportsStageUpgrade, Is.True);
            Assert.That(simulation.Facilities.Definitions.Single(d => d.Id == second.Id).SupportsStageUpgrade, Is.True);
            Assert.That(simulation.Facilities.TryPlaceForSetup("first", first.Id, new CellCoord(1, 0), 0, out var reason), Is.True, reason);
            Assert.That(simulation.Facilities.TryPlaceForSetup("second", second.Id, new CellCoord(4, 0), 0, out reason), Is.True, reason);
            Assert.That(simulation.Facilities.TryGetSnapshot("first", out var installed), Is.True);
            Assert.That(installed.Definition.SupportsStageUpgrade, Is.True);
            Assert.That(simulation.Facilities.ResearchStationCount, Is.EqualTo(2));
            Assert.That(simulation.Facilities.ReadResearchStation(0).WorkRate, Is.EqualTo(2.5));
            var copy = fixture.CreateSimulation(registerItem: false);
            simulation.CopyDefinitionsTo(copy);
            Assert.That(copy.Facilities.Definitions.Single(d => d.Id == first.Id).SupportsStageUpgrade, Is.True);
            Assert.That(copy.Facilities.Definitions.Single(d => d.Id == plain.Id).SupportsStageUpgrade, Is.False);
        }

        [Test]
        public static void UpgradeWithoutAWorkStationRejectsBeforePublishingTheDefinition()
        {
            using var fixture = new Fixture();
            var simulation = fixture.CreateSimulation();
            var blueprint = fixture.Blueprint("unsupported-upgrade", fixture.Upgrade);
            Assert.That(() => blueprint.Register(simulation, fixture.Relations(simulation)),
                Throws.ArgumentException.With.Message.Contains("research work station"));
            Assert.That(simulation.Facilities.Definitions.Any(d => d.Id == blueprint.Id), Is.False);
        }

        [Test]
        public static void TwoUpgradeFeaturesRejectBeforePublishingTheDefinition()
        {
            using var fixture = new Fixture();
            var simulation = fixture.CreateSimulation();
            var other = fixture.Create<FacilityUpgradeSO>();
            var blueprint = fixture.Blueprint("duplicate-upgrade", fixture.Station, fixture.Upgrade, other);
            Assert.That(() => blueprint.Register(simulation, fixture.Relations(simulation)),
                Throws.ArgumentException.With.Message.Contains(nameof(FacilityUpgradeSO)));
            Assert.That(simulation.Facilities.Definitions.Any(d => d.Id == blueprint.Id), Is.False);
        }

        private sealed class Fixture : IDisposable
        {
            private readonly List<Object> owned = new();
            private readonly WorldItemSO material;
            internal readonly FacilityResearchStationSO Station;
            internal readonly FacilityUpgradeSO Upgrade;
            internal Fixture()
            {
                material = Create<WorldItemSO>();
                using (var data = new SerializedObject(material))
                { data.FindProperty("id").stringValue = "upgrade-test-material"; data.ApplyModifiedPropertiesWithoutUndo(); }
                Station = Create<FacilityResearchStationSO>();
                using (var data = new SerializedObject(Station))
                { data.FindProperty("workRate").doubleValue = 2.5; data.ApplyModifiedPropertiesWithoutUndo(); }
                Upgrade = Create<FacilityUpgradeSO>();
            }
            internal T Create<T>() where T : ScriptableObject
            {
                var value = ScriptableObject.CreateInstance<T>();
                owned.Add(value); return value;
            }
            internal FacilityBlueprintSO Blueprint(string id, params FacilityFeatureSO[] features)
            {
                var blueprint = Create<FacilityBlueprintSO>();
                using var data = new SerializedObject(blueprint);
                data.FindProperty("id").stringValue = id;
                var materials = data.FindProperty("materials"); materials.arraySize = 1;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = material;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                var rows = data.FindProperty("features"); rows.arraySize = features.Length;
                for (int i = 0; i < features.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = features[i];
                data.ApplyModifiedPropertiesWithoutUndo();
                return blueprint;
            }
            internal FacilitySimulation CreateSimulation(bool registerItem = true)
            {
                var simulation = new FacilitySimulation(new Space(), _ => false, (_, _, _) => false);
                if (registerItem) Assert.That(simulation.TryRegisterItem(material.Id, Array.Empty<string>(), 1000, false), Is.True);
                return simulation;
            }
            internal ContentRelations Relations(FacilitySimulation simulation) => new(simulation.Facilities.AcceptsCountedItem,
                (_, _, _) => { }, new() { material }, new(), new(), new(), new(), new(), new(), new(), null);
            public void Dispose()
            { for (int i = owned.Count - 1; i >= 0; i--) Object.DestroyImmediate(owned[i]); }
        }

        private sealed class Space : IFacilityWorld
        {
            private readonly WorldGridSimulation grid = new(8, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => grid.Environment.TryGetChannel(channel, out _);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => grid.TryRemove(id, out change, out failure);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => grid.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => grid.TryPlace(request, out change, out failure);
            public void Publish(GridChange change) { }
        }
    }
}
