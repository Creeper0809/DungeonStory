using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ShopTransactionTests
    {
        private const string Cashier = ResidentNeedTests.Person;
        private const string Shelf = "shelf", Checkout = "checkout", Water = "drinking-water";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static readonly CellCoord Entrance = new CellCoord(0, 0);

        public static void Verify()
        {
            PatronageTests.ReturningPatronKeepsIdentityAndDecidesOncePerVisit();
            NavigationRoutesTests.SharedRoutesPreserveDirectedLinksAndTerrainEntryCost();
            PortalTravelKeepsTheCustomerAtTheEntranceUntilArrival();
            ACheckoutResumesWithoutTakingStockOrPaymentTwice();
            RebuiltCheckoutStartsWithNoSalesAfterFileReload();
            QueueOrderAndMultipleBasketLinesSurviveReload();
            EvacuationKeepsUnpaidGoodsAndRejectsArrivalsAfterReload();
            LegacyWorldsStartWithoutCustomers();
            CashierRoomTests.Verify();
            RoomShopTests.Verify();
            LegacyShopMigrationTests.Verify();
        }

        private static GridWorld OpenShop(int stock, string favoriteAsset = null, float bonus = 0)
        {
            var world = PatronageTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, favoriteAsset: favoriteAsset, favoriteBonus: bonus);
            Assert.That(world.Facilities.TryPlaceForSetup(Shelf, "shop-shelf", new CellCoord(3, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup(Checkout, "shop-checkout", new CellCoord(12, 0), 0, out error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(Shelf, Water, stock), Is.True);
            Assert.That(world.Shops.TryAssignCashier(Shelf, Cashier), Is.False);
            Assert.That(world.Shops.TryAssignCashier(Checkout, "missing resident"), Is.False);
            Assert.That(world.Shops.TryAssignCashier(Checkout, Cashier), Is.True);
            return world;
        }

        private static int Stock(GridWorld world)
        {
            Assert.That(world.Facilities.TryGetSnapshot(Shelf, out var shelf), Is.True);
            return shelf.Inventory.Count(Water);
        }

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored,
                out var error), Is.True, error);
            return restored;
        }

        private static void RemoveModernAppearanceFromLegacyFixture(GridWorldSaveData saved)
        {
            // v17/v25 infer biological sex from the historical actor ID. A modern,
            // randomly sexed form cannot be copied into that older fixture format.
            // Omit the later appearance record so its default form is reconstructed;
            // retain the actual body health, inventory and customer/service records.
            foreach(var worker in saved.construction.workers)if(worker.body!=null)worker.body.appearance=null;
            foreach(var actor in saved.otherActors ?? Array.Empty<SavedWorldActor>())if(actor.body!=null)actor.body.appearance=null;
            if(saved.visitingBodies!=null)foreach(var visitor in saved.visitingBodies)if(visitor.body!=null)visitor.body.appearance=null;
        }

        private static void AdvanceUntil(GridWorld world, Func<bool> observed, string expectation)
        {
            for (int step = 0; step < 1200 && !observed(); step++) world.Tick(.1, Ambient);
            Assert.That(observed(), Is.True, expectation);
        }

        [Test]
        public static void PortalTravelKeepsTheCustomerAtTheEntranceUntilArrival()
        {
            var world = OpenShop(1);
            var arrival = new CellCoord(2, 0);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("shop-portal",
                Entrance, arrival, TraversalKind.Portal, 20), out _), Is.True);
            Assert.That(world.Shops.TryAdmit(Entrance, 10, 1), Is.True);
            world.Tick(.1, Ambient);
            var customer = world.Shops.Customers.Single();
            Assert.That(customer.NextCell, Is.EqualTo(arrival));
            Assert.That(customer.Cell, Is.EqualTo(Entrance));
            Assert.That(customer.TravelFraction, Is.Zero);
            world.Tick(.11, Ambient);
            Assert.That(world.Shops.Customers.Single().Cell, Is.EqualTo(arrival));
        }

        [Test]
        public static void RebuiltCheckoutStartsWithNoSalesAfterFileReload()
        {
            var world = OpenShop(1);
            Assert.That(world.Shops.TryAdmit(Entrance, 10), Is.True);
            AdvanceUntil(world, () => world.Shops.TotalExited == 1, "Customer must finish the sale and leave.");
            Assert.That(world.Shops.TryReadShopRoom(Checkout, out var previous), Is.True);
            Assert.That(previous.CompletedSales, Is.EqualTo(1));
            Assert.That(previous.Revenue, Is.EqualTo(3));

            Assert.That(world.TryRemove(Checkout, out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Facilities.TryPlaceForSetup(Checkout, "shop-checkout", new CellCoord(12, 0), 0, out var error), Is.True, error);
            Assert.That(world.Shops.TryReadShopRoom(Checkout, out var rebuilt), Is.True);
            Assert.That(rebuilt.CompletedSales, Is.Zero);
            Assert.That(rebuilt.Revenue, Is.Zero);

            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".grid.gz");
            try
            {
                GridSandboxSaveFile.Write(path, new GridSandboxSaveData { version = 2, world = GridWorldPersistence.Capture(world) });
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridSandboxSaveFile.Read(path).world, world,
                    out var restored, out error), Is.True, error);
                Assert.That(restored.Shops.TryReadShopRoom(Checkout, out var loaded), Is.True);
                Assert.That(loaded.CompletedSales, Is.Zero);
                Assert.That(loaded.Revenue, Is.Zero);
                Assert.That(restored.Shops.CompletedSales, Is.EqualTo(1));
                Assert.That(restored.Shops.Revenue, Is.EqualTo(3));
            }
            finally { File.Delete(path); }
        }

        [Test]
        public static void ACheckoutResumesWithoutTakingStockOrPaymentTwice()
        {
            var world = OpenShop(2);
            Assert.That(world.Shops.TryAdmit(Entrance, 10), Is.True);
            AdvanceUntil(world, () => world.Shops.Customers.Count == 1 && world.Shops.Customers[0].Phase == ShopPhase.Paying,
                "Customer must reach the staffed checkout carrying the chosen product.");
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(10));
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(Stock(world), Is.EqualTo(1));
            AdvanceUntil(world, () => world.Shops.Customers[0].Progress > .2f, "Cashier must start processing the payment.");
            var partial = world.Shops.Customers[0].Progress;
            var broken = ResidentNeedTests.Save(world);
            broken.shops.customers[0].basket[0].unitPrice = -1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(broken, world, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
            world = Reload(world);
            Assert.That(world.Shops.Customers[0].Phase, Is.EqualTo(ShopPhase.Paying));
            Assert.That(world.Shops.Customers[0].Progress, Is.EqualTo(partial).Within(1e-5));
            Assert.That(world.Shops.Customers[0].BasketUnits, Is.EqualTo(1));
            AdvanceUntil(world, () => world.Shops.CompletedSales == 1, "Cashier must finish this checkout.");
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(7));
            Assert.That(world.Shops.Customers[0].BasketUnits, Is.Zero);
            Assert.That(world.Shops.Revenue, Is.EqualTo(3));
            world = Reload(world);
            var recruited = Reload(world);
            var buyer = recruited.Shops.Customers.Single();
            var incomplete = ResidentNeedTests.Save(world);
            incomplete.shops.customers.Single().boughtItems = Array.Empty<string>();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(incomplete, world, out var damaged, out _), Is.False);
            Assert.That(damaged, Is.Null);
            var legacySave = CharacterRecruitmentTests.SaveAsV25(world);
            RemoveModernAppearanceFromLegacyFixture(legacySave);
            legacySave.shops.customers.Single().boughtItems = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacySave, world, out var legacy, out var legacyError), Is.True,
                legacyError + "\nlegacy visitors=" + string.Join(",", legacySave.residents.visitors.Select(row => row.id + ":" + row.allegiance)) +
                "\nactive customers=" + string.Join(",", legacySave.shops.customers.Select(row => row.characterId + ":" + row.phase + "@" + row.cell.Coordinate)) +
                "\nother actors=" + string.Join(",", legacySave.otherActors.Select(row => row.id + "@" + row.cell.Coordinate)) +
                "\naway actors=" + string.Join(",", legacySave.awayBodies.Select(row => row.id)));
            legacy = Reload(legacy);
            Assert.That(legacy.Shops.Customers.Single().PurchasedUnits, Is.EqualTo(1));
            Assert.That(legacy.TryRecruitCharacter(buyer.CharacterId), Is.False, "Earlier saves carry no invitation.");
            AdvanceUntil(legacy, () => legacy.Shops.TotalExited == 1, "The legacy customer should leave with its original purchase count.");
            Assert.That(legacy.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Water)), Is.Zero);
            var blocked = Reload(recruited);
            Assert.That(blocked.Construction.Ground.TryDrop(buyer.Cell, Water, int.MaxValue), Is.True);
            Assert.That(blocked.TryRecruitCharacter(buyer.CharacterId), Is.False);
            Assert.That(blocked.Shops.Customers.Single().PurchasedUnits, Is.EqualTo(1));
            Assert.That(recruited.TryRecruitCharacter(buyer.CharacterId), Is.True);
            Assert.That(recruited.TryRecruitCharacter(buyer.CharacterId), Is.False);
            recruited = Reload(recruited);
            Assert.That(recruited.Construction.Ground.ReadPilesAt(buyer.Cell).Sum(p => p.Inventory.Count(Water)), Is.EqualTo(1));
            Assert.That(recruited.Shops.ReturnedUnits, Is.Zero);
            Assert.That(recruited.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(recruited.Shops.Revenue, Is.EqualTo(3));
            AdvanceUntil(world, () => world.Shops.TotalExited == 1, "Paid shopper must exit at the entrance.");
            Assert.That(world.Shops.Customers, Is.Empty);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(3));
            Assert.That(Stock(world), Is.EqualTo(1));
            var records = world.Residents.GetRecentActivity(Cashier).Where(row => row.KindId == "journal:checkout").ToArray();
            Assert.That(records.Length, Is.EqualTo(1));
            Assert.That(records[0].Count, Is.EqualTo(1));
        }

        [Test]
        public static void QueueOrderAndMultipleBasketLinesSurviveReload()
        {
            var world = OpenShop(2, "Drinking water", 2);
            const string secondShelf = "second-shelf";
            Assert.That(world.Facilities.TryPlaceForSetup(secondShelf, "shop-shelf", new CellCoord(6, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(secondShelf, Water, 2), Is.True);
            Assert.That(world.Construction.Workforce.SetPaused(Cashier, true), Is.True);
            Assert.That(world.Shops.TryAdmit(Entrance, 1), Is.False, "Neither shelf offers an affordable product.");
            Assert.That(world.Shops.TryAdmit(Entrance, 10, 2), Is.True);
            Assert.That(world.Shops.TryAdmit(Entrance, 10, 2), Is.True);
            AdvanceUntil(world, () => world.Shops.Customers.All(customer => customer.Phase == ShopPhase.Waiting),
                "Both customers must queue with their two selected items before service.");
            var waiting = ResidentNeedTests.Save(world);
            var firstInLine = waiting.shops.customers.OrderBy(customer => customer.ticket).First().id;
            Assert.That(waiting.shops.customers.All(customer => customer.basket.Length == 2), Is.True);
            waiting.shops.customers[1].ticket = waiting.shops.customers[0].ticket;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(waiting, world, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
            world = Reload(world);
            Assert.That(world.Construction.Workforce.SetPaused(Cashier, false), Is.True);
            AdvanceUntil(world, () => world.Shops.Customers.Any(c => c.Phase == ShopPhase.Paying), "The queue head starts paying.");
            var reordered = ResidentNeedTests.Save(world);
            var queued = reordered.shops.customers.Single(c => c.phase == ShopPhase.Waiting);
            var paying = reordered.shops.customers.Single(c => c.phase == ShopPhase.Paying);
            (queued.ticket, paying.ticket) = (paying.ticket, queued.ticket);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(reordered, world, out _, out _), Is.False);
            AdvanceUntil(world, () => world.Shops.CompletedSales == 1, "First waiting customer pays.");
            var buyer = world.Shops.Customers.Single(customer => customer.PurchasedUnits != 0);
            Assert.That(buyer.Id, Is.EqualTo(firstInLine));
            Assert.That(buyer.Wallet, Is.EqualTo(4));
            Assert.That(buyer.PurchasedUnits, Is.EqualTo(2));
            Assert.That(world.Patrons.TryRead(buyer.CharacterId, out var patron), Is.True);
            Assert.That(patron.Favor, Is.EqualTo(3), "Two favorite items from the same checkout grant a single favorite bonus.");
            Assert.That(world.Residents.AffinityBetween(buyer.CharacterId, Cashier), Is.EqualTo(1));
            AdvanceUntil(world, () => world.Shops.TotalExited == 2, "Both paying customers leave.");
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(2));
            Assert.That(world.Shops.Revenue, Is.EqualTo(12));
        }

        [TestCase(false)] [TestCase(true)]
        public static void MidStrideEvacuationKeepsActualProgressAndUnpaidGoods(bool reload)
        {
            var world=OpenShop(1);
            Assert.That(world.Shops.TryAdmit(Entrance,10,1),Is.True);
            AdvanceUntil(world,()=>world.Shops.Customers.Count==1 && world.Shops.Customers[0].BasketUnits==1 &&
                world.Shops.Customers[0].TravelFraction>.35f && world.Shops.Customers[0].TravelFraction<.65f,"The unpaid customer must be partway toward checkout.");
            var before=world.Shops.Customers.Single();
            double Position(CustomerSnapshot row)=>row.Cell.X+(row.NextCell.X-row.Cell.X)*row.TravelFraction;
            int Goods(GridWorld current)=>Stock(current)+current.Construction.Ground.PileSnapshots.Sum(p=>p.Inventory.Count(Water))+current.Shops.Customers.Sum(c=>c.BasketUnits+c.PurchasedUnits);
            Assert.That(Goods(world),Is.EqualTo(1));
            world.Shops.BeginEvacuation();
            Assert.That(Position(world.Shops.Customers.Single()),Is.EqualTo(Position(before)).Within(1e-7));
            world.Tick(.1,Ambient);
            var after=world.Shops.Customers.Single();
            Assert.That(after.Phase,Is.EqualTo(ShopPhase.Leaving));
            Assert.That(Math.Abs(Position(after)-Position(before)),Is.LessThanOrEqualTo(Math.Max(before.WalkingCellsPerSecond,after.WalkingCellsPerSecond)*.1+1e-6),"Evacuation cannot rewind the admitted step.");
            Assert.That(after.NextCell,Is.EqualTo(before.NextCell));Assert.That(after.TravelFraction,Is.GreaterThanOrEqualTo(before.TravelFraction));
            Assert.That(Goods(world),Is.EqualTo(1));
            if(reload)
            {
                world=Reload(world);
                Assert.That(Goods(world),Is.EqualTo(1),"Restoration cannot duplicate returned unpaid merchandise.");
                Assert.That(world.Shops.TryAdmit(Entrance,10),Is.False);
            }
            for(int i=0;i<300 && world.Shops.TotalExited==0;i++)
            {
                var previous=world.Shops.Customers.Single();world.Tick(.1,Ambient);
                Assert.That(Goods(world),Is.EqualTo(1));
                if(world.Shops.Customers.Count==0)break;
                var current=world.Shops.Customers.Single();
                Assert.That(Math.Abs(Position(current)-Position(previous)),Is.LessThanOrEqualTo(Math.Max(previous.WalkingCellsPerSecond,current.WalkingCellsPerSecond)*.1+1e-6),"Every actual departure step uses the same walking budget.");
            }
            Assert.That(world.Shops.TotalExited,Is.EqualTo(1));Assert.That(world.Shops.ReturnedUnits,Is.EqualTo(1));
            Assert.That(world.Shops.Revenue,Is.Zero);Assert.That(world.Shops.CompletedSales,Is.Zero);
        }

        [Test]
        public static void DownedCustomerInTheEntranceStrideWaitsForActualRescue()
        {
            var world=OpenShop(1);Assert.That(world.Shops.TryAdmit(Entrance,10,1),Is.True);
            AdvanceUntil(world,()=>world.Shops.Customers[0].TravelFraction>.35f && world.Shops.Customers[0].TravelFraction<.65f,"The customer must leave its logical entrance before the injury.");
            var before=world.Shops.Customers.Single();Assert.That(before.Cell,Is.EqualTo(Entrance));
            Assert.That(world.Construction.Workforce.SetPaused(Cashier,true),Is.True,"No rescuer is currently available.");
            Assert.That(world.Bodies.TryInjure(before.CharacterId,"leg:left",100),Is.True);
            Assert.That(world.Bodies.TryInjure(before.CharacterId,"leg:right",100),Is.True);
            Assert.That(world.Bodies.TryReadVitals(before.CharacterId,out var vitals) && vitals.IsDowned,Is.True);
            world.Shops.BeginEvacuation();
            for(int i=0;i<3;i++)world.Tick(.1,Ambient);
            Assert.That(world.Shops.TotalExited,Is.Zero,"A downed body still in its entrance stride cannot depart without the actual rescue owner arriving.");
            var waiting=world.Shops.Customers.Single();Assert.That(waiting.Cell,Is.EqualTo(before.Cell));
            Assert.That(waiting.NextCell,Is.EqualTo(before.NextCell));Assert.That(waiting.TravelFraction,Is.EqualTo(before.TravelFraction).Within(1e-7));
            Assert.That(Stock(world),Is.EqualTo(1));Assert.That(world.Shops.CompletedSales,Is.Zero);
        }

        [Test]
        public static void LogicalEntranceDoesNotPermitDepartureDuringItsOutgoingStride()
        {
            var world=OpenShop(1);Assert.That(world.Shops.TryAdmit(Entrance,10,1),Is.True);
            AdvanceUntil(world,()=>world.Shops.Customers[0].TravelFraction>.35f && world.Shops.Customers[0].TravelFraction<.65f,"The entering customer must actually start walking.");
            var before=world.Shops.Customers.Single();Assert.That(before.Cell,Is.EqualTo(Entrance));
            world.Shops.BeginEvacuation();world.Tick(.1,Ambient);
            Assert.That(world.Shops.TotalExited,Is.Zero,"The logical origin is not a physical arrival while its outgoing step is unfinished.");
            var after=world.Shops.Customers.Single();Assert.That(after.NextCell,Is.EqualTo(before.NextCell));
            Assert.That(after.TravelFraction,Is.GreaterThanOrEqualTo(before.TravelFraction));
            AdvanceUntil(world,()=>world.Shops.TotalExited==1,"The customer finishes the admitted edge and actually walks back to the entrance.");
            Assert.That(Stock(world),Is.EqualTo(1));Assert.That(world.Shops.ReturnedUnits,Is.Zero);Assert.That(world.Shops.CompletedSales,Is.Zero);
        }

        [Test]
        public static void EvacuationKeepsUnpaidGoodsAndRejectsArrivalsAfterReload()
        {
            var world = OpenShop(1);
            Assert.That(world.Shops.TryAdmit(Entrance, 10), Is.True);
            AdvanceUntil(world, () => world.Shops.Customers.Count == 1 && world.Shops.Customers[0].BasketUnits == 1,
                "Customer must lift one unpaid item.");
            world.Shops.BeginEvacuation();
            Assert.That(world.Shops.TryAdmit(Entrance, 10), Is.False);
            string invader = world.Defense.InvaderKinds[0];
            var raidTarget = new CellCoord(18, 0);
            Assert.That(world.Defense.TryEnter(invader, Entrance, raidTarget), Is.False);
            world = Reload(world);
            Assert.That(world.Shops.TryAdmit(Entrance, 10), Is.False);
            AdvanceUntil(world, () => world.Shops.TotalExited == 1, "Unpaid shopper must evacuate.");
            Assert.That(world.Shops.ReturnedUnits, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(Water)), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(Cashier).Any(row => row.KindId == "journal:checkout"), Is.False);
            Assert.That(world.Defense.TryEnter(invader, Entrance, raidTarget), Is.True);
            Assert.That(world.Shops.TryReopen(), Is.False);
            world = Reload(world);
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
            Assert.That(world.Shops.TryReopen(), Is.False);
        }

        [Test]
        public static void LegacyWorldsStartWithoutCustomers()
        {
            var world = OpenShop(1);
            var old = ResidentNeedTests.Save(world);
            ResidentNeedTests.WriteLegacySandboxNeeds(old, 17);
            RemoveModernAppearanceFromLegacyFixture(old);
            old.shops = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(old, world, out var loaded, out var error), Is.True, error);
            Assert.That(loaded.Shops.Customers, Is.Empty);
            Assert.That(loaded.Shops.TotalAdmitted, Is.Zero);
            Assert.That(loaded.Shops.Revenue, Is.Zero);
            Assert.That(Stock(loaded), Is.EqualTo(1));
        }
    }
}
