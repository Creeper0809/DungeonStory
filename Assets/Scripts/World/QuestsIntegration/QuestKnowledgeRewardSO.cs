using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Rewards/Knowledge permission")]
    public sealed class QuestKnowledgeRewardSO : QuestRewardSO
    {
        [SerializeField] private ResearchProjectSO research;
        internal override IEnumerable<(string suffix, IQuestRewardDefinition reward)> Bind(QuestCompilation context)
        {
            if (!research) throw new ArgumentException("Missing knowledge reward.");
            string key = research.Id;
            yield return ("", new OwnerReward((QuestBinding binding, out string reason) => context.Rewards.TryGrantKnowledge("quest/" + binding.InstanceKey + "/" + key, key, out reason), usesTarget: false));
        }
    }
}
