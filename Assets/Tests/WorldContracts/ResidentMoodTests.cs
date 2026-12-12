using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentMoodTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private const string First = "missed-two-meals", Second = "new-arrival", Table = "canteen", Site = "build";
        // The first draw is below 1% with seed 1. Seed 3868 draws 24.05%, then 3.38%.
        private const uint LowRollSeed = 1, MediumRollSeed = 3868;

        [Test]
        public static void BreakdownMatchesMoodAndPreservesEventsThroughRestore()
        {
            var world = ResidentNeedTests.World(s => ResidentNeedTests.HoldNeedsAtFraction(s));
            const string actor = ResidentNeedTests.Person;
            var rows = new List<MoodContribution>();
            double Check(GridWorld current, string id)
            {
                Assert.That(current.Residents.TryReadMoodBreakdown(id, rows, out double mood), Is.True);
                Assert.That(current.Residents.TryRead(id, out var state), Is.True);
                Assert.That(mood, Is.EqualTo(state.Mood).Within(1e-9));
                Assert.That(Math.Clamp(rows.Sum(row => row.Amount), 0, 1), Is.EqualTo(mood).Within(1e-9));
                return mood;
            }
            double baseline = Check(world, actor);
            Assert.That(rows.Count(row => row.NeedId != null), Is.EqualTo(6));
            var happy = new MoodEffectDefinition("test:happy", .12, 120, "즐거운 식사");
            Assert.That(world.Residents.TryApplyMoodEffect(actor, "meal", happy, out _), Is.True);
            Assert.That(world.Residents.TryApplyMoodEffect(actor, "meal", happy, out _), Is.True);
            Assert.That(world.Residents.TryApplyMoodEffect(actor, "fear", new MoodEffectDefinition("test:fear", -.08, 1, "불안한 시선"), out _), Is.True);
            Assert.That(Check(world, actor), Is.EqualTo(baseline + .04).Within(1e-6));
            Assert.That(rows.Count(row => row.Label == "즐거운 식사"), Is.EqualTo(1));
            world = Reload(world);
            Check(world, actor);
            Assert.That(rows.Single(row => row.Label == "불안한 시선").Amount, Is.EqualTo(-.08));
            world.Tick(1.1, Ambient);
            Check(world, actor);
            Assert.That(rows.Any(row => row.Label == "불안한 시선"), Is.False);
            var detached = rows.ToArray(); rows.Clear();
            Check(world, actor);
            Assert.That(rows.Count, Is.EqualTo(detached.Length));
            Assert.That(world.Residents.TryReadMoodBreakdown("missing", rows, out _), Is.False);
            Assert.That(rows, Is.Empty);

            var deprived = Hall(1);
            Enroll(deprived, First);
            deprived.Tick(30, Ambient); deprived.Tick(30, Ambient);
            Check(deprived, First);
            Assert.That(rows.Any(row => row.Amount < 0 && row.Stacks == 2), Is.True);
            Check(Reload(deprived), First);
            Assert.That(rows.Any(row => row.Amount < 0 && row.Stacks == 2), Is.True);
        }

        public static void Verify()
        {
            SameHungerDifferentHistoryPreservesCargoAndFixationThroughReload();
            MoodOnlySignalCanExpireWithoutHungerOrControlLoss();
            LowMoodAndSustainedNeedDetermineBreakdownRisk();
            FailedRollWaitsForNextIntervalThroughReload();
            SatisfactionAtTwentyRetainsControl();
            CurrentSaveRequiresRandomStateAndVersionElevenInitializesIt();
        }

        private static GridWorld Hall(float initialHunger, ResidentDistressSO extra = null, bool leisure = false,
            float baseMood = .6f, float initialThirst = 0)
        {
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Folder + "WorldCatalog.asset"));
            var routine = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(Folder + "Daily resident routine.asset"));
            try
            {
                using var settings = new SerializedObject(routine);
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                // These tests control mood and the random draw independently of comfort.
                var profiles = settings.FindProperty("needs");
                for (int i = 0; i < profiles.arraySize; i++)
                    profiles.GetArrayElementAtIndex(i).FindPropertyRelative("comfortMood").floatValue = 0;
                ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, 1 - initialHunger, 0);
                ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Thirst, 1 - initialThirst, 0);
                settings.FindProperty("baseMood").floatValue = baseMood;
                settings.FindProperty("freeSeconds").floatValue = leisure ? 2 : 0;
                settings.FindProperty("workSeconds").floatValue = leisure ? 8 : 180;
                if (extra != null)
                {
                    var rules = settings.FindProperty("sustainedNeeds");
                    int index = rules.arraySize++;
                    rules.GetArrayElementAtIndex(index).objectReferenceValue = extra;
                }
                settings.ApplyModifiedPropertiesWithoutUndo();
                using var content = new SerializedObject(catalog);
                content.FindProperty("residentRoutine").objectReferenceValue = routine;
                content.ApplyModifiedPropertiesWithoutUndo();
                return catalog.CreateWorld(128, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(routine);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        private static void Enroll(GridWorld world, string id)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(2, 0), 2), Is.True);
            Assert.That(world.Residents.TryEnroll(id), Is.True);
        }
        private static ResidentSnapshot Actor(GridWorld world, string id = First)
        {
            Assert.That(world.Residents.TryRead(id, out var actor), Is.True);
            return actor;
        }
        private static ConstructionWorkerSnapshot Worker(GridWorld world, string id = First)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True);
            return worker;
        }
        private static void Wait(GridWorld world, Func<bool> condition, string reason, EnvironmentStepInputs inputs = null)
        {
            for (int i = 0; i < 2000 && !condition(); i++) world.Tick(.1, inputs ?? Ambient);
            Assert.That(condition(), Is.True, reason);
        }
        private static void Tick(GridWorld world, int tenths)
        {
            for (int i = 0; i < tenths; i++) world.Tick(.1, Ambient);
        }
        private static GridWorld Reload(GridWorld world, uint? seed = null)
        {
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            if (seed.HasValue) save.residents.breakdownRandom = seed.Value;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        private static GridWorld EnrolledHall(float baseMood, uint seed, float hunger = 1, float thirst = 0)
        {
            var world = Hall(hunger, baseMood: baseMood, initialThirst: thirst);
            Enroll(world, First);
            return Reload(world, seed);
        }

        [Test]
        public static void LowMoodAndSustainedNeedDetermineBreakdownRisk()
        {
            void Check(float baseline, uint seed, double expectedMood, bool losesControl)
            {
                var world = EnrolledHall(baseline, seed);
                world.Tick(30, Ambient);
                var actor = Actor(world);
                Assert.That(actor.MoodEffectCount, Is.EqualTo(1));
                Assert.That(actor.Mood, Is.EqualTo(expectedMood).Within(.00001));
                Assert.That(actor.FixationCause != null, Is.EqualTo(losesControl));
            }

            Check(.38f, LowRollSeed, .16, true);
            Check(.38f, MediumRollSeed, .16, false);
            Check(.32f, MediumRollSeed, .10, true);
            Check(.6f, LowRollSeed, .38, false);
        }

        [Test]
        public static void FailedRollWaitsForNextIntervalThroughReload()
        {
            var world = EnrolledHall(.38f, MediumRollSeed);
            world.Tick(30, Ambient);
            Assert.That(Actor(world).MoodEffectCount, Is.EqualTo(1));
            Assert.That(Actor(world).FixationCause, Is.Null);
            uint afterFirstDraw = GridWorldPersistence.CaptureForSceneReload(world).residents.breakdownRandom;
            Assert.That(afterFirstDraw, Is.Not.EqualTo(MediumRollSeed));
            Tick(world, 149);
            var loaded = Reload(world);
            Tick(world, 150);
            loaded.Tick(15, Ambient);
            foreach (var candidate in new[] { world, loaded })
            {
                Assert.That(Actor(candidate).FixationCause, Is.Null);
                Assert.That(GridWorldPersistence.CaptureForSceneReload(candidate).residents.breakdownRandom, Is.EqualTo(afterFirstDraw));
                candidate.Tick(.1, Ambient);
                Assert.That(Actor(candidate).FixationCause, Is.Not.Null);
                Assert.That(Actor(candidate).MoodEffectCount, Is.EqualTo(2));
            }
            Assert.That(GridWorldPersistence.CaptureForSceneReload(loaded).residents.breakdownRandom,
                Is.EqualTo(GridWorldPersistence.CaptureForSceneReload(world).residents.breakdownRandom));
        }

        [Test]
        public static void SatisfactionAtTwentyRetainsControl()
        {
            void Check(float hunger, float thirst, bool losesControl)
            {
                var world = EnrolledHall(.10f, LowRollSeed, hunger, thirst);
                world.Tick(30, Ambient);
                Assert.That(Actor(world).FixationCause != null, Is.EqualTo(losesControl));
            }
            Check(.8f, 0, false);
            Check(.81f, 0, true);
            Check(0, .8f, false);
            Check(0, .81f, true);
        }

        [Test]
        public static void CurrentSaveRequiresRandomStateAndVersionElevenInitializesIt()
        {
            var world = EnrolledHall(.38f, MediumRollSeed);
            world.Tick(15, Ambient);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            saved.residents.breakdownRandom = 0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
            ResidentNeedTests.WriteLegacySandboxNeeds(saved, 11);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var migrated, out var error), Is.True, error);
            Assert.That(GridWorldPersistence.CaptureForSceneReload(migrated).residents.breakdownRandom, Is.Not.Zero);
            Assert.That(Actor(migrated).MoodEffectCount, Is.Zero);
            migrated.Tick(15, Ambient);
            Assert.That(Actor(migrated).MoodEffectCount, Is.EqualTo(1));
        }

        [Test]
        public static void SameHungerDifferentHistoryPreservesCargoAndFixationThroughReload()
        {
            var world = Hall(1);
            Enroll(world, First);
            Tick(world, 299);
            Assert.That(Actor(world).MoodEffectCount, Is.Zero);
            world = Reload(world, LowRollSeed);
            Tick(world, 2);
            Assert.That(Actor(world).MoodEffectCount, Is.EqualTo(1));
            Assert.That(Actor(world).FixationCause, Is.Null);
            Tick(world, 262);
            Assert.That(Actor(world).MoodEffectCount, Is.EqualTo(1), "Meal retries cannot stack a single missed interval.");
            Assert.That(world.Facilities.TryPlaceForSetup(Table, "table", new CellCoord(1, 0), 0, out var error), Is.True, error);
            Assert.That(world.Construction.TryAddSupply("wood-stock", new CellCoord(3, 0), 8, out error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("wood-stock", "wood", 4), Is.True);
            Assert.That(world.Construction.TryStart(Site, "table", new CellCoord(118, 0), 0, out error), Is.True, error);
            Enroll(world, Second);
            Wait(world, () => Worker(world).Bag.Total == 2 && Worker(world, Second).Bag.Total == 2, "Both residents must collect real cargo.");
            Wait(world, () => Actor(world).FixationCause != null, "The low roll at the second missed meal must trigger fixation.");
            Assert.That(Actor(world).MoodEffectCount, Is.EqualTo(2));
            Assert.That(ResidentNeedTests.Read(world, First, ResidentNeedTests.Hunger),
                Is.EqualTo(ResidentNeedTests.Read(world, Second, ResidentNeedTests.Hunger)));
            Assert.That(Actor(world, Second).FixationCause, Is.Null);
            Assert.That(Worker(world, Second).SiteId, Is.EqualTo(Site));
            Assert.That(Worker(world).SiteId, Is.Null);
            Assert.That(Worker(world).Bag.Count("wood"), Is.EqualTo(2));
            Assert.That(world.Residents.TryUnenroll(First), Is.False);
            Assert.That(world.Construction.Workforce.SetPaused(First, true), Is.False);
            Assert.That(world.Construction.Workforce.TryAssignSite(First, Site), Is.False);
            Tick(world, 15);
            Assert.That(Actor(world).Meals, Is.Zero);
            Assert.That(Actor(world).FixationCause, Is.Not.Null);
            Assert.That(world.Facilities.TryDepositItem(Table, "meal", 1), Is.True);
            Wait(world, () => Actor(world).TargetId == Table, "Fixated resident must reserve the meal while carrying cargo.");
            world = Reload(world);
            Assert.That(Actor(world).TargetId, Is.EqualTo(Table));
            Assert.That(Actor(world).FixationCause, Is.Not.Null);
            Assert.That(Worker(world).Bag.Count("wood"), Is.EqualTo(2));
            Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, Worker(world).Cell, 100, out _, out error), Is.True, error);
            Wait(world, () => Actor(world).Evacuating, "Immediate danger must preempt the fixation.");
            Assert.That(Actor(world).FixationCause, Is.Not.Null);
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var released), Is.True);
            Assert.That(released.OccupiedSeats, Is.Zero);
            Assert.That(released.Inventory.Count("meal"), Is.EqualTo(1));
            world = Reload(world);
            var vents = new EnvironmentSource[world.Grid.CellCount];
            for (int i = 0; i < vents.Length; i++)
                vents[i] = new EnvironmentSource(new CellCoord(i, 0), EnvironmentChannels.Ventilation, 100);
            Wait(world, () => Actor(world).Meals == 1, "The resident must resume eating after gas clearance.", new EnvironmentStepInputs(20, 70, vents));
            Tick(world, 12);
            Assert.That(Actor(world).FixationCause, Is.Not.Null, "One portion has not reached the authored recovery goal.");
            Assert.That(Worker(world).Bag.Count("wood"), Is.EqualTo(2));
            Assert.That(world.Facilities.TryDepositItem(Table, "meal", 1), Is.True);
            Wait(world, () => Actor(world).Meals == 2 && Actor(world).FixationCause == null, "The second real portion must restore control.");
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var final), Is.True);
            Assert.That(final.Inventory.Count("meal"), Is.Zero);
            long outstanding = world.Construction.SiteSnapshots[0].RemainingNeed("wood");
            Wait(world, () => Worker(world).Bag.Total == 0 && (world.Construction.SiteSnapshots.Count == 0 ||
                world.Construction.SiteSnapshots[0].RemainingNeed("wood") <= outstanding - 2),
                "Recovered resident must physically deliver the two units held through the episode.");
            Assert.That(world.Residents.TryUnenroll(First), Is.True);
        }

        [Test]
        public static void MoodOnlySignalCanExpireWithoutHungerOrControlLoss()
        {
            var cause = ScriptableObject.CreateInstance<ResidentDistressSO>();
            cause.name = "Test leisure pressure";
            try
            {
                using var data = new SerializedObject(cause);
                data.FindProperty("id").stringValue = "distress:test-leisure";
                data.FindProperty("signal").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ResidentScoreFactorSO>(Folder + "Free time.asset");
                data.FindProperty("secondsPerEvent").floatValue = .5f;
                data.FindProperty("durationSeconds").floatValue = 4;
                data.FindProperty("moodLoss").floatValue = .55f;
                data.FindProperty("stackLimit").intValue = 1;
                data.ApplyModifiedPropertiesWithoutUndo();
                var world = Hall(0, cause, true);
                Enroll(world, First);
                Wait(world, () => Actor(world).MoodEffectCount == 1, "The independent signal must produce a mood event.");
                Assert.That(Actor(world).Mood, Is.LessThan(.2));
                Assert.That(Actor(world).FixationCause, Is.Null, "Low mood alone cannot trigger a food fixation.");
                Tick(world, 10);
                Assert.That(Actor(world).MoodEffectCount, Is.EqualTo(1));
                var save = GridWorldPersistence.CaptureForSceneReload(world);
                save.residents.actors[0].distress[0].remaining[0] = -1;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out _), Is.False);
                var legacy = GridWorldPersistence.CaptureForSceneReload(world);
                legacy.version = 8;
                legacy.residents.actors[0].needs = null;
                legacy.residents.actors[0].hunger = 0;
                legacy.residents.actors[0].distress = null;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var old, out var error), Is.True, error);
                Assert.That(Actor(old).Mood, Is.EqualTo(.6).Within(.001));
                Wait(world, () => Actor(world).MoodEffectCount == 0, "An expired effect must release its mood penalty.");
                Assert.That(Actor(world).Mood, Is.EqualTo(.6).Within(.001));
            }
            finally { UnityEngine.Object.DestroyImmediate(cause); }
        }
    }
}
