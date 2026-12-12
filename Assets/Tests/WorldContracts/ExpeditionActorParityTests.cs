using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ExpeditionActorParityTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        public static void Verify()
        {
            DifferentLegWoundsKeepDifferentExpeditionWalkingRates();
            AwayNeedsAdvanceOnceAcrossReloadAndReturn();
            SleepingGuardDoesNotPayWorkingDrain();
        }

        [Test]
        public static void DifferentLegWoundsKeepDifferentExpeditionWalkingRates()
        {
            var world = Create(false);
            string[] ids = { ResidentNeedTests.Person, "parity:slow" };
            Assert.That(world.Construction.Workforce.TryAdd(ids[1], new CellCoord(2, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(ids[1]), Is.True);
            Assert.That(world.Bodies.TryInjure(ids[0], "leg:left", 10), Is.True);
            Assert.That(world.Bodies.TryInjure(ids[1], "leg:left", 80), Is.True);
            Depart(world, ids);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege);
            Assert.That(world.Campaign.TryDeploy(ExpeditionContractTests.Lower, ids, ExpeditionOrder.Assault, out var error), Is.True, error);
            var start = world.Campaign.Members[0].Cell;
            int[] firstStep = { 0, 0 };
            for (int tick = 1; tick <= 1000 && firstStep.Any(t => t == 0); tick++)
            {
                world.Tick(.01, Ambient);
                for (int i = 0; i < ids.Length; i++)
                    if (firstStep[i] == 0 && world.Campaign.Members.Single(m => m.Id == ids[i]).Cell != start) firstStep[i] = tick;
            }
            Assert.That(firstStep[0], Is.GreaterThan(0));
            Assert.That(firstStep[1], Is.GreaterThan(firstStep[0]), "Two wounded residents must retain the difference in their leg function.");
        }

        [Test]
        public static void AwayNeedsAdvanceOnceAcrossReloadAndReturn()
        {
            const float declaredThirstDecay = .001f;
            const double probeSeconds = .2;
            var world = Create(false, declaredThirstDecay);
            string id = ResidentNeedTests.Person;
            Depart(world, new[] { id });
            double before = ResidentNeedTests.Read(world, id, ResidentNeedTests.Thirst);
            Assert.That(before, Is.GreaterThan(declaredThirstDecay * probeSeconds), "Probe must stay above the need clamp.");
            world.Tick(probeSeconds, Ambient);
            Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Thirst), Is.EqualTo(before - declaredThirstDecay * probeSeconds).Within(1e-6));
            world = ProductionOrderTests.Reload(world);
            before = ResidentNeedTests.Read(world, id, ResidentNeedTests.Thirst);
            Assert.That(before, Is.GreaterThan(declaredThirstDecay * probeSeconds), "Probe must stay above the need clamp.");
            world.Tick(probeSeconds, Ambient);
            Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Thirst), Is.EqualTo(before - declaredThirstDecay * probeSeconds).Within(1e-6));
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege);
            Assert.That(world.Campaign.TryWithdraw(out var error), Is.True, error);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home);
            before = ResidentNeedTests.Read(world, id, ResidentNeedTests.Thirst);
            Assert.That(before, Is.GreaterThan(declaredThirstDecay * probeSeconds), "Probe must stay above the need clamp.");
            world.Tick(probeSeconds, Ambient);
            Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Thirst), Is.EqualTo(before - declaredThirstDecay * probeSeconds).Within(1e-6));
        }

        [Test]
        public static void SleepingGuardDoesNotPayWorkingDrain()
        {
            var world = Create(true);
            Depart(world, new[] { ResidentNeedTests.Person });
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege);
            var guard = world.Campaign.Guards.Where(g => g.EntryId == ExpeditionContractTests.Lower).OrderBy(g => g.Id, StringComparer.Ordinal).First();
            Until(world, () => world.Campaign.Guards.Single(g => g.Id == guard.Id).Activity == ExpeditionGuardActivity.Resting);
            double hunger = ResidentNeedTests.Read(world, guard.Id, ResidentNeedTests.Hunger);
            double sleep = ResidentNeedTests.Read(world, guard.Id, "need:sleep");
            world.Tick(.1, Ambient);
            Assert.That(ResidentNeedTests.Read(world, guard.Id, ResidentNeedTests.Hunger), Is.EqualTo(hunger).Within(1e-6));
            Assert.That(ResidentNeedTests.Read(world, guard.Id, "need:sleep"), Is.GreaterThan(sleep));
        }

        private static void Depart(GridWorld world, string[] ids) =>
            Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort, ids, ExpeditionMode.Direct, out var error), Is.True, error);
        private static void Until(GridWorld world, Func<bool> done)
        {
            for (int i = 0; i < 2000 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, world.Campaign.Phase.ToString());
        }
        private static GridWorld Create(bool restingGuard, float thirstDecay = .01f)
        {
            FortressSiteSO fort = null;
            WorldMapGenerationSO map = null;
            var tree = ScriptableObject.CreateInstance<CharacterRoleTreeSO>();
            try
            {
                using (var settings = new SerializedObject(tree))
                {
                    var branches = settings.FindProperty("branches"); branches.arraySize = 2;
                    branches.GetArrayElementAtIndex(0).enumValueIndex = (int)CharacterActionKind.Rest;
                    branches.GetArrayElementAtIndex(1).enumValueIndex = (int)CharacterActionKind.Patrol;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                return ResidentNeedTests.World(settings =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(settings, .8f);
                    ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Thirst, .8f, thirstDecay);
                    ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, .8f, 0, .03f);
                    ResidentNeedTests.ConfigureNeed(settings, "need:sleep", .2f, 0);
                    settings.FindProperty("maxBreakdownChance").floatValue = 0;
                    if (restingGuard) settings.FindProperty("guardTree").objectReferenceValue = tree;
                }, settings =>
                {
                    fort = ResidentNeedTests.CloneRegionalFort(settings, ExpeditionContractTests.Fort, out map);
                    using var content = new SerializedObject(fort);
                    var entries = content.FindProperty("entrances");
                    if (!restingGuard)
                    {
                        for (int i = 0; i < entries.arraySize; i++) entries.GetArrayElementAtIndex(i).FindPropertyRelative("guardStrength").floatValue = 0;
                        foreach (var field in new[] { "garrisonProfile", "recruitmentProfile", "economyProfile" }) content.FindProperty(field).objectReferenceValue = null;
                        content.FindProperty("recruitmentProfiles").arraySize = 0;
                        content.FindProperty("supplyRoutes").arraySize = 0;
                    }
                    var posts = content.FindProperty("guardPosts"); posts.arraySize = restingGuard ? 1 : 0;
                    if (restingGuard)
                    {
                        var post = posts.GetArrayElementAtIndex(0);
                        var entry = entries.GetArrayElementAtIndex(0);
                        post.FindPropertyRelative("entrance").stringValue = entry.FindPropertyRelative("id").stringValue;
                        post.FindPropertyRelative("sight").intValue = 3;
                        post.FindPropertyRelative("stepSeconds").floatValue = .2f;
                        post.FindPropertyRelative("dwellSeconds").floatValue = .4f;
                        post.FindPropertyRelative("hasBed").boolValue = true;
                        post.FindPropertyRelative("bed").vector2IntValue = entry.FindPropertyRelative("guardCell").vector2IntValue;
                        post.FindPropertyRelative("patrol").arraySize = 0;
                    }
                    content.ApplyModifiedPropertiesWithoutUndo();
                }, regional: true);
            }
            finally { if (fort) Object.DestroyImmediate(fort); if (map) Object.DestroyImmediate(map); Object.DestroyImmediate(tree); }
        }
    }
}
