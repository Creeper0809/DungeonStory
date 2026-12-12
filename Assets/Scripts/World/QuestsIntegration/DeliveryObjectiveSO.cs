using System;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Objectives/Deliver to bound contract")]
    public sealed class DeliveryObjectiveSO : QuestObjectiveSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.DeliveryContract;
        [SerializeField] private WorldItemSO item;
        internal override QuestObjectiveMode Mode => QuestObjectiveMode.AccumulatedEvent;
        internal override IQuestObjectiveDefinition Bind(QuestCompilation context) => new EventObjectiveDefinition(context.Delivery,
            context.Simulation, item ? item.Id : throw new ArgumentException("Missing delivered item."), true, false, context.RequireDelivery);
    }
}
