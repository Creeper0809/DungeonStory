using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Monster Patronage")]
    public sealed class PatronageSettingsSO : ScriptableObject
    {
        [SerializeField] private DungeonOriginSO[] origins;
        [SerializeField] private WorldItemSO[] favoriteItems = Array.Empty<WorldItemSO>();
        [SerializeField, Min(0)] private float favoriteBonus = .5f;
        [SerializeField, Min(.01f)] private float customerArrivalSeconds = 8;
        [SerializeField, Min(1)] private int recentSingleVisitCapacity = 128;
        [SerializeField, Min(.01f)] private float favorPerPurchase = 1;
        [SerializeField, Min(1)] private int offerThreshold = 2;
        [SerializeField, Range(0, 1)] private float offerChance = .35f;
        [SerializeField, Min(0)] private float baseReturnWeight = 1, favorWeight = 3;

        public PatronageRules Compile(IReadOnlyCollection<WorldItemSO> knownItems, IReadOnlyCollection<DungeonOriginSO> knownOrigins)
        {
            if (origins == null) throw new ArgumentException("Missing visiting dungeons on " + name);
            var ids = Array.ConvertAll(origins, dungeon => dungeon && knownOrigins.Contains(dungeon)
                ? dungeon.Id : throw new ArgumentException("Missing or unregistered visiting dungeon on " + name));
            var originIds = new List<string>(knownOrigins.Count);
            foreach (var dungeon in knownOrigins) originIds.Add(dungeon.Id);
            var registered = new HashSet<WorldItemSO>(knownItems);
            var registeredIds = new List<string>(knownItems.Count);
            foreach (var item in knownItems) registeredIds.Add(item.Id);
            var favorites = Array.ConvertAll(favoriteItems ?? Array.Empty<WorldItemSO>(), item =>
                item && registered.Contains(item) ? item.Id : throw new ArgumentException("Missing or unregistered favorite item on " + name));
            return new PatronageRules(favorPerPurchase, offerThreshold, offerChance, baseReturnWeight, favorWeight, ids,
                originIds, favoriteBonus, favorites, registeredIds, customerArrivalSeconds, recentSingleVisitCapacity);
        }
    }
}
