using System;
using DungeonStory.World.Campaign;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Campaign/Raid Stage")]
    public sealed class RaidStageSO : ScriptableObject
    {
        [SerializeField] private RaidRosterSO roster;
        [SerializeField] private WorldSiteSO[] requiredCapturedSites=Array.Empty<WorldSiteSO>();
        [SerializeField] private bool requiresFirstRaidCompletion;
        [SerializeField, Min(0)] private double minimumAwareness;
        internal RaidStageDefinition Compile(Predicate<string> knownKind,Predicate<WorldSiteSO> knownSite)
        {
            if(!roster || requiredCapturedSites==null)throw new ArgumentException("Missing stage roster or conditions on "+name);
            var sites=new string[requiredCapturedSites.Length];
            for(int i=0;i<sites.Length;i++)
            { var site=requiredCapturedSites[i];if(!site || !knownSite(site))throw new ArgumentException("Unregistered stage progression site on "+name);sites[i]=site.Id; }
            return new RaidStageDefinition(roster.Compile(knownKind),sites,requiresFirstRaidCompletion,minimumAwareness);
        }
    }
}
