namespace DungeonStory.World.Quests.Integration
{
    internal interface IScopedTargetUsage
    {
        bool UsesInheritedTarget { get; }
        bool UsesExplicitTarget(string key);
    }
    internal static class QuestTargetScopes
    {
        internal static bool Inherited(object definition) => definition is IScopedTargetUsage scoped ? scoped.UsesInheritedTarget : QuestTargetUsage.Uses(definition, QuestBinding.DefaultTargetSlot);
        internal static bool Explicit(object definition, string key) => definition is IScopedTargetUsage scoped ? scoped.UsesExplicitTarget(key) : key != QuestBinding.DefaultTargetSlot && QuestTargetUsage.Uses(definition, key);
        internal static IQuestObjectiveDefinition Objective(IQuestObjectiveDefinition inner, string slot) => new ObjectiveScope(inner, slot);
        internal static IQuestConditionDefinition Condition(IQuestConditionDefinition inner, string slot) => new ConditionScope(inner, slot);
        internal static IQuestRewardDefinition Reward(IQuestRewardDefinition inner, string slot) => new RewardScope(inner, slot);
        private abstract class Scope : IQuestBindingValidator, IQuestTargetUsage, IScopedTargetUsage
        {
            protected readonly object Inner;
            protected readonly string Slot;
            protected Scope(object inner, string slot) { Inner = inner; Slot = slot; }
            public bool TryValidate(QuestBinding binding, out string reason) => QuestBindingChecks.Validate(Inner, binding.ScopeTarget(Slot), out reason);
            public bool UsesInheritedTarget => false;
            public bool UsesExplicitTarget(string key) => Inherited(Inner) && key == Slot || Explicit(Inner, key);
            public bool UsesTargetSlot(string key) => UsesExplicitTarget(key);
        }
        private sealed class ObjectiveScope : Scope, IQuestObjectiveDefinition
        {
            internal ObjectiveScope(IQuestObjectiveDefinition inner, string slot) : base(inner, slot) { }
            public IQuestObjectiveRuntime Bind(QuestBinding binding) => ((IQuestObjectiveDefinition)Inner).Bind(binding.ScopeTarget(Slot));
        }
        private sealed class ConditionScope : Scope, IQuestConditionDefinition
        {
            internal ConditionScope(IQuestConditionDefinition inner, string slot) : base(inner, slot) { }
            public IQuestConditionRuntime Bind(QuestBinding binding) => ((IQuestConditionDefinition)Inner).Bind(binding.ScopeTarget(Slot));
        }
        private sealed class RewardScope : Scope, IQuestRewardDefinition
        {
            internal RewardScope(IQuestRewardDefinition inner, string slot) : base(inner, slot) { }
            public IQuestRewardRuntime Bind(QuestBinding binding) => ((IQuestRewardDefinition)Inner).Bind(binding.ScopeTarget(Slot));
        }
    }
}
