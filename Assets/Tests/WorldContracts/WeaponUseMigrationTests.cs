using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WeaponUseMigrationTests
    {
        private sealed class Hands : IBodyAttachments
        {
            public bool Functional = true;
            public long AttachmentRevision(string actor) => Functional ? 1 : 2;
            public string ReadBodyPlan(string actor) => "body";
            public bool HasAttachment(string actor, string slot, string kind) => slot == "hand" && kind == "hand";
            public bool CanUseAttachment(string actor, string slot, double minimum) => Functional && slot == "hand";
            public void CollectCompatibleAttachments(string actor, string kind, double minimum, List<BodyAttachmentPoint> output)
            { output.Clear(); if (kind == "hand" && Functional) output.Add(new BodyAttachmentPoint("hand", 1)); }
        }
        private sealed class World : IWeaponWorld, IAttackPractice
        {
            private sealed class Claim : IWeaponAmmoClaim
            {
                private readonly StockReservation reservation;
                public string Item { get; }
                public int Units { get; }
                public Claim(string item, int units, StockReservation reservation) { Item = item; Units = units; this.reservation = reservation; }
                public bool Consume() => reservation.Consume();
                public bool Release() => reservation.Release();
            }
            public EquipmentRuntime Equipment;
            public readonly StockInventory Bag = new(100, requiresIdentity: id => id == "weapon");
            public readonly List<WeaponOutcome> Outcomes = new();
            public readonly List<(string Actor, WeaponAttackKind Kind, double Seconds)> Attacks = new();
            public double MeleeSpeed = 1;
            public double AttackInterval(string actor, WeaponAttackKind kind, double seconds) =>
                kind == WeaponAttackKind.Melee ? seconds / MeleeSpeed : seconds;
            public void CreditAttack(string actor, WeaponAttackKind kind, double interval) => Attacks.Add((actor, kind, interval));
            public readonly List<(string Target, WeaponGasExposure Airborne)> Statuses = new();
            public readonly List<double> Suppressions = new();
            public bool DefenderConstruct, EraseTargetOnHit, TargetErased;
            public bool DefenderHasBody=true;
            public int PullCalls;
            public double Mana = 100, Injury;
            public bool TryReadCombatant(string actor, out CombatantStats value) { value = new CombatantStats(false, construct: actor == "b" && DefenderConstruct,hasBody:actor!="b"||DefenderHasBody); return actor == "a" || actor == "b"&&!TargetErased; }
            public bool TrySpendMana(string actor, double amount) { if (amount > Mana) return false; Mana -= amount; return true; }
            public bool TryApplyWeaponDamage(string target, uint seed, WeaponDamage harm) { Injury += harm.Amount;if(EraseTargetOnHit)TargetErased=true; return true; }
            public void ApplyWeaponStatus(WeaponEngagement engagement, AmmunitionEffects effects, double potency, double duration, double suppression, WeaponGasExposure airborne)
            { Statuses.Add((engagement.Defender, airborne)); Suppressions.Add(suppression); }
            public bool TryReserveAmmunition(string actor, string owner, string item, int maximum, out IWeaponAmmoClaim claim)
            {
                claim = null; int units = Math.Min(maximum, Bag.Available(item));
                if (units == 0 || !Bag.TryReserve(owner, item, units, out var reservation)) return false;
                claim = new Claim(item, units, reservation); return true;
            }
            public bool TryResumeAmmunition(string actor, string owner, string item, int units, out IWeaponAmmoClaim claim)
            {
                if (!TryReserveAmmunition(actor, owner, item, units, out claim)) return false;
                if (claim.Units == units) return true; Assert.That(claim.Release(), Is.True); claim = null; return false;
            }
            public bool TryReturnAmmunition(string actor, string item, int units) => Bag.TryAdd(item, units);
            public bool TryDropWeapon(string actor, string instance, string site, int x, int y) => Equipment.TryDropWeapon(actor, instance, site, x, y);
            public void PullTarget(string target, WeaponEngagement context) { PullCalls++; }
            public void PublishWeaponOutcome(WeaponOutcome outcome) => Outcomes.Add(outcome);
        }
        private sealed class Fixture
        {
            public readonly World World = new();
            public readonly Hands Body = new();
            public readonly ItemInstances Items = new(id => id == "weapon");
            public readonly EquipmentRuntime Equipment;
            public readonly WeaponSpec Spec;
            public string Instance;
            public Fixture(WeaponAttackKind kind = WeaponAttackKind.Projectile, double mana = 0, bool restore = false, WeaponSpec spec = null)
            {
                Items.RegisterContainer("bag", World.Bag);
                Equipment = new EquipmentRuntime(Items, Body, _ => "bag", () => true, null);
                Spec = spec ?? new WeaponSpec("spec", new[] { new WeaponVerb(kind, WeaponDamageKind.Pierce, 10, 7, .2, 0, 20) },
                    new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1), new WeaponRangeProfile(WeaponRangeBand.Near, 1, 1) }, 5,
                    kind == WeaponAttackKind.Projectile ? new[] { new AmmunitionSpec("ammo", AmmunitionEffects.None) } : Array.Empty<AmmunitionSpec>(),
                    kind == WeaponAttackKind.Projectile ? 6 : 0, .5, WeaponModes.Aimed, false, 0, 0, mana, 100,
                    new WeaponMaterialSpec("steel", 1, 1, 1, 1, 1));
                Equipment.Configure(new[] { new EquipmentDefinition("definition", "weapon", "weapon", new EquipmentLayer("hand", 0),
                    new[] { new EquipmentMountRequirement("hand") }, Array.Empty<string>(), new[] { EquipmentFeatures.CombatWeapon(Spec) }) });
                World.Equipment = Equipment; Equipment.BindWeapons(World);
                if (!restore) { Assert.That(Items.TryCreate("bag", "weapon", out Instance), Is.True); Assert.That(Equipment.TryWearInitial("a", Instance, out var why), Is.True, why); }
            }
            public void Tick(bool attack = true, int distance = 1)
            { Equipment.AdvanceWeapons(.1); if (attack) Equipment.WeaponUse.AdvanceWeapon(new WeaponEngagement("a", "b", "home", 0, 0, distance, 0, true), .1); }
            public WeaponUseView Read() { Assert.That(Equipment.Query.TryReadWeapon("a", out var v), Is.True); return v; }
        }
        [Test] public void MeleePracticeShortensFirstAndRepeatIntervalsAndCreditsOnlyReleasedAttacks()
        {
            var f = new Fixture(WeaponAttackKind.Melee);
            f.World.MeleeSpeed = 1.1;
            var engagement = new WeaponEngagement("a", "b", "home", 0, 0, 1, 0, true);
            void Step(double seconds)
            {
                f.Equipment.AdvanceWeapons(seconds);
                f.Equipment.WeaponUse.AdvanceWeapon(engagement, seconds);
            }

            for (int completed = 0; completed < 2; completed++)
            {
                Step(.17);
                Assert.That(f.World.Attacks.Count, Is.EqualTo(completed));
                Step(.02);
                Assert.That(f.World.Attacks.Count, Is.EqualTo(completed + 1));
                var attack = f.World.Attacks[completed];
                Assert.That(attack.Actor, Is.EqualTo("a"));
                Assert.That(attack.Kind, Is.EqualTo(WeaponAttackKind.Melee));
                Assert.That(attack.Seconds, Is.EqualTo(.2 / 1.1).Within(1e-9));
            }
        }

        [TestCase(false)] [TestCase(true)]
        public void AStrikeUsesThePreDamageBodyContractEvenWhenTheTargetDisappears(bool hasBody)
        {
            var f=new Fixture(spec:TunedWeapon(WeaponTraits.PullOnHit,new WeaponTraitTuning(),kind:WeaponAttackKind.Melee));
            f.World.DefenderConstruct=true;f.World.DefenderHasBody=hasBody;f.World.EraseTargetOnHit=true;
            for(int i=0;i<100&&f.World.Injury==0;i++)f.Tick();
            Assert.That(f.World.Injury,Is.GreaterThan(0));Assert.That(f.World.TargetErased,Is.True);
            Assert.That(f.World.TryReadCombatant("b",out _),Is.False);
            Assert.That(f.World.PullCalls,Is.EqualTo(hasBody?1:0));
            Assert.That(f.World.Statuses.Count>0,Is.EqualTo(hasBody),"Construct bodies retain body effects; physical structures never receive them, including their destroying hit.");
        }

        [Test] public void LoadedAmmunitionMassMovesFromBagToWeaponAndReturnsWithoutDuplication()
        {
            var f=new Fixture();
            int Mass(string item)=>item=="weapon"?2000:item=="ammo"?100:0;
            Assert.That(f.World.Bag.TryAdd("ammo",10),Is.True);
            long Total()=>f.World.Bag.ReadMassGrams(Mass)+f.Equipment.ReadLoadedAmmunitionMassGrams("a",Mass);
            Assert.That(Total(),Is.EqualTo(3000));
            Assert.That(f.Equipment.Commands.TryReloadWeapon("a",out _),Is.True);
            Assert.That(f.Equipment.ReadLoadedAmmunitionMassGrams("a",Mass),Is.Zero,"Reload reservations remain in the original bag.");
            for(int i=0;i<10;i++)f.Tick(false);
            Assert.That(f.Read().Loaded,Is.EqualTo(6));
            Assert.That(f.Equipment.ReadLoadedAmmunitionMassGrams("a",Mass),Is.EqualTo(600));
            Assert.That(Total(),Is.EqualTo(3000));
            Assert.That(f.Equipment.Commands.TryUnloadWeapon("a",out _),Is.True);
            Assert.That(f.Equipment.ReadLoadedAmmunitionMassGrams("a",Mass),Is.Zero);
            Assert.That(Total(),Is.EqualTo(3000));
        }
        [Test] public void Reload_RespectsOtherReservation_CancelDoesNotConsume()
        {
            var f = new Fixture(); Assert.That(f.World.Bag.TryAdd("ammo", 10), Is.True);
            Assert.That(f.World.Bag.TryReserve("other-worker", "ammo", 6, out var other), Is.True);
            Assert.That(f.Equipment.Commands.TryReloadWeapon("a", out _), Is.True);
            Assert.That(f.Read().Reserved, Is.EqualTo(4)); Assert.That(f.World.Bag.Available("ammo"), Is.Zero);
            Assert.That(f.Equipment.Commands.TryCancelWeaponReload("a", out _), Is.True);
            Assert.That(f.World.Attacks, Is.Empty);
            Assert.That(f.World.Bag.Count("ammo"), Is.EqualTo(10)); Assert.That(f.World.Bag.Available("ammo"), Is.EqualTo(4));
            Assert.That(other.Consume(), Is.True); Assert.That(f.World.Bag.Count("ammo"), Is.EqualTo(4));
        }
        [Test] public void Reload_JsonRestoreCompletesOnce_AndUnloadConservesRounds()
        {
            var f = new Fixture(); f.World.Bag.TryAdd("ammo", 10);
            Assert.That(f.Equipment.Commands.TryReloadWeapon("a", out _), Is.True); f.Tick(false); f.Tick(false);
            var saved = JsonUtility.FromJson<EquipmentCheckpoint>(JsonUtility.ToJson(f.Equipment.Capture()));
            var g = new Fixture(restore: true); g.World.Bag.TryAdd("ammo", f.World.Bag.Count("ammo")); g.Items.Restore(f.Items.Capture());
            g.Equipment.Restore(saved);
            for (int i = 0; i < 10; i++) g.Tick(false);
            Assert.That(g.Read().Loaded, Is.EqualTo(6)); Assert.That(g.World.Bag.Count("ammo"), Is.EqualTo(4));
            Assert.That(g.Equipment.Commands.TryUnloadWeapon("a", out _), Is.True);
            Assert.That(g.World.Bag.Count("ammo"), Is.EqualTo(10)); Assert.That(g.Read().Loaded, Is.Zero);
            Assert.That(g.World.Outcomes.FindAll(o => o.Kind == WeaponOutcomeKind.Reloaded).Count, Is.EqualTo(1));
        }
        [Test] public void Reload_HandLossReleasesAllReservedAmmunition()
        {
            var f = new Fixture(); f.World.Bag.TryAdd("ammo", 10); f.Equipment.Commands.TryReloadWeapon("a", out _);
            f.Body.Functional = false; f.Tick(false);
            Assert.That(f.World.Bag.Available("ammo"), Is.EqualTo(10)); Assert.That(f.World.Bag.Count("ammo"), Is.EqualTo(10));
        }
        [Test] public void NoAmmo_DoesNotFire_AndReportsOnlyOneUnavailability()
        {
            var f = new Fixture(); for (int i = 0; i < 60; i++) f.Tick();
            Assert.That(f.World.Injury, Is.Zero); Assert.That(f.World.Outcomes.FindAll(o => o.Kind == WeaponOutcomeKind.Unavailable).Count, Is.EqualTo(1));
            Assert.That(f.World.Attacks, Is.Empty);
        }
        [Test] public void RangedFire_ConsumesOnlyMagazineRounds_AndAppliesRawDamage()
        {
            var f = new Fixture(); f.World.Bag.TryAdd("ammo", 6);
            for (int i = 0; i < 14; i++) f.Tick();
            int shots = f.World.Outcomes.FindAll(o => o.Kind is WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded or WeaponOutcomeKind.Covered).Count;
            Assert.That(shots, Is.GreaterThan(0)); Assert.That(f.Read().Loaded + shots, Is.EqualTo(6));
            foreach (var outcome in f.World.Outcomes) if (outcome.Kind == WeaponOutcomeKind.Hit) Assert.That(outcome.Damage.Amount, Is.EqualTo(10).Within(1e-9));
        }
        [Test] public void RangedFirePreservesDistinctWeaponAndAmmunitionGasChannels()
        {
            var ammunition = new AmmunitionSpec("ammo", AmmunitionEffects.SmokeScreen, airborneExposure: .5, airborneGas: "gas:B");
            var spec = new WeaponSpec("gas-weapon", new[] { new WeaponVerb(WeaponAttackKind.Projectile, WeaponDamageKind.Pierce, 10, 7, .2, 0, 20) },
                new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1), new WeaponRangeProfile(WeaponRangeBand.Near, 1, 1) }, 5,
                new[] { ammunition }, 6, .5, WeaponModes.Aimed, false, 0, .25, 0, 100,
                new WeaponMaterialSpec("steel", 1, 1, 1, 1, 1), dischargeGas: "gas:A");
            var f = new Fixture(spec: spec);
            Assert.That(f.World.Bag.TryAdd("ammo", 6), Is.True);
            for (int i = 0; i < 60 && !f.World.Outcomes.Exists(o => o.Kind == WeaponOutcomeKind.Hit); i++) f.Tick();
            var shots = f.World.Outcomes.FindAll(o => o.Kind is WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded or WeaponOutcomeKind.Covered);
            Assert.That(f.World.Outcomes.Exists(o => o.Kind == WeaponOutcomeKind.Hit), Is.True);
            foreach (var shot in shots)
            {
                Assert.That(shot.Discharge.Channel, Is.EqualTo("gas:A"));
                Assert.That(shot.Discharge.Amount, Is.EqualTo(.25));
                Assert.That(shot.AmmunitionDischarge.Channel, Is.EqualTo("gas:B"));
                Assert.That(shot.AmmunitionDischarge.Amount, Is.EqualTo(.5));
                if (shot.Kind == WeaponOutcomeKind.Hit) Assert.That(shot.Damage.Amount, Is.EqualTo(10).Within(1e-9));
            }
            Assert.That(f.World.Statuses.Exists(status => status.Target == "b" && status.Airborne.Channel == "gas:B" && status.Airborne.Amount == .5), Is.True);
            foreach (var status in f.World.Statuses)
                if (status.Airborne.Amount > 0)
                {
                    Assert.That(status.Target, Is.EqualTo("b"));
                    Assert.That(status.Airborne.Channel, Is.EqualTo("gas:B"));
                    Assert.That(status.Airborne.Amount, Is.EqualTo(.5));
                }
            Assert.That(f.Read().Loaded + shots.Count, Is.EqualTo(6));
            Assert.That(f.World.Bag.Count("ammo"), Is.Zero);
            Assert.That(f.World.Outcomes.FindAll(o => o.Kind == WeaponOutcomeKind.Reloaded).Count, Is.EqualTo(1));
        }
        [Test] public void NoMana_DoesNotAttackOrConsumeMana()
        {
            var f = new Fixture(WeaponAttackKind.Melee, 8); f.World.Mana = 7;
            for (int i = 0; i < 15; i++) f.Tick();
            Assert.That(f.World.Injury, Is.Zero); Assert.That(f.World.Mana, Is.EqualTo(7));
        }

        [TestCase(2, .25, 12.5)]
        [TestCase(5, .8, 42)]
        public void RepeatingBurst_UsesAuthoredRoundsAndDamage_AndCapsConsumptionAtRemainingMagazine(int rounds, double additionalDamage, double expectedDamage)
        {
            var f = new Fixture(spec: TunedWeapon(WeaponTraits.RepeatingBurst,
                new WeaponTraitTuning(burstRounds: rounds, additionalRoundDamage: additionalDamage)));
            Assert.That(f.World.Bag.TryAdd("ammo", 6), Is.True);
            Assert.That(f.Equipment.Commands.TrySelectWeaponMode("a", WeaponFireMode.Rapid, 0, out var why), Is.True, why);

            var first = FireOne(f);
            Assert.That(f.World.Attacks.Count, Is.EqualTo(1));
            Assert.That(f.World.Attacks[0].Kind, Is.EqualTo(WeaponAttackKind.Projectile));
            Assert.That(first.Kind, Is.EqualTo(WeaponOutcomeKind.Hit));
            Assert.That(first.Damage.Amount, Is.EqualTo(expectedDamage).Within(1e-9));
            Assert.That(f.Read().Loaded, Is.EqualTo(6 - rounds));
            Assert.That(f.World.Bag.Count("ammo"), Is.Zero);

            FireOne(f);
            int consumed = rounds + Math.Min(rounds, 6 - rounds);
            Assert.That(f.Read().Loaded, Is.EqualTo(6 - consumed));
            if (f.Read().Loaded > 0) Assert.That(f.Equipment.Commands.TryUnloadWeapon("a", out why), Is.True, why);
            Assert.That(f.World.Bag.Count("ammo") + consumed, Is.EqualTo(6));
            Assert.That(f.World.Outcomes.FindAll(o => o.Kind == WeaponOutcomeKind.Reloaded).Count, Is.EqualTo(1));
        }

        [TestCase(60, 2, .4, 40)]
        [TestCase(100, 1.6, .2, 0)]
        public void PoweredWeapon_UsesAuthoredCostAndPoweredOrDepletedDamage(double cost, double powered, double depleted, double afterFirst)
        {
            var f = new Fixture(spec: TunedWeapon(WeaponTraits.Powered,
                new WeaponTraitTuning(powerCost: cost, poweredMultiplier: powered, depletedMultiplier: depleted), kind: WeaponAttackKind.Melee));
            for (int attack = 0; attack < 3; attack++)
            {
                double before = f.Read().Power;
                var outcome = FireOne(f);
                double multiplier = before > 0 ? powered : depleted;
                Assert.That(outcome.Kind, Is.EqualTo(WeaponOutcomeKind.Hit));
                Assert.That(outcome.Damage.Amount, Is.EqualTo(10 * multiplier).Within(1e-9));
                Assert.That(outcome.Damage.Penetration, Is.EqualTo(7 * multiplier).Within(1e-9));
                Assert.That(f.Read().Power, Is.EqualTo(Math.Max(0, before - cost)));
                if (attack == 0) Assert.That(f.Read().Power, Is.EqualTo(afterFirst));
            }
            Assert.That(f.Read().Power, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ZeroPoweredOrDepletedMultiplier_PreventsDamageAndPenetration(bool depleted)
        {
            var f = new Fixture(spec: TunedWeapon(WeaponTraits.Powered,
                new WeaponTraitTuning(poweredMultiplier: depleted ? 2 : 0,
                    depletedMultiplier: depleted ? 0 : 2, powerCost: 100), kind: WeaponAttackKind.Melee));
            if (depleted)
            {
                var first = FireOne(f);
                Assert.That(first.Kind, Is.EqualTo(WeaponOutcomeKind.Hit));
                Assert.That(first.Damage.Amount, Is.EqualTo(20));
                Assert.That(f.Read().Power, Is.Zero);
            }
            var zero = FireOne(f);
            Assert.That(zero.Kind, Is.EqualTo(WeaponOutcomeKind.Hit));
            Assert.That(zero.Damage.Amount, Is.Zero);
            Assert.That(zero.Damage.Penetration, Is.Zero);
            Assert.That(f.Read().Power, Is.Zero);
        }

        [TestCase(1, true, 63.36)]
        [TestCase(2, false, 5.4)]
        [TestCase(6, true, 2.2)]
        public void ShotgunAndAmmunition_ApplyAuthoredRangeConstructArmorAndSuppressionValues(int distance, bool construct, double expectedDamage)
        {
            var tuning = new WeaponTraitTuning(armorWearMultiplier: 3, suppressionMultiplier: 2.5,
                shotgunDamage: Scaling(1.6, .9, .4));
            var ammo = new AmmunitionSpec("ammo", AmmunitionEffects.Scatter | AmmunitionEffects.ConstructPiercing,
                scatterDamage: Scaling(1.8, .6, .25), constructDamage: 2.2);
            var f = new Fixture(spec: TunedWeapon(WeaponTraits.ShotgunSuppression | WeaponTraits.ArmorBreaker, tuning, ammo));
            f.World.DefenderConstruct = construct;
            Assert.That(f.World.Bag.TryAdd("ammo", 6), Is.True);

            var outcome = FireOne(f, distance);
            Assert.That(outcome.Kind, Is.EqualTo(WeaponOutcomeKind.Hit));
            Assert.That(outcome.Damage.Amount, Is.EqualTo(expectedDamage).Within(1e-9));
            Assert.That(outcome.Damage.ArmorWear, Is.EqualTo(3));
            Assert.That(f.World.Suppressions, Is.EqualTo(new[] { 12.5 }));
            Assert.That(f.World.Injury, Is.EqualTo(expectedDamage).Within(1e-9));
            Assert.That(f.Read().Loaded, Is.EqualTo(5));
        }

        [Test]
        public void AuthoredTuningWithoutTraitOrAmmunitionFlags_DoesNotEnableEffects()
        {
            var tuning = new WeaponTraitTuning(burstRounds: 5, additionalRoundDamage: 2, poweredMultiplier: 3,
                depletedMultiplier: .2, powerCost: 60, armorWearMultiplier: 4, suppressionMultiplier: 3,
                shotgunDamage: Scaling(2, 2, 2));
            var ammo = new AmmunitionSpec("ammo", AmmunitionEffects.None, scatterDamage: Scaling(3, 3, 3), constructDamage: 4);
            var f = new Fixture(spec: TunedWeapon(WeaponTraits.None, tuning, ammo));
            f.World.DefenderConstruct = true;
            Assert.That(f.World.Bag.TryAdd("ammo", 6), Is.True);
            Assert.That(f.Equipment.Commands.TrySelectWeaponMode("a", WeaponFireMode.Rapid, 0, out var why), Is.True, why);

            var outcome = FireOne(f);
            Assert.That(outcome.Kind, Is.EqualTo(WeaponOutcomeKind.Hit));
            Assert.That(outcome.Damage.Amount, Is.EqualTo(10));
            Assert.That(outcome.Damage.Penetration, Is.EqualTo(7));
            Assert.That(outcome.Damage.ArmorWear, Is.EqualTo(1));
            Assert.That(f.World.Suppressions, Is.EqualTo(new[] { 5d }));
            Assert.That(f.Read().Power, Is.EqualTo(100));
            Assert.That(f.Read().Loaded, Is.EqualTo(5));
        }

        [Test]
        public void AuthoredBurstAndPower_AfterReloadJsonRestore_CompleteOnceAndConserveAmmunition()
        {
            var spec = TunedWeapon(WeaponTraits.RepeatingBurst | WeaponTraits.Powered,
                new WeaponTraitTuning(burstRounds: 5, additionalRoundDamage: .4, poweredMultiplier: 2, powerCost: 60));
            var f = new Fixture(spec: spec);
            Assert.That(f.World.Bag.TryAdd("ammo", 10), Is.True);
            Assert.That(f.Equipment.Commands.TrySelectWeaponMode("a", WeaponFireMode.Rapid, 0, out var why), Is.True, why);
            Assert.That(f.Equipment.Commands.TryReloadWeapon("a", out why), Is.True, why);
            f.Tick(false);
            var saved = JsonUtility.FromJson<EquipmentCheckpoint>(JsonUtility.ToJson(f.Equipment.Capture()));
            var g = new Fixture(restore: true, spec: spec);
            Assert.That(g.World.Bag.TryAdd("ammo", f.World.Bag.Count("ammo")), Is.True);
            g.Items.Restore(f.Items.Capture());
            g.Equipment.Restore(saved);
            for (int i = 0; i < 10; i++) g.Tick(false);
            Assert.That(g.Read().Loaded, Is.EqualTo(6));
            Assert.That(g.Read().Reserved, Is.Zero);
            Assert.That(g.World.Bag.Count("ammo"), Is.EqualTo(4));

            var outcome = FireOne(g);
            Assert.That(outcome.Kind, Is.EqualTo(WeaponOutcomeKind.Hit));
            Assert.That(outcome.Damage.Amount, Is.EqualTo(52).Within(1e-9));
            Assert.That(g.Read().Power, Is.EqualTo(40));
            Assert.That(g.Read().Loaded, Is.EqualTo(1));
            Assert.That(g.Equipment.Commands.TryUnloadWeapon("a", out why), Is.True, why);
            for (int i = 0; i < 10; i++) g.Tick(false);
            Assert.That(g.World.Bag.Count("ammo"), Is.EqualTo(5));
            Assert.That(g.Read().Loaded, Is.Zero);
            Assert.That(g.World.Outcomes.FindAll(o => o.Kind == WeaponOutcomeKind.Reloaded).Count, Is.EqualTo(1));
        }

        private static WeaponRangeScaling Scaling(double contact, double near, double medium) => new(new[]
        {
            new WeaponRangeDamage(WeaponRangeBand.Contact, contact), new WeaponRangeDamage(WeaponRangeBand.Near, near),
            new WeaponRangeDamage(WeaponRangeBand.Medium, medium), new WeaponRangeDamage(WeaponRangeBand.Long, .2),
            new WeaponRangeDamage(WeaponRangeBand.OutOfRange, .1)
        });

        private static WeaponSpec TunedWeapon(WeaponTraits traits, WeaponTraitTuning tuning, AmmunitionSpec ammo = null,
            WeaponAttackKind kind = WeaponAttackKind.Projectile) =>
            new("tuned", new[] { new WeaponVerb(kind, WeaponDamageKind.Pierce, 10, 7, .2, 0, kind == WeaponAttackKind.Melee ? 0 : 20) },
                new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1), new WeaponRangeProfile(WeaponRangeBand.Near, 1, 1),
                    new WeaponRangeProfile(WeaponRangeBand.Medium, 1, 1) }, 11,
                kind == WeaponAttackKind.Projectile ? new[] { ammo ?? new AmmunitionSpec("ammo", AmmunitionEffects.None) } : Array.Empty<AmmunitionSpec>(),
                kind == WeaponAttackKind.Projectile ? 6 : 0, .5, WeaponModes.Aimed | WeaponModes.Rapid, false, 0, 0, 0, 100,
                new WeaponMaterialSpec("steel", 1, 1, 1, 1, 1), traits: traits, traitTuning: tuning);

        private static WeaponOutcome FireOne(Fixture f, int distance = 1)
        {
            int observed = f.World.Outcomes.Count;
            for (int tick = 0; tick < 40; tick++)
            {
                f.Tick(distance: distance);
                for (; observed < f.World.Outcomes.Count; observed++)
                {
                    var outcome = f.World.Outcomes[observed];
                    if (outcome.Kind is WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded or WeaponOutcomeKind.Covered or WeaponOutcomeKind.Misfire)
                        return outcome;
                }
            }
            Assert.Fail("An equipped weapon with compatible ammunition must complete an attack.");
            return default;
        }
        [Test] public void ThrownWeapon_KeepsIdentityOnGround_AndCanBeRecoveredAfterJsonRestore()
        {
            var f = new Fixture(WeaponAttackKind.RecoverableThrow); for (int i = 0; i < 3; i++) f.Tick();
            Assert.That(f.Equipment.Query.ReadLoadout("a"), Is.Empty); Assert.That(f.Items.TryRead(f.Instance, out var item), Is.True);
            Assert.That(ItemInstances.TryReadLooseLocation(item.Container, out var site, out int x, out int y), Is.True);
            Assert.That(site, Is.EqualTo("home")); Assert.That(x, Is.EqualTo(1)); Assert.That(y, Is.Zero); Assert.That(item.Reserved, Is.False);
            var g = new Fixture(WeaponAttackKind.RecoverableThrow, restore: true); g.Items.Restore(f.Items.Capture()); g.Equipment.Restore(f.Equipment.Capture());
            Assert.That(g.Equipment.Commands.TryRequestEquip("a", f.Instance, out var why), Is.True, why);
            Assert.That(g.Equipment.Work.TryReadTask("a", out var task), Is.True); Assert.That(g.Equipment.Work.Collect(task.Id, "a", 1, out why), Is.True, why);
            Assert.That(g.Equipment.Work.AdvanceWear(task.Id, "a", 5, out bool done, out why), Is.True, why); Assert.That(done, Is.True);
            Assert.That(g.Equipment.Query.ReadLoadout("a")[0].Instance, Is.EqualTo(f.Instance));
        }
        [Test] public void Restore_InvalidReloadAmmoRejectsWithoutPublishingLoadoutOrReservation()
        {
            var f = new Fixture(); f.World.Bag.TryAdd("ammo", 6); f.Equipment.Commands.TryReloadWeapon("a", out _);
            var save = f.Equipment.Capture(); save.weapons[0].reloadItem = "wrong";
            var g = new Fixture(restore: true); g.Items.Restore(f.Items.Capture()); g.World.Bag.TryAdd("wrong", 10);
            Assert.Throws<ArgumentException>(() => g.Equipment.Restore(save)); Assert.That(g.Equipment.Query.ReadLoadout("a"), Is.Empty);
            Assert.That(g.World.Bag.Available("wrong"), Is.EqualTo(10));
        }
    }
}
