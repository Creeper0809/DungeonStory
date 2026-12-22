using System;

namespace DungeonStory.World.Residents
{
    public sealed class BodyPhysiologyRule
    {
        internal readonly double BloodPerWound, BloodRecovery, Faint, Wake, Collapse, Rise, WalkCollapse, WalkRise;
        internal readonly string ManaCapacity;
        internal readonly double ManaMaximum, ManaRecovery;
        private readonly string[] vitalCapacities;
        public BodyPhysiologyRule(string[] vitalCapacities, double bloodPerWound, double bloodRecovery,
            double faint, double wake, double collapse, double rise, double walkCollapse, double walkRise,
            string manaCapacity = null, double manaMaximum = 100, double manaRecovery = 1)
        {
            if (vitalCapacities == null || vitalCapacities.Length == 0 ||
                !(bloodPerWound >= 0 && bloodPerWound <= 1) || !double.IsFinite(bloodRecovery) || bloodRecovery < 0 ||
                !Thresholds(faint, wake) || !Thresholds(collapse, rise) || !Thresholds(walkCollapse, walkRise) ||
                faint > collapse || wake > rise)
                throw new ArgumentException("Invalid body physiology thresholds.");
            this.vitalCapacities = (string[])vitalCapacities.Clone();
            BloodPerWound = bloodPerWound;
            BloodRecovery = bloodRecovery;
            Faint = faint;
            Wake = wake;
            Collapse = collapse;
            Rise = rise;
            WalkCollapse = walkCollapse;
            WalkRise = walkRise;
            if (!double.IsFinite(manaMaximum) || manaMaximum < 0 || !double.IsFinite(manaRecovery) || manaRecovery < 0 || manaCapacity != null && string.IsNullOrWhiteSpace(manaCapacity)) throw new ArgumentException("Invalid body mana physiology.");
            ManaCapacity = manaCapacity; ManaMaximum = manaMaximum; ManaRecovery = manaRecovery;
        }

        private static bool Thresholds(double enter, double exit) => enter >= 0 && enter < exit && exit <= 1;
        internal int[] Bind(BodyPlan plan)
        {
            var indices = new int[vitalCapacities.Length];
            for (int i = 0; i < indices.Length; i++)
            {
                var capacity = vitalCapacities[i];
                int index = plan.FindCapacity(capacity);
                if (index < 0 || plan.HealthyCapacity(index) <= 0 || Array.IndexOf(indices, index, 0, i) >= 0)
                    throw new ArgumentException("Missing, unsupported or repeated vital capacity on " + plan.Id + ": " + capacity);
                indices[i] = index;
            }
            return indices;
        }
    }

    public readonly struct BodyVitals
    {
        public bool IsDowned { get; }
        public bool IsConscious { get; }
        public double BloodLoss { get; }
        public double Consciousness { get; }

        internal BodyVitals(bool downed, bool conscious, double bloodLoss, double consciousness)
        {
            IsDowned = downed;
            IsConscious = conscious;
            BloodLoss = bloodLoss;
            Consciousness = consciousness;
        }
    }

    internal sealed partial class ResidentBody
    {
        private double bloodLoss, consciousness = 1;
        private bool downed, unconscious;
        internal bool IsDowned => downed;
        internal BodyVitals Vitals => new(downed, !unconscious, bloodLoss, consciousness);
        internal bool RecoversBlood => bloodLoss > 0 && Plan.Physiology.BloodRecovery > 0;
        internal int RecoveryIndex = -1;

        internal bool IsWeaponDamageExhausted => Plan.Physiology != null && CombatTarget(0) < 0;
        internal bool CanReceiveWeaponDamage => Plan.Physiology != null && CombatTarget(0) >= 0;

        private int CombatTarget(uint seed)
        {
            // Roll a region first so subdividing one does not redirect unrelated hits.
            int count = 0;
            foreach (int region in Plan.HitRegions)
                if (HasLivingTissue(region)) count++;
            if (count == 0) return -1;
            unchecked
            {
                seed ^= seed >> 16;
                seed *= 0x7feb352du;
                seed ^= seed >> 15;
                seed *= 0x846ca68bu;
                seed ^= seed >> 16;
            }
            int target = (int)(seed % (uint)count);
            foreach (int region in Plan.HitRegions)
            {
                if (!HasLivingTissue(region) || target-- != 0) continue;
                var members = Plan.RegionMembers(region);
                if (members.IsEmpty) return region;
                double total = 0;
                foreach (int slot in members) if (Health(slot) > 0) total += Plan.Maximum(slot);
                double draw = total * (seed / (1.0 + uint.MaxValue));
                foreach (int slot in members)
                    if (Health(slot) > 0 && (draw -= Plan.Maximum(slot)) < 0) return slot;
                throw new InvalidOperationException("Invalid hit region on " + Plan.SlotId(region));
            }
            return -1;
        }
        private bool HasLivingTissue(int region)
        {
            if (Health(region) > 0) return true;
            foreach (int slot in Plan.RegionMembers(region)) if (Health(slot) > 0) return true;
            return false;
        }

