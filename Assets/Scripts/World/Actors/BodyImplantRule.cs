using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public sealed class BodyImplantRule
    {
        internal readonly string Id, Label, Capacity;
        internal readonly double Factor;
        internal readonly bool Replacement;
        internal BodyGraftRule Graft { get; }
        internal ImplantActivationRule Activation { get; }
        private readonly string[] slots;

        public BodyImplantRule(string id, string label, string[] compatibleSlots, bool replacesMissing,
            string capacity, double outputFactor, BodyGraftRule graft = null, ImplantActivationRule activation = null)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(capacity) ||
                compatibleSlots == null || compatibleSlots.Length == 0 || !double.IsFinite(outputFactor) || outputFactor <= 0)
                throw new ArgumentException("Invalid body implant: " + id);
            Id = id; Label = label; Capacity = capacity; Replacement = replacesMissing; Factor = outputFactor;
            if (graft != null && !replacesMissing) throw new ArgumentException("Biological tissue must replace a missing attachment: " + id);
            Graft = graft;
            if (activation != null && (graft != null || replacesMissing || outputFactor != 1))
                throw new ArgumentException("Activated augmentation must preserve the original tissue and passive capacity: " + id);
            Activation = activation;
            slots = (string[])compatibleSlots.Clone();
        }

        internal bool Fits(string slot) => Array.IndexOf(slots, slot) >= 0;

        internal static BodyImplantRule[] Bind(BodyPlan plan, BodyImplantRule[] definitions)
        {
            if (definitions == null || definitions.Length == 0) return Array.Empty<BodyImplantRule>();
            var result = (BodyImplantRule[])definitions.Clone();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var profiles = new Dictionary<string, BodyExposureProfile>(StringComparer.Ordinal);
            foreach (var rule in result)
            {
                int col = plan.FindCapacity(rule?.Capacity);
                if (col < 0 || !ids.Add(rule.Id)) throw new ArgumentException("Invalid or repeated implant on " + plan.Id);
                rule.Activation?.Validate(plan);
                if (rule.Activation != null)
                {
                    var profile = rule.Activation.Profile;
                    if (profiles.TryGetValue(profile.Id, out var prior) && !profile.Equivalent(prior))
                        throw new ArgumentException("Conflicting implant exposure profile: " + profile.Id);
                    profiles[profile.Id] = profile;
                }
                var compatible = new HashSet<string>(StringComparer.Ordinal);
                foreach (string slotId in rule.slots)
                {
                    int slot = plan.FindSlot(slotId);
                    if (slot < 0 || plan.Weight(slot, col) <= 0 || !compatible.Add(slotId))
                        throw new ArgumentException("Incompatible implant target: " + rule.Id + "/" + slotId);
                    if (rule.Graft != null)
                        for (int child = 0; child < plan.PartCount; child++)
                            if (plan.Parent(child) == slot) throw new ArgumentException("An individual organ must be an anatomical leaf: " + slotId);
                }
            }
            return result;
        }
    }

    [Serializable] public sealed class SavedBodyImplant
    {
        public string slot, implant;
        public bool active;
        public int suppressionReason;
    }

    internal sealed partial class ResidentBody
    {
        private BodyImplantRule[] implants;

        private double SlotContribution(int slot, int column)
        {
            double effective = effectiveHealth == null ? Health(slot) : effectiveHealth[slot];
            if (effective > 0 && splintedParts?.Contains(slot) == true)
                effective += Math.Max(0, TissueMaximum(slot) - Health(slot)) * Plan.SplintSupport(slot);
            return Plan.Weight(slot, column) * Math.Max(0, effective) / Plan.Maximum(slot);
        }

        private double ComputePartCapacity(int column, bool pregnancyRisk = false, BodyCapacityTrace trace = null)
        {
            double systemic = 1;
            bool local = false;
            if (illnesses != null)
                foreach (var state in illnesses)
                {
                    if (!state.Active || state.Rule.Column != column) continue;
                    if (pregnancyRisk && Plan.Health?.IsPregnancyCondition(state.Rule.Id) == true) continue;
                    if (state.Rule.Local) local = true;
                    else systemic *= trace == null ? state.Rule.Factor : trace.Modify(state.Rule.Label, state.Rule.Factor);
                }
            if (implants == null && !local && splintedParts == null) return systemic * Plan.ComputeCapacity(column, effectiveHealth ?? health, trace);
            // Recompute only on an implant-bearing body. Each device scales its own slot's residual output.
            // A species may have redundant organs; apply the normal capacity ceiling before the augmentation bonus.
            double output = SumOutputs(Plan.ContributingSlots(column), Plan.CapacityBaseline(column), column, local, trace, false);
            var factors = Plan.FactorSlots(column);
            if (!factors.IsEmpty) output *= SumOutputs(factors, 1, column, local, trace, true);
            return output * systemic;
        }

        private double SumOutputs(ReadOnlySpan<int> slots, double baseline, int column, bool local, BodyCapacityTrace trace = null, bool isFactor = false)
        {
            double unboosted = 0, bonus = 0;
            foreach (int slot in slots)
            {
                double contribution = SlotContribution(slot, column) / baseline;
                bool hasLocalIllness = false;
                if (local && contribution > 0)
                    foreach (var state in illnesses)
                        if (state.Active && state.Slot == slot && state.Rule.Local && state.Rule.Column == column)
                        {
                            hasLocalIllness = true;
                            contribution *= state.Rule.Factor;
                        }
                double effectiveContribution = contribution;
                var device = implants?[slot];
                if (device != null && device.Capacity == Plan.CapacityId(column))
                {
                    if (device.Factor <= 1) contribution *= device.Factor;
                    else bonus += contribution * (device.Factor - 1);
                }
                if (trace != null)
                {
                    bool applied = device != null && device.Capacity == Plan.CapacityId(column);
                    if (applied) effectiveContribution *= device.Factor;
                    trace.Parts.Add(new BodyCapacityPart(Plan.Label(slot), Plan.Weight(slot, column) / baseline,
                        effectiveContribution, isFactor, Health(slot) < Plan.Maximum(slot), applied ? device.Label : null, hasLocalIllness));
                }
                unboosted += contribution;
            }
            return Math.Min(1, unboosted) + bonus;
        }

        internal bool CanInstall(int slot, string implant, out BodyImplantRule rule, bool biological = false,
            bool initialReplacement = false)
        {
            rule = null;
            if (slot < 0 || implants?[slot] != null) return false;
            foreach (var candidate in Plan.Implants)
            {
                if (candidate.Id != implant || !candidate.Fits(Plan.SlotId(slot))) continue;
                if ((candidate.Graft != null) != biological) return false;
                // A pre-fitted replacement starts intact, without an amputation, bleeding or surgery event.
                if (initialReplacement)
                {
                    if (!candidate.Replacement || Health(slot) != Plan.Maximum(slot)) return false;
                }
                else if (candidate.Replacement ? Health(slot) >= 0 : Health(slot) <= 0) return false;
                int parent = Plan.Parent(slot);
                if (parent >= 0 && Health(parent) <= 0) return false;
                rule = candidate;
                return true;
            }
            return false;
        }

        internal bool TryInstall(int slot, string implant, bool initialReplacement = false)
        {
            if (!CanInstall(slot, implant, out var rule, initialReplacement: initialReplacement)) return false;
            BeginChange();
            ClearDressing(slot);
            ClearSplint(slot);
            if (rule.Replacement) health[slot] = Plan.Maximum(slot);
            (implants ??= new BodyImplantRule[Plan.PartCount])[slot] = rule;
            if (rule.Activation != null) (augmentations ??= new BodyAugmentations(Plan)).Installed(slot, rule);
            RefreshSlot(slot);
            return true;
        }

        private void RemoveSeveredImplants()
        {
            if (implants == null) return;
            bool any = false;
            for (int slot = 0; slot < implants.Length; slot++)
            {
                if (Health(slot) < 0) implants[slot] = null;
                any |= implants[slot] != null;
            }
            if (!any) implants = null;
        }

        private SavedBodyImplant[] CaptureImplants()
        {
            if (implants == null) return null;
            var result = new List<SavedBodyImplant>();
            for (int i = 0; i < implants.Length; i++)
                if (implants[i] != null) result.Add(new SavedBodyImplant { slot = Plan.SlotId(i), implant = implants[i].Id,
                    active = augmentations?.Active(i) == true,
                    suppressionReason = implants[i].Activation == null ? 0 : (int)(augmentations?.Reason(i) ?? ImplantSuppressionReason.Manual) });
            return result.ToArray();
        }

        private void RestoreImplants(SavedBodyImplant[] rows)
        {
            if (rows == null || rows.Length == 0) return;
            foreach (var row in rows)
            {
                int slot = Plan.FindSlot(row?.slot);
                var rule = Array.Find(Plan.Implants, r => r.Id == row?.implant);
                if (rule == null || slot < 0 || !rule.Fits(row.slot) || Health(slot) < 0 || implants?[slot] != null)
                    throw new ArgumentException("Invalid saved implant: " + row?.implant + "/" + row?.slot);
                BeginChange();
                (implants ??= new BodyImplantRule[Plan.PartCount])[slot] = rule;
            }
            for (int c = 0; c < capacities.Length; c++) capacities[c] = ComputePartCapacity(c);
        }
    }
}
