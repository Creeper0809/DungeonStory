using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Content;

namespace DungeonStory.World.Quests.Integration
{
    public interface IQuestRewardReceiver
    {
        bool TryReceiveItems(string target, string item, int units, out string reason);
        bool TryApplyMood(string character, string source, Residents.MoodEffectDefinition effect, out string reason);
        bool TryGrantKnowledge(string source, string research, out string reason);
        bool TryGrantRune(string runeId, int count, out string reason)
        { reason = "기질 보상 수신자가 연결되지 않았습니다."; return false; }
        bool TryGrantPattern(string patternId, string instanceId, out string reason)
        { reason = "문양 보상 수신자가 연결되지 않았습니다."; return false; }
        bool TryGrantEngravingCharges(int reengrave, int corrupt, out string reason)
        { reason = "각인권 보상 수신자가 연결되지 않았습니다."; return false; }
    }

    // Each stream represents an already committed owner result. It carries no mutation capability.
    public readonly struct QuestFact
    {
        public string Actor { get; }
        public string Target { get; }
        public string Definition { get; }
        public int Units { get; }
        public QuestFact(string actor, string target, string definition, int units)
        { if (units <= 0) throw new ArgumentOutOfRangeException(nameof(units)); Actor = actor; Target = target; Definition = definition; Units = units; }
    }
    internal sealed class QuestFactSource
    {
        private readonly List<EventObjective> listeners = new();
        internal void Register(EventObjective objective) => listeners.Add(objective);
        internal void Remove(EventObjective objective) => listeners.Remove(objective);
        internal void Publish(QuestFact fact)
        { for (int i = 0; i < listeners.Count; i++) listeners[i].Observe(fact); }
    }
    internal interface IQuestBindingValidator
    { bool TryValidate(QuestBinding binding, out string reason); }
    internal static class QuestBindingChecks
    {
        internal static bool Validate(object definition, QuestBinding binding, out string reason)
        {
            try
            {
                if (definition is IQuestBindingValidator validator) return validator.TryValidate(binding, out reason);
                reason = null; return true;
            }
            catch (Exception exception) { reason = "의뢰 관계를 확인하지 못했습니다: " + exception.Message; return false; }
        }
        internal static string RequiredOwner(Func<string, bool> exists, string key, string label) =>
            string.IsNullOrWhiteSpace(key) ? label + "을(를) 지정하세요." : exists == null ? label + " 조회가 연결되지 않았습니다." : exists(key) ? null : label + "이(가) 없습니다.";
    }
    internal sealed class QuestCompilation
    {
        internal readonly QuestSimulation Simulation;
        internal readonly QuestFactSource Production = new(), Construction = new(), Delivery = new(), Exploration = new(), DefenseHit = new(), ActivityObservation = new();
        internal readonly IRoomArrangementQuery Rooms;
        internal readonly IQuestRewardReceiver Rewards;
        internal readonly Func<string, string, int> Stock;
        internal readonly Func<string, bool> HasResident, ResearchCompleted, HasFacility, HasDelivery, HasSite;
        internal string RequireFacility(QuestBinding binding) => QuestBindingChecks.RequiredOwner(HasFacility, binding.TargetKey, "대상 시설");
        internal string RequireDelivery(QuestBinding binding) => QuestBindingChecks.RequiredOwner(HasDelivery, binding.TargetKey, "납품 계약");
        internal string RequireSite(QuestBinding binding) => QuestBindingChecks.RequiredOwner(HasSite, binding.TargetKey, "답사 거점");
        internal string RequireIssuer(QuestBinding binding) => QuestBindingChecks.RequiredOwner(HasResident, binding.IssuerKey, "의뢰인");
        internal ContentRelations Relations;
        internal HashSet<QuestTargetSlotSO> RegisteredSlots;
        internal IReadOnlyDictionary<string, QuestDefinitionSO> RegisteredQuests;
        internal string RequireQuest(QuestDefinitionSO quest)
        {
            if (!quest) throw new ArgumentException("Missing prerequisite quest.");
            string key = quest.Id;
            if (RegisteredQuests == null || !RegisteredQuests.TryGetValue(key, out var registered) || registered != quest)
                throw new ArgumentException($"Unregistered prerequisite quest: {key} ({quest.name}).");
            return key;
        }
        internal readonly HashSet<QuestConditionSO> ActiveConditions = new();
        internal string RequireSlot(QuestTargetSlotSO slot, QuestTargetKind? kind)
        {
            if (RegisteredSlots == null || !RegisteredSlots.Contains(slot)) throw new ArgumentException("Unregistered quest target slot: " + slot.name);
            if (kind.HasValue && kind.Value != slot.Kind) throw new ArgumentException("Wrong target owner kind for slot: " + slot.Key);
            return slot.Key;
        }
        internal string RequireResidentTarget(QuestBinding binding) => QuestBindingChecks.RequiredOwner(HasResident, binding.TargetKey, "대상 주민");
        internal readonly Dictionary<RoomArrangementSO, RoomArrangementRequirements> Arrangements = new();
        internal RoomArrangementRequirements CompileRoom(RoomArrangementSO source)
        {
            if (Arrangements.TryGetValue(source, out var value)) return value;
            value = source.Compile(Relations ?? throw new InvalidOperationException("Missing room content relations."));
            Arrangements.Add(source, value); return value;
        }
        internal QuestCompilation(QuestSimulation simulation, IRoomArrangementQuery rooms, IQuestRewardReceiver rewards,
            Func<string, string, int> stock, Func<string, bool> resident, Func<string, bool> research,
            Func<string, bool> facility, Func<string, bool> delivery, Func<string, bool> site)
        { Simulation = simulation; Rooms = rooms; Rewards = rewards; Stock = stock; HasResident = resident; ResearchCompleted = research; HasFacility = facility; HasDelivery = delivery; HasSite = site; }
    }
    internal sealed class EventObjective : IQuestObjectiveRuntime
    {
        private readonly QuestFactSource source;
        private readonly QuestSimulation simulation;
        private readonly QuestBinding binding;
        private readonly string definition;
        private readonly bool targetOnly, issuerOnly;
        private long pending;
        private Exception error;
        internal EventObjective(QuestFactSource source, QuestSimulation simulation, QuestBinding binding, string definition, bool targetOnly, bool issuerOnly)
        { this.source = source; this.simulation = simulation; this.binding = binding; this.definition = definition; this.targetOnly = targetOnly; this.issuerOnly = issuerOnly; source.Register(this); }
        internal void Observe(QuestFact fact)
        {
            if (definition != null && definition != fact.Definition || targetOnly && binding.TargetKey != fact.Target || issuerOnly && binding.IssuerKey != fact.Actor) return;
            try { pending = checked(pending + fact.Units); }
            catch (Exception ex) { error = ex; }
            simulation.RequestEvaluation(binding.InstanceKey);
        }
        public double Read(double worldTime)
        { if (error != null) throw new InvalidOperationException("Quest event accumulation failed.", error); long value = pending; pending = 0; return value; }
        public void Dispose() => source.Remove(this);
    }
    internal sealed class EventObjectiveDefinition : IQuestObjectiveDefinition, IQuestBindingValidator, IQuestTargetUsage
    {
        private readonly QuestFactSource source;
        private readonly QuestSimulation simulation;
        private readonly string definition;
        private readonly bool targetOnly, issuerOnly;
        private readonly Func<QuestBinding, string> validation;
        internal EventObjectiveDefinition(QuestFactSource source, QuestSimulation simulation, string definition, bool targetOnly, bool issuerOnly, Func<QuestBinding, string> validation = null)
        { this.source = source; this.simulation = simulation; this.definition = definition; this.targetOnly = targetOnly; this.issuerOnly = issuerOnly; this.validation = validation; }
        public bool TryValidate(QuestBinding binding, out string reason) { reason = validation?.Invoke(binding); return reason == null; }
        public bool UsesTargetSlot(string key) => targetOnly && key == QuestBinding.DefaultTargetSlot;
        public IQuestObjectiveRuntime Bind(QuestBinding binding) => new EventObjective(source, simulation, binding, definition, targetOnly, issuerOnly);
    }
    internal sealed class ValueObjective : IQuestObjectiveDefinition, IQuestBindingValidator
    {
        private readonly Func<QuestBinding, double> query;
        private readonly Func<QuestBinding, string> validation;
        internal ValueObjective(Func<QuestBinding, double> query, Func<QuestBinding, string> validation = null) { this.query = query; this.validation = validation; }
        public bool TryValidate(QuestBinding binding, out string reason) { reason = validation?.Invoke(binding); return reason == null; }
        public IQuestObjectiveRuntime Bind(QuestBinding binding) => new Bound(query, binding);
        private sealed class Bound : IQuestObjectiveRuntime
        {
            private readonly Func<QuestBinding, double> query; private readonly QuestBinding binding;
            internal Bound(Func<QuestBinding, double> query, QuestBinding binding) { this.query = query; this.binding = binding; }
            public double Read(double time) => query(binding);
            public void Dispose() { }
        }
    }
    internal sealed class ValueCondition : IQuestConditionDefinition, IQuestBindingValidator, IQuestTargetUsage
    {
        private readonly Func<QuestBinding, bool> query;
        private readonly Func<QuestBinding, string> validation;
        private readonly bool usesTarget;
        internal ValueCondition(Func<QuestBinding, bool> query, Func<QuestBinding, string> validation = null, bool usesTarget = true) { this.query = query; this.validation = validation; this.usesTarget = usesTarget; }
        public bool UsesTargetSlot(string key) => usesTarget && key == QuestBinding.DefaultTargetSlot;
        public bool TryValidate(QuestBinding binding, out string reason) { reason = validation?.Invoke(binding); return reason == null; }
        public IQuestConditionRuntime Bind(QuestBinding binding) => new Bound(query, binding);
        private sealed class Bound : IQuestConditionRuntime
        {
            private readonly Func<QuestBinding, bool> query; private readonly QuestBinding binding;
            internal Bound(Func<QuestBinding, bool> query, QuestBinding binding) { this.query = query; this.binding = binding; }
            public bool Evaluate() => query(binding);
            public void Dispose() { }
        }
    }
    internal delegate bool GrantReward(QuestBinding binding, out string reason);
    internal sealed class OwnerReward : IQuestRewardDefinition, IQuestBindingValidator, IQuestTargetUsage
    {
        private readonly GrantReward grant;
        private readonly Func<QuestBinding, string> validation;
        private readonly bool usesTarget;
        internal OwnerReward(GrantReward grant, Func<QuestBinding, string> validation = null, bool usesTarget = true) { this.grant = grant; this.validation = validation; this.usesTarget = usesTarget; }
        public bool UsesTargetSlot(string key) => usesTarget && key == QuestBinding.DefaultTargetSlot;
        public bool TryValidate(QuestBinding binding, out string reason) { reason = validation?.Invoke(binding); return reason == null; }
        public IQuestRewardRuntime Bind(QuestBinding binding) => new Bound(grant, binding);
        private sealed class Bound : IQuestRewardRuntime
        {
            private readonly GrantReward grant; private readonly QuestBinding binding;
            internal Bound(GrantReward grant, QuestBinding binding) { this.grant = grant; this.binding = binding; }
            public bool TryGrant(out string reason) => grant(binding, out reason);
            public void Dispose() { }
        }
    }

