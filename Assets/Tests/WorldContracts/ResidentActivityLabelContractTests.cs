using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ResidentActivityLabelContractTests
    {
        [TestCase("activity:label-a", "첫 작업 정의", "목재 정리", "목재 정리")]
        [TestCase("activity:label-b", "광석 정리", "", "광석 정리")]
        public void SelectedActivityReadsAuthoredLabelAndKeepsItAcrossRestore(string id, string assetName, string label, string expected)
        {
            var activity = ScriptableObject.CreateInstance<ResidentActivitySO>();
            var action = ScriptableObject.CreateInstance<ResidentWorkSO>();
            activity.name = assetName;
            try
            {
                using (var data = new SerializedObject(activity))
                {
                    data.FindProperty("id").stringValue = id;
                    data.FindProperty("displayName").stringValue = label;
                    data.FindProperty("action").objectReferenceValue = action;
                    data.FindProperty("baseScore").floatValue = 1;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(data =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(data);
                    data.FindProperty("workSeconds").floatValue = 120;
                    data.FindProperty("freeSeconds").floatValue = 0;
                    var activities = data.FindProperty("activities");
                    int replaced = 0;
                    for (int i = 0; i < activities.arraySize; i++)
                    {
                        var entry = activities.GetArrayElementAtIndex(i);
                        using var original = new SerializedObject(entry.objectReferenceValue);
                        if (original.FindProperty("action").objectReferenceValue is not ResidentWorkSO) continue;
                        entry.objectReferenceValue = activity;
                        replaced++;
                    }
                    Assert.That(replaced, Is.EqualTo(1), "Replace only the authored work activity and preserve care responses.");
                });
                Assert.That(world.Facilities.TryDefineTable("label:job", 1, 2,
                    new BuildSpecification(60, new[] { new ConstructionMaterial("wood", 1) })), Is.True);
                Assert.That(world.Construction.TryAddSupply("label:stock", new CellCoord(2, 0), 4, out var reason), Is.True, reason);
                Assert.That(world.Construction.TryDepositSupply("label:stock", "wood", 1), Is.True);
                Assert.That(world.Construction.TryStart("label:site", "label:job", new CellCoord(15, 0), 0, out reason), Is.True, reason);
                var ambient = new EnvironmentStepInputs(20, 70);
                for (int i = 0; i < 20; i++)
                {
                    world.Tick(.1, ambient);
                    if (world.Residents.TryRead(ResidentNeedTests.Person, out var current) && current.ActivityId == id) break;
                }
                Assert.That(world.Residents.TryRead(ResidentNeedTests.Person, out var selected), Is.True);
                Assert.That(selected.ActivityId, Is.EqualTo(id));
                Assert.That(selected.ActivityLabel, Is.EqualTo(expected));
                var saved = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
                Assert.That(restored.Residents.TryRead(ResidentNeedTests.Person, out var resumed), Is.True);
                Assert.That(resumed.ActivityId, Is.EqualTo(id));
                Assert.That(resumed.ActivityLabel, Is.EqualTo(expected));
            }
            finally { Object.DestroyImmediate(action); Object.DestroyImmediate(activity); }
        }
    }
}
