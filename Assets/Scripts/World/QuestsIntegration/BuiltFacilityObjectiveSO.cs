using System;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Objectives/Build facility")]
    public sealed class BuiltFacilityObjectiveSO : QuestObjectiveSO
    {
        [SerializeField] private FacilityBlueprintSO facility;
        internal override QuestObjectiveMode Mode => QuestObjectiveMode.AccumulatedEvent;
        internal override IQuestObjectiveDefinition Bind(QuestCompilation context) => new EventObjectiveDefinition(context.Construction,
            context.Simulation, facility ? facility.Id : throw new ArgumentException("Missing facility."), false, false);
    }
}
