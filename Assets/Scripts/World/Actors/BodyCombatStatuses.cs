using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;

namespace DungeonStory.World.Residents
{
    public readonly struct CombatStatusSnapshot
    {
        public string Id { get; }
        public string Label { get; }
        public double Amount { get; }
        public double Remaining { get; }
        public double Maximum { get; }
        public double Duration { get; }
        internal CombatStatusSnapshot(string id, string label, double amount, double remaining, double maximum = 1, double duration = 1)
        { Id = id; Label = label; Amount = amount; Remaining = remaining; Maximum = maximum; Duration = duration; }
    }

    [Serializable]
    public sealed class SavedCombatStatus
    {
        public string definition, source;
        public double amount, remaining, periodicElapsed;
    }

    internal sealed partial class ResidentBody
    {
        private sealed class StatusEntry
        {
            internal CombatStatusDefinition Definition;
            internal string Source;
            internal double Amount, Remaining, PeriodicElapsed;
        }
        private IReadOnlyDictionary<string, CombatStatusDefinition> statusDefinitions;
        private List<StatusEntry> combatStatuses;
        internal bool HasKeywordStatuses => combatStatuses?.Count > 0;
        internal bool CombatActionsBlocked
        {
            get
            {
                if (combatStatuses != null) foreach (var entry in combatStatuses)
                    if (entry.Definition.BlocksActions) return true;
                return false;
            }
        }
        internal void BindCombatStatuses(IReadOnlyDictionary<string, CombatStatusDefinition> definitions) => statusDefinitions = definitions;
        private StatusEntry FindStatus(string id)
        {
            if (combatStatuses != null) foreach (var entry in combatStatuses) if (entry.Definition.Id == id) return entry;
            return null;
        }
        internal double ReadCombatStatus(string id) => FindStatus(id)?.Amount ?? 0;
        internal void CollectCombatStatuses(List<CombatStatusSnapshot> output)
        {
            if (combatStatuses == null) return;
            foreach (var entry in combatStatuses)
                output.Add(new CombatStatusSnapshot(entry.Definition.Id, entry.Definition.Label,
                    entry.Amount, entry.Remaining, entry.Definition.Maximum, entry.Definition.Seconds));
        }
        internal double CombatStatusRemaining(string id) => FindStatus(id)?.Remaining ?? 0;
        internal bool CanBleed => Plan.Physiology != null;
        internal bool ApplyCombatBloodLoss(double fraction)
        {
            if (!CanBleed || !double.IsFinite(fraction) || fraction < 0) return false;
            bloodLoss = Math.Min(1, bloodLoss + fraction); UpdateVitals(); CapacityRevision++;
            return true;
        }
        internal double ReadCombatFactor(CombatFactor factor)
        {
            double value = factor switch
            {
                CombatFactor.Movement when haste > 0 => 1.5,
                CombatFactor.AttackSpeed when haste > 0 || frenzy > 0 => 1.5,
                CombatFactor.DamageTaken when frenzy > 0 || concealment > 0 => 0.5,
                _ => 1
            };
            if (combatStatuses != null) foreach (var entry in combatStatuses)
                for (int i = 0; i < entry.Definition.Modifiers.Count; i++)
                {
                    var modifier = entry.Definition.Modifiers[i];
                    if (modifier.Factor == factor) value *= modifier.At(entry.Amount);
                }
            if (!double.IsFinite(value)) throw new InvalidOperationException("Combat factor overflow on " + Id);
            return value;
        }
        internal bool ImmuneTo(string id) => combatImmunitySeconds > 0 && immuneStatus == id;
        internal bool AddCombatStatus(string id, double amount, string source)
        {
            if (!double.IsFinite(amount) || amount <= 0 || statusDefinitions == null || !statusDefinitions.TryGetValue(id, out var definition)) return false;
            var entry = FindStatus(id);
            if (entry == null)
            {
                combatStatuses ??= new();
                entry = new StatusEntry { Definition = definition, Source = source, Amount = Math.Min(amount, definition.Maximum), Remaining = definition.Seconds };
                combatStatuses.Add(entry);
            }
            else
            {
                double next = definition.Stacking switch
                {
                    StatusStacking.Add => entry.Amount + Math.Min(amount, definition.Maximum),
                    StatusStacking.Maximum => Math.Max(entry.Amount, amount),
                    StatusStacking.Replace => amount,
                    _ => throw new InvalidOperationException("Unregistered stacking operation.")
                };
                double remaining = definition.Duration switch
                {
                    StatusDuration.Refresh => definition.Seconds,
                    StatusDuration.Extend => entry.Remaining + definition.Seconds,
                    StatusDuration.Preserve => entry.Remaining,
                    _ => throw new InvalidOperationException("Unregistered status duration operation.")
                };
                if (!double.IsFinite(remaining)) return false;
                entry.Amount = Math.Min(definition.Maximum, next); entry.Remaining = remaining; entry.Source = source;
            }
            CapacityRevision++;
            return true;
        }
        internal bool ConsumeCombatStatuses(IReadOnlyList<CombatStatusCost> costs)
        {
            if (costs == null) throw new ArgumentNullException(nameof(costs));
            // Validate the whole claim before touching the first state, including duplicate keys.
            for (int i = 0; i < costs.Count; i++)
            {
                var cost = costs[i];
                if (cost.Status == null || !double.IsFinite(cost.Amount) || cost.Amount <= 0) return false;
                for (int j = 0; j < i; j++) if (costs[j].Status == cost.Status) return false;
                if (ReadCombatStatus(cost.Status) < cost.Amount) return false;
            }
            for (int i = 0; i < costs.Count; i++)
            {
                var cost = costs[i];
                var entry = FindStatus(cost.Status); entry.Amount -= cost.Amount;
                if (entry.Amount <= 0) combatStatuses.Remove(entry);
            }
            if (costs.Count > 0) CapacityRevision++;
            return true;
        }
        internal void AdvanceCombatStatuses(double seconds, List<CombatEvent> events)
        {
            if (!HasKeywordStatuses || seconds == 0) return;
            bool changed = false;
            for (int i = combatStatuses.Count - 1; i >= 0; i--)
            {
                var entry = combatStatuses[i];
                double elapsed = Math.Min(seconds, entry.Remaining);
                double before = entry.Amount;
                double interval = entry.Definition.Interval;
                if (interval > 0)
                {
                    double previous = entry.PeriodicElapsed;
                    double total = previous + elapsed;
                    // Count ticks before producing outputs. Integer iteration cannot stall when
                    // subtracting an interval smaller than the floating-point spacing of total.
                    double ticks = Math.Floor(total / interval);
                    if (!double.IsFinite(total) || !double.IsFinite(ticks) || ticks > int.MaxValue - events.Count)
                        throw new OverflowException("Combat status tick output exceeds the event buffer: " + entry.Definition.Id);
                    for (int tick = 0; tick < (int)ticks; tick++)
                    {
                        double offset = (tick + 1d) * interval - previous;
                        double dose = Math.Max(0, before - entry.Definition.DecayPerSecond * offset);
                        if (dose > 0) events.Add(new CombatEvent(CombatEventKind.Interval, entry.Definition.Id, entry.Source, Id, dose));
                    }
                    total %= interval;
                    entry.PeriodicElapsed = total;
                }
                entry.Remaining = Math.Max(0, entry.Remaining - elapsed);
                entry.Amount = Math.Max(0, before - entry.Definition.DecayPerSecond * elapsed);
                changed |= entry.Amount != before;
                if (entry.Remaining == 0 || entry.Amount == 0)
                {
                    events.Add(new CombatEvent(CombatEventKind.Expired, entry.Definition.Id, entry.Source, Id, before));
                    combatStatuses.RemoveAt(i);
                    changed = true;
                }
            }
            if (changed) CapacityRevision++;
        }
        private SavedCombatStatus[] CaptureCombatStatuses()
        {
            if (!HasKeywordStatuses) return null;
            var result = new SavedCombatStatus[combatStatuses.Count];
            for (int i = 0; i < result.Length; i++)
            {
                var entry = combatStatuses[i];
                result[i] = new SavedCombatStatus { definition = entry.Definition.Id, source = entry.Source,
                    amount = entry.Amount, remaining = entry.Remaining, periodicElapsed = entry.PeriodicElapsed };
            }
            return result;
        }
        private void RestoreCombatStatuses(SavedCombatStatus[] saved)
        {
            if (saved == null || saved.Length == 0) return;
            var candidate = new List<StatusEntry>(saved.Length); var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in saved)
            {
                if (entry == null || entry.definition == null || statusDefinitions == null ||
                    !statusDefinitions.TryGetValue(entry.definition, out var definition) || !keys.Add(entry.definition) ||
                    !double.IsFinite(entry.amount) || entry.amount <= 0 || entry.amount > definition.Maximum ||
                    !double.IsFinite(entry.remaining) || entry.remaining <= 0 ||
                    !double.IsFinite(entry.periodicElapsed) || entry.periodicElapsed < 0 ||
                    (definition.Interval == 0 ? entry.periodicElapsed != 0 : entry.periodicElapsed >= definition.Interval))
                    throw new ArgumentException("Invalid saved combat keyword on " + Id + ": " + entry?.definition);
                candidate.Add(new StatusEntry { Definition = definition, Source = entry.source, Amount = entry.amount,
                    Remaining = entry.remaining, PeriodicElapsed = entry.periodicElapsed });
            }
            combatStatuses = candidate; CapacityRevision++;
        }
    }

    public sealed partial class ResidentBodySystem
    {
        private IReadOnlyDictionary<string, CombatStatusDefinition> combatStatusDefinitions;
        private Action<CombatEvent> combatStatusEvents;
        private readonly List<CombatEvent> pendingStatusEvents = new();
        public void ConfigureCombatStatuses(CombatStatusDefinition[] definitions, Action<CombatEvent> events)
        {
            if (combatStatusEvents != null || population.HasActors || definitions == null || events == null)
                throw new InvalidOperationException("Configure combat statuses before creating bodies.");
            var index = new Dictionary<string, CombatStatusDefinition>(StringComparer.Ordinal);
            foreach (var definition in definitions)
                if (definition == null || !index.TryAdd(definition.Id, definition)) throw new ArgumentException("Missing or duplicate combat status definition.");
            combatStatusDefinitions = index; combatStatusEvents = events;
        }
        public double ReadCombatStatus(string actor, string status) => AttachmentBody(actor)?.ReadCombatStatus(status) ?? 0;
        /// <summary>Replaces the caller's buffer with detached values for the actor's active states.</summary>
        public void CollectCombatStatuses(string actor, List<CombatStatusSnapshot> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            output.Clear(); AttachmentBody(actor)?.CollectCombatStatuses(output);
        }
        public double ReadCombatFactor(string actor, CombatFactor factor) => AttachmentBody(actor)?.ReadCombatFactor(factor) ?? 1;
        public bool AreCombatActionsBlocked(string actor) => AttachmentBody(actor)?.CombatActionsBlocked == true;
        public bool TryReadBodyMass(string actor, out double kilograms)
        { var body = AttachmentBody(actor); kilograms = body?.Plan.MassKilograms ?? 0; return body != null; }
        public bool CanApplyCombatBloodLoss(string actor) => AttachmentBody(actor)?.CanBleed == true;
        public bool TryApplyCombatBloodLoss(string actor, double fraction)
        {
            var body = AttachmentBody(actor);
            if (body == null || !body.ApplyCombatBloodLoss(fraction)) return false;
            TrackRecovery(body); return true;
        }
        public bool CanAddCombatStatus(string actor, string status, double amount) =>
            AttachmentBody(actor) != null && combatStatusDefinitions != null && status != null &&
            combatStatusDefinitions.TryGetValue(status, out var definition) && double.IsFinite(amount) && amount > 0 &&
            (definition.Duration != StatusDuration.Extend || double.IsFinite(definition.Seconds + ReadStatusRemaining(actor, status)));
        private double ReadStatusRemaining(string actor, string status) => AttachmentBody(actor)?.CombatStatusRemaining(status) ?? 0;
        public bool TryAddCombatStatus(string actor, string status, double amount, string source = null)
        {
            var body = AttachmentBody(actor);
            if (body == null) return false;
            if (body.ImmuneTo(status)) return true;
            if (!body.AddCombatStatus(status, amount, source)) return false;
            TrackRecovery(body);
            combatStatusEvents?.Invoke(new CombatEvent(CombatEventKind.StatusApplied, status, source, actor, amount));
            return true;
        }
        public bool TryConsumeCombatStatuses(string actor, IReadOnlyList<CombatStatusCost> costs) => AttachmentBody(actor)?.ConsumeCombatStatuses(costs) == true;
        private void FlushCombatStatusEvents()
        {
            try { foreach (var fact in pendingStatusEvents) combatStatusEvents?.Invoke(fact); }
            finally { pendingStatusEvents.Clear(); }
        }
    }
}
