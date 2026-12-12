using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Quests;
using DungeonStory.World.Quests.Integration;
using DungeonStory.World.Residents;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class QuestTargetSlotContractTests
    {
        private readonly List<ScriptableObject> assets = new();
        [TearDown] public void Cleanup() { foreach (var asset in assets) Object.DestroyImmediate(asset); assets.Clear(); }

        [Test]
        public void ExplorationAndWarehouseReward_UseIndependentSlots_AndRestoreOnlyUnpaidRewards()
        {
            var site = Slot("target", QuestTargetKind.CampaignSite); var store = Slot("reward-store", QuestTargetKind.Facility);
            var item = Make<WorldItemSO>(); Set(item, "id", "wood");
            var goal = Goal<ExplorationObjectiveSO>("survey", site);
            var one = Reward("one", store, item, 1); var two = Reward("two", store, item, 2);
            var definition = Definition("survey", new[] { site, store }, new[] { goal }, new[] { one, two });
            var catalog = Catalog(definition); var owner = new Receiver();
            using (var campaign = Campaign(catalog, owner))
            {
                var binding = new QuestBinding("quest", "issuer", "site", new[] { new QuestTargetBinding("reward-store", "warehouse") });
                Assert.That(campaign.TryOffer("survey", binding, out var reason), Is.True, reason);
                Assert.That(campaign.Commands.TryAccept("quest", out reason), Is.True, reason);
                campaign.RecordExploration(new QuestFact("issuer", "site", null, 1)); campaign.Advance(0);
                Assert.That(campaign.Commands.TryRebindTarget("quest", "reward-store", "warehouse-two", out reason), Is.True, reason);
                Assert.That(Read(campaign).Status, Is.EqualTo(QuestStatus.Claimable)); Assert.That(Read(campaign).Objectives[0].Progress, Is.EqualTo(1));
                owner.BlockTwo = true;
                Assert.That(campaign.Commands.TryClaimRewards("quest", out _), Is.False);
                Assert.That(owner.Total, Is.EqualTo(1)); Assert.That(owner.LastStore, Is.EqualTo("warehouse-two"));
                Assert.That(Read(campaign).Rewards[0].Status, Is.EqualTo(QuestRewardStatus.Paid));
                var saved = campaign.Capture();
                using (var restored = Campaign(catalog, owner))
                {
                    restored.Restore(saved); owner.BlockTwo = false;
                    Assert.That(restored.Commands.TryClaimRewards("quest", out reason), Is.True, reason);
                    Assert.That(owner.Total, Is.EqualTo(3)); Assert.That(owner.Calls, Is.EqualTo(3));
                    Assert.That(Read(restored).Targets.Single(value => value.SlotKey == "reward-store").InstanceKey, Is.EqualTo("warehouse-two"));
                    Assert.That(restored.Commands.TryClaimRewards("quest", out _), Is.False);
                    Assert.That(owner.Total, Is.EqualTo(3));
                }
            }
        }

        [Test]
        public void FacilityThenSiteStages_PreserveSeparateBindings_ThroughPartialRestore()
        {
            var work = Slot("target", QuestTargetKind.Facility); var site = Slot("survey-site", QuestTargetKind.CampaignSite); var store = Slot("reward-store", QuestTargetKind.Facility);
            var item = Make<WorldItemSO>(); Set(item, "id", "wood");
            var produce = Goal<ProducedItemObjectiveSO>("produce", work, 2); Set(produce, "item", item); Set(produce, "atBoundFacility", true);
            var survey = Goal<ExplorationObjectiveSO>("survey", site);
            var definition = Definition("staged", new[] { work, site, store }, new[] { produce }, new[] { Reward("wood", store, item, 1) }, new[] { survey });
            var catalog = Catalog(definition); var owner = new Receiver();
            using (var campaign = Campaign(catalog, owner))
            {
                Assert.That(campaign.TryOffer("staged", new QuestBinding("quest", "issuer", "workshop", new[] { new QuestTargetBinding("survey-site", "site"), new QuestTargetBinding("reward-store", "warehouse") }), out var reason), Is.True, reason);
                campaign.Commands.TryAccept("quest", out _); campaign.RecordProduction(new QuestFact("issuer", "workshop", "wood", 1)); campaign.Advance(0);
                var save = campaign.Capture(); Assert.That(Read(campaign).Objectives[0].Progress, Is.EqualTo(1));
                using (var restored = Campaign(catalog, owner))
                {
                    restored.Restore(save); restored.Advance(0);
                    restored.RecordProduction(new QuestFact("issuer", "wrong-facility", "wood", 1)); restored.Advance(0);
                    Assert.That(Read(restored).Objectives[0].Progress, Is.EqualTo(1));
                    restored.RecordProduction(new QuestFact("issuer", "workshop", "wood", 1)); restored.Advance(0);
                    Assert.That(Read(restored).StageKey, Is.EqualTo("stage-1"));
                    restored.RecordExploration(new QuestFact("issuer", "site", null, 1)); restored.Advance(0);
                    Assert.That(restored.Commands.TryClaimRewards("quest", out reason), Is.True, reason);
                    Assert.That(owner.LastStore, Is.EqualTo("warehouse")); Assert.That(owner.Total, Is.EqualTo(1));
                }
            }
        }

        [Test]
        public void SlotRebind_PreservesUnrelatedPendingEvents_AndRejectsUnregisteredOrWrongKinds()
        {
            var first = Slot("first", QuestTargetKind.Facility); var second = Slot("second", QuestTargetKind.Facility);
            var item = Make<WorldItemSO>(); Set(item, "id", "wood");
            var a = Goal<ProducedItemObjectiveSO>("a", first, 2); var b = Goal<ProducedItemObjectiveSO>("b", second, 2);
            foreach (var objective in new[] { a, b }) { Set(objective, "item", item); Set(objective, "atBoundFacility", true); }
            var definition = Definition("parallel", new[] { first, second }, new QuestObjectiveSO[] { a, b });
            using (var campaign = Campaign(Catalog(definition), new Receiver()))
            {
                Assert.That(campaign.TryOffer("parallel", new QuestBinding("quest", "issuer", bindings: new[] { new QuestTargetBinding("first", "workshop"), new QuestTargetBinding("second", "warehouse") }), out var reason), Is.True, reason);
                campaign.Commands.TryAccept("quest", out _);
                campaign.RecordProduction(new QuestFact("issuer", "warehouse", "wood", 1));
                Assert.That(campaign.Commands.TryRebindTarget("quest", "first", "warehouse-two", out reason), Is.True, reason);
                campaign.Advance(0);
                Assert.That(Read(campaign).Objectives.Single(value => value.Key == "b").Progress, Is.EqualTo(1));
                campaign.RecordProduction(new QuestFact("issuer", "warehouse-two", "wood", 2)); campaign.RecordProduction(new QuestFact("issuer", "warehouse", "wood", 1)); campaign.Advance(0);
                Assert.That(Read(campaign).Status, Is.EqualTo(QuestStatus.Claimable));
                Assert.That(campaign.Commands.TryRebindTarget("quest", "missing", "workshop", out _), Is.False);
                Assert.That(Read(campaign).Status, Is.EqualTo(QuestStatus.Claimable));
            }
            var wrong = Slot("wrong", QuestTargetKind.CampaignSite); Set(a, "targetSlot", wrong);
            using (var campaign = new QuestCampaign(null, new Receiver(), (_, _) => 0, _ => true, _ => false, () => 0))
                Assert.Throws<ArgumentException>(() => campaign.Configure(Catalog(Definition("wrong", new[] { wrong, second }, new QuestObjectiveSO[] { a, b }))));
            Set(a, "targetSlot", first);
            using (var campaign = new QuestCampaign(null, new Receiver(), (_, _) => 0, _ => true, _ => false, () => 0))
                Assert.Throws<ArgumentException>(() => campaign.Configure(Catalog(Definition("unregistered", new[] { second }, new QuestObjectiveSO[] { a, b }))));
        }

        private T Make<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); assets.Add(value); return value; }
        private QuestTargetSlotSO Slot(string key, QuestTargetKind kind) { var slot = Make<QuestTargetSlotSO>(); Set(slot, "key", key); Set(slot, "label", key); Set(slot, "ownerKind", (int)kind); return slot; }
        private T Goal<T>(string key, QuestTargetSlotSO slot, double required = 1) where T : QuestObjectiveSO
        { var goal = Make<T>(); Set(goal, "key", key); Set(goal, "label", key); Set(goal, "required", required); Set(goal, "targetSlot", slot); return goal; }
        private QuestItemRewardSO Reward(string key, QuestTargetSlotSO slot, WorldItemSO item, int units)
        { var reward = Make<QuestItemRewardSO>(); Set(reward, "key", key); Set(reward, "label", key); Set(reward, "targetSlot", slot); Set(reward, "item", item); Set(reward, "units", units); return reward; }
        private QuestDefinitionSO Definition(string key, QuestTargetSlotSO[] slots, QuestObjectiveSO[] first, QuestRewardSO[] rewards = null, QuestObjectiveSO[] second = null)
        {
            var definition = Make<QuestDefinitionSO>(); Set(definition, "id", key); Set(definition, "title", key); Refs(definition, "targetSlots", slots); Refs(definition, "rewards", rewards ?? Array.Empty<QuestRewardSO>());
            using var serialized = new SerializedObject(definition); var stages = serialized.FindProperty("stages"); stages.arraySize = second == null ? 1 : 2;
            for (int i = 0; i < stages.arraySize; i++)
            {
                var stage = stages.GetArrayElementAtIndex(i); stage.FindPropertyRelative("key").stringValue = "stage-" + i;
                var goals = i == 0 ? first : second; var entries = stage.FindPropertyRelative("objectives"); entries.arraySize = goals.Length;
                for (int j = 0; j < goals.Length; j++) entries.GetArrayElementAtIndex(j).objectReferenceValue = goals[j];
            }
            serialized.ApplyModifiedPropertiesWithoutUndo(); return definition;
        }
        private QuestCatalogSO Catalog(params QuestDefinitionSO[] definitions) { var catalog = Make<QuestCatalogSO>(); Refs(catalog, "quests", definitions); return catalog; }
        private static QuestCampaign Campaign(QuestCatalogSO catalog, Receiver owner)
        { var campaign = new QuestCampaign(null, owner, (_, _) => 0, _ => true, _ => false, () => 0, id => id == "workshop" || id == "warehouse" || id == "warehouse-two", id => id == "contract", id => id == "site"); campaign.Configure(catalog); return campaign; }
        private static QuestView Read(QuestCampaign campaign) { Assert.That(campaign.Query.TryRead("quest", out var view), Is.True); return view; }
        private static void Set(ScriptableObject asset, string name, object value)
        {
            using var data = new SerializedObject(asset); var property = data.FindProperty(name); Assert.That(property, Is.Not.Null, name);
            if (value is string text) property.stringValue = text; else if (value is bool flag) property.boolValue = flag;
            else if (value is int number) property.intValue = number; else if (value is double real) property.doubleValue = real; else property.objectReferenceValue = (Object)value;
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void Refs(ScriptableObject asset, string name, params ScriptableObject[] values)
        { using var data = new SerializedObject(asset); var array = data.FindProperty(name); array.arraySize = values.Length; for (int i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; data.ApplyModifiedPropertiesWithoutUndo(); }
        private sealed class Receiver : IQuestRewardReceiver
        {
            internal bool BlockTwo; internal int Total, Calls; internal string LastStore;
            public bool TryReceiveItems(string target, string item, int units, out string reason)
            { Calls++; LastStore = target; reason = "Warehouse full."; if (units == 2 && BlockTwo) return false; Total += units; return true; }
            public bool TryApplyMood(string character, string source, MoodEffectDefinition effect, out string reason) { reason = "Not authored."; return false; }
            public bool TryGrantKnowledge(string source, string research, out string reason) { reason = "Not authored."; return false; }
        }
    }
}