        internal bool TryCombatHit(uint seed, double fraction, out BodyPartSnapshot hit, IBodyProtection protection = null)
        {
            hit = default;
            if (Plan.Physiology == null || !(fraction > 0 && fraction <= 1)) return false;
            int slot = CombatTarget(seed); if (slot < 0) return false;
            if (protection != null)
            {
                fraction = protection.ResolveInjury(Id, Plan.SlotId(slot), fraction);
                if (!double.IsFinite(fraction) || fraction < 0 || fraction > 1) throw new InvalidOperationException("Invalid protective response for " + Id);
            }
            double amount = fraction * Math.Sqrt(Plan.MeanMaximum) * Math.Sqrt(Plan.Maximum(slot));
            if (amount > 0 && !BlockStrike() && !TryChangeHealth(slot, amount, false)) return false;
            hit = Read(slot); return true;
        }
        internal bool TryWeaponHit(uint seed, BodyDamage damage, IBodyProtection protection,
            out BodyPartSnapshot hit, out double inflicted)
        {
            inflicted = 0;
            hit = default; if (Plan.Physiology == null) return false;
            int slot = CombatTarget(seed); if (slot < 0) return false;
            damage = new BodyDamage(damage.Amount, damage.Penetration, damage.Kind, damage.Nonlethal, damage.ArmorWear,
                damage.ProtectionScale * ReadCombatFactor(DungeonStory.World.Combat.CombatFactor.Armor));
            double amount = protection is IBodyDamageProtection detailed ? detailed.ResolveDamage(Id, Plan.SlotId(slot), damage, Plan.Maximum(slot)) : damage.Amount;
            amount *= ReadCombatFactor(DungeonStory.World.Combat.CombatFactor.DamageTaken);
            if (!double.IsFinite(amount) || amount < 0) throw new InvalidOperationException("Invalid armor damage response.");
            if (damage.Nonlethal) amount = Math.Min(amount, Math.Max(0, Health(slot) - 1));
            // Compute the final bleeding before the single health/vitals commit.
            if (amount > 0 && !BlockStrike())
            {
                double before = Health(slot);
                if (!TryChangeHealth(slot, amount, false, damage.Kind == BodyDamageKind.Blunt ? 1.0 / 6 : 1)) return false;
                inflicted = before - Health(slot);
            }
            hit = Read(slot); return true;
        }

        private void LoseBlood(double woundFraction)
        {
            if (Plan.Physiology != null)
                bloodLoss = Math.Min(1, bloodLoss + Plan.Physiology.BloodPerWound * woundFraction);
        }

        internal void RecoverBlood(double seconds)
        {
            bloodLoss = Math.Max(0, bloodLoss - seconds * Plan.Physiology.BloodRecovery);
            UpdateVitals();
        }

        internal Action<string> OnCollapse;

        private void UpdateVitals()
        {
            ReconcileAugmentations();
            var rule = Plan.Physiology;
            if (rule == null) return;
            consciousness = 1 - bloodLoss;
            if (combatSedation > 0) consciousness = 0;
            foreach (int column in Plan.VitalColumns)
                consciousness = Math.Min(consciousness, Capacity(column));
            unconscious = unconscious ? consciousness < rule.Wake : consciousness <= rule.Faint;
            if (ReconcileAugmentations())
            {
                consciousness = combatSedation > 0 ? 0 : 1 - bloodLoss;
                foreach (int column in Plan.VitalColumns) consciousness = Math.Min(consciousness, Capacity(column));
                unconscious = unconscious ? consciousness < rule.Wake : consciousness <= rule.Faint;
            }
            bool wasDown = downed;
            downed = unconscious || (downed
                ? consciousness < rule.Rise || Walking < rule.WalkRise
                : consciousness <= rule.Collapse || Walking <= rule.WalkCollapse);
            if (!wasDown && downed) OnCollapse?.Invoke(Id);
        }

        private void RestoreVitals(SavedBody saved, bool evaluate = true)
        {
            if (!(saved.bloodLoss >= 0 && saved.bloodLoss <= 1) || saved.incapacity < 0 || saved.incapacity > 2 ||
                (Plan.Physiology == null && (saved.bloodLoss != 0 || saved.incapacity != 0)))
                throw new ArgumentException("Invalid physiology on " + Plan.Id);
            bloodLoss = saved.bloodLoss;
            downed = saved.incapacity != 0;
            unconscious = saved.incapacity == 2;
            if (evaluate) UpdateVitals();
        }
    }
}
