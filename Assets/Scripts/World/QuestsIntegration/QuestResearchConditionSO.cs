using System;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Conditions/Research completed")]
    public sealed class QuestResearchConditionSO : QuestConditionSO
    {
        [SerializeField] private ResearchProjectSO project;
        internal override IQuestConditionDefinition CompileCore(QuestCompilation context)
        {
            if (!project) throw new ArgumentException("Missing prerequisite research.");
            string key = project.Id;
            return new ValueCondition(_ => context.ResearchCompleted(key), usesTarget: false);
        }
    }
}
