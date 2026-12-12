using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Item repair or recycling")]
    public sealed class FacilityItemServiceSO : FacilityFeatureSO
    {
        [SerializeField] private string id;
        [SerializeField] private WorldItemSO item;
        [SerializeField] private bool dismantle;
        [SerializeField, Range(.01f, 1)] private double belowCondition = .5;
        [SerializeField, Range(.01f, 1)] private double restoredCondition = 1;
        [SerializeField, Min(.1f)] private double seconds = 20;
        [SerializeField] private ItemAmount[] inputs = Array.Empty<ItemAmount>(), outputs = Array.Empty<ItemAmount>();
        internal override void Apply(FacilityFeatures f, ContentRelations relations)
        {
            string target = relations.RegisteredItem(item);
            f.ItemServices.Add(new ItemServiceRule(WorldContentKey.Require(id, name), target, dismantle, belowCondition, restoredCondition, seconds,
                StockLoad.FromRequirements(ItemAmount.CompileAll(inputs, relations.Item), row => (row.item, row.units)),
                StockLoad.FromRequirements(ItemAmount.CompileAll(outputs, relations.Item), row => (row.item, row.units))));
        }
    }
}
