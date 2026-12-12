using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Power")]
    public sealed class FacilityPowerSO : FacilityFeatureSO
    {
        [SerializeField] private FacilityPortSides ports = FacilityPortSides.All;
        [SerializeField, Min(0)] private int generation, demand;
        [SerializeField] private int priority;
        [SerializeField] private WorldItemSO fuel;
        [SerializeField, Min(0)] private float secondsPerFuel;
        internal override void Apply(FacilityFeatures f, ContentRelations relations)
        {
            f.RequireSingle(this);
            if (generation < 0 || demand < 0 || ports == 0 || !float.IsFinite(secondsPerFuel) ||
                (fuel == null ? secondsPerFuel != 0 : secondsPerFuel <= 0 || generation == 0))
                throw new ArgumentException($"Invalid power configuration on {name}.");
            f.Generation = generation; f.Demand = demand; f.Power = FacilityFeatures.Ports(ports);
            f.Priority = priority; f.Fuel = fuel == null ? null : relations.Item(fuel); f.FuelSeconds = secondsPerFuel;
        }
    }
}
