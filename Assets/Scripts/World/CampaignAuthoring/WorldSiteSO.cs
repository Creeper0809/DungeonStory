using System;
using DungeonStory.World.WorldMap;
using UnityEngine;

namespace DungeonStory.World.Content
{
    // Site identity and permissions do not depend on the kind of battlefield it uses.
    public abstract class WorldSiteSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private WorldCountrySO country;
        [SerializeField] private CampaignFactionSO ownerFaction;
        [SerializeField] private bool attackTarget;
        [SerializeField] private bool allowsCaravanOrigin;
        [SerializeField] private bool allowsPatronHome;
        public string Id => WorldContentKey.Require(id, name);
        public string Label => label;
        internal WorldCountrySO Country => country;
        internal CampaignFactionSO OwnerFaction => ownerFaction;
        public bool IsAttackTarget => attackTarget;
        public bool AllowsCaravanOrigin => allowsCaravanOrigin;
        public bool AllowsPatronHome => allowsPatronHome;
        public abstract FortressSiteSO Battlefield { get; }

        internal HexSiteRule CompileRule(int minimum, int maximum, bool primary)
        {
            if (attackTarget && !Battlefield) throw new ArgumentException("An attack target needs a battlefield: " + name);
            return new HexSiteRule(Id, label, minimum, maximum, primary, attackTarget,
                country ? country.Id : null, allowsCaravanOrigin, allowsPatronHome, ownerFaction ? ownerFaction.Id : null);
        }
    }
}
