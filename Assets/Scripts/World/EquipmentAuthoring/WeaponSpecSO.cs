using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Combat weapon")]
    public sealed class WeaponSpecSO : EquipmentFeatureSO
    {
        [Serializable] private struct Range
        {
            [SerializeField] private WeaponRangeBand band;
            [SerializeField] private double accuracy, damage;
            internal WeaponRangeProfile Compile() => new(band, accuracy, damage);
        }
        [Serializable] private struct RangeDamage
        {
            [SerializeField] private WeaponRangeBand band;
            [SerializeField] private double multiplier;
            internal RangeDamage(WeaponRangeBand band, double multiplier) { this.band = band; this.multiplier = multiplier; }
            internal WeaponRangeDamage Compile() => new(band, multiplier);
        }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private WorldTagSO impactTag;
        [SerializeField] private WeaponAttackSO[] attacks = Array.Empty<WeaponAttackSO>();
        [SerializeField] private Range[] ranges = Array.Empty<Range>();
        [SerializeField] private AmmunitionSpecSO[] ammunition = Array.Empty<AmmunitionSpecSO>();
        [SerializeField] private WeaponMaterialSO defaultMaterial;
        [SerializeField] private double maximumRange = 1, reloadSeconds, maximumMisfireChance, smokeExposure, manaCost;
        [SerializeField] private EnvironmentChannelSO dischargeGas;
        [SerializeField] private double maximumDurability = 100, growthBaseMultiplier = 1;
        [SerializeField] private int magazineCapacity;
        [SerializeField] private WeaponModes modes = WeaponModes.Aimed;
        [SerializeField] private WeaponTraits traits;
        [SerializeField] private bool gunpowder;
        [SerializeField, Min(0)] private float minimumWeaponHoldSeconds = 1.5f, weaponSwitchAdvantage = .25f;
        [Header("Trait parameters (enabled by Traits)")]
        [SerializeField] private int burstRounds = 3;
        [SerializeField] private double additionalRoundDamage = .55;
        [SerializeField] private double poweredMultiplier = 1.15, depletedMultiplier = .75, powerCost = 5;
        [SerializeField] private double armorWearMultiplier = 1.75, suppressionMultiplier = 1.75;
        [SerializeField, Min(.01f)] private double pullImpulse = 180;
        [SerializeField] private RangeDamage[] shotgunDamage =
        {
            new(WeaponRangeBand.Contact, 1.2), new(WeaponRangeBand.Near, 1.1),
            new(WeaponRangeBand.Medium, .65), new(WeaponRangeBand.Long, .35), new(WeaponRangeBand.OutOfRange, .35)
        };

        internal override void ValidateGasReferences(Predicate<EnvironmentChannelSO> registeredGas)
        {
            if (smokeExposure > 0 && (!dischargeGas || !dischargeGas.IsGas || registeredGas != null && !registeredGas(dischargeGas)))
                throw new ArgumentException("Missing or unregistered weapon discharge gas on " + name);
            if (ammunition == null) throw new ArgumentException("Missing ammunition list on " + name);
            foreach (var round in ammunition)
            {
                if (!round) throw new ArgumentException("Missing ammunition on " + name);
                round.ValidateGasReferences(registeredGas);
            }
        }

        public WeaponSpec CompileWeapon()
        {
            if (attacks == null || ranges == null || ammunition == null || defaultMaterial == null)
                throw new ArgumentException("Missing weapon relationship on " + name);
            if (!float.IsFinite(minimumWeaponHoldSeconds) || minimumWeaponHoldSeconds < 0
                || !float.IsFinite(weaponSwitchAdvantage) || weaponSwitchAdvantage < 0)
                throw new ArgumentException("Weapon hold seconds and switch advantage must be finite and nonnegative on " + name);
            ValidateGasReferences(null);
            var verbs = new WeaponVerb[attacks.Length];
            for (int i = 0; i < verbs.Length; i++)
                verbs[i] = attacks[i] != null ? attacks[i].Compile() : throw new ArgumentException($"Missing attack on {name}[{i}].");
            var distances = new WeaponRangeProfile[ranges.Length];
            for (int i = 0; i < distances.Length; i++) distances[i] = ranges[i].Compile();
            var rounds = new AmmunitionSpec[ammunition.Length];
            for (int i = 0; i < rounds.Length; i++)
                rounds[i] = ammunition[i] != null ? ammunition[i].Compile() : throw new ArgumentException($"Missing ammunition on {name}[{i}].");
            if (shotgunDamage == null) throw new ArgumentException("Missing shotgun damage scaling on " + name);
            var shotgun = new WeaponRangeDamage[shotgunDamage.Length];
            for (int i = 0; i < shotgun.Length; i++) shotgun[i] = shotgunDamage[i].Compile();
            var tuning = new WeaponTraitTuning(burstRounds, additionalRoundDamage, poweredMultiplier, depletedMultiplier,
                powerCost, armorWearMultiplier, suppressionMultiplier, new WeaponRangeScaling(shotgun), pullImpulse);
            return new WeaponSpec(WorldContentKey.Require(id, name), verbs, distances, maximumRange, rounds,
                magazineCapacity, reloadSeconds, modes, gunpowder, maximumMisfireChance, smokeExposure, manaCost,
                maximumDurability, defaultMaterial.Compile(), traits, growthBaseMultiplier, dischargeGas ? dischargeGas.Id : null, tuning,
                new WeaponHandlingSettings(minimumWeaponHoldSeconds, weaponSwitchAdvantage), impactTag ? impactTag.Key : null);
        }
        public override EquipmentFeature Compile() => EquipmentFeatures.CombatWeapon(CompileWeapon());
    }
}
