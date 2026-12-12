using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WeaponRulesMigrationTests
    {
        [TestCase(0, WeaponRangeBand.Contact)]
        [TestCase(1, WeaponRangeBand.Contact)]
        [TestCase(1.001, WeaponRangeBand.Near)]
        [TestCase(5, WeaponRangeBand.Near)]
        [TestCase(5.001, WeaponRangeBand.Medium)]
        [TestCase(11, WeaponRangeBand.Medium)]
        [TestCase(11.001, WeaponRangeBand.Long)]
        [TestCase(18, WeaponRangeBand.Long)]
        [TestCase(18.001, WeaponRangeBand.OutOfRange)]
        public void Range_UsesOriginalDistanceBoundaries(double distance, WeaponRangeBand expected) =>
            Assert.That(WeaponRules.Range(distance), Is.EqualTo(expected));

        [Test]
        public void WeaponRange_RequiresAuthoredBandEvenInsideMaximumRange()
        {
            var weapon = Definition(ranges: new[] { new WeaponRangeProfile(WeaponRangeBand.Long, .9, 1) });
            Assert.That(weapon.MaximumRange, Is.EqualTo(24));
            Assert.That(weapon.TryReadRange(18, out var profile), Is.True);
            Assert.That(profile.Accuracy, Is.EqualTo(.9));
            Assert.That(weapon.TryReadRange(18.001, out _), Is.False);
            Assert.That(weapon.TryReadRange(24, out _), Is.False);
            Assert.That(weapon.TryReadRange(24.001, out _), Is.False);
            Assert.That(weapon.TryReadRange(-1, out _), Is.False);
            Assert.That(weapon.TryReadRange(double.NaN, out _), Is.False);
            var extended = Definition(ranges: new[] { new WeaponRangeProfile(WeaponRangeBand.OutOfRange, .4, .5) });
            Assert.That(extended.TryReadRange(24, out _), Is.True);
            Assert.That(extended.TryReadRange(25, out _), Is.False);
            var disabled = Definition(ranges: new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 0, 1) });
            Assert.That(disabled.TryReadRange(1, out _), Is.False);
        }

        [TestCase(WeaponQuality.Awful, .8)]
        [TestCase(WeaponQuality.Poor, .9)]
        [TestCase(WeaponQuality.Normal, 1)]
        [TestCase(WeaponQuality.Good, 1.1)]
        [TestCase(WeaponQuality.Excellent, 1.2)]
        [TestCase(WeaponQuality.Masterwork, 1.32)]
        [TestCase(WeaponQuality.Legendary, 1.48)]
        [TestCase(WeaponQuality.Mythic, 1.70)]
        public void Quality_PreservesAllEightOriginalMultipliers(WeaponQuality quality, double expected) =>
            Assert.That(WeaponRules.Quality(quality), Is.EqualTo(expected).Within(1e-12));

        [TestCase(WeaponFireMode.Aimed, 1.25, .1395)]
        [TestCase(WeaponFireMode.Rapid, .75, .0837)]
        [TestCase(WeaponFireMode.Suppressive, .55, .06138)]
        public void RangedHit_AppliesModeAndSuppression(WeaponFireMode mode, double multiplier, double expected)
        {
            Assert.That(WeaponRules.ModeAccuracy(mode), Is.EqualTo(multiplier));
            Assert.That(WeaponRules.RangedHit(4, 5, .8, mode, .5, .8, .75, 50), Is.EqualTo(expected).Within(1e-12));
        }

        [Test]
        public void Definition_OnlyEnablesAuthoredFireModes()
        {
            var weapon = Definition();
            Assert.That(weapon.Supports(WeaponFireMode.Aimed), Is.True);
            Assert.That(weapon.Supports(WeaponFireMode.Rapid), Is.False);
            Assert.That(weapon.Supports(WeaponFireMode.Suppressive), Is.False);
            Assert.That(weapon.Supports((WeaponFireMode)99), Is.False);
        }

        [Test]
        public void HitAndEvasion_PreserveOriginalCapsAndSuppressionThresholds()
        {
            Assert.That(WeaponRules.MeleeHit(8, 6, 4, 5, .8), Is.EqualTo(.648).Within(1e-12));
            Assert.That(WeaponRules.MeleeHit(100, 100, 0, 0, 1), Is.EqualTo(.95));
            Assert.That(WeaponRules.MeleeHit(0, 0, 100, 100, 1), Is.EqualTo(.1));
            Assert.That(WeaponRules.RangedHit(4, 5, .8, WeaponFireMode.Aimed, .5, .8, .75, 0), Is.EqualTo(.18).Within(1e-12));
            Assert.That(WeaponRules.RangedHit(100, 100, 1, WeaponFireMode.Aimed, 1, 1, 1, 0), Is.EqualTo(.95));
            Assert.That(WeaponRules.RangedHit(0, 0, 0, WeaponFireMode.Aimed, 1, 1, 1, 0), Is.EqualTo(.05));
            Assert.That(WeaponRules.Evasion(10, 4, .05, 39, false), Is.EqualTo(.082).Within(1e-12));
            Assert.That(WeaponRules.Evasion(10, 4, .05, 40, false), Is.EqualTo(.002).Within(1e-12));
            Assert.That(WeaponRules.Evasion(10, 4, .05, 75, false), Is.Zero);
            Assert.That(WeaponRules.Evasion(10, 4, .05, 0, true), Is.Zero);
        }

        [Test]
        public void Damage_UsesOriginalMeleeAndProjectileSkillContributions()
        {
            var sword = Sword();
            var bow = new WeaponVerb(WeaponAttackKind.Projectile, WeaponDamageKind.Pierce, 20, 18, .92, .035, 22);
            Assert.That(WeaponRules.Damage(sword, 100, 100, 8, 10, .8, 1.2, 1.1, .75, .88), Is.EqualTo(14.28768).Within(1e-10));
            Assert.That(WeaponRules.Damage(bow, 8, 6, 100, 100, 1.08, 1.1, 1.2, .8, .5), Is.EqualTo(13.97088).Within(1e-10));
            Assert.That(WeaponRules.Damage(sword, 0, 0, 0, 0, 0, 1, 1, 1, 1), Is.EqualTo(1));
        }

        [TestCase(WeaponDamageKind.Blunt, 10, 20, 52, 3)]
        [TestCase(WeaponDamageKind.Pierce, 30, 15, 89, 18)]
        [TestCase(WeaponDamageKind.Slash, 5, 20, 25, 0)]
        public void Armor_PreservesDamageAndRemainingPenetration(WeaponDamageKind kind, double penetration, double defense, double damage, double remaining)
        {
            Assert.That(WeaponRules.PenetratedDamage(kind, 100, ref penetration, defense), Is.EqualTo(damage).Within(1e-10));
            Assert.That(penetration, Is.EqualTo(remaining).Within(1e-10));
        }

        [TestCase(true, .4, 0)]
        [TestCase(true, .2, .09)]
        [TestCase(true, 0, .18)]
        [TestCase(false, 0, 0)]
        public void Misfire_OnlyAffectsGunpowderBelowFortyPercent(bool gunpowder, double condition, double expected) =>
            Assert.That(WeaponRules.Misfire(gunpowder, condition, .18), Is.EqualTo(expected).Within(1e-12));

        [Test]
        public void Suppression_UsesHitModeAndMinimumPressure()
        {
            var attack = new WeaponVerb(WeaponAttackKind.Projectile, WeaponDamageKind.Pierce, 20, 10, 1, .05, 12);
            Assert.That(WeaponRules.Suppression(attack, WeaponFireMode.Aimed, true), Is.EqualTo(10));
            Assert.That(WeaponRules.Suppression(attack, WeaponFireMode.Suppressive, true), Is.EqualTo(30));
            Assert.That(WeaponRules.Suppression(attack, WeaponFireMode.Aimed, false), Is.EqualTo(1.6).Within(1e-12));
            Assert.That(WeaponRules.Suppression(attack, WeaponFireMode.Suppressive, false), Is.EqualTo(16));
            var weak = new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Blunt, 1, 0, 1, 0);
            Assert.That(WeaponRules.Suppression(weak, WeaponFireMode.Rapid, true), Is.EqualTo(2));
            Assert.That(WeaponRules.Suppression(weak, WeaponFireMode.Suppressive, false), Is.EqualTo(8));
        }

        [Test]
        public void Definition_CopiesArraysAndRejectsCollectionWrites()
        {
            var verbs = new[] { Sword() };
            var ranges = new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1) };
            var ammunition = new[] { new AmmunitionSpec("ammo:arrow", AmmunitionEffects.None) };
            var weapon = Definition(verbs, ranges, ammunition);
            verbs[0] = new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Blunt, 99, 0, 1, 0);
            ranges[0] = new WeaponRangeProfile(WeaponRangeBand.Contact, .1, .1);
            ammunition[0] = new AmmunitionSpec("ammo:other", AmmunitionEffects.Burning);
            Assert.That(weapon.Verbs[0].Damage, Is.EqualTo(10));
            Assert.That(weapon.Ranges[0].Accuracy, Is.EqualTo(1));
            Assert.That(weapon.Ammunition[0].Item, Is.EqualTo("ammo:arrow"));
            Assert.That(weapon.Verbs, Is.Not.InstanceOf<WeaponVerb[]>());
            Assert.Throws<NotSupportedException>(() => ((IList<WeaponVerb>)weapon.Verbs)[0] = verbs[0]);
            Assert.Throws<NotSupportedException>(() => ((IList<WeaponRangeProfile>)weapon.Ranges)[0] = ranges[0]);
            Assert.Throws<NotSupportedException>(() => ((IList<AmmunitionSpec>)weapon.Ammunition)[0] = ammunition[0]);
        }

        [Test]
        public void Definition_RejectsAmbiguousOrIncompleteRelationships()
        {
            var range = new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1);
            var ammo = new AmmunitionSpec("ammo:arrow", AmmunitionEffects.None);
            Assert.Throws<ArgumentException>(() => Definition(ranges: new[] { range, range }));
            Assert.Throws<ArgumentException>(() => Definition(ammunition: new[] { ammo, ammo }));
            Assert.Throws<ArgumentException>(() => Definition(ammunition: new AmmunitionSpec[] { null }));
            Assert.Throws<ArgumentException>(() => Definition(verbs: Array.Empty<WeaponVerb>()));
            Assert.Throws<ArgumentException>(() => Definition(verbs: new[] { default(WeaponVerb) }));
            Assert.Throws<ArgumentException>(() => Definition(verbs: new[] { new WeaponVerb(WeaponAttackKind.Projectile, WeaponDamageKind.Pierce, 10, 1, 1, 0, 12) }));
            Assert.Throws<ArgumentException>(() => Definition(maximumRange: double.NaN));
            Assert.Throws<ArgumentException>(() => new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Slash, double.NaN, 1, 1, 0));
            Assert.Throws<ArgumentException>(() => new WeaponVerb(WeaponAttackKind.Projectile, WeaponDamageKind.Pierce, 10, 1, 1, 0, 0));
            Assert.Throws<ArgumentException>(() => new WeaponRangeProfile(WeaponRangeBand.Contact, -1, 1));
            Assert.Throws<ArgumentException>(() => new AmmunitionSpec("ammo:bad", (AmmunitionEffects)256));
            Assert.Throws<ArgumentException>(() => new WeaponMaterialSpec("material:bad", 1, 1, 0, 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => WeaponRules.Quality((WeaponQuality)99));
        }

        private static WeaponVerb Sword() => new(WeaponAttackKind.Melee, WeaponDamageKind.Slash, 10, 7, 1.05, .08);
        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void PositiveGasExposureRequiresAnExplicitChannel(string channel)
        {
            Assert.Throws<ArgumentException>(() => Definition(smokeExposure: .25, dischargeGas: channel));
            Assert.Throws<ArgumentException>(() => new AmmunitionSpec("ammo:gas", AmmunitionEffects.SmokeScreen,
                airborneExposure: .5, airborneGas: channel));
        }

        [TestCase(WeaponRangeBand.Contact, 1.2, 1.35)]
        [TestCase(WeaponRangeBand.Near, 1.1, 1.25)]
        [TestCase(WeaponRangeBand.Medium, .65, .8)]
        [TestCase(WeaponRangeBand.Long, .35, .45)]
        [TestCase(WeaponRangeBand.OutOfRange, .35, .45)]
        public void ExistingDefinitionCalls_PreserveTraitAndAmmunitionDamageDefaults(WeaponRangeBand band, double shotgun, double scatter)
        {
            var tuning = Definition().TraitTuning;
            Assert.That(tuning.BurstRounds, Is.EqualTo(3));
            Assert.That(tuning.AdditionalRoundDamage, Is.EqualTo(.55));
            Assert.That(tuning.PoweredMultiplier, Is.EqualTo(1.15));
            Assert.That(tuning.DepletedMultiplier, Is.EqualTo(.75));
            Assert.That(tuning.PowerCost, Is.EqualTo(5));
            Assert.That(tuning.ArmorWearMultiplier, Is.EqualTo(1.75));
            Assert.That(tuning.SuppressionMultiplier, Is.EqualTo(1.75));
            Assert.That(tuning.ShotgunDamage.At(band), Is.EqualTo(shotgun));
            var ammo = new AmmunitionSpec("ammo", AmmunitionEffects.Scatter | AmmunitionEffects.ConstructPiercing);
            Assert.That(ammo.DamageAt(band, false), Is.EqualTo(scatter).Within(1e-12));
            Assert.That(ammo.DamageAt(band, true), Is.EqualTo(scatter * 1.35).Within(1e-12));
        }

        [Test]
        public void RangeScaling_CopiesAuthoredValuesAndUsesNeutralMultiplierForUnspecifiedBands()
        {
            var rows = new[] { new WeaponRangeDamage(WeaponRangeBand.Contact, 2), new WeaponRangeDamage(WeaponRangeBand.Medium, 0) };
            var scaling = new WeaponRangeScaling(rows);
            rows[0] = new WeaponRangeDamage(WeaponRangeBand.Contact, 9);
            Assert.That(scaling.At(WeaponRangeBand.Contact), Is.EqualTo(2));
            Assert.That(scaling.At(WeaponRangeBand.Medium), Is.Zero);
            Assert.That(scaling.At(WeaponRangeBand.Near), Is.EqualTo(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => scaling.At((WeaponRangeBand)99));
        }

        [Test]
        public void RangeScaling_RejectsNullDuplicateAndInvalidRows()
        {
            var contact = new WeaponRangeDamage(WeaponRangeBand.Contact, 1);
            Assert.Throws<ArgumentNullException>(() => new WeaponRangeScaling(null));
            Assert.Throws<ArgumentException>(() => new WeaponRangeScaling(new[] { contact, contact }));
            Assert.Throws<ArgumentException>(() => new WeaponRangeDamage((WeaponRangeBand)99, 1));
            Assert.Throws<ArgumentException>(() => new WeaponRangeDamage(WeaponRangeBand.Contact, -1));
            Assert.Throws<ArgumentException>(() => new WeaponRangeDamage(WeaponRangeBand.Near, double.NaN));
            Assert.Throws<ArgumentException>(() => new WeaponRangeDamage(WeaponRangeBand.Medium, double.PositiveInfinity));
        }

        [Test]
        public void TraitAndAmmunitionTuning_RejectInvalidNumbersAndAcceptZeroMultipliers()
        {
            Assert.Throws<ArgumentException>(() => new WeaponTraitTuning(burstRounds: 0));
            Assert.Throws<ArgumentException>(() => new WeaponTraitTuning(additionalRoundDamage: double.NaN));
            Assert.Throws<ArgumentException>(() => new WeaponTraitTuning(poweredMultiplier: -1));
            Assert.Throws<ArgumentException>(() => new WeaponTraitTuning(depletedMultiplier: double.PositiveInfinity));
            Assert.Throws<ArgumentException>(() => new WeaponTraitTuning(powerCost: -1));
            Assert.Throws<ArgumentException>(() => new WeaponTraitTuning(armorWearMultiplier: double.NaN));
            Assert.Throws<ArgumentException>(() => new WeaponTraitTuning(suppressionMultiplier: -1));
            Assert.Throws<ArgumentException>(() => new AmmunitionSpec("ammo", AmmunitionEffects.ConstructPiercing, constructDamage: double.NaN));
            Assert.Throws<ArgumentException>(() => new AmmunitionSpec("ammo", AmmunitionEffects.ConstructPiercing, constructDamage: -1));
            var tuning = new WeaponTraitTuning(burstRounds: 1, additionalRoundDamage: 0, poweredMultiplier: 0,
                depletedMultiplier: 0, powerCost: 0, armorWearMultiplier: 0, suppressionMultiplier: 0);
            Assert.That(tuning.PowerCost, Is.Zero);
            Assert.That(new AmmunitionSpec("ammo", AmmunitionEffects.ConstructPiercing, constructDamage: 0)
                .DamageAt(WeaponRangeBand.Contact, true), Is.Zero);
        }

        private static WeaponSpec Definition(WeaponVerb[] verbs = null, WeaponRangeProfile[] ranges = null, AmmunitionSpec[] ammunition = null, double maximumRange = 24,
            double smokeExposure = 0, string dischargeGas = null) =>
            new("weapon:test", verbs ?? new[] { Sword() }, ranges ?? new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1) },
                maximumRange, ammunition ?? Array.Empty<AmmunitionSpec>(), 0, 0, WeaponModes.Aimed, false, 0, smokeExposure, 0, 100,
                new WeaponMaterialSpec("material:iron", 1, 1, 1, 1, 1), dischargeGas: dischargeGas);
    }
}
