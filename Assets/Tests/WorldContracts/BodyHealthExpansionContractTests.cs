using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class BodyHealthExpansionContractTests
    {
        public static void Verify()
        {
            RepeatedMedicationLeavesAdaptationAndWithdrawalAfterClearanceThenRecovers();
            UnconsciousPatientRejectsOralMedicationButAcceptsInjection();
            ActualIngestionAppliesOnlyTheMatchingMedicationAndConsumedUnitsOnce();
            VaccinationTakesTimeAndDoesNotRemoveAnExistingInfection();
            CompletedVaccineProtectsOnlyItsOwnPathogen();
            ImmunosuppressionChangesInfectionAndRecoveryWithoutErasingVaccineMemory();
            PartialDrugAndVaccineStateRestoreWithoutReadministrationAndContinueOnce();
            InvalidHealthStateIsRejectedWithoutPublishingAPartiallyRestoredActor();
            RepeatedSuppressorDosesWeakenImmuneEffectsAtTheSameAmountAndPreserveWithdrawalAndMemory();
        }

        [Test]
        public static void RepeatedMedicationLeavesAdaptationAndWithdrawalAfterClearanceThenRecovers()
        {
            var records = new List<string>();
            var people = Population(records);
            var actor = Spawn(people);
            Assert.That(people.TryAdministerMedication(actor.Id, "tonic-oral"), Is.True);
            Assert.That(actor.TryReadCapacity("walk", out double boosted), Is.True);
            Assert.That(boosted, Is.EqualTo(1.5).Within(1e-10));
            for (int i = 0; i < 4; i++)
            {
                people.AdvancePhysiology(.5);
                Assert.That(people.TryAdministerMedication(actor.Id, "tonic-oral"), Is.True);
            }
            var adapted = Substance(people, actor.Id, "stimulant");
            Assert.That(adapted.Tolerance, Is.GreaterThan(0));
            Assert.That(adapted.Dependence, Is.GreaterThan(0));
            Assert.That(actor.Walking, Is.LessThan(boosted));
            people.AdvancePhysiology(8);
            var cleared = Substance(people, actor.Id, "stimulant");
            Assert.That(cleared.Amount, Is.LessThan(.001));
            Assert.That(cleared.Tolerance, Is.GreaterThan(.1));
            Assert.That(cleared.Dependence, Is.GreaterThan(.1));
            Assert.That(cleared.Withdrawal, Is.GreaterThan(.2));
            Assert.That(actor.Walking, Is.LessThan(1));
            Assert.That(records.Count(text => text == "각성 물질 금단 시작"), Is.EqualTo(1));
            for (int i = 0; i < 10; i++) people.AdvancePhysiology(300);
            var remaining = new List<BodySubstanceSnapshot>();
            people.Bodies.CollectSubstances(actor.Id, remaining);
            Assert.That(remaining, Is.Empty);
            Assert.That(actor.Walking, Is.EqualTo(1).Within(1e-10));
            Assert.That(records.Count(text => text == "각성 물질 금단 완화"), Is.EqualTo(1));
        }

        [Test]
        public static void UnconsciousPatientRejectsOralMedicationButAcceptsInjection()
        {
            var people = Population(new List<string>());
            var actor = Spawn(people);
            Assert.That(people.TryApplyCombatStatus(actor.Id, 0, 10, 0, 0, 0), Is.True);
            Assert.That(people.Bodies.TryReadVitals(actor.Id, out var vitals) && !vitals.IsConscious, Is.True);
            Assert.That(people.CanAdministerMedication(actor.Id, "tonic-oral"), Is.False);
            Assert.That(people.TryAdministerMedication(actor.Id, "tonic-oral"), Is.False);
            Assert.That(actor.CaptureBody().substances, Is.Null);
            Assert.That(people.CanAdministerMedication(actor.Id, "tonic-injection"), Is.True);
            Assert.That(people.TryAdministerMedication(actor.Id, "tonic-injection"), Is.True);
            Assert.That(Substance(people, actor.Id, "stimulant").Amount, Is.EqualTo(1));
        }

        [Test]
        public static void ActualIngestionAppliesOnlyTheMatchingMedicationAndConsumedUnitsOnce()
        {
            var records = new List<string>();
            var people = Population(records);
            var actor = Spawn(people);
            Assert.That(people.TryExposeToIngestion(actor.Id, "ordinary-food", 3), Is.True);
            Assert.That(actor.CaptureBody().substances, Is.Null);
            Assert.That(people.TryExposeToIngestion(actor.Id, "tonic-item", 2), Is.True);
            Assert.That(Substance(people, actor.Id, "stimulant").Amount, Is.EqualTo(2));
            Assert.That(records.Count(text => text == "강장제 투여"), Is.EqualTo(1));
            Assert.That(actor.CaptureBody().substances.Length, Is.EqualTo(1));
            Assert.That(people.TryExposeToIngestion(actor.Id, "tonic-item", 0), Is.False);
            Assert.That(Substance(people, actor.Id, "stimulant").Amount, Is.EqualTo(2));
            people.AdvancePhysiology(.5);
            Assert.That(Substance(people, actor.Id, "stimulant").Amount, Is.EqualTo(2 * Math.Exp(-.5)).Within(1e-10));
            Assert.That(records.Count(text => text == "강장제 투여"), Is.EqualTo(1));
        }

        [Test]
        public static void VaccinationTakesTimeAndDoesNotRemoveAnExistingInfection()
        {
            var people = Population(new List<string>());
            var actor = Spawn(people);
            Assert.That(people.TryExposeToPathogen(actor.Id, "fever-a", 1), Is.True);
            Assert.That(people.TryVaccinate(actor.Id, "vaccine-a"), Is.True);
            Assert.That(Immunity(people, actor.Id, "fever-a").Protection, Is.Zero);
            Assert.That(Immunity(people, actor.Id, "fever-a").VaccineProgress, Is.Zero);
            Assert.That(people.Bodies.GetIllnessCount(actor.Id), Is.EqualTo(1));
            people.AdvancePhysiology(2);
            Assert.That(Immunity(people, actor.Id, "fever-a").Protection, Is.EqualTo(.5).Within(1e-10));
            people.AdvancePhysiology(2);
            Assert.That(Immunity(people, actor.Id, "fever-a").Protection, Is.EqualTo(1).Within(1e-10));
            Assert.That(people.Bodies.TryReadIllness(actor.Id, 0, out var illness), Is.True);
            Assert.That(illness.Id, Is.EqualTo("fever-a"));
            Assert.That(illness.Active, Is.True);
            Assert.That(illness.Progress, Is.EqualTo(4).Within(1e-10));
        }

        [Test]
        public static void CompletedVaccineProtectsOnlyItsOwnPathogen()
        {
            var records = new List<string>();
            var people = Population(records);
            var actor = Spawn(people);
            Assert.That(people.TryVaccinate(actor.Id, "vaccine-a"), Is.True);
            people.AdvancePhysiology(4);
            Assert.That(people.TryExposeToPathogen(actor.Id, "fever-a", 10), Is.True);
            Assert.That(people.Bodies.GetIllnessCount(actor.Id), Is.Zero);
            Assert.That(people.TryExposeToPathogen(actor.Id, "fever-b", 1), Is.True);
            Assert.That(people.Bodies.TryReadIllness(actor.Id, 0, out var illness), Is.True);
            Assert.That(illness.Id, Is.EqualTo("fever-b"));
            Assert.That(people.Bodies.GetIllnessCount(actor.Id), Is.EqualTo(1));
            Assert.That(records.Count(text => text == "A 백신 면역 형성"), Is.EqualTo(1));
            Assert.That(people.TryVaccinate(actor.Id, "vaccine-a"), Is.False);
        }

        [Test]
        public static void ImmunosuppressionChangesInfectionAndRecoveryWithoutErasingVaccineMemory()
        {
            var people = Population(new List<string>());
            var healthy = Spawn(people, "healthy");
            var suppressed = Spawn(people, "suppressed");
            Assert.That(people.TryVaccinate(healthy.Id, "vaccine-a"), Is.True);
            Assert.That(people.TryVaccinate(suppressed.Id, "vaccine-a"), Is.True);
            people.AdvancePhysiology(2);
            double memory = Immunity(people, suppressed.Id, "fever-a").Protection;
            Assert.That(memory, Is.EqualTo(.5).Within(1e-10));
            Assert.That(people.TryAdministerMedication(suppressed.Id, "immune-injection"), Is.True);
            Assert.That(Immunity(people, suppressed.Id, "fever-a").Protection, Is.EqualTo(memory));
            Assert.That(people.TryExposeToPathogen(healthy.Id, "fever-a", .6), Is.True);
            Assert.That(people.TryExposeToPathogen(suppressed.Id, "fever-a", .6), Is.True);
            Assert.That(people.Bodies.GetIllnessCount(healthy.Id), Is.Zero);
            Assert.That(people.Bodies.GetIllnessCount(suppressed.Id), Is.EqualTo(1));
            Assert.That(people.TryExposeToPathogen(healthy.Id, "fever-a", 2), Is.True);
            people.AdvancePhysiology(2);
            Assert.That(people.Bodies.TryReadIllness(healthy.Id, 0, out var normalRecovery), Is.True);
            Assert.That(people.Bodies.TryReadIllness(suppressed.Id, 0, out var slowRecovery), Is.True);
            Assert.That(slowRecovery.Progress, Is.GreaterThan(0).And.LessThan(normalRecovery.Progress));
            Assert.That(Immunity(people, suppressed.Id, "fever-a").Protection, Is.GreaterThanOrEqualTo(memory));
            Assert.That(Immunity(people, suppressed.Id, "fever-a").Protection,
                Is.LessThan(Immunity(people, healthy.Id, "fever-a").Protection));
        }

        [Test]
        public static void PartialDrugAndVaccineStateRestoreWithoutReadministrationAndContinueOnce()
        {
            var original = Population(new List<string>());
            var actor = Spawn(original);
            Assert.That(original.TryAdministerMedication(actor.Id, "tonic-oral"), Is.True);
            Assert.That(original.TryVaccinate(actor.Id, "vaccine-a"), Is.True);
            original.AdvancePhysiology(1.25);
            var saved = actor.CaptureBody();
            var resumedRecords = new List<string>();
            var restored = Population(resumedRecords);
            Assert.That(restored.TryRestore(actor.Id, default, saved, true, out var resumed), Is.True);
            AssertEquivalentHealth(original, restored, actor.Id);
            Assert.That(resumed.Walking, Is.EqualTo(actor.Walking).Within(1e-10));
            Assert.That(restored.TryVaccinate(actor.Id, "vaccine-a"), Is.False);
            Assert.That(resumedRecords, Is.Empty);
            original.AdvancePhysiology(2.75);
            restored.AdvancePhysiology(2.75);
            AssertEquivalentHealth(original, restored, actor.Id);
            Assert.That(resumed.Walking, Is.EqualTo(actor.Walking).Within(1e-10));
            Assert.That(resumedRecords.Count(text => text == "A 백신 면역 형성"), Is.EqualTo(1));
            Assert.That(resumedRecords.Any(text => text == "강장제 투여" || text == "A 백신 접종"), Is.False);
            restored.AdvancePhysiology(1);
            Assert.That(resumedRecords.Count(text => text == "A 백신 면역 형성"), Is.EqualTo(1));
        }

        [Test]
        public static void InvalidHealthStateIsRejectedWithoutPublishingAPartiallyRestoredActor()
        {
            var original = Population(new List<string>());
            var actor = Spawn(original);
            Assert.That(original.TryAdministerMedication(actor.Id, "tonic-oral"), Is.True);
            Assert.That(original.TryVaccinate(actor.Id, "vaccine-a"), Is.True);
            original.AdvancePhysiology(1);
            Action<SavedBody>[] corruptions =
            {
                saved => saved.substances[0].amount = -1,
                saved => saved.substances[0].tolerance = double.NaN,
                saved => saved.immunity[0].vaccineWork = 4,
                saved => saved.immunity[0].pathogen = "unregistered-pathogen"
            };
            foreach (var corrupt in corruptions)
            {
                var invalid = actor.CaptureBody();
                corrupt(invalid);
                var target = Population(new List<string>());
                Assert.Throws<ArgumentException>(() => target.TryRestore(actor.Id, default, invalid, true, out _));
                Assert.That(target.TryRestore(actor.Id, default, actor.CaptureBody(), true, out _), Is.True);
                AssertEquivalentHealth(original, target, actor.Id);
            }
        }

        [Test]
        public static void RepeatedSuppressorDosesWeakenImmuneEffectsAtTheSameAmountAndPreserveWithdrawalAndMemory()
        {
            var records = new List<string>();
            var adapted = Population(records, adaptiveSuppressor: true);
            var naive = Population(new List<string>(), adaptiveSuppressor: true);
            var tolerantPatient = Spawn(adapted);
            var naivePatient = Spawn(naive);
            Assert.That(adapted.TryVaccinate(tolerantPatient.Id, "vaccine-a"), Is.True);
            Assert.That(naive.TryVaccinate(naivePatient.Id, "vaccine-a"), Is.True);
            adapted.AdvancePhysiology(4);
            naive.AdvancePhysiology(4);
            Assert.That(adapted.TryAdministerMedication(tolerantPatient.Id, "immune-injection"), Is.True);
            for (int i = 0; i < 4; i++)
            {
                adapted.AdvancePhysiology(.5);
                Assert.That(adapted.TryAdministerMedication(tolerantPatient.Id, "immune-injection"), Is.True);
            }
            // Clearance is one per second in this profile: wait until the repeated doses reach the naive dose's amount.
            adapted.AdvancePhysiology(Math.Log(Substance(adapted, tolerantPatient.Id, "suppressor").Amount));
            Assert.That(naive.TryAdministerMedication(naivePatient.Id, "immune-injection"), Is.True);
            var tolerantDose = Substance(adapted, tolerantPatient.Id, "suppressor");
            var naiveDose = Substance(naive, naivePatient.Id, "suppressor");
            Assert.That(tolerantDose.Amount, Is.EqualTo(naiveDose.Amount).Within(1e-10));
            Assert.That(tolerantDose.Tolerance, Is.GreaterThan(.5));
            Assert.That(naiveDose.Tolerance, Is.Zero);
            Assert.That(adapted.TryExposeToPathogen(tolerantPatient.Id, "fever-b", .4), Is.True);
            Assert.That(naive.TryExposeToPathogen(naivePatient.Id, "fever-b", .4), Is.True);
            Assert.That(adapted.Bodies.GetIllnessCount(tolerantPatient.Id), Is.Zero);
            Assert.That(naive.Bodies.GetIllnessCount(naivePatient.Id), Is.EqualTo(1));
            Assert.That(Immunity(adapted, tolerantPatient.Id, "fever-a").Protection, Is.EqualTo(1));
            adapted.AdvancePhysiology(8);
            var withdrawal = Substance(adapted, tolerantPatient.Id, "suppressor");
            Assert.That(withdrawal.Amount, Is.LessThan(.001));
            Assert.That(withdrawal.Tolerance, Is.GreaterThan(.1));
            Assert.That(withdrawal.Dependence, Is.GreaterThan(.1));
            Assert.That(withdrawal.Withdrawal, Is.GreaterThan(.2));
            Assert.That(tolerantPatient.Walking, Is.LessThan(1));
            Assert.That(Immunity(adapted, tolerantPatient.Id, "fever-a").Protection, Is.EqualTo(1));
            for (int i = 0; i < 10; i++) adapted.AdvancePhysiology(300);
            Assert.That(tolerantPatient.Walking, Is.EqualTo(1).Within(1e-10));
            Assert.That(Immunity(adapted, tolerantPatient.Id, "fever-a").Protection, Is.EqualTo(1));
            Assert.That(records.Count(text => text == "면역 억제 물질 금단 시작"), Is.EqualTo(1));
            Assert.That(records.Count(text => text == "면역 억제 물질 금단 완화"), Is.EqualTo(1));
        }

        private static ActorPopulation Population(List<string> records, bool adaptiveSuppressor = false)
        {
            var stimulant = new BodySubstanceRule("stimulant", "각성 물질", 1, 1, 20, 1, .01, 1, .01,
                new[] { new BodyCapacityEffect("walk", 1.5) }, new[] { new BodyCapacityEffect("walk", .5) },
                new[] { new BodyCapacityEffect("walk", .25) });
            var suppressor = new BodySubstanceRule("suppressor", "면역 억제 물질", adaptiveSuppressor ? 1 : .001, 1, 10,
                adaptiveSuppressor ? 1 : 0, adaptiveSuppressor ? .01 : 0, adaptiveSuppressor ? 1 : 0, adaptiveSuppressor ? .01 : 0,
                null, adaptiveSuppressor ? new[] { new BodyCapacityEffect("walk", .5) } : null, null, immuneResponseFactor: .25);
            var profile = new BodyHealthProfile(new[] { stimulant, suppressor },
                new[]
                {
                    new BodyMedicationRule("tonic-oral", "강장제", "tonic-item", true, new[] { new BodySubstanceDose("stimulant", 1) }),
                    new BodyMedicationRule("tonic-injection", "강장 주사", "tonic-ampoule", false, new[] { new BodySubstanceDose("stimulant", 1) }),
                    new BodyMedicationRule("immune-injection", "면역 억제 주사", "immune-ampoule", false, new[] { new BodySubstanceDose("suppressor", 1) })
                },
                new[]
                {
                    new BodyPathogenRule("fever-a", 1, 0, 1, 2, .8, 0),
                    new BodyPathogenRule("fever-b", 1, 0, 1, 2, .8, 0)
                }, new[] { new BodyVaccineRule("vaccine-a", "A 백신", "fever-a", 4, 1) }, "immune");
            var plan = new BodyPlan("health-test", new[] { "leg", "brain", "immune-organ" }, new[] { "다리", "뇌", "면역 기관" },
                new[] { -1, -1, -1 }, new[] { 10d, 10d, 10d }, new[] { "walk", "alert", "immune" }, new[] { 1d, 1d, 1d },
                new[] { new[] { 1d, 0d, 0d }, new[] { 0d, 1d, 0d }, new[] { 0d, 0d, 1d } },
                physiology: new BodyPhysiologyRule(new[] { "alert" }, 0, 0, .2, .3, .4, .5, .1, .2),
                illnesses: new[]
                {
                    WoundIllnessRule.FromContact("fever-a", "A 열병", "walk", 0, 8, .8),
                    WoundIllnessRule.FromContact("fever-b", "B 열병", "walk", 0, 8, .8)
                }, healthProfile: profile);
            var people = new ActorPopulation();
            people.BindHealthProgress((id, formula) => 1, (id, text) => records.Add(text), gas => false, (gas, cell) => 0);
            people.ConfigureBodies(new[] { plan }, "health-test", "walk");
            return people;
        }

        private static WorldActor Spawn(ActorPopulation people, string id = "patient")
        {
            Assert.That(people.TrySpawn(id, default, null, out var actor), Is.True);
            return actor;
        }

        private static BodySubstanceSnapshot Substance(ActorPopulation people, string actor, string id)
        {
            var rows = new List<BodySubstanceSnapshot>();
            people.Bodies.CollectSubstances(actor, rows);
            return rows.Single(row => row.Id == id);
        }

        private static BodyImmunitySnapshot Immunity(ActorPopulation people, string actor, string pathogen)
        {
            var rows = new List<BodyImmunitySnapshot>();
            people.Bodies.CollectImmunity(actor, rows);
            return rows.Single(row => row.Pathogen == pathogen);
        }

        private static void AssertEquivalentHealth(ActorPopulation expected, ActorPopulation actual, string actor)
        {
            var left = Substance(expected, actor, "stimulant");
            var right = Substance(actual, actor, "stimulant");
            Assert.That(right.Amount, Is.EqualTo(left.Amount).Within(1e-10));
            Assert.That(right.Tolerance, Is.EqualTo(left.Tolerance).Within(1e-10));
            Assert.That(right.Dependence, Is.EqualTo(left.Dependence).Within(1e-10));
            Assert.That(right.Withdrawal, Is.EqualTo(left.Withdrawal).Within(1e-10));
            var memory = Immunity(expected, actor, "fever-a");
            var resumed = Immunity(actual, actor, "fever-a");
            Assert.That(resumed.Protection, Is.EqualTo(memory.Protection).Within(1e-10));
            Assert.That(resumed.VaccineProgress, Is.EqualTo(memory.VaccineProgress).Within(1e-10));
            Assert.That(resumed.Exposure, Is.EqualTo(memory.Exposure).Within(1e-10));
        }
    }
}
