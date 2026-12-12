using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign Faction")]
    public sealed class CampaignFactionSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;

        internal string Id => WorldContentKey.Require(id, name);
        internal void Validate()
        {
            _ = Id;
            if (string.IsNullOrWhiteSpace(label)) throw new ArgumentException("Missing campaign faction label on " + name);
        }
    }
}
