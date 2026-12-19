using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Scenario")]
    public sealed class CampaignScenarioSO : ScriptableObject
    {
        [SerializeField] private WorldMapGenerationSO map;
        [SerializeField] private RaidSourceSO[] sources = Array.Empty<RaidSourceSO>();
        [SerializeField] private CampaignSiteEffectSO[] effects = Array.Empty<CampaignSiteEffectSO>();
        [SerializeField] private CampaignGoalSO[] goals = Array.Empty<CampaignGoalSO>();
        [SerializeField] private RaidPacingSO pacing;
        [SerializeField] private FirstRaidSO firstRaid;
        [SerializeField] private CampaignAwarenessSO awareness;
        [SerializeField] private AutonomousRaidSO autonomy;

        internal WorldMapGenerationSO Map => map;
        internal RaidPacingSO Pacing => pacing;
        internal FirstRaidSO FirstRaid => firstRaid;
        internal CampaignAwarenessSO Awareness => awareness;
        internal AutonomousRaidSO Autonomy => autonomy;
        internal IReadOnlyList<RaidSourceSO> Sources => sources ?? throw new ArgumentException("Missing campaign sources on " + name);
        internal IReadOnlyList<CampaignSiteEffectSO> Effects => effects ?? throw new ArgumentException("Missing campaign effects on " + name);
        internal IReadOnlyList<CampaignGoalSO> Goals => goals ?? throw new ArgumentException("Missing campaign goals on " + name);
    }
}
