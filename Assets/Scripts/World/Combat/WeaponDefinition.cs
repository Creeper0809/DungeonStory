using System;
using System.Collections.Generic;

namespace DungeonStory.World.Combat
{
    public enum WeaponAttackKind { Melee, Projectile, RecoverableThrow }
    public enum WeaponDamageKind { Slash, Pierce, Blunt }
    public enum WeaponRangeBand { Contact, Near, Medium, Long, OutOfRange }
    public enum WeaponFireMode { Aimed, Rapid, Suppressive }
    public enum WeaponQuality { Awful, Poor, Normal, Good, Excellent, Masterwork, Legendary, Mythic }
    [Flags] public enum WeaponModes { Aimed = 1, Rapid = 2, Suppressive = 4 }
    [Flags] public enum WeaponTraits { None = 0, RepeatingBurst = 1, ShotgunSuppression = 2, ArmorBreaker = 4, PullOnHit = 8, Powered = 16 }
    [Flags] public enum AmmunitionEffects { None = 0, Burning = 1, SmokeScreen = 2, Scatter = 4, SignalSupport = 8, ConstructPiercing = 16, RuneDamage = 32, Tranquilized = 64, ManaBlocked = 128 }

    public readonly struct WeaponVerb
    {
        public WeaponAttackKind Kind { get; }
        public WeaponDamageKind DamageKind { get; }
        public double Damage { get; }
        public double Penetration { get; }
        public double Seconds { get; }
        public double Tracking { get; }
        public double ProjectileSpeed { get; }
        public bool PhysicalProjectile { get; }
        public WeaponVerb(WeaponAttackKind kind, WeaponDamageKind damageKind, double damage, double penetration, double seconds, double tracking, double projectileSpeed = 0, bool physicalProjectile = true)
        {
            if (!Enum.IsDefined(typeof(WeaponAttackKind), kind) || !Enum.IsDefined(typeof(WeaponDamageKind), damageKind) ||
                !WeaponRules.Nonnegative(damage) || !WeaponRules.Nonnegative(penetration) || !WeaponRules.Positive(seconds) ||
                !WeaponRules.Unit(tracking) || !WeaponRules.Nonnegative(projectileSpeed) || kind != WeaponAttackKind.Melee && projectileSpeed <= 0)
                throw new ArgumentException("Invalid weapon attack.");
            PhysicalProjectile=physicalProjectile;
            Kind = kind; DamageKind = damageKind; Damage = damage; Penetration = penetration; Seconds = seconds; Tracking = tracking; ProjectileSpeed = projectileSpeed;
        }
    }
    public readonly struct WeaponRangeProfile
    {
        public WeaponRangeBand Band { get; }
        public double Accuracy { get; }
        public double Damage { get; }
        public WeaponRangeProfile(WeaponRangeBand band, double accuracy, double damage)
        {
            if (!Enum.IsDefined(typeof(WeaponRangeBand), band) || !WeaponRules.Nonnegative(accuracy) || !WeaponRules.Nonnegative(damage)) throw new ArgumentException("Invalid weapon distance profile.");
            Band = band; Accuracy = accuracy; Damage = damage;
        }
    }
    public sealed class WeaponMaterialSpec
    {
        public string Id { get; }
        public string Label { get; }
        public double Damage { get; }
        public double Penetration { get; }
        public double Durability { get; }
        public double Weight { get; }
        public double Value { get; }
        public WeaponMaterialSpec(string id, double damage, double penetration, double durability, double weight, double value, string label = null)
        {
            if (string.IsNullOrWhiteSpace(id) || !WeaponRules.Positive(damage) || !WeaponRules.Positive(penetration) || !WeaponRules.Positive(durability) || !WeaponRules.Positive(weight) || !WeaponRules.Positive(value)) throw new ArgumentException("Invalid weapon material.");
            Id = id; Label = label ?? id; Damage = damage; Penetration = penetration; Durability = durability; Weight = weight; Value = value;
        }
    }
    public sealed class AmmunitionSpec
    {
        public string ImpactTag { get; }
        public string Item { get; }
        public AmmunitionEffects Effects { get; }
        public double Damage { get; }
        public double Penetration { get; }
        public double Suppression { get; }
        public double Potency { get; }
        public double Duration { get; }
        public bool Nonlethal { get; }
        public double AirborneExposure { get; }
        public string AirborneGas { get; }
        public WeaponRangeScaling ScatterDamage { get; }
        public double ConstructDamage { get; }
        public AmmunitionSpec(string item, AmmunitionEffects effects, double damage = 1, double penetration = 1, double suppression = 1, double potency = 0, double duration = 0, bool nonlethal = false, double airborneExposure = 0, string airborneGas = null,
            WeaponRangeScaling scatterDamage = null, double constructDamage = 1.35, string impactTag = null)
        {
            if (string.IsNullOrWhiteSpace(item) || (effects & ~(AmmunitionEffects)255) != 0 || !WeaponRules.Nonnegative(damage) || !WeaponRules.Nonnegative(penetration) ||
                !WeaponRules.Nonnegative(suppression) || !WeaponRules.Nonnegative(potency) || !WeaponRules.Nonnegative(duration) || !WeaponRules.Nonnegative(airborneExposure) || !WeaponRules.Nonnegative(constructDamage) ||
                airborneExposure > 0 && string.IsNullOrWhiteSpace(airborneGas)) throw new ArgumentException("Invalid ammunition or missing airborne gas.");
            Item = item; Effects = effects; Damage = damage; Penetration = penetration; Suppression = suppression; Potency = potency; Duration = duration; Nonlethal = nonlethal; AirborneExposure = airborneExposure;
            AirborneGas = airborneGas;
            if (impactTag != null) CombatDefinitionRules.Key(impactTag);
            ImpactTag = impactTag;
            ScatterDamage = scatterDamage ?? WeaponRangeScaling.LegacyScatter; ConstructDamage = constructDamage;
        }
        public double DamageAt(WeaponRangeBand band, bool construct)
        {
            double value = Damage;
            if ((Effects & AmmunitionEffects.Scatter) != 0) value *= ScatterDamage.At(band);
            if (construct && (Effects & AmmunitionEffects.ConstructPiercing) != 0) value *= ConstructDamage;
            return value;
        }
    }
    public sealed class WeaponHandlingSettings
    {
        internal static readonly WeaponHandlingSettings Standard = new();
        public double MinimumHoldSeconds { get; }
        public double SwitchAdvantage { get; }
        public WeaponHandlingSettings(double minimumHoldSeconds = 1.5, double switchAdvantage = .25)
        {
            if (!WeaponRules.Nonnegative(minimumHoldSeconds) || !WeaponRules.Nonnegative(switchAdvantage))
                throw new ArgumentException("Invalid weapon handling settings.");
            MinimumHoldSeconds = minimumHoldSeconds; SwitchAdvantage = switchAdvantage;
        }
    }

