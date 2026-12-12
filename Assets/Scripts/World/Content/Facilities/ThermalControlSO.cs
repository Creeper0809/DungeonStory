using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Thermal Control")]
    public sealed class ThermalControlSO : FacilityFeatureSO
    {
        [SerializeField] private double minimumTarget = -10, maximumTarget = 20, defaultTarget = 4, restartMargin = 1;
        [SerializeField, Min(.001f)] private double coolingPerSecond = 20;
        [SerializeField, Min(0)] private double operatingHeatPerSecond = 5;
        [SerializeField, Min(0)] private int powerDemand = 40;
        [Tooltip("시설 로컬 좌표. 흡열/배열 접점은 벽 반대편 셀을 지정할 수 있습니다.")]
        [SerializeField] private Vector2Int intake = new(-1, 0), exhaust = new(1, 0);
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            features.ThermalControl = new ThermalControlDefinition(minimumTarget, maximumTarget, defaultTarget, restartMargin,
                coolingPerSecond, operatingHeatPerSecond, powerDemand, new CellCoord(intake.x, intake.y), new CellCoord(exhaust.x, exhaust.y));
        }
    }
}
