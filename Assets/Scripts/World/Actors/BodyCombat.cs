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
        public bool burnRecorded, shield;
        public double haste, frenzy, concealment, combatImmunitySeconds;
        public string immuneStatus;
        public SavedCombatStatus[] statuses;
        public int control, threatX, threatY;
        public double controlRemaining;
    }
    internal sealed partial class ResidentBody
    {
        private double combatManaSpent, combatSuppression, combatSedation, combatManaBlocked, combatBurning, combatBurnPotency;
        private bool burnRecorded, shield;
        private double haste, frenzy, concealment, combatImmunitySeconds;
        private string immuneStatus;
        private bool HasProtection => shield || haste > 0 || frenzy > 0 || concealment > 0 || combatImmunitySeconds > 0;
        internal bool TryShield()
        {
            if (shield) return false;
            shield = true;
            return true;
        }
        private bool BlockStrike()
        {
            if (!shield) return false;
            shield = false;
            return true;
        }
        internal bool ProtectFrom(string status, double seconds)
        {
            if (!(seconds > 0) || !double.IsFinite(seconds) || status == null ||
                statusDefinitions == null || !statusDefinitions.ContainsKey(status)) return false;
            immuneStatus = status;
            combatImmunitySeconds = seconds;
            RemoveStatus(status);
            return true;
        }
        private void RemoveStatus(string status)
        {
            var entry = FindStatus(status);
            if (entry != null) { combatStatuses.Remove(entry); CapacityRevision++; }
        }
        internal bool Boost(double speed, double rage, double cloak)
        {
            if (!Valid(speed) || !Valid(rage) || !Valid(cloak)) return false;
            haste = Math.Max(speed, haste);
            frenzy = Math.Max(rage, frenzy);
            concealment = Math.Max(cloak, concealment);
            CapacityRevision++;
            return true;
        }
        internal bool TryPayVitality(double health, double fear)
        {
            if (!Valid(health) || !Valid(fear) || IsDowned || Plan.Physiology == null) return false;
            if (health > 0)
            {
                int slot = CombatTarget(0);
                if (slot < 0 || Health(slot) < health || !TryChangeHealth(slot, health, false)) return false;
            }
            if (fear > 0) ApplyCombatStatus(fear, 0, 0, 0, 0);
            return true;
        }
        internal bool TryHealWound(double amount)
        {
            if (!Valid(amount) || amount == 0) return false;
            for (int i = 0; i < Plan.PartCount; i++)
                if (IsDamagedTissue(i) && TryChangeHealth(i, amount, true)) return true;
            return false;
        }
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
        internal bool HasCombatRecovery => HasProtection || HasKeywordStatuses || HasCombatControl || combatManaSpent > 0 || combatSuppression > 0 || combatSedation > 0 || combatManaBlocked > 0 || combatBurning > 0;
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
            if (haste > 0 && haste <= seconds || frenzy > 0 && frenzy <= seconds || concealment > 0 && concealment <= seconds)
                CapacityRevision++;
            haste = Math.Max(0, haste - seconds);
            frenzy = Math.Max(0, frenzy - seconds);
            concealment = Math.Max(0, concealment - seconds);
            combatImmunitySeconds = Math.Max(0, combatImmunitySeconds - seconds);
            if (combatImmunitySeconds == 0) immuneStatus = null;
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
            haste = haste, frenzy = frenzy, concealment = concealment, shield = shield, combatImmunitySeconds = combatImmunitySeconds, immuneStatus = immuneStatus,
            manaSpent = combatManaSpent, suppression = combatSuppression, sedation = combatSedation,
            manaBlocked = combatManaBlocked, burning = combatBurning, burnPotency = combatBurnPotency, burnRecorded = burnRecorded, statuses = CaptureCombatStatuses(),
            control = (int)combatControl, controlRemaining = combatControlRemaining, threatX = combatThreat.X, threatY = combatThreat.Y };
        private void RestoreCombat(SavedCombatVitals saved)
        {
            if (saved == null) return;
            if (!Valid(saved.haste) || !Valid(saved.frenzy) || !Valid(saved.concealment) || !Valid(saved.combatImmunitySeconds) ||
                saved.combatImmunitySeconds > 0 && (saved.immuneStatus == null || statusDefinitions == null ||
                    !statusDefinitions.ContainsKey(saved.immuneStatus)))
                throw new ArgumentException("Invalid saved protection.");
            haste = saved.haste;
            frenzy = saved.frenzy;
            concealment = saved.concealment;
            shield = saved.shield;
            combatImmunitySeconds = saved.combatImmunitySeconds;
            immuneStatus = combatImmunitySeconds > 0 ? saved.immuneStatus : null;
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
        public bool TryShield(string id) => AttachmentBody(id)?.TryShield() == true;
        public bool TryProtectFrom(string id, string status, double seconds)
        {
            var body = AttachmentBody(id);
            if (body == null || !body.ProtectFrom(status, seconds)) return false;
            TrackRecovery(body);
            return true;
        }
        public bool TryBoostCombat(string id, double haste = 0, double frenzy = 0, double concealment = 0)
        {
            var body = AttachmentBody(id);
            if (body == null || !body.Boost(haste, frenzy, concealment)) return false;
            TrackRecovery(body);
            return true;
        }
        public bool TryPayVitality(string id, double health, double fear)
        {
            var body = AttachmentBody(id);
            if (body == null || !body.TryPayVitality(health, fear)) return false;
            TrackRecovery(body);
            return true;
        }
        public bool TryHealWound(string id, double amount) => AttachmentBody(id)?.TryHealWound(amount) == true;
        public bool IsWeaponDamageExhausted(string id) => AttachmentBody(id)?.IsWeaponDamageExhausted == true;
        public bool CanReceiveWeaponDamage(string id) => AttachmentBody(id)?.CanReceiveWeaponDamage == true;
        public bool TryReadCombatVitals(string id, out BodyCombatVitals value)
        { var body = AttachmentBody(id); value = body?.CombatVitals ?? default; return body != null; }
        internal bool TrySpendCombatMana(string id, double amount)
        { var body = AttachmentBody(id); if (body == null || !body.SpendCombatMana(amount)) return false; TrackRecovery(body); return true; }
        internal bool TryApplyWeaponDamage(string id, uint seed, BodyDamage damage, out BodyPartSnapshot hit, out double inflicted)
        {
            hit = default;
            inflicted = 0;
            var body = AttachmentBody(id);
            if (body == null || !body.TryWeaponHit(seed, damage, protection, out hit, out inflicted)) return false;
            TrackRecovery(body); return true;
        }
        internal bool TryApplyCombatStatus(string id, double suppression, double sedation, double manaBlocked, double burning, double potency, double relief = 0)
        { var body = AttachmentBody(id); if (body == null) return false; body.ApplyCombatStatus(suppression, sedation, manaBlocked, burning, potency, relief); TrackRecovery(body); return true; }
    }

    public sealed partial class ActorPopulation
    {
        public bool TrySpendCombatMana(string id, double amount) =>
            TryFindParticipant(id,out _) && Bodies.TrySpendCombatMana(id,amount);
        public bool TryApplyWeaponDamage(string id, uint seed, BodyDamage damage, out BodyPartSnapshot hit) =>
            TryApplyWeaponDamage(id, seed, damage, out hit, null);

        public bool TryApplyWeaponDamage(string id, uint seed, BodyDamage damage, out BodyPartSnapshot hit,
            string source, bool backlash = false) =>
            TryApplyWeaponDamage(id, seed, damage, out hit, source, out _, backlash);

        public bool TryApplyWeaponDamage(string id, uint seed, BodyDamage damage, out BodyPartSnapshot hit,
            string source, out double inflicted, bool backlash = false)
        {
            hit = default;
            inflicted = 0;
            if (!TryFindParticipant(id, out _)) return false;
            bool applied = Bodies.TryApplyWeaponDamage(id, seed, damage, out hit, out inflicted);
            if (inflicted > 0) Damaged?.Invoke(id, source, backlash);
            if (applied) CombatContact?.Invoke(id);
            return applied;
        }
        public bool TryApplyCombatStatus(string id, double suppression, double sedation, double manaBlocked, double burning, double potency, double relief = 0) =>
            TryFindParticipant(id,out _) && Bodies.TryApplyCombatStatus(id,suppression,sedation,manaBlocked,burning,potency,relief);
        public bool TryExposeToGas(string id,string channel,double dose) =>
            TryFindParticipant(id,out _) && Bodies.TryExposeToGas(id,channel,dose);
    }
}
