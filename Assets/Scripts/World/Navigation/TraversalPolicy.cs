using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;

namespace DungeonStory.World.Navigation
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public sealed class TraversalLimit
    {
        public string Channel { get; }
        public float Minimum { get; }
        public float Maximum { get; }

        public TraversalLimit(string channel, float minimum, float maximum)
        {
            if (string.IsNullOrWhiteSpace(channel) || float.IsNaN(minimum) || float.IsNaN(maximum)
                || float.IsPositiveInfinity(minimum) || float.IsNegativeInfinity(maximum) || minimum > maximum)
                throw new ArgumentException("Invalid environmental traversal limit.");
            Channel = channel;
            Minimum = minimum;
            Maximum = maximum;
        }

        internal bool Allows(EnvironmentQuery environment, DungeonStory.World.Spatial.CellCoord cell)
        {
            if (!environment.TryGetValue(Channel, cell, out float value))
                throw new InvalidOperationException("Cannot read traversal limit channel: " + Channel);
            return value >= Minimum && value <= Maximum;
        }
    }
    // Requester-owned knowledge. Costs use the same centiseconds as physical movement.
    public interface ITraversalAdditionalCost
    {
        long Revision { get; }
        long ReadCost(DungeonStory.World.Spatial.CellCoord destination);
    }
    // The mover supplies these immutable capabilities and cost preferences for each request.
    public sealed class TraversalPolicy
    {
        public DungeonStory.World.Spatial.TraversalAccessScope CellAccessScope { get; private set; }
        private TraversalPolicy surveyAccess, emergencyAccess, careReturnAccess;
        public TraversalPolicy WithCellAccess(DungeonStory.World.Spatial.TraversalAccessScope scope)
        {
            if ((uint)scope > (uint)DungeonStory.World.Spatial.TraversalAccessScope.CareReturn) throw new ArgumentOutOfRangeException(nameof(scope));
            if (CellAccessScope == scope) return this;
            if (scope == DungeonStory.World.Spatial.TraversalAccessScope.CareReturn) return careReturnAccess ??= Copy(scope);
            if (scope == DungeonStory.World.Spatial.TraversalAccessScope.Survey) return surveyAccess ??= Copy(scope);
            if (scope == DungeonStory.World.Spatial.TraversalAccessScope.Emergency) return emergencyAccess ??= Copy(scope);
            return Copy(scope);
        }
        private TraversalPolicy Copy(DungeonStory.World.Spatial.TraversalAccessScope scope)
        {
            var result = new TraversalPolicy(this, false, ResidentId);
            result.CellAccessScope = scope;
            return result;
        }
        public ITraversalAdditionalCost AdditionalCost { get; private set; }
        public TraversalPolicy WithAdditionalCost(ITraversalAdditionalCost cost)
        {
            if (ReferenceEquals(AdditionalCost, cost)) return this;
            return new TraversalPolicy(this, false, ResidentId) { AdditionalCost = cost };
        }
        public bool CanOpenDoors { get; }
        public bool CanSwim { get; }
        public float SwimmingBodyDepth { get; }
        public int StandingHeightCells { get; }
        public TraversalKind AllowedKinds { get; }
        public uint Access { get; }
        public string ResidentId { get; }
        public TraversalPolicy ForResident(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Missing resident ID.", nameof(id));
            return ResidentId == id ? this : new TraversalPolicy(this, false, id);
        }
        public bool CanPass(DungeonStory.World.Spatial.CellBoundary boundary) =>
            (Access & boundary.RequiredAccess) == boundary.RequiredAccess && boundary.Admission.Allows(ResidentId);
        public int WalkCost { get; }
        public int DoorCost { get; }
        public int HeatPenaltyPerDegree { get; }
        public float SafeTemperature { get; }
        public bool CanStepLedges { get; }
        public double MinimumLedgeWalking { get; }
        private TraversalPolicy withoutLedges;

        // Ledges and swimming require the same minimum walking capability.
        // The restricted immutable view also covers callers whose cargo exceeds their current allowance.
        public TraversalPolicy ForMobility(double walking)
        {
            if (!double.IsFinite(walking) || walking < 0) throw new ArgumentOutOfRangeException(nameof(walking));
            if ((!CanStepLedges && !CanSwim) || walking >= MinimumLedgeWalking && walking > 0) return this;
            return withoutLedges ??= new TraversalPolicy(this, true, ResidentId);
        }

        private TraversalPolicy(TraversalPolicy source, bool restrictMobility, string residentId)
        {
            CanOpenDoors = source.CanOpenDoors; CanSwim = !restrictMobility && source.CanSwim; AllowedKinds = source.AllowedKinds;
            ResidentId = residentId; CellAccessScope = source.CellAccessScope; AdditionalCost = source.AdditionalCost;
            Access = source.Access; WalkCost = source.WalkCost; DoorCost = source.DoorCost;
            HeatPenaltyPerDegree = source.HeatPenaltyPerDegree; SafeTemperature = source.SafeTemperature;
            CanStepLedges = !restrictMobility && source.CanStepLedges; MinimumLedgeWalking = source.MinimumLedgeWalking; SwimmingBodyDepth = source.SwimmingBodyDepth;
            StandingHeightCells = source.StandingHeightCells;
            limits = source.limits; costBands = source.costBands;
        }
        private readonly TraversalLimit[] limits;
        public ReadOnlySpan<TraversalLimit> EnvironmentLimits => limits;
        private readonly TraversalCostBand[] costBands;
        public ReadOnlySpan<TraversalCostBand> EnvironmentCosts => costBands;
        public bool CanBind(EnvironmentSimulation environment, out string error)
        {
            if (environment == null) throw new ArgumentNullException(nameof(environment));
            foreach (var band in costBands)
            {
                if (Readable(band.Channel)) continue;
                error = $"Cannot read mover cost channel '{band.Channel}'.";
                return false;
            }
            foreach (var limit in limits)
            {
                if (Readable(limit.Channel)) continue;
                error = $"Cannot read mover limit channel '{limit.Channel}'.";
                return false;
            }
            error = null;
            return true;

            bool Readable(string id) => environment.TryGetChannel(id, out var channel) && channel.Scope != EnvironmentChannelScope.Input;
        }

        public TraversalPolicy(bool canOpenDoors = true, bool canSwim = false, TraversalKind allowedKinds = TraversalKind.All,
            uint access = 0, int walkCost = 100, int doorCost = 200, int heatPenaltyPerDegree = 0, float safeTemperature = 30,
            IReadOnlyList<TraversalCostBand> environmentCosts = null, IReadOnlyList<TraversalLimit> environmentLimits = null,
            bool canStepLedges = true, double minimumLedgeWalking = .5, float swimmingBodyDepth = .55f, int standingHeightCells = 2)
        {
            if (standingHeightCells < 1) throw new ArgumentOutOfRangeException(nameof(standingHeightCells));
            StandingHeightCells = standingHeightCells;
            if (((int)allowedKinds & ~(int)TraversalKind.All) != 0 || walkCost <= 0 || doorCost < 0 || heatPenaltyPerDegree < 0
                || !EnvironmentChannelDefinition.Temperature.Contains(safeTemperature)
                || !double.IsFinite(minimumLedgeWalking) || minimumLedgeWalking < 0 || !float.IsFinite(swimmingBodyDepth) || swimmingBodyDepth <= 0 || swimmingBodyDepth >= 1)
                throw new ArgumentOutOfRangeException(nameof(walkCost));
            CanOpenDoors = canOpenDoors; CanSwim = canSwim; AllowedKinds = canSwim && (int)allowedKinds == 15 ? TraversalKind.All : allowedKinds; Access = access;
            WalkCost = walkCost; DoorCost = doorCost; HeatPenaltyPerDegree = heatPenaltyPerDegree; SafeTemperature = safeTemperature;
            CanStepLedges = canStepLedges; MinimumLedgeWalking = minimumLedgeWalking; SwimmingBodyDepth = swimmingBodyDepth;

            int limitCount = environmentLimits?.Count ?? 0;
            limits = limitCount == 0 ? Array.Empty<TraversalLimit>() : new TraversalLimit[limitCount];
            for (int i = 0; i < limitCount; i++)
                limits[i] = environmentLimits[i] ?? throw new ArgumentException("Null traversal limit.", nameof(environmentLimits));

            // Translate the original heat option once when constructing the mover's policy.
            int extra = environmentCosts?.Count ?? 0;
            int offset = heatPenaltyPerDegree > 0 ? 1 : 0;
            costBands = extra + offset == 0 ? Array.Empty<TraversalCostBand>() : new TraversalCostBand[extra + offset];
            if (offset != 0)
                costBands[0] = new TraversalCostBand(EnvironmentChannels.Temperature, float.NegativeInfinity, safeTemperature, heatPenaltyPerDegree);
            for (int i = 0; i < extra; i++)
                costBands[offset + i] = environmentCosts[i] ?? throw new ArgumentException("Null traversal cost band.", nameof(environmentCosts));
        }
    }
}
