using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    public abstract class QuestRewardSO : ScriptableObject
    {
        [SerializeField] private string key;
        [SerializeField] private string label;
        [SerializeField] private QuestTargetSlotSO targetSlot;
        internal QuestTargetSlotSO TargetSlot => targetSlot;
        internal virtual QuestTargetKind? TargetKind => null;
        internal QuestRewardDefinition Compile(QuestCompilation context)
        {
            var inner = Bind(context);
            return new(key, label, targetSlot ? QuestTargetScopes.Reward(inner, context.RequireSlot(targetSlot, TargetKind)) : inner);
        }
        internal abstract IQuestRewardDefinition Bind(QuestCompilation context);
    }
}
