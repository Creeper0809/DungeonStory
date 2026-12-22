using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    [Serializable] public sealed class SavedTissueExposure
    {
        public string slot, rule;
        public double elapsed, acute, permanent;
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(AdvanceNeeds), nameof(AdvanceIllnesses),
        nameof(ComputePartCapacity), nameof(AbsorbGas), nameof(TryChangeHealth), nameof(TryCombatHit),
        nameof(RefreshSlot), nameof(EnsureExposure), nameof(ReadLoss), nameof(UpdateWoundIllness),
        nameof(ResolveIllness), nameof(RecoverBlood), nameof(Match))]
    internal sealed partial class ResidentBody
    {
        private TissueExposure[] exposures;
        // Derived HP used only by bodies that have experienced organ damage from needs.
        private double[] effectiveHealth;

        internal void AdvanceNeeds(Func<int, double> deficit, int[] indices, double seconds)
        {
            for (int i = 0; i < indices.Length; i++)
            {
                var rule = Plan.Burden(i);
                if (Health(rule.Slot) < 0) continue;
                bool deprived = (float)deficit(indices[i]) > rule.DeficitAbove;
                if (!deprived && (exposures == null || !exposures[i].HasState)) continue;
                EnsureExposure();
                if (exposures[i].Advance(rule, deprived, seconds)) RefreshSlot(rule.Slot);
            }
        }

        private void EnsureExposure()
        {
            if (exposures != null) return;
            BeginChange();
            exposures = new TissueExposure[Plan.BurdenCount];
            effectiveHealth = (double[])health.Clone();
        }

        private void ReadLoss(int slot, out double acute, out double lasting, out double permanent)
        {
            acute = lasting = permanent = 0;
            if (exposures == null) return;
            for (int i = 0; i < exposures.Length; i++)
            {
                var rule = Plan.Burden(i);
                if (rule.Slot != slot) continue;
                acute += exposures[i].Acute;
                lasting += exposures[i].Lasting;
                if (!rule.TreatLasting) permanent += exposures[i].Lasting;
            }
        }

        private void RefreshSlot(int slot)
        {
            if (slot == Plan.GestationSlot) CheckGestationSupport();
            if (!IsDamagedTissue(slot)) ClearDressing(slot);
            if (!SupportsSplint(slot)) ClearSplint(slot);
            CapacityRevision++;
            AttachmentRevision++;
            if (effectiveHealth != null)
            {
                ReadLoss(slot, out double acute, out double lasting, out _);
                effectiveHealth[slot] = health[slot] < 0 ? Absent : Math.Max(0, health[slot] - acute - lasting);
            }
            foreach (int c in Plan.AffectedCapacities(slot))
                capacities[c] = ComputePartCapacity(c);
            UpdateVitals();
        }

        private double TreatExposure(int slot, double budget)
        {
            if (exposures == null || budget <= 0) return 0;
            double used = 0;
            for (int i = 0; i < exposures.Length && used < budget; i++)
            {
                var rule = Plan.Burden(i);
                if (rule.Slot == slot) used += exposures[i].Treat(rule, budget - used);
            }
            return used;
        }

        private void ClearExposure(int slot)
        {
            if (exposures == null) return;
            effectiveHealth[slot] = Absent;
            for (int i = 0; i < exposures.Length; i++)
                if (Plan.Burden(i).Slot == slot) exposures[i] = default;
        }

        private SavedTissueExposure[] CaptureExposure()
        {
            if (exposures == null) return Array.Empty<SavedTissueExposure>();
            var rows = new List<SavedTissueExposure>();
            for (int i = 0; i < exposures.Length; i++)
            {
                var state = exposures[i];
                if (!state.HasState) continue;
                var rule = Plan.Burden(i);
                rows.Add(new SavedTissueExposure { slot = Plan.SlotId(rule.Slot), rule = rule.Id,
                    elapsed = state.Elapsed, acute = state.Acute, permanent = state.Lasting });
            }
            return rows.ToArray();
        }

        private void RestoreExposure(SavedTissueExposure[] rows)
        {
            if (rows == null || rows.Length == 0) return;
            EnsureExposure();
            var seen = new bool[Plan.BurdenCount];
            foreach (var row in rows)
            {
                if (row == null) throw new ArgumentException("Empty tissue exposure record.");
                int slot = Plan.FindSlot(row.slot);
                int index = 0;
                while (index < seen.Length && (Plan.Burden(index).Slot != slot || Plan.Burden(index).Id != row.rule)) index++;
                if (index == seen.Length || seen[index] || Health(slot) == Absent)
                    throw new ArgumentException("Unknown, absent or duplicate tissue record: " + row?.slot);
                var rule = Plan.Burden(index);
                if (!(row.acute >= 0 && row.acute <= rule.AcuteLimit && row.permanent >= 0 &&
                      row.permanent <= rule.LastingLimit && row.elapsed >= 0 && row.elapsed <= rule.Delay))
                    throw new ArgumentException("Invalid tissue exposure: " + row.rule);
                seen[index] = true;
                exposures[index] = new TissueExposure { Elapsed = row.elapsed, Acute = row.acute, Lasting = row.permanent };
                RefreshSlot(slot);
            }
        }
    }
}
