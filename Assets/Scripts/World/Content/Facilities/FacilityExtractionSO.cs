using System;
using DungeonStory.World.Industry;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Spatial;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Facility Features/Natural Resource Extraction")]
    public sealed class FacilityExtractionSO:FacilityFeatureSO
    {
        [SerializeField] private ResourceSiteDefinitionSO site;
        [SerializeField] private FacilityRecipeSO recipe;
        [SerializeField] private Vector2Int sourceOffset;
        internal override bool ProvidesProductionRecipe(FacilityRecipeSO candidate) => recipe == candidate;
        internal override void ValidateAssembly(System.Collections.Generic.ISet<FacilityFeatureSO> features) => recipe.ValidateAssembly(features);
        internal override void Apply(FacilityFeatures f,ContentRelations relations)
        {
            f.RequireSingle(this);
            if(!site||!recipe||(site.Compile().EmitsLiquid || site.Compile().PumpOnlyLiquid))throw new ArgumentException("Extraction needs an ore site and production recipe.");
            var compiled=recipe.Compile(relations,true);
            if(compiled.Product!=site.ResourceKind)throw new ArgumentException("Extraction recipe product differs from the resource site.");
            f.Recipes.Add(compiled);
            f.Extraction=new FacilityExtractionDefinition(site.Id,site.ResourceKind,new CellCoord(sourceOffset.x,sourceOffset.y));
        }
    }
}
