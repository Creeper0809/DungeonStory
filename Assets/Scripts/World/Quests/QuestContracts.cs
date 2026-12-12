using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DungeonStory.World.Quests
{
    public enum QuestStatus { Offered, Active, Claimable, Completed, Abandoned, Failed, Faulted }
    public enum QuestObjectiveMode { AccumulatedEvent, CurrentState }
    public enum QuestStagePolicy { All, Any }
    public enum QuestRewardStatus { Pending, Paid, Ambiguous }

    public enum QuestTransitionKind { Accepted, Failed, Abandoned, Completed, RewardPaid }
    public readonly struct QuestTransition
    {
        public QuestTransitionKind Kind { get; }
        public QuestBinding Binding { get; }
        public string DefinitionKey { get; }
        public string Title { get; }
        public string RewardKey { get; }
        internal QuestTransition(QuestTransitionKind kind, QuestInstance instance, string rewardKey = "")
        { Kind = kind; Binding = instance.Binding; DefinitionKey = instance.Definition.Key; Title = instance.Definition.Title; RewardKey = rewardKey; }
    }

    public readonly struct QuestTargetBinding
    {
        public string SlotKey { get; }
        public string InstanceKey { get; }
        public QuestTargetBinding(string slotKey, string instanceKey)
        { SlotKey = QuestGuards.Key(slotKey); InstanceKey = instanceKey ?? ""; }
    }
    public sealed class QuestBinding
    {
        public const string DefaultTargetSlot = "target";
        private readonly Dictionary<string, string> targets;
        public string InstanceKey { get; }
        public string IssuerKey { get; }
        public string TargetKey { get; }
        public IReadOnlyList<QuestTargetBinding> Targets { get; }
        public QuestBinding(string instanceKey, string issuerKey = "", string targetKey = "", IEnumerable<QuestTargetBinding> bindings = null)
        {
            InstanceKey = QuestGuards.Key(instanceKey); IssuerKey = issuerKey ?? "";
            targets = new Dictionary<string, string>(StringComparer.Ordinal);
            if (bindings != null)
                foreach (var binding in bindings)
                {
                    QuestGuards.Key(binding.SlotKey);
                    if (targets.ContainsKey(binding.SlotKey)) throw new ArgumentException("Duplicate quest target slot: " + binding.SlotKey);
                    targets.Add(binding.SlotKey, binding.InstanceKey ?? "");
                }
            if (!targets.ContainsKey(DefaultTargetSlot)) targets.Add(DefaultTargetSlot, targetKey ?? "");
            else if (!string.IsNullOrEmpty(targetKey) && targets[DefaultTargetSlot] != targetKey) throw new ArgumentException("Conflicting default target binding.");
            TargetKey = targets[DefaultTargetSlot];
            var values = new List<QuestTargetBinding>();
            foreach (var pair in targets) values.Add(new QuestTargetBinding(pair.Key, pair.Value));
            Targets = values.AsReadOnly();
        }
        private QuestBinding(QuestBinding root, string target)
        { InstanceKey = root.InstanceKey; IssuerKey = root.IssuerKey; targets = root.targets; Targets = root.Targets; TargetKey = target; }
        public string ResolveTarget(string slotKey) => targets.TryGetValue(QuestGuards.Key(slotKey), out var value) ? value : throw new ArgumentException("Missing target slot: " + slotKey);
        public QuestBinding ScopeTarget(string slotKey) => new QuestBinding(this, ResolveTarget(slotKey));
        public QuestBinding WithTarget(string slotKey, string instanceKey)
        {
            QuestGuards.Key(slotKey);
            var values = new List<QuestTargetBinding>();
            foreach (var pair in targets) if (pair.Key != slotKey) values.Add(new QuestTargetBinding(pair.Key, pair.Value));
            values.Add(new QuestTargetBinding(slotKey, instanceKey));
            return new QuestBinding(InstanceKey, IssuerKey, "", values);
        }
    }
    public interface IQuestTargetUsage { bool UsesTargetSlot(string slotKey); }
    public static class QuestTargetUsage
    {
        public static bool Uses(object definition, string slotKey) => definition is IQuestTargetUsage usage ? usage.UsesTargetSlot(slotKey) : slotKey == QuestBinding.DefaultTargetSlot;
    }

    // Implementations are immutable factories. Every binding creates world/quest-local runtime state.
    public interface IQuestConditionDefinition { IQuestConditionRuntime Bind(QuestBinding binding); }
    public interface IQuestConditionRuntime : IDisposable { bool Evaluate(); }
    public interface IQuestObjectiveDefinition { IQuestObjectiveRuntime Bind(QuestBinding binding); }
    public interface IQuestObjectiveRuntime : IDisposable
    {
        // Event objectives drain only committed events since binding; state objectives return current quantity.
        double Read(double worldTime);
    }
    public interface IQuestRestorableObjectiveRuntime : IQuestObjectiveRuntime
    {
        void RestoreProgress(double progress, double worldTime);
    }
    public interface IQuestRewardDefinition { IQuestRewardRuntime Bind(QuestBinding binding); }
    public interface IQuestRewardRuntime : IDisposable
    {
        // False guarantees no effect; true means one atomic owner command committed. Exceptions are ambiguous.
        bool TryGrant(out string reason);
    }

    public sealed class QuestObjectiveDefinition
    {
        public string Key { get; }
        public string Label { get; }
        public QuestObjectiveMode Mode { get; }
        public double Required { get; }
        public IQuestObjectiveDefinition Implementation { get; }
        public QuestObjectiveDefinition(string key, string label, QuestObjectiveMode mode, double required, IQuestObjectiveDefinition implementation)
        {
            Key = QuestGuards.Key(key); Label = label ?? "";
            if (!Enum.IsDefined(typeof(QuestObjectiveMode), mode) || !QuestGuards.Finite(required) || required <= 0) throw new ArgumentException("Invalid objective.");
            Mode = mode; Required = required; Implementation = implementation ?? throw new ArgumentNullException(nameof(implementation));
        }
    }
    public sealed class QuestStageDefinition
    {
        public string Key { get; }
        public QuestStagePolicy Policy { get; }
        public IReadOnlyList<QuestObjectiveDefinition> Objectives { get; }
        public QuestStageDefinition(string key, QuestStagePolicy policy, IEnumerable<QuestObjectiveDefinition> objectives)
        {
            Key = QuestGuards.Key(key);
            if (!Enum.IsDefined(typeof(QuestStagePolicy), policy)) throw new ArgumentException("Invalid stage policy.");
            Policy = policy; Objectives = QuestGuards.Copy(objectives);
            if (Objectives.Count == 0) throw new ArgumentException("A stage needs objectives.");
            QuestGuards.Unique(Objectives, x => x.Key);
        }
    }
    public sealed class QuestRewardDefinition
    {
        public string Key { get; }
        public string Label { get; }
        public IQuestRewardDefinition Implementation { get; }
        public QuestRewardDefinition(string key, string label, IQuestRewardDefinition implementation)
        { Key = QuestGuards.Key(key); Label = label ?? ""; Implementation = implementation ?? throw new ArgumentNullException(nameof(implementation)); }
    }
    public sealed class QuestDefinition
    {
        public string Key { get; }
        public string Title { get; }
        public bool Repeatable { get; }
        public double Duration { get; }
        public IReadOnlyList<QuestStageDefinition> Stages { get; }
        public IReadOnlyList<QuestRewardDefinition> Rewards { get; }
        public IQuestConditionDefinition OfferCondition { get; }
        public IQuestConditionDefinition AcceptCondition { get; }
        public IQuestConditionDefinition FailureCondition { get; }
        public IReadOnlyList<string> TargetSlots { get; }
        public QuestDefinition(string key, string title, IEnumerable<QuestStageDefinition> stages,
            IEnumerable<QuestRewardDefinition> rewards = null, bool repeatable = false, double duration = 0,
            IQuestConditionDefinition offerCondition = null, IQuestConditionDefinition acceptCondition = null,
            IQuestConditionDefinition failureCondition = null, IEnumerable<string> targetSlots = null)
        {
            Key = QuestGuards.Key(key); Title = title ?? ""; Stages = QuestGuards.Copy(stages); Rewards = QuestGuards.Copy(rewards);
            if (Stages.Count == 0 || !QuestGuards.Finite(duration) || duration < 0) throw new ArgumentException("Invalid quest definition.");
            QuestGuards.Unique(Stages, x => x.Key); QuestGuards.Unique(Rewards, x => x.Key);
            TargetSlots = QuestGuards.Copy(targetSlots); QuestGuards.Unique(TargetSlots, key => QuestGuards.Key(key));
            Repeatable = repeatable; Duration = duration; OfferCondition = offerCondition; AcceptCondition = acceptCondition; FailureCondition = failureCondition;
        }
    }
    public interface IQuestCommands
    {
        bool TryAccept(string instanceKey, out string reason);
        bool TryAbandon(string instanceKey, out string reason);
        bool TryRebindTarget(string instanceKey, string targetKey, out string reason);
        bool TryRebindTarget(string instanceKey, string slotKey, string targetKey, out string reason);
        bool TryClaimRewards(string instanceKey, out string reason);
    }
    public interface IQuestQuery
    {
        int Revision { get; }
        bool HasCompletedDefinition(string definitionKey);
        IReadOnlyList<QuestView> ReadAll();
        bool TryRead(string instanceKey, out QuestView quest);
    }
    public sealed class QuestObjectiveView
    {
        public string Key { get; }
        public string Label { get; }
        public double Progress { get; }
        public double Required { get; }
        internal QuestObjectiveView(QuestObjectiveDefinition definition, double progress)
        { Key = definition.Key; Label = definition.Label; Required = definition.Required; Progress = progress; }
    }
    public sealed class QuestRewardView
    {
        public string Key { get; }
        public string Label { get; }
        public QuestRewardStatus Status { get; }
        public string Reason { get; }
        internal QuestRewardView(QuestRewardDefinition definition, QuestRewardStatus status, string reason)
        { Key = definition.Key; Label = definition.Label; Status = status; Reason = reason; }
    }
    public sealed class QuestView
    {
        public string InstanceKey { get; }
        public string DefinitionKey { get; }
        public string Title { get; }
        public string IssuerKey { get; }
        public string TargetKey { get; }
        public IReadOnlyList<QuestTargetBinding> Targets { get; }
        public QuestStatus Status { get; }
        public string StageKey { get; }
        public double Deadline { get; }
        public string Diagnostic { get; }
        public IReadOnlyList<QuestObjectiveView> Objectives { get; }
        public IReadOnlyList<QuestRewardView> Rewards { get; }
        internal QuestView(QuestInstance instance)
        {
            InstanceKey = instance.Binding.InstanceKey; DefinitionKey = instance.Definition.Key; Title = instance.Definition.Title;
            IssuerKey = instance.Binding.IssuerKey; TargetKey = instance.Binding.TargetKey; Targets = instance.Binding.Targets; Status = instance.Status;
            StageKey = instance.Definition.Stages[instance.Stage].Key; Deadline = instance.Deadline; Diagnostic = instance.Diagnostic;
            var objectives = new List<QuestObjectiveView>();
            for (int i = 0; i < instance.Progress.Length; i++) objectives.Add(new QuestObjectiveView(instance.Definition.Stages[instance.Stage].Objectives[i], instance.Progress[i]));
            Objectives = objectives.AsReadOnly();
            var rewards = new List<QuestRewardView>();
            for (int i = 0; i < instance.Rewards.Length; i++) rewards.Add(new QuestRewardView(instance.Definition.Rewards[i], instance.Rewards[i], instance.RewardReasons[i]));
            Rewards = rewards.AsReadOnly();
        }
    }
    internal static class QuestGuards
    {
        internal static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        internal static string Key(string key) => !string.IsNullOrWhiteSpace(key) ? key : throw new ArgumentException("Stable key is required.");
        internal static ReadOnlyCollection<T> Copy<T>(IEnumerable<T> values) where T : class
        {
            var list = values == null ? new List<T>() : new List<T>(values);
            if (list.Exists(x => x == null)) throw new ArgumentException("Null entry.");
            return list.AsReadOnly();
        }
        internal static void Unique<T>(IEnumerable<T> values, Func<T,string> key)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in values) if (!keys.Add(key(value))) throw new ArgumentException("Duplicate stable key.");
        }
    }
}
