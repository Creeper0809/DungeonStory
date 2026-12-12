using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public enum WorldItemHandling { Counted, Individual }

    [CreateAssetMenu(menuName = "DungeonStory/World/Item")]
    public sealed class WorldItemSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private WorldItemHandling handling;
        [SerializeField, Min(1)] private int unitMassGrams = 1000;
        [SerializeField] private WorldTagSO[] tags = Array.Empty<WorldTagSO>();
        [SerializeField] private WorldSymbolProfileSO appearance;
        [SerializeField] private PerishabilityProfileSO preservation;
        public WorldSymbolProfileSO Appearance => appearance;
        public PerishabilityProfileSO Preservation => preservation;
        public string Id => WorldContentKey.Require(id, name);
        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public (IReadOnlyList<string> tags, int unitMassGrams, bool requiresIdentity) Compile(Predicate<WorldTagSO> registered)
        {
            if (handling != WorldItemHandling.Counted && handling != WorldItemHandling.Individual)
                throw new ArgumentException("Invalid or conflicting item " + Id);
            return (CompileTags(registered), unitMassGrams, handling == WorldItemHandling.Individual);
        }

        private IReadOnlyList<string> CompileTags(Predicate<WorldTagSO> registered)
        {
            var keys = new List<string>();
            foreach (var tag in tags ?? throw new ArgumentException($"Missing tags on {name}."))
            {
                if (tag == null || !registered(tag) || keys.Contains(tag.Key))
                    throw new ArgumentException($"Missing, unregistered or duplicate tag on {name}.");
                keys.Add(tag.Key);
            }
            return keys;
        }
    }
}
