using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public enum ImplantSuppressionReason { None, Manual, HostCondition, BurdenLimit }

    public readonly struct ImplantActivationSnapshot
    {
        public string ImplantLabel { get; }
        public string ProfileId { get; }
        public bool Active { get; }
        public bool CanOpen { get; }
        public bool Locked { get; }
        public double Burden { get; }
        public double Warning { get; }
        public double Limit { get; }
        public ImplantSuppressionReason Reason { get; }
        internal ImplantActivationSnapshot(BodyImplantRule implant, bool active, bool canOpen, ImplantSuppressionReason reason, BodyExposureSnapshot exposure)
        {
            ImplantLabel = implant.Label; ProfileId = exposure.ProfileId; Active = active; CanOpen = canOpen; Reason = reason;
            Burden = exposure.Burden; Locked = exposure.Locked; Warning = exposure.Warning; Limit = exposure.Limit;
        }
    }
    public readonly struct BodyExposureSnapshot
    {
        public string ProfileId { get; }
        public string Label { get; }
        public double Burden { get; }
        public bool Locked { get; }
        public double Warning { get; }
        public double Limit { get; }
        internal BodyExposureSnapshot(BodyExposureProfile profile, double burden, bool locked)
        { ProfileId = profile.Id; Label = profile.Label; Burden = burden; Locked = locked; Warning = profile.Warning; Limit = profile.Stop; }
    }
    [Serializable] public sealed class SavedImplantExposure
    {
        public string profile;
        public double burden;
        public bool locked, warned;
    }

    // Per-person activation and its lasting exposure share one owner. Definitions remain shared.
    internal sealed class BodyAugmentations
    {
        private sealed class Exposure
        {
            internal readonly BodyExposureProfile Rule;
            internal readonly double[] Gains;
            internal readonly int[] Columns;
            internal double Burden, Rate;
            internal bool Locked, Warned, PendingWarning, PendingStop;
            internal Exposure(BodyPlan plan, BodyExposureProfile rule)
            {
                Rule = rule; Gains = new double[plan.CapacityCount]; Columns = new int[rule.Symptoms.Length];
                for (int i = 0; i < Columns.Length; i++) Columns[i] = plan.FindCapacity(rule.Symptoms[i].Capacity);
            }
            internal BodyExposureSnapshot Snapshot => new(Rule, Burden, Locked);
        }
        private readonly BodyPlan plan;
        private readonly Exposure[] exposures;
        private readonly Dictionary<string, int> profiles = new(StringComparer.Ordinal);
        private readonly Dictionary<BodyImplantRule, int[]> effectColumns = new();
        private readonly bool[] active, pendingHost;
        private readonly ImplantSuppressionReason[] reasons;
        private readonly BodyImplantRule[] installed;
        private readonly double[] factors;
        private bool pendingRecords;

        internal BodyAugmentations(BodyPlan plan)
        {
            this.plan = plan;
            var groups = new List<Exposure>();
            foreach (var implant in plan.Implants)
            {
                var rule = implant.Activation;
                if (rule == null) continue;
                if (!profiles.ContainsKey(rule.Profile.Id))
                { profiles.Add(rule.Profile.Id, groups.Count); groups.Add(new Exposure(plan, rule.Profile)); }
                var columns = new int[rule.Effects.Length];
                for (int i = 0; i < columns.Length; i++) columns[i] = plan.FindCapacity(rule.Effects[i].Capacity);
                effectColumns.Add(implant, columns);
            }
            exposures = groups.ToArray(); active = new bool[plan.PartCount]; pendingHost = new bool[plan.PartCount];
            installed = new BodyImplantRule[plan.PartCount]; reasons = new ImplantSuppressionReason[plan.PartCount];
            factors = new double[plan.CapacityCount]; Array.Fill(factors, 1);
        }
        internal double Factor(int column) => factors[column];
        internal bool Active(int slot) => slot >= 0 && active[slot];
        internal ImplantSuppressionReason Reason(int slot) => reasons[slot];
        internal bool HasWork
        {
            get { if (pendingRecords) return true; foreach (var e in exposures) if (e.Burden > 0 || e.Rate > 0) return true; return false; }
        }
        internal bool HasState
        {
            get { foreach (var e in exposures) if (e.Burden > 0 || e.Locked) return true; return false; }
        }
        internal int ExposureCount
        {
            get { int count = 0; foreach (var e in exposures) if (e.Burden > 0 || e.Locked || e.Rate > 0) count++; return count; }
        }
        internal bool TryReadExposure(int index, out BodyExposureSnapshot snapshot)
        {
            snapshot = default;
            if (index < 0) return false;
            foreach (var e in exposures)
                if (e.Burden > 0 || e.Locked || e.Rate > 0)
                { if (index-- == 0) { snapshot = e.Snapshot; return true; } }
            return false;
        }
        internal BodyExposureSnapshot ExposureFor(BodyImplantRule implant) => exposures[profiles[implant.Activation.Profile.Id]].Snapshot;
        internal bool Locked(BodyImplantRule implant) => exposures[profiles[implant.Activation.Profile.Id]].Locked;
        internal void Installed(int slot, BodyImplantRule implant)
        {
            installed[slot] = implant; active[slot] = false; reasons[slot] = ImplantSuppressionReason.Manual;
            Rebuild();
        }
        internal void Change(int slot, bool enabled)
        {
            active[slot] = enabled; reasons[slot] = enabled ? ImplantSuppressionReason.None : ImplantSuppressionReason.Manual;
            Rebuild();
        }
        // Called after anatomical/vital changes, including damage during the current world tick.
        internal bool Reconcile(BodyImplantRule[] current, double[] health, bool conscious)
        {
            bool changed = false;
            for (int slot = 0; slot < installed.Length; slot++)
            {
                var implant = installed[slot];
                if (implant == null) continue;
                if (current?[slot] != implant)
                { installed[slot] = null; active[slot] = false; reasons[slot] = ImplantSuppressionReason.Manual; changed = true; continue; }
                double fraction = health == null ? 1 : Math.Max(0, health[slot]) / plan.Maximum(slot);
                if (active[slot] && (!conscious || fraction < implant.Activation.MinimumFunction))
                {
                    active[slot] = false; reasons[slot] = ImplantSuppressionReason.HostCondition;
                    pendingHost[slot] = true; pendingRecords = true; changed = true;
                }
            }
            if (changed) Rebuild();
            return changed;
        }
        internal bool Advance(double seconds, string actor, Action<string, string> record)
        {
            bool changed = false;
            foreach (var e in exposures)
            {
                double old = e.Burden;
                if (e.Rate > 0)
                {
                    double duration = Math.Min(seconds, Math.Max(0, (e.Rule.Stop - old) / e.Rate));
                    e.Burden = Math.Min(e.Rule.Stop, old + duration * e.Rate);
                    if (!e.Warned && e.Burden >= e.Rule.Warning)
                    { e.Warned = true; e.PendingWarning = true; }
                    if (duration < seconds || e.Burden >= e.Rule.Stop - 1e-9)
                    {
                        e.Burden = e.Rule.Stop; e.Locked = true; e.PendingStop = true;
                        for (int slot = 0; slot < installed.Length; slot++)
                            if (active[slot] && installed[slot].Activation.Profile.Id == e.Rule.Id)
                            { active[slot] = false; reasons[slot] = ImplantSuppressionReason.BurdenLimit; }
                        // Only the time after protection stopped the group can recover.
                        e.Burden = Math.Max(0, e.Burden - Math.Max(0, seconds - duration) * e.Rule.Recovery);
                        changed = true;
                    }
                }
                else e.Burden = Math.Max(0, old - seconds * e.Rule.Recovery);
                SettleThresholds(e);
                // Burden in the safe range changes no capacity. Keep downstream performance caches valid.
                changed |= old != e.Burden && (old > e.Rule.Warning || e.Burden > e.Rule.Warning);
            }
            if (changed) Rebuild();
            FlushRecords(actor, record);
            return changed;
        }
        private static void SettleThresholds(Exposure e)
        {
            if (e.Burden <= e.Rule.Unlock) e.Locked = false;
            if (e.Burden == 0 || e.Burden < e.Rule.WarningReset) e.Warned = false;
        }
        internal bool CanRelieve(string profile, double minimum, double amount) =>
            profile != null && double.IsFinite(minimum) && minimum > 0 && double.IsFinite(amount) && amount > 0 &&
            profiles.TryGetValue(profile, out int i) && exposures[i].Rate == 0 && exposures[i].Burden >= minimum;
        internal string Relieve(string profile, double amount)
        {
            var e = exposures[profiles[profile]];
            e.Burden = Math.Max(0, e.Burden - amount); SettleThresholds(e); Rebuild(); return e.Rule.Label;
        }
        private void Rebuild()
        {
            Array.Fill(factors, 1);
            foreach (var e in exposures) { e.Rate = 0; Array.Clear(e.Gains, 0, e.Gains.Length); }
            for (int slot = 0; slot < installed.Length; slot++)
            {
                if (!active[slot]) continue;
                var implant = installed[slot]; var rule = implant.Activation;
                var e = exposures[profiles[rule.Profile.Id]]; e.Rate += rule.Rate;
                var columns = effectColumns[implant];
                for (int i = 0; i < columns.Length; i++) e.Gains[columns[i]] += rule.Effects[i].Factor - 1;
            }
            foreach (var e in exposures)
            {
                for (int c = 0; c < factors.Length; c++) factors[c] *= Math.Min(e.Rule.MaximumBoost, 1 + e.Gains[c]);
                for (int i = 0; i < e.Columns.Length; i++) factors[e.Columns[i]] *= e.Rule.SymptomFactor(e.Rule.Symptoms[i], e.Burden);
            }
        }
        private void FlushRecords(string actor, Action<string, string> record)
        {
            foreach (var e in exposures)
            {
                if (e.PendingWarning) { record?.Invoke(actor, e.Rule.Label + " · 부담 경고"); e.PendingWarning = false; }
                if (e.PendingStop) { record?.Invoke(actor, e.Rule.Label + " · 한계 도달, 개방 중지"); e.PendingStop = false; }
            }
            for (int slot = 0; slot < pendingHost.Length; slot++)
                if (pendingHost[slot]) { record?.Invoke(actor, plan.Label(slot) + " · 신체 상태로 개방 중지"); pendingHost[slot] = false; }
            pendingRecords = false;
        }
        internal SavedImplantExposure[] Capture()
        {
            var rows = new List<SavedImplantExposure>();
            foreach (var e in exposures)
                if (e.Burden > 0 || e.Locked || e.Warned || e.Rate > 0)
                    rows.Add(new SavedImplantExposure { profile = e.Rule.Id, burden = e.Burden, locked = e.Locked, warned = e.Warned });
            return rows.ToArray();
        }
        internal void Restore(SavedImplantExposure[] rows, SavedBodyImplant[] implants)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (rows != null) foreach (var row in rows)
            {
                if (row?.profile == null || !profiles.TryGetValue(row.profile, out int i) || !seen.Add(row.profile))
                    throw new ArgumentException("Unknown or repeated implant exposure.");
                var e = exposures[i];
                if (!double.IsFinite(row.burden) || row.burden < 0 || row.burden > e.Rule.Stop ||
                    row.locked && row.burden <= e.Rule.Unlock || !row.locked && row.burden >= e.Rule.Stop ||
                    row.warned && (row.burden == 0 || row.burden < e.Rule.WarningReset) || !row.warned && row.burden >= e.Rule.Warning)
                    throw new ArgumentException("Invalid implant exposure state: " + row.profile);
                e.Burden = row.burden; e.Locked = row.locked; e.Warned = row.warned;
            }
            if (implants != null) foreach (var row in implants)
            {
                int slot = plan.FindSlot(row.slot); var implant = installed[slot];
                if (implant == null)
                {
                    if (row.active || row.suppressionReason != 0) throw new ArgumentException("Activation saved on a passive implant.");
                    continue;
                }
                var reason = (ImplantSuppressionReason)row.suppressionReason;
                if (row.suppressionReason < 0 || row.suppressionReason > (int)ImplantSuppressionReason.BurdenLimit ||
                    row.active && (reason != ImplantSuppressionReason.None || Locked(implant) || !seen.Contains(implant.Activation.Profile.Id)))
                    throw new ArgumentException("Invalid saved implant activation: " + row.implant);
                active[slot] = row.active;
                reasons[slot] = !row.active && reason == ImplantSuppressionReason.None ? ImplantSuppressionReason.Manual : reason;
            }
            Rebuild();
        }
    }
}
