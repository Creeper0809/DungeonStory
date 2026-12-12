using System;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Objectives/Produce item")]
    public sealed class ProducedItemObjectiveSO : QuestObjectiveSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.Facility;
        [SerializeField] private WorldItemSO item;
        [SerializeField] private bool atBoundFacility, byIssuer;
        internal override QuestObjectiveMode Mode => QuestObjectiveMode.AccumulatedEvent;
        internal override IQuestObjectiveDefinition Bind(QuestCompilation context)
        {
            bool facility = atBoundFacility, issuer = byIssuer;
            return new EventObjectiveDefinition(context.Production, context.Simulation,
                item ? item.Id : throw new ArgumentException("Missing produced item."), facility, issuer,
                binding => (facility ? context.RequireFacility(binding) : null) ?? (issuer ? context.RequireIssuer(binding) : null));
        }
    }
}
