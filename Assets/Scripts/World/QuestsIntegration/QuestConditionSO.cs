using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    public abstract class QuestConditionSO : ScriptableObject
    {
        [SerializeField] private QuestTargetSlotSO targetSlot;
        internal QuestTargetSlotSO TargetSlot => targetSlot;
        internal virtual QuestTargetKind? TargetKind => null;
        internal IQuestConditionDefinition Compile(QuestCompilation context)
        {
            if (!context.ActiveConditions.Add(this)) throw new System.ArgumentException("Cyclic quest condition group: " + name);
            try { var inner = CompileCore(context); return targetSlot ? QuestTargetScopes.Condition(inner, context.RequireSlot(targetSlot, TargetKind)) : inner; }
            finally { context.ActiveConditions.Remove(this); }
        }
        internal abstract IQuestConditionDefinition CompileCore(QuestCompilation context);
    }
}
