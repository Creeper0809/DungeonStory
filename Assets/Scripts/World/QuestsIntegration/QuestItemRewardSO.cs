using System;
using System.Collections.Generic;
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
        internal override IEnumerable<(string suffix, IQuestRewardDefinition reward)> Bind(QuestCompilation context)
        {
            if (!item || units <= 0) throw new ArgumentException("Invalid item reward.");
            string key = item.Id; int count = units;
            yield return ("", new OwnerReward((QuestBinding binding, out string reason) => context.Rewards.TryReceiveItems(binding.TargetKey, key, count, out reason), context.RequireFacility));
        }
    }
}