    public sealed class WeaponSpec
    {
        public string ImpactTag { get; }
        public string Id { get; }
        public IReadOnlyList<WeaponVerb> Verbs { get; }
        public IReadOnlyList<WeaponRangeProfile> Ranges { get; }
        public IReadOnlyList<AmmunitionSpec> Ammunition { get; }
        public WeaponMaterialSpec Material { get; }
        public double MaximumRange { get; }
        public double EffectiveRange { get; }
        public int MagazineCapacity { get; }
        public double ReloadSeconds { get; }
        public WeaponModes Modes { get; }
        public bool Gunpowder { get; }
        public double MaximumMisfireChance { get; }
        public double SmokeExposure { get; }
        public string DischargeGas { get; }
        public double ManaCost { get; }
        public double MaximumDurability { get; }
        public WeaponTraits Traits { get; }
        public WeaponTraitTuning TraitTuning { get; }
        public WeaponHandlingSettings Handling { get; }
        public double GrowthBaseMultiplier { get; }
        public WeaponSpec(string id, WeaponVerb[] verbs, WeaponRangeProfile[] ranges, double maximumRange,
            AmmunitionSpec[] ammunition, int magazineCapacity, double reloadSeconds, WeaponModes modes,
            bool gunpowder, double maximumMisfireChance, double smokeExposure, double manaCost, double maximumDurability,
            WeaponMaterialSpec material, WeaponTraits traits = WeaponTraits.None, double growthBaseMultiplier = 1, string dischargeGas = null,
            WeaponTraitTuning traitTuning = null, WeaponHandlingSettings handling = null, string impactTag = null)
        {
            if (string.IsNullOrWhiteSpace(id) || verbs == null || verbs.Length == 0 || ranges == null || ranges.Length == 0 || ammunition == null ||
                !WeaponRules.Positive(maximumRange) || magazineCapacity < 0 || !WeaponRules.Nonnegative(reloadSeconds) || modes == 0 || ((int)modes & ~7) != 0 ||
                !WeaponRules.Unit(maximumMisfireChance) || !WeaponRules.Nonnegative(smokeExposure) || !WeaponRules.Nonnegative(manaCost) || !WeaponRules.Positive(maximumDurability) ||
                material == null || ((int)traits & ~31) != 0 || !WeaponRules.Positive(growthBaseMultiplier) ||
                smokeExposure > 0 && string.IsNullOrWhiteSpace(dischargeGas)) throw new ArgumentException("Invalid weapon definition or missing discharge gas: " + id);
            var bands = new HashSet<WeaponRangeBand>(); foreach (var row in ranges) if (!bands.Add(row.Band)) throw new ArgumentException("Duplicate weapon distance band: " + id);
            var items = new HashSet<string>(StringComparer.Ordinal); foreach (var ammo in ammunition) if (ammo == null || !items.Add(ammo.Item)) throw new ArgumentException("Missing or duplicate ammunition: " + id);
            foreach (var verb in verbs) if (verb.Seconds <= 0 || verb.Kind == WeaponAttackKind.Projectile && (ammunition.Length == 0 || magazineCapacity <= 0)) throw new ArgumentException("Projectile requires ammunition and a magazine: " + id);
            Id = id; Verbs = Array.AsReadOnly((WeaponVerb[])verbs.Clone()); Ranges = Array.AsReadOnly((WeaponRangeProfile[])ranges.Clone()); Ammunition = Array.AsReadOnly((AmmunitionSpec[])ammunition.Clone());
            MaximumRange = maximumRange;
            double reach = 0; foreach (var r in ranges) if (r.Accuracy > 0 && r.Damage > 0) reach = Math.Max(reach, r.Band switch { WeaponRangeBand.Contact => 1, WeaponRangeBand.Near => 5, WeaponRangeBand.Medium => 11, WeaponRangeBand.Long => 18, _ => maximumRange });
            EffectiveRange = Math.Min(maximumRange, reach); MagazineCapacity = magazineCapacity; ReloadSeconds = reloadSeconds; Modes = modes; Gunpowder = gunpowder;
            MaximumMisfireChance = maximumMisfireChance; SmokeExposure = smokeExposure; ManaCost = manaCost; MaximumDurability = maximumDurability; Material = material; Traits = traits; GrowthBaseMultiplier = growthBaseMultiplier;
            DischargeGas = dischargeGas; TraitTuning = traitTuning ?? WeaponTraitTuning.Legacy;
            Handling = handling ?? WeaponHandlingSettings.Standard;
            if (impactTag != null) CombatDefinitionRules.Key(impactTag);
            ImpactTag = impactTag;
        }
        public bool Supports(WeaponFireMode mode) => (uint)(int)mode < 3 && (Modes & (WeaponModes)(1 << (int)mode)) != 0;
        public bool TryReadRange(double distance, out WeaponRangeProfile profile)
        {
            profile = default; if (!WeaponRules.Nonnegative(distance) || distance > MaximumRange) return false;
            var band = WeaponRules.Range(distance); for (int i = 0; i < Ranges.Count; i++) { var row = Ranges[i]; if (row.Band == band) { profile = row; return row.Accuracy > 0 && row.Damage > 0; } } return false;
        }
    }
}
