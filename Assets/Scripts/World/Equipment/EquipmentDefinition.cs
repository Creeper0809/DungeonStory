using DungeonStory.World.Residents;
using DungeonStory.World.Combat;
using System;
using System.Collections.Generic;

namespace DungeonStory.World.Equipment
{
    public readonly struct EquipmentMountRequirement
    {
        public string Kind { get; }
        public int Count { get; }
        public double MinimumFunction { get; }
        public EquipmentMountRequirement(string kind, int count = 1, double minimumFunction = 0)
        {
            if (string.IsNullOrWhiteSpace(kind) || count < 1 || !double.IsFinite(minimumFunction) || minimumFunction < 0 || minimumFunction > 1)
                throw new ArgumentException("Invalid equipment attachment requirement.");
            Kind = kind; Count = count; MinimumFunction = minimumFunction;
        }
    }
    public sealed class EquipmentLayer
    {
        public string Id { get; }
        public string Label { get; }
        public int Order { get; }
        public int Capacity { get; }
        public EquipmentLayer(string id, int order, int capacity = 1, string label = null)
        {
            if (string.IsNullOrWhiteSpace(id) || capacity < 1 || label != null && string.IsNullOrWhiteSpace(label))
                throw new ArgumentException("Invalid equipment layer.");
            // Preserve the authored identifier as display text for existing direct C# construction.
            Id = id; Label = label ?? id; Order = order; Capacity = capacity;
        }
    }
    // Reusable immutable behavior; assets compile parameters and never run mutable game state.
    public abstract class EquipmentFeature
    {
        public virtual bool ClaimsUse => false;
        public virtual double Protect(double incomingFraction, double condition) => incomingFraction;
        public virtual CharacterAttack? Attack(double condition) => null;
        public virtual double Warmth(double condition) => 0;
        public virtual double FireResistance(double condition) => 0;
        public virtual double ImpactWear(double incomingFraction) => 0;
        public virtual WeaponSpec Weapon => null;
        public virtual ProjectileShieldDefinition ProjectileShield => null;
        public virtual double Defense(BodyDamageKind kind) => 0;
        public virtual double MaximumDurability => 0;
        public virtual double LifetimeSeconds => 0;
        public virtual double Encumbrance => 0;
        public virtual double ReceptionPenalty => 0;
        public virtual string SleepRecoveryFormula => null;
        public virtual double SleepPenalty => 0;
        public virtual double HeatPenalty(double temperature) => 0;
        public virtual bool HeatSensitive => false;
    }
    public static class EquipmentFeatures
    {
        private sealed class EverydayWear : EquipmentFeature
        {
            private readonly double lifetime, encumbrance, reception, sleep, heatAbove, heatPerDegree, maximumHeat;
            private readonly string sleepRecovery;
            internal EverydayWear(double lifetime, double encumbrance, double reception, string sleepRecovery, double sleep,
                double heatAbove, double heatPerDegree, double maximumHeat)
            {
                this.lifetime = lifetime; this.encumbrance = encumbrance; this.reception = reception;
                this.sleepRecovery = sleepRecovery; this.sleep = sleep; this.heatAbove = heatAbove;
                this.heatPerDegree = heatPerDegree; this.maximumHeat = maximumHeat;
            }
            public override double LifetimeSeconds => lifetime;
            public override double Encumbrance => encumbrance;
            public override double ReceptionPenalty => reception;
            public override string SleepRecoveryFormula => sleepRecovery;
            public override double SleepPenalty => sleep;
            public override double HeatPenalty(double temperature) => Math.Min(maximumHeat, Math.Max(0, temperature - heatAbove) * heatPerDegree);
            public override bool HeatSensitive => heatPerDegree > 0 && maximumHeat > 0;
        }
        public static EquipmentFeature Lifecycle(double lifetimeSeconds, double encumbrance, double receptionPenalty = 0,
            string sleepRecoveryFormula = null, double sleepPenalty = 0, double heatAbove = 28,
            double heatPenaltyPerDegree = 0, double maximumHeatPenalty = 0)
        {
            if (!double.IsFinite(lifetimeSeconds) || lifetimeSeconds < 0 || !Penalty(encumbrance) ||
                !Penalty(receptionPenalty) || !Penalty(sleepPenalty) || !double.IsFinite(heatAbove) ||
                !double.IsFinite(heatPenaltyPerDegree) || heatPenaltyPerDegree < 0 || !Penalty(maximumHeatPenalty) ||
                (sleepRecoveryFormula != null && string.IsNullOrWhiteSpace(sleepRecoveryFormula)) ||
                sleepPenalty > 0 && sleepRecoveryFormula == null)
                throw new ArgumentException("Invalid equipment wear or encumbrance.");
            return new EverydayWear(lifetimeSeconds, encumbrance, receptionPenalty, sleepRecoveryFormula, sleepPenalty,
                heatAbove, heatPenaltyPerDegree, maximumHeatPenalty);
        }
        private static bool Penalty(double value) => double.IsFinite(value) && value >= 0 && value < 1;
        private sealed class ProjectileShieldFeature : EquipmentFeature
        {
            private readonly ProjectileShieldDefinition shield;
            internal ProjectileShieldFeature(ProjectileShieldDefinition shield)=>this.shield=shield??throw new ArgumentNullException(nameof(shield));
            public override bool ClaimsUse=>true;
            public override ProjectileShieldDefinition ProjectileShield=>shield;
        }
        public static EquipmentFeature Shield(ProjectileShieldDefinition shield)=>new ProjectileShieldFeature(shield);
        private sealed class CombatWeaponFeature : EquipmentFeature
        {
            private readonly WeaponSpec specification;
            internal CombatWeaponFeature(WeaponSpec specification) => this.specification = specification ?? throw new ArgumentNullException(nameof(specification));
            public override bool ClaimsUse => true;
            public override WeaponSpec Weapon => specification;
            // Compatibility query describes reach/cadence. Actual strikes use the shared weapon execution port.
            public override CharacterAttack? Attack(double condition) => condition > 0 && specification.EffectiveRange > 0 ? new CharacterAttack(Math.Clamp(specification.Verbs[0].Damage / 100, 0, 1), specification.Verbs[0].Seconds, specification.EffectiveRange) : null;
        }
        public static EquipmentFeature CombatWeapon(WeaponSpec specification) => new CombatWeaponFeature(specification);
        private sealed class Protection : EquipmentFeature
        {
            private readonly double resistance, wear, slash, pierce, blunt, durability;
            internal Protection(double resistance, double wear, double slash = 0, double pierce = 0, double blunt = 0, double durability = 100)
            { this.resistance = resistance; this.wear = wear; this.slash = slash; this.pierce = pierce; this.blunt = blunt; this.durability = durability; }
            public override double Defense(BodyDamageKind kind) => kind switch { BodyDamageKind.Slash => slash, BodyDamageKind.Pierce => pierce, _ => blunt };
            public override double MaximumDurability => durability;
            public override double Protect(double damage, double condition) => damage * (1 - resistance * condition);
            public override double ImpactWear(double incomingFraction) => incomingFraction * wear;
        }
        private sealed class Weapon : EquipmentFeature
        {
            private readonly CharacterAttack attack;
            internal Weapon(CharacterAttack attack) => this.attack = attack;
            public override bool ClaimsUse => true;
            public override CharacterAttack? Attack(double condition) => condition > 0 ? attack : null;
        }
        private sealed class Insulation : EquipmentFeature
        {
            private readonly double warmth;
            internal Insulation(double warmth) => this.warmth = warmth;
            public override double Warmth(double condition) => warmth * condition;
        }
        private sealed class FireProtectionFeature : EquipmentFeature
        {
            private readonly double resistance;
            internal FireProtectionFeature(double resistance) => this.resistance = resistance;
            public override double FireResistance(double condition) => resistance * condition;
        }
        public static EquipmentFeature FireProtection(double resistance)
        {
            if (!double.IsFinite(resistance) || resistance < 0 || resistance > 1)
                throw new ArgumentException("Invalid equipment fire resistance.");
            return new FireProtectionFeature(resistance);
        }
        public static EquipmentFeature Armor(double resistance, double impactWear)
        {
            if (!double.IsFinite(resistance) || resistance < 0 || resistance > 1 || !double.IsFinite(impactWear) || impactWear < 0)
                throw new ArgumentException("Invalid armor protection.");
            return new Protection(resistance, impactWear);
        }
        public static EquipmentFeature RatedArmor(double slash, double pierce, double blunt, double durability)
        {
            if (!double.IsFinite(slash) || slash < 0 || !double.IsFinite(pierce) || pierce < 0 || !double.IsFinite(blunt) || blunt < 0 || !double.IsFinite(durability) || durability <= 0) throw new ArgumentException("Invalid armor ratings.");
            return new Protection(0, 0, slash, pierce, blunt, durability);
        }
        public static EquipmentFeature PersonalWeapon(CharacterAttack attack) =>
            new Weapon(new CharacterAttack(attack.InjuryFraction, attack.Interval, attack.Range));
        public static EquipmentFeature Thermal(double warmth)
        {
            if (!double.IsFinite(warmth) || warmth < 0) throw new ArgumentException("Invalid clothing insulation.");
            return new Insulation(warmth);
        }
    }
    public sealed class EquipmentDefinition
    {
        public string Id { get; }
        public string Item { get; }
        public string Label { get; }
        public EquipmentLayer Layer { get; }
        public IReadOnlyList<EquipmentMountRequirement> Mounts { get; }
        public IReadOnlyList<string> ProtectionKinds { get; }
        public IReadOnlyList<EquipmentFeature> Features { get; }
        public double WearSeconds { get; }
        public bool ExclusiveMounts { get; }
        internal bool ProtectBoundSlotsOnly { get; }
        public EquipmentDefinition(string id, string item, string label, EquipmentLayer layer,
            EquipmentMountRequirement[] mounts, string[] protectionKinds, EquipmentFeature[] features, double wearSeconds = .6, bool occupiesMounts = false,
            bool protectBoundSlotsOnly = false)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(item) || string.IsNullOrWhiteSpace(label) || layer == null ||
                mounts == null || mounts.Length == 0 || protectionKinds == null || features == null || !double.IsFinite(wearSeconds) || wearSeconds < 0)
                throw new ArgumentException("Invalid equipment definition: " + id);
            var kinds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mount in mounts) if (mount.Kind == null || !kinds.Add(mount.Kind)) throw new ArgumentException("Missing or duplicate equipment mount: " + id);
            kinds.Clear(); foreach (var kind in protectionKinds) if (string.IsNullOrWhiteSpace(kind) || !kinds.Add(kind)) throw new ArgumentException("Invalid protection coverage: " + id);
            ExclusiveMounts = occupiesMounts;
            ProtectBoundSlotsOnly = protectBoundSlotsOnly;
            foreach (var feature in features)
            {
                if (feature == null) throw new ArgumentException("Missing equipment feature: " + id);
                ExclusiveMounts |= feature.ClaimsUse;
            }
            Id = id; Item = item; Label = label; Layer = layer; WearSeconds = wearSeconds;
            Mounts = Array.AsReadOnly((EquipmentMountRequirement[])mounts.Clone());
            ProtectionKinds = Array.AsReadOnly((string[])protectionKinds.Clone());
            Features = Array.AsReadOnly((EquipmentFeature[])features.Clone());
        }
    }
}
