using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Relationships;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FamilyPlanningTests
    {
        private const string A = ResidentPartnershipTests.First, B = ResidentPartnershipTests.Second, Bed = "family-bed";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [Test]
        public static void SexSpecificReproductiveOrgansGateConceptionAcrossReload()
        {
            var source = BedtimeSpouses();
            var pair = ResidentNeedTests.Save(source);
            ResidentPartnershipTests.SetPairSex(pair, CharacterSex.Female, CharacterSex.Male);
            var home = Restore(source, pair);
            bool Has(string id, string slot) => home.Bodies.TryReadPart(id, slot, out _);
            Assert.That(Has(A, "uterus") && Has(B, "testis"), Is.True);
            Assert.That(Has(A, "testis") || Has(B, "uterus"), Is.False);
            foreach (string obsolete in new[] { "ovary:left", "ovary:right", "prostate", "testis:left", "testis:right" })
                Assert.That(Has(A, obsolete) || Has(B, obsolete), Is.False, obsolete);

            Until(home, () => SleepingForASecond(home, A) && SleepingForASecond(home, B), "couple asleep");
            var asleep = ResidentNeedTests.Save(home);
            GridWorld Attempt(uint roll, double uterus, double testis, bool expected)
            {
                asleep.residents.familyRandom = roll;
                var world = Restore(home, asleep);
                if (uterus > 0) Injure(world, A, "uterus", uterus);
                if (testis > 0) Injure(world, B, "testis", testis);
                Assert.That(world.Bodies.CanConceiveTogether(A, B), Is.EqualTo(uterus < 1 && testis < 1));
                world = Restore(world, ResidentNeedTests.Save(world));
                Until(world, () => !UsingBed(world, A) && !UsingBed(world, B), "sleep completes");
                Assert.That(world.Bodies.TryReadPregnancy(A, out _), Is.EqualTo(expected), $"roll={roll} uterus={uterus} testis={testis}");
                return world;
            }

            // Use identical draws on opposite sides of the 30%, 15% and 7.5% thresholds.
            Attempt(3868, 0, 0, true);
            Attempt(3868, .5, 0, false);
            Attempt(3868, 0, .5, false);
            Attempt(1950, .5, 0, true);
            Attempt(1950, .5, .5, false);
            Attempt(1, 1, 0, false);
            Attempt(1, 0, 1, false);
            var expecting = Attempt(1, 0, 0, true);
            var initial = ResidentNeedTests.Save(expecting);
            CheckPartnerGrief(expecting);

            Assert.That(expecting.Bodies.TrySever(B, "testis"), Is.True);
            expecting.Tick(1, Air);
            Assert.That(expecting.Bodies.TryReadPregnancy(A, out var normal), Is.True);
            Assert.That(normal.FetalHealth, Is.EqualTo(1));
            Injure(expecting, A, "uterus", .5);
            expecting.Tick(2, Air);
            Assert.That(expecting.Bodies.TryReadPregnancy(A, out var hurt), Is.True);
            Assert.That(hurt.FetalHealth, Is.LessThan(normal.FetalHealth));
            expecting = Restore(expecting, ResidentNeedTests.Save(expecting));
            Assert.That(expecting.Bodies.TryReadPregnancy(A, out var resumed), Is.True);
            Assert.That(resumed.FetalHealth, Is.EqualTo(hurt.FetalHealth).Within(1e-8));
            Assert.That(expecting.Bodies.TryTreat(A, "uterus", 20), Is.True);
            expecting.Tick(2, Air);
            Assert.That(expecting.Bodies.TryReadPregnancy(A, out var healed), Is.True);
            Assert.That(healed.FetalHealth, Is.EqualTo(resumed.FetalHealth).Within(1e-8));

            Assert.That(expecting.Residents.TryReadMoodEffectContribution(A, out double moodBefore), Is.True);
            Injure(expecting, A, "uterus", 1);
            Assert.That(expecting.Residents.TryReadMoodEffectContribution(A, out double moodAfter), Is.True);
            Assert.That(moodAfter - moodBefore, Is.EqualTo(-.12).Within(1e-6));
            AssertLoss(expecting);
            Assert.That(expecting.Bodies.TrySever(A, "uterus"), Is.True);
            AssertLoss(expecting);
            var after = Restore(expecting, ResidentNeedTests.Save(expecting));
            after.Tick(1, Air);
            AssertLoss(after);
            var wound = ResidentNeedTests.Save(after);
            var grief = Grief(wound, A).Single();
            Assert.That(grief.remaining, Is.EqualTo(599).Within(.01));
            var spouseGrief = Grief(wound, B).Single();
            Assert.That(spouseGrief.remaining, Is.EqualTo(grief.remaining).Within(.01));
            grief.remaining = spouseGrief.remaining = .25;
            var expired = Restore(after, wound);
            expired.Tick(.5, Air);
            var recovered = ResidentNeedTests.Save(expired);
            Assert.That(Grief(recovered, A), Is.Empty);
            Assert.That(Grief(recovered, B), Is.Empty);

            var severed = Restore(home, initial);
            Assert.That(severed.Bodies.TrySever(A, "uterus"), Is.True);
            AssertLoss(severed);

            var nearLoss = ResidentNeedTests.Save(Restore(home, initial));
            nearLoss.construction.workers.Single(row => row.id == A).body.pregnancy.fetalHealth = .0001;
            var declining = Restore(home, nearLoss);
            Injure(declining, A, "uterus", .5);
            declining.Tick(1, Air);
            AssertLoss(declining);

            // Earlier v125 files may still have lateral injuries or an impossible pregnancy.
            var past = ResidentNeedTests.Save(Restore(home, initial));
            var carrier = past.construction.workers.Single(row => row.id == A).body;
            carrier.parts = new[] { new SavedBodyPart { slot = "uterus", missing = true }, new SavedBodyPart { slot = "ovary:left", health = 2 } };
            var partner = past.construction.workers.Single(row => row.id == B).body;
            partner.parts = new[] { new SavedBodyPart { slot = "testis:left", missing = true }, new SavedBodyPart { slot = "prostate", health = 7 } };
            var former = Restore(home, past);
            Assert.That(former.Bodies.TryReadPart(B, "testis", out var merged), Is.True);
            Assert.That(merged.Health, Is.EqualTo(merged.MaxHealth * .5));
            Assert.That(merged.Missing, Is.False);
            Assert.That(partner.parts[0].slot, Is.EqualTo("testis:left"));
            former.Tick(.1, Air);
            AssertLoss(former);
            var secondLoad = Restore(former, ResidentNeedTests.Save(former));
            AssertLoss(secondLoad);
            Assert.That(secondLoad.Bodies.TryReadPart(B, "testis", out merged), Is.True);
            Assert.That(merged.Health, Is.EqualTo(5));

            partner.parts[1] = new SavedBodyPart { slot = "testis:right", missing = true };
            Assert.That(Restore(home, past).Bodies.TryReadPart(B, "testis", out merged), Is.True);
            Assert.That(merged.Missing, Is.True);
            partner.parts[1] = new SavedBodyPart { slot = "testis:left", health = 7 };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(past, home, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
        }

        private static void Injure(GridWorld world, string actor, string slot, double fraction)
        {
            Assert.That(world.Bodies.TryReadPart(actor, slot, out var part), Is.True, slot);
            Assert.That(world.Bodies.TryInjure(actor, slot, part.MaxHealth * fraction), Is.True, slot);
        }

        private static IEnumerable<SavedMoodImpression> Grief(GridWorldSaveData save, string id) =>
            (save.residents.actors.Single(row => row.id == id).impressions ?? Array.Empty<SavedMoodImpression>())
                .Where(entry => entry.effect is "pregnancy-loss" or "partner-pregnancy-loss");

        private static void CheckPartnerGrief(GridWorld expecting)
        {
            foreach (var (stage, affinity, points) in new[]
            {
                (PartnershipStage.Married, 0, 4), (PartnershipStage.Married, 6, 7),
                (PartnershipStage.Married, 12, 10), (PartnershipStage.Married, 100, 10),
                (PartnershipStage.Dating, 0, 2), (PartnershipStage.Dating, 6, 4),
                (PartnershipStage.Dating, 12, 6), (PartnershipStage.None, 12, 0)
            })
            {
                var state = ResidentNeedTests.Save(expecting);
                var bond = state.residents.relationships.Single(row => row.first == A && row.second == B);
                bond.stage = stage;
                bond.directional = true;
                bond.affinity = 3;
                bond.reverseAffinity = affinity;
                if (stage != PartnershipStage.Married) state.residents.households = Array.Empty<SavedHousehold>();
                var world = Restore(expecting, state);
                Assert.That(world.Residents.TryReadMoodEffectContribution(B, out var before), Is.True);
                Injure(world, A, "uterus", 1);
                Assert.That(world.Residents.TryReadMoodEffectContribution(B, out var after), Is.True);
                Assert.That(after - before, Is.EqualTo(-points / 100d).Within(1e-6), $"{stage} {affinity}");
                var saved = ResidentNeedTests.Save(world);
                Assert.That(Grief(saved, A).Single().amount, Is.EqualTo(-.12).Within(1e-6));
                if (points == 0) { Assert.That(Grief(saved, B), Is.Empty); continue; }

                string label = stage == PartnershipStage.Married ? "배우자의 유산" : "연인의 유산";
                Assert.That(world.Residents.GetRecentActivity(B).Where(row => row.Description.EndsWith(label, StringComparison.Ordinal))
                    .Sum(row => row.Count), Is.EqualTo(1));
                // A changed affinity on reload must not rescale or duplicate this loss.
                saved.residents.relationships.Single(row => row.first == A && row.second == B).reverseAffinity = 1;
                var resumed = Restore(world, saved);
                var rows = new List<MoodContribution>();
                Assert.That(resumed.Residents.TryReadMoodBreakdown(B, rows, out _), Is.True);
                Assert.That(rows.Single(row => row.Label == label).Amount, Is.EqualTo(-points / 100d).Within(1e-6));
            }

            const string spouse = "resident-c";
            var extra = Restore(expecting, ResidentNeedTests.Save(expecting));
            Assert.That(extra.Construction.Workforce.TryAdd(spouse, new CellCoord(5, 0), 4), Is.True);
            Assert.That(extra.Residents.TryEnroll(spouse), Is.True);
            var changed = ResidentNeedTests.Save(extra);
            var previous = changed.residents.relationships.Single(row => row.first == A && row.second == B);
            previous.stage = PartnershipStage.None;
            previous.sharedNights = 1;
            previous.affair = true;
            changed.residents.relationships = changed.residents.relationships.Append(new SavedResidentAffinity
                { first = A, second = spouse, stage = PartnershipStage.Married, affinity = 12 }).ToArray();
            changed.residents.households.Single().members = new[] { A, spouse };
            var differentPartner = Restore(extra, changed);
            Injure(differentPartner, A, "uterus", 1);
            var result = ResidentNeedTests.Save(differentPartner);
            Assert.That(Grief(result, B), Is.Empty);
            Assert.That(Grief(result, spouse).Single().amount, Is.EqualTo(-.1).Within(1e-6));
        }

        private static void AssertLoss(GridWorld world)
        {
            Assert.That(world.Bodies.TryReadPregnancy(A, out _), Is.False);
            int losses = world.Residents.GetRecentActivity(A).Where(row => row.KindId == "journal:health" &&
                row.Description.EndsWith("임신 중단 · 유산", StringComparison.Ordinal)).Sum(row => row.Count);
            Assert.That(losses, Is.EqualTo(1));
            var saved = ResidentNeedTests.Save(world);
            Assert.That(Grief(saved, A).Single().amount, Is.EqualTo(-.12).Within(1e-6));
            var spouse = Grief(saved, B).Single();
            Assert.That(spouse.label, Is.EqualTo("배우자의 유산"));
            Assert.That(spouse.source, Is.EqualTo(Grief(saved, A).Single().source));
        }

        [Test]
        public static void PregnancyNewsTravelsThroughPlayAndOnlyTheCarrierCanConfirmParentage()
        {
            const string spouse = "resident-c";
            var source = ResidentPartnershipTests.CreatePairWorld(3);
            Assert.That(source.Construction.Workforce.TryAdd(spouse, new CellCoord(5, 0), 4), Is.True);
            Assert.That(source.Residents.TryEnroll(spouse), Is.True);
            var saved = ResidentNeedTests.Save(source);
            ResidentPartnershipTests.SetSex(saved, spouse, CharacterSex.Male);
            var body = saved.construction.workers.Single(w => w.id == A).body;
            body.hasPregnancy = true;
            body.pregnancy = new SavedGestation
                { id = "pregnancy:1", partner = B, progress = .1, fetalHealth = 1 };
            saved.residents.relationships = new[]
            {
                new SavedResidentAffinity { first = A, second = B, affinity = 7, affair = true, sharedNights = 1, personalContact = true, contactHistoryRecorded = true },
                new SavedResidentAffinity { first = A, second = spouse, affinity = 12, stage = PartnershipStage.Married }
            };
            saved.residents.households = new[] { new SavedHousehold { id = "household:1", members = new[] { A, spouse } } };
            saved.residents.familyNews = null;
            var bWorker = saved.construction.workers.Single(w => w.id == B);
            var spouseWorker = saved.construction.workers.Single(w => w.id == spouse);
            bWorker.cell = new SavedCell(new CellCoord(17, 0));
            var world = Restore(source, saved);
            PregnancyKnowledgeSnapshot Read(string id)
            {
                Assert.That(world.Residents.TryReadPregnancyKnowledge(A, id, out var view), Is.True);
                return view;
            }
            PregnancyBelief Belief(string id)
            {
                Assert.That(world.Residents.TryReadPregnancyKnowledge(A, id, out var view), Is.True, id);
                Assert.That(view.ReportedParent, Is.EqualTo(view.Belief switch
                {
                    PregnancyBelief.AssumesParent => spouse,
                    PregnancyBelief.ParentageRumor or PregnancyBelief.ParentageKnown => B,
                    _ => null
                }));
                return view.Belief;
            }
            void Pause(string id, bool paused) =>
                Assert.That(world.Construction.Workforce.SetPaused(id, paused), Is.True, id);
            void Hear(string listener, PregnancyBelief next) =>
                Until(world, () => Belief(listener) == next, $"{listener} -> {next}");

            void CheckLoss(string fatherEffect, bool confirmed)
            {
                var snapshot = ResidentNeedTests.Save(world);
                var parents = snapshot.residents.relationships.Single(row => row.first == A && row.second == B);
                parents.directional = true;
                parents.affinity = 12;
                parents.reverseAffinity = 0;
                var branch = Restore(world, snapshot);
                Assert.That(branch.Residents.TryReadPregnancyKnowledge(A, B, out var before), Is.True);
                Assert.That(before.Belief, Is.EqualTo(Belief(B)));
                Injure(branch, A, "uterus", 1);
                Assert.That(branch.Residents.TryReadPregnancyKnowledge(A, B, out _), Is.False);
                var resumed = Restore(branch, ResidentNeedTests.Save(branch));
                var result = ResidentNeedTests.Save(resumed);
                Assert.That(result.residents.familyNews, Is.Null.Or.Empty);
                foreach (string who in new[] { A, spouse, B })
                    Assert.That(resumed.Residents.GetRumors(who).Any(claim => claim.TopicId is
                        "rumor:pregnancy-news" or "rumor:parentage-news"), Is.False);
                var partner = result.residents.actors.Single(actor => actor.id == spouse).impressions;
                Assert.That(partner.Count(e => e.effect == "partner-betrayal"), Is.EqualTo(confirmed ? 1 : 0));
                Assert.That(Grief(result, spouse).Single().amount, Is.EqualTo(confirmed ? -.05 : -.1).Within(1e-6));
                var effects = result.residents.actors.Single(actor => actor.id == B).impressions
                    .Where(e => e.effect is "father-pregnancy-loss" or "possible-father-loss").ToArray();
                if (fatherEffect == null) Assert.That(effects, Is.Empty);
                else
                {
                    Assert.That(effects.Single().effect, Is.EqualTo(fatherEffect));
                    Assert.That(effects.Single().amount, Is.EqualTo(fatherEffect == "father-pregnancy-loss" ? -.04 : -.02).Within(1e-6));
                }
            }

            Assert.That(Belief(A), Is.EqualTo(PregnancyBelief.ParentageKnown));
            Assert.That(Belief(B), Is.EqualTo(PregnancyBelief.Unknown));
            Assert.That(Belief(spouse), Is.EqualTo(PregnancyBelief.Unknown));
            Assert.That(world.Residents.TryReadPregnancyKnowledge(A, "absent", out _), Is.False);
            Pause(B, true);
            Until(world, () => world.Residents.TryGetConversation(A, out var partner, out _) && partner == spouse,
                "A and spouse begin talking after play");
            Assert.That(Belief(spouse), Is.EqualTo(PregnancyBelief.Unknown));
            Hear(spouse, PregnancyBelief.AssumesParent);
            Assert.That(Belief(B), Is.EqualTo(PregnancyBelief.Unknown));
            CheckLoss(null, false);
            // A second conversation without any evidence does not reveal a name.
            for (int i = 0; i < 400; i++) world.Tick(.1, Air);
            Assert.That(Belief(spouse), Is.EqualTo(PregnancyBelief.AssumesParent));
            Assert.That(world.Residents.GetRumors(A).Any(r => r.TopicId == "rumor:parentage-news"), Is.False);

            // A direct witness first suspects, then asks. Only a separate completed reply can confirm it.
            saved.residents.familyEncounters = new[]
            {
                new SavedFamilyEncounter { observer = spouse, first = A, second = B, time = 0 }
            };
            world = Restore(source, saved);
            Pause(B, true);
            Hear(spouse, PregnancyBelief.ParentageRumor);
            Assert.That(Read(spouse).FirstWitness, Is.EqualTo(spouse));
            Assert.That(Read(spouse).LastSpeaker, Is.Null.Or.Empty);
            Assert.That(Read(spouse).Asked, Is.False);
            CheckLoss(null, false);
            Until(world, () => world.Residents.TryGetConversation(A, out _, out string topic) &&
                topic == "친부에 대해 물어보는 중", "question begins");
            var interrupted = Restore(world, ResidentNeedTests.Save(world));
            Assert.That(interrupted.Residents.TryReadPregnancyKnowledge(A, spouse, out var unfinished), Is.True);
            Assert.That(unfinished.Asked, Is.False);
            Assert.That(unfinished.AffairAdmitted, Is.False);
            Until(world, () => Read(spouse).Asked, "question from witness");
            Assert.That(Read(spouse).AffairAdmitted, Is.False);
            Until(world, () => Read(spouse).AffairAdmitted, "admission");
            Assert.That(Belief(spouse), Is.EqualTo(PregnancyBelief.ParentageRumor));
            Hear(spouse, PregnancyBelief.ParentageKnown);
            CheckLoss(null, true);
            Assert.That(Belief(B), Is.EqualTo(PregnancyBelief.Unknown));

            // A third person in sight prevents a private answer, even with the same motive.
            bWorker.cell = new SavedCell(new CellCoord(3, 0));
            world = Restore(source, saved);
            ResidentAffairTests.Partition(world, 7);
            Pause(B, true);
            Hear(spouse, PregnancyBelief.ParentageRumor);
            for (int i = 0; i < 400; i++)
            {
                world.Tick(.1, Air);
                if (!world.Residents.TryGetConversation(A, out _, out var topic)) continue;
                Assert.That(world.TryReadActorCell(A, out var scene), Is.True);
                Assert.That(world.TryReadActorCell(B, out var bystander), Is.True);
                Assert.That(world.Grid.HasLineOfSight(bystander, scene), Is.True);
                Assert.That(world.Rooms.AreInSameRoom(bystander, scene), Is.True);
                Assert.That(Read(spouse).Asked, Is.False, $"{scene}, {bystander}, {topic}");
            }
            Assert.That(Read(spouse).Asked, Is.False, "A bystander remains within three cells of every possible meeting");
            Assert.That(Belief(spouse), Is.EqualTo(PregnancyBelief.ParentageRumor));

            // A participant warns the spouse privately. The spouse receives a report, not a witnessed fact.
            var warning = ResidentNeedTests.Save(Restore(source, saved));
            warning.construction.workers.Single(w => w.id == A).cell = new SavedCell(new CellCoord(17, 0));
            warning.residents.relationships = warning.residents.relationships.Append(
                new SavedResidentAffinity { first = B, second = spouse, affinity = 5 }).ToArray();
            warning.residents.familyEncounters = null;
            warning.residents.familyNews.Single().listeners = new[]
            {
                new SavedFamilyObserver { observer = spouse, belief = PregnancyBelief.PregnancyKnown },
                new SavedFamilyObserver { observer = B, belief = PregnancyBelief.ParentageRumor,
                    claims = new[] { new SavedFamilyClaim { candidate = B, origin = B } } }
            };
            world = Restore(source, warning);
            Pause(A, true);
            Assert.That(world.Residents.TryGainTrait(B, "trait:modular:warm"), Is.True);
            Assert.That(world.Residents.ReadPersonalityAxis(B, "axis:warm"), Is.GreaterThan(.25));
            for (int i = 0; i < 400; i++) world.Tick(.1, Air);
            Assert.That(Belief(spouse), Is.EqualTo(PregnancyBelief.AssumesParent), "Equal motives keep the witness silent");
            // Compare the same free-time window, including the same initial need for play.
            world = Restore(source, warning);
            Pause(A, true);
            Assert.That(world.Residents.ReadPersonalityAxis(B, "axis:warm"), Is.Zero);
            Hear(spouse, PregnancyBelief.ParentageRumor);
            Assert.That(Read(spouse).FirstWitness, Is.EqualTo(B));
            Assert.That(Read(spouse).LastSpeaker, Is.EqualTo(B));
            Assert.That(Read(spouse).WitnessedAffair, Is.False);
            world = Restore(world, ResidentNeedTests.Save(world));
            Assert.That(Read(spouse).CandidateCount, Is.EqualTo(1));
            Assert.That(world.Residents.GetRumors(spouse).Single(r => r.TopicId == "rumor:parentage-news").OriginResidentId, Is.EqualTo(B));
            CheckLoss("possible-father-loss", false);

            // An affair partner can suspect himself even when the spouse is the actual father.
            spouseWorker.cell = new SavedCell(new CellCoord(17, 0));
            saved.residents.familyEncounters[0].observer = B;
            body.pregnancy.partner = spouse;
            world = Restore(source, saved);
            Pause(spouse, true);
            Hear(B, PregnancyBelief.ParentageRumor);
            Assert.That(Read(B).IsSelfClaim, Is.True);
            CheckLoss("possible-father-loss", false);

            // The same meeting cannot make someone of the carrying sex a suspected father.
            ResidentPartnershipTests.SetSex(saved, B, CharacterSex.Female);
            world = Restore(source, saved);
            Assert.That(world.Bodies.IsCompatibleOtherParent(A, B), Is.False);
            Assert.That(world.Bodies.IsCompatibleOtherParent(A, spouse), Is.True);
            Pause(spouse, true);
            Hear(B, PregnancyBelief.PregnancyKnown);
            Assert.That(Read(B).CandidateCount, Is.Zero);
            CheckLoss(null, false);
            ResidentPartnershipTests.SetSex(saved, B, CharacterSex.Male);

            // A meeting from a different stage cannot identify a parent. A private request for care can.
            body.pregnancy.partner = B;
            body.pregnancy.progress = .45;
            world = Restore(source, saved);
            Pause(spouse, true);
            Hear(B, PregnancyBelief.PregnancyKnown);
            Assert.That(Read(B).CandidateCount, Is.Zero);
            Hear(B, PregnancyBelief.ParentageKnown);
            Assert.That(Read(B).LastSpeaker, Is.EqualTo(A));
            CheckLoss("father-pregnancy-loss", false);

            // Legacy saves contained an automatically seeded parentage topic. Keep the knowledge,
            // discard the old broadcast and never turn a relayed report into a confession.
            var old = ResidentNeedTests.Save(world);
            var oldNews = old.residents.familyNews.Single();
            oldNews.knowledgeVersion = 0;
            oldNews.parentageFact = ++old.residents.lastEventId;
            oldNews.listeners = new[] { new SavedFamilyObserver { observer = B, belief = PregnancyBelief.ParentageRumor } };
            var migrated = Restore(source, old);
            migrated = Restore(migrated, ResidentNeedTests.Save(migrated));
            Assert.That(migrated.Residents.TryReadPregnancyKnowledge(A, B, out var prior), Is.True);
            Assert.That(prior.Belief, Is.EqualTo(PregnancyBelief.ParentageRumor));
            Assert.That(prior.ReportedParent, Is.EqualTo(B));
            Assert.That(prior.FirstWitness, Is.Null.Or.Empty);
            Assert.That(migrated.Residents.GetRumors(A).Any(r => r.TopicId == "rumor:parentage-news"), Is.False);

            var corrupt = ResidentNeedTests.Save(world);
            corrupt.residents.familyNews.Single().pregnancy = "wrong-pregnancy";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(corrupt, world, out _, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(Belief(B), Is.EqualTo(PregnancyBelief.ParentageKnown));
        }

        [Test]
        public static void Verify()
        {
            foreach (var frame in Frames())
                if (frame.moment == "wake" || frame.moment == "arrived")
                    Debug.Log($"FAMILY_PLAN scenario={frame.scenario} {frame.moment} subject={frame.subject} time={frame.elapsed:F1}");
        }

        public static IEnumerable<(GridWorld world, int scenario, string moment, string subject, double elapsed)> Frames()
        {
            VisitorKeepsSexThroughAbsenceAndRecruitment();
            var home = BedtimeSpouses();
            var bedtime = ResidentNeedTests.Save(home);
            ResidentPartnershipTests.SetPairSex(bedtime, CharacterSex.Female, CharacterSex.Male);
            bedtime.residents.familyRandom = 1;
            GridWorld expecting = null;
            string carrier = null;
            for (int scenario = 1; scenario <= 3; scenario++)
            {
                var world = Restore(home, bedtime);
                AssertSex(world, A, CharacterSex.Female);
                AssertSex(world, B, CharacterSex.Male);
                if (scenario == 1) world = ReproductiveMedicineTests.ProtectedBedtime(world, A);
                else if (scenario == 2)
                {
                    var older = ResidentNeedTests.Save(world);
                    older.construction.workers.Single(row => row.id == A).body.ageYears = 65;
                    world = Restore(world, older);
                }
                Assert.That(world.Bodies.IsContracepted(A), Is.EqualTo(scenario == 1));
                Assert.That(world.Bodies.IsContracepted(B), Is.False);
                Assert.That(world.Bodies.CanConceiveTogether(A, B), Is.EqualTo(scenario == 3));
                int tick = Until(world, () => SleepingForASecond(world, A) && SleepingForASecond(world, B), "both residents use their double bed");
                Assert.That(world.Facilities.TryGetSnapshot(Bed, out var bed), Is.True);
                Assert.That(bed.OccupiedSeats, Is.EqualTo(2));
                Assert.That(new[] { bed.SeatHolder(0), bed.SeatHolder(1) }, Is.EquivalentTo(new[] { A, B }));
                Assert.That(world.Bodies.TryReadPregnancy(A, out _) || world.Bodies.TryReadPregnancy(B, out _), Is.False);
                yield return (world, scenario, "sleep", A, tick * .1);
                if (scenario == 3)
                {
                    var asleep = ResidentNeedTests.Save(world);
                    CheckSleepingCouple(world, CharacterSex.Male, CharacterSex.Female);
                    CheckSleepingCouple(world, CharacterSex.Female, CharacterSex.Female);
                    CheckSleepingCouple(world, CharacterSex.Male, CharacterSex.Male);
                    var resumed = Restore(world, asleep);
                    Assert.That(resumed.Bodies.IsContracepted(B), Is.False);
                    asleep.residents.familyRandom = 65535;
                    var missed = Restore(world, asleep);
                    Until(missed, () => !UsingBed(missed, A) && !UsingBed(missed, B), "a second eligible couple completes the same sleep");
                    Assert.That(missed.Bodies.TryReadPregnancy(A, out _), Is.False, "An eligible couple can also miss its roll.");
                    Assert.That(StageEvents(missed, A, "초기"), Is.Zero);
                    world = resumed;
                }
                tick += Until(world, () => !UsingBed(world, A) && !UsingBed(world, B), "both residents finish sleeping");
                foreach (string id in new[] { A, B })
                    Assert.That(world.Residents.GetRecentActivity(id).Count(row => row.KindId == "journal:facility-use" &&
                        row.Description.Contains(Bed)), Is.EqualTo(1));
                bool pregnantA = world.Bodies.TryReadPregnancy(A, out _);
                bool pregnantB = world.Bodies.TryReadPregnancy(B, out _);
                Assert.That((pregnantA ? 1 : 0) + (pregnantB ? 1 : 0), Is.EqualTo(scenario == 3 ? 1 : 0));
                Assert.That(StageEvents(world, A, "초기"), Is.EqualTo(scenario == 3 ? 1 : 0));
                Assert.That(StageEvents(world, B, "초기"), Is.Zero);
                if (scenario == 3)
                {
                    Assert.That(pregnantA, Is.True);
                    carrier = A;
                    expecting = Restore(world, ResidentNeedTests.Save(world));
                    Assert.That(expecting.Bodies.TryReadPregnancy(carrier, out var initial), Is.True);
                    Assert.That(initial.Stage, Is.EqualTo("초기"));
                    Assert.That(StageEvents(expecting, A, "초기"), Is.EqualTo(1));
                }
                yield return (world, scenario, "wake", carrier ?? A, tick * .1);
            }

            var earlyRoute = new List<CellCoord>();
            double earlyFourSeconds = 0;
            int earlyArrival = 0;
            for (int scenario = 4; scenario <= 5; scenario++)
            {
                if (scenario == 5) AdvanceToLateStage(expecting, carrier);
                var route = new List<CellCoord>();
                var world = AtRouteStart(expecting, carrier);
                Assert.That(world.Bodies.TryReadPregnancy(carrier, out var stage), Is.True);
                Assert.That(stage.Stage, Is.EqualTo(scenario == 4 ? "초기" : "후기"));
                Assert.That(world.Construction.Workforce.TryReadWorker(carrier, out var walker), Is.True);
                route.Add(walker.Cell);
                yield return (world, scenario, "start", carrier, 0);
                int tick = 0;
                while (++tick <= 600)
                {
                    world.Tick(.1, Air);
                    Assert.That(world.Construction.Workforce.TryReadWorker(carrier, out walker), Is.True);
                    if (walker.Cell != route[route.Count - 1]) route.Add(walker.Cell);
                    if (tick == 40)
                    {
                        double x = walker.Cell.X + ((walker.NextCell?.X ?? walker.Cell.X) - walker.Cell.X) * walker.TravelFraction;
                        if (scenario == 4) earlyFourSeconds = x;
                        else Assert.That(x, Is.LessThan(earlyFourSeconds), "The late-stage resident covers less ground in four seconds.");
                    }
                    if (UsingBed(world, carrier)) break;
                    if (tick % 10 == 0) yield return (world, scenario, "moving", carrier, tick * .1);
                }
                Assert.That(tick, Is.InRange(41, 600));
                Assert.That(route.Count, Is.GreaterThan(4));
                Assert.That(world.Bodies.TryReadPregnancy(carrier, out var endStage), Is.True);
                Assert.That(endStage.Stage, Is.EqualTo(stage.Stage), "One stage for the entire measured walk.");
                if (scenario == 4)
                {
                    earlyArrival = tick;
                    earlyRoute = route;
                }
                else
                {
                    Assert.That(route, Is.EqualTo(earlyRoute));
                    Assert.That(tick, Is.GreaterThan(earlyArrival), "The same resident finishes the same route more slowly in late pregnancy.");
                    CheckSexSaveVersions(world);
                }
                yield return (world, scenario, "arrived", carrier, tick * .1);
            }
        }

        internal static GridWorld BedtimeSpouses()
        {
            var home = HouseholdSleepTests.BedtimeFamily(ResidentNeedTests.World(settings => ResidentNeedTests.HoldNeedsAtFraction(settings), height: 3));
            Assert.That(home.Facilities.TryPlaceForSetup(Bed, "double-bed", new CellCoord(8, 0), 0, out var reason), Is.True, reason);
            foreach (string id in new[] { A, B }) Assert.That(home.Residents.TryAssignSleepingPlace(id, Bed, out reason), Is.True, reason);
            return home;
        }

        private static void AssertSex(GridWorld world, string actor, CharacterSex expected)
        {
            Assert.That(world.Bodies.TryReadSex(actor, out var sex), Is.True, actor);
            Assert.That(sex, Is.EqualTo(expected), actor);
        }

        private static void CheckSleepingCouple(GridWorld source, CharacterSex first, CharacterSex second)
        {
            var saved = ResidentNeedTests.Save(source);
            ResidentPartnershipTests.SetPairSex(saved, first, second);
            var world = Restore(source, saved);
            Assert.That(world.Bodies.IsContracepted(A), Is.False);
            Assert.That(world.Bodies.CanConceiveTogether(A, B), Is.EqualTo(first != second));
            Until(world, () => !UsingBed(world, A) && !UsingBed(world, B), "both partners finish their shared sleep");
            world = Restore(world, ResidentNeedTests.Save(world));
            AssertSex(world, A, first);
            AssertSex(world, B, second);
            foreach (var (id, partner, sex) in new[] { (A, B, first), (B, A, second) })
            {
                Assert.That(world.Residents.TryReadPartnership(id, out string spouse, out var stage), Is.True);
                Assert.That(spouse, Is.EqualTo(partner));
                Assert.That(stage, Is.EqualTo(DungeonStory.World.Relationships.PartnershipStage.Married));
                bool expecting = first != second && sex == CharacterSex.Female;
                Assert.That(world.Bodies.TryReadPregnancy(id, out _), Is.EqualTo(expecting), id);
                Assert.That(StageEvents(world, id, "초기"), Is.EqualTo(expecting ? 1 : 0), id);
                Assert.That(world.Residents.GetRecentActivity(id).Any(row => row.KindId == "journal:shared-rest"), Is.True);
            }
            if (first != second)
            {
                Assert.That(world.Bodies.TryReadPregnancy(B, out var before), Is.True);
                world.Tick(1, Air);
                Assert.That(world.Bodies.TryReadPregnancy(B, out var after), Is.True);
                Assert.That(after.Progress, Is.GreaterThan(before.Progress));
            }
            Debug.Log($"FAMILY_SEX partners={first}/{second} pregnant={(first == second ? "none" : B)}");
        }

        private static void CheckSexSaveVersions(GridWorld world)
        {
            Assert.That(world.Bodies.TryReadPregnancy(A, out var original), Is.True);
            var saved = ResidentNeedTests.Save(world);
            string json = JsonUtility.ToJson(saved);
            var legacy = JsonUtility.FromJson<GridWorldSaveData>(Regex.Replace(json, @"""sex"":\d+,|,""sex"":\d+", ""));
            legacy.version = 46;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var obsolete, out var legacyReason), Is.False);
            Assert.That(obsolete, Is.Null);
            Assert.That(legacyReason, Does.Contain("Unsupported"));

            var restored = Restore(world, JsonUtility.FromJson<GridWorldSaveData>(json));
            AssertSex(restored, A, CharacterSex.Female);
            AssertSex(restored, B, CharacterSex.Male);
            Assert.That(restored.Bodies.TryReadPregnancy(A, out var continued), Is.True);
            Assert.That(continued.Progress, Is.EqualTo(original.Progress).Within(1e-9));
            restored = Restore(restored, ResidentNeedTests.Save(restored));
            restored.Tick(1, Air);
            Assert.That(restored.Bodies.TryReadPregnancy(A, out continued), Is.True);
            Assert.That(continued.Progress, Is.GreaterThan(original.Progress));
            Assert.That(StageEvents(restored, A, "초기"), Is.EqualTo(1));

            foreach (var invalid in new[] { CharacterSex.Unknown, (CharacterSex)99 })
            {
                var broken = ResidentNeedTests.Save(world);
                ResidentPartnershipTests.SetPairSex(broken, invalid, CharacterSex.Male);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(broken, world, out var rejected, out var reason), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(reason, Is.Not.Empty);
                AssertSex(world, A, CharacterSex.Female);
                Assert.That(world.Bodies.TryReadPregnancy(A, out var preserved), Is.True);
                Assert.That(preserved.Progress, Is.EqualTo(original.Progress));
            }
        }

        [Test]
        public static void VisitorKeepsSexThroughAbsenceAndRecruitment()
        {
            const string id = "visiting-trader";
            var people = new ActorPopulation();
            var plan = new BodyPlan("traveller", new[] { "leg" }, new[] { "다리" }, new[] { -1 }, new[] { 10d },
                new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } });
            people.ConfigureBodies(new[] { plan }, "traveller", "walk");
            Assert.That(people.BeginVisit(id, () => new CellCoord(2, 0), false), Is.True);
            Assert.That(people.Bodies.TryReadSex(id, out var generated), Is.True);
            Assert.That(generated, Is.EqualTo(CharacterSex.Female).Or.EqualTo(CharacterSex.Male));
            Assert.That(people.SuspendVisit(id), Is.True);
            SavedBody absent = null;
            people.CaptureAway((actor, body) => { if (actor == id) absent = body; });
            Assert.That(absent, Is.Not.Null);
            Assert.That(absent.sex, Is.EqualTo(generated));
            var restored = new ActorPopulation();
            people.CopyDefinitionsTo(restored);
            Assert.That(restored.RestoreAway(id, absent), Is.True);
            Assert.That(restored.ReturnFromAway(id, () => new CellCoord(3, 0)), Is.True);
            Assert.That(restored.Bodies.TryReadSex(id, out var returned), Is.True);
            Assert.That(returned, Is.EqualTo(generated));
            Assert.That(restored.CompleteRecruitment(id), Is.True);
            Assert.That(restored.Bodies.TryReadSex(id, out var recruited), Is.True);
            Assert.That(recruited, Is.EqualTo(generated));
        }

        private static GridWorld AtRouteStart(GridWorld source, string carrier)
        {
            var save = ResidentNeedTests.Save(source);
            var body = save.construction.workers.Single(row => row.id == carrier);
            body.cell = new SavedCell(new CellCoord(1, 0));
            foreach (var resident in save.residents.actors)
                foreach (var need in resident.needs)
                    need.value = resident.id == carrier && need.id == "need:sleep" ? .25 : 1;
            var world = Restore(source, save);
            Until(world, () => world.Residents.TryRead(carrier, out var state) && state.TargetId == Bed && !state.UsingFacility,
                "pregnant resident reserves the destination before walking");
            Assert.That(world.TryReadActorCell(carrier, out var cell), Is.True);
            Assert.That(cell, Is.EqualTo(new CellCoord(1, 0)));
            return world;
        }

        private static bool UsingBed(GridWorld world, string id) => world.Residents.TryRead(id, out var resident) &&
            resident.ActivityId == "activity:sleep" && resident.TargetId == Bed && resident.UsingFacility;

        private static bool SleepingForASecond(GridWorld world, string id) => UsingBed(world, id) &&
            world.Residents.TryRead(id, out var resident) && resident.FacilityUseSeconds >= 1;

        private static void AdvanceToLateStage(GridWorld world, string carrier)
        {
            Assert.That(world.Bodies.TryReadPregnancy(carrier, out var initial), Is.True);
            for (int i = 0; i < 90; i++)
            {
                Assert.That(world.Bodies.TryReadPregnancy(carrier, out var current), Is.True);
                if (current.Progress >= .7)
                {
                    Assert.That(current.Stage, Is.Not.EqualTo(initial.Stage));
                    Assert.That(StageEvents(world, carrier, "중기"), Is.EqualTo(1));
                    Assert.That(StageEvents(world, carrier, "후기"), Is.EqualTo(1));
                    return;
                }
                world.Tick(10, Air);
            }
            Assert.Fail("The pregnancy did not progress to late gestation.");
        }

        private static int StageEvents(GridWorld world, string id, string stage) => world.Residents.GetRecentActivity(id)
            .Where(row => row.KindId == "journal:health" && row.Description.EndsWith("임신 · " + stage, StringComparison.Ordinal))
            .Sum(row => row.Count);

        private static GridWorld Restore(GridWorld source, GridWorldSaveData save)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, source, out var world, out var error), Is.True, error);
            return world;
        }

        private static int Until(GridWorld world, Func<bool> reached, string reason)
        {
            int tick = 0;
            while (!reached() && tick < 900) { world.Tick(.1, Air); tick++; }
            Assert.That(reached(), Is.True, reason);
            return tick;
        }
    }
}
