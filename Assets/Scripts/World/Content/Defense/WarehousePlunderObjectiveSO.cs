using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Raid Objectives/Loot Warehouse")]
    public sealed class WarehousePlunderObjectiveSO : RaidObjectiveSO
    {
        [SerializeField] private WorldItemSO item;
        [SerializeField, Min(1)] private int units = 2;
        [Tooltip("Visit another reachable warehouse if the first did not fill the carry allowance.")]
        [SerializeField] private bool visitMoreTargets;

        public override RaidObjectiveDefinition Compile(System.Func<WorldItemSO, string> itemId, System.Func<CharacterPerformanceSO, string> performanceId)
        {
            if (!item) throw new ArgumentException($"Assign the item to be looted on {name}.");
            return RaidObjectiveDefinition.Plunder(Id, Label, Windup, itemId(item), units, WorkTask, OutcomePerformance(performanceId), visitMoreTargets);
        }
    }
}
