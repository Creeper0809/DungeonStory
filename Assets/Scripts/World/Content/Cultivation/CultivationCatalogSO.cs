using System;
using System.Collections.Generic;
using DungeonStory.World.Cultivation;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Cultivation/Catalog")]
    public sealed class CultivationCatalogSO : ScriptableObject
    {
        [SerializeField] private CropDefinitionSO[] crops = Array.Empty<CropDefinitionSO>();
        [SerializeField] private CultivationSiteSO[] sites = Array.Empty<CultivationSiteSO>();
        public bool TryReadVisual(string crop, string stage, out WorldSymbolProfileSO appearance, out Vector2 size)
        {
            foreach (var definition in crops)
                if (definition.Id == crop) return definition.TryReadVisual(stage, out appearance, out size);
            appearance = null; size = default; return false;
        }
        public CultivationSiteDefinition[] Compile(FacilityBlueprintSO[] facilities, Func<WorldItemSO, string> requireItem,
            Func<EnvironmentChannelSO, string> requireChannel, Func<CharacterPerformanceSO, string> requireFormula, Func<ResearchProjectSO, string> requireResearch = null)
        {
            if (facilities == null || crops == null || sites == null || requireItem == null || requireChannel == null || requireFormula == null)
                throw new ArgumentException("Missing cultivation catalog input on " + name);
            var facilitySet = new HashSet<FacilityBlueprintSO>(); var facilityIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var facility in facilities)
                if (facility == null || !facilitySet.Add(facility) || !facilityIds.Add(facility.Id)) throw new ArgumentException("Missing or repeated facility in cultivation catalog input.");
            var compiled = new Dictionary<CropDefinitionSO, CropDefinition>(); var cropIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var crop in crops)
            {
                if (crop == null || compiled.ContainsKey(crop) || !cropIds.Add(crop.Id)) throw new ArgumentException("Missing or repeated catalog crop on " + name);
                compiled.Add(crop, crop.Compile(requireItem, requireChannel, requireFormula, requireResearch));
            }
            var usedFacilities = new HashSet<FacilityBlueprintSO>(); var usedSites = new HashSet<CultivationSiteSO>();
            return Array.ConvertAll(sites, site =>
            {
                if (site == null || !usedSites.Add(site) || site.Facility == null || !facilitySet.Contains(site.Facility) || !usedFacilities.Add(site.Facility))
                    throw new ArgumentException("Missing, repeated or unregistered cultivation site on " + name);
                return site.Compile(compiled);
            });
        }
    }
}
