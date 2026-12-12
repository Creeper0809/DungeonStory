using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Fluid Reservoir")]
    public sealed class FacilityReservoirSO : FacilityFeatureSO
    {
        [SerializeField, WorldContentIdentity] private string reservoirKey;
        [SerializeField] private string displayName;
        [SerializeField, Min(1)] private int capacity = 100;
        [SerializeField] private FacilityPortSides fluidIn, fluidOut;
        [SerializeField] private WorldItemSO[] fluids = Array.Empty<WorldItemSO>();
        [SerializeField] private FluidOriginSO[] origins = Array.Empty<FluidOriginSO>();
        [SerializeField] private FluidQualitySO[] qualities = Array.Empty<FluidQualitySO>();
        [SerializeField] private bool limitPollution;
        [SerializeField, Min(0)] private double maximumPollutionConcentration;
        internal string Key => WorldContentKey.Require(reservoirKey, name);
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.Reservoirs.Add(new FacilityReservoirDefinition(Key, displayName, capacity,
                FacilityFeatures.Ports(fluidIn), FacilityFeatures.Ports(fluidOut), new FluidIntake(
                    Array.ConvertAll(fluids ?? throw new ArgumentException("Missing reservoir fluids."), relations.Item),
                    Array.ConvertAll(origins ?? throw new ArgumentException("Missing reservoir origins."), relations.Origin),
                    Array.ConvertAll(qualities ?? throw new ArgumentException("Missing reservoir qualities."), relations.Quality),
                    limitPollution ? maximumPollutionConcentration : double.PositiveInfinity)));
        }
    }
}
