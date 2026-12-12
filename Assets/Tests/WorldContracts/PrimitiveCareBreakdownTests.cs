using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PrimitiveCareBreakdownTests
    {
        private const string Person = "primitive-breakdown-resident";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [TestCase("need:sleep", "distress:sleep-critical", "GroundRest", 0, 0)]
        [TestCase("need:excretion", "distress:excretion-critical", "OutdoorDefecation", 0, 16)]
        [TestCase("need:hygiene", "distress:hygiene-critical", "RoughWash", 2, 0)]
        public void SavedFixationUsesRealPrimitiveCareAndRestoresControlWithoutDuplicatingOutputs(
            string need, string cause, string phase, int spentWater, int pollution)
        {
            var world = Create(need, cause);
            Assert.That(Read(world).FixationCause, Is.Not.Null);
            AssertControlRejected(world);
            long initialWater = world.Liquids.TotalUnits;
            double initialPollution = Pollution(world);
            Until(world, () => Read(world).Action == phase, "The saved cause must start its actual facilityless recovery action.");
            // Save during real execution, before a wash/defecation can publish an output.
            for (int i = 0; i < 10; i++) world.Tick(.1, Ambient);
            Assert.That(Read(world).FixationCause, Is.Not.Null);
            Assert.That(world.Liquids.TotalUnits, Is.EqualTo(initialWater));
            Assert.That(Pollution(world), Is.EqualTo(initialPollution));
            double savedNeed = Need(world, need);
            if (need == "need:sleep") Assert.That(savedNeed, Is.GreaterThan(.03), "Ground rest must recover only the time actually spent resting.");
            else Assert.That(savedNeed, Is.EqualTo(.03).Within(.001));
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            var row = saved.residents.actors.Single(actor => actor.id == Person);
            Assert.That(row.fixationCause, Is.EqualTo(cause));
            Assert.That(row.activityId, Is.Null.Or.Empty, "Transient primitive intent is reselected from durable needs and position.");
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var error), Is.True, error);
            world = loaded;
            Assert.That(Need(world, need), Is.EqualTo(savedNeed).Within(1e-9));
            Assert.That(world.Liquids.TotalUnits, Is.EqualTo(initialWater));
            Assert.That(Pollution(world), Is.EqualTo(initialPollution));
            AssertControlRejected(world);
            Until(world, () => Read(world).FixationCause == null, "Actual repeated recovery must reach the authored ninety-percent control threshold.");
            Assert.That(Need(world, need), Is.GreaterThanOrEqualTo(.9 - 1e-6));
            Assert.That(world.Liquids.TotalUnits, Is.EqualTo(initialWater - spentWater));
            Assert.That(Pollution(world), Is.EqualTo(initialPollution + pollution).Within(1e-8));
            Assert.That(world.Construction.Workforce.SetPaused(Person, true), Is.True);
            Assert.That(world.Construction.Workforce.SetPaused(Person, false), Is.True);
            Assert.That(world.Residents.TryUnenroll(Person), Is.True, "Recovered residents must accept normal control again.");
            long finalWater = world.Liquids.TotalUnits;
            double finalPollution = Pollution(world);
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(world.Liquids.TotalUnits, Is.EqualTo(finalWater));
            Assert.That(Pollution(world), Is.EqualTo(finalPollution));
        }

        private static GridWorld Create(string need, string cause)
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            ResidentRoutineSO routine;
            using (var content = new SerializedObject(catalog))
                routine = Object.Instantiate((ResidentRoutineSO)content.FindProperty("residentRoutine").objectReferenceValue);
            ResidentDistressSO legacyCause = null;
            try
            {
                using (var settings = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(settings);
                    ResidentNeedTests.ConfigureNeed(settings, need, .03f, 0);
                    // Random initiation is covered by ResidentMoodTests; this fixture supplies a valid active cause through the public save format.
                    settings.FindProperty("maxBreakdownChance").floatValue = 0;
                    settings.FindProperty("startingTraitGroups").arraySize = 0;
                    // This contract exercises cause-only saves and the original generic
                    // recovery executor. The eighteen authored episodes have separate tests.
                    var causes = settings.FindProperty("sustainedNeeds");
                    for (int i = 0; i < causes.arraySize; i++)
                    {
                        var entry = causes.GetArrayElementAtIndex(i);
                        var original = entry.objectReferenceValue as ResidentDistressSO;
                        if (!original) continue;
                        using var source = new SerializedObject(original);
                        if (source.FindProperty("id").stringValue != cause) continue;
                        legacyCause = Object.Instantiate(original);
                        using var legacy = new SerializedObject(legacyCause);
                        legacy.FindProperty("breakdowns").arraySize = 0;
                        legacy.ApplyModifiedPropertiesWithoutUndo();
                        entry.objectReferenceValue = legacyCause;
                        break;
                    }
                    Assert.That(legacyCause, Is.Not.Null, "The requested legacy cause must exist in the real Demo routine.");
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var content = new SerializedObject(catalog))
                {
                    content.FindProperty("residentRoutine").objectReferenceValue = routine;
                    content.ApplyModifiedPropertiesWithoutUndo();
                }
                var cells = new CellData[40];
                for (int x = 0; x < 20; x++)
                {
                    cells[x] = new CellData(TerrainKind.Ground, x == 16 ? CellArea.Interior : CellArea.Blocked);
                    cells[x + 20] = new CellData(TerrainKind.Ground, CellArea.Interior);
                }
                var setup = new NaturalEnvironmentSetup(new LiquidDefinition("water"),
                    new[] { new LiquidCellVolume(new CellCoord(16, 0), "water", 1000) },
                    Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>());
                var world = catalog.CreateWorld(20, 2, new CellData(TerrainKind.Ground, CellArea.Interior), null,
                    Array.Empty<BuilderProfileSO>(), cells, setup);
                Assert.That(world.Construction.Workforce.TryAdd(Person, new CellCoord(1, 1), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Person), Is.True);
                Assert.That(world.Residents.TrySetSchedule(Person, 0, 24, ResidentScheduleSlot.Anything), Is.True);
                var saved = GridWorldPersistence.CaptureForSceneReload(world);
                saved.residents.actors.Single(actor => actor.id == Person).fixationCause = cause;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var error), Is.True,
                    "The authored recoveryActivity must support this saved cause: " + error);
                return loaded;
            }
            finally { Object.DestroyImmediate(legacyCause); Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }
        private static void AssertControlRejected(GridWorld world)
        {
            Assert.That(world.Residents.TryUnenroll(Person), Is.False);
            Assert.That(world.Construction.Workforce.SetPaused(Person, true), Is.False);
        }
        private static double Pollution(GridWorld world) => ((ILiquidPollutionQuery)world.Liquids).TotalPollutionMass;
        private static ResidentSnapshot Read(GridWorld world)
        { Assert.That(world.Residents.TryRead(Person, out var actor), Is.True); return actor; }
        private static double Need(GridWorld world, string need)
        { Assert.That(world.Residents.TryReadNeed(Person, need, out var value), Is.True); return value; }
        private static void Until(GridWorld world, Func<bool> done, string message)
        {
            for (int i = 0; i < 2500 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, message);
        }
    }
}
