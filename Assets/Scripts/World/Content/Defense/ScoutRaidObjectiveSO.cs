using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Raid Objectives/Scout Settlement")]
    public sealed class ScoutRaidObjectiveSO : RaidObjectiveSO
    {
        public override RaidObjectiveDefinition Compile(System.Func<WorldItemSO, string> itemId, System.Func<CharacterPerformanceSO, string> performanceId) =>
            RaidObjectiveDefinition.Scout(Id, Label, Windup, WorkTask, OutcomePerformance(performanceId));
    }
}
