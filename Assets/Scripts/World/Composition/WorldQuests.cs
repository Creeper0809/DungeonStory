using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Quests;
using DungeonStory.World.Quests.Integration;
using DungeonStory.World.Construction;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private QuestCampaign quests;
        private long questSerial;
        public IQuestCommands QuestCommands => quests.Commands;
        public IQuestQuery Quests => quests.Query;
        public IReadOnlyList<QuestDefinitionSO> QuestDefinitions => quests.Definitions;
        public IRoomArrangementQuery RoomArrangements { get; private set; }
        internal void ConfigureQuests(QuestCatalogSO content, ContentRelations relations) => quests.Configure(content, relations);
        public bool TryOfferQuest(string definition, string issuer, string target, out string reason)
        {
            if (ticking || placements.IsNotifying) { reason = "월드가 처리 중입니다."; return false; }
            string key;
            do { key = "quest:" + (++questSerial); } while (Quests.TryRead(key, out _));
            return quests.TryOffer(definition, key, issuer, target, out reason);
        }
        public bool TryOfferQuest(string definition, string issuer, IReadOnlyList<QuestTargetBinding> targets, out string reason)
        {
            if (ticking || placements.IsNotifying) { reason = "월드가 처리 중입니다."; return false; }
            string key;
            do { key = "quest:" + (++questSerial); } while (Quests.TryRead(key, out _));
            try { return quests.TryOffer(definition, new QuestBinding(key, issuer, bindings: targets), out reason); }
            catch (ArgumentException exception) { reason = exception.Message; return false; }
        }
        public void CollectQuestDeliveryTargets(List<(string id, OutboundShipmentSnapshot shipment)> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            foreach (string id in workforce.Shipments.OpenIds)
                if (workforce.Shipments.TryRead(id, out var shipment)) destination.Add((id, shipment));
        }
        private void InitializeQuests()
        {
            RoomArrangements = FacilitySimulation.CreateRoomArrangementQuery(Rooms, Navigation);
            bool revisionsObserved = false;
            long dependencyRevision = 0;
            var previous = ReadDependencies();
            long ReadRevision()
            {
                var current = ReadDependencies();
                if (!revisionsObserved || current != previous)
                {
                    previous = current; revisionsObserved = true;
                    unchecked { dependencyRevision++; }
                }
                return dependencyRevision;
            }
            (long, long, long, long, long, long, long, long) ReadDependencies() =>
                (Facilities.LayoutRevision, Facilities.StockAndSeatingRevision, Facilities.FurnishingRevision,
                    Facilities.OperationRevision, Rooms.Revision, Navigation.Revision, Research.Revision, Residents.WorkSettingsRevision);
            quests = new QuestCampaign(RoomArrangements, new QuestRewards(this),
                (facility, item) => Facilities.TryGetSnapshot(facility, out var view) ? view.Inventory.Available(item) : 0,
                actor => Residents.TryRead(actor, out _),
                id => Research.TryRead(id, out var view) && view.IsCompleted,
                ReadRevision,
                id => Facilities.TryGetSnapshot(id, out _),
                id => workforce.Shipments.TryRead(id, out _),
                id => Campaign.Region != null && Campaign.Region.TryGetSite(id, out _));
            quests.Transitioned += RecordQuestTransition;
            DefenseTuning.Hit += hit => quests.RecordDefenseHit(new QuestFact(hit.Character, hit.Facility, null, 1));
            FacilitySimulation.ProductionCompleted += (actor, facility, item, units) => quests.RecordProduction(new QuestFact(actor, facility, item, units));
            Construction.ProjectCompleted += completion =>
            {
                if (!completion.IsBoundary && completion.Kind == ConstructionProjectKind.Build && Facilities.TryGetSnapshot(completion.TargetId, out var view))
                    quests.RecordConstruction(new QuestFact(completion.Actor, completion.TargetId, view.Definition.Id, 1));
            };
            workforce.Shipments.HandedOver += (actor, shipment, item, units) => quests.RecordDelivery(new QuestFact(actor, shipment, item, units));
            Campaign.ReconnaissanceCompleted += (site, actor, cell) => quests.RecordExploration(new QuestFact(actor, site, null, 1));
        }
        private void RecordQuestTransition(QuestTransition transition)
        {
            string actor = transition.Binding.IssuerKey;
            if (string.IsNullOrEmpty(actor)) return;
            string phase = transition.Kind switch
            {
                QuestTransitionKind.Accepted => "의뢰 수락",
                QuestTransitionKind.Failed => "의뢰 실패",
                QuestTransitionKind.Abandoned => "의뢰 포기",
                QuestTransitionKind.Completed => "의뢰 완료",
                _ => "의뢰 보상"
            };
            string detail = phase + " · " + transition.Title;
            if (transition.Kind == QuestTransitionKind.RewardPaid && Quests.TryRead(transition.Binding.InstanceKey, out var view))
                foreach (var reward in view.Rewards)
                    if (reward.Key == transition.RewardKey) { detail += " / " + reward.Label; break; }
            residentSimulation.RecordStationCompletion(actor, detail);
        }
        private sealed class QuestRewards : IQuestRewardReceiver
        {
            private readonly FacilitySystem facilities;
            private readonly Research.ResearchSimulation research;
            private readonly Residents.ResidentSystem residents;
            private readonly GridWorld world;
            internal QuestRewards(GridWorld world)
            {
                this.world = world;
                facilities = world.Facilities;
                research = world.research;
                residents = world.Residents;
            }
            public bool TryGrantRune(string runeId, int count, out string reason)
            {
                reason = "기질 공방이 없습니다.";
                return world.HasRuneWorkshop && world.RuneWorkshopCommands.TryGrantRune(runeId, count, out reason);
            }
            public bool TryGrantPattern(string patternId, string instanceId, out string reason)
            {
                reason = "기질 공방이 없습니다.";
                return world.HasRuneWorkshop && world.RuneWorkshopCommands.TryGrantPattern(patternId, instanceId, out reason);
            }
            public bool TryGrantEngravingCharges(int reengrave, int corrupt, out string reason)
            {
                reason = "기질 공방이 없습니다.";
                return world.HasRuneWorkshop && world.RuneWorkshopCommands.TryGrantCharges(reengrave, corrupt, out reason);
            }
            public bool TryReceiveItems(string target, string item, int units, out string reason)
            {
                bool accepted = facilities.TryDepositItem(target, item, units);
                reason = accepted ? null : "보상을 받을 시설의 허용 품목과 빈 공간을 확인하세요."; return accepted;
            }
            public bool TryGrantKnowledge(string source, string project, out string reason) => research.TryGrantUnlock(source, project, out reason);
            public bool TryApplyMood(string character, string source, Residents.MoodEffectDefinition effect, out string reason) =>
                residents.TryApplyMoodEffect(character, source, effect, out reason);
        }
    }
}
