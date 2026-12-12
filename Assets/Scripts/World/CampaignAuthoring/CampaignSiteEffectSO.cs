using System;
using DungeonStory.World.Campaign;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class CampaignSiteEffectSO : ScriptableObject
    {
        internal abstract CampaignEffectDefinition Compile(Predicate<WorldSiteSO> knownSite,
            Predicate<RaidSourceSO> knownSource);
    }
}
