using System;

namespace DungeonStory.World.Residents
{
    public readonly struct BodyCombatVitals
    {
        public double Consciousness { get; }
        public double Mana { get; }
        public double MaximumMana { get; }
        public double Suppression { get; }
        public bool ManaBlocked { get; }
        public double BurningSeconds { get; }
        internal BodyCombatVitals(double mana, double maximum, double suppression, bool blocked, double consciousness, double burning)
        { Mana = mana; MaximumMana = maximum; Suppression = suppression; ManaBlocked = blocked; Consciousness = consciousness; BurningSeconds = burning; }
    }
    [Serializable] public sealed class SavedCombatVitals
    {
        public double manaSpent, suppression, sedation, manaBlocked, burning, burnPotency;
        public bool burnRecorded;
        public SavedCombatStatus[] statuses;
        public int control, threatX, threatY;
        public double controlRemaining;
    }
    internal sealed partial class ResidentBody
    {
        private double combatManaSpent, combatSuppression, combatSedation, combatManaBlocked, combatBurning, combatBurnPotency;
        private bool burnRecorded;
        private double MaximumMana
        {
            get
            {
                var p = Plan.Physiology; if (p?.ManaCapacity == null) return 0;
                int column = Plan.FindCapacity(p.ManaCapacity);
                return column < 0 ? 0 : p.ManaMaximum * Math.Max(0, Capacity(column));
            }
        }
        internal BodyCombatVitals CombatVitals => new(Math.Max(0, MaximumMana - combatManaSpent), MaximumMana, combatSuppression, combatManaBlocked > 0, Vitals.Consciousness, combatBurning);
        internal bool HasCombatRecovery => HasKeywordStatuses || HasCombatControl || combatManaSpent > 0 || combatSuppression > 0 || combatSedation > 0 || combatManaBlocked > 0 || combatBurning > 0;
        internal bool SpendCombatMana(double amount)
        {
            if (!double.IsFinite(amount) || amount < 0 || amount > 0 && (combatManaBlocked > 0 || CombatVitals.Mana + 1e-9 < amount)) return false;
            combatManaSpent += amount; return true;
        }
        private static bool Valid(double value) => double.IsFinite(value) && value >= 0;
        internal void ApplyCombatStatus(double suppression, double sedation, double blocked, double burning, double potency, double relief = 0)
        {
            if (!Valid(suppression) || !Valid(sedation) || !Valid(blocked) || !Valid(burning) || !Valid(potency) || !Valid(relief)) throw new ArgumentException("Invalid combat status.");
            combatSuppression = Math.Clamp(combatSuppression + suppression - relief, 0, 100);
            combatSedation = Math.Max(combatSedation, sedation); combatManaBlocked = Math.Max(combatManaBlocked, blocked);
            combatBurning = Math.Max(combatBurning, burning); combatBurnPotency = Math.Max(combatBurnPotency, potency);
            UpdateVitals();
        }
        internal bool SuppressBurning(double fraction)
        {
            if (!double.IsFinite(fraction) || fraction <= 0 || fraction > 1 || combatBurning == 0) return false;
            combatBurning *= 1 - fraction;
            if (combatBurning == 0) { combatBurnPotency = 0; burnRecorded = false; }
            return true;
        }
        internal void AdvanceCombatRecovery(double seconds, IBodyProtection protection, Action<string, string> record)
        {
            combatControlRemaining = Math.Max(0, combatControlRemaining - seconds);
            combatSuppression = Math.Max(0, combatSuppression - seconds * 10);
            combatManaSpent = Math.Max(0, combatManaSpent - seconds * (Plan.Physiology?.ManaRecovery ?? 0));
            combatSedation = Math.Max(0, combatSedation - seconds); combatManaBlocked = Math.Max(0, combatManaBlocked - seconds);
            double burning = Math.Min(seconds, combatBurning); combatBurning -= burning;
            if (burning > 0 && combatBurnPotency > 0)
                foreach (int slot in Plan.HitOrder) if (Health(slot) > 0)
                {
                    double injury = combatBurnPotency * burning;
                    if (protection is IBodyHeatProtection heat) injury = heat.ResolveBurn(Id, Plan.SlotId(slot), injury);
                    if (!Valid(injury) || injury > combatBurnPotency * burning) throw new InvalidOperationException("Invalid body heat protection result.");
                    if (injury > 0 && TryChangeHealth(slot, injury, false, bloodScale: 0) && !burnRecorded)
                    { burnRecorded = true; record?.Invoke(Id, "화상 피해를 입었다"); }
                    break;
                }
            if (combatBurning == 0) { combatBurnPotency = 0; burnRecorded = false; }
            UpdateVitals();
        }
        private SavedCombatVitals CaptureCombat() => !HasCombatRecovery ? null : new SavedCombatVitals {
            manaSpent = combatManaSpent, suppression = combatSuppression, sedation = combatSedation,
            manaBlocked = combatManaBlocked, burning = combatBurning, burnPotency = combatBurnPotency, burnRecorded = burnRecorded, statuses = CaptureCombatStatuses(),
            control = (int)combatControl, controlRemaining = combatControlRemaining, threatX = combatThreat.X, threatY = combatThreat.Y };
        private void RestoreCombat(SavedCombatVitals saved)
        {
            if (saved == null) return;
            RestoreCombatStatuses(saved.statuses);
            RestoreCombatControl(saved);
            foreach (double value in new[] { saved.manaSpent, saved.suppression, saved.sedation, saved.manaBlocked, saved.burning, saved.burnPotency })
                if (!double.IsFinite(value) || value < 0) throw new ArgumentException("Invalid saved combat physiology.");
            if (saved.suppression > 100 || saved.burning == 0 && saved.burnRecorded) throw new ArgumentException("Invalid saved combat status.");
            combatManaSpent = saved.manaSpent; combatSuppression = saved.suppression; combatSedation = saved.sedation;
            // Older saves can retain the spent episode's potency alongside another combat status.
            combatManaBlocked = saved.manaBlocked; combatBurning = saved.burning;
            combatBurnPotency = saved.burning > 0 ? saved.burnPotency : 0;
            burnRecorded = saved.burnRecorded;
        }
    }
    public sealed partial class ResidentBodySystem
    {
        public bool IsWeaponDamageExhausted(string id) => AttachmentBody(id)?.IsWeaponDamageExhausted == true;
        public bool CanReceiveWeaponDamage(string id) => AttachmentBody(id)?.CanReceiveWeaponDamage == true;
        public bool TryReadCombatVitals(string id, out BodyCombatVitals value)
        { var body = AttachmentBody(id); value = body?.CombatVitals ?? default; return body != null; }
        internal bool TrySpendCombatMana(string id, double amount)
        { var body = AttachmentBody(id); if (body == null || !body.SpendCombatMana(amount)) return false; TrackRecovery(body); return true; }
        internal bool TryApplyWeaponDamage(string id, uint seed, BodyDamage damage, out BodyPartSnapshot hit)
        {
            hit = default; var body = AttachmentBody(id);
            if (body == null || !body.TryWeaponHit(seed, damage, protection, out hit)) return false;
            TrackRecovery(body); return true;
        }
        internal bool TryApplyCombatStatus(string id, double suppression, double sedation, double manaBlocked, double burning, double potency, double relief = 0)
        { var body = AttachmentBody(id); if (body == null) return false; body.ApplyCombatStatus(suppression, sedation, manaBlocked, burning, potency, relief); TrackRecovery(body); return true; }
    }

    public sealed partial class ActorPopulation
    {
        public bool TrySpendCombatMana(string id, double amount) =>
            TryFindParticipant(id,out _) && Bodies.TrySpendCombatMana(id,amount);
        public bool TryApplyWeaponDamage(string id, uint seed, BodyDamage damage, out BodyPartSnapshot hit)
        {
            hit=default;
            bool applied = TryFindParticipant(id,out _) && Bodies.TryApplyWeaponDamage(id,seed,damage,out hit);
            if (applied) CombatContact?.Invoke(id);
            return applied;
        }
        public bool TryApplyCombatStatus(string id, double suppression, double sedation, double manaBlocked, double burning, double potency, double relief = 0) =>
            TryFindParticipant(id,out _) && Bodies.TryApplyCombatStatus(id,suppression,sedation,manaBlocked,burning,potency,relief);
        public bool TryExposeToGas(string id,string channel,double dose) =>
            TryFindParticipant(id,out _) && Bodies.TryExposeToGas(id,channel,dose);
    }
}
