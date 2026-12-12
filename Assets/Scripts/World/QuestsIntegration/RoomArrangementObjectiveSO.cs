using System;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Objectives/Room arrangement")]
    public sealed class RoomArrangementObjectiveSO : QuestObjectiveSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.Facility;
        [SerializeField] private RoomArrangementSO arrangement;
        internal override QuestObjectiveMode Mode => QuestObjectiveMode.CurrentState;
        internal override IQuestObjectiveDefinition Bind(QuestCompilation context)
        {
            if (!arrangement) throw new ArgumentException("Missing room arrangement.");
            var requirements = context.CompileRoom(arrangement);
            return new ValueObjective(binding => context.Rooms.Evaluate(binding.TargetKey, requirements).Satisfied ? 1 : 0, context.RequireFacility);
        }
    }
}
