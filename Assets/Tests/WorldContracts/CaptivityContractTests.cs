using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CaptivityContractTests
    {
        private const string Workshop = "prison-workshop", Jail = "east-prison", Scout = "invader:scout";
        private const string Sword = "equipment-item:weapon:longsword";
        private static readonly CellCoord Entrance = new(5, 0);
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        public static void Verify()
        {
            EscortRechecksCaptiveMobilityAfterCommittedMovementWithinOneAdvance();
            HeldRaiderWorksAndVoluntarilyConvertsAcrossReload();
            ConversionRechecksMedicalCareAndConsciousnessAfterConsent();
            CapacityAndLocationLimitAdmissionsWithoutRemovingRaiders();
            EscortPickupAndHandoffRequireOneResidentAndSurviveReload();
            LegacyUnderageEscortReturnsToTheDispatchQueue();
            WoundedRaiderWalksInCustodyAndWaitsAtABlockedRouteAcrossReload();
            DownedRaiderTravelsWithCarrierAndResumesWalkingAfterTreatment();
            RescueWorkSlowsTheCarrierOnlyDuringPickupDelivery();
            InjuredStonecutterCompletesOnePhysicalBatchAfterTreatmentAndReload();
            UnconsciousPrisonerResumesInterviewAndWorkshopAfterTreatment();
            RedirectReservesOnlyReachableVacanciesAndPersistsTheNewPrison();
            CapturedSkillsSurviveChangesToInvaderTraining();
        }

        [Test]
        public static void HeldRaiderWorksAndVoluntarilyConvertsAcrossReload()
        {
            var world = OpenJail();
            var id = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.GetEquippedItems(id), Is.EqualTo(new[] { Sword }));
            Assert.That(world.Bodies.TryInjure(id, "leg:left", 1), Is.True);
            Assert.That(world.Bodies.TryReadPart(id, "leg:left", out var priorLeg), Is.True);
            Assert.That(world.Residents.TryGainTrait(id, CharacterRecruitmentTests.Quartermaster), Is.True);
            Assert.That(world.TryRecruitCharacter(id), Is.False);
            Assert.That(world.TryCaptureInvader(id, Jail, out var why), Is.True, why);
            Assert.That(world.Defense.Captured, Is.EqualTo(1));
            Assert.That(world.Defense.ActiveCount, Is.Zero);
            Assert.That(world.TryRemove(Jail, out _, out _), Is.False, "Occupied custody survives ordinary demolition.");
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out _), Is.False);
            double Practice() => CharacterPerformanceTests.SavedExperience(world, id, "proficiency:crafting");
            Assert.That(world.TryConvertPrisoner(id, out _), Is.False);
            Assert.That(world.TryIntimidatePrisoner(id, out var intel), Is.True, intel);
            Assert.That(intel, Does.Contain("warehouse-raid").And.Contain("warehouse"));
            world = Reload(world);
            Assert.That(world.Captivity.TryRead(id, out var prisoner), Is.True);
            Assert.That(prisoner.HasIntel, Is.True);
            Assert.That(prisoner.Trust, Is.Zero);
            Assert.That(prisoner.WillMutate, Is.False);
            Assert.That(prisoner.HumanSkills, Does.Contain("electrical-installation"));
            Assert.That(world.GetEquippedItems(id), Is.EqualTo(new[] { Sword }));

            world.Tick(3, Ambient);
            Assert.That(world.TryIntimidatePrisoner(id, out _), Is.False);
            Assert.That(world.Captivity.TryRead(id, out prisoner), Is.True);
            Assert.That(prisoner.CanIntimidate, Is.False);
            Assert.That(world.Residents.GetRecentActivity(id).Where(e => e.Description.Contains("습격대 정보를 밝혔다")).Sum(e => e.Count), Is.EqualTo(1));
            Assert.That(prisoner.CanPersuade, Is.True);
            Assert.That(prisoner.CompletedWork, Is.Zero, "No work can finish without physical inputs.");
            Assert.That(Practice(), Is.Zero);
            Assert.That(world.Facilities.TryDepositItem(Jail, "stone", 1), Is.True);
            Assert.That(world.TryPersuadePrisoner(id, out why), Is.True, why);
            Assert.That(world.TryPersuadePrisoner(id, out _), Is.False);
            world.Tick(1, Ambient);
            world = Reload(world);
            Assert.That(world.TryPersuadePrisoner(id, out _), Is.False, "Interview cooldown survives save/reload.");
            Assert.That(world.Residents.GetRecentActivity(id).Where(e => e.Description.Contains("회유에 응해 신뢰가 높아졌다")).Sum(e => e.Count), Is.EqualTo(1));
            world.Tick(2.25, Ambient);
            Assert.That(world.Facilities.TryGetSnapshot(Jail, out var jail), Is.True);
            Assert.That(jail.Inventory.Count("stone"), Is.Zero);
            Assert.That(jail.Inventory.Count("dressed-stone"), Is.EqualTo(1));
            Assert.That(world.Captivity.TryRead(id, out prisoner), Is.True);
            Assert.That(prisoner.CompletedWork, Is.EqualTo(1));
            double earned = Practice();
            Assert.That(earned, Is.Positive, "The captive who completed the batch owns the experience.");
            Assert.That(world.TryPersuadePrisoner(id, out why), Is.True, why);
            world = Reload(world);
            Assert.That(world.Captivity.TryRead(id, out prisoner), Is.True);
            Assert.That(Practice(), Is.EqualTo(earned));
            Assert.That(world.Residents.GetRecentActivity(id).Where(e => e.Description.Contains("스스로 변이를 받아들이기로 했다")).Sum(e => e.Count), Is.EqualTo(1));
            Assert.That(prisoner.WillMutate, Is.True);
            var form = prisoner.FormId;
            long beforeConversion = world.Captivity.OccupancyRevision;
            Assert.That(world.TryConvertPrisoner(id, out why), Is.True, why);
            Assert.That(world.Captivity.OccupancyRevision, Is.GreaterThan(beforeConversion));
            Assert.That(world.TryConvertPrisoner(id, out _), Is.False);
            world = Reload(world);
            Assert.That(Practice(), Is.EqualTo(earned), "Joining the workforce preserves the captive's own practice.");
            Assert.That(world.TryReadKinAppearance(id, out var appearance), Is.True);
            Assert.That(appearance.FormId, Is.EqualTo(form));
            Assert.That(world.GetEquippedItems(id), Is.EqualTo(new[] { Sword }));
            Assert.That(world.Bodies.TryReadPart(id, "leg:left", out var preservedLeg), Is.True);
            Assert.That(preservedLeg.Health, Is.EqualTo(priorLeg.Health));
            Assert.That(world.Residents.GetTraits(id).Select(t => t.Id), Does.Contain(CharacterRecruitmentTests.Quartermaster));
            var worker = ResidentNeedTests.Save(world).construction.workers.Single(w => w.id == id);
            Assert.That(worker.qualifications, Does.Contain("electrical-installation"));
            Assert.That(world.Captivity.Occupied(Jail), Is.Zero);
            Assert.That(world.Defense.Captured, Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(id).Count(entry => entry.Description.Contains("인간 시절의 숙련")), Is.EqualTo(1));
            Assert.That(world.Facilities.TryGetSnapshot(Jail, out jail), Is.True);
            Assert.That(jail.Inventory.Count("dressed-stone"), Is.EqualTo(1));
        }

        [Test]
        public static void ConversionRechecksMedicalCareAndConsciousnessAfterConsent()
        {
            const string medic = "prison-clinician", hand = "hand:left";
            var world = OpenJail();
            string id = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(id, Jail, out var reason), Is.True, reason);
            Assert.That(world.Captivity.TryRead(id, out var captive), Is.True);
            Assert.That(captive.CanConvert, Is.False);
            Assert.That(world.TryConvertPrisoner(id, out _), Is.False);
            Assert.That(world.TryPersuadePrisoner(id, out reason), Is.True, reason);
            world.Tick(3.25, Ambient);
            Assert.That(world.TryPersuadePrisoner(id, out reason), Is.True, reason);
            Assert.That(world.Captivity.TryRead(id, out captive), Is.True);
            Assert.That(captive.WillMutate && captive.CanConvert, Is.True);

            Assert.That(world.Construction.Workforce.TryAdd(medic, new CellCoord(4, 0), 4), Is.True);
            Assert.That(world.Bodies.TryInjure(id, hand, 4), Is.True);
            Assert.That(world.Medicine.TryStart("surgery:wound-repair", medic, id, hand, null, out reason), Is.True, reason);
            Assert.That(world.Captivity.TryRead(id, out captive), Is.True);
            Assert.That(captive.WillMutate && captive.IsConscious, Is.True);
            Assert.That(captive.CanConvert, Is.False);
            Assert.That(world.TryConvertPrisoner(id, out _), Is.False);
            Assert.That(world.Medicine.TryCancel(id), Is.True);
            Assert.That(world.Captivity.TryRead(id, out captive), Is.True);
            Assert.That(captive.CanConvert, Is.True);

            Assert.That(world.Bodies.TryInjure(id, "brain", 12), Is.True);
            Assert.That(world.Captivity.TryRead(id, out captive), Is.True);
            Assert.That(captive.WillMutate, Is.True);
            Assert.That(captive.IsConscious || captive.CanConvert, Is.False);
            Assert.That(world.TryConvertPrisoner(id, out _), Is.False);
            Assert.That(world.Bodies.TryTreat(id, "brain", 12), Is.True);
            Assert.That(world.Captivity.TryRead(id, out captive), Is.True);
            Assert.That(captive.CanConvert, Is.True);
            Assert.That(world.TryConvertPrisoner(id, out reason), Is.True, reason);
        }

        [Test]
        public static void CapacityAndLocationLimitAdmissionsWithoutRemovingRaiders()
        {
            var world = OpenJail();
            var first = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(first, Jail, out var error), Is.True, error);
            var destination = new CellCoord(0, 0);
            Assert.That(world.Defense.TryEnter(Scout, new CellCoord(4, 0), destination), Is.True);
            string outside = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(outside, Jail, out _), Is.False);
            Assert.That(world.Defense.TryEnter(Scout, Entrance, destination), Is.True);
            string second = world.Defense.ReadInvader(1).CharacterId;
            Assert.That(world.TryCaptureInvader(second, Jail, out error), Is.True, error);
            Assert.That(world.TryIntimidatePrisoner(second, out _), Is.False);
            Assert.That(world.Captivity.TryRead(second, out var unbriefed), Is.True);
            Assert.That(unbriefed.HasIntel, Is.False);
            Assert.That(world.Defense.TryEnter(Scout, Entrance, destination), Is.True);
            string third = world.Defense.ReadInvader(1).CharacterId;
            Assert.That(world.TryCaptureInvader(third, Jail, out _), Is.False);
            var saved = ResidentNeedTests.Save(world);
            saved.captivity.prisoners[0].skills = new[] { "undefined-construction-skill" };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
            world = Reload(world);
            Assert.That(world.Captivity.Prisoners.Count, Is.EqualTo(2));
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(2));
            Assert.That(world.Defense.Captured, Is.EqualTo(2));
        }

        [Test]
        public static void LegacyUnderageEscortReturnsToTheDispatchQueue()
        {
            const string guard = ResidentNeedTests.Person;
            var world = CharacterRecruitmentTests.WoundedRaiderOutsidePrison();
            string first = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.Defense.TryEnter(Scout, new CellCoord(8, 0), new CellCoord(16, 0)), Is.True);
            var raider = world.Defense.ReadInvader(1);
            string second = raider.CharacterId;
            CharacterRecruitmentTests.WoundForSurrender(world, second);
            var wounded = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(wounded, world, out var ready, out var reason), Is.True, reason);
            Assert.That(ready.TryCaptureInvader(first, "prison", out reason), Is.True, reason);
            Assert.That(ready.TryCaptureInvader(second, "annex", out reason), Is.True, reason);
            Assert.That(ready.Construction.Workforce.SetPaused(guard, false), Is.True);
            Assert.That(ready.Captivity.TryAssignEscort(first, guard, out reason), Is.True, reason);

            var saved = ResidentNeedTests.Save(ready);
            var worker = saved.construction.workers.Single(row => row.id == guard);
            worker.body.ageYears = 0;
            var prisoner = saved.captivity.prisoners.Single(row => row.id == first);
            var other = saved.captivity.prisoners.Single(row => row.id == second);
            Assert.That(worker.cell.Coordinate, Is.Not.EqualTo(prisoner.cell.Coordinate));
            saved.version = 50;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, ready, out _, out _), Is.False);
            saved.version = 49;
            other.escortResident = guard;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, ready, out _, out _), Is.False, "one guard for two prisoners");
            other.escortResident = null;
            prisoner.escortTogether = true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, ready, out _, out _), Is.False, "joined at different cells");
            worker.cell = prisoner.cell;
            worker.paused = true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, ready, out _, out _), Is.False, "guard was paused");
            worker.paused = false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, ready, out var loaded, out reason), Is.True, reason);
            Assert.That(prisoner.escortResident, Is.EqualTo(guard));
            Assert.That(prisoner.escortTogether, Is.True);
            loaded = Reload(loaded);
            Assert.That(loaded.Captivity.TryRead(first, out var waiting), Is.True);
            Assert.That(waiting.Cell, Is.EqualTo(prisoner.cell.Coordinate));
            Assert.That(waiting.InTransit, Is.True);
            Assert.That(waiting.AwaitingManualEscort || waiting.EscortTogether, Is.False);
            Assert.That(waiting.EscortResidentId, Is.Null);
            Assert.That(loaded.Construction.Workforce.TryReadWorker(guard, out var freed), Is.True);
            Assert.That(freed.Escorting, Is.False);
            Assert.That(loaded.Captivity.TryAssignEscort(first, guard, out _), Is.False);
            Assert.That(loaded.Construction.Workforce.TryAdd("replacement", waiting.Cell, 4), Is.True);
            Assert.That(loaded.Residents.TryEnroll("replacement"), Is.True);
            Assert.That(loaded.Captivity.TryAssignEscort(first, "replacement", out reason), Is.True, reason);
        }

        [Test]
        public static void EscortPickupAndHandoffRequireOneResidentAndSurviveReload()
        {
            const string first = ResidentNeedTests.Person, relief = "relief-guard";
            var world = CharacterRecruitmentTests.WoundedRaiderOutsidePrison();
            string id = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.Defense.TryEnter(Scout, new CellCoord(8, 0), new CellCoord(16, 0)), Is.True);
            var second = world.Defense.ReadInvader(1);
            string otherPrisoner = second.CharacterId;
            CharacterRecruitmentTests.WoundForSurrender(world, otherPrisoner);
            var checkpoint = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var wounded, out var reason), Is.True, reason);
            world = wounded;
            Assert.That(world.TryCaptureInvader(id, "prison", out reason), Is.True, reason);
            Assert.That(world.TryCaptureInvader(otherPrisoner, "annex", out reason), Is.True, reason);
            Assert.That(world.Captivity.TryRead(id, out var surrendered), Is.True);
            var pickup = surrendered.Cell;
            var crew = world.Construction.Workforce;
            Assert.That(crew.SetPaused(first, false), Is.True);
            Assert.That(crew.TryAdd(relief, new CellCoord(0, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(relief), Is.True);
            Assert.That(world.Captivity.TryAssignEscort(id, first, out reason), Is.True, reason);
            Assert.That(world.Captivity.TryAssignEscort(id, relief, out _), Is.False);
            Assert.That(world.Captivity.TryAssignEscort(otherPrisoner, first, out _), Is.False);
            Assert.That(world.Captivity.TryAssignEscort(otherPrisoner, relief, out reason), Is.True, reason);
            var duplicate = ResidentNeedTests.Save(world);
            duplicate.captivity.prisoners.Single(row => row.id == otherPrisoner).escortResident = first;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(duplicate, world, out _, out _), Is.False);
            Assert.That(world.Captivity.TryRead(otherPrisoner, out var untouched), Is.True);
            Assert.That(untouched.EscortResidentId, Is.EqualTo(relief));
            var legacy = ResidentNeedTests.Save(world);
            ResidentNeedTests.WriteLegacySandboxNeeds(legacy, 27);
            foreach (var prisoner in legacy.captivity.prisoners) prisoner.escortResident = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var migrated, out reason), Is.True, reason);
            Assert.That(migrated.Captivity.TryRead(id, out var pending), Is.True);
            Assert.That(pending.InTransit, Is.True);
            Assert.That(pending.Cell, Is.EqualTo(pickup));
            Assert.That(pending.EscortResidentId, Is.Null);
            Assert.That(pending.AwaitingManualEscort, Is.False);
            Assert.That(world.Captivity.TryReleaseEscort(otherPrisoner, relief, out reason), Is.True, reason);
            Assert.That(world.Captivity.TryReleaseEscort(id, relief, out _), Is.False);
            Assert.That(world.Captivity.TryRead(id, out var assigned), Is.True);
            Assert.That(assigned.EscortResidentId, Is.EqualTo(first));
            Assert.That(assigned.EscortTogether, Is.False);
            Assert.That(world.Captivity.TryReleaseEscort(id, first, out reason), Is.True, reason);
            world = Reload(world);
            for (int i = 0; i < 25; i++) world.Tick(.1, Ambient);
            Assert.That(world.Captivity.TryRead(id, out var waiting), Is.True);
            Assert.That(waiting.EscortResidentId, Is.Null);
            Assert.That(waiting.AwaitingManualEscort, Is.True);
            Assert.That(waiting.Cell, Is.EqualTo(pickup));
            Assert.That(GuardHandoffs(world, first), Is.Zero);

            Assert.That(world.Captivity.TryAssignEscort(id, relief, out reason), Is.True, reason);
            Assert.That(world.TryReadActorCell(relief, out var origin), Is.True);
            for (int i = 0; i < 100; i++)
            {
                world.Tick(.1, Ambient);
                Assert.That(world.Captivity.TryRead(id, out var approaching), Is.True);
                Assert.That(approaching.Cell, Is.EqualTo(pickup));
                Assert.That(world.TryReadActorCell(relief, out var guard), Is.True);
                if (guard != origin) break;
            }
            Assert.That(world.TryReadActorCell(relief, out var enRoute), Is.True);
            Assert.That(enRoute.X, Is.GreaterThan(origin.X).And.LessThan(pickup.X));
            world = Reload(world);
            Assert.That(world.Captivity.TryRead(id, out assigned), Is.True);
            Assert.That(assigned.EscortResidentId, Is.EqualTo(relief));
            Assert.That(assigned.EscortTogether, Is.False);
            Assert.That(world.TryReadActorCell(relief, out var restoredGuard), Is.True);
            Assert.That(restoredGuard, Is.EqualTo(enRoute));
            bool met = false, walkedTogether = false;
            for (int i = 0; i < 400; i++)
            {
                world.Tick(.1, Ambient);
                Assert.That(world.Captivity.TryRead(id, out var traveler), Is.True);
                if (!traveler.InTransit) break;
                Assert.That(traveler.EscortResidentId, Is.EqualTo(relief));
                Assert.That(world.TryReadActorCell(relief, out var guard), Is.True);
                if (traveler.EscortTogether)
                {
                    met = true;
                    Assert.That(guard, Is.EqualTo(traveler.Cell));
                    walkedTogether |= traveler.Cell != pickup;
                }
                else Assert.That(traveler.Cell, Is.EqualTo(pickup));
            }
            Assert.That(met && walkedTogether, Is.True);
            Assert.That(world.Captivity.TryRead(id, out var delivered), Is.True);
            Assert.That(delivered.InTransit, Is.False);
            Assert.That(delivered.EscortResidentId, Is.Null);
            Assert.That(world.TryReadActorCell(relief, out var handoff), Is.True);
            Assert.That(handoff, Is.EqualTo(delivered.Cell));
            world = Reload(world);
            Assert.That(GuardHandoffs(world, relief), Is.EqualTo(1));
            Assert.That(GuardHandoffs(world, first), Is.Zero);
            Assert.That(world.Residents.GetRecentActivity(id).Count(e => e.Description.Contains("호송을 마치고")), Is.EqualTo(1));
            Assert.That(world.Captivity.TryAssignEscort(otherPrisoner, relief, out reason), Is.True, reason);
            Assert.That(world.Captivity.TryRead(otherPrisoner, out var next), Is.True);
            Assert.That(next.EscortResidentId, Is.EqualTo(relief));
        }

        private static int GuardHandoffs(GridWorld world, string residentId) =>
            world.Residents.GetRecentActivity(residentId).Count(e => e.Description.Contains("감옥에 인계했다"));

        [Test]
        public static void RescueWorkSlowsTheCarrierOnlyDuringPickupDelivery()
        {
            const string guard = "rescue-carrier";
            var world = DownedRaiderOutsidePrison();
            string id = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(id, Jail, out string reason), Is.True, reason);
            Assert.That(world.Construction.Workforce.TryAdd(guard, Entrance, 4), Is.True);
            Assert.That(world.Residents.TryEnroll(guard), Is.True);
            Assert.That(world.Bodies.TryInjure(guard, "hand:left", 12), Is.True);
            Assert.That(world.Captivity.TryAssignEscort(id, guard, out reason), Is.True, reason);
            Assert.That(world.Captivity.TryRead(id, out var before), Is.True);
            Assert.That(before.IsCarried, Is.True);
            // Precision contributes 15% to rescue. Losing one hand leaves the carrier's ordinary walking intact.
            world.Tick(.5, Ambient);
            Assert.That(world.Captivity.TryRead(id, out var carrying), Is.True);
            Assert.That(carrying.X - before.X, Is.EqualTo(.5 * .925).Within(1e-5));
            Assert.That(world.Bodies.TryTreat(guard, "hand:left", 12), Is.True);
            world.Tick(.5, Ambient);
            Assert.That(world.Captivity.TryRead(id, out var recovered), Is.True);
            Assert.That(recovered.X - carrying.X, Is.EqualTo(.5).Within(1e-5));
        }

        [Test]
        public static void InjuredStonecutterCompletesOnePhysicalBatchAfterTreatmentAndReload()
        {
            var world = OpenJail();
            string id = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(id, Jail, out string reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(Jail, "stone", 1), Is.True);
            Assert.That(world.Bodies.TryInjure(id, "hand:left", 12), Is.True);
            Assert.That(world.TryReadPerformance(id, "performance:work:craft:speed", null, "proficiency:crafting", out double rate), Is.True);
            Assert.That(rate, Is.EqualTo(.625).Within(1e-8));
            world.Tick(3, Ambient);
            Assert.That(world.Captivity.Prisoners[0].CompletedWork, Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot(Jail, out var stock), Is.True);
            Assert.That(stock.Inventory.Count("stone"), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(world.Bodies.TryTreat(id, "hand:left", 12), Is.True);
            world.Tick(1.2, Ambient);
            Assert.That(world.Captivity.Prisoners[0].CompletedWork, Is.EqualTo(1));
            Assert.That(world.Facilities.TryGetSnapshot(Jail, out stock), Is.True);
            Assert.That(stock.Inventory.Count("stone"), Is.Zero);
            Assert.That(stock.Inventory.Count("dressed-stone"), Is.EqualTo(1));
            world = Reload(world);
            world.Tick(3, Ambient);
            Assert.That(world.Captivity.Prisoners[0].CompletedWork, Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(id).Count(e => e.Description.Contains("감옥 작업 완료")), Is.EqualTo(1));
        }

        public static GridWorld DownedRaiderOutsidePrison()
        {
            var world = CharacterRecruitmentTests.ArrivingRaider();
            Assert.That(world.Facilities.TryPlaceForSetup(Jail, Workshop, new CellCoord(11, 0), 0, out var reason), Is.True, reason);
            var visitor = world.Defense.ReadInvader(0);
            Assert.That(visitor.Readiness, Is.EqualTo(1));
            Assert.That(visitor.IsDowned, Is.False);
            Assert.That(world.TryCaptureInvader(visitor.CharacterId, Jail, out _), Is.False);
            Assert.That(world.Bodies.TryInjure(visitor.CharacterId, "leg:left", 100), Is.True);
            Assert.That(world.Bodies.TryInjure(visitor.CharacterId, "leg:right", 100), Is.True);
            return world;
        }

        [Test]
        public static void DownedRaiderTravelsWithCarrierAndResumesWalkingAfterTreatment()
        {
            const string guardId = ResidentNeedTests.Person;
            var world = DownedRaiderOutsidePrison();
            var id = world.Defense.ReadInvader(0).CharacterId;
            var gate = new BoundaryCoord(8, 0, BoundaryAxis.Vertical);
            void Gate(BoundaryKind kind) =>
                Assert.That(world.TryChangeBoundary(gate, new CellBoundary(kind), out _, out var failure), Is.True, failure.ToString());
            CaptiveView Read()
            {
                Assert.That(world.Captivity.TryRead(id, out var captive), Is.True);
                return captive;
            }

            Gate(BoundaryKind.Wall);
            Assert.That(world.TryCaptureInvader(id, Jail, out _), Is.False);
            Assert.That(world.Captivity.Occupied(Jail), Is.Zero);
            Gate(BoundaryKind.ClosedDoor);
            Assert.That(world.TryCaptureInvader(id, Jail, out var reason), Is.True, reason);
            Assert.That(Read().IsDowned && Read().IsConscious, Is.True);
            Assert.That(world.Captivity.TryAssignEscort(id, guardId, out _), Is.False, "The worker is paused.");
            world.Tick(.5, Ambient);
            Assert.That(Read().Cell, Is.EqualTo(Entrance));
            Assert.That(Read().IsCarried, Is.False);
            Assert.That(world.Construction.Workforce.SetPaused(guardId, false), Is.True);
            Assert.That(world.Captivity.TryAssignEscort(id, guardId, out reason), Is.True, reason);
            for (int i = 0; i < 150 && Read().Cell == Entrance; i++) world.Tick(.1, Ambient);
            Assert.That(Read().Cell.X, Is.EqualTo(Entrance.X + 1));
            Assert.That(Read().IsCarried, Is.True);
            Assert.That(world.TryReadActorCell(guardId, out var carrierCell), Is.True);
            Assert.That(carrierCell, Is.EqualTo(Read().Cell));
            world = Reload(world);
            Assert.That(Read().IsCarried, Is.True);
            Assert.That(Read().Cell, Is.EqualTo(carrierCell));
            Assert.That(Read().EscortResidentId, Is.EqualTo(guardId));

            Assert.That(world.Bodies.TryTreat(id, "leg:left", 100), Is.True);
            for (int i = 0; i < 180 && !Read().EscortBlocked; i++) world.Tick(.1, Ambient);
            Assert.That(Read().IsCarried || Read().IsDowned, Is.False);
            Assert.That(Read().EscortTogether && Read().EscortBlocked, Is.True, "A walking prisoner cannot cross the closed door.");
            Assert.That(Read().Cell.X, Is.InRange(carrierCell.X, 7));
            Assert.That(GuardHandoffs(world, guardId), Is.Zero);
            Assert.That(world.Captivity.Occupied(Jail), Is.EqualTo(1));
            Assert.That(world.Captivity.TryReleaseEscort(id, guardId, out reason), Is.True, reason);
            Assert.That(world.Captivity.TryAssignEscort(id, guardId, out _), Is.False);
            Assert.That(world.Bodies.TryInjure(id, "leg:left", 100), Is.True);
            Assert.That(world.Captivity.TryAssignEscort(id, guardId, out reason), Is.True, reason);
            Assert.That(Read().IsCarried, Is.True);
            for (int i = 0; i < 150 && Read().InTransit; i++) world.Tick(.1, Ambient);
            world = Reload(world);
            Assert.That(Read().InTransit || Read().IsCarried, Is.False);
            Assert.That(Read().Cell, Is.EqualTo(new CellCoord(11, 0)));
            Assert.That(world.TryReadActorCell(guardId, out carrierCell), Is.True);
            Assert.That(carrierCell, Is.EqualTo(Read().Cell));
            Assert.That(GuardHandoffs(world, guardId), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(id).Count(e => e.Description.Contains("수감됐다")), Is.EqualTo(1));
        }

        [Test]
        public static void UnconsciousPrisonerResumesInterviewAndWorkshopAfterTreatment()
        {
            var world = OpenJail();
            var id = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(id, Jail, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(Jail, "stone", 1), Is.True);
            world.Tick(1, Ambient);
            Assert.That(world.Captivity.TryRead(id, out var beforeInjury), Is.True);
            Assert.That(beforeInjury.CanPersuade, Is.True);
            Assert.That(world.Bodies.TryInjure(id, "brain", 12), Is.True);
            Assert.That(world.TryPersuadePrisoner(id, out _), Is.False);
            Assert.That(world.TryIntimidatePrisoner(id, out _), Is.False);
            world.Tick(3, Ambient);
            world = Reload(world);
            Assert.That(world.Captivity.TryRead(id, out var captive), Is.True);
            Assert.That(captive.IsConscious || captive.CanPersuade || captive.CanIntimidate, Is.False);
            Assert.That(captive.CompletedWork, Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot(Jail, out var workshop), Is.True);
            Assert.That(workshop.Inventory.Count("stone"), Is.EqualTo(1));
            Assert.That(world.Bodies.TryTreat(id, "brain", 12), Is.True);
            Assert.That(world.TryPersuadePrisoner(id, out reason), Is.True, reason);
            world.Tick(2.1, Ambient);
            Assert.That(world.Captivity.Prisoners[0].CompletedWork, Is.EqualTo(1));
        }

        [Test]
        public static void WoundedRaiderWalksInCustodyAndWaitsAtABlockedRouteAcrossReload()
        {
            var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine));
            var target = new CellCoord(9, 0);
            Assert.That(world.Facilities.TryPlaceForSetup(Jail, Workshop, target, 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(Jail, "stone", 1), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("guard", "watch-turret", new CellCoord(0, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Defense.TryEnter(Scout, new CellCoord(2, 0), new CellCoord(16, 0)), Is.True);
            string id = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(id, Jail, out _), Is.False);
            world.Tick(.25, Ambient);
            Assert.That(DefenseContractTests.Wounds(world, world.Defense.ReadInvader(0).Id), Is.Positive);
            CharacterRecruitmentTests.WoundForSurrender(world, id);
            var gate = new BoundaryCoord(6, 0, BoundaryAxis.Vertical);
            void Gate(BoundaryKind kind) =>
                Assert.That(world.TryChangeBoundary(gate, new CellBoundary(kind), out _, out var error), Is.True, error.ToString());
            Gate(BoundaryKind.Wall);
            Assert.That(world.TryCaptureInvader(id, Jail, out _), Is.False, "A wounded raider across a wall cannot be brought to custody.");
            Gate(BoundaryKind.Open);
            Assert.That(world.TryCaptureInvader(id, Jail, out reason), Is.True, reason);
            Assert.That(world.Captivity.TryRead(id, out var captured), Is.True);
            Assert.That(captured.InTransit, Is.True);
            Assert.That(world.TryPersuadePrisoner(id, out _), Is.False);
            Assert.That(world.TryRemove(Jail, out _, out _), Is.False);
            Assert.That(world.TryReadActorCell(id, out var start), Is.True);
            for (int i = 0; i < 80 && world.Captivity.Prisoners[0].Cell == start; i++) world.Tick(.1, Ambient);
            Assert.That(world.Captivity.TryRead(id, out var moving), Is.True);
            Assert.That(moving.Cell.X, Is.GreaterThan(start.X).And.LessThan(target.X));
            Assert.That(moving.EscortTogether, Is.True);
            Assert.That(moving.EscortResidentId, Is.EqualTo(ResidentNeedTests.Person));
            var carriedWounds = GuardLifeTests.ReadBody(world, id).Select(piece => piece.Health).ToArray();
            world = Reload(world);
            Assert.That(GuardLifeTests.ReadBody(world, id).Select(piece => piece.Health), Is.EqualTo(carriedWounds));
            Assert.That(world.TryReadActorCell(id, out var loadedCell), Is.True);
            Assert.That(loadedCell, Is.EqualTo(moving.Cell));
            Assert.That(world.Captivity.TryRead(id, out var continued), Is.True);
            Assert.That(continued.EscortResidentId, Is.EqualTo(moving.EscortResidentId));
            Assert.That(continued.EscortTogether, Is.True);
            Gate(BoundaryKind.Wall);
            for (int i = 0; i < 160 && !world.Captivity.Prisoners[0].EscortBlocked; i++) world.Tick(.1, Ambient);
            Assert.That(world.Captivity.Prisoners[0].EscortBlocked, Is.True);
            var stopped = world.Captivity.Prisoners[0].Cell;
            for (int i = 0; i < 12; i++) world.Tick(.1, Ambient);
            Assert.That(world.Captivity.Prisoners[0].Cell, Is.EqualTo(stopped));
            Assert.That(world.TryReadActorCell(moving.EscortResidentId, out var stoppedGuard), Is.True);
            Assert.That(stoppedGuard, Is.EqualTo(stopped));
            Assert.That(GuardHandoffs(world, moving.EscortResidentId), Is.Zero);
            Assert.That(world.Captivity.Prisoners[0].CompletedWork, Is.Zero);
            Assert.That(world.TryConvertPrisoner(id, out _), Is.False);
            var blockedWounds = GuardLifeTests.ReadBody(world, id).Select(piece => piece.Health).ToArray();
            world = Reload(world);
            Assert.That(GuardLifeTests.ReadBody(world, id).Select(piece => piece.Health), Is.EqualTo(blockedWounds));
            Gate(BoundaryKind.Open);
            for (int i = 0; i < 250 && world.Captivity.Prisoners[0].InTransit; i++) world.Tick(.1, Ambient);
            Assert.That(world.Captivity.Prisoners[0].InTransit, Is.False);
            Assert.That(world.TryReadActorCell(id, out var inside), Is.True);
            Assert.That(inside, Is.EqualTo(target));
            Assert.That(world.Captivity.Prisoners[0].EscortResidentId, Is.Null);
            Assert.That(GuardHandoffs(world, moving.EscortResidentId), Is.EqualTo(1));
            Assert.That(world.TryPersuadePrisoner(id, out reason), Is.True, reason);
            Assert.That(world.TryReadPerformance(id, "performance:work:craft:speed", null, "proficiency:crafting", out double workRate), Is.True);
            Assert.That(workRate, Is.Positive);
            world.Tick(3.25 / workRate, Ambient);
            Assert.That(Reload(world).Captivity.Prisoners[0].CompletedWork, Is.EqualTo(1));
        }

        [Test]
        public static void RedirectReservesOnlyReachableVacanciesAndPersistsTheNewPrison()
        {
            const string other = "other-prison", full = "full-prison", here = "nearby-prison";
            var world = ResidentNeedTests.World(settings => ResidentNeedTests.HoldNeedsAtFraction(settings));
            void Place(string facility, int x) =>
                Assert.That(world.Facilities.TryPlaceForSetup(facility, Workshop, new CellCoord(x, 0), 0, out var error), Is.True, error);
            Place(Jail, 9);
            Place(other, 12);
            Place(full, 7);
            var exit = new CellCoord(16, 0);
            for (int i = 0; i < 2; i++)
            {
                Assert.That(world.Captivity.HasVacancy(full), Is.True);
                long priorOccupancy = world.Captivity.OccupancyRevision;
                Assert.That(world.Defense.TryEnter(Scout, new CellCoord(7, 0), exit), Is.True);
                Assert.That(world.TryCaptureInvader(world.Defense.ReadInvader(0).CharacterId, full, out var why), Is.True, why);
                Assert.That(world.Captivity.OccupancyRevision, Is.GreaterThan(priorOccupancy));
            }
            Assert.That(world.Captivity.HasVacancy(full), Is.False);
            Assert.That(world.Captivity.HasVacancy(other), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("guard", "watch-turret", new CellCoord(0, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Defense.TryEnter(Scout, new CellCoord(2, 0), exit), Is.True);
            var id = world.Defense.ReadInvader(0).CharacterId;
            world.Tick(.25, Ambient);
            Assert.That(world.TryCaptureInvader(id, Jail, out reason), Is.True, reason);
            for (int i = 0; i < 80 && !world.Captivity.Prisoners.Any(p => p.CharacterId == id && p.EscortTogether); i++)
                world.Tick(.1, Ambient);
            Assert.That(world.Captivity.TryRead(id, out var before), Is.True);
            Assert.That(before.EscortTogether, Is.True);
            var edge = new BoundaryCoord(11, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            Assert.That(world.TryRedirectPrisoner(id, Jail, out _), Is.False);
            Assert.That(world.TryRedirectPrisoner(id, full, out _), Is.False);
            Assert.That(world.TryRedirectPrisoner(id, other, out _), Is.False);
            Assert.That(world.Captivity.TryRead(id, out var refused), Is.True);
            Assert.That(refused.X, Is.EqualTo(before.X));
            Assert.That(refused.PrisonId, Is.EqualTo(Jail));
            Assert.That(world.Captivity.Occupied(Jail), Is.EqualTo(1));
            Assert.That(world.Captivity.Occupied(full), Is.EqualTo(2));
            Assert.That(world.Captivity.Occupied(other), Is.Zero);
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.Open), out _, out _), Is.True);
            long beforeRedirect = world.Captivity.OccupancyRevision;
            Assert.That(world.TryRedirectPrisoner(id, other, out reason), Is.True, reason);
            Assert.That(world.Captivity.OccupancyRevision, Is.GreaterThan(beforeRedirect));
            Assert.That(world.Captivity.TryRead(id, out var redirected), Is.True);
            Assert.That(redirected.X, Is.EqualTo(before.X), "Both routes share the current walking step.");
            Assert.That(redirected.InTransit, Is.True);
            Assert.That(world.Captivity.Occupied(Jail), Is.Zero);
            Assert.That(world.Captivity.Occupied(other), Is.EqualTo(1));
            Assert.That(world.TryRemove(Jail, out _, out _), Is.True);
            world = Reload(world);
            Assert.That(world.Captivity.TryRead(id, out redirected), Is.True);
            Assert.That(redirected.PrisonId, Is.EqualTo(other));
            Assert.That(world.TryRemove(other, out _, out _), Is.False);
            Assert.That(world.Residents.GetRecentActivity(id).Count(e => e.Description.Contains(other) && e.Description.Contains("호송")), Is.EqualTo(1));

            var atDestination = Reload(world);
            for (int i = 0; i < 350 && atDestination.Captivity.TryRead(id, out var traveler) && traveler.InTransit; i++)
                atDestination.Tick(.1, Ambient);
            Assert.That(atDestination.Captivity.TryRead(id, out var arrived), Is.True);
            Assert.That(arrived.InTransit, Is.False);
            Assert.That(arrived.Cell, Is.EqualTo(new CellCoord(12, 0)));
            Assert.That(atDestination.Residents.GetRecentActivity(id).Count(e => e.Description.Contains("호송을 마치고")), Is.EqualTo(1));

            Place(here, redirected.Cell.X);
            Assert.That(world.TryRedirectPrisoner(id, here, out reason), Is.True, reason);
            Assert.That(world.TryRedirectPrisoner(id, other, out _), Is.False);
            Assert.That(world.TryRemove(other, out _, out _), Is.True);
            world = Reload(world);
            Assert.That(world.Captivity.TryRead(id, out arrived), Is.True);
            Assert.That(arrived.InTransit, Is.False);
            Assert.That(arrived.PrisonId, Is.EqualTo(here));
            Assert.That(world.TryPersuadePrisoner(id, out reason), Is.True, reason);
            Assert.That(world.Residents.GetRecentActivity(id).Count(e => e.Description.Contains(here) && e.Description.Contains("호송")), Is.EqualTo(1));
        }

        [Test]
        public static void CapturedSkillsSurviveChangesToInvaderTraining()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var original = ResidentNeedTests.World(_ => { });
            Assert.That(original.Facilities.TryPlaceForSetup(Jail, Workshop, Entrance, 0, out var reason), Is.True, reason);
            Assert.That(original.Defense.TryEnter(Scout, Entrance, new CellCoord(2, 0)), Is.True);
            string trained = original.Defense.ReadInvader(0).CharacterId;
            Assert.That(original.TryCaptureInvader(trained, Jail, out reason), Is.True, reason);
            var checkpoint = ResidentNeedTests.Save(original);
            var scout = Object.Instantiate(AssetDatabase.LoadMainAssetAtPath(folder + "Scout invader.asset"));
            try
            {
                using var blueprint = new SerializedObject(scout);
                blueprint.FindProperty("humanTraining").objectReferenceValue = null;
                blueprint.ApplyModifiedPropertiesWithoutUndo();
                var current = ResidentNeedTests.World(_ => { }, catalog =>
                {
                    var invaders = catalog.FindProperty("invaders");
                    invaders.arraySize = 1;
                    invaders.GetArrayElementAtIndex(0).objectReferenceValue = scout;
                });
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, current, out var world, out reason), Is.True, reason);
                Assert.That(world.Captivity.TryRead(trained, out var prisoner), Is.True);
                Assert.That(prisoner.HumanSkills, Does.Contain("electrical-installation"));
                Assert.That(world.Defense.TryEnter(Scout, Entrance, new CellCoord(2, 0)), Is.True);
                string untrained = world.Defense.ReadInvader(0).CharacterId;
                Assert.That(world.TryCaptureInvader(untrained, Jail, out reason), Is.True, reason);
                Assert.That(world.Captivity.TryRead(untrained, out prisoner), Is.True);
                Assert.That(prisoner.HumanSkills, Is.Empty);
            }
            finally { Object.DestroyImmediate(scout); }

            var missing = Assert.Throws<System.ArgumentException>(() => ResidentNeedTests.World(_ => { }, catalog =>
                catalog.FindProperty("constructionSkills").ClearArray()));
            Assert.That(missing.Message, Does.Contain("unregistered construction skill"));
            var repeated = Assert.Throws<System.ArgumentException>(() => ResidentNeedTests.World(_ => { }, catalog =>
            {
                var skills = catalog.FindProperty("constructionSkills");
                int index = skills.arraySize;
                skills.arraySize = index + 1;
                skills.GetArrayElementAtIndex(index).objectReferenceValue = skills.GetArrayElementAtIndex(0).objectReferenceValue;
            }));
            Assert.That(repeated.Message, Does.Contain("duplicate ConstructionSkillSO"));
        }

        [Test]
        public static void EscortRechecksCaptiveMobilityAfterCommittedMovementWithinOneAdvance()
        {
            var ground = new CellData(TerrainKind.Ground, CellArea.Interior);
            var rock = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var geometry = WorldGridSimulation.CreateGeometryQueries(3, 2,
                new[] { ground, ground, rock, rock, ground, ground },
                Array.Empty<BoundaryEdit>(), Array.Empty<TraversalLink>());
            var access = new LedgeEscortAccess();
            double walking = 1;
            var custody = new CustodySimulation(access, geometry.Grid, geometry.Navigation,
                _ => true, () => true, () => 0, _ => walking, _ => false, _ => true,
                (_, _, _) => { }, (_, _, _) => { }, (_, _, _) => 1, _ => false, (_, _, _) => { });
            int moves = 0;
            custody.Moved += (_, from, to) =>
            {
                moves++;
                if (to == new CellCoord(1, 0)) walking = .4;
            };
            Assert.That(custody.TryPrepareCapturedArrival("captive", access.Id, new CellCoord(0, 0),
                BuilderQualifications.None, null, null, out var admit, out var reason), Is.True, reason);
            admit();
            custody.Dispatch(0);
            Assert.That(custody.TryRead("captive", out var assigned), Is.True);
            Assert.That(assigned.EscortTogether, Is.True);
            custody.Advance(100);
            Assert.That(custody.TryRead("captive", out var waiting), Is.True);
            Assert.That(moves, Is.EqualTo(1), "The injury must prevent the next edge in this same Advance call.");
            Assert.That(waiting.Cell, Is.EqualTo(new CellCoord(1, 0)));
            Assert.That(access.Cell, Is.EqualTo(waiting.Cell));
            Assert.That(waiting.InTransit && waiting.EscortTogether, Is.True);
            Assert.That(custody.Captivity.Occupied(access.Id), Is.EqualTo(1));
            walking = 1;
            custody.Advance(100);
            Assert.That(custody.TryRead("captive", out var arrived), Is.True);
            Assert.That(arrived.Cell, Is.EqualTo(new CellCoord(2, 1)));
            Assert.That(arrived.InTransit, Is.False);
            Assert.That(moves, Is.EqualTo(2));
        }

        // Only the external prison and guard are controlled; route planning and escort progression are production code.
        private sealed class LedgeEscortAccess : ICustodyAccess, IPrisonPlace, IPrisonTerms, ICustodyGuard
        {
            private readonly TraversalPolicy policy = new();
            public string Id => "ledge-prison";
            public CellCoord Cell { get; private set; } = new(0, 0);
            public double Walking => 1;
            public TraversalPolicy Policy => policy;
            public bool IsOperational => true;
            public IPrisonTerms Terms => this;
            public int Places => 1;
            public int InterviewsForConsent => 1;
            public double InterviewInterval => 1;
            public double SurrenderHealth => 1;
            public string FormId => "form";
            public string WorkPerformance => null;
            public string SecondaryWorkSkill => null;
            public string CarryPerformance => null;
            public string Product => "product";
            public bool ContainsWorkCell(CellCoord cell) => cell == new CellCoord(2, 1);
            public PathResult FindApproach(CellCoord cell, NavigationService navigation, TraversalPolicy mover) =>
                navigation.FindPath(cell, new CellCoord(2, 1), mover);
            public int AdvancePrisonWork(double seconds, ref double fraction, out double workedSeconds)
            { workedSeconds = 0; return 0; }
            public bool TryGet(string prisonId, out IPrisonPlace prison)
            { prison = this; return prisonId == Id; }
            public bool TryReserveEscort(string id, CellCoord pickup, out ICustodyGuard guard, Predicate<TraversalPolicy> canDeliver)
            { guard = this; return pickup == Cell && canDeliver(policy); }
            public bool TryReserveAvailableEscort(CellCoord pickup, out ICustodyGuard guard,
                Predicate<string> available, Predicate<TraversalPolicy> canDeliver)
            { guard = this; return available(Id) && pickup == Cell && canDeliver(policy); }
            public bool TryRestoreEscort(string id, CellCoord? joinedAt, bool allowObsoleteAssignment, out ICustodyGuard guard)
            { guard = this; return id == Id; }
            public MovementResult MoveTo(CellCoord cell, ref double seconds) =>
                cell == Cell ? MovementResult.Arrived : MovementResult.Unreachable;
            public bool FollowStep(TraversalStep step, float fraction, bool complete)
            { if (step.From != Cell) return false; if (complete) Cell = step.To; return true; }
            public void ClearSharedStep() { }
            public void Release() { }
        }

        private static GridWorld OpenJail()
        {
            var world = CharacterRecruitmentTests.ArrivingRaider();
            Assert.That(world.Facilities.TryPlaceForSetup(Jail, Workshop, Entrance, 0, out var reason), Is.True, reason);
            return world;
        }

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var error), Is.True, error);
            return restored;
        }
    }
}
