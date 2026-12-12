using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Objectives/Actual hits by bound defense facility")]
    public sealed class DefenseHitObjectiveSO : QuestObjectiveSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.Facility;
        internal override QuestObjectiveMode Mode => QuestObjectiveMode.AccumulatedEvent;
        internal override IQuestObjectiveDefinition Bind(QuestCompilation context) => new EventObjectiveDefinition(
            context.DefenseHit, context.Simulation, null, true, false, context.RequireFacility);
    }
}
