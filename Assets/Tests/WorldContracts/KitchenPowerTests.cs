using System.Linq;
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
    public static class KitchenPowerTests
    {
        [Test]
        public static void AutomaticCookSkipsUnpoweredBuffetAndResumesItsReservedBatchOnce()
        {
            var blueprint = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(
                "Assets/Settings/World/SandboxContent/Buffet counter.asset"));
            var power = ScriptableObject.CreateInstance<FacilityPowerSO>();
            var generator = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(
                "Assets/Settings/World/SandboxContent/WoodGenerator.asset"));
            var generation = ScriptableObject.CreateInstance<FacilityPowerSO>();
            try
            {
                using (var data = new SerializedObject(power))
                {
                    data.FindProperty("demand").intValue = 16;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(generation))
                {
                    data.FindProperty("generation").intValue = 16;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(generator))
                {
                    data.FindProperty("id").stringValue = "constant-test-generator";
                    var features = data.FindProperty("features");
                    bool replacedPower = false;
                    for (int i = 0; i < features.arraySize; i++)
                    {
                        var feature = features.GetArrayElementAtIndex(i);
                        if (feature.objectReferenceValue is not FacilityPowerSO) continue;
                        feature.objectReferenceValue = generation;
                        replacedPower = true;
                    }
                    Assert.That(replacedPower, Is.True);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(blueprint))
                {
                    data.FindProperty("id").stringValue = "staffed-electric-buffet";
                    data.FindProperty("productionStaffing").enumValueIndex = 1;
                    var features = data.FindProperty("features");
                    features.arraySize++;
                    features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = power;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine);
                    routine.FindProperty("workSeconds").floatValue = 120;
                    routine.FindProperty("freeSeconds").floatValue = 0;
                }, catalog =>
                {
                    var definitions = catalog.FindProperty("facilities");
                    definitions.arraySize++;
                    definitions.GetArrayElementAtIndex(definitions.arraySize - 1).objectReferenceValue = blueprint;
                    definitions.arraySize++;
                    definitions.GetArrayElementAtIndex(definitions.arraySize - 1).objectReferenceValue = generator;
                });
                Assert.That(world.Facilities.TryPlaceForSetup("first", blueprint.Id, new CellCoord(4, 0), 0, out var error), Is.True, error);
                Assert.That(world.Facilities.TryPlaceForSetup("second", blueprint.Id, new CellCoord(12, 0), 0, out error), Is.True, error);
                Assert.That(world.Facilities.TryPlaceForSetup("second-generator", generator.Id, new CellCoord(13, 0), 0, out error), Is.True, error);
                foreach (string id in new[] { "first", "second" })
                {
                    Assert.That(world.Shops.TrySetMenuPrice(id, "buffet-stew", 3), Is.True);
                    Assert.That(world.Shops.TrySetBuffetPlan(id, "buffet-stew", 0, 1), Is.True);
                    Assert.That(world.Facilities.TryDepositItem(id, "survival:preserved_food", 2), Is.True);
                    Assert.That(world.Facilities.TryDepositItem(id, "drinking-water", 2), Is.True);
                }
                var ambient = new EnvironmentStepInputs(20, 70);
                bool claimedSecond = false;
                for (int i = 0; i < 400; i++)
                {
                    world.Tick(.1, ambient);
                    Assert.That(world.Shops.TryReadCook("first", out _), Is.False,
                        "An unpowered buffet must leave the only automatic cook available.");
                    if (world.Shops.TryReadCook("second", out var cook))
                    {
                        Assert.That(cook, Is.EqualTo(ResidentNeedTests.Person));
                        claimedSecond = true;
                    }
                    if (world.Shops.TryReadBuffetPlan("second", "buffet-stew", out var ready) && ready.Ready == 1) break;
                }
                Assert.That(claimedSecond, Is.True, "The enrolled resident must claim the powered buffet automatically.");
                Assert.That(world.Shops.TryReadBuffetPlan("second", "buffet-stew", out var second), Is.True);
                Assert.That(second.Ready, Is.EqualTo(1), State());
                Assert.That(world.Facilities.TryPlaceForSetup("first-generator", generator.Id, new CellCoord(5, 0), 0, out error), Is.True, error);
                bool reserved = false;
                for (int i = 0; i < 400; i++)
                {
                    world.Tick(.1, ambient);
                    if (!world.Shops.TryReadBuffetPlan("first", "buffet-stew", out var first) || first.InProgress != 1) continue;
                    Assert.That(world.Shops.TryReadCook("first", out var cook), Is.True);
                    Assert.That(cook, Is.EqualTo(ResidentNeedTests.Person));
                    reserved = true;
                    break;
                }
                Assert.That(reserved, Is.True, "Power must make the first buffet claimable and reserve one preparation. " + State());
                Assert.That(world.TryRemove("first-generator", out _, out var failure), Is.True, failure.ToString());
                Assert.That(world.Shops.TrySetBuffetPlan("second", "buffet-stew", 1, 2), Is.True);
                bool reclaimedSecond = false;
                for (int i = 0; i < 400; i++)
                {
                    world.Tick(.1, ambient);
                    if (world.Shops.TryReadCook("second", out var cook))
                    {
                        Assert.That(cook, Is.EqualTo(ResidentNeedTests.Person));
                        reclaimedSecond = true;
                    }
                    if (world.Shops.TryReadBuffetPlan("second", "buffet-stew", out second) && second.Ready == 2) break;
                }
                Assert.That(reclaimedSecond, Is.True, "A power outage during preparation must release the automatic cook for other work. " + State());
                Assert.That(second.Ready, Is.EqualTo(2), State());
                Assert.That(world.Shops.TryReadBuffetPlan("first", "buffet-stew", out var paused), Is.True);
                Assert.That(paused.Ready, Is.Zero);
                Assert.That(paused.InProgress, Is.EqualTo(1), "The paused preparation must retain its single ingredient reservation.");
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out error), Is.True, error);
                world = restored;
                Assert.That(world.Shops.TryReadBuffetPlan("first", "buffet-stew", out paused), Is.True);
                Assert.That(paused.InProgress, Is.EqualTo(1));
                Assert.That(world.Shops.TryReadCook("first", out _), Is.False);
                Assert.That(world.Facilities.TryGetSnapshot("first", out var before), Is.True);
                int food = before.Inventory.Count("survival:preserved_food");
                int water = before.Inventory.Count("drinking-water");
                Assert.That(world.Facilities.TryPlaceForSetup("replacement-generator", generator.Id, new CellCoord(5, 0), 0, out error), Is.True, error);
                for (int i = 0; i < 400; i++) world.Tick(.1, ambient);
                Assert.That(world.Shops.TryReadBuffetPlan("first", "buffet-stew", out var completed), Is.True);
                Assert.That(completed.Ready, Is.EqualTo(1), State());
                Assert.That(completed.InProgress, Is.Zero);
                Assert.That(world.Facilities.TryGetSnapshot("first", out var after), Is.True);
                Assert.That(after.Inventory.Count("survival:preserved_food"), Is.EqualTo(food - 1));
                Assert.That(after.Inventory.Count("drinking-water"), Is.EqualTo(water - 1));
                string State()
                {
                    world.Construction.Workforce.TryReadWorker(ResidentNeedTests.Person, out var worker);
                    world.Residents.TryRead(ResidentNeedTests.Person, out var resident);
                    return string.Join("; ", new[] { "first", "second" }.Select(id =>
                    {
                        world.Facilities.TryGetSnapshot(id, out var facility);
                        world.Shops.TryReadBuffetPlan(id, "buffet-stew", out var plan);
                        world.Shops.TryReadCook(id, out var cook);
                        return $"{id}: power={facility.PowerFraction}, cook={cook}, ready={plan.Ready}, inProgress={plan.InProgress}, food={facility.Inventory.Count("survival:preserved_food")}, water={facility.Inventory.Count("drinking-water")}";
                    })) + $"; worker={worker.Cell}, residentAction={resident.Action}";
                }
            }
            finally
            {
                Object.DestroyImmediate(blueprint);
                Object.DestroyImmediate(power);
                Object.DestroyImmediate(generator);
                Object.DestroyImmediate(generation);
            }
        }

        [Test]
        public static void BuffetWaitsForPowerAndResumesItsReservedBatchAfterReload()
        {
            var blueprint = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(
                "Assets/Settings/World/SandboxContent/Buffet counter.asset"));
            var power = ScriptableObject.CreateInstance<FacilityPowerSO>();
            try
            {
                using (var data = new SerializedObject(power))
                {
                    data.FindProperty("demand").intValue = 16;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(blueprint))
                {
                    data.FindProperty("id").stringValue = "electric-buffet";
                    data.FindProperty("productionStaffing").enumValueIndex = 2;
                    var features = data.FindProperty("features");
                    features.arraySize++;
                    features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = power;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine), catalog =>
                {
                    var definitions = catalog.FindProperty("facilities");
                    definitions.arraySize++;
                    definitions.GetArrayElementAtIndex(definitions.arraySize - 1).objectReferenceValue = blueprint;
                });
                Assert.That(world.Facilities.TryPlaceForSetup("buffet", blueprint.Id, new CellCoord(8, 0), 0, out var error), Is.True, error);
                Assert.That(world.Facilities.TryPlaceForSetup("generator", "wood-generator", new CellCoord(7, 0), 0, out error), Is.True, error);
                Assert.That(world.Shops.TrySetMenuPrice("buffet", "buffet-stew", 3), Is.True);
                Assert.That(world.Shops.TrySetBuffetPlan("buffet", "buffet-stew", 0, 1), Is.True);
                Assert.That(world.Facilities.TryDepositItem("buffet", "survival:preserved_food", 1), Is.True);
                Assert.That(world.Facilities.TryDepositItem("buffet", "drinking-water", 1), Is.True);
                var ambient = new EnvironmentStepInputs(20, 70);
                world.Tick(1, ambient);
                Assert.That(GridWorldPersistence.CaptureForSceneReload(world).shops.kitchens.Single(k => k.kitchen == "buffet").batchSeconds, Is.Zero);
                Assert.That(world.Facilities.TryDepositItem("generator", "wood", 2), Is.True);
                world.Tick(.2, ambient);
                var save = ResidentNeedTests.Save(world);
                Assert.That(save.shops.kitchens.Single(k => k.kitchen == "buffet").batchSeconds, Is.GreaterThan(0));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out error), Is.True, error);
                for (int i = 0; i < 300; i++) restored.Tick(.1, ambient);
                Assert.That(restored.Shops.TryReadBuffetPlan("buffet", "buffet-stew", out var plan), Is.True);
                Assert.That(plan.Ready, Is.EqualTo(1));
                Assert.That(plan.InProgress, Is.Zero);
            }
            finally { Object.DestroyImmediate(blueprint); Object.DestroyImmediate(power); }
        }
    }
}
