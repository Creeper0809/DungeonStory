using System;

namespace DungeonStory.World.Combat
{
    // Legacy coefficients live once, shared by every role and battlefield.
    public static class WeaponRules
    {
        internal static bool Nonnegative(double value) => double.IsFinite(value) && value >= 0;
        internal static bool Positive(double value) => double.IsFinite(value) && value > 0;
        internal static bool Unit(double value) => double.IsFinite(value) && value >= 0 && value <= 1;
        public static WeaponRangeBand Range(double distance) => distance <= 1 ? WeaponRangeBand.Contact : distance <= 5 ? WeaponRangeBand.Near : distance <= 11 ? WeaponRangeBand.Medium : distance <= 18 ? WeaponRangeBand.Long : WeaponRangeBand.OutOfRange;
        public static double Quality(WeaponQuality quality) => quality switch { WeaponQuality.Awful => .8, WeaponQuality.Poor => .9, WeaponQuality.Normal => 1, WeaponQuality.Good => 1.1, WeaponQuality.Excellent => 1.2, WeaponQuality.Masterwork => 1.32, WeaponQuality.Legendary => 1.48, WeaponQuality.Mythic => 1.7, _ => throw new ArgumentOutOfRangeException(nameof(quality)) };
        public static double ModeAccuracy(WeaponFireMode mode) => mode switch { WeaponFireMode.Aimed => 1.25, WeaponFireMode.Rapid => .75, WeaponFireMode.Suppressive => .55, _ => throw new ArgumentOutOfRangeException(nameof(mode)) };
        public static double RangedHit(double shooting, double dexterity, double rangeAccuracy, WeaponFireMode mode, double health, double light, double weather, double suppression) =>
            Math.Clamp((.45 + shooting * .025 + dexterity * .01) * rangeAccuracy * ModeAccuracy(mode) * Math.Clamp(health, .25, 1) * light * weather * (1 - Math.Clamp(suppression / 100, 0, 1) * .45), .05, .95);
        public static double MeleeHit(double melee, double dexterity, double evasion, double defenderDexterity, double rangeAccuracy) =>
            Math.Clamp((.72 + (melee + dexterity - evasion - defenderDexterity) * .018) * rangeAccuracy, .1, .95);
        public static double Evasion(double skill, double speed, double tracking, double suppression, bool incapacitated) => incapacitated || suppression >= 75 ? 0 : Math.Clamp(.02 + skill * .01 + speed * .003 - tracking - (suppression >= 40 ? .08 : 0), 0, .35);
        public static double Damage(WeaponVerb verb, double shooting, double dexterity, double melee, double strength, double rangeDamage, double quality, double material, double health, double power) =>
            Math.Max(1, (verb.Damage + (verb.Kind != WeaponAttackKind.Melee ? shooting * .45 + dexterity * .15 : melee * .75 + strength * .45)) * rangeDamage * quality * material * Math.Max(.01, health) * Math.Max(.01, power));
        public static double Misfire(bool gunpowder, double condition, double maximum) => !gunpowder || condition >= .4 ? 0 : maximum * (1 - condition / .4);
        public static double Suppression(WeaponVerb verb, WeaponFireMode mode, bool hit) => hit ? Math.Max(2, verb.Damage * (mode == WeaponFireMode.Suppressive ? 1.5 : .5)) : mode == WeaponFireMode.Suppressive ? Math.Max(8, verb.Damage * .8) : Math.Max(0, verb.Damage * .08);
        public static double PenetratedDamage(WeaponDamageKind kind, double damage, ref double penetration, double defense)
        {
            if (kind == WeaponDamageKind.Blunt) { double reduction = Math.Clamp(defense / Math.Max(1, penetration + defense), 0, .48); penetration = Math.Max(0, penetration - defense * .35); return damage * (1 - reduction); }
            if (penetration >= defense) { double reduction = Math.Clamp(defense / Math.Max(1, penetration) * .22, 0, .22); penetration = Math.Max(0, penetration - defense * .8); return damage * (1 - reduction); }
            double stopped = Math.Clamp((defense - penetration) / Math.Max(1, defense), 0, 1); penetration = 0; return damage * (.52 + (.16 - .52) * stopped);
        }
        public static double Roll(ref uint state)
        { unchecked { state += 0x9e3779b9u; uint x = state; x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return x / 4294967296.0; } }
    }
}
