using System;
using System.Linq;
using DungeonStory.World.Authoring;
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
    public sealed class RaidPreservationContractTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public void PerishableCountedSku_RaidLootReloadAndDowning_PreservePhysicalLotWithoutFoodTag()
        {
            WithProfile("Wood", () =>
            {
                var world = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset").CreateWorld();
                Assert.That(world.Facilities.TryPlaceForSetup("store", "warehouse", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem("store", "wood", 3), Is.True);
                world.Tick(6, Ambient);
                Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "store", out var notice), Is.True);
                Assert.That(world.Defense.TrySendRaider(notice, "invader:scout", new CellCoord(0, 0)), Is.True);
                Until(world, () => world.Defense.LootTaken == 2);
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                var carrier = saved.defense.invaders.Single();
                Assert.That(carrier.cargo, Is.Zero);
                var lot = carrier.food.Single();
                Assert.That(lot.item, Is.EqualTo("wood"));
                Assert.That(lot.units, Is.EqualTo(2));
                Assert.That(lot.remaining, Is.InRange(1, 940));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
                var reloaded = GridWorldPersistence.CaptureForSceneReload(restored).defense.invaders.Single().food.Single();
                Assert.That(reloaded.id, Is.EqualTo(lot.id));
                Assert.That(reloaded.units, Is.EqualTo(2));
                Assert.That(reloaded.remaining, Is.InRange(lot.remaining, Math.Min(1000, lot.remaining + 1)));
                string id = restored.Defense.ReadInvader(0).CharacterId;
                Assert.That(restored.Bodies.TryInjure(id, "leg:left", 100), Is.True);
                Assert.That(restored.Bodies.TryInjure(id, "leg:right", 100), Is.True);
                restored.Tick(.1, Ambient);
                Assert.That(restored.Defense.ReadInvader(0).IsDowned, Is.True);
                Assert.That(restored.Defense.ReadInvader(0).CargoUnits, Is.Zero);
                Assert.That(restored.Defense.LootTaken, Is.EqualTo(2));
                Assert.That(restored.Defense.LootDropped, Is.EqualTo(2));
                Assert.That(restored.Defense.LootEscaped, Is.Zero);
                Assert.That(restored.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("wood")), Is.EqualTo(2));
                var dropped = GridWorldPersistence.CaptureForSceneReload(restored).construction.groundStock
                    .Where(p => p.item == "wood").SelectMany(p => p.food).Single();
                Assert.That(dropped.id, Is.EqualTo(lot.id));
                Assert.That(dropped.units, Is.EqualTo(2));
                Assert.That(dropped.remaining, Is.InRange(Math.Max(0, reloaded.remaining - 2), reloaded.remaining));
                Assert.That(GridWorldPersistence.CaptureForSceneReload(restored).defense.invaders.Single().food, Is.Empty);
            });
        }

        [Test]
        public void PerishableRaiderFood_UsesActualLootForTheUrgentConsumptionActivity()
        {
            WithProfile("PreservedFood", () => ServingParityTests.RaiderAppliesTheUrgentMatchingActivity(false));
        }

        private static void WithProfile(string asset, Action test)
        {
            var profile = ScriptableObject.CreateInstance<PerishabilityProfileSO>();
            WorldItemSO item = null;
            Object previous = null;
            bool created = false, connected = false;
            string path = "Assets/Tests/WorldContracts/qa-raid-preservation-" + Guid.NewGuid().ToString("N") + ".asset";
            try
            {
                using (var settings = new SerializedObject(profile))
                {
                    settings.FindProperty("id").stringValue = "preservation:raid-test";
                    settings.FindProperty("lifetimeSeconds").doubleValue = 100;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(profile, path);
                created = true;
                item = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/" + asset + ".asset");
                Assert.That(item, Is.Not.Null, asset);
                using (var settings = new SerializedObject(item))
                {
                    previous = settings.FindProperty("preservation").objectReferenceValue;
                    settings.FindProperty("preservation").objectReferenceValue = profile;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                    connected = true;
                }
                Assert.That(item.Preservation, Is.SameAs(profile));
                test();
            }
            finally
            {
                if (connected)
                {
                    using var settings = new SerializedObject(item);
                    settings.FindProperty("preservation").objectReferenceValue = previous;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                if (created)
                {
                    if (!AssetDatabase.DeleteAsset(path)) throw new InvalidOperationException("Cannot remove the temporary raid preservation fixture.");
                }
                else Object.DestroyImmediate(profile);
            }
        }

        private static void Until(GridWorld world, Func<bool> condition)
        {
            for (int i = 0; i < 600 && !condition(); i++) world.Tick(.1, Ambient);
            Assert.That(condition(), Is.True, "The raider must reach the tested loot state.");
        }
    }
}
