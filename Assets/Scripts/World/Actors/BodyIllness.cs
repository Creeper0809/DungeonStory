using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    // Definitions are shared by every member of a species. Progress exists only after exposure.
    public sealed class WoundIllnessRule
    {
        internal readonly string Id, Label, Capacity, Gas, RecoveryFormula;
        internal readonly string IngestedItem;
        internal readonly double IngestionProbability;
        internal readonly double Threshold, Incubation, Recovery, Factor;
        internal readonly bool Local;
        internal readonly bool Contact;
        internal readonly bool Condition;
        internal readonly bool Chronic;
        internal readonly float? BreathingHeight;
        internal bool Environmental => Gas != null || BreathingHeight.HasValue;
        internal readonly int Column;

        public WoundIllnessRule(string id, string label, string affectedCapacity, double woundFraction,
            double incubationSeconds, double recoveryWork, double capacityFactor, string recoveryPerformance = null, bool localWound = false)
            : this(id, label, affectedCapacity, null, woundFraction, incubationSeconds, recoveryWork, capacityFactor, recoveryPerformance, localWound, -1) { }

        public static WoundIllnessRule FromGas(string id, string label, string affectedCapacity, string gasChannel,
            double doseThreshold, double clearancePerSecond, double capacityFactor, string recoveryPerformance = null)
        {
            if (string.IsNullOrWhiteSpace(gasChannel)) throw new ArgumentException("Missing gas channel on " + id);
            return new WoundIllnessRule(id, label, affectedCapacity, gasChannel, doseThreshold, 0, clearancePerSecond, capacityFactor, recoveryPerformance, false, -1);
        }

        public static WoundIllnessRule FromImmersion(string id, string label, string affectedCapacity,
            float breathingHeight, double breathHoldSeconds, double clearancePerSecond, double capacityFactor,
            string recoveryPerformance = null)
        {
            if (!float.IsFinite(breathingHeight) || breathingHeight <= 0) throw new ArgumentOutOfRangeException(nameof(breathingHeight));
            return new WoundIllnessRule(id, label, affectedCapacity, null, breathHoldSeconds, 0,
                clearancePerSecond, capacityFactor, recoveryPerformance, false, -1, breathingHeight);
        }

        public static WoundIllnessRule FromIngestion(string id, string label, string affectedCapacity,
            string itemId, double probabilityPerUnit, double incubationSeconds, double recoveryWork,
            double capacityFactor, string recoveryPerformance = null)
        {
            if (string.IsNullOrWhiteSpace(itemId) || !double.IsFinite(probabilityPerUnit) || probabilityPerUnit < 0 || probabilityPerUnit > 1)
                throw new ArgumentException("Invalid ingestion trigger on " + id);
            return new WoundIllnessRule(id, label, affectedCapacity, null, 1, incubationSeconds,
                recoveryWork, capacityFactor, recoveryPerformance, false, -1, null, itemId, probabilityPerUnit);
        }

        public static WoundIllnessRule FromContact(string id, string label, string affectedCapacity,
            double incubationSeconds, double recoveryWork, double capacityFactor, string recoveryPerformance = null) =>
            new(id, label, affectedCapacity, null, 1, incubationSeconds, recoveryWork, capacityFactor,
                recoveryPerformance, false, -1, contact: true);

        public static WoundIllnessRule FromCondition(string id, string label, string affectedCapacity,
            double recoveryWork, double capacityFactor, string recoveryPerformance = null, bool chronic = false, bool local = false) =>
            new(id, label, affectedCapacity, null, 1, 0, recoveryWork, capacityFactor,
                recoveryPerformance, local, -1, condition: true, chronic: chronic);

        private WoundIllnessRule(string id, string label, string capacity, string gas, double threshold, double incubation,
            double recovery, double factor, string recoveryFormula, bool local, int column, float? breathingHeight = null, string ingestedItem = null, double ingestionProbability = 0, bool contact = false, bool condition = false, bool chronic = false)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(capacity) ||
                !double.IsFinite(threshold) || threshold <= 0 || (gas == null && !breathingHeight.HasValue && threshold > 1) ||
                !double.IsFinite(incubation) || incubation < 0 || !double.IsFinite(recovery) || recovery <= 0 ||
                (chronic && (!condition || recoveryFormula != null)) || (condition && local && !chronic) ||
                !(factor >= 0 && factor < 1)) throw new ArgumentException("Invalid illness definition: " + id);
            Id = id; Label = label; Capacity = capacity; Gas = gas; Threshold = threshold; Incubation = incubation;
            Contact = contact;
            Condition = condition;
            Chronic = chronic;
            Recovery = recovery; Factor = factor; RecoveryFormula = recoveryFormula; Local = local; Column = column; BreathingHeight = breathingHeight; IngestedItem = ingestedItem; IngestionProbability = ingestionProbability;
        }

        internal static WoundIllnessRule[] Bind(BodyPlan plan, WoundIllnessRule[] rules)
        {
            if (rules == null || rules.Length == 0) return Array.Empty<WoundIllnessRule>();
            var result = new WoundIllnessRule[rules.Length];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rules.Length; i++)
            {
                var r = rules[i];
                int column = plan.FindCapacity(r?.Capacity);
                if (column < 0 || !seen.Add(r.Id)) throw new ArgumentException("Invalid or repeated illness on " + plan.Id);
                result[i] = new WoundIllnessRule(r.Id, r.Label, r.Capacity, r.Gas, r.Threshold, r.Incubation,
                    r.Recovery, r.Factor, r.RecoveryFormula, r.Local, column, r.BreathingHeight, r.IngestedItem, r.IngestionProbability, r.Contact, r.Condition, r.Chronic);
            }
            return result;
        }
    }

    public readonly struct IllnessView
    {
        public string Id { get; }
        public string Label { get; }
        public string SourceSlot { get; }
        private readonly ReadOnlyMemory<string> symptomSlots;
        public ReadOnlySpan<string> SymptomSlots => symptomSlots.Span;
        public bool Active { get; }
        public double Progress { get; }
        internal IllnessView(string id, string label, string sourceSlot, bool active, double progress, ReadOnlyMemory<string> symptomSlots)
        {
            Id = id; Label = label; SourceSlot = sourceSlot; Active = active; Progress = progress;
            this.symptomSlots = symptomSlots;
        }
    }

    [Serializable] public sealed class SavedIllness
    {
        public string id, slot;
        public bool active;
        public double progress;
    }

    internal sealed partial class ResidentBody
    {
        private sealed class Illness
        {
            internal WoundIllnessRule Rule;
            internal int Slot;
            internal bool Active, Immersed, Maintained;
            // Incubation seconds, completed recovery work, or retained dose (depending on the definition and stage).
            internal double Progress;
        }
        private List<Illness> illnesses;
        internal int IllnessCount => illnesses?.Count ?? 0;
        internal bool HasIllnessWork
        {
            get
            {
                if (illnesses != null)
                    foreach (var state in illnesses)
                        if (!state.Rule.Chronic) return true;
                return false;
            }
        }

        private bool ValidChronicTarget(WoundIllnessRule rule, int slot, string slotId)
        {
            if (!rule.Local) return string.IsNullOrEmpty(slotId);
            if (slot < 0 || Health(slot) < 0 || MechanicalReplacement(slot) || Plan.Weight(slot, rule.Column) <= 0) return false;
            if (illnesses != null)
                foreach (var existing in illnesses)
                    if (existing.Rule.Chronic && existing.Slot == slot) return false;
            return true;
        }

        internal bool TryStartChronicIllness(string illnessId, string slotId)
        {
            var rule = Plan.Illness(illnessId);
            int slot = Plan.FindSlot(slotId);
            if (rule?.Chronic != true || HasActiveIllness(illnessId) || !ValidChronicTarget(rule, slot, slotId)) return false;
            var state = new Illness { Rule = rule, Slot = slot };
            (illnesses ??= new()).Add(state);
            Activate(state, null);
            return true;
        }

        internal IllnessView ReadIllness(int i)
        {
            var state = illnesses[i];
            return new IllnessView(state.Rule.Id, state.Rule.Label, state.Slot < 0 ? null : Plan.SlotId(state.Slot),
                state.Active, state.Progress, Plan.SymptomSlots(state.Rule.Id, state.Slot));
        }

        private Illness Match(WoundIllnessRule rule, int slot)
        {
            if (illnesses != null)
                foreach (var state in illnesses)
                    if (state.Rule == rule && (!rule.Local || state.Slot == slot)) return state;
            return null;
        }

        private void UpdateWoundIllness(int slot, double previous, double next, bool reopened)
        {
            if (next > previous) { RecheckIncubations(); return; }
            foreach (var rule in Plan.Illnesses)
            {
                if (rule.Environmental || rule.Contact || rule.Condition || rule.IngestedItem != null || (rule.Local && Plan.Weight(slot, rule.Column) <= 0)) continue;
                double boundary = Plan.Maximum(slot) * (1 - rule.Threshold);
                if ((!reopened && previous <= boundary) || next > boundary || Match(rule, slot) != null) continue;
                (illnesses ??= new()).Add(new Illness { Rule = rule, Slot = slot });
            }
        }

        private bool HasWound(int slot, WoundIllnessRule rule) =>
            !IsClosedWound(slot) && !MechanicalReplacement(slot) && Health(slot) >= 0 && Health(slot) <= Plan.Maximum(slot) * (1 - rule.Threshold);

        private void RecheckIncubations()
        {
            for (int i = IllnessCount - 1; i >= 0; i--)
            {
                var state = illnesses[i];
                if (state.Rule.Environmental || state.Rule.Contact || state.Rule.Condition || state.Rule.IngestedItem != null || state.Active || HasWound(state.Slot, state.Rule)) continue;
                int other = -1;
                if (!state.Rule.Local)
                    for (int slot = 0; slot < Plan.PartCount && other < 0; slot++)
                        if (HasWound(slot, state.Rule)) other = slot;
                if (other >= 0) state.Slot = other;
                else illnesses.RemoveAt(i);
            }
            if (IllnessCount == 0) illnesses = null;
        }

        private void RefreshIllnessCapacity(WoundIllnessRule rule)
        {
            BeginChange();
            capacities[rule.Column] = ComputePartCapacity(rule.Column);
            CapacityRevision++;
            UpdateVitals();
        }

        internal void AbsorbGas(string gas, double concentration, double seconds, Action<string,string> record)
        {
            if (concentration <= 0) return;
            foreach (var rule in Plan.Illnesses)
            {
                if (rule.Gas != gas) continue;
                var state = Match(rule, -1);
                if (state == null) (illnesses ??= new()).Add(state = new Illness { Rule = rule, Slot = -1 });
                // Cap retained dose at two symptom thresholds so leaving the hazard has a bounded recovery time.
                state.Progress = Math.Min(2 * rule.Threshold, state.Progress + concentration * seconds);
                if (!state.Active && state.Progress >= rule.Threshold) Activate(state, record);
            }
        }

        internal void AbsorbImmersion(float depth, double seconds, Action<string,string> record)
        {
            foreach (var rule in Plan.Illnesses)
            {
                if (!rule.BreathingHeight.HasValue) continue;
                bool submerged = depth >= rule.BreathingHeight.Value;
                var state = Match(rule, -1);
                if (state == null)
                {
                    if (!submerged) continue;
                    (illnesses ??= new()).Add(state = new Illness { Rule = rule, Slot = -1 });
                }
                state.Immersed = submerged;
                if (!submerged) continue;
                state.Progress = Math.Min(2 * rule.Threshold, state.Progress + seconds);
                if (!state.Active && state.Progress >= rule.Threshold) Activate(state, record);
            }
        }

        private void Activate(Illness state, Action<string,string> record)
        {
            state.Active = true;
            RefreshIllnessCapacity(state.Rule);
            record?.Invoke(Id, state.Rule.Label + " 발병");
        }

        internal void AdvanceIllnesses(double seconds, Func<string,string,double> readRate, Action<string,string> record)
        {
            for (int i = IllnessCount - 1; i >= 0; i--)
            {
                var state = illnesses[i];
                var rule = state.Rule;
                if (rule.Chronic) continue;
                if (state.Maintained) { state.Maintained = false; continue; }
                double elapsed = seconds;
                if (!rule.Environmental && !state.Active)
                {
                    double untilOnset = Math.Max(0, rule.Incubation - state.Progress);
                    if (elapsed + 1e-9 < untilOnset) { state.Progress += elapsed; continue; }
                    elapsed = Math.Max(0, elapsed - untilOnset);
                    state.Progress = 0;
                    Activate(state, record);
                }
                double rate = rule.RecoveryFormula == null ? 1 : readRate(Id, rule.RecoveryFormula);
                if (rule.Contact) rate *= ImmuneResponse;
                if (rule.Environmental)
                {
                    if (state.Immersed) continue;
                    state.Progress = Math.Max(0, state.Progress - rule.Recovery * rate * elapsed);
                    if (state.Progress > 0) continue;
                }
                else
                {
                    state.Progress += rate * elapsed;
                    if (state.Progress + 1e-9 < rule.Recovery) continue;
                }
                ResolveIllness(i, record);
            }
        }

        private void ResolveIllness(int index, Action<string,string> record)
        {
            var state = illnesses[index];
            illnesses.RemoveAt(index);
            if (illnesses.Count == 0) illnesses = null;
            if (!state.Active) return;
            if (state.Rule.Contact) (immunity ??= new BodyImmunity(Plan.Health)).Recovered(state.Rule.Id);
            RefreshIllnessCapacity(state.Rule);
            record?.Invoke(Id, state.Rule.Label + " 회복");
        }

        private SavedIllness[] CaptureIllnesses()
        {
            if (illnesses == null) return null;
            var rows = new SavedIllness[illnesses.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var state = illnesses[i];
                rows[i] = new SavedIllness { id = state.Rule.Id, slot = state.Slot < 0 ? null : Plan.SlotId(state.Slot),
                    active = state.Active, progress = state.Progress };
            }
            return rows;
        }

        private void RestoreIllnesses(SavedIllness[] rows)
        {
            if (rows == null || rows.Length == 0) return;
            foreach (var row in rows)
            {
                var rule = Array.Find(Plan.Illnesses, r => r.Id == row?.id);
                int slot = Plan.FindSlot(row?.slot);
                if (rule == null || !double.IsFinite(row.progress) || row.progress < 0 || Match(rule, slot) != null)
                    throw new ArgumentException("Invalid saved illness: " + row?.id);
                bool valid = rule.Chronic
                    ? row.active && row.progress == 0 && !HasActiveIllness(rule.Id) && ValidChronicTarget(rule, slot, row.slot)
                    : rule.IngestedItem != null || rule.Contact || rule.Condition
                    ? string.IsNullOrEmpty(row.slot) && (row.active ? row.progress < rule.Recovery : row.progress <= rule.Incubation)
                    : !rule.Environmental
                    ? slot >= 0 && (!rule.Local || Health(slot) >= 0 && Plan.Weight(slot, rule.Column) > 0) &&
                      (row.active ? row.progress < rule.Recovery : HasWound(slot, rule) && row.progress <= rule.Incubation)
                    : string.IsNullOrEmpty(row.slot) && row.progress > 0 && row.progress <= 2 * rule.Threshold &&
                      (row.active || row.progress < rule.Threshold);
                if (!valid) throw new ArgumentException("Invalid illness progress: " + rule.Id);
                if (rule.Condition && !row.active) throw new ArgumentException("A clinical condition must have begun before it can be saved: " + rule.Id);
                (illnesses ??= new()).Add(new Illness { Rule = rule, Slot = slot, Active = row.active, Progress = row.progress });
                if (row.active)
                {
                    BeginChange();
                    capacities[rule.Column] = ComputePartCapacity(rule.Column);
                }
            }
        }
    }

    public sealed partial class ResidentBodySystem
    {
        private Func<string,string,double> readHealthRate;
        internal Action<string,string> RecordHealthEvent { get; private set; }
        private Func<string,bool> gasPresent;
        private Func<string,CellCoord,double> readGas;
        private string[] healthGases = Array.Empty<string>();
        private double gasSampleTime;

        internal void BindHealthProgress(Func<string,string,double> readRate, Action<string,string> recordHealthEvent,
            Func<string,bool> gasPresent, Func<string,CellCoord,double> readGas)
        {
            if (readHealthRate != null || readRate == null || recordHealthEvent == null || gasPresent == null || readGas == null)
                throw new ArgumentException("Health simulation requires one complete set of world bindings.");
            readHealthRate = readRate; RecordHealthEvent = recordHealthEvent; this.gasPresent = gasPresent; this.readGas = readGas;
        }

        internal bool TryExposeToGas(string actor, string channel, double dose)
        {
            if (string.IsNullOrWhiteSpace(channel) || !double.IsFinite(dose) || dose < 0) return false;
            var body = AttachmentBody(actor); if (body == null) return false;
            body.AbsorbGas(channel, dose, 1, RecordHealthEvent); TrackRecovery(body); return true;
        }
        private void RegisterHealthGases()
        {
            var channels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var plan in definitions.Values)
                foreach (var rule in plan.Illnesses)
                    if (rule.Gas != null) channels.Add(rule.Gas);
            healthGases = new string[channels.Count];
            channels.CopyTo(healthGases);
            Array.Sort(healthGases, StringComparer.Ordinal);
        }

        private void SampleGases(double seconds)
        {
            if (healthGases.Length == 0) return;
            gasSampleTime += seconds;
            if (gasSampleTime + 1e-9 < 1) return;
            double window = gasSampleTime;
            gasSampleTime = 0;
            foreach (string gas in healthGases)
            {
                if (!gasPresent(gas)) continue;
                foreach (var actor in population.Members)
                {
                    var body = actor.Body;
                    if (body == null) continue;
                    double concentration = readGas(gas, actor.Cell);
                    if (concentration <= 0) continue;
                    body.AbsorbGas(gas, concentration, window, RecordHealthEvent);
                    TrackRecovery(body);
                }
            }
        }

        public int GetIllnessCount(string id) => Find(id)?.IllnessCount ?? 0;
        public bool TryReadIllness(string id, int index, out IllnessView illness)
        {
            illness = default;
            var body = Find(id);
            if (body == null || (uint)index >= (uint)body.IllnessCount) return false;
            illness = body.ReadIllness(index);
            return true;
        }
    }
}
