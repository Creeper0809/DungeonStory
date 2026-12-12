using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Grid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityLifecycleContractTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        public static void Verify()
        {
            RegistrationCompletesBeforeObserversAndRestoreNotifiesTheFinalNode();
            EnvironmentSourcesKeepCachedHitsAndPreviouslyPublishedValues();
        }

        [Test]
        public static void RegistrationCompletesBeforeObserversAndRestoreNotifiesTheFinalNode()
        {
            var blueprint = Object.Instantiate(Load<FacilityBlueprintSO>("Watch turret"));
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            var seats = ScriptableObject.CreateInstance<FacilitySeatsSO>();
            try
            {
                using (var edit = new SerializedObject(inventory))
                {
                    edit.FindProperty("capacity").intValue = 24;
                    edit.FindProperty("offersHauling").boolValue = true;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(blueprint))
                {
                    edit.FindProperty("id").stringValue = "contract-armed-warehouse";
                    var features = edit.FindProperty("features");
                    int index = features.arraySize;
                    features.arraySize += 2;
                    features.GetArrayElementAtIndex(index).objectReferenceValue = inventory;
                    features.GetArrayElementAtIndex(index + 1).objectReferenceValue = seats;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                var space = new Space();
                var failures = new List<Exception>();
                var simulation = new FacilitySimulation(space, _ => false, (_, _, _) => false, reportObserverError: failures.Add);
                blueprint.Register(simulation, Relations(simulation));
                int defenses = 0, warehouses = 0, notified = 0;
                Bind(simulation);
                simulation.DefenseInstalled += _ => throw new InvalidOperationException("contract observer failure");
                simulation.DefenseInstalled += installed =>
                {
                    Assert.That(defenses, Is.EqualTo(1));
                    Assert.That(warehouses, Is.EqualTo(1));
                    Assert.That(simulation.Facilities.TryGetSnapshot("armed", out _), Is.True);
                    Assert.That(simulation.Facilities.LayoutRevision, Is.GreaterThan(0));
                    notified++;
                };
                simulation.WarehousePlaced += (_, _, _, _) => notified++;
                Assert.That(simulation.Facilities.TryPlaceForSetup("armed", blueprint.Id, new CellCoord(2, 0), 0, out var error), Is.True, error);
                Assert.That(failures.Count, Is.EqualTo(1));
                Assert.That(failures[0].Message, Is.EqualTo("contract observer failure"));
                Assert.That(notified, Is.EqualTo(2));
                Assert.That(simulation.Facilities.TryDepositItem("armed", "wood", 1), Is.True);
                Assert.That(simulation.Facilities.TryRequestStock("armed", "wood", 4), Is.True);
                Assert.That(simulation.Facilities.TryReserveSeat("armed", "visitor", out _), Is.True);
                var saved = simulation.Capture();
                var loaded = Create(space);
                simulation.CopyDefinitionsTo(loaded);
                defenses = warehouses = 0;
                Bind(loaded);
                int restoredNotifications = 0;
                loaded.DefenseInstalled += _ =>
                {
                    Assert.That(defenses, Is.EqualTo(1));
                    Assert.That(warehouses, Is.EqualTo(1));
                    Assert.That(loaded.Facilities.TryGetSnapshot("armed", out var node), Is.True);
                    Assert.That(node.Inventory.Count("wood"), Is.EqualTo(1));
                    Assert.That(node.SeatHolder(0), Is.EqualTo("visitor"));
                    Assert.That(loaded.Facilities.RequestedStock("armed", "wood"), Is.EqualTo(4));
                    restoredNotifications++;
                };
                loaded.Restore(saved, space.Grid, GridWorldPersistence.CurrentVersion);
                Assert.That(restoredNotifications, Is.EqualTo(1));
                Assert.That(loaded.Facilities.TryReleaseSeat("armed", "visitor"), Is.True);
                Assert.That(loaded.Facilities.TryWithdrawItem("armed", "wood", 1), Is.True);
                loaded.DefenseRemoved += _ =>
                {
                    Assert.That(defenses, Is.Zero);
                    Assert.That(warehouses, Is.Zero);
                    Assert.That(loaded.Facilities.Contains("armed"), Is.False);
                };
                Assert.That(space.RemoveRegisteredPlacement("armed", out _, out _), Is.True);
                loaded.Removed("armed");
                Assert.That(defenses, Is.Zero);
                Assert.That(warehouses, Is.Zero);

                void Bind(FacilitySimulation target)
                {
                    target.BindDefense(_ => defenses++, _ => defenses--);
                    target.BindWarehouses((_, _, _, _) => warehouses++, _ => warehouses--);
                }
            }
            finally
            {
                Object.DestroyImmediate(seats);
                Object.DestroyImmediate(inventory);
                Object.DestroyImmediate(blueprint);
            }
        }

        [Test]
        public static void EnvironmentSourcesKeepCachedHitsAndPreviouslyPublishedValues()
        {
            var emitter = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            var source = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            var load = ScriptableObject.CreateInstance<FacilityPowerSO>();
            var generator = ScriptableObject.CreateInstance<FacilityPowerSO>();
            var heat = Object.Instantiate(Load<FacilityEmissionSO>("OperatingHeat"));
            var smoke = Object.Instantiate(heat);
            try
            {
                using (var edit = new SerializedObject(load))
                {
                    edit.FindProperty("demand").intValue = 2;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(generator))
                {
                    edit.FindProperty("generation").intValue = 1;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                foreach (var output in new[] { heat, smoke })
                {
                    using var edit = new SerializedObject(output);
                    edit.FindProperty("trigger").enumValueIndex = 1; // Powered.
                    if (output == smoke) edit.FindProperty("channel").objectReferenceValue = Assets<EnvironmentChannelSO>().Single(c => c.Id == EnvironmentChannels.Smoke);
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                Configure(emitter, "contract-powered-emitter", load, heat, smoke);
                Configure(source, "contract-source", generator);
                var space = new Space();
                var simulation = Create(space);
                var relations = Relations(simulation);
                emitter.Register(simulation, relations);
                source.Register(simulation, relations);
                Assert.That(simulation.Facilities.TryPlaceForSetup("source", source.Id, new CellCoord(0, 0), 0, out var error), Is.True, error);
                Assert.That(simulation.Facilities.TryPlaceForSetup("emitter", emitter.Id, new CellCoord(1, 0), 0, out error), Is.True, error);
                for (int i = 5; i < 69; i++)
                    Assert.That(simulation.Facilities.TryPlaceForSetup("store:" + i, "warehouse", new CellCoord(i, 0), 0, out error), Is.True, error);
                var input = new EnvironmentStepInputs(20, 70, sources: new[] {
                    new EnvironmentSource(new CellCoord(75, 0), EnvironmentChannels.Temperature, 7, 0)
                });
                var active = simulation.ReadEnvironmentSources(input);
                Assert.That(active.SourceCount, Is.EqualTo(3));
                Assert.That(active.GetSource(0).Value, Is.EqualTo(7));
                Assert.That(active.GetSource(1).Value, Is.EqualTo(2.5f));
                Assert.That(active.GetSource(2).Value, Is.EqualTo(2.5f));
                Assert.That(simulation.ReadEnvironmentSources(input), Is.SameAs(active), "Unchanged inputs retain the existing cache hit.");
                Assert.That(space.RemoveRegisteredPlacement("source", out _, out _), Is.True);
                simulation.Removed("source");
                Assert.That(simulation.ReadEnvironmentSources(input), Is.SameAs(input));
                Assert.That(active.SourceCount, Is.EqualTo(3));
                Assert.That(active.GetSource(1).Value, Is.EqualTo(2.5f), "Reusing the builder must not mutate an earlier published input.");
                Assert.That(simulation.Facilities.TryPlaceForSetup("source", source.Id, new CellCoord(0, 0), 0, out error), Is.True, error);
                var resumed = simulation.ReadEnvironmentSources(input);
                Assert.That(resumed.SourceCount, Is.EqualTo(3));
                Assert.That(resumed.GetSource(1).Value, Is.EqualTo(2.5f));
                Assert.That(space.RemoveRegisteredPlacement("emitter", out _, out _), Is.True);
                simulation.Removed("emitter");
                Assert.That(simulation.ReadEnvironmentSources(input), Is.SameAs(input));
                Assert.That(input.SourceCount, Is.EqualTo(1));
            }
            finally
            {
                foreach (var instance in new Object[] { emitter, source, load, generator, heat, smoke }) Object.DestroyImmediate(instance);
            }
        }

        private static void Configure(FacilityBlueprintSO blueprint, string id, params FacilityFeatureSO[] features)
        {
            using var edit = new SerializedObject(blueprint);
            edit.FindProperty("id").stringValue = id;
            var materials = edit.FindProperty("materials");
            materials.arraySize = 1;
            materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = Load<WorldItemSO>("Stone");
            materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
            var list = edit.FindProperty("features");
            list.arraySize = features.Length;
            for (int i = 0; i < features.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = features[i];
            edit.ApplyModifiedPropertiesWithoutUndo();
        }
        private static FacilitySimulation Create(Space space) => new(space, _ => false, (_, _, _) => false);
        private static ContentRelations Relations(FacilitySimulation simulation)
        {
            var items = Assets<WorldItemSO>(); var tags = Assets<WorldTagSO>();
            foreach (var item in items)
            {
                var value = item.Compile(tags.Contains);
                Assert.That(simulation.TryRegisterItem(item.Id, value.tags, value.unitMassGrams, value.requiresIdentity), Is.True, item.Id);
            }
            return new ContentRelations(simulation.Facilities.AcceptsCountedItem, (_, _, _) => { },
                items, Assets<EnvironmentChannelSO>(), Assets<FluidOriginSO>(), Assets<FluidQualitySO>(),
                tags, Assets<MonsterFormSO>(), new(), Assets<CharacterPerformanceSO>(), null);
        }
        private static T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + name + ".asset");
        private static HashSet<T> Assets<T>() where T : Object => AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { Folder.TrimEnd('/') })
            .Select(guid => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid))).ToHashSet();

        private sealed class Space : IFacilityWorld
        {
            private readonly WorldGridSimulation grid = new(80, 1, new CellData(TerrainKind.Ground, CellArea.Interior), ContractFacilityContent.CompileGases());
            internal Grid Grid => grid.Grid;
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
