using System;
using System.Collections.Generic;
using DungeonStory.World.Campaign;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Raid Preparation Support")]
    public sealed class RaidPreparationSupportSO : CampaignSiteEffectSO
    {
        [SerializeField] private WorldSiteSO site;
        [SerializeField] private RaidSourceSO[] targets = Array.Empty<RaidSourceSO>();
        [SerializeField, Min(.01f)] private double contribution = .5;

        internal override CampaignEffectDefinition Compile(Predicate<WorldSiteSO> knownSite,
            Predicate<RaidSourceSO> knownSource)
        {
            if (!site || !site.IsAttackTarget || !site.Battlefield || !knownSite(site))
                throw new ArgumentException("Missing or unregistered support fortress on " + name);
            if (targets == null || targets.Length == 0)
                throw new ArgumentException("Missing preparation support targets on " + name);
            if (!double.IsFinite(contribution) || contribution <= 0)
                throw new ArgumentException("Preparation support contribution must be positive on " + name);
            var ids = new string[targets.Length];
            var unique = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ids.Length; i++)
            {
                var target = targets[i];
                if (!target || !knownSource(target))
                    throw new ArgumentException("Missing or unregistered preparation support target at " + i + " on " + name);
                ids[i] = target.Id;
                if (!unique.Add(ids[i]))
                    throw new ArgumentException("Repeated preparation support target " + ids[i] + " on " + name);
            }
            return new RaidPreparationSupport(site.Id, ids, contribution);
        }
    }
}
