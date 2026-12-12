using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
namespace DungeonStory.Tests.WorldContracts
{
    public static class FortGuardPostContractTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        [Test]
        public static void TwoPatrolsUseIndependentClocksAndResumeAfterReload()
        {
            var world = Create(false);
            var before = world.Campaign.Guards.ToDictionary(g => g.Id, g => g.Cell);
            bool firstMoved = false, secondMoved = false;
            for (int i = 0; i < 160; i++)
            {
                world.Tick(.1, Ambient);
                var guards = world.Campaign.Guards.Where(g => g.IsPatrol).ToArray();
                Assert.That(guards.Length, Is.EqualTo(2));
                firstMoved |= guards[0].Cell != before[guards[0].Id];
                secondMoved |= guards[1].Cell != before[guards[1].Id];
            }
            Assert.That(firstMoved && secondMoved, Is.True);
            var saved = ResidentNeedTests.Save(world);
            Assert.That(saved.campaign.guards.All(g => g.hasPostState), Is.True);
            var positions = world.Campaign.Guards.ToDictionary(g => g.Id, g => g.Cell);
            world = ProductionOrderTests.Reload(world);
            foreach (var guard in world.Campaign.Guards) Assert.That(guard.Cell, Is.EqualTo(positions[guard.Id]));
            for (int i = 0; i < 25; i++) world.Tick(.1, Ambient);
            Assert.That(world.Campaign.Guards.Any(g => g.Cell != positions[g.Id]), Is.True);
            saved.campaign.guards[0].patrolIndex = int.MaxValue;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
        }
        [Test]
        public static void AuthoredGuardRestRecoversOnlyAtBedThenReturnsToPatrol()
        {
            var world = Create(true);
            var guard = world.Campaign.Guards.First(g => g.EntryId == ExpeditionContractTests.Lower);
            double initial = ResidentNeedTests.Read(world, guard.Id, "need:sleep");
            Until(world, () => world.Campaign.Guards.Single(g => g.Id == guard.Id).Activity == ExpeditionGuardActivity.GoingToRest);
            Assert.That(ResidentNeedTests.Read(world, guard.Id, "need:sleep"), Is.EqualTo(initial).Within(1e-6));
            Until(world, () => world.Campaign.Guards.Single(g => g.Id == guard.Id).Activity == ExpeditionGuardActivity.Resting);
            Until(world, () => ResidentNeedTests.Read(world, guard.Id, "need:sleep") > initial + .05);
            double recovered = ResidentNeedTests.Read(world, guard.Id, "need:sleep");
            world = ProductionOrderTests.Reload(world);
            Assert.That(ResidentNeedTests.Read(world, guard.Id, "need:sleep"), Is.EqualTo(recovered).Within(1e-6));
            Until(world, () => world.Campaign.Guards.Single(g => g.Id == guard.Id).Activity == ExpeditionGuardActivity.Duty);
            Assert.That(ResidentNeedTests.Read(world, guard.Id, "need:sleep"), Is.GreaterThan(initial + .2));
            var other = world.Campaign.Guards.Single(g => g.EntryId == ExpeditionContractTests.Upper);
            Assert.That(other.Activity, Is.EqualTo(ExpeditionGuardActivity.Duty));
            Assert.That(ResidentNeedTests.Read(world, other.Id, "need:sleep"), Is.EqualTo(initial).Within(1e-6), "A guard without a bed must not recover remotely.");
        }
        [Test]
        public static void SharedBedHasOneClaimAcrossReloadAndPassesToWaitingGuard()
        {
            var world = Create(true, true);
            Until(world, () => world.Campaign.Guards.Any(g => g.Activity == ExpeditionGuardActivity.Resting));
            var first = world.Campaign.Guards.Single(g => g.Activity == ExpeditionGuardActivity.Resting);
            var waiting = world.Campaign.Guards.Single(g => g.Id != first.Id);
            Assert.That(waiting.Activity, Is.EqualTo(ExpeditionGuardActivity.Duty));
            double waitingSleep = ResidentNeedTests.Read(world, waiting.Id, "need:sleep");
            var saved = ResidentNeedTests.Save(world);
            var rows = saved.campaign.guards;
            var sleeping = rows.Single(g => g.actor == first.Id);
            var duplicate = rows.Single(g => g.actor == waiting.Id);
            duplicate.activity = ExpeditionGuardActivity.GoingToRest;
            duplicate.restActivity = sleeping.restActivity;
            duplicate.restElapsed = 0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False,
                "Two guards cannot restore the same sleeping-place reservation.");
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Campaign.Guards.Count(g => g.Activity == ExpeditionGuardActivity.Resting ||
                g.Activity == ExpeditionGuardActivity.GoingToRest), Is.EqualTo(1));
            Assert.That(ResidentNeedTests.Read(world, waiting.Id, "need:sleep"), Is.EqualTo(waitingSleep).Within(1e-6));
            Until(world, () => world.Campaign.Guards.Single(g => g.Id == waiting.Id).Activity == ExpeditionGuardActivity.Resting);
            Assert.That(world.Campaign.Guards.Single(g => g.Id == first.Id).Activity,
                Is.Not.EqualTo(ExpeditionGuardActivity.Resting));
            Until(world, () => ResidentNeedTests.Read(world, waiting.Id, "need:sleep") > waitingSleep + .05);
        }
        private static void Until(GridWorld world, Func<bool> condition)
        {
            for (int i = 0; i < 1200 && !condition(); i++) world.Tick(.1, Ambient);
            Assert.That(condition(), Is.True);
        }
        private static GridWorld Create(bool rest, bool sharedBed = false)
        {
            FortressSiteSO fort = null;
            WorldMapGenerationSO map = null;
            var tree = ScriptableObject.CreateInstance<CharacterRoleTreeSO>();
            try
            {
                using (var roles = new SerializedObject(tree))
                {
                    var branches = roles.FindProperty("branches"); branches.arraySize = rest ? 2 : 1;
                    branches.GetArrayElementAtIndex(0).enumValueIndex = (int)(rest ? CharacterActionKind.Rest : CharacterActionKind.Patrol);
                    if (rest) branches.GetArrayElementAtIndex(1).enumValueIndex = (int)CharacterActionKind.Patrol;
                    roles.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine);
                    if (rest) ResidentNeedTests.ConfigureNeed(routine, "need:sleep", 0, 0);
                    routine.FindProperty("guardTree").objectReferenceValue = tree;
                    routine.FindProperty("maxBreakdownChance").floatValue = 0;
                }, catalog =>
                {
                    fort = ResidentNeedTests.CloneRegionalFort(catalog, ExpeditionContractTests.Fort, out map);
                    using var settings = new SerializedObject(fort);
                    // This fixture explicitly authors two posts, one guard each, with the source unit's body definition.
                    ResidentNeedTests.UseEntranceGuards(settings, catalog);
                    var entries = settings.FindProperty("entrances");
                    var lower = entries.GetArrayElementAtIndex(0);
                    var upper = entries.GetArrayElementAtIndex(1);
                    upper.FindPropertyRelative("guardStrength").floatValue = 10;
                    upper.FindPropertyRelative("guardCell").vector2IntValue = lower.FindPropertyRelative("guardCell").vector2IntValue;
                    var posts = settings.FindProperty("guardPosts"); posts.arraySize = 2;
                    for (int i = 0; i < 2; i++)
                    {
                        var post = posts.GetArrayElementAtIndex(i);
                        post.FindPropertyRelative("entrance").stringValue = entries.GetArrayElementAtIndex(i).FindPropertyRelative("id").stringValue;
                        post.FindPropertyRelative("sight").intValue = 3 + i;
                        post.FindPropertyRelative("stepSeconds").floatValue = .2f + i * .2f;
                        post.FindPropertyRelative("dwellSeconds").floatValue = .4f;
                        post.FindPropertyRelative("hasBed").boolValue = rest && (sharedBed || i == 0);
                        post.FindPropertyRelative("bed").vector2IntValue = settings.FindProperty("diningCell").vector2IntValue;
                        var path = post.FindPropertyRelative("patrol"); path.arraySize = 2;
                        path.GetArrayElementAtIndex(0).vector2IntValue = settings.FindProperty("patrolStart").vector2IntValue;
                        path.GetArrayElementAtIndex(1).vector2IntValue = settings.FindProperty("patrolEnd").vector2IntValue;
                    }
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }, regional: true);
                Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort, new[] { ResidentNeedTests.Person }, ExpeditionMode.Direct, out var reason), Is.True, reason);
                Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege);
                return world;
            }
            finally { if (fort) Object.DestroyImmediate(fort); if (map) Object.DestroyImmediate(map); Object.DestroyImmediate(tree); }
        }
    }
}
