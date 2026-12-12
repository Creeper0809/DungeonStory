using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;

namespace DungeonStory.World.Persistence
{
    [Serializable]
    public sealed class SavedTraversalPolicy
    {
        [Serializable]
        public class Range
        {
            public string channel;
            public bool hasMinimum, hasMaximum;
            public float minimum, maximum;
        }
        [Serializable]
        public sealed class CostBand : Range
        {
            public int costPerUnit;
        }

        public bool canOpenDoors, canSwim;
        public TraversalKind allowedKinds;
        public uint access;
        public int walkCost, doorCost, heatPenaltyPerDegree;
        public float safeTemperature;
        public int ledgeVersion;
        public int swimmingVersion;
        public int standingHeightVersion, standingHeightCells;
        public float swimmingBodyDepth;
        public bool canStepLedges;
        public double minimumLedgeWalking;
        public CostBand[] environmentCosts;
        public Range[] environmentLimits;

        public static SavedTraversalPolicy Capture(TraversalPolicy policy)
        {
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            var bands = policy.EnvironmentCosts;
            // TraversalPolicy rebuilds its first (legacy heat) band from the heat settings.
            int firstExtra = policy.HeatPenaltyPerDegree > 0 ? 1 : 0;
            var saved = new SavedTraversalPolicy
            {
                canOpenDoors = policy.CanOpenDoors, canSwim = policy.CanSwim,
                allowedKinds = policy.AllowedKinds, access = policy.Access,
                walkCost = policy.WalkCost, doorCost = policy.DoorCost,
                heatPenaltyPerDegree = policy.HeatPenaltyPerDegree, safeTemperature = policy.SafeTemperature,
                standingHeightVersion = 1, standingHeightCells = policy.StandingHeightCells,
                swimmingVersion = 1, swimmingBodyDepth = policy.SwimmingBodyDepth,
                ledgeVersion = 1, canStepLedges = policy.CanStepLedges, minimumLedgeWalking = policy.MinimumLedgeWalking,
                environmentCosts = new CostBand[bands.Length - firstExtra]
            };
            for (int i = firstExtra; i < bands.Length; i++)
            {
                var band = bands[i];
                bool hasMinimum = !float.IsNegativeInfinity(band.Minimum);
                bool hasMaximum = !float.IsPositiveInfinity(band.Maximum);
                saved.environmentCosts[i - firstExtra] = new CostBand
                {
                    channel = band.Channel, hasMinimum = hasMinimum, hasMaximum = hasMaximum,
                    minimum = hasMinimum ? band.Minimum : 0, maximum = hasMaximum ? band.Maximum : 0,
                    costPerUnit = band.CostPerUnit
                };
            }
            var limits = policy.EnvironmentLimits;
            saved.environmentLimits = new Range[limits.Length];
            for (int i = 0; i < limits.Length; i++)
            {
                var limit = limits[i];
                bool hasMinimum = !float.IsNegativeInfinity(limit.Minimum);
                bool hasMaximum = !float.IsPositiveInfinity(limit.Maximum);
                saved.environmentLimits[i] = new Range
                {
                    channel = limit.Channel, hasMinimum = hasMinimum, hasMaximum = hasMaximum,
                    minimum = hasMinimum ? limit.Minimum : 0, maximum = hasMaximum ? limit.Maximum : 0
                };
            }
            return saved;
        }

        public TraversalPolicy CreatePolicy()
        {
            if (standingHeightVersion < 0 || standingHeightVersion > 1) throw new ArgumentException("Unsupported saved standing height policy.");
            if (swimmingVersion < 0 || swimmingVersion > 1) throw new ArgumentException("Unsupported saved swimming policy.");
            if (ledgeVersion < 0 || ledgeVersion > 1) throw new ArgumentException("Unsupported saved ledge policy.");
            if (environmentCosts == null) throw new ArgumentException("Missing mover cost bands.");
            var bands = new TraversalCostBand[environmentCosts.Length];
            for (int i = 0; i < bands.Length; i++)
            {
                var band = environmentCosts[i];
                if (band == null || !float.IsFinite(band.minimum) || !float.IsFinite(band.maximum))
                    throw new ArgumentException("Invalid saved mover cost band.");
                bands[i] = new TraversalCostBand(band.channel, band.hasMinimum ? band.minimum : float.NegativeInfinity,
                    band.hasMaximum ? band.maximum : float.PositiveInfinity, band.costPerUnit);
            }
            var limits = new TraversalLimit[environmentLimits?.Length ?? 0];
            for (int i = 0; i < limits.Length; i++)
            {
                var range = environmentLimits[i];
                if (range == null || !float.IsFinite(range.minimum) || !float.IsFinite(range.maximum))
                    throw new ArgumentException("Invalid saved mover traversal limit.");
                limits[i] = new TraversalLimit(range.channel, range.hasMinimum ? range.minimum : float.NegativeInfinity,
                    range.hasMaximum ? range.maximum : float.PositiveInfinity);
            }
            return new TraversalPolicy(canOpenDoors, canSwim, allowedKinds, access, walkCost, doorCost,
                heatPenaltyPerDegree, safeTemperature, bands, limits,
                ledgeVersion == 0 || canStepLedges, ledgeVersion == 0 ? .5 : minimumLedgeWalking, swimmingVersion == 0 ? .55f : swimmingBodyDepth, standingHeightVersion == 0 ? 2 : standingHeightCells);
        }
    }
}
