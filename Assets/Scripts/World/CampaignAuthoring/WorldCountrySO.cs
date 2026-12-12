using System;
using DungeonStory.World.WorldMap;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/World Country")]
    public sealed class WorldCountrySO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private CampaignFactionSO faction;
        [SerializeField] private Color tint = Color.white;
        public string Id => WorldContentKey.Require(id, name);
        public string Label => label;
        internal CampaignFactionSO Faction => faction;
        internal WorldCountryDefinition Compile()
        {
            if (!faction) throw new ArgumentException("Missing country faction on " + name);
            faction.Validate();
            Color32 color = tint;
            return new WorldCountryDefinition(Id, label, faction.Id, (uint)(color.r << 16 | color.g << 8 | color.b));
        }
    }
}
