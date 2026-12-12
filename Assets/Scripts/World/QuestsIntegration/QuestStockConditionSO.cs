using System;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Conditions/Available stock at bound facility")]
    public sealed class QuestStockConditionSO : QuestConditionSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.Facility;
        [SerializeField] private WorldItemSO item;
        [SerializeField, Min(1)] private int units = 1;
        internal override IQuestConditionDefinition CompileCore(QuestCompilation context)
        {
            if (!item || units <= 0) throw new ArgumentException("Invalid stock condition.");
            string key = item.Id; int count = units;
            return new ValueCondition(binding => context.Stock(binding.TargetKey, key) >= count, context.RequireFacility);
        }
    }
}
