using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Residents;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class AutomaticMedicationContractTests
    {
        public static void Verify()
        {
            ActualIngestionAndManualAdministrationShareTheAutomaticIntervalAcrossRestore();
            AutomaticPolicyRejectsUnneededWrongItemInjectedAndExcessiveBodyBurden();
            WithdrawalPolicyUsesTheActualConditionAndOneIngestedDose();
            InvalidMedicationHistoryIsRejectedWithoutPublishingAnActor();
            AuthoredResidentBooksActualMedicineStockResumesAndRechecksBeforeConsumption();
        }

        [Test]
        public static void ActualIngestionAndManualAdministrationShareTheAutomaticIntervalAcrossRestore()
        {
            var people = Population();
            var actor = Spawn(people);
            var policy = IllnessPolicy(5, .5);
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, policy), Is.False);
            Assert.That(people.TryExposeToPathogen(actor.Id, "fever", 1), Is.True);
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, policy), Is.True);
            Assert.That(people.TryExposeToIngestion(actor.Id, "pill"), Is.True);
            Assert.That(Substance(people, actor.Id).Amount, Is.EqualTo(1));
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, policy), Is.False);
            people.AdvancePhysiology(4);
            var saved = JsonUtility.FromJson<SavedBody>(JsonUtility.ToJson(actor.CaptureBody()));
            var restored = Population();
            Assert.That(restored.TryRestore(actor.Id, default, saved, true, out var resumed), Is.True);
            Assert.That(restored.CanAutomaticallyTakeMedication(actor.Id, policy), Is.False);
            restored.AdvancePhysiology(1);
            Assert.That(restored.CanAutomaticallyTakeMedication(actor.Id, policy), Is.True);
            Assert.That(restored.TryAdministerMedication(actor.Id, "oral-medication"), Is.True);
            Assert.That(restored.CanAutomaticallyTakeMedication(actor.Id, policy), Is.False);
            Assert.That(resumed.CaptureBody().medicationHistory.Length, Is.EqualTo(1));
            Assert.That(resumed.CaptureBody().medicationHistory[0].elapsedSeconds, Is.Zero);
        }

        [Test]
        public static void AutomaticPolicyRejectsUnneededWrongItemInjectedAndExcessiveBodyBurden()
        {
            var people = Population();
            var actor = Spawn(people);
            Assert.That(people.TryExposeToPathogen(actor.Id, "fever", 1), Is.True);
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, IllnessPolicy(0, .15)), Is.True);
            Assert.That(people.TryExposeToIngestion(actor.Id, "pill"), Is.True);
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, IllnessPolicy(0, .15)), Is.False);
            var wrongItem = new BodyMedicationPolicy("oral-medication", "other-pill", 0, 1,
                new BodyMedicationCondition[] { new MedicationIllnessCondition("fever") });
            var injection = new BodyMedicationPolicy("injected-medication", "ampoule", 0, 1,
                new BodyMedicationCondition[] { new MedicationIllnessCondition("fever") });
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, wrongItem), Is.False);
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, injection), Is.False);
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, new BodyMedicationPolicy("oral-medication", "pill", 0, 1,
                new BodyMedicationCondition[] { new MedicationWithdrawalCondition("drug", .2) })), Is.False);
            Assert.That(people.CanAutomaticallyTakeMedication("missing", IllnessPolicy(0, 1)), Is.False);
            Assert.That(Substance(people, actor.Id).Amount, Is.EqualTo(1));
        }

        [Test]
        public static void WithdrawalPolicyUsesTheActualConditionAndOneIngestedDose()
        {
            var people = Population();
            var actor = Spawn(people);
            var policy = new BodyMedicationPolicy("oral-medication", "pill", 5, .5,
                new BodyMedicationCondition[] { new MedicationWithdrawalCondition("drug", .2) });
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, policy), Is.False);
            Assert.That(people.TryAdministerMedication(actor.Id, "oral-medication"), Is.True);
            for (int i = 0; i < 4; i++)
            {
                people.AdvancePhysiology(.5);
                Assert.That(people.TryAdministerMedication(actor.Id, "oral-medication"), Is.True);
            }
            people.AdvancePhysiology(8);
            var before = Substance(people, actor.Id);
            Assert.That(before.Withdrawal, Is.GreaterThan(.2));
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, policy), Is.True);
            Assert.That(people.TryExposeToIngestion(actor.Id, "pill"), Is.True);
            var after = Substance(people, actor.Id);
            Assert.That(after.Amount, Is.EqualTo(before.Amount + 1).Within(1e-10));
            Assert.That(after.Dependence, Is.EqualTo(before.Dependence));
            Assert.That(after.Tolerance, Is.EqualTo(before.Tolerance));
            Assert.That(after.Withdrawal, Is.Zero);
            Assert.That(people.CanAutomaticallyTakeMedication(actor.Id, policy), Is.False);
        }

        [Test]
        public static void InvalidMedicationHistoryIsRejectedWithoutPublishingAnActor()
        {
            var people = Population();
            var actor = Spawn(people);
            Assert.That(people.TryExposeToIngestion(actor.Id, "pill"), Is.True);
            Action<SavedBody>[] corruptions =
            {
                row => row.medicationHistory[0].elapsedSeconds = -1,
                row => row.medicationHistory[0].medication = "unknown-medication",
                row => row.medicationHistory = new[] { row.medicationHistory[0], row.medicationHistory[0] }
            };
            foreach (var corrupt in corruptions)
            {
                var saved = actor.CaptureBody(); corrupt(saved);
                var target = Population();
                Assert.Throws<ArgumentException>(() => target.TryRestore(actor.Id, default, saved, true, out _));
                Assert.That(target.TryRestore(actor.Id, default, actor.CaptureBody(), true, out _), Is.True);
            }
        }

        [Test]
        public static void AuthoredResidentBooksActualMedicineStockResumesAndRechecksBeforeConsumption()
        {
            const string patient = "automatic-medication-patient", medicine = "item:stimulant";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            foreach (bool changedWhileWalking in new[] { false, true })
            {
                var world = catalog.CreateWorld(20, 1, new CellData(TerrainKind.Ground, CellArea.Interior), naturalEnvironment:
                    new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                        Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                Assert.That(world.Facilities.TryPlaceForSetup("medicine-store", "medicine-cabinet", new CellCoord(14, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem("medicine-store", medicine, 4), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd(patient, new CellCoord(1, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(patient), Is.True);
                var initial = GridWorldPersistence.CaptureForSceneReload(world);
                initial.construction.workers.Single(row => row.id == patient).body.substances =
                    new[] { new SavedBodySubstance { id = "substance:stimulant", amount = 0, tolerance = .5, dependence = .8 } };
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(initial, world, out world, out reason), Is.True, reason);
                var air = new EnvironmentStepInputs(20, 70);
                ResidentSnapshot intent = default;
                for (int i = 0; i < 40; i++)
                {
                    world.Tick(.1, air);
                    Assert.That(world.Residents.TryRead(patient, out intent), Is.True);
                    if (intent.ActivityId == "activity:withdrawal-medication") break;
                }
                Assert.That(intent.ActivityId, Is.EqualTo("activity:withdrawal-medication"));
                Assert.That(intent.TargetId, Is.EqualTo("medicine-store"));
                var underway = GridWorldPersistence.CaptureForSceneReload(world);
                if (changedWhileWalking)
                {
                    // A public restore input represents an independently administered dose during the reserved trip.
                    // The direct/manual command's common interval behavior is verified above on ActorPopulation.
                    var body = underway.construction.workers.Single(row => row.id == patient).body;
                    body.substances.Single(row => row.id == "substance:stimulant").amount = 1;
                    body.medicationHistory = new[] { new SavedMedicationAdministration { medication = "medication:stimulant", elapsedSeconds = 0 } };
                }
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(underway, world, out world, out reason), Is.True, reason);
                for (int i = 0; i < 350; i++) world.Tick(.1, air);
                Assert.That(world.Facilities.TryGetSnapshot("medicine-store", out var store), Is.True);
                Assert.That(store.Inventory.Count(medicine), Is.EqualTo(changedWhileWalking ? 4 : 3));
                var final = GridWorldPersistence.CaptureForSceneReload(world);
                var finalBody = final.construction.workers.Single(row => row.id == patient).body;
                Assert.That(finalBody.medicationHistory.Single(row => row.medication == "medication:stimulant").elapsedSeconds, Is.LessThan(60));
                Assert.That(world.Residents.TryRead(patient, out var finished), Is.True);
                Assert.That(finished.ActivityId, Is.Not.EqualTo("activity:withdrawal-medication"));
            }
        }

        private static BodyMedicationPolicy IllnessPolicy(double interval, double maximumBurden) =>
            new BodyMedicationPolicy("oral-medication", "pill", interval, maximumBurden,
                new BodyMedicationCondition[] { new MedicationIllnessCondition("fever") });

        private static ActorPopulation Population()
        {
            var substance = new BodySubstanceRule("drug", "시험 약물", 1, 1, 10, 1, .01, 1, .01,
                null, new[] { new BodyCapacityEffect("walk", .5) }, null);
            var health = new BodyHealthProfile(new[] { substance }, new[]
            {
                new BodyMedicationRule("oral-medication", "경구 약", "pill", true, new[] { new BodySubstanceDose("drug", 1) }),
                new BodyMedicationRule("injected-medication", "주사 약", "ampoule", false, new[] { new BodySubstanceDose("drug", 1) })
            }, new[] { new BodyPathogenRule("fever", 1, 0, 1, 1, 0, 0) });
            var plan = new BodyPlan("medication-test", new[] { "leg", "core" }, new[] { "다리", "중추" }, new[] { -1, -1 },
                new[] { 10d, 10d }, new[] { "walk", "alert" }, new[] { 1d, 1d }, new[] { new[] { 1d, 0d }, new[] { 0d, 1d } },
                physiology: new BodyPhysiologyRule(new[] { "alert" }, 0, 0, .1, .2, .3, .4, .1, .2),
                illnesses: new[] { WoundIllnessRule.FromContact("fever", "시험 열병", "walk", 0, 100, .9) }, healthProfile: health);
            var people = new ActorPopulation();
            people.BindHealthProgress((id, formula) => 1, (id, text) => { }, gas => false, (gas, cell) => 0);
            people.ConfigureBodies(new[] { plan }, "medication-test", "walk");
            return people;
        }
        private static WorldActor Spawn(ActorPopulation people)
        { Assert.That(people.TrySpawn("patient", default, null, out var actor), Is.True); return actor; }
        private static BodySubstanceSnapshot Substance(ActorPopulation people, string actor)
        { var rows = new List<BodySubstanceSnapshot>(); people.Bodies.CollectSubstances(actor, rows); return rows.Single(); }
    }
}
