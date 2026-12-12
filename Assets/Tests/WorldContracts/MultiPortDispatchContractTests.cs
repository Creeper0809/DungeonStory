using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class MultiPortDispatchContractTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private static readonly CellCoord Center = new(8, 4);

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public static void AuthoredEastInputNorthOutputRotateAndDrainBeforeNewArrival(int rotation)
        {
            using var fixture = new Fixture();
            var world = fixture.World;
            var definition = world.Facilities.Definitions.Single(row => row.Id == "contract:ejector");
            Place(world, "sender", definition.Id, Center, rotation);
            Place(world, "source", "contract:stock", definition.Network.WorldCell(Center, rotation, new CellCoord(1, 0)), rotation);
            Place(world, "belt", "contract:belt", definition.Network.WorldCell(Center, rotation, new CellCoord(0, 1)), (rotation + 1) & 3);
            Place(world, "bin", "contract:stock", definition.Network.WorldCell(Center, rotation, new CellCoord(0, 2)), rotation);
            Assert.That(world.Facilities.TryDepositItem("source", "ore", 8), Is.True);
            Assert.That(world.Facilities.ConfigureEjector("sender", "bin", "ore", 8, 2), Is.True);
            world.Tick(.5, Ambient);
            Assert.That(Count(world, "source", "ore"), Is.EqualTo(7));
            Assert.That(Count(world, "belt", "ore"), Is.EqualTo(1));
            Assert.That(Count(world, "bin", "ore"), Is.Zero, "A new arrival must not advance twice in one allowance.");
            world.Tick(.5, Ambient);
            Assert.That(Count(world, "source", "ore"), Is.EqualTo(6));
            Assert.That(Count(world, "belt", "ore"), Is.EqualTo(1));
            Assert.That(Count(world, "bin", "ore"), Is.EqualTo(1));
            Assert.That(Total(world, "ore"), Is.EqualTo(8));
        }

        [Test]
        public static void AlternateInputAndUnblockedOutputDispatchOnlyOnePerAllowance()
        {
            using var fixture = new Fixture();
            var world = fixture.World;
            Place(world, "sender", "contract:multi-ejector", Center, 0);
            Place(world, "empty-east", "contract:stock", new CellCoord(9, 4), 0);
            Place(world, "source", "contract:stock", new CellCoord(7, 4), 0);
            Place(world, "blocked-north", "contract:belt", new CellCoord(8, 5), 1);
            Place(world, "belt", "contract:belt", new CellCoord(8, 3), 3);
            Place(world, "bin", "contract:stock", new CellCoord(8, 2), 0);
            Assert.That(world.Facilities.TryDepositItem("blocked-north", "stone", 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem("source", "ore", 4), Is.True);
            Assert.That(world.Facilities.ConfigureEjector("sender", null, "ore", 0, 2), Is.True);
            world.Tick(.5, Ambient);
            Assert.That(Count(world, "source", "ore"), Is.EqualTo(3));
            Assert.That(Count(world, "belt", "ore"), Is.EqualTo(1));
            Assert.That(Count(world, "blocked-north", "stone"), Is.EqualTo(1));
            Assert.That(Read(world, "sender").UnitsDispatched, Is.EqualTo(1));
            Assert.That(Total(world, "ore"), Is.EqualTo(4));
            world.Tick(.5, Ambient);
            Assert.That(Count(world, "bin", "ore"), Is.EqualTo(1));
            Assert.That(Count(world, "belt", "ore"), Is.EqualTo(1));
            Assert.That(Count(world, "source", "ore"), Is.EqualTo(2));
            Assert.That(Read(world, "sender").UnitsDispatched, Is.EqualTo(2));
        }

        [Test]
        public static void BothInputsAndOutputsParticipateWithoutMultiplyingDispatchRate()
        {
            using var fixture = new Fixture();
            var world = fixture.World;
            Place(world, "sender", "contract:multi-ejector", Center, 0);
            Place(world, "east", "contract:stock", new CellCoord(9, 4), 0);
            Place(world, "west", "contract:stock", new CellCoord(7, 4), 0);
            Place(world, "north-belt", "contract:belt", new CellCoord(8, 5), 1);
            Place(world, "south-belt", "contract:belt", new CellCoord(8, 3), 3);
            Place(world, "north-bin", "contract:stock", new CellCoord(8, 6), 0);
            Place(world, "south-bin", "contract:stock", new CellCoord(8, 2), 0);
            Assert.That(world.Facilities.TryDepositItem("east", "ore", 4), Is.True);
            Assert.That(world.Facilities.TryDepositItem("west", "ore", 4), Is.True);
            Assert.That(world.Facilities.ConfigureEjector("sender", null, "ore", 0, 2), Is.True);
            for (int i = 1; i <= 4; i++)
            {
                world.Tick(.5, Ambient);
                Assert.That(Read(world, "sender").UnitsDispatched, Is.EqualTo(i));
                Assert.That(Total(world, "ore"), Is.EqualTo(8));
            }
            Assert.That(Count(world, "east", "ore"), Is.EqualTo(2));
            Assert.That(Count(world, "west", "ore"), Is.EqualTo(2));
            Assert.That(Count(world, "north-bin", "ore") + Count(world, "north-belt", "ore"), Is.EqualTo(2));
            Assert.That(Count(world, "south-bin", "ore") + Count(world, "south-belt", "ore"), Is.EqualTo(2));
        }

        [Test]
        public static void EarlierSenderOnSharedReceiverCannotOverrideAnotherSendersOutputTurn()
        {
            using var fixture = new Fixture();
            var world = fixture.World;
            Place(world, "earlier", "contract:legacy-ejector", new CellCoord(7, 5), 0);
            Place(world, "earlier-source", "contract:stock", new CellCoord(6, 5), 0);
            Place(world, "unreachable-bin", "contract:stock", new CellCoord(6, 7), 0);
            Place(world, "sender", "contract:multi-ejector", Center, 0);
            Place(world, "source", "contract:stock", new CellCoord(9, 4), 0);
            Place(world, "north-belt", "contract:belt", new CellCoord(8, 5), 1);
            Place(world, "south-belt", "contract:belt", new CellCoord(8, 3), 3);
            Place(world, "north-bin", "contract:stock", new CellCoord(8, 6), 0);
            Place(world, "south-bin", "contract:stock", new CellCoord(8, 2), 0);
            Assert.That(world.Facilities.TryDepositItem("earlier-source", "ore", 4), Is.True);
            Assert.That(world.Facilities.TryDepositItem("source", "ore", 8), Is.True);
            Assert.That(world.Facilities.ConfigureEjector("earlier", "unreachable-bin", "ore", 4, 2), Is.True);
            Assert.That(world.Facilities.ConfigureEjector("sender", null, "ore", 0, 2), Is.True);
            for (int i = 1; i <= 4; i++)
            {
                world.Tick(.5, Ambient);
                Assert.That(Read(world, "sender").UnitsDispatched, Is.EqualTo(i));
                Assert.That(Read(world, "earlier").UnitsDispatched, Is.Zero);
                Assert.That(Total(world, "ore"), Is.EqualTo(12));
            }
            Assert.That(Count(world, "north-bin", "ore") + Count(world, "north-belt", "ore"), Is.EqualTo(2));
            Assert.That(Count(world, "south-bin", "ore") + Count(world, "south-belt", "ore"), Is.EqualTo(2));
            Assert.That(Count(world, "earlier-source", "ore"), Is.EqualTo(4));
        }

        [Test]
        public static void ActualProcessorDispatchesItsProducedGoodsThroughAuthoredSide()
        {
            using var fixture = new Fixture();
            var world = fixture.World;
            Place(world, "processor", "contract:processor", Center, 0);
            Place(world, "belt", "contract:belt", new CellCoord(8, 3), 3);
            Place(world, "bin", "contract:stock", new CellCoord(8, 2), 0);
            Assert.That(world.Facilities.TryDepositItem("processor", "ore", 3), Is.True);
            for (int i = 0; i < 4; i++)
            {
                world.Tick(.5, Ambient);
                Assert.That(Total(world, "ore") + Total(world, "stone"), Is.EqualTo(3));
            }
            Assert.That(Count(world, "bin", "stone"), Is.EqualTo(3));
            Assert.That(Count(world, "processor", "ore"), Is.Zero);
            Assert.That(Count(world, "processor", "stone"), Is.Zero);
            Assert.That(Read(world, "processor").UnitsDispatched, Is.EqualTo(3));
        }

        [Test]
        public static void UnconfiguredEjectorRoundTripsUntilItsFirstDispatchOrder()
        {
            using var fixture = new Fixture(configureEjectors: false);
            var world = fixture.World;
            Place(world, "sender", "contract:ejector", Center, 0);
            world.Tick(.1, Ambient);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            Assert.That(Read(restored, "sender").Item, Is.Null);
            Assert.That(restored.Facilities.ConfigureEjector("sender", null, null, 0, 2), Is.False);
            Assert.That(restored.Facilities.ConfigureEjector("sender", null, "ore", 0, 2), Is.True);
            var sender = saved.industry.facilities.Single(row => row.id == "sender");
            sender.target = 1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, restored, out _, out _), Is.False);
            sender.target = 0; sender.destination = "missing-store";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, restored, out _, out _), Is.False);
            sender.destination = null; sender.rate *= 2;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, restored, out _, out _), Is.False);
            Assert.That(Read(restored, "sender").Item, Is.EqualTo("ore"));
        }

        [Test]
        public static void PipelineCargoAndDispatchContinueWithoutDuplicationAcrossJson()
        {
            using var fixture = new Fixture();
            var world = fixture.World;
            Place(world, "sender", "contract:ejector", Center, 0);
            Place(world, "source", "contract:stock", new CellCoord(9, 4), 0);
            Place(world, "belt", "contract:belt", new CellCoord(8, 5), 1);
            Place(world, "bin", "contract:stock", new CellCoord(8, 6), 0);
            Assert.That(world.Facilities.TryDepositItem("source", "ore", 8), Is.True);
            Assert.That(world.Facilities.ConfigureEjector("sender", "bin", "ore", 8, 2), Is.True);
            world.Tick(.5, Ambient);
            Assert.That(Count(world, "belt", "ore"), Is.EqualTo(1));
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out world, out var reason), Is.True, reason);
            Assert.That(Count(world, "belt", "ore"), Is.EqualTo(1));
            int remaining = Count(world, "source", "ore");
            long afterRestore = Read(world, "sender").UnitsDispatched;
            for (int i = 0; i < 12 && Count(world, "bin", "ore") < 8; i++)
            {
                world.Tick(.5, Ambient);
                Assert.That(Total(world, "ore"), Is.EqualTo(8));
            }
            Assert.That(Count(world, "bin", "ore"), Is.EqualTo(8));
            Assert.That(Count(world, "belt", "ore"), Is.Zero);
            Assert.That(Count(world, "source", "ore"), Is.Zero);
            Assert.That(Read(world, "sender").UnitsDispatched - afterRestore, Is.EqualTo(remaining));
        }

        private static FacilitySnapshot Read(GridWorld world, string id)
        { Assert.That(world.Facilities.TryGetSnapshot(id, out var node), Is.True); return node; }
        private static int Count(GridWorld world, string id, string item) => Read(world, id).Inventory.Count(item);
        private static int Total(GridWorld world, string item) => world.Facilities.Snapshots.Sum(row => row.Inventory.Count(item));
        private static void Place(GridWorld world, string id, string definition, CellCoord cell, int rotation) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, definition, cell, rotation, out var reason), Is.True, id + ": " + reason);

        private sealed class Fixture : IDisposable
        {
            private readonly List<Object> owned = new();
            public readonly GridWorld World;
            public Fixture(bool configureEjectors = true)
            {
                var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                owned.Add(catalog);
                using var input = new SerializedObject(catalog);
                var items = input.FindProperty("items");
                var ore = Enumerable.Range(0, items.arraySize).Select(i => (WorldItemSO)items.GetArrayElementAtIndex(i).objectReferenceValue).Single(item => item.Id == "ore");
                var stone = Enumerable.Range(0, items.arraySize).Select(i => (WorldItemSO)items.GetArrayElementAtIndex(i).objectReferenceValue).Single(item => item.Id == "stone");
                var facilities = input.FindProperty("facilities");
                Add("contract:stock", TransportRole.Storage, 32, 15, 15);
                Add("contract:ejector", TransportRole.Ejector, 8, 1, 2);
                Add("contract:legacy-ejector", TransportRole.Ejector, 8, 4, 1);
                Add("contract:multi-ejector", TransportRole.Ejector, 8, 5, 10);
                Add("contract:belt", TransportRole.Belt, 1, 15, 1);
                var recipe = ScriptableObject.CreateInstance<FacilityRecipeSO>(); owned.Add(recipe);
                using (var edit = new SerializedObject(recipe))
                {
                    edit.FindProperty("recipeKey").stringValue = "contract:ore-stone";
                    edit.FindProperty("seconds").floatValue = .1f;
                    var ingredients = edit.FindProperty("inputs"); ingredients.arraySize = 1;
                    ingredients.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = ore;
                    ingredients.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                    var products = edit.FindProperty("outputs"); products.arraySize = 1;
                    products.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = stone;
                    products.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                Add("contract:processor", TransportRole.Processor, 8, 0, 8, recipe);
                input.ApplyModifiedPropertiesWithoutUndo();
                World = catalog.CreateWorld(16, 10, new CellData(TerrainKind.Ground, CellArea.Interior));

                void Add(string id, TransportRole role, int capacity, int beltIn, int beltOut, FacilityFeatureSO extra = null)
                {
                    var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>(); owned.Add(inventory);
                    using (var edit = new SerializedObject(inventory))
                    {
                        edit.FindProperty("transport").intValue = (int)role;
                        edit.FindProperty("capacity").intValue = capacity;
                        edit.FindProperty("beltIn").intValue = beltIn;
                        edit.FindProperty("beltOut").intValue = beltOut;
                        if (configureEjectors && role == TransportRole.Ejector) edit.FindProperty("initialDispatchItem").objectReferenceValue = ore;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    var blueprint = ScriptableObject.CreateInstance<FacilityBlueprintSO>(); owned.Add(blueprint);
                    using (var edit = new SerializedObject(blueprint))
                    {
                        edit.FindProperty("id").stringValue = id;
                        edit.FindProperty("support").intValue = (int)SupportRequirement.None;
                        var materials = edit.FindProperty("materials"); materials.arraySize = 1;
                        materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = ore;
                        materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                        var features = edit.FindProperty("features"); features.arraySize = extra ? 2 : 1;
                        features.GetArrayElementAtIndex(0).objectReferenceValue = inventory;
                        if (extra) features.GetArrayElementAtIndex(1).objectReferenceValue = extra;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    int index = facilities.arraySize++;
                    facilities.GetArrayElementAtIndex(index).objectReferenceValue = blueprint;
                }
            }
            public void Dispose() { for (int i = owned.Count - 1; i >= 0; i--) Object.DestroyImmediate(owned[i]); }
        }
    }
}