    // Composition owns this handle. Domain owners never refer to the quest engine.
    public sealed class QuestCampaign : IDisposable
    {
        private readonly QuestSimulation simulation = QuestSimulation.Create();
        private readonly QuestCompilation compilation;
        private readonly Dictionary<string, QuestDefinition> definitions = new(StringComparer.Ordinal);
        private QuestCatalogSO catalog;
        private long observedRevision;
        private int observedQuestRevision;
        private bool revisionsObserved;
        private double clock;
        private readonly Func<long> readRevision;
        public IQuestCommands Commands { get; }
        public string LastObserverError => simulation.LastObserverError;
        public event Action<QuestTransition> Transitioned { add => simulation.Transitioned += value; remove => simulation.Transitioned -= value; }
        public IQuestQuery Query => simulation.Query;
        public QuestCampaign(IRoomArrangementQuery rooms, IQuestRewardReceiver rewards, Func<string, string, int> stock,
            Func<string, bool> resident, Func<string, bool> research, Func<long> readRevision,
            Func<string, bool> facilityExists = null, Func<string, bool> deliveryExists = null, Func<string, bool> siteExists = null)
        {
            compilation = new QuestCompilation(simulation, rooms, rewards, stock, resident, research, facilityExists, deliveryExists, siteExists);
            Commands = new CampaignCommands(this);
            this.readRevision = readRevision ?? throw new ArgumentNullException(nameof(readRevision));
        }
        public void Configure(QuestCatalogSO content, ContentRelations relations = null)
        {
            if (catalog != null || definitions.Count != 0) throw new InvalidOperationException("Quest content already configured.");
            if (!content) return;
            var sources = content.Definitions;
            var registered = new Dictionary<string, QuestDefinitionSO>(sources.Count, StringComparer.Ordinal);
            foreach (var source in sources)
            {
                if (!source) throw new ArgumentException("Missing quest in catalog " + content.name);
                if (!registered.TryAdd(source.Id, source)) throw new ArgumentException("Duplicate quest: " + source.Id);
            }
            compilation.RegisteredQuests = registered;
            compilation.Relations = relations;
            try
            {
                foreach (var source in sources)
                {
                    var definition = source.Compile(compilation);
                    definitions.Add(definition.Key, definition);
                }
                catalog = content;
            }
            catch
            {
                definitions.Clear();
                compilation.Arrangements.Clear();
                throw;
            }
            finally
            {
                compilation.RegisteredQuests = null;
                compilation.Relations = null;
            }
        }
        public IReadOnlyList<QuestDefinitionSO> Definitions => catalog ? catalog.Definitions : Array.Empty<QuestDefinitionSO>();
        public bool TryOffer(string definition, string instance, string issuer, string target, out string reason)
        {
            if (definition == null || !definitions.TryGetValue(definition, out var found)) { reason = "등록되지 않은 의뢰입니다."; return false; }
            if (string.IsNullOrWhiteSpace(instance)) { reason = "의뢰 인스턴스 키가 필요합니다."; return false; }
            var targets = new List<QuestTargetBinding>();
            foreach (var slot in found.TargetSlots) if (slot != QuestBinding.DefaultTargetSlot) targets.Add(new QuestTargetBinding(slot, target));
            return TryOffer(definition, new QuestBinding(instance, issuer, target, targets), out reason);
        }
        public bool TryOffer(string definition, QuestBinding binding, out string reason)
        {
            if (definition == null || binding == null || !definitions.TryGetValue(definition, out var found)) { reason = "등록되지 않은 의뢰입니다."; return false; }
            return ValidateBinding(found, binding, out reason) && simulation.TryOffer(found, binding, out reason);
        }
        private static bool ValidateBinding(QuestDefinition definition, QuestBinding binding, out string reason, string currentStage = null, string changedSlot = null)
        {
            foreach (var condition in new[] { definition.OfferCondition, definition.AcceptCondition, definition.FailureCondition })
                if ((changedSlot == null || condition != null && QuestTargetUsage.Uses(condition, changedSlot)) && !QuestBindingChecks.Validate(condition, binding, out reason)) return false;
            bool current = currentStage == null;
            foreach (var stage in definition.Stages)
            {
                current |= stage.Key == currentStage;
                if (!current) continue;
                foreach (var objective in stage.Objectives)
                    if ((changedSlot == null || QuestTargetUsage.Uses(objective.Implementation, changedSlot)) && !QuestBindingChecks.Validate(objective.Implementation, binding, out reason)) { reason = objective.Label + ": " + reason; return false; }
            }
            foreach (var reward in definition.Rewards)
                if ((changedSlot == null || QuestTargetUsage.Uses(reward.Implementation, changedSlot)) && !QuestBindingChecks.Validate(reward.Implementation, binding, out reason)) { reason = reward.Label + ": " + reason; return false; }
            reason = null; return true;
        }
        private sealed class CampaignCommands : IQuestCommands
        {
            private readonly QuestCampaign campaign;
            internal CampaignCommands(QuestCampaign campaign) { this.campaign = campaign; }
            private bool Validate(string key, string slot, string target, bool changeTarget, out string reason)
            {
                if (!campaign.Query.TryRead(key, out var view) || !campaign.definitions.TryGetValue(view.DefinitionKey, out var definition)) { reason = "등록되지 않은 의뢰입니다."; return false; }
                try
                {
                    var binding = new QuestBinding(key, view.IssuerKey, "", view.Targets);
                    if (changeTarget) binding = binding.WithTarget(slot, target);
                    return ValidateBinding(definition, binding, out reason, view.StageKey, changeTarget ? slot : null);
                }
                catch (ArgumentException exception) { reason = exception.Message; return false; }
            }
            public bool TryAccept(string key, out string reason) => Validate(key, null, null, false, out reason) && campaign.simulation.Commands.TryAccept(key, out reason);
            public bool TryAbandon(string key, out string reason) => campaign.simulation.Commands.TryAbandon(key, out reason);
            public bool TryClaimRewards(string key, out string reason) => campaign.simulation.Commands.TryClaimRewards(key, out reason);
            public bool TryRebindTarget(string key, string target, out string reason) => TryRebindTarget(key, QuestBinding.DefaultTargetSlot, target, out reason);
            public bool TryRebindTarget(string key, string slot, string target, out string reason) => Validate(key, slot, target, true, out reason) && campaign.simulation.Commands.TryRebindTarget(key, slot, target, out reason);
        }
        public void RecordProduction(QuestFact fact) => compilation.Production.Publish(fact);
        public void RecordConstruction(QuestFact fact) => compilation.Construction.Publish(fact);
        public void RecordDelivery(QuestFact fact) => compilation.Delivery.Publish(fact);
        public void RecordExploration(QuestFact fact) => compilation.Exploration.Publish(fact);
        public void RecordDefenseHit(QuestFact fact) => compilation.DefenseHit.Publish(fact);
        public void RecordActivityObservation(QuestFact fact) => compilation.ActivityObservation.Publish(fact);
        public void Advance(double elapsed)
        {
            if (!double.IsFinite(elapsed) || elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
            double next = clock + elapsed;
            if (!double.IsFinite(next)) throw new ArgumentOutOfRangeException(nameof(elapsed));
            clock = next;
            RefreshDependencies();
            simulation.Advance(clock);
        }
        private void RefreshDependencies()
        {
            long revision = readRevision();
            int questRevision = simulation.Query.Revision;
            if (!revisionsObserved || revision != observedRevision || questRevision != observedQuestRevision)
            {
                revisionsObserved = true; observedRevision = revision; observedQuestRevision = questRevision;
                simulation.RequestAllEvaluations();
            }
        }
        public void CopyDefinitionsTo(QuestCampaign other)
        {
            foreach (var row in compilation.Arrangements) other.compilation.Arrangements.Add(row.Key, row.Value);
            other.Configure(catalog);
        }
        public QuestCheckpoint Capture() { RefreshDependencies(); return simulation.Capture(); }
        public void Restore(QuestCheckpoint data)
        {
            if (!simulation.TryRestore(data, key => definitions.TryGetValue(key, out var found) ? found : null, out var reason))
                throw new ArgumentException(reason);
            clock = data.WorldTime;
            revisionsObserved = false;
        }
        public void Dispose() => simulation.Dispose();
    }
}
