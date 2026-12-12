using System;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Conditions/Room arrangement satisfied")]
    public sealed class QuestRoomArrangementConditionSO : QuestConditionSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.Facility;
        [SerializeField] private RoomArrangementSO arrangement;
        internal override IQuestConditionDefinition CompileCore(QuestCompilation context)
        {
            if (!arrangement) throw new ArgumentException("Missing room arrangement.");
            var requirements = context.CompileRoom(arrangement);
            return new ValueCondition(binding => context.Rooms.Evaluate(binding.TargetKey, requirements).Satisfied, context.RequireFacility);
        }
    }
}
