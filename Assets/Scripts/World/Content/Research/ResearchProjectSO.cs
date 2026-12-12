using System;
using System.Collections.Generic;
using DungeonStory.World.Research;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Research/Project")]
    public sealed class ResearchProjectSO : ScriptableObject
    {
        [Serializable] private struct RecipeUnlock
        {
            public FacilityBlueprintSO facility;
            public FacilityRecipeSO recipe;
        }
        [Serializable] private struct Sample
        {
            public WorldItemSO item;
            [Min(1)] public int units;
        }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField, Min(.01f)] private double requiredWork = 10;
        [SerializeField] private ResearchProjectSO[] prerequisites = Array.Empty<ResearchProjectSO>();
        [SerializeField] private FacilityBlueprintSO[] unlockedFacilities = Array.Empty<FacilityBlueprintSO>();
        [SerializeField] private RecipeUnlock[] unlockedRecipes = Array.Empty<RecipeUnlock>();
        [SerializeField] private Sample[] samples = Array.Empty<Sample>();
        [SerializeField] private WorldTagSO[] stationTags = Array.Empty<WorldTagSO>();
        [SerializeField] private ResearchMaterialSubmission materialSubmission;
        [SerializeField, HideInInspector] private WorldItemSO sample;
        [SerializeField, HideInInspector, Min(1)] private int sampleCount = 1;
        public string Label => label;
        public string Id => WorldContentKey.Require(id, name);

        internal ResearchDefinition Compile(HashSet<ResearchProjectSO> projects, HashSet<FacilityBlueprintSO> facilities, Func<WorldItemSO, string> requireItem, Func<WorldTagSO, string> requireTag)
        {
            if (prerequisites == null || unlockedFacilities == null || unlockedRecipes == null)
                throw new ArgumentException("Missing research relationships on " + name);
            if (sample) throw new ArgumentException("Legacy research sample requires explicit Editor migration on " + name);
            if (samples == null) throw new ArgumentException("Missing research sample list on " + name);
            var materials = Array.ConvertAll(samples, row =>
            {
                if (requireItem == null) throw new ArgumentException("Missing research item resolver on " + name);
                string key = requireItem(row.item);
                return new ResearchMaterialRequirement(key, row.item.DisplayName, row.units);
            });
            string FacilityId(FacilityBlueprintSO facility) => facility && facilities.Contains(facility) ? facility.Id :
                throw new ArgumentException("Unregistered research facility on " + name + ": " + facility);
            return new ResearchDefinition(Id, label, requiredWork,
                Array.ConvertAll(prerequisites, p => p && projects.Contains(p) ? p.Id :
                    throw new ArgumentException("Unregistered prerequisite on " + name + ": " + p)),
                Array.ConvertAll(unlockedFacilities, FacilityId),
                Array.ConvertAll(unlockedRecipes, target =>
                    new ResearchRecipeTarget(FacilityId(target.facility), target.facility.RequireProductionKey(target.recipe))),
                materials, Array.ConvertAll(stationTags ?? throw new ArgumentException("Missing research station tags on " + name),
                    tag => requireTag != null ? requireTag(tag) : throw new ArgumentException("Missing research tag resolver on " + name)), materialSubmission);
        }
    }
}
