using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Objectives/Survey bound site")]
    public sealed class ExplorationObjectiveSO : QuestObjectiveSO
    {
        internal override QuestTargetKind? TargetKind => QuestTargetKind.CampaignSite;
        [SerializeField] private bool byIssuer;
        internal override QuestObjectiveMode Mode => QuestObjectiveMode.AccumulatedEvent;
        internal override IQuestObjectiveDefinition Bind(QuestCompilation context)
        {
            bool issuer = byIssuer;
            return new EventObjectiveDefinition(context.Exploration, context.Simulation, null, true, issuer,
                binding => context.RequireSite(binding) ?? (issuer ? context.RequireIssuer(binding) : null));
        }
    }
}
