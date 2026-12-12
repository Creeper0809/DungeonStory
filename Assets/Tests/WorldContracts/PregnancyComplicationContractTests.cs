using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class PregnancyComplicationContractTests
    {
        public static void Verify()
        {
            HypoxiaInfectionAndSubstanceExposureAccumulateClinicalComplications();
            RemovingTheSourceAndStabilizingReducesSeverityAndResolvesTheClinicalIllness();
            PartialPregnancyRestorePreservesIdentityFetalStateAndFurtherClinicalProgress();
            SevereFetalDamageEndsPregnancyOnceAndCannotDeliverOrReplayAfterRestore();
            EmergencyDeliveryRequiresBothClinicalSeverityAndViableProgress();
            InvalidSeverityParentAndDuplicatePregnancyInputsAreRejected();
            FetalDamageIntegratesOnlyThePostOnsetRampAndClampedPlateauAcrossTimePartitions();
            ComplicationOrderDoesNotChangeTheSameTickBodyInputs();
            HealthyLatePregnancyWalkingPenaltyDoesNotCreateItsOwnComplication();
            HealingTheWalkingInjuryAllowsRecoveryWhileTheClinicalWalkingPenaltyRemains();
        }

        [Test]
        public static void HypoxiaInfectionAndSubstanceExposureAccumulateClinicalComplications()
        {
            foreach (string source in new[] { "hypoxia", "infection", "substance" })
            {
                var records = new List<string>();
                var people = Pregnant(records, .2, out var mother);
                if (source == "hypoxia") Assert.That(people.Bodies.TryInjure(mother.Id, "lung", 5), Is.True);
                else if (source == "infection") Assert.That(people.TryExposeToPathogen(mother.Id, "fever", 1), Is.True);
                else Assert.That(people.TryAdministerMedication(mother.Id, "risk-injection"), Is.True);
                Assert.That(Complications(people, mother.Id), Is.Empty);
                people.AdvancePhysiology(2);
                var complication = Complications(people, mother.Id).Single();
                Assert.That(complication.Id, Is.EqualTo("placental-risk"), source);
                Assert.That(complication.Severity, Is.GreaterThan(.3), source);
                Assert.That(complication.Active, Is.True, source);
                Assert.That(mother.TryReadCapacity("walk", out double walking), Is.True);
                Assert.That(walking, Is.LessThan(.9), source);
                Assert.That(people.Bodies.TryReadVitals(mother.Id, out var vitals), Is.True);
                Assert.That(vitals.BloodLoss, Is.GreaterThan(0), source);
                Assert.That(people.Bodies.TryReadPregnancy(mother.Id, out var pregnancy), Is.True);
                Assert.That(pregnancy.FetalHealth, Is.LessThan(1).And.GreaterThan(0), source);
                Assert.That(records.Count(text => text == "임신성 증상 발병"), Is.EqualTo(1), source);
            }
        }

        [Test]
        public static void RemovingTheSourceAndStabilizingReducesSeverityAndResolvesTheClinicalIllness()
        {
            var records = new List<string>();
            var people = Pregnant(records, .2, out var mother);
            Assert.That(people.Bodies.TryInjure(mother.Id, "lung", 5), Is.True);
            people.AdvancePhysiology(2);
            double severity = Complications(people, mother.Id).Single().Severity;
            Assert.That(people.Bodies.TryTreat(mother.Id, "lung", 5), Is.True);
            Assert.That(people.CanStabilizePregnancy(mother.Id), Is.True);
            Assert.That(people.TryStabilizePregnancy(mother.Id, .25), Is.True);
            Assert.That(Complications(people, mother.Id).Single().Severity, Is.LessThan(severity));
            people.AdvancePhysiology(3);
            Assert.That(Complications(people, mother.Id), Is.Empty);
            Assert.That(people.Bodies.GetIllnessCount(mother.Id), Is.Zero);
            Assert.That(mother.Walking, Is.EqualTo(1).Within(1e-10));
            Assert.That(people.CanStabilizePregnancy(mother.Id), Is.False);
            Assert.That(people.TryStabilizePregnancy(mother.Id, .25), Is.False);
            Assert.That(records.Count(text => text == "임신성 증상 발병"), Is.EqualTo(1));
            Assert.That(records.Count(text => text == "임신성 증상 회복"), Is.EqualTo(1));
            Assert.That(records.Count(text => text == "임신 합병증 안정 처치"), Is.EqualTo(1));
        }

        [Test]
        public static void PartialPregnancyRestorePreservesIdentityFetalStateAndFurtherClinicalProgress()
        {
            var records = new List<string>();
            var people = Pregnant(records, .2, out var mother);
            Assert.That(people.Bodies.TryInjure(mother.Id, "lung", 5), Is.True);
            people.AdvancePhysiology(2);
            Assert.That(people.Bodies.TryReadPregnancy(mother.Id, out var before), Is.True);
            var resumedRecords = new List<string>();
            var restored = Population(resumedRecords);
            Assert.That(restored.TryRestore(mother.Id, default, mother.CaptureBody(), true, out var resumed), Is.True);
            AssertPregnancyEqual(people, restored, mother.Id);
            Assert.That(resumedRecords, Is.Empty);
            people.AdvancePhysiology(2);
            restored.AdvancePhysiology(2);
            AssertPregnancyEqual(people, restored, mother.Id);
            Assert.That(restored.Bodies.TryReadPregnancy(mother.Id, out var after), Is.True);
            Assert.That(after.Id, Is.EqualTo(before.Id));
            Assert.That(after.FetalHealth, Is.LessThan(before.FetalHealth));
            Assert.That(resumed.Walking, Is.EqualTo(mother.Walking).Within(1e-10));
            Assert.That(resumedRecords.Count(text => text == "임신성 증상 발병"), Is.Zero);
            Assert.That(records.Count(text => text == "임신성 증상 발병"), Is.EqualTo(1));
        }

        [Test]
        public static void SevereFetalDamageEndsPregnancyOnceAndCannotDeliverOrReplayAfterRestore()
        {
            var records = new List<string>();
            var people = Pregnant(records, .7, out var mother, fetalLoss: 2);
            Assert.That(people.Bodies.TryInjure(mother.Id, "lung", 5), Is.True);
            people.AdvancePhysiology(5);
            Assert.That(people.Bodies.TryReadPregnancy(mother.Id, out _), Is.False);
            Assert.That(people.CanDeliver(mother.Id), Is.False);
            Assert.That(people.TryDeliver(mother.Id), Is.False);
            Assert.That(Complications(people, mother.Id), Is.Empty);
            people.AdvancePhysiology(2);
            Assert.That(records.Count(text => text == "임신 중단 · 유산"), Is.EqualTo(1));
            var resumedRecords = new List<string>();
            var restored = Population(resumedRecords, fetalLoss: 2);
            Assert.That(restored.TryRestore(mother.Id, default, mother.CaptureBody(), true, out _), Is.True);
            restored.AdvancePhysiology(5);
            Assert.That(restored.Bodies.TryReadPregnancy(mother.Id, out _), Is.False);
            Assert.That(restored.CanDeliver(mother.Id), Is.False);
            Assert.That(resumedRecords.Count(text => text == "임신 중단 · 유산"), Is.Zero);
        }

        [Test]
        public static void EmergencyDeliveryRequiresBothClinicalSeverityAndViableProgress()
        {
            var early = Pregnant(new List<string>(), .2, out var earlyMother);
            var viable = Pregnant(new List<string>(), .7, out var viableMother);
            Assert.That(early.Bodies.TryInjure(earlyMother.Id, "lung", 5), Is.True);
            Assert.That(viable.Bodies.TryInjure(viableMother.Id, "lung", 5), Is.True);
            early.AdvancePhysiology(4);
            viable.AdvancePhysiology(4);
            Assert.That(Complications(early, earlyMother.Id).Single().Severity, Is.GreaterThanOrEqualTo(.7));
            Assert.That(Complications(viable, viableMother.Id).Single().Severity, Is.GreaterThanOrEqualTo(.7));
            Assert.That(early.Bodies.TryReadPregnancy(earlyMother.Id, out var earlyPregnancy), Is.True);
            Assert.That(viable.Bodies.TryReadPregnancy(viableMother.Id, out var viablePregnancy), Is.True);
            Assert.That(earlyPregnancy.UrgentDelivery, Is.False);
            Assert.That(viablePregnancy.UrgentDelivery, Is.True);
            Assert.That(earlyPregnancy.Progress, Is.LessThan(.6));
            Assert.That(viablePregnancy.Progress, Is.InRange(.6, .99));
        }

        [Test]
        public static void InvalidSeverityParentAndDuplicatePregnancyInputsAreRejected()
        {
            var people = Pregnant(new List<string>(), .2, out var mother);
            Assert.That(people.Bodies.TryInjure(mother.Id, "lung", 5), Is.True);
            people.AdvancePhysiology(2);
            Action<SavedBody>[] corruptions =
            {
                saved => saved.pregnancy.complications[0].severity = double.NaN,
                saved => saved.pregnancy.complications[0].severity = 1.01,
                saved => saved.pregnancy.partner = mother.Id,
                saved => saved.pregnancy.complications = new[] { saved.pregnancy.complications[0], saved.pregnancy.complications[0] },
                saved => saved.coParent = "second-authority"
            };
            foreach (var corrupt in corruptions)
            {
                var invalid = mother.CaptureBody();
                corrupt(invalid);
                var target = Population(new List<string>());
                Assert.Throws<ArgumentException>(() => target.TryRestore(mother.Id, default, invalid, true, out _));
                Assert.That(target.TryRestore(mother.Id, default, mother.CaptureBody(), true, out _), Is.True);
                AssertPregnancyEqual(people, target, mother.Id);
            }
        }

        [Test]
        public static void FetalDamageIntegratesOnlyThePostOnsetRampAndClampedPlateauAcrossTimePartitions()
        {
            foreach (var sample in new[] { (Seconds: 6, FetalLoss: 1d, ExpectedHealth: .9), (Seconds: 12, FetalLoss: .05, ExpectedHealth: .775) })
            {
                var rule = new BodyPregnancyComplicationRule("ramp-risk", "누적 위험", "clinical-condition",
                    new BodyPregnancyStress[] { new PregnancyIllnessStress("fever", 1) },
                    0, .1, 0, .5, sample.FetalLoss, 0, .9, .6);
                var whole = Pregnant(new List<string>(), .2, out var first, complicationRules: new[] { rule });
                var split = Pregnant(new List<string>(), .2, out var second, complicationRules: new[] { rule });
                Assert.That(whole.TryExposeToPathogen(first.Id, "fever", 1), Is.True);
                Assert.That(split.TryExposeToPathogen(second.Id, "fever", 1), Is.True);
                whole.AdvancePhysiology(sample.Seconds);
                for (int i = 0; i < sample.Seconds; i++) split.AdvancePhysiology(1);
                Assert.That(whole.Bodies.TryReadPregnancy(first.Id, out var continuous), Is.True);
                Assert.That(split.Bodies.TryReadPregnancy(second.Id, out var partitioned), Is.True);
                Assert.That(continuous.FetalHealth, Is.EqualTo(sample.ExpectedHealth).Within(1e-10));
                Assert.That(partitioned.FetalHealth, Is.EqualTo(continuous.FetalHealth).Within(1e-10));
                Assert.That(partitioned.Progress, Is.EqualTo(continuous.Progress).Within(1e-10));
                Assert.That(Complications(split, second.Id).Single().Severity,
                    Is.EqualTo(Complications(whole, first.Id).Single().Severity).Within(1e-10));
            }
            // A source-free recovery crosses onset and zero within this interval; only its initial ramp causes damage.
            var recoveringRule = new BodyPregnancyComplicationRule("recovering-risk", "회복 중인 위험", "clinical-condition",
                new BodyPregnancyStress[] { new PregnancyIllnessStress("fever", 1) }, 0, .1, .1, .5, .05, 0, .9, .6);
            Pregnant(new List<string>(), .2, out var patient, complicationRules: new[] { recoveringRule });
            var saved = patient.CaptureBody();
            saved.pregnancy.complications = new[] { new SavedPregnancyComplication { id = "recovering-risk", severity = .8 } };
            saved.illnesses = new[] { new SavedIllness { id = "clinical-condition", active = true, progress = 0 } };
            var recoveringWhole = Population(new List<string>(), complicationRules: new[] { recoveringRule });
            var recoveringSplit = Population(new List<string>(), complicationRules: new[] { recoveringRule });
            Assert.That(recoveringWhole.TryRestore(patient.Id, default, saved, true, out _), Is.True);
            Assert.That(recoveringSplit.TryRestore(patient.Id, default, saved, true, out _), Is.True);
            recoveringWhole.AdvancePhysiology(12);
            for (int i = 0; i < 12; i++) recoveringSplit.AdvancePhysiology(1);
            Assert.That(recoveringWhole.Bodies.TryReadPregnancy(patient.Id, out var recoveredWhole), Is.True);
            Assert.That(recoveringSplit.Bodies.TryReadPregnancy(patient.Id, out var recoveredSplit), Is.True);
            Assert.That(recoveredWhole.FetalHealth, Is.EqualTo(.955).Within(1e-10));
            Assert.That(recoveredSplit.FetalHealth, Is.EqualTo(recoveredWhole.FetalHealth).Within(1e-10));
            Assert.That(Complications(recoveringWhole, patient.Id), Is.Empty);
            Assert.That(Complications(recoveringSplit, patient.Id), Is.Empty);
        }

        [Test]
        public static void ComplicationOrderDoesNotChangeTheSameTickBodyInputs()
        {
            var source = new BodyPregnancyComplicationRule("source-risk", "원인 위험", "clinical-condition",
                new BodyPregnancyStress[] { new PregnancyCapacityStress("breath", 1) }, 0, 1, 0, .3, 0, 0, .9, .6);
            var downstream = new BodyPregnancyComplicationRule("downstream-risk", "후속 위험", "secondary-condition",
                new BodyPregnancyStress[] { new PregnancyIllnessStress("clinical-condition", .5) }, 0, 1, 0, .3, 0, 0, .9, .6);
            var forward = Pregnant(new List<string>(), .2, out var first, complicationRules: new[] { source, downstream });
            var reverse = Pregnant(new List<string>(), .2, out var second, complicationRules: new[] { downstream, source });
            Assert.That(forward.Bodies.TryInjure(first.Id, "lung", 5), Is.True);
            Assert.That(reverse.Bodies.TryInjure(second.Id, "lung", 5), Is.True);
            forward.AdvancePhysiology(1);
            reverse.AdvancePhysiology(1);
            Assert.That(Complications(forward, first.Id).Select(row => row.Id), Is.EqualTo(new[] { "source-risk" }));
            Assert.That(Complications(reverse, second.Id).Select(row => row.Id), Is.EqualTo(new[] { "source-risk" }));
            Assert.That(Complications(forward, first.Id).Single().Severity, Is.EqualTo(.5).Within(1e-10));
            Assert.That(Complications(reverse, second.Id).Single().Severity, Is.EqualTo(.5).Within(1e-10));
            Assert.That(first.Walking, Is.EqualTo(second.Walking).Within(1e-10));
        }

        [Test]
        public static void HealthyLatePregnancyWalkingPenaltyDoesNotCreateItsOwnComplication()
        {
            var rule = new BodyPregnancyComplicationRule("walking-risk", "보행 원인 합병증", "clinical-condition",
                new BodyPregnancyStress[] { new PregnancyCapacityStress("walk", 1) }, 0, .5, .1, .3, 0, 0, .9, .6);
            var records = new List<string>();
            var people = Pregnant(records, .8, out var mother, complicationRules: new[] { rule }, lateWalking: .75);
            Assert.That(mother.Walking, Is.EqualTo(.75).Within(1e-10));
            people.AdvancePhysiology(5);
            Assert.That(people.Bodies.TryReadPregnancy(mother.Id, out var pregnancy), Is.True);
            Assert.That(pregnancy.Stage, Is.EqualTo("후기"));
            Assert.That(mother.Walking, Is.EqualTo(.75).Within(1e-10));
            Assert.That(Complications(people, mother.Id), Is.Empty);
            Assert.That(people.Bodies.GetIllnessCount(mother.Id), Is.Zero);
            Assert.That(records.Any(text => text == "임신성 증상 발병"), Is.False);
        }

        [Test]
        public static void HealingTheWalkingInjuryAllowsRecoveryWhileTheClinicalWalkingPenaltyRemains()
        {
            var rule = new BodyPregnancyComplicationRule("walking-risk", "보행 원인 합병증", "clinical-condition",
                new BodyPregnancyStress[] { new PregnancyCapacityStress("walk", 1) }, 0, .5, .1, .3, 0, 0, .9, .6);
            var records = new List<string>();
            var people = Pregnant(records, .8, out var mother, complicationRules: new[] { rule }, lateWalking: .75);
            Assert.That(people.Bodies.TryInjure(mother.Id, "leg", 5), Is.True);
            people.AdvancePhysiology(2);
            Assert.That(Complications(people, mother.Id).Single().Severity, Is.EqualTo(.4).Within(1e-10));
            Assert.That(people.Bodies.GetIllnessCount(mother.Id), Is.EqualTo(1));
            Assert.That(people.Bodies.TryTreat(mother.Id, "leg", 5), Is.True);
            Assert.That(mother.Walking, Is.EqualTo(.375).Within(1e-10));
            people.AdvancePhysiology(.5);
            Assert.That(Complications(people, mother.Id).Single().Severity, Is.EqualTo(.35).Within(1e-10));
            Assert.That(people.Bodies.GetIllnessCount(mother.Id), Is.EqualTo(1));
            Assert.That(mother.Walking, Is.EqualTo(.375).Within(1e-10));
            people.AdvancePhysiology(1);
            Assert.That(Complications(people, mother.Id).Single().Severity, Is.EqualTo(.25).Within(1e-10));
            Assert.That(people.Bodies.GetIllnessCount(mother.Id), Is.EqualTo(1));
            people.AdvancePhysiology(3);
            Assert.That(Complications(people, mother.Id), Is.Empty);
            Assert.That(people.Bodies.GetIllnessCount(mother.Id), Is.Zero);
            Assert.That(mother.Walking, Is.EqualTo(.75).Within(1e-10));
            Assert.That(records.Count(text => text == "임신성 증상 발병"), Is.EqualTo(1));
            Assert.That(records.Count(text => text == "임신성 증상 회복"), Is.EqualTo(1));
        }

        private static ActorPopulation Pregnant(List<string> records, double progress, out WorldActor mother, double fetalLoss = .02,
            BodyPregnancyComplicationRule[] complicationRules = null, double lateWalking = 1)
        {
            var people = Population(records, fetalLoss, complicationRules, lateWalking);
            Assert.That(people.TrySpawn("partner", default, null, out _), Is.True);
            // Public legacy save input controls a valid initial pregnancy without exposing runtime setters.
            var legacy = new SavedBody { planId = "pregnancy-test", sex = CharacterSex.Female,
                parts = Array.Empty<SavedBodyPart>(), hasAge = true, ageYears = 25, coParent = "partner", gestation = progress };
            Assert.That(people.TryRestore("mother", default, legacy, true, out mother), Is.True);
            return people;
        }

        private static ActorPopulation Population(List<string> records, double fetalLoss = .02,
            BodyPregnancyComplicationRule[] complicationRules = null, double lateWalking = 1)
        {
            var stressDrug = new BodySubstanceRule("risk-drug", "위험 물질", .01, 1, 10, 0, 0, 0, 0, null, null, null);
            var complication = new BodyPregnancyComplicationRule("placental-risk", "태반 합병증", "clinical-condition",
                new BodyPregnancyStress[] { new PregnancyCapacityStress("breath", 1), new PregnancyIllnessStress("fever", .5),
                    new PregnancySubstanceStress("risk-drug", 1) },
                0, .5, .1, .3, fetalLoss, .1, .7, .6);
            var health = new BodyHealthProfile(new[] { stressDrug },
                new[] { new BodyMedicationRule("risk-injection", "위험 물질 주사", "risk-ampoule", false, new[] { new BodySubstanceDose("risk-drug", 1) }) },
                new[] { new BodyPathogenRule("fever", 1, 0, 1, 1, 0, 0) }, complications: complicationRules ?? new[] { complication });
            var plan = new BodyPlan("pregnancy-test", new[] { "leg", "lung" }, new[] { "다리", "폐" }, new[] { -1, -1 }, new[] { 10d, 10d },
                new[] { "walk", "breath" }, new[] { 1d, 1d }, new[] { new[] { 1d, 0d }, new[] { 0d, 1d } },
                physiology: new BodyPhysiologyRule(new[] { "breath" }, 0, .001, .1, .2, .3, .4, .1, .2),
                aging: new BodyAgingRule(25, 100000, new[] { 0d }, new[] { "성인" }, new[] { new[] { 1d, 1d } }),
                illnesses: new[] { WoundIllnessRule.FromCondition("clinical-condition", "임신성 증상", "walk", 3, .5),
                    WoundIllnessRule.FromCondition("secondary-condition", "후속 증상", "walk", 3, .8),
                    WoundIllnessRule.FromContact("fever", "감염열", "walk", 0, 20, .9) },
                pregnancy: new BodyPregnancyRule("human", 18, 50, 100, 1, 1, 1, lateWalking), healthProfile: health);
            var people = new ActorPopulation(welcomeNewborn: (child, parent, partner) => true);
            people.BindHealthProgress((id, formula) => 1, (id, text) => records.Add(text), gas => false, (gas, cell) => 0);
            people.ConfigureBodies(new[] { plan }, "pregnancy-test", "walk");
            return people;
        }

        private static List<PregnancyComplicationSnapshot> Complications(ActorPopulation people, string id)
        {
            var rows = new List<PregnancyComplicationSnapshot>();
            people.Bodies.CollectPregnancyComplications(id, rows);
            return rows;
        }

        private static void AssertPregnancyEqual(ActorPopulation expected, ActorPopulation actual, string id)
        {
            Assert.That(expected.Bodies.TryReadPregnancy(id, out var before), Is.True);
            Assert.That(actual.Bodies.TryReadPregnancy(id, out var after), Is.True);
            Assert.That(after.Id, Is.EqualTo(before.Id));
            Assert.That(after.Progress, Is.EqualTo(before.Progress).Within(1e-10));
            Assert.That(after.FetalHealth, Is.EqualTo(before.FetalHealth).Within(1e-10));
            Assert.That(after.UrgentDelivery, Is.EqualTo(before.UrgentDelivery));
            Assert.That(Complications(actual, id).Single().Severity, Is.EqualTo(Complications(expected, id).Single().Severity).Within(1e-10));
        }
    }
}
