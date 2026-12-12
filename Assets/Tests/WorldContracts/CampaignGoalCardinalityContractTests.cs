using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Campaign;
using DungeonStory.World.Content;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CampaignGoalCardinalityContractTests
    {
        [Test]
        public void AuthoredHexTravelAndCheckpointRegression() => HexCampaignTests.Verify();

        private sealed class Forts : IFortCampaignQuery
        {
            internal readonly HashSet<string> Captured = new(StringComparer.Ordinal);
            public bool TryReadOutcome(string id, out FortOutcomeView view) { view = new(Captured.Contains(id)); return id == "a" || id == "b"; }
        }
        private sealed class Plans : IRaidPlanCommands, IRaidPlanQuery
        {
            internal int Accepted;
            public bool TryPlan(RaidPlanRequest request, out long id, out string reason) { id = ++Accepted; reason = null; return true; }
            public int CommittedCount => 0;
            public int CountAwaitingMuster(string siteId, string source = null) => 0;
            public bool HasOpenPlan(string sourceId) => false;
            public bool TryReadPlan(long id, out RaidPlanView view) { view = default; return false; }
            public void CopyPlans(List<RaidPlanView> output) => output.Clear();
        }
        private static CampaignSimulation Create(string[] goals, Forts forts, Func<double> clock)
        { var plans = new Plans(); return new(new CampaignDefinition(Array.Empty<RaidSourceDefinition>(), Array.Empty<CampaignEffectDefinition>(), goals), forts, plans, plans, clock); }
        private static CampaignCheckpoint Json(CampaignSimulation simulation) => JsonUtility.FromJson<CampaignCheckpoint>(JsonUtility.ToJson(simulation.Capture()));

        [Test]
        public void GoalLessCampaignKeepsIssuingScheduledRaidsAcrossReload()
        {
            var forts = new Forts(); var plans = new Plans(); double clock = 0;
            var source = new RaidSourceDefinition("source", "a", "travel",
                new RaidPlanDefinition("objective", "kind", new DungeonStory.World.Spatial.CellCoord(0, 0), 1, 1, 1), 0, 10);
            var definition = new CampaignDefinition(new[] { source }, Array.Empty<CampaignEffectDefinition>(), Array.Empty<string>());
            var simulation = new CampaignSimulation(definition, forts, plans, plans, () => clock);
            simulation.Advance(); Assert.That(plans.Accepted, Is.EqualTo(1));
            // This port represents resolved prior waves, so each subsequent due plan can be issued.
            clock = 10; simulation.Advance(); Assert.That(plans.Accepted, Is.EqualTo(2));
            var restored = new CampaignSimulation(definition, forts, plans, plans, () => clock); restored.Restore(Json(simulation));
            restored.Advance(); Assert.That(plans.Accepted, Is.EqualTo(2));
            clock = 20; restored.Advance(); Assert.That(plans.Accepted, Is.EqualTo(3));
            Assert.That(restored.Query.ReadProgress().Completed, Is.False);
        }

        [Test]
        public void GoalLessCampaignContinuesAcrossJsonRestoreAndRejectsAFakeCompletion()
        {
            var forts = new Forts(); double clock = 0;
            var simulation = Create(Array.Empty<string>(), forts, () => clock);
            for (int i = 0; i < 3; i++) { clock += 100; simulation.Advance(); }
            Assert.That(simulation.Query.ReadProgress().Completed, Is.False);
            Assert.That(simulation.Notifications.TryAcknowledgeCompletion(out _), Is.False);
            var restored = Create(Array.Empty<string>(), forts, () => clock); restored.Restore(Json(simulation));
            clock += 100; restored.Advance();
            Assert.That(restored.Query.ReadProgress().Completed, Is.False);
            var invalid = Json(restored); invalid.completed = true; invalid.completedAt = invalid.now;
            Assert.Throws<ArgumentException>(() => restored.Restore(invalid));
            Assert.That(restored.Query.ReadProgress().Completed, Is.False);
        }

        [Test]
        public void EveryGoalMustCompleteAndAcknowledgementSurvivesJsonRestore()
        {
            var forts = new Forts(); double clock = 0;
            var simulation = Create(new[] { "a", "b" }, forts, () => clock);
            forts.Captured.Add("a"); clock = 10; simulation.Advance();
            Assert.That(simulation.Query.ReadProgress().Completed, Is.False);
            var restored = Create(new[] { "a", "b" }, forts, () => clock); restored.Restore(Json(simulation));
            forts.Captured.Add("b"); clock = 20; restored.Advance();
            Assert.That(restored.Query.ReadProgress().Completed, Is.True);
            Assert.That(restored.Query.ReadProgress().CompletedAt, Is.EqualTo(20));
            Assert.That(restored.Notifications.TryAcknowledgeCompletion(out var reason), Is.True, reason);
            var final = Create(new[] { "a", "b" }, forts, () => clock); final.Restore(Json(restored));
            Assert.That(final.Query.ReadProgress().CompletionAcknowledged, Is.True);
            Assert.That(final.Notifications.TryAcknowledgeCompletion(out _), Is.True, "Acknowledgement is an idempotent command.");
            Assert.That(final.Query.ReadProgress().CompletedAt, Is.EqualTo(20));
            Assert.That(final.Query.ReadProgress().CompletionAcknowledged, Is.True);
        }

        [TestCase(0)] [TestCase(2)]
        public void AuthoredMapAndCampaignAcceptMatchingObjectiveCounts(int count)
        {
            var temporary = new List<Object>();
            T Clone<T>(T value) where T : Object { Assert.That(value, Is.Not.Null); var clone = Object.Instantiate(value); temporary.Add(clone); return clone; }
            try
            {
                var catalog = Clone(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                using var content = new SerializedObject(catalog);
                var map = Clone((WorldMapGenerationSO)content.FindProperty("worldMapGeneration").objectReferenceValue);
                content.FindProperty("worldMapGeneration").objectReferenceValue = map;
                var scenario = Clone((CampaignScenarioSO)content.FindProperty("campaignScenario").objectReferenceValue);
                content.FindProperty("campaignScenario").objectReferenceValue = scenario; content.ApplyModifiedPropertiesWithoutUndo();
                using var generation = new SerializedObject(map);
                var placements = generation.FindProperty("placements"); Assert.That(placements.arraySize, Is.GreaterThanOrEqualTo(count));
                for (int i = 0; i < placements.arraySize; i++) placements.GetArrayElementAtIndex(i).FindPropertyRelative("primaryObjective").boolValue = i < count;
                generation.ApplyModifiedPropertiesWithoutUndo();
                using var settings = new SerializedObject(scenario);
                settings.FindProperty("map").objectReferenceValue = map;
                var goals = settings.FindProperty("goals");
                var template = (CampaignGoalSO)goals.GetArrayElementAtIndex(0).objectReferenceValue;
                goals.arraySize = count;
                for (int i = 0; i < count; i++)
                {
                    var goal = Clone(template); goals.GetArrayElementAtIndex(i).objectReferenceValue = goal;
                    using var data = new SerializedObject(goal);
                    data.FindProperty("site").objectReferenceValue = placements.GetArrayElementAtIndex(i).FindPropertyRelative("site").objectReferenceValue;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                settings.ApplyModifiedPropertiesWithoutUndo();
                HashSet<string> Registered<T>(string field, Func<T, string> key) where T : Object
                {
                    var values = content.FindProperty(field); var ids = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < values.arraySize; i++) ids.Add(key((T)values.GetArrayElementAtIndex(i).objectReferenceValue));
                    return ids;
                }
                var parties = Registered<TravelPartySO>("travelParties", value => value.Id);
                var kinds = Registered<InvaderBlueprintSO>("invaders", value => value.Id);
                var objectives = Registered<RaidObjectiveSO>("raidObjectives", value => value.Id);
                CampaignDefinition Compile() => CampaignContentCompiler.CompileCampaign(scenario, map, parties.Contains, kinds.Contains, objectives.Contains);
                var definition = Compile(); var region = catalog.CreateRegion(17);
                Assert.That(definition.GoalSites.Count, Is.EqualTo(count));
                Assert.That(region.Sites.Count(site => site.IsPrimary), Is.EqualTo(count));
                if (count > 0)
                {
                    goals.arraySize = count - 1; settings.ApplyModifiedPropertiesWithoutUndo();
                    Assert.Throws<ArgumentException>(() => Compile());
                    Assert.That(definition.GoalSites.Count, Is.EqualTo(count));
                }
            }
            finally { for (int i = temporary.Count - 1; i >= 0; i--) Object.DestroyImmediate(temporary[i]); }
        }
    }
}
