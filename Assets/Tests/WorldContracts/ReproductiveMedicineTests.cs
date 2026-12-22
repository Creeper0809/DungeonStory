using System;
using System.Collections.Generic;
using System.Linq;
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
    public static class ReproductiveMedicineTests
    {
        private const string A = ResidentPartnershipTests.First, B = ResidentPartnershipTests.Second;
        private const string Doctor = "family-doctor", Bed = "family-bed", Prevent = "surgery:contraception", Deliver = "surgery:delivery";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [Test]
        public static void Verify()
        {
            foreach (var frame in Frames())
                Debug.Log($"REPRODUCTION scenario={frame.scenario} {frame.moment} subject={frame.subject}");
        }

        public static IEnumerable<(GridWorld world, int scenario, string moment, string subject)> Frames()
        {
            var family = FamilyPlanningTests.BedtimeSpouses();
            var world = PrepareCare(family, A);
            Assert.That(world.Medicine.CanStart(Deliver, Doctor, A, RootPart(world, A), null, out _), Is.False);
            Start(world, Prevent, A);
            yield return (world, 1, "started", A);
            Assert.That(world.Medicine.TryCancel(A), Is.True);
            Assert.That(world.Bodies.IsContracepted(A), Is.False);
            Assert.That(world.Medicine.TryRead(A, out _), Is.False);
            yield return (world, 1, "canceled", A);
            var canceled = Reload(world);
            Start(world, Prevent, A);
            world = ResumeOperation(world, A);
            FinishOperation(world, A);
            Assert.That(world.Bodies.IsContracepted(A), Is.True);
            Assert.That(world.Bodies.IsContracepted(B), Is.False);
            Assert.That(world.Medicine.CanStart(Prevent, Doctor, A, RootPart(world, A), null, out _), Is.False);
            yield return (world, 1, "completed", A);
            world = Bedtime(world, A, B);
            Assert.That(world.Bodies.IsContracepted(A), Is.True);
            StartSleeping(world, A, B, Bed);
            yield return (world, 1, "sleep", A);
            Wake(world, A, B);
            Assert.That(world.Bodies.TryReadPregnancy(A, out _), Is.False);
            yield return (world, 1, "wake", A);

            var protectedPartner = ProtectedBedtime(family, B);
            StartSleeping(protectedPartner, A, B, Bed);
            Wake(protectedPartner, A, B);
            Assert.That(protectedPartner.Bodies.IsContracepted(B), Is.True);
            Assert.That(protectedPartner.Bodies.TryReadPregnancy(A, out _), Is.False);

            world = Bedtime(canceled, A, B);
            Assert.That(world.Bodies.IsContracepted(A), Is.False);
            StartSleeping(world, A, B, Bed);
            Wake(world, A, B);
            Assert.That(world.Bodies.TryReadPregnancy(A, out var early), Is.True);
            for (int i = 0; i < 9; i++) world.Tick(10, Air);
            Assert.That(world.Bodies.TryReadPregnancy(A, out early), Is.True);
            Assert.That(early.Progress, Is.InRange(.09, .12));
            Assert.That(early.Stage, Is.EqualTo("초기"));
            yield return (world, 2, "pregnant", A);
            world = Reload(world);
            Assert.That(world.Bodies.TryReadPregnancy(A, out var restored), Is.True);
            Assert.That(restored.Progress, Is.EqualTo(early.Progress).Within(1e-9));
            yield return (world, 2, "restored", A);
            CheckLegacyPlans(family, world);
            var protectedDuringPregnancy = Reload(world);
            Start(protectedDuringPregnancy, Prevent, A);
            FinishOperation(protectedDuringPregnancy, A);
            protectedDuringPregnancy = Reload(protectedDuringPregnancy);
            Assert.That(protectedDuringPregnancy.Bodies.IsContracepted(A), Is.True);
            Assert.That(protectedDuringPregnancy.Bodies.TryReadPregnancy(A, out var ongoing), Is.True);
            Assert.That(ongoing.Progress, Is.GreaterThan(early.Progress));
            Assert.That(world.Medicine.TryStart(Deliver, Doctor, A, RootPart(world, A), null, out _), Is.False);
            AdvanceToTerm(world);
            var beforeBirth = world.Residents.EnrolledResidents.ToArray();
            yield return (world, 2, "term", A);
            Start(world, Deliver, A);
            yield return (world, 2, "operating", A);
            Assert.That(world.Medicine.TryCancel(A), Is.True);
            world = Reload(world);
            Assert.That(world.Medicine.TryRead(A, out _), Is.False);
            Assert.That(world.Bodies.TryReadPregnancy(A, out restored) && restored.Stage == "만삭", Is.True);
            Assert.That(world.Residents.EnrolledResidents, Is.EquivalentTo(beforeBirth));
            yield return (world, 2, "canceled", A);
            Start(world, Deliver, A);
            world = ResumeOperation(world, A);
            yield return (world, 2, "resumed", A);
            FinishOperation(world, A);
            string child = world.Residents.EnrolledResidents.Except(beforeBirth).Single();
            CheckBirth(world, child, B, beforeBirth);
            yield return (world, 2, "birth", child);
            world = Reload(world);
            world.Tick(.1, Air);
            CheckBirth(world, child, B, beforeBirth);
            yield return (world, 2, "restored-birth", child);
            CheckDatingAndAffair();
        }

        private static void CheckBirth(GridWorld world, string child, string coParent, string[] original)
        {
            Assert.That(world.Residents.EnrolledResidents, Is.EquivalentTo(original.Concat(new[] { child })));
            Assert.That(world.Construction.Workforce.TryReadWorker(child, out _), Is.True);
            Assert.That(world.Residents.TryReadParents(child, out var first, out var second), Is.True);
            Assert.That(first, Is.EqualTo(A));
            Assert.That(second, Is.EqualTo(coParent));
            Assert.That(world.Bodies.TryReadAge(child, out var age), Is.True);
            Assert.That(age.Years, Is.InRange(0d, .01));
            Assert.That(world.Residents.TryReadHousehold(A, out var home), Is.True);
            Assert.That(world.Residents.GetHouseholdMembers(home), Does.Contain(child));
            Assert.That(world.Bodies.TryReadPregnancy(A, out _), Is.False);
            Assert.That(world.Medicine.TryStart(Deliver, Doctor, A, RootPart(world, A), null, out _), Is.False);
        }

        private static void AdvanceToTerm(GridWorld world) => AdvanceToPhase(world, 3);

        private static void AdvanceToPhase(GridWorld world, int phase)
        {
            for (int i = 0; i < 100; i++)
            {
                Assert.That(world.Bodies.TryReadPregnancy(A, out var pregnancy), Is.True);
                if (pregnancy.Phase == phase) return;
                world.Tick(10, Air);
            }
            Assert.Fail("Pregnancy did not reach phase " + phase);
        }

        internal static GridWorld ProtectedBedtime(GridWorld source, string patient)
        {
            var world = PrepareCare(source, patient);
            Start(world, Prevent, patient);
            FinishOperation(world, patient);
            Assert.That(world.Bodies.IsContracepted(patient), Is.True);
            return Bedtime(world, A, B);
        }

        private static GridWorld PrepareCare(GridWorld source, string patient)
        {
            var save = ResidentNeedTests.Save(source);
            foreach (var resident in save.residents.actors)
                foreach (var need in resident.needs) need.value = 1;
            save.construction.workers.Single(row => row.id == A).cell = new SavedCell(new CellCoord(7, 0));
            save.construction.workers.Single(row => row.id == B).cell = new SavedCell(new CellCoord(8, 0));
            save.medical.randomState = 1;
            var world = Restore(source, save);
            Assert.That(world.TryReadActorCell(patient, out var pos), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(Doctor, pos, 4), Is.True);
            return world;
        }

        private static string RootPart(GridWorld world, string patient)
        {
            for (int i = 0; i < world.Bodies.GetPartCount(patient); i++)
                if (world.Bodies.TryReadPart(patient, i, out var part) && part.ParentId == null) return part.Id;
            throw new InvalidOperationException("Missing root body part on " + patient);
        }

        private static void Start(GridWorld world, string operation, string patient)
        {
            Assert.That(world.Medicine.TryStart(operation, Doctor, patient, RootPart(world, patient), null, out string reason),
                Is.True, operation + " / " + patient + " / " + reason);
            world.Tick(.5, Air);
            Assert.That(world.Medicine.TryRead(patient, out var order), Is.True);
            Assert.That(order.ClinicianId, Is.EqualTo(Doctor));
            Assert.That(order.Progress, Is.GreaterThan(0d).And.LessThan(1d));
        }

        private static GridWorld ResumeOperation(GridWorld world, string patient)
        {
            Assert.That(world.Medicine.TryRead(patient, out var before), Is.True);
            var resumed = Reload(world);
            Assert.That(resumed.Medicine.TryRead(patient, out var after), Is.True);
            Assert.That(after.ClinicianId, Is.EqualTo(Doctor));
            Assert.That(after.Progress, Is.EqualTo(before.Progress).Within(1e-9));
            return resumed;
        }

        private static void FinishOperation(GridWorld world, string patient) =>
            Until(world, () => !world.Medicine.TryRead(patient, out _), "medical order finishes");

        private static GridWorld Bedtime(GridWorld world, string first, string second)
        {
            var save = ResidentNeedTests.Save(world);
            save.residents.familyRandom = 1;
            foreach (var resident in save.residents.actors)
                foreach (var need in resident.needs)
                    need.value = (resident.id == first || resident.id == second) && need.id == "need:sleep" ? .45 : 1;
            return Restore(world, save);
        }

        private static void StartSleeping(GridWorld world, string first, string second, string bedId)
        {
            bool Asleep(string id) => world.Residents.TryRead(id, out var resident) && resident.UsingFacility &&
                resident.ActivityId == "activity:sleep" && resident.TargetId == bedId && resident.FacilityUseSeconds >= 1;
            Until(world, () => Asleep(first) && Asleep(second), "the two actual bed visits overlap");
            Assert.That(world.Facilities.TryGetSnapshot(bedId, out var bed), Is.True);
            Assert.That(new[] { bed.SeatHolder(0), bed.SeatHolder(1) }, Is.EquivalentTo(new[] { first, second }));
        }

        private static void Wake(GridWorld world, string first, string second)
        {
            bool Awake(string id) => world.Residents.TryRead(id, out var resident) && !resident.UsingFacility;
            Until(world, () => Awake(first) && Awake(second), "both bed visits finish");
        }

        private static void CheckLegacyPlans(GridWorld family, GridWorld expecting)
        {
            foreach (bool savedPlan in new[] { false, true })
            {
                var unprotected = RestoreLegacy(family, savedPlan);
                unprotected = Bedtime(unprotected, A, B);
                StartSleeping(unprotected, A, B, Bed);
                Wake(unprotected, A, B);
                Assert.That(unprotected.Bodies.TryReadPregnancy(A, out _), Is.True);
                var pregnant = RestoreLegacy(expecting, savedPlan);
                Assert.That(expecting.Bodies.TryReadPregnancy(A, out var before), Is.True);
                Assert.That(pregnant.Bodies.TryReadPregnancy(A, out var after), Is.True);
                Assert.That(after.Progress, Is.EqualTo(before.Progress).Within(1e-9));
            }

            static GridWorld RestoreLegacy(GridWorld source, bool plan)
            {
                var save = ResidentNeedTests.Save(source);
                // Model the v48 schema: campaign garrisons (v55) and remote bodies (v57) did not exist yet.
                // Remove only visitor memories belonging to those captured remote garrison actors.
                var garrisonActors = new HashSet<string>(StringComparer.Ordinal);
                foreach (var guard in save.campaign?.guards ?? Array.Empty<DungeonStory.World.Expeditions.SavedFortGuard>())
                    garrisonActors.Add(guard.actor);
                foreach (var garrison in save.campaign?.otherGarrisons ?? Array.Empty<DungeonStory.World.Expeditions.SavedFortGarrison>())
                    foreach (var guard in garrison.guards ?? Array.Empty<DungeonStory.World.Expeditions.SavedFortGuard>())
                        garrisonActors.Add(guard.actor);
                var remoteGarrisonActors = new HashSet<string>(save.fortBodies
                    .Where(body => garrisonActors.Contains(body.id)).Select(body => body.id), StringComparer.Ordinal);
                Assert.That(remoteGarrisonActors, Does.Not.Contain(A));
                Assert.That(remoteGarrisonActors, Does.Not.Contain(B));
                save.residents.visitors = save.residents.visitors.Where(visitor => !remoteGarrisonActors.Contains(visitor.id)).ToArray();
                save.fortBodies = null;
                save.campaign = null;
                save.version = 48;
                var old = AddPlan(save);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(old, source, out var rejected, out var reason), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(reason, Does.Contain("version"));
                // The current format must still ignore the retired field with either value.
                return Restore(source, AddPlan(ResidentNeedTests.Save(source)));

                GridWorldSaveData AddPlan(GridWorldSaveData data)
                {
                    var json = JsonUtility.ToJson(data).Replace("\"affinity\":", "\"tryingForChild\":" +
                        (plan ? "true" : "false") + ",\"affinity\":");
                    Assert.That(json, Does.Contain("\"tryingForChild\":"));
                    return JsonUtility.FromJson<GridWorldSaveData>(json);
                }
            }
        }

        private static void CheckDatingAndAffair()
        {
            var pair = ResidentPartnershipTests.CreatePairWorld(3);
            Until(pair, () => pair.Residents.TryReadPartnership(A, out _, out var stage) && stage == PartnershipStage.Dating,
                "first couple starts dating", 3600);
            var stable = ResidentNeedTests.World(settings => ResidentNeedTests.HoldNeedsAtFraction(settings), height: 3);
            var dating = Restore(stable, ResidentNeedTests.Save(pair));
            Assert.That(dating.Facilities.TryPlaceForSetup(Bed, "double-bed", new CellCoord(8, 0), 0, out var reason), Is.True, reason);
            dating = Bedtime(dating, A, B);
            StartSleeping(dating, A, B, Bed);
            Wake(dating, A, B);
            Assert.That(dating.Bodies.TryReadPregnancy(A, out _), Is.True);
            Assert.That(dating.Residents.TryReadPartnership(A, out _, out var current) && current == PartnershipStage.Dating, Is.True);
            Assert.That(dating.Residents.TryReadHousehold(A, out _), Is.False);
            DeliverChild(dating, B);

            const string other = "resident-c", neighbour = "resident-d", behindWall = "resident-e";
            var affair = ResidentAffairTests.Frames().First(frame => frame.scenario == 2 && frame.moment == "wake").world;
            Assert.That(affair.Bodies.TryReadPregnancy(A, out _), Is.False, "the visit that starts an affair is not a prior affair");
            Assert.That(affair.Residents.ReadIntimacy(A, other).HasAffair, Is.True);
            // Neither neighbour was present on earlier nights. Only one can see this shared rest.
            foreach (var (id, x) in new[] { (neighbour, 4), (behindWall, 8) })
            {
                Assert.That(affair.Construction.Workforce.TryAdd(id, new CellCoord(x, 0), 4), Is.True);
                Assert.That(affair.Residents.TryEnroll(id), Is.True);
            }
            ResidentAffairTests.Partition(affair, 8);
            int marriage = affair.Residents.AffinityBetween(A, B);
            int witness = affair.Residents.AffinityBetween(B, A);
            affair = Bedtime(affair, A, other);
            StartSleeping(affair, A, other, "affair-bed");
            foreach (var observer in new[] { neighbour, behindWall })
            {
                Assert.That(affair.TryReadActorCell(observer, out var position), Is.True);
                Assert.That(affair.Grid.HasLineOfSight(position, new CellCoord(5, 0)), Is.EqualTo(observer == neighbour));
                Assert.That(affair.Rooms.AreInSameRoom(position, new CellCoord(5, 0)), Is.EqualTo(observer == neighbour));
            }
            Wake(affair, A, other);
            Assert.That(affair.Bodies.TryReadPregnancy(A, out var actual), Is.True);
            Assert.That(actual.OtherParent, Is.EqualTo(other));
            Assert.That(affair.Residents.AffinityBetween(A, B), Is.EqualTo(marriage));
            Assert.That(affair.Residents.AffinityBetween(B, A), Is.EqualTo(witness), "no second onset penalty");
            Assert.That(affair.Residents.TryReadPartnership(A, out var spouse, out _), Is.True);
            Assert.That(spouse, Is.EqualTo(B));
            Assert.That(Knowledge(affair, spouse).WitnessedAffair, Is.True);
            CheckUnaware(affair);
            ResidentAffairTests.Partition(affair, 8, BoundaryKind.Open);
            DeliverChild(affair, other);

            static PregnancyKnowledgeSnapshot Knowledge(GridWorld world, string observer)
            {
                Assert.That(world.Residents.TryReadPregnancyKnowledge(A, observer, out var view), Is.True, observer);
                return view;
            }

            static void CheckUnaware(GridWorld world)
            {
                foreach (string observer in new[] { B, other, neighbour, behindWall })
                {
                    var view = Knowledge(world, observer);
                    Assert.That(view.Belief, Is.EqualTo(PregnancyBelief.Unknown), observer);
                    Assert.That(view.ReportedParent, Is.Null.Or.Empty, observer);
                }
                Assert.That(world.Residents.GetRumors(A).Any(r => r.TopicId == "rumor:parentage-news"), Is.False);
            }

            static void CheckWitnesses(GridWorld world)
            {
                foreach (string observer in new[] { B, other, neighbour })
                {
                    var view = Knowledge(world, observer);
                    Assert.That(view.Belief, Is.EqualTo(PregnancyBelief.ParentageRumor), observer);
                    Assert.That(view.ReportedParent, Is.EqualTo(other), observer);
                    Assert.That(view.FirstWitness, Is.EqualTo(observer), observer);
                    Assert.That(view.LastSpeaker, Is.Null.Or.Empty, observer);
                    Assert.That(view.IsSelfClaim, Is.EqualTo(observer == other), observer);
                    Assert.That(view.WitnessedAffair, Is.EqualTo(observer != other), observer);
                }
                var blocked = Knowledge(world, behindWall);
                Assert.That(blocked.Belief, Is.EqualTo(PregnancyBelief.PregnancyKnown));
                Assert.That(blocked.ReportedParent, Is.Null.Or.Empty);
            }

            static void DeliverChild(GridWorld pregnant, string coParent)
            {
                var checkpoint = ResidentNeedTests.Save(pregnant);
                checkpoint.medical.randomState = 1;
                var world = Restore(pregnant, checkpoint);
                if (coParent == other)
                {
                    CheckUnaware(world);
                    AdvanceToPhase(world, 1);
                    CheckUnaware(world);
                    AdvanceToPhase(world, 2);
                    CheckWitnesses(world);
                    world = Reload(world);
                    CheckWitnesses(world);
                }
                AdvanceToTerm(world);
                Assert.That(world.TryReadActorCell(A, out var cell), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd(Doctor, cell, 4), Is.True);
                var initial = world.Residents.EnrolledResidents.ToArray();
                Start(world, Deliver, A);
                FinishOperation(world, A);
                string child = world.Residents.EnrolledResidents.Except(initial).Single();
                var resumed = Reload(world);
                CheckBirth(resumed, child, coParent, initial);
                Assert.That(resumed.Residents.TryReadParentageBelief(child, coParent, out var belief), Is.True);
                Assert.That(belief, Is.EqualTo(coParent == B ? PregnancyBelief.ParentageKnown : PregnancyBelief.ParentageRumor));
                Assert.That(resumed.Residents.GetRumors(A).Any(r => r.TopicId is "rumor:pregnancy-news" or "rumor:parentage-news"), Is.False);
                if (coParent == B) return;
                foreach (string observer in new[] { B, neighbour, behindWall })
                {
                    Assert.That(resumed.Residents.TryReadParentageBelief(child, observer, out belief), Is.True);
                    Assert.That(belief, Is.EqualTo(observer == behindWall ? PregnancyBelief.PregnancyKnown :
                        PregnancyBelief.ParentageRumor), observer);
                }
                Assert.That(resumed.Residents.GetRecentActivity(coParent).Any(e => e.Description.Contains(child)), Is.False);
            }
        }

        private static GridWorld Reload(GridWorld world) => Restore(world, ResidentNeedTests.Save(world));
        private static GridWorld Restore(GridWorld source, GridWorldSaveData save)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, source, out var world, out var reason), Is.True, reason);
            return world;
        }

        private static void Until(GridWorld world, Func<bool> reached, string description, int maxTicks = 1000)
        {
            for (int i = 0; i < maxTicks && !reached(); i++) world.Tick(.1, Air);
            Assert.That(reached(), Is.True, description);
        }
    }
}
