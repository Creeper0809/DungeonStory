using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Fortress Capture Goal")]
    public sealed class CampaignGoalSO : ScriptableObject
    {
        [SerializeField] private WorldSiteSO site;

        internal WorldSiteSO Site => site;
        internal string Compile(Predicate<WorldSiteSO> knownSite)
        {
            if (!site || !site.IsAttackTarget || !site.Battlefield || !knownSite(site))
                throw new ArgumentException("Missing or unregistered goal fortress on " + name);
            return site.Id;
        }
    }
}
