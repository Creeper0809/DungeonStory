using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Facility Features/Terrain Liquid Transfer")]
    public sealed class FacilityLiquidTransferSO:FacilityFeatureSO
    {
        [SerializeField] private WorldItemSO fluid;
        [SerializeField] private Vector2Int sourceOffset,outletOffset;
        [SerializeField,Min(.001f)] private float unitsPerSecond=10;
        [SerializeField] private bool terrainOutlet;
        [SerializeField] private FacilityLiquidSource source;
        [SerializeField] private DungeonStory.World.ResourceSites.ResourceSiteDefinitionSO resourceSite;
        [SerializeField] private FluidOriginSO origin;
        [SerializeField] private FluidQualitySO quality;
        internal override void Apply(FacilityFeatures f,ContentRelations relations)
        {
            f.RequireSingle(this);
            if (source == FacilityLiquidSource.ResourceSite && (!resourceSite || !resourceSite.Compile().PumpOnlyLiquid || resourceSite.ResourceKind != relations.Item(fluid)))
                throw new System.ArgumentException("Groundwater pump needs a matching pump-only liquid source: " + name);
            f.LiquidTransfer=new FacilityLiquidTransferDefinition(relations.Item(fluid),new CellCoord(sourceOffset.x,sourceOffset.y),new CellCoord(outletOffset.x,outletOffset.y),unitsPerSecond,terrainOutlet,origin?relations.Origin(origin):null,quality?relations.Quality(quality):null,source,source == FacilityLiquidSource.ResourceSite ? resourceSite.Id : null);
        }
    }
}
