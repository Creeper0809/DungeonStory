using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    // These exchanges settle only the body capability. Inventory ownership and freshness are separate integration checks.
    public static class BodyTissueContractTests
    {
        public static void Verify()
        {
            DamagedNativeOrganKeepsIdentityDonorAndHealthThroughImplantAndReextraction();
            IncompatibleRecipientAndDonorBiologyRejectWithoutChangingTheBody();
            PreparedStagesRejectStaleBodiesAndRejectedExchangesDoNotCommit();
            ExchangeExceptionAfterBodyCommitRestoresAnatomyAndRevisions();
            CompatibleForeignTissueRejectsAndImmunosuppressionReducesTheSameResponse();
            GraftIdentityAndRejectionSurviveRestoreAndContinueWithoutReplayingSurgery();
            LegacyMechanicalReplacementKeepsItsPublicInstallationPath();
            ExchangeCallbackCannotCommitAfterItsRejectedLifetimeEnds();
            PreparedTissueStageRejectsPhysiologyAdvancementWithoutRewindingIncubation();
            SameInstantNewIncubationSurvivesTheFinalTissueCommit();
            ScarredGraftRecoveryAtItsOwnMaximumRestoresAndCanBeExtractedAgain();
            CommittedTissueChangeReportsObserverFailuresAndFinishesTheRemainingNotifications();
        }

        [Test]
        public static void DamagedNativeOrganKeepsIdentityDonorAndHealthThroughImplantAndReextraction()
        {
            var people = Population(new List<string>());
            var donor = Spawn(people, "donor");
            var recipient = Spawn(people, "recipient");
            Assert.That(people.TryReadTissue(donor.Id, "organ", out var healthySnapshot), Is.True);
            Assert.That(people.Bodies.TryInjure(donor.Id, "organ", 4), Is.True);
            Assert.That(people.TryReadTissue(donor.Id, "organ", out var damagedSnapshot), Is.True);
            Assert.That(healthySnapshot.Health, Is.EqualTo(1));
            Assert.That(damagedSnapshot.Health, Is.EqualTo(.6).Within(1e-10));
            Assert.That(damagedSnapshot.Identity, Is.EqualTo(healthySnapshot.Identity));
            TissueMaterial material = Extract(people, donor.Id);
            Assert.That(material.Donor, Is.EqualTo(donor.Id));
            Assert.That(material.Biology, Is.EqualTo("human-biology"));
            Assert.That(material.Health, Is.EqualTo(.6).Within(1e-10));
            Assert.That(people.Bodies.TryReadPart(donor.Id, "organ", out var removed) && removed.Missing, Is.True);
            Assert.That(people.TryReadTissue(donor.Id, "organ", out _), Is.False);
            Assert.That(people.Bodies.TrySever(recipient.Id, "organ"), Is.True);
            Assert.That(people.TryPrepareTissueImplant(recipient.Id, "organ", material, out var implant), Is.True);
            Assert.That(implant.TryCommit(commit => commit()), Is.True);
            Assert.That(people.Bodies.TryReadPart(recipient.Id, "organ", out var attached), Is.True);
            Assert.That(attached.Health, Is.EqualTo(6).Within(1e-10));
            Assert.That(recipient.Walking, Is.EqualTo(.6).Within(1e-10));
            TissueMaterial reextracted = Extract(people, recipient.Id);
            Assert.That(reextracted.Identity, Is.EqualTo(material.Identity));
            Assert.That(reextracted.Donor, Is.EqualTo(material.Donor));
            Assert.That(reextracted.Biology, Is.EqualTo(material.Biology));
            Assert.That(reextracted.Implant, Is.EqualTo(material.Implant));
            Assert.That(reextracted.Health, Is.EqualTo(material.Health).Within(1e-10));
            Assert.That(reextracted.PermanentLoss, Is.EqualTo(material.PermanentLoss).Within(1e-10));
            Assert.That(people.Bodies.TryReadPart(recipient.Id, "organ", out removed) && removed.Missing, Is.True);
        }

        [Test]
        public static void IncompatibleRecipientAndDonorBiologyRejectWithoutChangingTheBody()
        {
            var people = Population(new List<string>());
            var donor = Spawn(people, "donor");
            var foreignRecipient = Spawn(people, "foreign-recipient", "incompatible");
            TissueMaterial material = Extract(people, donor.Id);
            Assert.That(people.Bodies.TrySever(foreignRecipient.Id, "organ"), Is.True);
            Assert.That(people.CanImplantTissue(foreignRecipient.Id, "organ", material), Is.False);
            Assert.That(people.TryPrepareTissueImplant(foreignRecipient.Id, "organ", material, out _), Is.False);
            Assert.That(people.Bodies.TryReadPart(foreignRecipient.Id, "organ", out var part) && part.Missing, Is.True);
            var recipient = Spawn(people, "recipient");
            Assert.That(people.Bodies.TrySever(recipient.Id, "organ"), Is.True);
            var incompatibleMaterial = new TissueMaterial("incompatible-organ", material.Implant, "other-donor", "incompatible-biology", 1, 0);
            Assert.That(people.CanImplantTissue(recipient.Id, "organ", incompatibleMaterial), Is.False);
            Assert.That(people.TryPrepareTissueImplant(recipient.Id, "organ", incompatibleMaterial, out _), Is.False);
            Assert.That(Grafts(people, recipient.Id), Is.Empty);
            Assert.That(people.Bodies.TryReadPart(recipient.Id, "organ", out part) && part.Missing, Is.True);
        }

        [Test]
        public static void PreparedStagesRejectStaleBodiesAndRejectedExchangesDoNotCommit()
        {
            var records = new List<string>();
            var people = Population(records);
            var donor = Spawn(people, "donor");
            Assert.That(people.TryPrepareTissueRemoval(donor.Id, "organ", out var stale), Is.True);
            Assert.That(people.Bodies.TryInjure(donor.Id, "organ", 1), Is.True);
            bool called = false;
            Assert.That(stale.TryCommit(commit => { called = true; return commit(); }), Is.False);
            Assert.That(called, Is.False);
            Assert.That(people.Bodies.TryReadPart(donor.Id, "organ", out var part) && !part.Missing, Is.True);
            Assert.That(part.Health, Is.EqualTo(9));
            Assert.That(people.TryPrepareTissueRemoval(donor.Id, "organ", out var rejected), Is.True);
            Assert.That(rejected.TryCommit(commit => false), Is.False);
            Assert.That(rejected.TryCommit(commit => commit()), Is.False);
            Assert.That(people.Bodies.TryReadPart(donor.Id, "organ", out part) && !part.Missing, Is.True);
            Assert.That(part.Health, Is.EqualTo(9));
            Assert.That(records, Is.Empty);
            Assert.That(people.TryPrepareTissueRemoval(donor.Id, "organ", out var accepted), Is.True);
            Assert.That(accepted.TryCommit(commit => commit()), Is.True);
            Assert.That(accepted.TryCommit(commit => commit()), Is.False);
            Assert.That(records.Count(text => text == "기관 장기 적출"), Is.EqualTo(1));
        }

        [Test]
        public static void ExchangeExceptionAfterBodyCommitRestoresAnatomyAndRevisions()
        {
            var records = new List<string>();
            var people = Population(records);
            var donor = Spawn(people, "donor");
            Assert.That(people.Bodies.TryInjure(donor.Id, "organ", 2), Is.True);
            long injury = donor.InjuryRevision;
            long attachments = people.Bodies.AttachmentRevision(donor.Id);
            Assert.That(people.TryPrepareTissueRemoval(donor.Id, "organ", out var change), Is.True);
            Assert.Throws<InvalidOperationException>(() => change.TryCommit(commit =>
            {
                Assert.That(commit(), Is.True);
                Assert.That(people.Bodies.TryReadPart(donor.Id, "organ", out var during) && during.Missing, Is.True);
                throw new InvalidOperationException("Exchange did not settle.");
            }));
            Assert.That(people.Bodies.TryReadPart(donor.Id, "organ", out var after) && !after.Missing, Is.True);
            Assert.That(after.Health, Is.EqualTo(8));
            Assert.That(donor.Walking, Is.EqualTo(.8).Within(1e-10));
            Assert.That(donor.InjuryRevision, Is.EqualTo(injury));
            Assert.That(people.Bodies.AttachmentRevision(donor.Id), Is.EqualTo(attachments));
            Assert.That(records, Is.Empty);
            Assert.That(change.TryCommit(commit => commit()), Is.False);
        }

        [Test]
        public static void CompatibleForeignTissueRejectsAndImmunosuppressionReducesTheSameResponse()
        {
            var records = new List<string>();
            var people = Population(records);
            var donor = Spawn(people, "foreign-donor", "compatible-donor");
            var secondDonor = Spawn(people, "second-foreign-donor", "compatible-donor");
            var plain = Spawn(people, "plain");
            var suppressed = Spawn(people, "suppressed");
            Implant(people, plain.Id, Extract(people, donor.Id));
            Implant(people, suppressed.Id, Extract(people, secondDonor.Id));
            Assert.That(people.TryAdministerMedication(suppressed.Id, "suppressor-injection"), Is.True);
            people.AdvancePhysiology(3);
            var rejection = Grafts(people, plain.Id).Single();
            var protectedGraft = Grafts(people, suppressed.Id).Single();
            Assert.That(rejection.Rejection, Is.GreaterThan(.25));
            Assert.That(rejection.Rejecting, Is.True);
            Assert.That(protectedGraft.Rejection, Is.LessThan(rejection.Rejection));
            Assert.That(protectedGraft.Rejecting, Is.False);
            Assert.That(plain.Walking, Is.LessThan(suppressed.Walking));
            Assert.That(records.Count(text => text == "기관 이식 거부반응"), Is.EqualTo(1));
            Assert.That(people.TryAdministerMedication(plain.Id, "suppressor-injection"), Is.True);
            people.AdvancePhysiology(2);
            var improving = Grafts(people, plain.Id).Single();
            Assert.That(improving.Rejection, Is.LessThan(rejection.Rejection));
            Assert.That(improving.Rejecting, Is.False);
            Assert.That(records.Count(text => text == "기관 거부반응 완화"), Is.EqualTo(1));
        }

        [Test]
        public static void GraftIdentityAndRejectionSurviveRestoreAndContinueWithoutReplayingSurgery()
        {
            var people = Population(new List<string>());
            var donor = Spawn(people, "donor");
            var recipient = Spawn(people, "recipient");
            TissueMaterial material = Extract(people, donor.Id);
            Implant(people, recipient.Id, material);
            people.AdvancePhysiology(2);
            var before = Grafts(people, recipient.Id).Single();
            var resumedRecords = new List<string>();
            var restored = Population(resumedRecords);
            Assert.That(restored.TryRestore(recipient.Id, default, recipient.CaptureBody(), true, out var resumed), Is.True);
            var after = Grafts(restored, recipient.Id).Single();
            Assert.That(after.TissueId, Is.EqualTo(material.Identity));
            Assert.That(after.Donor, Is.EqualTo(material.Donor));
            Assert.That(after.Rejection, Is.EqualTo(before.Rejection).Within(1e-10));
            Assert.That(resumed.Walking, Is.EqualTo(recipient.Walking).Within(1e-10));
            Assert.That(resumedRecords, Is.Empty);
            people.AdvancePhysiology(1);
            restored.AdvancePhysiology(1);
            Assert.That(Grafts(restored, recipient.Id).Single().Rejection, Is.EqualTo(Grafts(people, recipient.Id).Single().Rejection).Within(1e-10));
            Assert.That(resumed.Walking, Is.EqualTo(recipient.Walking).Within(1e-10));
            Assert.That(resumedRecords, Is.Empty);
            Assert.That(restored.Bodies.TryReadPart(recipient.Id, "organ", out var current), Is.True);
            TissueMaterial reextracted = Extract(restored, recipient.Id);
            Assert.That(reextracted.Identity, Is.EqualTo(material.Identity));
            Assert.That(reextracted.Donor, Is.EqualTo(material.Donor));
            Assert.That(reextracted.Health, Is.EqualTo(current.Health / 10).Within(1e-10));
        }

        [Test]
        public static void LegacyMechanicalReplacementKeepsItsPublicInstallationPath()
        {
            var people = Population(new List<string>());
            var patient = Spawn(people, "patient");
            Assert.That(people.CanInstallImplant(patient.Id, "organ", "mechanical-organ"), Is.False);
            Assert.That(people.Bodies.TrySever(patient.Id, "organ"), Is.True);
            Assert.That(people.CanInstallImplant(patient.Id, "organ", "biological-organ"), Is.False);
            Assert.That(people.TryInstallImplant(patient.Id, "organ", "biological-organ"), Is.False);
            Assert.That(people.CanInstallImplant(patient.Id, "organ", "mechanical-organ"), Is.True);
            Assert.That(people.TryInstallImplant(patient.Id, "organ", "mechanical-organ"), Is.True);
            Assert.That(patient.Walking, Is.EqualTo(.8).Within(1e-10));
            Assert.That(Grafts(people, patient.Id), Is.Empty);
            Assert.That(people.CanExtractTissue(patient.Id, "organ"), Is.False);
            Assert.That(people.TryReadTissue(patient.Id, "organ", out _), Is.False);
            Assert.That(people.TryPrepareTissueRemoval(patient.Id, "organ", out _), Is.False);
            Assert.That(people.CanInstallImplant(patient.Id, "organ", "biological-organ"), Is.False);
        }

        [Test]
        public static void ExchangeCallbackCannotCommitAfterItsRejectedLifetimeEnds()
        {
            var records = new List<string>();
            var people = Population(records);
            var donor = Spawn(people, "donor");
            Assert.That(people.TryPrepareTissueRemoval(donor.Id, "organ", out var change), Is.True);
            Func<bool> retainedCommit = null;
            Assert.That(change.TryCommit(commit => { retainedCommit = commit; return false; }), Is.False);
            Assert.That(retainedCommit, Is.Not.Null);
            Assert.That(retainedCommit(), Is.False);
            Assert.That(people.Bodies.TryReadPart(donor.Id, "organ", out var organ) && !organ.Missing, Is.True);
            Assert.That(organ.Health, Is.EqualTo(10));
            Assert.That(donor.Walking, Is.EqualTo(1));
            Assert.That(records, Is.Empty);
        }

        [Test]
        public static void PreparedTissueStageRejectsPhysiologyAdvancementWithoutRewindingIncubation()
        {
            var people = Population(new List<string>());
            var patient = Spawn(people, "patient");
            Assert.That(people.TryExposeToPathogen(patient.Id, "latent-fever", 1), Is.True);
            people.AdvancePhysiology(1);
            long revision = people.Bodies.AttachmentRevision(patient.Id);
            Assert.That(people.TryPrepareTissueRemoval(patient.Id, "organ", out var prepared), Is.True);
            people.AdvancePhysiology(1);
            Assert.That(people.Bodies.AttachmentRevision(patient.Id), Is.EqualTo(revision));
            bool exchanged = false;
            Assert.That(prepared.TryCommit(commit => { exchanged = true; return commit(); }), Is.False);
            Assert.That(exchanged, Is.False);
            Assert.That(people.Bodies.TryReadIllness(patient.Id, 0, out var illness) && !illness.Active, Is.True);
            Assert.That(illness.Progress, Is.EqualTo(2));
            Assert.That(people.TryReadTissue(patient.Id, "organ", out _), Is.True);
            Assert.That(people.TryPrepareTissueRemoval(patient.Id, "organ", out var beforeExchange), Is.True);
            Assert.That(beforeExchange.TryCommit(commit => { people.AdvancePhysiology(1); return commit(); }), Is.False);
            Assert.That(people.Bodies.TryReadIllness(patient.Id, 0, out illness) && !illness.Active, Is.True);
            Assert.That(illness.Progress, Is.EqualTo(3));
            Assert.That(people.TryReadTissue(patient.Id, "organ", out _), Is.True);
        }

        [Test]
        public static void SameInstantNewIncubationSurvivesTheFinalTissueCommit()
        {
            var people = Population(new List<string>());
            var patient = Spawn(people, "patient");
            Assert.That(people.TryPrepareTissueRemoval(patient.Id, "organ", out var prepared), Is.True);
            long revision = people.Bodies.AttachmentRevision(patient.Id);
            Assert.That(people.TryExposeToPathogen(patient.Id, "latent-fever", 1), Is.True);
            Assert.That(people.Bodies.AttachmentRevision(patient.Id), Is.EqualTo(revision));
            Assert.That(prepared.TryCommit(commit => commit()), Is.True);
            Assert.That(people.Bodies.TryReadIllness(patient.Id, 0, out var illness) && !illness.Active, Is.True);
            Assert.That(illness.Id, Is.EqualTo("latent-fever"));
            people.AdvancePhysiology(1);
            Assert.That(people.Bodies.TryReadIllness(patient.Id, 0, out illness) && !illness.Active, Is.True);
            Assert.That(illness.Progress, Is.EqualTo(1));
        }

        [Test]
        public static void ScarredGraftRecoveryAtItsOwnMaximumRestoresAndCanBeExtractedAgain()
        {
            foreach (bool naturalRecovery in new[] { true, false })
            {
                var people = Population(new List<string>());
                var recipient = Spawn(people, "recipient");
                var scarred = new TissueMaterial("scarred-organ", "biological-organ", "scarred-donor", "human-biology", .6, .2);
                Implant(people, recipient.Id, scarred);
                Assert.That(people.TryCloseWound(recipient.Id, "organ", 2), Is.True);
                if (naturalRecovery) people.AdvancePhysiology(3);
                else Assert.That(people.Bodies.TryTreat(recipient.Id, "organ", 2), Is.True);
                Assert.That(people.Bodies.TryReadPart(recipient.Id, "organ", out var healed), Is.True);
                Assert.That(healed.Health, Is.EqualTo(8).Within(1e-10));
                Assert.That(healed.Closed, Is.False);
                var restored = Population(new List<string>());
                Assert.That(restored.TryRestore(recipient.Id, default, recipient.CaptureBody(), true, out _), Is.True);
                Assert.That(restored.TryReadTissue(recipient.Id, "organ", out var snapshot), Is.True);
                Assert.That(snapshot.Health, Is.EqualTo(.8).Within(1e-10));
                Assert.That(snapshot.PermanentLoss, Is.EqualTo(.2).Within(1e-10));
                TissueMaterial material = Extract(restored, recipient.Id);
                Assert.That(material.Identity, Is.EqualTo(scarred.Identity));
                Assert.That(material.Donor, Is.EqualTo(scarred.Donor));
                Assert.That(material.Health, Is.EqualTo(.8).Within(1e-10));
                Assert.That(material.PermanentLoss, Is.EqualTo(.2).Within(1e-10));
            }
        }

        [Test]
        public static void CommittedTissueChangeReportsObserverFailuresAndFinishesTheRemainingNotifications()
        {
            var records = new List<string>();
            var errors = new List<Exception>();
            Action<string, string> healthObservers = (id, text) => throw new InvalidOperationException("health observer failed");
            healthObservers += (id, text) => records.Add(text);
            var people = Population(records, healthObservers);
            people.BindMovementErrorReporter(error => errors.Add(error));
            int collapseNotifications = 0;
            people.Collapsed += id => throw new InvalidOperationException("collapse observer failed");
            people.Collapsed += id => collapseNotifications++;
            var donor = Spawn(people, "donor");
            Assert.That(people.TryPrepareTissueRemoval(donor.Id, "organ", out var change), Is.True);
            Assert.That(change.TryCommit(commit => commit()), Is.True);
            Assert.That(people.Bodies.TryReadPart(donor.Id, "organ", out var part) && part.Missing, Is.True);
            Assert.That(donor.Walking, Is.Zero);
            Assert.That(collapseNotifications, Is.EqualTo(1));
            Assert.That(records, Is.EqualTo(new[] { "기관 장기 적출" }));
            Assert.That(errors.Select(error => error.Message), Is.EquivalentTo(new[] { "collapse observer failed", "health observer failed" }));
            Assert.That(change.TryCommit(commit => commit()), Is.False);
            Assert.That(errors.Count, Is.EqualTo(2));
        }

        private static ActorPopulation Population(List<string> records, Action<string, string> healthObserver = null)
        {
            var graft = new BodyGraftRule(new[] { "human-biology", "compatible-donor-biology" }, .2, .2, .25, .1);
            var organ = new BodyImplantRule("biological-organ", "생체 기관", new[] { "organ" }, true, "walk", 1, graft);
            var machine = new BodyImplantRule("mechanical-organ", "기계 기관", new[] { "organ" }, true, "walk", .8);
            var suppressor = new BodySubstanceRule("suppressor", "면역 억제 물질", .001, 1, 10, 0, 0, 0, 0, null, null, null, immuneResponseFactor: 0);
            var health = new BodyHealthProfile(new[] { suppressor },
                new[] { new BodyMedicationRule("suppressor-injection", "면역 억제 주사", "suppressor-ampoule", false, new[] { new BodySubstanceDose("suppressor", 1) }) },
                new[] { new BodyPathogenRule("latent-fever", 1, 0, 1, 1, 0, 0) });
            BodyPlan Plan(string id, string biology, bool native) => new BodyPlan(id,
                new[] { "organ", "core" }, new[] { "기관", "중추" }, new[] { -1, -1 }, new[] { 10d, 10d },
                new[] { "walk", "alert" }, new[] { 1d, 1d }, new[] { new[] { 1d, 0d }, new[] { 0d, 1d } },
                physiology: new BodyPhysiologyRule(new[] { "alert" }, 0, 0, .1, .2, .3, .4, .1, .2),
                illnesses: new[] { WoundIllnessRule.FromContact("latent-fever", "잠복열", "walk", 5, 10, .9) },
                mending: new BodyWoundMendingRule(1, "wound-recovery"),
                implants: new[] { organ, machine }, healthProfile: health, biology: biology,
                nativeTissues: native ? new[] { new NativeTissueBinding("organ", "biological-organ") } : null);
            var people = new ActorPopulation();
            people.BindHealthProgress((id, formula) => 1, healthObserver ?? ((id, text) => records.Add(text)), gas => false, (gas, cell) => 0);
            people.ConfigureBodies(new[] { Plan("human", "human-biology", true), Plan("compatible-donor", "compatible-donor-biology", true),
                Plan("incompatible", "incompatible-biology", false) }, "human", "walk");
            return people;
        }

        private static WorldActor Spawn(ActorPopulation people, string id, string plan = null)
        {
            Assert.That(people.TrySpawn(id, default, plan, out var actor), Is.True);
            return actor;
        }

        private static TissueMaterial Extract(ActorPopulation people, string actor)
        {
            Assert.That(people.CanExtractTissue(actor, "organ"), Is.True);
            Assert.That(people.TryPrepareTissueRemoval(actor, "organ", out var change), Is.True);
            TissueMaterial material = change.Material;
            Assert.That(change.TryCommit(commit => commit()), Is.True);
            return material;
        }

        private static void Implant(ActorPopulation people, string actor, TissueMaterial material)
        {
            Assert.That(people.Bodies.TrySever(actor, "organ"), Is.True);
            Assert.That(people.CanImplantTissue(actor, "organ", material), Is.True);
            Assert.That(people.TryPrepareTissueImplant(actor, "organ", material, out var change), Is.True);
            Assert.That(change.TryCommit(commit => commit()), Is.True);
        }

        private static List<BodyGraftSnapshot> Grafts(ActorPopulation people, string actor)
        {
            var rows = new List<BodyGraftSnapshot>();
            people.Bodies.CollectGrafts(actor, rows);
            return rows;
        }
    }
}
