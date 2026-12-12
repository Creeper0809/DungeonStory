using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Combustible")]
    public sealed class FacilityCombustibleSO : FacilityFeatureSO
    {
        [SerializeField] private CombustionProfileSO material;
        [SerializeField] private Vector2Int localCell;
        [Tooltip("Ignition exposure per actual operating game second. Zero disables operating ignition.")]
        [SerializeField, Min(0)] private double operatingExposurePerSecond;
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (!material) throw new ArgumentException("Missing combustion profile on " + name);
            features.Combustion = new FacilityCombustionDefinition(material.Compile(channel => relations.Channel(channel, 0, 0)), new CellCoord(localCell.x, localCell.y), operatingExposurePerSecond);
        }
    }
}
