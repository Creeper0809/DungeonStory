using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Quests;
using DungeonStory.World.Quests.Integration;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class QuestAuthoredConditionContractTests
    {
        private readonly List<ScriptableObject> assets = new();
        [TearDown] public void Cleanup() { foreach (var asset in assets) Object.DestroyImmediate(asset); assets.Clear(); }

        [Test]
        public void Hold_UsesGameTime_ResetsWhenUnmet_AndCompletesOnlyOnce()
        {
            bool exists = true; long revision = 0;
            var condition = Create<QuestResidentConditionSO>();
            var objective = Hold(condition, 10);
            var definition = Definition("hold", objective);
            using (var campaign = Campaign(Catalog(definition), _ => exists, _ => false, () => revision))
            {
                Assert.That(campaign.TryOffer("hold", "instance", "issuer", "target", out _), Is.True);
                Assert.That(campaign.Commands.TryAccept("instance", out _), Is.True);
                campaign.Advance(3);
                Assert.That(campaign.Capture().Instances[0].Objectives[0].Progress, Is.EqualTo(3));
                campaign.Advance(0);
                Assert.That(campaign.Capture().Instances[0].Objectives[0].Progress, Is.EqualTo(3), "Paused world time must not advance hold progress.");
                exists = false; revision++; campaign.Advance(1);
                Assert.That(Read(campaign).Objectives[0].Progress, Is.Zero);
                campaign.Advance(2);
                exists = true; revision++; campaign.Advance(0);
                campaign.Advance(9);
                Assert.That(campaign.Capture().Instances[0].Objectives[0].Progress, Is.EqualTo(9));
                Assert.That(Read(campaign).Status, Is.EqualTo(QuestStatus.Active));
                campaign.Advance(1);
                Assert.That(Read(campaign).Status, Is.EqualTo(QuestStatus.Claimable));
                Assert.That(campaign.Commands.TryClaimRewards("instance", out _), Is.True);
                Assert.That(campaign.Commands.TryClaimRewards("instance", out _), Is.False);
                Assert.That(campaign.Query.HasCompletedDefinition("hold"), Is.True);
            }
        }

        [Test]
        public void Hold_RestoresElapsedTime_WithoutReplayingCompletion()
        {
            var condition = Create<QuestResidentConditionSO>();
            var catalog = Catalog(Definition("hold", Hold(condition, 10)));
            using (var campaign = Campaign(catalog, _ => true, _ => false, () => 0))
            {
                campaign.TryOffer("hold", "instance", "issuer", "target", out _); campaign.Commands.TryAccept("instance", out _);
                campaign.Advance(4);
                var saved = campaign.Capture();
                Assert.That(saved.Instances[0].Objectives[0].Progress, Is.EqualTo(4));
                using (var restored = Campaign(catalog, _ => true, _ => false, () => 0))
                {
                    restored.Restore(saved); restored.Advance(0); restored.Advance(5);
                    Assert.That(restored.Capture().Instances[0].Objectives[0].Progress, Is.EqualTo(9));
                    restored.Advance(1);
                    Assert.That(Read(restored).Status, Is.EqualTo(QuestStatus.Claimable));
                    restored.Commands.TryClaimRewards("instance", out _);
                    var completed = restored.Capture();
                    restored.Restore(completed);
                    Assert.That(restored.Commands.TryClaimRewards("instance", out _), Is.False);
                    Assert.That(restored.Query.HasCompletedDefinition("hold"), Is.True);
                }
            }
        }

        [Test]
        public void AuthoredResidentResearchAndQuestConditions_UseOwnerQueries_AndCycleIsRejected()
        {
            bool researchComplete = false;
            var resident = Create<QuestResidentConditionSO>();
            var researchProject = Create<ResearchProjectSO>(); Set(researchProject, "id", "research:gate");
            var research = Create<QuestResearchConditionSO>(); Set(research, "project", researchProject);
            var first = Definition("first", Hold(resident, 1));
            var prerequisite = Create<QuestPrerequisiteConditionSO>(); Set(prerequisite, "prerequisite", first);
            var group = Create<QuestConditionsSO>(); SetArray(group, "children", resident, research, prerequisite);
            var second = Definition("second", Hold(resident, 1)); Set(second, "acceptCondition", group);
            using (var campaign = Campaign(Catalog(first, second), id => id == "issuer", id => id == "research:gate" && researchComplete, () => 0))
            {
                campaign.TryOffer("first", "first-instance", "issuer", "", out _);
                campaign.TryOffer("second", "second-instance", "issuer", "", out _);
                Assert.That(campaign.Commands.TryAccept("second-instance", out _), Is.False);
                campaign.Commands.TryAccept("first-instance", out _); campaign.Advance(1); campaign.Commands.TryClaimRewards("first-instance", out _);
                Assert.That(campaign.Commands.TryAccept("second-instance", out _), Is.False);
                researchComplete = true;
                Assert.That(campaign.Commands.TryAccept("second-instance", out _), Is.True);
            }
            var cycle = Create<QuestConditionsSO>(); SetArray(cycle, "children", cycle);
            var invalid = Definition("cycle", Hold(resident, 1)); Set(invalid, "acceptCondition", cycle);
            using (var campaign = new QuestCampaign(null, new NoRewards(), (_, _) => 0, _ => true, _ => true, () => 0))
                Assert.Throws<ArgumentException>(() => campaign.Configure(Catalog(invalid)));
        }

        [Test]
        public void Prerequisite_RequiresTheRegisteredAsset_AndAllowsForwardReferences()
        {
            var resident = Create<QuestResidentConditionSO>();
            var first = Definition("first", Hold(resident, 1));
            var other = Definition("first", Hold(resident, 1));
            var prerequisite = Create<QuestPrerequisiteConditionSO>();
            Set(prerequisite, "prerequisite", first);
            var second = Definition("second", Hold(resident, 1));
            Set(second, "acceptCondition", prerequisite);
            using var campaign = new QuestCampaign(null, new NoRewards(), (_, _) => 0, _ => true, _ => false, () => 0);
            Assert.Throws<ArgumentException>(() => campaign.Configure(Catalog(second)));
            Assert.Throws<ArgumentException>(() => campaign.Configure(Catalog(other, second)));
            Assert.That(campaign.Definitions, Is.Empty);
            Assert.That(campaign.TryOffer("first", "first-instance", "issuer", "", out _), Is.False);
            Assert.Throws<ArgumentException>(() => campaign.Configure(Catalog(first, other)));

            campaign.Configure(Catalog(second, first));
            Assert.That(campaign.TryOffer("second", "second-instance", "issuer", "", out _), Is.True);
            Assert.That(campaign.Commands.TryAccept("second-instance", out _), Is.False);
            Assert.That(campaign.TryOffer("first", "first-instance", "issuer", "", out _), Is.True);
            Assert.That(campaign.Commands.TryAccept("first-instance", out _), Is.True);
            campaign.Advance(1);
            Assert.That(campaign.Commands.TryClaimRewards("first-instance", out _), Is.True);
            Assert.That(campaign.Commands.TryAccept("second-instance", out _), Is.True);
        }

        [Test]
        public void TargetBindings_UseActualOwnerType_AndRejectDestroyedTargetWithoutAccepting()
        {
            var item = Create<WorldItemSO>(); Set(item, "id", "item:contract-test");
            var delivery = Create<DeliveryObjectiveSO>();
            Set(delivery, "key", "delivery"); Set(delivery, "label", "납품"); Set(delivery, "required", 2d); Set(delivery, "item", item);
            var exploration = Create<ExplorationObjectiveSO>();
            Set(exploration, "key", "exploration"); Set(exploration, "label", "답사"); Set(exploration, "required", 1d);
            bool contractExists = true;
            using (var campaign = new QuestCampaign(null, new NoRewards(), (_, _) => 0, _ => true, _ => false, () => 0,
                id => id == "facility", id => id == "contract" && contractExists, id => id == "site"))
            {
                campaign.Configure(Catalog(Definition("delivery", delivery), Definition("explore", exploration)));
                Assert.That(campaign.TryOffer("delivery", "wrong", "", "facility", out _), Is.False);
                Assert.That(campaign.TryOffer("delivery", "delivery-instance", "", "contract", out _), Is.True);
                contractExists = false;
                Assert.That(campaign.Commands.TryAccept("delivery-instance", out _), Is.False);
                Assert.That(campaign.Query.TryRead("delivery-instance", out var waiting), Is.True);
                Assert.That(waiting.Status, Is.EqualTo(QuestStatus.Offered));
                contractExists = true;
                Assert.That(campaign.Commands.TryAccept("delivery-instance", out _), Is.True);
                campaign.RecordDelivery(new QuestFact("actor", "contract", "item:contract-test", 1)); campaign.Advance(0);
                Assert.That(campaign.Commands.TryRebindTarget("delivery-instance", "facility", out _), Is.False);
                Assert.That(campaign.Query.TryRead("delivery-instance", out var current), Is.True);
                Assert.That(current.TargetKey, Is.EqualTo("contract")); Assert.That(current.Objectives[0].Progress, Is.EqualTo(1));
                Assert.That(campaign.TryOffer("explore", "explore-instance", "", "contract", out _), Is.False);
                Assert.That(campaign.TryOffer("explore", "explore-instance", "", "site", out _), Is.True);
                campaign.Commands.TryAccept("explore-instance", out _);
                campaign.RecordExploration(new QuestFact("actor", "site", null, 1)); campaign.Advance(0);
                Assert.That(campaign.Query.TryRead("explore-instance", out var explored), Is.True);
                Assert.That(explored.Status, Is.EqualTo(QuestStatus.Claimable));
            }
        }

        [Test]
        public void CompletedQuestRevision_InvalidatesDependentFailureCondition_WithoutOwnerRevisionChange()
        {
            var resident = Create<QuestResidentConditionSO>();
            var first = Definition("first", Hold(resident, 1));
            var prerequisite = Create<QuestPrerequisiteConditionSO>(); Set(prerequisite, "prerequisite", first);
            var second = Definition("second", Hold(resident, 100)); Set(second, "failureCondition", prerequisite);
            using (var campaign = Campaign(Catalog(first, second), _ => true, _ => false, () => 0))
            {
                int failed = 0;
                campaign.Transitioned += transition => { if (transition.Kind == QuestTransitionKind.Failed) failed++; };
                campaign.TryOffer("first", "first-instance", "issuer", "", out _); campaign.Commands.TryAccept("first-instance", out _);
                campaign.TryOffer("second", "second-instance", "issuer", "", out _); campaign.Commands.TryAccept("second-instance", out _);
                campaign.Advance(1); campaign.Commands.TryClaimRewards("first-instance", out _); campaign.Advance(0);
                Assert.That(campaign.Query.TryRead("second-instance", out var failedQuest), Is.True);
                Assert.That(failedQuest.Status, Is.EqualTo(QuestStatus.Failed)); Assert.That(failed, Is.EqualTo(1));
                campaign.Restore(campaign.Capture()); campaign.Advance(0);
                Assert.That(failed, Is.EqualTo(1));
            }
        }

        [Test]
        public void WorldQuestTransitions_RecordResidentJournalOnce_AndRestoreDoesNotReplay()
        {
            var resident = Create<QuestResidentConditionSO>();
            var catalog = Catalog(Definition("journal-quest", Hold(resident, 1)));
            var world = ResidentNeedTests.World(settings => ResidentNeedTests.HoldNeedsAtFraction(settings, .8f),
                settings => settings.FindProperty("quests").objectReferenceValue = catalog);
            Assert.That(world.TryOfferQuest("journal-quest", ResidentNeedTests.Person, "unused-non-facility-target", out _), Is.True);
            var instance = world.Quests.ReadAll()[0].InstanceKey;
            Assert.That(world.QuestCommands.TryAccept(instance, out _), Is.True);
            world.Tick(1, new DungeonStory.World.Environment.EnvironmentStepInputs(20, 70));
            Assert.That(world.QuestCommands.TryClaimRewards(instance, out _), Is.True);
            int before = JournalCount(); Assert.That(before, Is.EqualTo(2));
            world = ProductionOrderTests.Reload(world);
            Assert.That(JournalCount(), Is.EqualTo(before));
            Assert.That(world.QuestCommands.TryClaimRewards(instance, out _), Is.False);
            Assert.That(JournalCount(), Is.EqualTo(before));
            int JournalCount()
            {
                int count = 0;
                foreach (var row in world.Residents.GetRecentActivity(ResidentNeedTests.Person))
                    if (row.Description.Contains("journal-quest")) count += row.Count;
                return count;
            }
        }

        private T Create<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); assets.Add(value); return value; }
        private HoldConditionObjectiveSO Hold(QuestConditionSO condition, double seconds)
        {
            var objective = Create<HoldConditionObjectiveSO>();
            Set(objective, "key", "held"); Set(objective, "label", "조건 유지"); Set(objective, "required", seconds); Set(objective, "condition", condition); return objective;
        }
        private QuestDefinitionSO Definition(string key, QuestObjectiveSO objective)
        {
            var definition = Create<QuestDefinitionSO>(); Set(definition, "id", key); Set(definition, "title", key);
            var serialized = new SerializedObject(definition); var stages = serialized.FindProperty("stages"); stages.arraySize = 1;
            var stage = stages.GetArrayElementAtIndex(0); stage.FindPropertyRelative("key").stringValue = "stage";
            var goals = stage.FindPropertyRelative("objectives"); goals.arraySize = 1; goals.GetArrayElementAtIndex(0).objectReferenceValue = objective;
            serialized.ApplyModifiedPropertiesWithoutUndo(); return definition;
        }
        private QuestCatalogSO Catalog(params QuestDefinitionSO[] definitions) { var catalog = Create<QuestCatalogSO>(); SetArray(catalog, "quests", definitions); return catalog; }
        private static QuestCampaign Campaign(QuestCatalogSO catalog, Func<string, bool> resident, Func<string, bool> research, Func<long> revision)
        { var result = new QuestCampaign(null, new NoRewards(), (_, _) => 0, resident, research, revision); result.Configure(catalog); return result; }
        private static QuestView Read(QuestCampaign campaign) { Assert.That(campaign.Query.TryRead("instance", out var view), Is.True); return view; }
        private static void Set(ScriptableObject asset, string name, object value)
        {
            var serialized = new SerializedObject(asset); var property = serialized.FindProperty(name); Assert.That(property, Is.Not.Null, name);
            if (value is string text) property.stringValue = text;
            else if (value is double number) property.doubleValue = number;
            else property.objectReferenceValue = (Object)value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void SetArray(ScriptableObject asset, string name, params ScriptableObject[] values)
        {
            var serialized = new SerializedObject(asset); var property = serialized.FindProperty(name); property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        private sealed class NoRewards : IQuestRewardReceiver
        {
            public bool TryReceiveItems(string target, string item, int units, out string reason) { reason = "No rewards authored."; return false; }
            public bool TryApplyMood(string character, string source, DungeonStory.World.Residents.MoodEffectDefinition effect, out string reason) { reason = "No rewards authored."; return false; }
            public bool TryGrantKnowledge(string source, string research, out string reason) { reason = "No rewards authored."; return false; }
        }
    }
}
