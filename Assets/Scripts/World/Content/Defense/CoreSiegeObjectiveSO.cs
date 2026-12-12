using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Raid Objectives/Attack Core")]
    public sealed class CoreSiegeObjectiveSO : RaidObjectiveSO
    {
        [SerializeField, Min(1)] private int damage = 10;
        public override RaidObjectiveDefinition Compile(System.Func<WorldItemSO, string> itemId, System.Func<CharacterPerformanceSO, string> performanceId) =>
            RaidObjectiveDefinition.Core(Id, Label, Windup, damage, WorkTask, OutcomePerformance(performanceId));
    }
}
