using System;
using System.Collections.Generic;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Conditions/Logical group")]
    public sealed class QuestConditionsSO : QuestConditionSO
    {
        private enum Operation { All, Any, Not }
        [SerializeField] private Operation operation;
        [SerializeField] private QuestConditionSO[] children = Array.Empty<QuestConditionSO>();
        internal override IQuestConditionDefinition CompileCore(QuestCompilation context)
        {
            if (children == null || children.Length == 0 || !Enum.IsDefined(typeof(Operation), operation) || operation == Operation.Not && children.Length != 1) throw new ArgumentException("Invalid condition group.");
            return new Group(Array.ConvertAll(children, child => child ? child.Compile(context) : throw new ArgumentException("Missing condition.")), operation);
        }
        private sealed class Group : IQuestConditionDefinition, IQuestBindingValidator, IQuestTargetUsage, IScopedTargetUsage
        {
            private readonly IQuestConditionDefinition[] children; private readonly Operation operation;
            internal Group(IQuestConditionDefinition[] children, Operation operation) { this.children = children; this.operation = operation; }
            public bool UsesInheritedTarget { get { foreach (var child in children) if (QuestTargetScopes.Inherited(child)) return true; return false; } }
            public bool UsesExplicitTarget(string key) { foreach (var child in children) if (QuestTargetScopes.Explicit(child, key)) return true; return false; }
            public bool UsesTargetSlot(string key) => UsesExplicitTarget(key) || key == QuestBinding.DefaultTargetSlot && UsesInheritedTarget;
            public bool TryValidate(QuestBinding binding, out string reason)
            {
                foreach (var child in children) if (!QuestBindingChecks.Validate(child, binding, out reason)) return false;
                reason = null; return true;
            }
            public IQuestConditionRuntime Bind(QuestBinding binding) => new Bound(Array.ConvertAll(children, child => child.Bind(binding)), operation);
        }
        private sealed class Bound : IQuestConditionRuntime
        {
            private readonly IQuestConditionRuntime[] children; private readonly Operation operation;
            internal Bound(IQuestConditionRuntime[] children, Operation operation) { this.children = children; this.operation = operation; }
            public bool Evaluate()
            {
                if (operation == Operation.Not) return !children[0].Evaluate();
                foreach (var child in children) if (child.Evaluate() == (operation == Operation.Any)) return operation == Operation.Any;
                return operation == Operation.All;
            }
            public void Dispose() { foreach (var child in children) child.Dispose(); }
        }
    }
}
