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
    public static class FamilyEvacuationLearningTests
    {
        private const string Food = "ration-plate", Pantry = "child-pantry", Friend = "play-neighbor";
        private const string Social = "proficiency:social", Gas = EnvironmentChannels.ToxicGas;
        private const string Approach = "approaching-refuge", Carry = "carrying-to-refuge";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [Test]
        public static void Verify()
        {
            foreach (var frame in Frames()) UnityEngine.Debug.Log($"FAMILY_EVAC_PLAY {frame.moment} {frame.focus} {frame.partner}");
        }

        public static IEnumerable<(GridWorld world, string moment, string focus, string partner)> Frames()
        {
            using var family = ChildcareTests.Frames().GetEnumerator();
            Assert.That(family.MoveNext() && family.Current.moment == "hungry", Is.True);
            var scene = family.Current.world;
            string child = family.Current.child;
            var nursery = ResidentNeedTests.Save(scene);
            Assert.That(family.MoveNext() && family.Current.moment == "fetching", Is.True);
            string feeding = family.Current.caregiver;
            var world = family.Current.world;
            var origin = Worker(world, child).Cell;
            int meals = Read(world, child).Meals;
            Assert.That(IsCare(world, child, "feeding", out _), Is.True);
            Assert.That(PantryUnits(world, true), Is.EqualTo(1));
            yield return (world, "feeding", child, feeding);
            var leak = StartLeak(world, origin);
            yield return (world, "danger", child, feeding);
            string guardian = null;
            Until(world, () => IsCare(world, child, Approach, out guardian), "a guardian interrupts feeding to collect the infant", leak);
            Assert.That(Worker(world, child).Cell, Is.EqualTo(origin));
            Assert.That(Worker(world, guardian).Cell, Is.Not.EqualTo(origin));
            Assert.That(PantryUnits(world, false), Is.EqualTo(2));
            Assert.That(PantryUnits(world, true), Is.EqualTo(2));
            Assert.That(Read(world, child).Meals, Is.EqualTo(meals));
            yield return (world, "approaching", child, guardian);
            Until(world, () => IsCare(world, child, Carry, out _), "guardian picks up the infant", leak);
            Until(world, () =>
            {
                AssertAttached(world, child, guardian);
                return Worker(world, child).Cell != origin;
            }, "guardian takes a shared step before reaching safe air", leak);
            Assert.That(Concentration(world, Worker(world, child).Cell), Is.GreaterThan(3));
            yield return (world, "carrying", child, guardian);
            var inTransit = ResidentNeedTests.Save(world);
            var mid = Worker(world, child).Cell;
            world = Restore(world, inTransit);
            AssertAttached(world, child, guardian);
            Assert.That(Worker(world, child).Cell, Is.EqualTo(mid));
            Assert.That(Escapes(world, child), Is.Zero);
            yield return (world, "restored-carry", child, guardian);
            CheckReplacement(Restore(world, inTransit), child, guardian, leak);
            Until(world, () =>
            {
                if (IsCare(world, child, Carry, out _)) AssertAttached(world, child, guardian);
                return Escapes(world, child) > 0;
            }, "guardian and infant reach the refuge", leak);
            Assert.That(Worker(world, child).Cell, Is.EqualTo(Worker(world, guardian).Cell));
            Assert.That(Concentration(world, Worker(world, child).Cell), Is.LessThanOrEqualTo(3));
            Assert.That(Escapes(world, child), Is.EqualTo(1));
            Assert.That(Escapes(world, guardian), Is.EqualTo(1));
            Assert.That(Read(world, child).Meals, Is.EqualTo(meals));
            yield return (world, "safe", child, guardian);
            var loaded = Restore(world, ResidentNeedTests.Save(world));
            loaded.Tick(.1, leak);
            Assert.That(Escapes(loaded, child), Is.EqualTo(1));
            Assert.That(Escapes(loaded, guardian), Is.EqualTo(1));

            var older = Restore(scene, nursery);
            var growing = ResidentNeedTests.Save(older);
            growing.construction.workers.Single(w => w.id == child).body.ageYears = 8;
            FillNeeds(growing);
            world = Restore(older, growing);
            leak = StartLeak(world, origin);
            Until(world, () => Read(world, child).Evacuating && Worker(world, child).Cell != origin &&
                Concentration(world, Worker(world, child).Cell) > 3, "the walking child travels under its own power", leak);
            Assert.That(world.Medicine.TryReadChildcare(child, out _, out _), Is.False);
            yield return (world, "walking-escape", child, "");
            Until(world, () => Read(world, child).Action == "Sheltering", "the walking child shelters independently", leak);
            Assert.That(Concentration(world, Worker(world, child).Cell), Is.LessThanOrEqualTo(3));
            Assert.That(Escapes(world, child), Is.Zero);
            yield return (world, "walking-safe", child, "");

            world = Restore(older, growing);
            Assert.That(world.Construction.Workforce.TryAdd(Friend, new CellCoord(13, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Friend), Is.True);
            var pair = SceneForGame(world, child);
            pair.construction.workers.Single(w => w.id == Friend).body.ageYears = 9;
            world = Restore(world, pair);
            Assert.That(Games(world, child), Is.Zero);
            Assert.That(Games(world, Friend), Is.Zero);
            Until(world, () => PlayRoles(world, child, ResidentPlayRole.TagRunner, ResidentPlayRole.TagChaser),
                "two children start tag");
            CheckPair(world, child);
            var tagStart = Worker(world, child).Cell;
            var friendStart = Worker(world, Friend).Cell;
            yield return (world, "tag", child, Friend);
            Until(world, () => Worker(world, child).Cell != tagStart || Worker(world, Friend).Cell != friendStart, "tag moves both players");
            Assert.That(Games(world, child), Is.Zero);
            yield return (world, "tag-running", child, Friend);
            Until(world, () => Games(world, child) == 1, "first game of tag completes");
            CheckLearning(world, child, 1, 0, 0);
            yield return (world, "tag-finished", child, Friend);

            var beforeShop = SceneForGame(world, child);
            world = Restore(world, beforeShop);
            Until(world, () => PlayRoles(world, child, ResidentPlayRole.ShopBuyerOrdering, ResidentPlayRole.ShopSellerTakingOrder),
                "children place and receive an order");
            CheckPair(world, child);
            CheckLearning(world, child, 1, 0, 0);
            yield return (world, "shop", child, Friend);
            Until(world, () => PlayRoles(world, child, ResidentPlayRole.ShopBuyerReceiving, ResidentPlayRole.ShopSellerHandingOver),
                "children exchange imaginary goods");
            CheckLearning(world, child, 1, 0, 0);
            yield return (world, "shop-exchange", child, Friend);
            var interrupted = Restore(world, ResidentNeedTests.Save(world));
            CheckLearning(interrupted, child, 1, 0, 0);
            Assert.That(Read(interrupted, child).PartnerId, Is.Null);
            yield return (interrupted, "shop-unfinished-reload", child, Friend);
            interrupted = Restore(world, beforeShop);
            Until(interrupted, () => PlayRoles(interrupted, child, ResidentPlayRole.ShopBuyerReceiving, ResidentPlayRole.ShopSellerHandingOver),
                "a second visit reaches the handoff");
            Assert.That(interrupted.Construction.Workforce.SetPaused(Friend, true), Is.True);
            for (int i = 0; i < 100; i++) interrupted.Tick(.1, Air);
            CheckLearning(interrupted, child, 1, 0, 0);
            yield return (interrupted, "shop-interrupted", child, Friend);
            Until(world, () => Games(world, child) == 2, "both participants finish shop play");
            CheckLearning(world, child, 2, 1, 1);
            yield return (world, "shop-finished", child, Friend);
            world = Restore(world, ResidentNeedTests.Save(world));
            world.Tick(.1, Air);
            CheckLearning(world, child, 2, 1, 1);
            yield return (world, "shop-reloaded", child, Friend);
            var capped = Restore(world, beforeShop);
            var practice = ResidentNeedTests.Save(capped);
            SetSocial(practice, child, 4.6);
            SetSocial(practice, Friend, 6);
            capped = Restore(capped, practice);
            Until(capped, () => Games(capped, child) == 2, "shop play with prior experience");
            CheckLearning(capped, child, 2, 5, 6);
            yield return (capped, "shop-cap", child, Friend);
            LoadedCaregiverEvacuatesWithTheMeal();
        }

        private static void LoadedCaregiverEvacuatesWithTheMeal()
        {
            var loaded = ChildcareTests.Frames().First(frame => frame.moment == "carrying");
            var world = loaded.world;
            string child = loaded.child, guardian = loaded.caregiver;
            string other = guardian == ResidentPartnershipTests.First ? ResidentPartnershipTests.Second : ResidentPartnershipTests.First;
            Assert.That(world.Construction.Workforce.SetPaused(other, true), Is.True);
            var origin = Worker(world, child).Cell;
            int meals = Read(world, child).Meals;
            CheckMeal();
            var leak = StartLeak(world, origin);
            Until(world, () => IsCare(world, child, Carry, out var carrier) && carrier == guardian,
                "the parent carrying the meal picks up the infant", leak);
            Until(world, () =>
            {
                AssertAttached(world, child, guardian);
                CheckMeal();
                return Worker(world, child).Cell != origin;
            }, "the parent carries both the infant and the portion into the escape route", leak);
            var mid = Worker(world, child).Cell;
            world = Restore(world, ResidentNeedTests.Save(world));
            AssertAttached(world, child, guardian);
            Assert.That(Worker(world, child).Cell, Is.EqualTo(mid));
            CheckMeal();
            Until(world, () => Escapes(world, child) == 1, "the loaded parent delivers the infant to safety", leak);
            Assert.That(Escapes(world, guardian), Is.EqualTo(1));
            Assert.That(Escapes(world, other), Is.Zero);
            Assert.That(Worker(world, child).Cell, Is.EqualTo(Worker(world, guardian).Cell));
            Assert.That(Concentration(world, Worker(world, child).Cell), Is.LessThanOrEqualTo(3));
            CheckMeal();

            void CheckMeal()
            {
                Assert.That(Worker(world, guardian).Bag.Count(Food), Is.EqualTo(1));
                Assert.That(world.Construction.Workforce.WorkerSnapshots.Sum(worker => worker.Bag.Count(Food)), Is.EqualTo(1));
                Assert.That(PantryUnits(world, false), Is.EqualTo(1));
                Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(Food)), Is.Zero);
                Assert.That(Read(world, child).Meals, Is.EqualTo(meals));
            }
        }

        private static void CheckReplacement(GridWorld world, string child, string first, EnvironmentStepInputs leak)
        {
            var waitingAt = Worker(world, child).Cell;
            Assert.That(world.Bodies.TryInjure(first, "brain", 12), Is.True);
            Assert.That(world.Bodies.TryReadVitals(first, out var vitals) && vitals.IsDowned, Is.True);
            string next = null;
            Until(world, () =>
            {
                Assert.That(Worker(world, child).Cell, Is.EqualTo(waitingAt));
                return world.Medicine.TryReadChildcare(child, out next, out var task) && next != first &&
                    (task == Approach || task == Carry);
            }, "the other parent takes over after the carrier collapses", leak);
            Assert.That(next, Is.EqualTo(first == ResidentPartnershipTests.First ? ResidentPartnershipTests.Second : ResidentPartnershipTests.First));
            Until(world, () => Escapes(world, child) > 0, "the replacement guardian reaches refuge", leak);
            Assert.That(Escapes(world, child), Is.EqualTo(1));
            Assert.That(Escapes(world, next), Is.EqualTo(1));
            Assert.That(Escapes(world, first), Is.Zero);
        }

        private static void AssertAttached(GridWorld world, string child, string guardian)
        {
            Assert.That(IsCare(world, child, Carry, out var actual), Is.True);
            Assert.That(actual, Is.EqualTo(guardian));
            Assert.That(Worker(world, child).Cell, Is.EqualTo(Worker(world, guardian).Cell));
            Assert.That(world.Bodies.AutonomyOf(child) & ResidentAutonomy.Move, Is.EqualTo(ResidentAutonomy.None));
        }

        private static bool IsCare(GridWorld world, string child, string expected, out string guardian) =>
            world.Medicine.TryReadChildcare(child, out guardian, out var task) && task == expected;

        private static int Escapes(GridWorld world, string id) => world.Residents.GetRecentActivity(id)
            .Where(record => record.Description.Contains("보호자 동반 대피")).Sum(record => record.Count);

        private static int PantryUnits(GridWorld world, bool available)
        {
            var stock = world.Construction.SupplySnapshots.Single(s => s.Id == Pantry).Inventory;
            return available ? stock.Available(Food) : stock.Count(Food);
        }

        private static EnvironmentStepInputs StartLeak(GridWorld world, CellCoord origin)
        {
            var sources = new List<EnvironmentSource>();
            for (int x = 0; x < world.Grid.Width; x++)
            {
                var cell = new CellCoord(x, origin.Y);
                if (x >= origin.X - 2 && x <= origin.X + 3)
                {
                    float initial = cell == origin ? 24 : 7;
                    Assert.That(world.Environment.TryAddDebugValue(Gas, cell, initial, out _, out var why), Is.True, why);
                    sources.Add(new EnvironmentSource(cell, Gas, cell == origin ? 4 : 1));
                }
                else sources.Add(new EnvironmentSource(cell, EnvironmentChannels.Ventilation, 100));
            }
            Assert.That(Concentration(world, origin), Is.GreaterThan(10));
            return new EnvironmentStepInputs(20, 70, sources.ToArray());
        }

        private static float Concentration(GridWorld world, CellCoord cell)
        {
            Assert.That(world.Environment.Query.TryGetValue(Gas, cell, out var value), Is.True);
            return value;
        }

        private static GridWorldSaveData SceneForGame(GridWorld world, string child)
        {
            var save = ResidentNeedTests.Save(world);
            FillNeeds(save);
            save.residents.clock = 18;
            foreach (var row in save.residents.actors.Where(r => r.id == child || r.id == Friend))
                row.needs.Single(n => n.id == "need:fun").value = .40;
            return save;
        }

        private static void FillNeeds(GridWorldSaveData save)
        {
            foreach (var row in save.residents.actors)
                foreach (var need in row.needs) need.value = 1;
        }

        private static void SetSocial(GridWorldSaveData save, string id, double experience)
        {
            var rows = save.actorPractice.ToList();
            var row = rows.SingleOrDefault(r => r.actorId == id);
            if (row == null)
            {
                row = new SavedActorPractice { actorId = id, proficiencies = Array.Empty<SavedWorkProficiency>() };
                rows.Add(row);
            }
            row.proficiencies = row.proficiencies.Where(skill => skill.id != Social)
                .Append(new SavedWorkProficiency { id = Social, experience = experience }).ToArray();
            save.actorPractice = rows.ToArray();
        }

        private static bool PlayRoles(GridWorld world, string child, ResidentPlayRole first, ResidentPlayRole second)
        {
            var a = world.Residents.ReadPlayRole(child);
            var b = world.Residents.ReadPlayRole(Friend);
            return (a == first && b == second) || (a == second && b == first);
        }

        private static void CheckPair(GridWorld world, string child)
        {
            Assert.That(Read(world, child).PartnerId, Is.EqualTo(Friend));
            Assert.That(Read(world, Friend).PartnerId, Is.EqualTo(child));
        }

        private static void CheckLearning(GridWorld world, string child, int games, double first, double second)
        {
            foreach (var (id, amount) in new[] { (child, first), (Friend, second) })
            {
                Assert.That(Games(world, id), Is.EqualTo(games), id);
                Assert.That(world.TryReadProficiency(id, Social, out double xp), Is.True, id);
                Assert.That(xp, Is.EqualTo(amount).Within(1e-8), id);
            }
        }

        private static int Games(GridWorld world, string id) => Read(world, id).PlaySessions;
        private static ResidentSnapshot Read(GridWorld world, string id)
        {
            Assert.That(world.Residents.TryRead(id, out var result), Is.True, id);
            return result;
        }
        private static ConstructionWorkerSnapshot Worker(GridWorld world, string id)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out var result), Is.True, id);
            return result;
        }
        private static GridWorld Restore(GridWorld scene, GridWorldSaveData save)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, scene, out var world, out var reason), Is.True, reason);
            return world;
        }
        private static void Until(GridWorld world, Func<bool> done, string reason, EnvironmentStepInputs inputs = null)
        {
            for (int i = 0; i < 800 && !done(); i++) world.Tick(.1, inputs ?? Air);
            Assert.That(done(), Is.True, reason);
        }
    }
}
