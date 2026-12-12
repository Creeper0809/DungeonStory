using System;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Objectives/Hold condition for game seconds")]
    public sealed class HoldConditionObjectiveSO : QuestObjectiveSO
    {
        [SerializeField] private QuestConditionSO condition;
        internal override QuestObjectiveMode Mode => QuestObjectiveMode.CurrentState;
        internal override IQuestObjectiveDefinition Bind(QuestCompilation context)
        {
            if (!condition) throw new ArgumentException("Missing condition to maintain.");
            return new HoldDefinition(condition.Compile(context), context.Simulation, Required);
        }
        private sealed class HoldDefinition : IQuestObjectiveDefinition, IQuestBindingValidator, IQuestTargetUsage, IScopedTargetUsage
        {
            private readonly IQuestConditionDefinition condition;
            private readonly QuestSimulation simulation;
            private readonly double duration;
            internal HoldDefinition(IQuestConditionDefinition condition, QuestSimulation simulation, double duration)
            { this.condition = condition; this.simulation = simulation; this.duration = duration; }
            public bool UsesInheritedTarget => QuestTargetScopes.Inherited(condition);
            public bool UsesExplicitTarget(string key) => QuestTargetScopes.Explicit(condition, key);
            public bool UsesTargetSlot(string key) => UsesExplicitTarget(key) || key == QuestBinding.DefaultTargetSlot && UsesInheritedTarget;
            public bool TryValidate(QuestBinding binding, out string reason) => QuestBindingChecks.Validate(condition, binding, out reason);
            public IQuestObjectiveRuntime Bind(QuestBinding binding) => new Hold(condition.Bind(binding), simulation, binding.InstanceKey, duration);
        }
        private sealed class Hold : IQuestRestorableObjectiveRuntime
        {
            private readonly IQuestConditionRuntime condition;
            private readonly QuestSimulation simulation;
            private readonly string instance;
            private readonly double duration;
            private double elapsed, previous;
            private bool holding;
            internal Hold(IQuestConditionRuntime condition, QuestSimulation simulation, string instance, double duration)
            { this.condition = condition ?? throw new ArgumentException("Missing hold condition runtime."); this.simulation = simulation; this.instance = instance; this.duration = duration; }
            public double Read(double worldTime)
            {
                bool satisfied = condition.Evaluate();
                if (!satisfied) { elapsed = 0; holding = false; previous = worldTime; return 0; }
                if (holding) elapsed = Math.Min(duration, elapsed + Math.Max(0, worldTime - previous));
                holding = true; previous = worldTime;
                if (elapsed < duration) simulation.ScheduleEvaluation(instance, worldTime + duration - elapsed);
                return elapsed;
            }
            public void RestoreProgress(double progress, double worldTime)
            { elapsed = progress; previous = worldTime; holding = true; }
            public void Dispose() => condition.Dispose();
        }
    }
}
