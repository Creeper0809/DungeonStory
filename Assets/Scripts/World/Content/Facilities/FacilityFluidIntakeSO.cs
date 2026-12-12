using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Fluid Intake")]
    public sealed class FacilityFluidIntakeSO : FacilityFeatureSO
    {
        [Tooltip("Empty lists accept any value for that condition.")]
        [SerializeField] private WorldItemSO[] fluids = Array.Empty<WorldItemSO>();
        [SerializeField] private FluidOriginSO[] origins = Array.Empty<FluidOriginSO>();
        [SerializeField] private FluidQualitySO[] qualities = Array.Empty<FluidQualitySO>();

        [SerializeField] private bool limitPollution;
        [SerializeField, Min(0)] private double maximumPollutionConcentration;

        internal override void Apply(FacilityFeatures f, ContentRelations relations)
        {
            f.RequireSingle(this);
            f.FluidIntake = new FluidIntake(Keys(fluids, relations.Item), Keys(origins, relations.Origin),
                Keys(qualities, relations.Quality), limitPollution ? maximumPollutionConcentration : double.PositiveInfinity);
        }
        private static string[] Keys<T>(T[] source, Func<T, string> key)
        {
            if (source == null) throw new ArgumentException("Missing fluid intake condition list.");
            var ids = Array.ConvertAll(source, a => key(a));
            if (new HashSet<string>(ids, StringComparer.Ordinal).Count != ids.Length)
                throw new ArgumentException("Duplicate fluid intake condition.");
            return ids;
        }
    }
}
