using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class RaidObjectiveSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [Tooltip("Time spent at the target before the invader can act, in game seconds.")]
        [SerializeField, Min(.01f)] private double windup = 1;
        [Tooltip("Optional character task whose trait modifiers affect preparation at the target.")]
        [SerializeField] private ResidentTaskSO workTask;
        [SerializeField] private CharacterPerformanceSO outcomePerformance;
        protected string OutcomePerformance(System.Func<CharacterPerformanceSO, string> performanceId) =>
            outcomePerformance && outcomePerformance.RequiresSkillContext
                ? throw new System.ArgumentException($"Raid outcome formula {outcomePerformance.name} requires a proficiency selector on {name}.")
                : performanceId(outcomePerformance);
        public ResidentTaskSO TaskDefinition => workTask;
        protected string WorkTask => workTask ? workTask.Id : null;
        public string Id => WorldContentKey.Require(id, name);
        protected string Label => label;
        protected double Windup => windup;
        public abstract RaidObjectiveDefinition Compile(System.Func<WorldItemSO, string> itemId, System.Func<CharacterPerformanceSO, string> performanceId);
    }
}
