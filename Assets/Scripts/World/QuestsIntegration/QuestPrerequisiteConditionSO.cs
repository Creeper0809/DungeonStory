using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Conditions/Quest completed")]
    public sealed class QuestPrerequisiteConditionSO : QuestConditionSO
    {
        [SerializeField] private QuestDefinitionSO prerequisite;
        internal override IQuestConditionDefinition CompileCore(QuestCompilation context)
        {
            string key = context.RequireQuest(prerequisite);
            return new ValueCondition(_ => context.Simulation.Query.HasCompletedDefinition(key), usesTarget: false);
        }
    }
}
