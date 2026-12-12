using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    public abstract class QuestObjectiveSO : ScriptableObject
    {
        [SerializeField] private string key;
        [SerializeField] private string label;
        [SerializeField, Min(.001f)] private double required = 1;
        [SerializeField] private QuestTargetSlotSO targetSlot;
        internal QuestTargetSlotSO TargetSlot => targetSlot;
        internal virtual QuestTargetKind? TargetKind => null;
        internal double Required => required;
        internal QuestObjectiveDefinition Compile(QuestCompilation context)
        {
            var inner = Bind(context);
            return new(key, label, Mode, required, targetSlot ? QuestTargetScopes.Objective(inner, context.RequireSlot(targetSlot, TargetKind)) : inner);
        }
        internal abstract QuestObjectiveMode Mode { get; }
        internal abstract IQuestObjectiveDefinition Bind(QuestCompilation context);
    }
}
