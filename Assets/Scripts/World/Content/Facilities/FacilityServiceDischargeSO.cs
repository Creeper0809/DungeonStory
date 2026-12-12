using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Service Wastewater")]
    public sealed class FacilityServiceDischargeSO : FacilityFeatureSO
    {
        [SerializeField] private WorldItemSO fluid;
        [SerializeField, Min(1)] private int units = 5;
        [SerializeField, Min(0)] private float pollutionMass = 5;
        [SerializeField] private bool toTank;
        [SerializeField] private Vector2Int outletOffset;
        [SerializeField] private bool requiresFlushWater;
        [SerializeField] private Vector2Int flushSourceOffset;
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            features.ServiceDischarge = new FacilityServiceDischarge(relations.Item(fluid), units, pollutionMass,
                toTank, new CellCoord(outletOffset.x, outletOffset.y), requiresFlushWater,
                new CellCoord(flushSourceOffset.x, flushSourceOffset.y));
        }
    }
}
