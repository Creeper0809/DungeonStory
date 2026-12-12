using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Dungeon Core")]
    public sealed class FacilityCoreSO : FacilityFeatureSO
    {
        [SerializeField, Min(1)] private int hitPoints = 30;

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (hitPoints <= 0) throw new ArgumentException($"Invalid core hit points on {name}.");
            features.CoreCapacity = hitPoints;
        }
    }
}
