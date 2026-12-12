using System;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Rewards/Items")]
    public sealed class QuestItemRewardSO : QuestRewardSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.Facility;
        [SerializeField] private WorldItemSO item;
        [SerializeField, Min(1)] private int units = 1;
        internal override IQuestRewardDefinition Bind(QuestCompilation context)
        {
            if (!item || units <= 0) throw new ArgumentException("Invalid item reward.");
            string key = item.Id; int count = units;
            return new OwnerReward((QuestBinding binding, out string reason) => context.Rewards.TryReceiveItems(binding.TargetKey, key, count, out reason), context.RequireFacility);
        }
    }
}
