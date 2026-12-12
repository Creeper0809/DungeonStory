using System;
using System.Collections.Generic;
using UnityEngine;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Service Resources")]
    public sealed class FacilityServiceResourcesSO : FacilityFeatureSO
    {
        [SerializeField] private WorldItemSO fluid;
        [Tooltip("Unassigned uses the facility's primary tank. Assigned reservoirs must belong to this facility.")]
        [SerializeField] private FacilityReservoirSO inputTank, outputTank;
        [SerializeField, Min(0)] private int units = 1;
        [SerializeField, Min(0)] private double addedPollution;
        [SerializeField] private WorldItemSO product;
        [SerializeField, Min(1)] private int productUnits = 1;
        internal override void ValidateAssembly(ISet<FacilityFeatureSO> features)
        {
            if (inputTank && !features.Contains(inputTank) || outputTank && !features.Contains(outputTank))
                throw new ArgumentException("Service reservoir does not belong to the facility: " + name);
        }
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (fluid && product || !fluid && !product || product && (inputTank || outputTank || addedPollution != 0))
                throw new ArgumentException("Select either fluid exchange or stored service output: " + name);
            features.ServiceResources = fluid
                ? new FacilityServiceResources(relations.Item(fluid), inputTank ? inputTank.Key : FluidExchange.PrimaryReservoir,
                    outputTank ? outputTank.Key : FluidExchange.PrimaryReservoir, units, addedPollution)
                : new FacilityServiceResources(null, null, null, 0, 0, relations.Item(product), productUnits);
        }
    }
}
