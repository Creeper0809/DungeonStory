using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Objectives/Completed meal observation")]
    public sealed class MealObservationObjectiveSO : QuestObjectiveSO
    {
        [SerializeField] private Customs.HumanObservationSO observation;
        [SerializeField] private bool targetOnly = true, issuerOnly;
        internal override QuestTargetKind? TargetKind => targetOnly ? QuestTargetKind.Facility : null;
        internal override QuestObjectiveMode Mode => QuestObjectiveMode.AccumulatedEvent;
        internal override IQuestObjectiveDefinition Bind(QuestCompilation context) => new EventObjectiveDefinition(
            context.ActivityObservation, context.Simulation, observation ? observation.Id : null, targetOnly, issuerOnly,
            targetOnly ? context.RequireFacility : null);
    }
}
