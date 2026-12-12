using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Equipment;
using DungeonStory.World.Combat;
using DungeonStory.World.Inventory;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class BlackSinewContractTests
    {
        private const string Actor = "patient", Profile = "exposure:sinew", Implant = "implant:sinew";

        [Test]
        public void HealthyInstallationStartsSuppressedAndActivationScalesBothCapacities()
        {
            var people = Create(out var actor);
            Assert.That(people.TryInstallImplant(Actor, "arm", Implant), Is.True);
            Assert.That(people.TryInstallImplant(Actor, "arm", Implant), Is.False);
            Assert.That(people.Bodies.TryReadImplantActivation(Actor, "arm", out var value), Is.True);
            Assert.That(value.Active, Is.False); Assert.That(value.CanOpen, Is.True);
            Capacity(actor, "physical", 1); Capacity(actor, "walk", 1);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", true), Is.True);
            Capacity(actor, "physical", 1.6); Capacity(actor, "walk", 1.6);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", false), Is.True);
            Capacity(actor, "physical", 1); Capacity(actor, "walk", 1);
        }

        [Test]
        public void BurdenCrossesWarningAndSevereThresholdsAndRecoversWhileSuppressed()
        {
            var records = new List<string>(); var people = Installed(out var actor, records);
            people.AdvancePhysiology(30);
            Assert.That(people.Bodies.TryReadImplantActivation(Actor, "arm", out var value), Is.True);
            Assert.That(value.Burden, Is.EqualTo(30).Within(1e-8)); Assert.That(value.Warning, Is.EqualTo(30));
            people.AdvancePhysiology(30);
            Assert.That(people.Bodies.TryReadImplantActivation(Actor, "arm", out value), Is.True);
            Assert.That(value.Burden, Is.EqualTo(60).Within(1e-8));
            Assert.That(actor.TryReadCapacity("walk", out var severe), Is.True);
            Assert.That(severe, Is.LessThan(1.6));
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", false), Is.True);
            people.AdvancePhysiology(10);
            Assert.That(people.Bodies.TryReadImplantActivation(Actor, "arm", out value), Is.True);
            Assert.That(value.Burden, Is.EqualTo(59).Within(1e-8));
            Assert.That(records.Count(text => text.Contains("부담 경고")), Is.EqualTo(1));
        }

        [Test]
        public void LongTickCutsOffAtLimitAndRecoversOnlyItsRemainingTime()
        {
            var people = Installed(out _);
            people.AdvancePhysiology(110);
            Assert.That(people.Bodies.TryReadImplantActivation(Actor, "arm", out var value), Is.True);
            Assert.That(value.Active, Is.False); Assert.That(value.Locked, Is.True);
            Assert.That(value.Burden, Is.EqualTo(99).Within(1e-8));
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", true), Is.False);
            people.AdvancePhysiology(790);
            Assert.That(people.Bodies.TryReadImplantActivation(Actor, "arm", out value), Is.True);
            Assert.That(value.Burden, Is.EqualTo(20).Within(1e-8)); Assert.That(value.Locked, Is.False);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", true), Is.True);
        }

        [Test]
        public void ExposureReliefRequiresSuppressionAndThresholdAndSubtractsExactlyTwenty()
        {
            var people = Installed(out _);
            people.AdvancePhysiology(25);
            Assert.That(people.CanRelieveImplantExposure(Actor, Profile, 20, 20), Is.False);
            Assert.That(people.TryRelieveImplantExposure(Actor, Profile, 20, 20), Is.False);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", false), Is.True);
            Assert.That(people.CanRelieveImplantExposure(Actor, Profile, 20, 20), Is.True);
            Assert.That(people.TryRelieveImplantExposure(Actor, Profile, 20, 20), Is.True);
            Assert.That(people.Bodies.TryReadImplantActivation(Actor, "arm", out var value), Is.True);
            Assert.That(value.Burden, Is.EqualTo(5).Within(1e-8));
            Assert.That(people.TryRelieveImplantExposure(Actor, Profile, 20, 20), Is.False);
        }

        [Test]
        public void RemovalPreservesHealthyArmAndExposureAndReinstallationCannotResetBurden()
        {
            var people = Installed(out var actor); people.AdvancePhysiology(45);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", false), Is.True);
            Assert.That(people.TryRemoveImplant(Actor, "arm", Implant), Is.True);
            Assert.That(people.Bodies.TryReadPart(Actor, "arm", out var arm), Is.True);
            Assert.That(arm.Missing, Is.False); Assert.That(arm.Health, Is.EqualTo(arm.MaxHealth));
            Capacity(actor, "physical", 1);
            Assert.That(people.Bodies.ImplantExposureCount(Actor), Is.EqualTo(1));
            Assert.That(people.TryInstallImplant(Actor, "arm", Implant), Is.True);
            Assert.That(people.Bodies.TryReadImplantActivation(Actor, "arm", out var value), Is.True);
            Assert.That(value.Burden, Is.EqualTo(45).Within(1e-8)); Assert.That(value.Active, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void JsonRestorePreservesActiveOrLockedStateWithoutReplayingEvents(bool locked)
        {
            var records = new List<string>(); var people = Installed(out var actor, records);
            people.AdvancePhysiology(locked ? 100 : 40);
            var saved = JsonUtility.FromJson<SavedBody>(JsonUtility.ToJson(actor.CaptureBody()));
            var restored = Create(out _, records, spawn: false);
            records.Clear();
            Assert.That(restored.TryRestore(Actor, default, saved, true, out var resumed), Is.True);
            Assert.That(records, Is.Empty);
            Assert.That(restored.Bodies.TryReadImplantActivation(Actor, "arm", out var value), Is.True);
            Assert.That(value.Active, Is.EqualTo(!locked)); Assert.That(value.Locked, Is.EqualTo(locked));
            Assert.That(value.Burden, Is.EqualTo(locked ? 100 : 40).Within(1e-8));
            restored.AdvancePhysiology(1);
            Assert.That(restored.Bodies.TryReadImplantActivation(Actor, "arm", out value), Is.True);
            Assert.That(value.Burden, Is.EqualTo(locked ? 99.9 : 41).Within(1e-8));
        }

        [Test]
        public void CorruptExposureRejectsWithoutRegisteringTheActor()
        {
            var people = Installed(out var actor); people.AdvancePhysiology(40);
            var saved = actor.CaptureBody(); saved.implantExposures[0].burden = double.NaN;
            var restored = Create(out _, spawn: false);
            Assert.Throws<ArgumentException>(() => restored.TryRestore(Actor, default, saved, true, out _));
            Assert.That(restored.Bodies.TryReadPart(Actor, "arm", out _), Is.False);
        }

        [Test]
        public void TwoImplantsShareOneExposureAddRatesAndRespectAuthoredBoostCeiling()
        {
            var people = Create(out var actor, second: true);
            Assert.That(people.TryInstallImplant(Actor, "arm", Implant), Is.True);
            Assert.That(people.TryInstallImplant(Actor, "other", "implant:second"), Is.True);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", true), Is.True);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "other", true), Is.True);
            people.AdvancePhysiology(10);
            Assert.That(people.Bodies.ImplantExposureCount(Actor), Is.EqualTo(1));
            Assert.That(people.Bodies.TryReadImplantExposure(Actor, 0, out var exposure), Is.True);
            Assert.That(exposure.ProfileId, Is.EqualTo(Profile)); Assert.That(exposure.Burden, Is.EqualTo(30).Within(1e-8));
            Assert.That(actor.TryReadCapacity("physical", out var physical), Is.True);
            Assert.That(physical, Is.EqualTo(2.2).Within(1e-8));
        }

        [Test]
        public void AlternateProfileBoostsConcentrationAndAppliesItsOwnSymptom()
        {
            var profile = new BodyExposureProfile("exposure:focus", "집중 부담", .2, 5, 4, 10, 20, 3, 1.3,
                new[] { new BodyExposureSymptom("focus", .5, .25) });
            var implant = new BodyImplantRule("implant:focus", "집중 보조", new[] { "head" }, false, "focus", 1,
                activation: new ImplantActivationRule(.5, 2, profile, new[] { new BodyCapacityScale("focus", 1.5) }));
            var plan = new BodyPlan("alternate", new[] { "head" }, new[] { "머리" }, new[] { -1 }, new[] { 10d },
                new[] { "walk", "focus" }, new[] { 1d, 1d }, new[] { new[] { 1d, 1d } }, implants: new[] { implant });
            var people = new ActorPopulation(); people.ConfigureBodies(new[] { plan }, "alternate", "walk");
            Assert.That(people.TrySpawn(Actor, default, null, out var actor), Is.True);
            Assert.That(people.TryInstallImplant(Actor, "head", "implant:focus"), Is.True);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "head", true), Is.True);
            Capacity(actor, "focus", 1.3); Capacity(actor, "walk", 1);
            people.AdvancePhysiology(5);
            Capacity(actor, "focus", .65); Capacity(actor, "walk", 1);
            Assert.That(people.Bodies.TryReadImplantExposure(Actor, 0, out var exposure), Is.True);
            Assert.That(exposure.ProfileId, Is.EqualTo("exposure:focus")); Assert.That(exposure.Burden, Is.EqualTo(10));
        }

        [Test]
        public void HostDamageBelowMinimumImmediatelySuppressesAnOpenImplant()
        {
            var people = Installed(out _);
            Assert.That(people.Bodies.TryInjure(Actor, "arm", 5.1), Is.True);
            Assert.That(people.Bodies.TryReadImplantActivation(Actor, "arm", out var state), Is.True);
            Assert.That(state.Active, Is.False); Assert.That(state.CanOpen, Is.False);
            Assert.That(state.Reason, Is.EqualTo(ImplantSuppressionReason.HostCondition));
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", true), Is.False);
        }

        [Test]
        public void RestoreEvaluatesConsciousnessWithTheSavedActiveVitalBoost()
        {
            var exposure = new BodyExposureProfile("vital", "생명 보조", .1, 30, 25, 60, 100, 20, 2,
                new[] { new BodyExposureSymptom("vital", .8, .5) });
            var implant = new BodyImplantRule("vital-implant", "생명 보조", new[] { "core" }, false, "vital", 1,
                activation: new ImplantActivationRule(.1, 1, exposure, new[] { new BodyCapacityScale("vital", 1.6) }));
            var physiology = new BodyPhysiologyRule(new[] { "vital" }, 0, 0, .5, .6, .55, .65, .1, .2);
            var plan = new BodyPlan("vital-plan", new[] { "core" }, new[] { "몸통" }, new[] { -1 }, new[] { 10d },
                new[] { "walk", "vital" }, new[] { 1d, 1d }, new[] { new[] { 1d, 1d } }, physiology: physiology, implants: new[] { implant });
            var people = new ActorPopulation(); people.ConfigureBodies(new[] { plan }, "vital-plan", "walk");
            Assert.That(people.TrySpawn(Actor, default, null, out var actor), Is.True);
            Assert.That(people.TryInstallImplant(Actor, "core", "vital-implant"), Is.True);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "core", true), Is.True);
            Assert.That(people.Bodies.TryInjure(Actor, "core", 6), Is.True);
            Assert.That(people.Bodies.TryReadVitals(Actor, out var before), Is.True); Assert.That(before.IsConscious, Is.True);
            var restored = new ActorPopulation(); people.CopyDefinitionsTo(restored);
            var save = JsonUtility.FromJson<SavedBody>(JsonUtility.ToJson(actor.CaptureBody()));
            Assert.That(restored.TryRestore(Actor, default, save, true, out var resumed), Is.True);
            Assert.That(restored.Bodies.TryReadVitals(Actor, out var after), Is.True); Assert.That(after.IsConscious, Is.True);
            Assert.That(restored.Bodies.TryReadImplantActivation(Actor, "core", out var state) && state.Active, Is.True);
            Capacity(resumed, "vital", .64);
        }

        [Test]
        public void ActualMeleeHitUsesActivatedBodyThroughActorPerformance()
        {
            double Strike(bool activate)
            {
                var people = Create(out _, spawn: false);
                var performance = new ActorPerformance(people);
                var factor = new BodyCapacityFactor(new[] { new CapacityInput("physical", CapacityRole.Contribution | CapacityRole.Required, 1, .1) });
                performance.Configure(new Dictionary<string, CharacterPerformance> {
                    ["performance:combat:melee-power"] = new CharacterPerformance(factor, 1, PerformanceChannel.Factor, null, null, 0)
                }, Array.Empty<string>(), null);
                Assert.That(people.TrySpawn(Actor, default, null, out _), Is.True);
                Assert.That(people.TryInstallImplant(Actor, "arm", Implant), Is.True);
                if (activate) Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", true), Is.True);
                var bag = new StockInventory(8, requiresIdentity: _ => true);
                var items = new ItemInstances(_ => true); items.RegisterContainer("bag", bag);
                var equipment = new EquipmentRuntime(items, people.Bodies, _ => "bag", () => true, null);
                var spec = new WeaponSpec("sword", new[] { new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Slash, 10, 0, .2, 0, 20) },
                    new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1) }, 1,
                    Array.Empty<AmmunitionSpec>(), 0, .5, WeaponModes.Aimed, false, 0, 0, 0, 100,
                    new WeaponMaterialSpec("steel", 1, 1, 1, 1, 1));
                equipment.Configure(new[] { new EquipmentDefinition("sword", "sword", "sword", new EquipmentLayer("hand", 0),
                    new[] { new EquipmentMountRequirement("hand") }, Array.Empty<string>(), new[] { EquipmentFeatures.CombatWeapon(spec) }) });
                var combat = new MeleeWorld(performance); equipment.BindWeapons(combat);
                Assert.That(items.TryCreate("bag", "sword", out string instance), Is.True);
                Assert.That(equipment.TryWearInitial(Actor, instance, out var reason), Is.True, reason);
                for (int i = 0; i < 100 && combat.Damage == 0; i++)
                {
                    equipment.AdvanceWeapons(.1);
                    equipment.WeaponUse.AdvanceWeapon(new WeaponEngagement(Actor, "target", "home", 0, 0, 1, 0, true), .1);
                }
                Assert.That(combat.Damage, Is.GreaterThan(0), "A real weapon attack must reach IWeaponWorld.TryApplyWeaponDamage.");
                return combat.Damage;
            }
            double suppressed = Strike(false), opened = Strike(true);
            Assert.That(opened, Is.EqualTo(suppressed * 1.6).Within(1e-8));
        }

        private sealed class MeleeWorld : IWeaponWorld
        {
            private readonly ActorPerformance performance;
            public double Damage;
            public MeleeWorld(ActorPerformance performance) => this.performance = performance;
            public bool TryReadCombatant(string id, out CombatantStats stats)
            {
                stats = new CombatantStats(false, meleePower: id == Actor ? performance.ReadAvailableRate(Actor, "performance:combat:melee-power") : 1);
                return id == Actor || id == "target";
            }
            public bool TryApplyWeaponDamage(string id, uint seed, WeaponDamage damage) { Damage += damage.Amount; return id == "target"; }
            public bool TrySpendMana(string actor, double amount) => amount == 0;
            public void ApplyWeaponStatus(WeaponEngagement engagement, AmmunitionEffects effects, double potency, double duration, double suppression, WeaponGasExposure airborne) { }
            public bool TryReserveAmmunition(string actor, string owner, string item, int maximum, out IWeaponAmmoClaim claim) { claim = null; return false; }
            public bool TryResumeAmmunition(string actor, string owner, string item, int units, out IWeaponAmmoClaim claim) { claim = null; return false; }
            public bool TryReturnAmmunition(string actor, string item, int units) => false;
            public bool TryDropWeapon(string actor, string instance, string site, int x, int y) => false;
            public void PullTarget(string target, WeaponEngagement engagement) { }
            public void PublishWeaponOutcome(WeaponOutcome outcome) { }
        }

        [Test]
        public void ZeroWarningResetRearmsAfterFullRecoveryAndJsonRestore()
        {
            var records = new List<string>();
            var people = Create(out var actor, records, zeroReset: true);
            Assert.That(people.TryInstallImplant(Actor, "arm", Implant), Is.True);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", true), Is.True);
            people.AdvancePhysiology(30);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", false), Is.True);
            people.AdvancePhysiology(300);
            var saved = JsonUtility.FromJson<SavedBody>(JsonUtility.ToJson(actor.CaptureBody()));
            var loaded = Create(out _, records, spawn: false, zeroReset: true);
            Assert.That(loaded.TryRestore(Actor, default, saved, true, out _), Is.True);
            Assert.That(loaded.Bodies.TryChangeImplantActivation(Actor, "arm", true), Is.True);
            loaded.AdvancePhysiology(30);
            Assert.That(records.Count(text => text.Contains("부담 경고")), Is.EqualTo(2));
        }

        [Test]
        public void AttachmentQueriesTrackTissueChangesWithoutRebuildingForExposure()
        {
            var people = Installed(out var actor);
            var body = people.Bodies;
            long revision = body.AttachmentRevision(Actor);
            Assert.That(body.CanUseAttachment(Actor, "arm", .5), Is.True);
            people.AdvancePhysiology(60);
            Assert.That(actor.Walking, Is.LessThan(1.6));
            Assert.That(body.AttachmentRevision(Actor), Is.EqualTo(revision));
            Assert.That(body.CanUseAttachment(Actor, "arm", .5), Is.True);
            Assert.That(body.TryChangeImplantActivation(Actor, "arm", false), Is.True);
            Assert.That(body.AttachmentRevision(Actor), Is.EqualTo(revision));

            Assert.That(body.TryInjure(Actor, "arm", 6), Is.True);
            Assert.That(body.AttachmentRevision(Actor), Is.GreaterThan(revision));
            Assert.That(body.CanUseAttachment(Actor, "arm", .5), Is.False);
            revision = body.AttachmentRevision(Actor);
            Assert.That(body.TryTreat(Actor, "arm", 6), Is.True);
            Assert.That(body.AttachmentRevision(Actor), Is.GreaterThan(revision));
            Assert.That(body.CanUseAttachment(Actor, "arm", .5), Is.True);
            revision = body.AttachmentRevision(Actor);
            Assert.That(body.TrySever(Actor, "arm"), Is.True);
            Assert.That(body.AttachmentRevision(Actor), Is.GreaterThan(revision));
            Assert.That(body.CanUseAttachment(Actor, "arm", .5), Is.False);
            var saved = JsonUtility.FromJson<SavedBody>(JsonUtility.ToJson(actor.CaptureBody()));
            var loaded = Create(out _, spawn: false);
            Assert.That(loaded.TryRestore(Actor, default, saved, true, out _), Is.True);
            Assert.That(loaded.Bodies.CanUseAttachment(Actor, "arm", .5), Is.False);
        }

        private static ActorPopulation Installed(out WorldActor actor, List<string> records = null)
        {
            var people = Create(out actor, records);
            Assert.That(people.TryInstallImplant(Actor, "arm", Implant), Is.True);
            Assert.That(people.Bodies.TryChangeImplantActivation(Actor, "arm", true), Is.True);
            return people;
        }
        private static ActorPopulation Create(out WorldActor actor, List<string> records = null, bool spawn = true, bool second = false, bool zeroReset = false)
        {
            var exposure = new BodyExposureProfile(Profile, "검은 힘줄 부담", .1, 30, zeroReset ? 0 : 25, 60, 100, zeroReset ? 0 : 20, 2.2,
                new[] { new BodyExposureSymptom("walk", .8, .5) });
            var activation = new ImplantActivationRule(.5, 1, exposure,
                new[] { new BodyCapacityScale("physical", 1.6), new BodyCapacityScale("walk", 1.6) });
            var implants = new List<BodyImplantRule> { new BodyImplantRule(Implant, "검은 힘줄", new[] { "arm" }, false, "physical", 1, activation: activation) };
            if (second) implants.Add(new BodyImplantRule("implant:second", "두 번째 힘줄", new[] { "other" }, false, "physical", 1,
                activation: new ImplantActivationRule(.5, 2, exposure, new[] { new BodyCapacityScale("physical", 1.6) })));
            var plan = new BodyPlan("human", new[] { "arm", "other" }, new[] { "팔", "반대 팔" }, new[] { -1, -1 }, new[] { 10d, 10d },
                new[] { "physical", "walk" }, new[] { 2d, 2d }, new[] { new[] { 1d, 1d }, new[] { 1d, 1d } }, implants: implants.ToArray(), attachments: new[] { new BodyAttachmentBinding("arm", "hand") });
            var people = new ActorPopulation();
            people.BindHealthProgress((_, _) => 1, (_, text) => records?.Add(text), _ => false, (_, _) => 0);
            people.ConfigureBodies(new[] { plan }, "human", "walk"); actor = null;
            if (spawn) Assert.That(people.TrySpawn(Actor, default, null, out actor), Is.True);
            return people;
        }
        private static void Capacity(WorldActor actor, string capacity, double expected)
        { Assert.That(actor.TryReadCapacity(capacity, out var value), Is.True); Assert.That(value, Is.EqualTo(expected).Within(1e-8)); }
    }
}

