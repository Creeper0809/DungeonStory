using System.Collections.Generic;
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
        internal IEnumerable<QuestRewardDefinition> Compile(QuestCompilation context)
        {
            // The quest ledger checkpoints each owner command separately, including partial claims.
            foreach (var (suffix, inner) in Bind(context))
                yield return new QuestRewardDefinition(key + suffix, label,
                    targetSlot ? QuestTargetScopes.Reward(inner, context.RequireSlot(targetSlot, TargetKind)) : inner);
        }
        internal string Key => key;
        internal abstract IEnumerable<(string suffix, IQuestRewardDefinition reward)> Bind(QuestCompilation context);
    }
}
