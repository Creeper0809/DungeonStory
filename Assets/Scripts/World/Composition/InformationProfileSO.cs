using System;
using System.Collections.Generic;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Information Contact Profile")]
    public sealed class InformationProfileSO : ScriptableObject
    {
        [SerializeField] private DungeonOriginSO guestOrigin;
        [SerializeField] private TradeCaravanSO merchant;
        [SerializeField] private RaidObjectiveSO prisonerMission;
        [SerializeField] private WorldSiteSO[] knownSites = Array.Empty<WorldSiteSO>();
        [SerializeField] private bool sharesRaidPlans;
        internal InformationContactProfile Compile()
        {
            if ((guestOrigin ? 1 : 0) + (merchant ? 1 : 0) + (prisonerMission ? 1 : 0) != 1 || knownSites == null || prisonerMission && sharesRaidPlans)
                throw new ArgumentException("Choose one guest origin, merchant or captured mission on information profile: " + name);
            var ids = new string[knownSites.Length]; var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ids.Length; i++)
            {
                if (knownSites[i] == null || !seen.Add(knownSites[i].Id))
                    throw new ArgumentException("Missing or repeated known site on information profile: " + name);
                ids[i] = knownSites[i].Id;
            }
            return new InformationContactProfile(guestOrigin != null ? guestOrigin.Id : merchant ? merchant.Id : prisonerMission.Id,
                guestOrigin != null ? InformationChannel.Guest : merchant ? InformationChannel.Purchase : InformationChannel.Prisoner,
                ids, sharesRaidPlans, guestOrigin != null ? guestOrigin.name : merchant ? merchant.name : prisonerMission.name);
        }
    }
}
