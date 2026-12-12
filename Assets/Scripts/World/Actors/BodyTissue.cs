using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    // Compatibility is authored by biology definitions, never inferred from a displayed species name.
    public sealed class BodyGraftRule
    {
        private readonly HashSet<string> compatible;
        internal readonly double Accumulation, Recovery, Onset, Damage;
        public BodyGraftRule(string[] compatibleBiologies, double rejectionPerSecond, double recoveryPerSecond,
            double symptomThreshold, double damagePerSecond)
        {
            if (compatibleBiologies == null || compatibleBiologies.Length == 0 ||
                !double.IsFinite(rejectionPerSecond) || rejectionPerSecond < 0 || !double.IsFinite(recoveryPerSecond) || recoveryPerSecond < 0 ||
                !(symptomThreshold > 0 && symptomThreshold < 1) || !double.IsFinite(damagePerSecond) || damagePerSecond < 0)
                throw new ArgumentException("Invalid biological graft policy.");
            compatible = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in compatibleBiologies)
                if (string.IsNullOrWhiteSpace(id) || !compatible.Add(id)) throw new ArgumentException("Missing or duplicate graft biology.");
            Accumulation = rejectionPerSecond; Recovery = recoveryPerSecond; Onset = symptomThreshold; Damage = damagePerSecond;
        }
        internal bool Fits(string biology) => biology != null && compatible.Contains(biology);
    }

    public readonly struct NativeTissueBinding
    {
        internal string Slot { get; }
        internal string Implant { get; }
        public NativeTissueBinding(string slot, string implant)
        {
            if (string.IsNullOrWhiteSpace(slot) || string.IsNullOrWhiteSpace(implant)) throw new ArgumentException("Invalid native tissue binding.");
            Slot = slot; Implant = implant;
        }
    }

    // A detached value crosses Medicine's item handoff. Inventory still owns the physical item and freshness.
    public readonly struct TissueMaterial
    {
        public string Identity { get; }
        public string Implant { get; }
        public string Donor { get; }
        public string Biology { get; }
        public double Health { get; }
        public double PermanentLoss { get; }
        public TissueMaterial(string identity, string implant, string donor, string biology, double health, double permanentLoss)
        {
            if (string.IsNullOrWhiteSpace(identity) || string.IsNullOrWhiteSpace(implant) || string.IsNullOrWhiteSpace(donor) || string.IsNullOrWhiteSpace(biology) ||
                !(health >= 0 && health <= 1) || !(permanentLoss >= 0 && permanentLoss <= 1) || health + permanentLoss > 1 + 1e-9)
                throw new ArgumentException("Invalid tissue identity or condition.");
            Identity = identity; Implant = implant; Donor = donor; Biology = biology;
            Health = health; PermanentLoss = permanentLoss;
        }
    }

    public readonly struct BodyGraftSnapshot
    {
        public string Slot { get; }
        public string TissueId { get; }
        public string Donor { get; }
        public double Rejection { get; }
        public bool Rejecting { get; }
        internal BodyGraftSnapshot(string slot, TissueMaterial material, double rejection, double onset)
        { Slot = slot; TissueId = material.Identity; Donor = material.Donor; Rejection = rejection; Rejecting = rejection >= onset; }
    }
    [Serializable] public sealed class SavedBodyGraft
    {
        public string slot, tissue, donor, biology;
        public double permanentLoss, rejection;
    }

    public sealed partial class ActorPopulation
    {
        public bool TryReadTissue(string actor, string slot, out TissueMaterial material)
        {
            material = default;
            if (!TryFindParticipant(actor, out var target) || target.Body == null) return false;
            int index = target.Body.Plan.FindSlot(slot);
            if (!target.Body.CanExtractTissue(index)) return false;
            material = target.Body.ReadExtractedTissue(index);
            return true;
        }

        public bool CanExtractTissue(string actor, string slot) => TryFindParticipant(actor, out var target) &&
            target.Body?.CanExtractTissue(target.Body.Plan.FindSlot(slot)) == true;
        public bool CanImplantTissue(string actor, string slot, TissueMaterial material) => TryFindParticipant(actor, out var target) &&
            target.Body?.CanImplantTissue(target.Body.Plan.FindSlot(slot), material) == true;
        public bool TryPrepareTissueRemoval(string actor, string slot, out BodyTissueChange change)
        {
            change = null;
            return TryFindParticipant(actor, out var target) && target.Body != null &&
                BodyTissueChange.TryPrepare(this, target, slot, null, out change);
        }
        public bool TryPrepareTissueImplant(string actor, string slot, TissueMaterial material, out BodyTissueChange change)
        {
            change = null;
            return TryFindParticipant(actor, out var target) && target.Body != null &&
                BodyTissueChange.TryPrepare(this, target, slot, material, out change);
        }
    }
    public sealed partial class ResidentBodySystem
    {
        public void CollectGrafts(string actor, List<BodyGraftSnapshot> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            AttachmentBody(actor)?.CollectGrafts(destination);
        }
    }
}
