using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;

namespace DungeonStory.World.Industry
{
    public enum FacilityPreservationIssueKind { SpoiledFood, CoolingPower, CoolingPath }

    public readonly struct FacilityPreservationIssue : IEquatable<FacilityPreservationIssue>
    {
        public string FacilityId { get; }
        public FacilityPreservationIssueKind Kind { get; }
        public int Units { get; }
        public ThermalTransferStatus ThermalStatus { get; }
        internal FacilityPreservationIssue(string id, FacilityPreservationIssueKind kind, int units = 0,
            ThermalTransferStatus status = ThermalTransferStatus.Unavailable)
        { FacilityId = id; Kind = kind; Units = units; ThermalStatus = status; }
        public bool Equals(FacilityPreservationIssue other) => FacilityId == other.FacilityId &&
            Kind == other.Kind && Units == other.Units && ThermalStatus == other.ThermalStatus;
    }

    // Derived facility conditions only. Inventory and the cooling controller remain the authorities.
    internal sealed class FacilityPreservationIssues
    {
        private readonly List<FacilityPreservationIssue> pending = new();
        private IReadOnlyList<FacilityPreservationIssue> current = Array.Empty<FacilityPreservationIssue>();
        internal IReadOnlyList<FacilityPreservationIssue> Read(IReadOnlyList<FacilityNode> nodes)
        {
            pending.Clear();
            foreach (var node in nodes)
            {
                int spoiled = node.SpoiledUnits;
                if (spoiled > 0) pending.Add(new FacilityPreservationIssue(node.Id, FacilityPreservationIssueKind.SpoiledFood, spoiled));
                if (node.Cooling is not CoolingControlView cooling) continue;
                if (cooling.RequestedPower > 0 && cooling.PowerFraction < 1)
                    pending.Add(new FacilityPreservationIssue(node.Id, FacilityPreservationIssueKind.CoolingPower));
                if (cooling.Status is ThermalTransferStatus.InvalidContact or ThermalTransferStatus.OutdoorIntake or
                    ThermalTransferStatus.SameRoom or ThermalTransferStatus.ExhaustSaturated or ThermalTransferStatus.Unavailable)
                    pending.Add(new FacilityPreservationIssue(node.Id, FacilityPreservationIssueKind.CoolingPath, status: cooling.Status));
            }
            bool same = pending.Count == current.Count;
            for (int i = 0; same && i < pending.Count; i++) same = pending[i].Equals(current[i]);
            if (!same) current = Array.AsReadOnly(pending.ToArray());
            return current;
        }
    }
}
