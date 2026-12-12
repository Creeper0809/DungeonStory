using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityCountedItemContractTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        public static void Verify()
        {
            foreach (string relation in new[] { "prison-input", "prison-output", "shelf" })
                CountedReferencesRejectIndividualItemsInEitherRegistrationOrder(relation);
        }

        [TestCase("prison-input")]
        [TestCase("prison-output")]
        [TestCase("shelf")]
        public static void CountedReferencesRejectIndividualItemsInEitherRegistrationOrder(string relation)
        {
            var blueprint = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
            var inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
            var item = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + "Wood.asset"));
            Object feature = null;
            try
            {
                string itemId = "contract-counted-" + relation;
                using (var edit = new SerializedObject(item))
                {
                    edit.FindProperty("id").stringValue = itemId;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(inventory))
                {
                    edit.FindProperty("capacity").intValue = 24;
                    if (relation == "allowed")
                    {
                        var allowed = edit.FindProperty("allowedItems");
                        allowed.arraySize = 1;
                        allowed.GetArrayElementAtIndex(0).objectReferenceValue = item;
                    }
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                if (relation.StartsWith("prison", StringComparison.Ordinal))
                {
                    using var prison = new SerializedObject(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(Folder + "Prison workshop.asset"));
                    var features = prison.FindProperty("features");
                    for (int i = 0; i < features.arraySize; i++)
                    {
                        var source = features.GetArrayElementAtIndex(i).objectReferenceValue;
                        using var inspect = new SerializedObject(source);
                        if (inspect.FindProperty("workSeconds") == null) continue;
                        feature = Object.Instantiate(source);
                        break;
                    }
                    Assert.That(feature, Is.Not.Null);
                    using var edit = new SerializedObject(feature);
                    if (relation == "prison-input")
                    {
                        var inputs = edit.FindProperty("inputs");
                        inputs.arraySize = 1;
                        inputs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = item;
                        inputs.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 2;
                    }
                    else edit.FindProperty("product").FindPropertyRelative("item").objectReferenceValue = item;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                else if (relation == "shelf")
                {
                    feature = ScriptableObject.CreateInstance<FacilityInteractionSO>();
                    using var edit = new SerializedObject(feature);
                    edit.FindProperty("kind").enumValueIndex = (int)FacilityInteractionKind.Shelf;
                    edit.FindProperty("item").objectReferenceValue = item;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(blueprint))
                {
                    edit.FindProperty("id").stringValue = "contract-definition-" + relation;
                    var materials = edit.FindProperty("materials");
                    materials.arraySize = 1;
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue =
                        AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + "Stone.asset");
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                    var features = edit.FindProperty("features");
                    features.arraySize = feature == null ? 1 : 2;
                    features.GetArrayElementAtIndex(0).objectReferenceValue = inventory;
                    if (feature != null) features.GetArrayElementAtIndex(1).objectReferenceValue = feature;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }

                var firstDefinition = Create();
                blueprint.Register(firstDefinition, Relations(firstDefinition));
                Assert.That(firstDefinition.TryRegisterItem(itemId, Array.Empty<string>(), 1, true), Is.False, relation);
                Assert.That(firstDefinition.Facilities.AcceptsCountedItem(itemId), Is.True);
                Assert.That(firstDefinition.TryRegisterItem(itemId, Array.Empty<string>(), 1, false), Is.True);
                Assert.That(firstDefinition.TryRegisterItem("unrelated-instance", Array.Empty<string>(), 1, true), Is.True);
                var restored = Create();
                firstDefinition.CopyDefinitionsTo(restored);
                Assert.That(restored.Facilities.Definitions.Any(d => d.Id == blueprint.Id), Is.True);
                Assert.That(restored.Facilities.RequiresIdentity(itemId), Is.False);

                var firstItem = Create();
                Assert.That(firstItem.TryRegisterItem(itemId, Array.Empty<string>(), 1, true), Is.True);
                Assert.That(() => blueprint.Register(firstItem, Relations(firstItem)),
                    Throws.ArgumentException.With.Message.Contains(itemId));
                Assert.That(firstItem.Facilities.Definitions.Any(d => d.Id == blueprint.Id), Is.False);

                ContentRelations Relations(FacilitySimulation simulation)
                {
                    var items = Assets<WorldItemSO>();
                    items.Add(item);
                    return new ContentRelations(simulation.Facilities.AcceptsCountedItem, (_, _, _) => { }, items,
                        Assets<EnvironmentChannelSO>(), Assets<FluidOriginSO>(), Assets<FluidQualitySO>(), Assets<WorldTagSO>(),
                        Assets<MonsterFormSO>(), new(), Assets<CharacterPerformanceSO>(), skill =>
                        {
                            using var edit = new SerializedObject(skill);
                            return edit.FindProperty("id").stringValue;
                        });
                }
            }
            finally
            {
                if (feature != null) Object.DestroyImmediate(feature);
                Object.DestroyImmediate(item);
                Object.DestroyImmediate(inventory);
                Object.DestroyImmediate(blueprint);
            }
        }

        private static FacilitySimulation Create() => new(new Space(), _ => false, (_, _, _) => false);
        private static HashSet<T> Assets<T>() where T : Object => AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { Folder.TrimEnd('/') })
            .Select(guid => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid))).ToHashSet();

        private sealed class Space : IFacilityWorld
        {
            private readonly WorldGridSimulation grid = new(4, 1, new CellData(TerrainKind.Ground, CellArea.Interior), ContractFacilityContent.CompileGases());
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
