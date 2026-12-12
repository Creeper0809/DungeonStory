using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public sealed class BodyWoundMendingRule
    {
        internal readonly string RecoveryFormula;
        internal readonly double HealthPerSecond;
        public BodyWoundMendingRule(double healthPerSecond, string recoveryFormula)
        {
            if (!double.IsFinite(healthPerSecond) || healthPerSecond <= 0 || string.IsNullOrWhiteSpace(recoveryFormula))
                throw new ArgumentException("Invalid wound recovery rule.");
            HealthPerSecond = healthPerSecond;
            RecoveryFormula = recoveryFormula;
        }
    }

    [Serializable] public sealed class SavedWoundMending
    {
        public string slot;
        public double targetHealth;
    }

    internal sealed partial class ResidentBody
    {
        private sealed class ClosedWound
        {
            internal readonly int Slot;
            internal readonly double Target;
            internal ClosedWound(int slot, double target) { Slot = slot; Target = target; }
        }

        private List<ClosedWound> closedWounds;
        private HashSet<int> dressedWounds;
        private void ClearDressing(int slot)
        {
            if (dressedWounds == null || !dressedWounds.Remove(slot)) return;
            if (dressedWounds.Count == 0) dressedWounds = null;
        }
        private string[] CaptureDressings()
        {
            if (dressedWounds == null) return null;
            var result = new string[dressedWounds.Count]; int i = 0;
            foreach (int slot in dressedWounds) result[i++] = Plan.SlotId(slot);
            Array.Sort(result, StringComparer.Ordinal); return result;
        }
        private void RestoreDressings(string[] slots)
        {
            dressedWounds = null;
            if (slots == null) return;
            foreach (string id in slots)
            {
                int slot = Plan.FindSlot(id);
                if (!IsDamagedTissue(slot) || !(dressedWounds ??= new()).Add(slot))
                    throw new ArgumentException("Invalid wound dressing: " + id);
            }
        }
        internal bool HasMendingWork
        {
            get
            {
                if (closedWounds != null)
                    foreach (var wound in closedWounds)
                        if (Health(wound.Slot) < wound.Target) return true;
                return false;
            }
        }

        internal bool IsClosedWound(int slot) => FindClosed(slot) >= 0;
        private double? MendingTarget(int slot)
        {
            int i = FindClosed(slot);
            return i < 0 ? (double?)null : closedWounds[i].Target;
        }

        private int FindClosed(int slot)
        {
            if (closedWounds != null)
                for (int i = 0; i < closedWounds.Count; i++)
                    if (closedWounds[i].Slot == slot) return i;
            return -1;
        }

        internal bool CanCloseWound(int slot) => Plan.Mending != null && IsDamagedTissue(slot) && !IsClosedWound(slot);
        private bool IsDamagedTissue(int slot) =>
            slot >= 0 && !MechanicalReplacement(slot) && Health(slot) >= 0 && Health(slot) < TissueMaximum(slot);

        internal bool TryCloseWound(int slot, double repair)
        {
            if (!double.IsFinite(repair) || repair <= 0 || !CanCloseWound(slot)) return false;
            double target = Math.Min(TissueMaximum(slot), Health(slot) + repair);
            if (target <= Health(slot)) return false;
            (closedWounds ??= new()).Add(new ClosedWound(slot, target));
            RecheckIncubations();
            return true;
        }

        internal bool CanDressWound(int slot) => bloodLoss > 0 && IsDamagedTissue(slot) && !IsClosedWound(slot);
        internal bool TryDressWound(int slot, double relief)
        {
            if (!double.IsFinite(relief) || relief <= 0 || relief > 1 || !CanDressWound(slot)) return false;
            bloodLoss = Math.Max(0, bloodLoss - relief);
            (dressedWounds ??= new()).Add(slot);
            AttachmentRevision++;
            UpdateVitals();
            return true;
        }

        private bool ReopenWound(int slot)
        {
            ClearDressing(slot);
            ClearSplint(slot);
            int i = FindClosed(slot);
            if (i < 0) return false;
            closedWounds.RemoveAt(i);
            if (closedWounds.Count == 0) closedWounds = null;
            return true;
        }

        // A debug treatment may overtake the prescribed recovery target.
        private void TrimMending(int slot)
        {
            int i = FindClosed(slot);
            if (i < 0) return;
            if (Health(slot) >= TissueMaximum(slot)) ReopenWound(slot);
            else if (Health(slot) > closedWounds[i].Target) closedWounds[i] = new ClosedWound(slot, Health(slot));
        }

        internal void AdvanceMending(double seconds, Func<string, string, double> readRate, Action<string,string> record)
        {
            double gain = seconds * Plan.Mending.HealthPerSecond * readRate(Id, Plan.Mending.RecoveryFormula);
            if (!(gain > 0)) return;
            for (int i = closedWounds.Count - 1; i >= 0; i--)
            {
                var wound = closedWounds[i];
                double current = Health(wound.Slot);
                if (current >= wound.Target) continue;
                double next = Math.Min(wound.Target, current + gain);
                if (next <= current) continue;
                health[wound.Slot] = next;
                RefreshSlot(wound.Slot);
                if (next != wound.Target) continue;
                record?.Invoke(Id, Plan.Label(wound.Slot) + " · 상처 기능 회복 완료");
                if (next == TissueMaximum(wound.Slot)) closedWounds.RemoveAt(i);
            }
            if (closedWounds.Count == 0) closedWounds = null;
        }

        internal SavedWoundMending[] CaptureMending()
        {
            if (closedWounds == null) return null;
            var rows = new SavedWoundMending[closedWounds.Count];
            for (int i = 0; i < rows.Length; i++)
                rows[i] = new SavedWoundMending { slot = Plan.SlotId(closedWounds[i].Slot), targetHealth = closedWounds[i].Target };
            return rows;
        }

        internal void RestoreMending(SavedWoundMending[] rows)
        {
            if (rows == null || rows.Length == 0) return;
            if (Plan.Mending == null) throw new ArgumentException("No wound recovery rule on " + Plan.Id);
            var seen = new HashSet<int>();
            foreach (var row in rows)
            {
                int slot = Plan.FindSlot(row?.slot);
                if (!IsDamagedTissue(slot) || !seen.Add(slot) || !double.IsFinite(row.targetHealth) ||
                    row.targetHealth < Health(slot) || row.targetHealth > TissueMaximum(slot))
                    throw new ArgumentException("Invalid wound recovery for " + row?.slot);
                (closedWounds ??= new()).Add(new ClosedWound(slot, row.targetHealth));
            }
        }
    }

    public sealed partial class ActorPopulation
    {
        public bool CanCloseWound(string id, string slot) => TryFindParticipant(id, out var actor) && actor.Body != null &&
            actor.Body.CanCloseWound(actor.Body.Plan.FindSlot(slot));

        public bool TryCloseWound(string id, string slot, double repair)
        {
            if (!TryFindParticipant(id, out var actor) || actor.Body == null || !actor.Body.TryCloseWound(actor.Body.Plan.FindSlot(slot), repair)) return false;
            Bodies.TrackRecovery(actor.Body);
            return true;
        }

        public bool CanDressWound(string id, string slot) => TryFindParticipant(id, out var actor) && actor.Body != null &&
            actor.Body.CanDressWound(actor.Body.Plan.FindSlot(slot));

        public bool TryDressWound(string id, string slot, double relief) => TryFindParticipant(id, out var actor) && actor.Body != null &&
            actor.Body.TryDressWound(actor.Body.Plan.FindSlot(slot), relief);
    }
}
