using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class DerivedActionTests
    {
        private const string Staff = ResidentNeedTests.Person;
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static CellCoord At(int x) => new(x, 0);

        public static void Verify()
        {
            ANewOreLoadUsesAvailableMass(true);
            ANewOreLoadUsesAvailableMass(false);
            TheWorkingCookSetsTheRateOfTheReservedMeal();
            TheServingCashierSetsTheRateOfTheSale();
            AnInjuredScoutCommitsItsOwnStrikeOrLoad(false);
            AnInjuredScoutCommitsItsOwnStrikeOrLoad(true);
        }

        private static GridWorld CatalogWorld() => AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
            "Assets/Settings/World/SandboxContent/WorldCatalog.asset").CreateWorld(20, 1, new CellData(TerrainKind.Ground, CellArea.Interior));

        private static GridWorld StaffedWorld() => PatronageTests.World(routine =>
        {
            ResidentNeedTests.HoldNeedsAtFraction(routine);
            routine.FindProperty("workSeconds").floatValue = 120;
            routine.FindProperty("freeSeconds").floatValue = 0;
        });

        private static void Until(GridWorld world, Func<bool> done)
        {
            for (int step = 0; step < 1200 && !done(); step++) world.Tick(.1, Air);
            Assert.That(done(), Is.True);
        }

        private static void Place(GridWorld world, string id, string type, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, type, At(x), 0, out var error), Is.True, error);

        private static double InjuredRate(GridWorld world, string id, string bodyPart, int damage, string formula)
        {
            Assert.That(world.Bodies.TryInjure(id, bodyPart, damage), Is.True);
            Assert.That(world.TryReadPerformance(id, formula, out var rate), Is.True);
            Assert.That(rate, Is.GreaterThan(0).And.LessThan(1));
            return rate;
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void ANewOreLoadUsesAvailableMass(bool injured)
        {
            var world = CatalogWorld();
            var jobs = world.Construction;
            Assert.That(jobs.TryAddSupply("store", At(12), 10, out var error), Is.True, error);
            Assert.That(jobs.Ground.TryDrop(At(3), "ore", 3), Is.True);
            Assert.That(jobs.Workforce.TryAdd("carrier", At(2), 4), Is.True);
            double rate = injured ? InjuredRate(world, "carrier", "arm:left", 22, "performance:survival:haul-capacity") : 1;
            int count = (int)(4000 * rate) / 2000;
            Assert.That(count, Is.EqualTo(injured ? 1 : 2));
            Until(world, () => jobs.Workforce.WorkerSnapshots[0].Bag.Total > 0);
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.Count("ore"), Is.EqualTo(count));
            Assert.That(jobs.Ground.PileSnapshots.Single().Inventory.Count("ore"), Is.EqualTo(3 - count));
            Until(world, () => jobs.SupplySnapshots.Single().Inventory.Count("ore") == 3);
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.Total, Is.Zero);
        }

        [Test]
        public static void TheWorkingCookSetsTheRateOfTheReservedMeal()
        {
            const string food = "survival:preserved_food", menu = "ration-plate";
            var world = StaffedWorld();
            var shell = new List<BoundaryEdit>();
            for (int x = 0; x < world.Grid.Width; x++)
                shell.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            foreach (int x in new[] { 0, world.Grid.Width })
                shell.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(shell, out _, out var failure), Is.True, failure.ToString());
            Place(world, "kitchen", "restaurant-kitchen", 4);
            Place(world, "dining", "table", 16);
            Assert.That(world.Shops.TryAssignCook("kitchen", Staff), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice("kitchen", menu, 3), Is.True);
            Assert.That(world.Facilities.TryDepositItem("kitchen", food, 1), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(At(19), 10, "kitchen", menu), Is.True);
            double Cooking() => GridWorldPersistence.CaptureForSceneReload(world).shops.orders.Single().cooking;
            Until(world, () => Cooking() > 0);
            double before = Cooking();
            world.Tick(.1, Air);
            double healthy = Cooking() - before;
            Assert.That(healthy, Is.EqualTo(.1).Within(1e-8));
            double rate = InjuredRate(world, Staff, "hand:left", 12, "performance:work:cook:speed");
            before = Cooking();
            world.Tick(.1, Air);
            Assert.That(Cooking() - before, Is.EqualTo(healthy * rate).Within(1e-8));
            Until(world, () => world.Shops.CompletedSales == 1);
            Assert.That(world.Shops.Revenue, Is.EqualTo(3));
            Assert.That(world.Facilities.TryGetSnapshot("kitchen", out var kitchen), Is.True);
            Assert.That(kitchen.Inventory.Count(food), Is.Zero);
            Assert.That(world.Residents.GetRecentActivity(Staff).Count(e =>
                e.KindId == "journal:facility-use" && e.Description.Contains(menu)), Is.EqualTo(1));
        }

        [Test]
        public static void TheServingCashierSetsTheRateOfTheSale()
        {
            var world = StaffedWorld();
            Place(world, "shelf", "shop-shelf", 3);
            Place(world, "till", "shop-checkout", 12);
            Assert.That(world.Facilities.TryDepositItem("shelf", "drinking-water", 1), Is.True);
            Assert.That(world.Shops.TryAssignCashier("till", Staff), Is.True);
            Assert.That(world.Shops.TryAdmit(At(0), 10), Is.True);
            Until(world, () => world.Shops.Customers.Single().Phase == ShopPhase.Paying);
            double progress = world.Shops.Customers.Single().Progress;
            world.Tick(.1, Air);
            double healthy = world.Shops.Customers.Single().Progress - progress;
            Assert.That(healthy, Is.Positive);
            double rate = InjuredRate(world, Staff, "brain", 3, "performance:work:reception:speed");
            progress = world.Shops.Customers.Single().Progress;
            world.Tick(.1, Air);
            Assert.That(world.Shops.Customers.Single().Progress - progress, Is.EqualTo(healthy * rate).Within(1e-6));
            Until(world, () => world.Shops.CompletedSales == 1);
            Assert.That(world.Shops.Revenue, Is.EqualTo(3));
            Assert.That(world.Residents.GetRecentActivity(Staff).Count(e => e.KindId == "journal:checkout"), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void AnInjuredScoutCommitsItsOwnStrikeOrLoad(bool plunder)
        {
            var world = CatalogWorld();
            Place(world, "target", plunder ? "warehouse" : "dungeon-core", 6);
            if (plunder) Assert.That(world.Facilities.TryDepositItem("target", "wood", 3), Is.True);
            Assert.That(world.Defense.TryAnnounceRaid(plunder ? "warehouse-raid" : "core-siege", "target", out var notice), Is.True);
            Assert.That(world.Defense.TrySendRaider(notice, "invader:scout", At(5)), Is.True);
            string actor = world.Defense.ReadInvader(0).CharacterId;
            double rate = InjuredRate(world, actor, "arm:left", 22, plunder ?
                "performance:survival:haul-capacity" : "performance:combat:melee-power");
            Until(world, () => plunder ? world.Defense.LootTaken > 0 : world.Defense.CoreStrikes > 0);
            Assert.That(world.Facilities.TryGetSnapshot("target", out var target), Is.True);
            if (plunder)
            {
                int taken = (int)(2 * rate);
                Assert.That(taken, Is.EqualTo(1));
                Assert.That(world.Defense.ReadInvader(0).CargoUnits, Is.EqualTo(taken));
                Assert.That(target.Inventory.Count("wood"), Is.EqualTo(3 - taken));
            }
            else
            {
                int damage = (int)Math.Round(10 * rate);
                Assert.That(damage, Is.LessThan(10));
                Assert.That(target.CoreHealth, Is.EqualTo(30 - damage));
            }
        }
    }
}
