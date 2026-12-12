using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ChildcareTests
    {
        private const string A = ResidentPartnershipTests.First, B = ResidentPartnershipTests.Second;
        private const string Pantry = "child-pantry", Food = "ration-plate", Table = "child-table", Ration = "survival:preserved_food";
        private const string Bed = "child-bed", Site = "child-worksite", Sleep = "need:sleep", Hunger = ResidentNeedTests.Hunger;
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static readonly CellCoord Nursery = At(12);

        [Test]
        public static void Verify()
        {
            foreach (var frame in Frames())
                UnityEngine.Debug.Log($"CHILDCARE scenario={frame.scenario} moment={frame.moment} child={frame.child} caregiver={frame.caregiver}");
        }

        public static IEnumerable<(GridWorld world, int scenario, string moment, string child, string caregiver)> Frames()
        {
            var birth = ReproductiveMedicineTests.Frames().First(frame => frame.moment == "restored-birth");
            string child = birth.subject;
            var family = birth.world;
            Assert.That(family.Residents.TryReadParents(child, out var first, out var other), Is.True);
            Assert.That(new[] { first, other }, Is.EquivalentTo(new[] { A, B }));
            Assert.That(family.Residents.TryReadHousehold(child, out var household), Is.True);
            Assert.That(family.Residents.GetHouseholdMembers(household), Is.EquivalentTo(new[] { A, B, child }));
            Assert.That(family.Bodies.AutonomyOf(child), Is.EqualTo(ResidentAutonomy.None));
            Assert.That(family.Construction.Workforce.SetPaused("family-doctor", true), Is.True);
            foreach (var parent in new[] { A, B })
                Assert.That(family.Residents.TrySetWorkPriority(parent, ResidentWorkKinds.Construction, 0), Is.True);
            Place(family, Pantry, "warehouse", 4);
            Place(family, Table, "table", 16);
            Place(family, Bed, "bed", 14);
            Assert.That(family.Facilities.TryDepositItem(Pantry, Food, 2), Is.True);
            Assert.That(family.Facilities.TryDepositItem(Table, Ration, 1), Is.True);
            var construction = new ConstructionStage("assemble", 60, Array.Empty<ConstructionMaterial>());
            Assert.That(family.Facilities.TryDefineTable("child-bench", 1, 1, new BuildSpecification(new[] { construction })), Is.True);
            Assert.That(family.Construction.TryStart(Site, "child-bench", At(18), 0, out var why), Is.True, why);
            var baseline = Setup(family, child);

            var world = Setup(baseline, child, Hunger);
            int meals = Resident(world, child).Meals;
            double hungry = Need(world, child, Hunger);
            Assert.That(Stock(world), Is.EqualTo(2));
            yield return (world, 1, "hungry", child, "");
            string caregiver = null;
            UntilInfant(world, child, () => world.Medicine.TryReadChildcare(child, out caregiver, out var task) && task == "feeding",
                "a parent takes responsibility for the meal");
            AssertParent(caregiver);
            int start = caregiver == A ? 7 : 9;
            UntilInfant(world, child, () => Worker(world, caregiver).Bag.Count(Food) == 0 &&
                Worker(world, caregiver).Cell.X < start, "the parent is walking toward the pantry");
            yield return (world, 1, "fetching", child, caregiver);
            UntilInfant(world, child, () => Worker(world, caregiver).Bag.Count(Food) == 1, "the caregiver picks up the reserved portion");
            int pickup = Worker(world, caregiver).Cell.X;
            UntilInfant(world, child, () => Worker(world, caregiver).Cell.X > pickup &&
                Worker(world, caregiver).Bag.Count(Food) == 1, "the parent carries the portion toward the infant");
            Assert.That(Stock(world), Is.EqualTo(1));
            Assert.That(Worker(world, caregiver == A ? B : A).Bag.Count(Food), Is.Zero);
            Assert.That(Resident(world, child).Meals, Is.EqualTo(meals));
            Assert.That(Need(world, child, Hunger), Is.EqualTo(hungry).Within(1e-6));
            yield return (world, 1, "carrying", child, caregiver);
            world = Restore(world, ResidentNeedTests.Save(world));
            Assert.That(world.Medicine.TryReadChildcare(child, out var restored, out var feeding), Is.True);
            Assert.That(restored, Is.EqualTo(caregiver));
            Assert.That(feeding, Is.EqualTo("feeding"));
            Assert.That(Worker(world, caregiver).Bag.Count(Food), Is.EqualTo(1));
            Assert.That(Stock(world), Is.EqualTo(1));
            yield return (world, 1, "restored", child, caregiver);
            UntilInfant(world, child, () => Resident(world, child).Meals > meals, "caregiver reaches the infant and feeds one meal");
            Assert.That(Resident(world, child).Meals, Is.EqualTo(meals + 1));
            Assert.That(Need(world, child, Hunger), Is.GreaterThan(hungry));
            Assert.That(NearChild(world, caregiver, child), Is.True);
            Assert.That(Worker(world, caregiver).Bag.Count(Food), Is.Zero);
            Assert.That(Stock(world), Is.EqualTo(1));
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var untouched), Is.True);
            Assert.That(untouched.Inventory.Count(Ration), Is.EqualTo(1));
            Assert.That(untouched.OccupiedSeats, Is.Zero);
            Assert.That(GuardianRecords(world, "보호자 급식"), Is.EqualTo(1));
            Assert.That(Records(world, child, "journal:meal"), Is.EqualTo(1));
            Assert.That(Records(world, child, "보호자 급식"), Is.EqualTo(1));
            yield return (world, 1, "fed", child, caregiver);
            world = Restore(world, ResidentNeedTests.Save(world));
            world.Tick(1, Air);
            Assert.That(Resident(world, child).Meals, Is.EqualTo(meals + 1));
            Assert.That(Stock(world), Is.EqualTo(1));
            Assert.That(GuardianRecords(world, "보호자 급식"), Is.EqualTo(1));
            var alternate = Setup(baseline, child, Hunger);
            Assert.That(alternate.Construction.Workforce.SetPaused(caregiver, true), Is.True);
            string otherParent = caregiver == A ? B : A;
            UntilInfant(alternate, child, () => alternate.Medicine.TryReadChildcare(child, out var responsible, out var task) &&
                responsible == otherParent && task == "feeding", "the other parent can independently take the same request");
            UntilInfant(alternate, child, () => Resident(alternate, child).Meals == meals + 1, "the other parent delivers one meal");
            Assert.That(Records(alternate, otherParent, "보호자 급식"), Is.EqualTo(1));
            Assert.That(Records(alternate, caregiver, "보호자 급식"), Is.Zero);
            Assert.That(Stock(alternate), Is.EqualTo(1));

            world = Setup(baseline, child, Sleep);
            double tired = Need(world, child, Sleep);
            yield return (world, 2, "tired", child, "");
            UntilInfant(world, child, () => world.Medicine.TryReadChildcare(child, out caregiver, out var task) &&
                task == "soothing", "a household adult sets off to soothe the infant");
            Assert.That(NearChild(world, caregiver, child), Is.False);
            Assert.That(Need(world, child, Sleep), Is.EqualTo(tired).Within(1e-6), "the trip itself gives no rest");
            UntilInfant(world, child, () => world.Medicine.TryReadChildcare(child, out caregiver, out var task) &&
                task == "soothing" && NearChild(world, caregiver, child), "one parent attends the infant in person");
            AssertParent(caregiver);
            yield return (world, 2, "attending", child, caregiver);
            world = Restore(world, ResidentNeedTests.Save(world));
            Assert.That(world.Medicine.TryReadChildcare(child, out var attending, out var restTask), Is.True);
            Assert.That(attending, Is.EqualTo(caregiver));
            Assert.That(restTask, Is.EqualTo("soothing"));
            UntilInfant(world, child, () => Records(world, child, "보호자 재우기") > 0, "parent finishes soothing the infant");
            Assert.That(Need(world, child, Sleep), Is.GreaterThan(tired));
            Assert.That(GuardianRecords(world, "보호자 재우기"), Is.EqualTo(1));
            Assert.That(Records(world, child, "보호자 재우기"), Is.EqualTo(1));
            yield return (world, 2, "rested", child, caregiver);

            var toddler = ResidentAutonomy.Move | ResidentAutonomy.Eat | ResidentAutonomy.Play;
            var schoolAge = toddler | ResidentAutonomy.Sleep;
            world = Birthday(baseline, child, 3, ResidentAutonomy.None, toddler);
            yield return (world, 3, "age-3", child, "");
            VerifyToddlerPlay(world, child);
            world = SetNeed(world, child, Hunger);
            Until(world, () => Resident(world, child).ActivityId == "activity:eat" &&
                Worker(world, child).Cell != Nursery && Resident(world, child).Meals == meals, "the three-year-old walks to food");
            Assert.That(world.Medicine.TryReadChildcare(child, out _, out _), Is.False);
            yield return (world, 3, "walking", child, "");
            Until(world, () => Resident(world, child).Meals == meals + 1, "the three-year-old eats independently");
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var table), Is.True);
            Assert.That(table.Inventory.Count(Ration), Is.Zero);
            Assert.That(GuardianRecords(world, "보호자 급식"), Is.Zero);

            world = Birthday(baseline, child, 7, toddler, schoolAge);
            yield return (world, 3, "age-7", child, "");
            Assert.That(world.Residents.TryAssignSleepingPlace(child, Bed, out why), Is.True, why);
            world = SetNeed(world, child, Sleep);
            Until(world, () => Resident(world, child).TargetId == Bed && Resident(world, child).UsingFacility &&
                Resident(world, child).FacilityUseSeconds >= 1, "the seven-year-old uses the bed independently");
            Assert.That(world.Medicine.TryReadChildcare(child, out _, out _), Is.False);
            yield return (world, 3, "sleeping", child, "");

            world = Birthday(baseline, child, 18, schoolAge, schoolAge | ResidentAutonomy.Work);
            yield return (world, 3, "age-18", child, "");
            Until(world, () => Worker(world, child).SiteId == Site && world.Construction.SiteSnapshots.Single().WorkDone > 0,
                "the adult child travels to the pending site and contributes work");
            yield return (world, 3, "working", child, "");
        }

        private static void VerifyToddlerPlay(GridWorld source, string child)
        {
            var save = ResidentNeedTests.Save(source);
            save.residents.clock = 18;
            save.construction.workers.Single(w => w.id == A).cell = new SavedCell(At(11));
            foreach (var resident in save.residents.actors.Where(row => row.id == A || row.id == child))
                resident.needs.Single(row => row.id == "need:fun").value = .4;
            var world = Restore(source, save);
            int before = Resident(world, child).PlaySessions;
            Until(world, () => Resident(world, child).PartnerId == A, "the toddler joins a free-time game");
            Until(world, () => Resident(world, child).PlaySessions == before + 1, "the toddler finishes a game");
        }

        private static GridWorld Birthday(GridWorld baseline, string child, int years, ResidentAutonomy before, ResidentAutonomy after)
        {
            var save = ResidentNeedTests.Save(baseline);
            save.construction.workers.Single(w => w.id == child).body.ageYears = years - 1d / 21600;
            var world = Restore(baseline, save);
            Assert.That(world.Bodies.AutonomyOf(child), Is.EqualTo(before));
            world.Tick(2, Air);
            Assert.That(world.Bodies.TryReadAge(child, out var age), Is.True);
            Assert.That(age.Years, Is.GreaterThanOrEqualTo(years));
            Assert.That(world.Bodies.AutonomyOf(child), Is.EqualTo(after));
            return world;
        }

        private static GridWorld Setup(GridWorld initial, string child, string urgent = null)
        {
            var save = ResidentNeedTests.Save(initial);
            save.residents.clock = 0;
            foreach (var worker in save.construction.workers)
                worker.cell = new SavedCell(worker.id == child ? Nursery : At(worker.id == A ? 7 : worker.id == B ? 9 : 2));
            SetNeeds(save, child, urgent);
            return Restore(initial, save);
        }

        private static GridWorld SetNeed(GridWorld world, string child, string need)
        {
            var save = ResidentNeedTests.Save(world);
            SetNeeds(save, child, need);
            return Restore(world, save);
        }

        private static void SetNeeds(GridWorldSaveData save, string child, string urgent)
        {
            foreach (var actor in save.residents.actors)
                foreach (var need in actor.needs)
                    need.value = actor.id == child && need.id == urgent ? .15 : 1;
        }

        private static double Need(GridWorld world, string id, string need) => ResidentNeedTests.Read(world, id, need);
        private static int Stock(GridWorld world) => world.Construction.SupplySnapshots.Single(s => s.Id == Pantry).Inventory.Count(Food);
        private static int Records(GridWorld world, string id, string detail) => world.Residents.GetRecentActivity(id)
            .Where(row => row.KindId == detail || row.Description.Contains(detail)).Sum(row => row.Count);
        private static int GuardianRecords(GridWorld world, string detail) => Records(world, A, detail) + Records(world, B, detail);
        private static void AssertParent(string id) => Assert.That(id, Is.EqualTo(A).Or.EqualTo(B));
        private static bool NearChild(GridWorld world, string caregiver, string child) =>
            Math.Abs(Worker(world, caregiver).Cell.X - Worker(world, child).Cell.X) <= 1;

        private static void UntilInfant(GridWorld world, string child, Func<bool> reached, string description)
        {
            Until(world, () =>
            {
                var worker = Worker(world, child);
                Assert.That(worker.Cell, Is.EqualTo(Nursery));
                Assert.That(worker.NextCell, Is.Null);
                Assert.That(worker.SiteId, Is.Null.Or.Empty);
                Assert.That(Resident(world, child).UsingFacility, Is.False);
                Assert.That(world.Construction.SiteSnapshots.Single().WorkDone, Is.Zero);
                return reached();
            }, description);
        }

        private static void Until(GridWorld world, Func<bool> reached, string description)
        {
            for (int i = 0; i < 1200; i++)
            {
                if (reached()) return;
                world.Tick(.1, Air);
            }
            Assert.Fail(description);
        }

        private static ResidentSnapshot Resident(GridWorld world, string id)
        {
            Assert.That(world.Residents.TryRead(id, out var resident), Is.True, id);
            return resident;
        }

        private static ConstructionWorkerSnapshot Worker(GridWorld world, string id)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True, id);
            return worker;
        }

        private static CellCoord At(int x) => new(x, 0);
        private static void Place(GridWorld world, string id, string type, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, type, At(x), 0, out var reason), Is.True, reason);
        private static GridWorld Restore(GridWorld source, GridWorldSaveData save)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, source, out var world, out string reason), Is.True, reason);
            return world;
        }
    }
}
