using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RestaurantContractTests
    {
        private const string Kitchen = "kitchen", Table = "dining-table", Cook = ResidentNeedTests.Person;
        private const string Stew = "stew", Ration = "ration-plate", Food = "survival:preserved_food", Water = "drinking-water";
        private const string OtherGuest = "other-table-guest";
        private const int KitchenX = 4, TableX = 16;
        private static readonly CellCoord Entry = new CellCoord(19, 0);
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static void Verify()
        {
            CookEligibilityTracksEnrollmentAndLiveAssignments();
            AReservedMealSurvivesCookingDeliveryAndPaymentAcrossReload();
            EvacuationReleasesRawIngredientsOrDropsThePreparedMeal(false);
            EvacuationReleasesRawIngredientsOrDropsThePreparedMeal(true);
            ChangingCooksKeepsTheDishWithItsLastCarrier(false);
            ChangingCooksKeepsTheDishWithItsLastCarrier(true);
            DisplacedDishWaitsForSpaceAcrossReload();
        }

        [Test]
        public static void CookEligibilityTracksEnrollmentAndLiveAssignments()
        {
            var world = Restaurant();
            var shops = world.Shops;
            const string annex = "annex", relief = "relief", checkout = "checkout";
            Assert.That(world.Facilities.TryPlaceForSetup(annex, "restaurant-kitchen", new CellCoord(8, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup(checkout, "shop-checkout", new CellCoord(12, 0), 0, out error), Is.True, error);
            Assert.That(shops.CanAssignCook(annex, Cook), Is.False);
            Assert.That(shops.TryAssignCook(annex, Cook), Is.False);
            Assert.That(world.Construction.Workforce.TryAdd(relief, Entry, 4), Is.True);
            Assert.That(shops.CanAssignCook(annex, relief), Is.False);
            Assert.That(world.Residents.TryEnroll(relief), Is.True);
            Assert.That(shops.CanAssignCook(Kitchen, relief), Is.False);
            Assert.That(shops.CanAssignCook(annex, relief), Is.True);
            Assert.That(shops.TryAssignCashier(checkout, relief), Is.True);
            Assert.That(shops.CanAssignCook(annex, relief), Is.False);
            Assert.That(shops.TryAssignCook(annex, relief), Is.False);

            Assert.That(world.TryRemove(checkout, out _, out _), Is.True);
            Assert.That(shops.CanAssignCook(annex, relief), Is.True);
            Assert.That(shops.TryAssignCook(annex, relief), Is.True);
            Assert.That(shops.TryReadCook(annex, out var assigned), Is.True);
            Assert.That(assigned, Is.EqualTo(relief));
        }

        [Test]
        public static void AReservedMealSurvivesCookingDeliveryAndPaymentAcrossReload()
        {
            var world = Restaurant("Stew", 2);
            Assert.That(world.Shops.Menus(Kitchen).Select(menu => menu.Id), Does.Contain(Stew));
            Assert.That(world.Shops.Menus(Kitchen).Select(menu => menu.Id), Does.Contain(Ration));
            Assert.That(world.Shops.MenuPrice(Kitchen, Stew), Is.Zero);
            Assert.That(world.Shops.MenuPrice(Kitchen, Ration), Is.Zero);
            Assert.That(world.Shops.TrySetMenuPrice(Table, Stew, 5), Is.False);
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, "missing-menu", 5), Is.False);
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Stew, 7), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Ration, 3), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Stew, -1), Is.False);
            Assert.That(world.Shops.MenuPrice(Kitchen, Stew), Is.EqualTo(7));
            long seating = world.Facilities.StockAndSeatingRevision;
            Assert.That(world.Facilities.TryReserveSeat(Table, OtherGuest, out var otherSeat), Is.True);
            Assert.That(world.Facilities.StockAndSeatingRevision, Is.GreaterThan(seating));
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 2), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 10, Kitchen, Stew), Is.False, "The kitchen has no water.");
            Assert.That(Read(world, Kitchen).Inventory.Available(Food), Is.EqualTo(2));
            Assert.That(Read(world, Table).OccupiedSeats, Is.EqualTo(1));
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Water, 1), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 6, Kitchen, Stew), Is.False, "The guest cannot pay the listed price.");
            var divider = new BoundaryCoord(10, 0, BoundaryAxis.Vertical);
            var partition = new List<BoundaryEdit>();
            for (int y = 0; y < world.Grid.Height; y++)
                partition.Add(new BoundaryEdit(new BoundaryCoord(divider.X, y, BoundaryAxis.Vertical), new CellBoundary(y == 0 ? BoundaryKind.OpenDoor : BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(partition, out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Shops.TryAdmitDiner(Entry, 10, Kitchen, Stew), Is.False, "A walkable table in another room cannot serve this kitchen.");
            Assert.That(world.TryChangeBoundaries(partition.Select(edit => new BoundaryEdit(edit.Edge, new CellBoundary(BoundaryKind.Open))).ToArray(), out _, out failure), Is.True, failure.ToString());
            Assert.That(world.Shops.TotalAdmitted, Is.Zero);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 10, Kitchen, Stew), Is.True);
            var guest = world.Shops.Customers.Single();
            Assert.That(guest.KitchenId, Is.EqualTo(Kitchen));
            Assert.That(guest.TableId, Is.EqualTo(Read(world, Table).Definition.DiningStationId(Table)));
            Assert.That(guest.MenuId, Is.EqualTo(Stew));
            Assert.That(Read(world, Table).OccupiedSeats, Is.EqualTo(2));
            Assert.That(Read(world, Table).SeatHolder(otherSeat), Is.EqualTo(OtherGuest));
            Assert.That(world.Shops.TryAdmitDiner(Entry, 10, Kitchen, Ration), Is.False, "Both dining seats have owners.");
            Assert.That(world.Facilities.TryReleaseSeat(Table, OtherGuest), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 10, Kitchen, Stew), Is.False, "Another guest already holds the last water.");
            Assert.That(Read(world, Table).OccupiedSeats, Is.EqualTo(1));
            Assert.That(world.Facilities.TryReserveSeat(Table, OtherGuest, out otherSeat), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Stew, 11), Is.True);
            world = Reload(world);
            Assert.That(world.Shops.MenuPrice(Kitchen, Stew), Is.EqualTo(11));
            Assert.That(world.Shops.MenuPrice(Kitchen, Ration), Is.EqualTo(3));
            Assert.That(Read(world, Kitchen).Inventory.Count(Water), Is.EqualTo(1));
            Assert.That(Read(world, Kitchen).Inventory.Available(Water), Is.Zero);
            Assert.That(Read(world, Kitchen).Inventory.Available(Food), Is.EqualTo(1));
            Assert.That(Read(world, Table).SeatHolder(otherSeat), Is.EqualTo(OtherGuest));
            Assert.That(Read(world, Table).OccupiedSeats, Is.EqualTo(2));
            Until(world, () => world.Shops.Customers[0].MealPrepared, "The cook must reach the kitchen and prepare the reserved meal.");
            Assert.That(Math.Abs(CookCell(world).X - KitchenX), Is.LessThanOrEqualTo(1));
            Assert.That(Read(world, Kitchen).Inventory.Count(Food), Is.EqualTo(1));
            Assert.That(Read(world, Kitchen).Inventory.Count(Water), Is.Zero);
            Until(world, () => CookCell(world).X >= 9, "The cook must physically carry the stew toward its table.");
            Assert.That(world.Shops.Customers[0].Phase, Is.EqualTo(ShopPhase.AwaitingMeal));
            Assert.That(world.Shops.Revenue, Is.Zero);
            var seatedGuest=world.Shops.Customers[0];
            var seatedTable=Read(world,Table);
            int ownedSlot=Enumerable.Range(0,seatedTable.Definition.Seats).Single(slot=>seatedTable.SeatHolder(slot)==seatedGuest.DiningSeatOwner);
            Assert.That(seatedTable.TryReadSeatPosition(ownedSlot,out var seatedCell,out _),Is.True);
            Assert.That(seatedGuest.Cell,Is.EqualTo(seatedCell),"Awaiting meal starts at the owned seat cell.");
            world = Reload(world);
            Assert.That(world.Shops.Customers[0].MealPrepared, Is.True);
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(10));
            Until(world, () => world.Shops.Customers[0].Phase == ShopPhase.Eating, "The diner must receive the stew at the table.");
            Assert.That(Math.Abs(CookCell(world).X - TableX), Is.LessThanOrEqualTo(1));
            Assert.That(Math.Abs(world.Shops.Customers[0].Cell.X - TableX), Is.LessThanOrEqualTo(1));
            Assert.That(world.Shops.Revenue, Is.Zero);
            Until(world, () => world.Shops.CompletedSales == 1, "The diner must finish eating and pay the admission price.");
            Assert.That(world.Shops.Revenue, Is.EqualTo(7));
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(3));
            Assert.That(world.Patrons.TryRead(guest.CharacterId, out var diner), Is.True);
            Assert.That(diner.FavoriteItemId, Is.EqualTo(Stew));
            Assert.That(diner.Favor, Is.EqualTo(3));
            Assert.That(world.Residents.AffinityBetween(guest.CharacterId, Cook), Is.EqualTo(1));
            Until(world, () => world.Shops.TotalExited == 1, "The paid diner must leave.");
            Assert.That(Read(world, Table).OccupiedSeats, Is.EqualTo(1));
            Assert.That(Read(world, Table).SeatHolder(otherSeat), Is.EqualTo(OtherGuest));

            var entranceDoor = new BoundaryCoord(world.Grid.Width, Entry.Y, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(entranceDoor, world.Grid.GetBoundary(entranceDoor).WithDoorOpen(true), out _, out _), Is.True,
                "This meal contract supplies the open exterior entrance required by WorldEntrance.");
            Assert.That(world.Shops.TryAdmit(Entry, 3), Is.True, "A normal visitor should order the affordable listed meal.");
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Ration, 0), Is.True);
            Until(world, () => world.Shops.TotalExited == 2, "The accepted ration order must finish after the menu is disabled.");
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(2));
            Assert.That(world.Shops.Revenue, Is.EqualTo(10));
            var journal = world.Residents.GetRecentActivity(Cook);
            Assert.That(journal.Where(row => row.KindId == "journal:checkout").Sum(row => row.Count), Is.EqualTo(2));
            Assert.That(journal.Where(row => row.KindId == "journal:facility-use" && row.Description.Contains("주방 / ")).Sum(row => row.Count), Is.EqualTo(2));
            Assert.That(Read(world, Kitchen).Inventory.Count(Food), Is.Zero);
            Assert.That(Read(world, Table).OccupiedSeats, Is.EqualTo(1));
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 1), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 3, Kitchen, Ration), Is.False);
            Assert.That(Read(world, Kitchen).Inventory.Available(Food), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void EvacuationReleasesRawIngredientsOrDropsThePreparedMeal(bool prepared)
        {
            var world = Restaurant();
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Ration, 3), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 1), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 10, Kitchen, Ration), Is.True);
            if (prepared)
                Until(world, () => world.Shops.Customers[0].MealPrepared && CookCell(world).X >= 9,
                    "Evacuate while the prepared meal is being carried between the kitchen and the table.");
            var carrierCell = CookCell(world);
            world.Shops.BeginEvacuation();
            Assert.That(world.Shops.TryAdmitDiner(Entry, 10, Kitchen, Ration), Is.False);
            Until(world, () => world.Shops.TotalExited == 1, "The interrupted diner must release its seat and evacuate.");
            world = Reload(world);
            Assert.That(Read(world, Table).OccupiedSeats, Is.Zero);
            Assert.That(world.Shops.Customers, Is.Empty);
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(Read(world, Kitchen).Inventory.Available(Food), Is.EqualTo(prepared ? 0 : 1));
            var piles = world.Construction.Ground.PileSnapshots;
            Assert.That(piles.Sum(pile => pile.Inventory.Count(Ration)), Is.EqualTo(prepared ? 1 : 0));
            if (prepared)
                Assert.That(piles.Any(pile => pile.Cell == carrierCell && pile.Inventory.Count(Ration) == 1), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void ChangingCooksKeepsTheDishWithItsLastCarrier(bool served)
        {
            var world = Restaurant();
            OrderRation(world);
            Until(world, () => world.Shops.Customers[0].MealPrepared &&
                world.Shops.Customers[0].Phase == (served ? ShopPhase.Eating : ShopPhase.AwaitingMeal), "Expected dish custody.");
            var originalCarrier = CookCell(world);
            var guest = world.Shops.Customers.Single();
            Assert.That(world.Construction.Workforce.TryAdd("relief", Entry, 4), Is.True);
            Assert.That(world.Residents.TryEnroll("relief"), Is.True);
            Assert.That(world.Residents.TryUnenroll(Cook), Is.True);
            Assert.That(world.Shops.TryAssignCook(Kitchen, "relief"), Is.True);
            world = Reload(world);
            if (served)
            {
                Until(world, () => world.Shops.CompletedSales == 1, "A served meal can finish after the shift changes.");
                Assert.That(world.Shops.Revenue, Is.EqualTo(3));
                Assert.That(world.TryRecruitCharacter(guest.CharacterId), Is.True);
                Assert.That(world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Ration)), Is.Zero);
                Assert.That(world.Residents.GetRecentActivity(Cook).Where(e => e.KindId == "journal:checkout").Sum(e => e.Count), Is.EqualTo(1));
            }
            else
            {
                Assert.That(world.TryRecruitCharacter(guest.CharacterId), Is.False);
                world.Shops.BeginEvacuation();
                Until(world, () => world.Shops.TotalExited == 1, "An interrupted diner must leave with the dish returned.");
                Assert.That(world.Construction.Ground.ReadPilesAt(originalCarrier).Sum(p => p.Inventory.Count(Ration)), Is.EqualTo(1));
                Assert.That(world.Construction.Ground.ReadPilesAt(Entry).Sum(p => p.Inventory.Count(Ration)), Is.Zero);
                Assert.That(world.Shops.CompletedSales, Is.Zero);
            }
        }

        [Test]
        public static void DisplacedDishWaitsForSpaceAcrossReload()
        {
            var world = Restaurant();
            OrderRation(world);
            Until(world, () => world.Shops.Customers[0].Phase == ShopPhase.Eating, "Expected served dish.");
            var seat = world.Shops.Customers[0].Cell;
            Assert.That(world.Construction.Ground.TryDrop(seat, Ration, int.MaxValue), Is.True);
            Assert.That(world.TryRemove(Kitchen, out _, out _), Is.True);
            world = Reload(world);
            Assert.That(Read(world, Table).OccupiedSeats, Is.Zero);
            Assert.That(ResidentNeedTests.Save(world).shops.pendingMealDrops.Single().customer, Is.True);
            var fullCounter = ResidentNeedTests.Save(world);
            fullCounter.shops.totalExited++;
            fullCounter.shops.totalAdmitted++;
            fullCounter.shops.returnedUnits = int.MaxValue;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(fullCounter, world, out var nearLimit, out var failure), Is.True, failure);
            world = nearLimit;
            const long afterReturn = (long)int.MaxValue + 1;
            Assert.That(world.Construction.TryAddSupply("depot", new CellCoord(10, 0), 8, out var error), Is.True, error);
            Assert.That(world.Construction.Workforce.TryAdd("hauler", new CellCoord(11, 0), 4), Is.True);
            Until(world, () => world.Shops.ReturnedUnits == afterReturn, "Freeing ground space must finish the pending return.");
            Assert.That(ResidentNeedTests.Save(world).shops.pendingMealDrops, Is.Empty);
            Assert.That(Reload(world).Shops.ReturnedUnits, Is.EqualTo(afterReturn));
            Assert.That(world.Shops.Revenue, Is.Zero);
        }

        private static void OrderRation(GridWorld world)
        {
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Ration, 3), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 1), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 10, Kitchen, Ration), Is.True);
        }

        internal static GridWorld Restaurant(string favoriteAsset = null, float bonus = 0)
        {
            var world = PatronageTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, favoriteAsset: favoriteAsset, favoriteBonus: bonus, height: 3);
            var shell = new List<BoundaryEdit>();
            for (int x = 0; x < world.Grid.Width; x++)
                shell.Add(new BoundaryEdit(new BoundaryCoord(x, world.Grid.Height, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            foreach (int x in new[] { 0, world.Grid.Width })
                for (int y = 0; y < world.Grid.Height; y++)
                    shell.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Vertical), new CellBoundary(x == world.Grid.Width && y == 0 ? BoundaryKind.OpenDoor : BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(shell, out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Facilities.TryPlaceForSetup(Kitchen, "restaurant-kitchen", new CellCoord(KitchenX, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup(Table, "table", new CellCoord(TableX, 0), 0, out error), Is.True, error);
            Assert.That(world.Shops.TryAssignCook(Table, Cook), Is.False);
            Assert.That(world.Shops.TryAssignCook(Kitchen, "missing-cook"), Is.False);
            Assert.That(world.Shops.TryAssignCook(Kitchen, Cook), Is.True);
            return world;
        }

        private static FacilitySnapshot Read(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var facility), Is.True, id);
            return facility;
        }

        private static CellCoord CookCell(GridWorld world)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(Cook, out var worker), Is.True);
            return worker.Cell;
        }

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        private static void Until(GridWorld world, Func<bool> observed, string message)
        {
            for (int step = 0; step < 1200 && !observed(); step++) world.Tick(.1, Ambient);
            Assert.That(observed(), Is.True, message);
        }
    }
}
