using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Production;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ProductionOrderTests
    {
        private const string Kiln = "kiln", Relief = "relief-worker";
        private const string Counter = "buffet", Food = "survival:preserved_food", Water = "drinking-water";
        private const string Resident = ResidentNeedTests.Person;
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public static void StoredWorkpiecesResumeCancelAndRestoreIndependently()
        {
            var world=CreateStaffedScene();
            world.Construction.Workforce.SetPaused(Relief,true);
            SetProduction(world,1);
            Assert.That(world.Facilities.TryQueueProduction(Kiln,2),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln,1),Is.True);
            Until(world,()=>Order(world).Completed==1 && Facility(world,Kiln).Progress>.3,"First request must begin its second batch.");
            var before=Facility(world,Kiln).Progress;
            var queued=world.Facilities.ReadProductionQueue(Kiln);
            Assert.That(world.Facilities.TryPrioritizeProduction(Kiln,long.MaxValue),Is.False);
            Assert.That(world.Facilities.TryPrioritizeProduction(Kiln,queued[1].OrderId),Is.True);
            queued=world.Facilities.ReadProductionQueue(Kiln);
            Assert.That(queued[1].StoredProgress,Is.EqualTo(before));
            Assert.That(queued[1].Completed,Is.EqualTo(1));
            world=Reload(world); // Saving immediately after the switch must not retain the old station claim.
            Until(world,()=>Facility(world,Kiln).Progress>.25,"Second request must run while the first workpiece is stored.");
            Assert.That(Facility(world,Kiln).Inventory.Available("ore"),Is.EqualTo(4));
            Assert.That(Facility(world,Kiln).Inventory.Count("ingot"),Is.EqualTo(1));
            world=Reload(world);
            Assert.That(world.Facilities.ReadProductionQueue(Kiln)[1].StoredProgress,Is.EqualTo(before).Within(1e-6));
            var cancelled=Reload(world);
            var stored=cancelled.Facilities.ReadProductionQueue(Kiln)[1];
            Assert.That(cancelled.Facilities.TryCancelProduction(Kiln,stored.OrderId),Is.True);
            Assert.That(cancelled.Facilities.TryCancelProduction(Kiln,stored.OrderId),Is.False);
            Assert.That(Facility(cancelled,Kiln).Inventory.Available("ore"),Is.EqualTo(6));
            Assert.That(Order(cancelled).InProgress,Is.EqualTo(1));
            Assert.That(Facility(cancelled,Kiln).Progress,Is.GreaterThan(.25));
            var bad=GridWorldPersistence.CaptureForSceneReload(world);
            bad.industry.facilities.Single(f=>f.id==Kiln).production.orders[1].progress=double.NaN;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(bad,world,out _,out _),Is.False);
            Until(world,()=>world.Facilities.ReadProductionQueue(Kiln).Count==1,"Second request finishes first.");
            Assert.That(Order(world).Completed,Is.EqualTo(1));
            Assert.That(Facility(world,Kiln).Progress,Is.EqualTo(before).Within(1e-6));
            Until(world,()=>Order(world).QueuedOrders==0,"Stored first request resumes and completes.");
            AssertStock(world,3);
            Assert.That(SmeltingRecords(world),Is.EqualTo(3));
        }

        [Test]
        public static void DragOrderIsStableAndInvalidCommandsAreAtomic()
        {
            var world = CreateStaffedScene();
            foreach (int target in new[] { 1, 2, 3, 4 })
                Assert.That(world.Facilities.TryQueueProduction(Kiln, target), Is.True);
            var original = world.Facilities.ReadProductionQueue(Kiln).Select(row => row.OrderId).ToArray();
            Assert.That(world.Facilities.TryMoveProductionBefore(Kiln, original[3], original[1]), Is.True);
            Assert.That(world.Facilities.ReadProductionQueue(Kiln).Select(row => row.OrderId),
                Is.EqualTo(new[] { original[0], original[3], original[1], original[2] }));
            Assert.That(world.Facilities.TryMoveProductionBefore(Kiln, original[0], 0), Is.True);
            var ordered = world.Facilities.ReadProductionQueue(Kiln).ToArray();
            Assert.That(ordered.Select(row => row.OrderId),
                Is.EqualTo(new[] { original[3], original[1], original[2], original[0] }));
            Assert.That(ordered.Select(row => row.Priority), Is.Ordered.Ascending);
            Assert.That(ordered.Select(row => row.Priority).Distinct().Count(), Is.EqualTo(4));
            Assert.That(world.Facilities.TryMoveProductionBefore(Kiln, original[1], original[1]), Is.True);
            Assert.That(world.Facilities.TryMoveProductionBefore(Kiln, long.MaxValue, original[0]), Is.False);
            Assert.That(world.Facilities.TryMoveProductionBefore(Kiln, original[0], long.MaxValue), Is.False);
            Assert.That(world.Facilities.TryMoveProductionBefore("missing", original[0], 0), Is.False);
            Assert.That(world.Facilities.TrySetProductionWorker(Kiln, long.MaxValue, Resident), Is.False);
            Assert.That(world.Facilities.TrySetProductionWorker(Kiln, original[0], "missing-resident"), Is.False);
            Assert.That(world.Facilities.ReadProductionQueue(Kiln).Select(row => (row.OrderId, row.Priority, row.AssignedWorker)),
                Is.EqualTo(ordered.Select(row => (row.OrderId, row.Priority, row.AssignedWorker))));
            world = Reload(world);
            Assert.That(world.Facilities.ReadProductionQueue(Kiln).Select(row => row.Target), Is.EqualTo(new[] { 4, 2, 3, 1 }));
            Assert.That(world.Facilities.TrySetProductionWorker(Kiln, world.Facilities.ReadProductionQueue(Kiln)[0].OrderId, Resident), Is.True);
            Assert.That(world.Facilities.ReadProductionQueue(Kiln)[0].AssignedWorker, Is.EqualTo(Resident));
            var invalidWorker=GridWorldPersistence.CaptureForSceneReload(world);
            invalidWorker.industry.facilities.Single(row=>row.id==Kiln).production.orders[0].assignedWorker="missing-resident";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalidWorker,world,out _,out _),Is.False);
            Assert.That(world.Facilities.TrySetProductionWorker(Kiln, world.Facilities.ReadProductionQueue(Kiln)[0].OrderId, null), Is.True);
            Assert.That(world.Facilities.ReadProductionQueue(Kiln)[0].AssignedWorker, Is.Null);
        }

        [Test]
        public static void ProductionOrderIdentitySurvivesReloadAndRejectsDuplicates()
        {
            var world = CreateStaffedScene();
            Assert.That(world.Facilities.TryQueueProduction(Kiln, 1), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln, 2), Is.True);
            var original = world.Facilities.ReadProductionQueue(Kiln).Select(row => row.OrderId).ToArray();
            Assert.That(original.Distinct().Count(), Is.EqualTo(2));
            var duplicate = ResidentNeedTests.Save(world);
            var entries = duplicate.industry.facilities.Single(row => row.id == Kiln).production.orders;
            entries[1].id = entries[0].id;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(duplicate, world, out _, out _), Is.False,
                "Two queued workpieces cannot share a saved identity.");
            Assert.That(world.Facilities.ReadProductionQueue(Kiln).Select(row => row.OrderId), Is.EqualTo(original));
            Assert.That(world.Facilities.TryCancelProduction(Kiln, original[1]), Is.True);
            world = Reload(world);
            Assert.That(world.Facilities.ReadProductionQueue(Kiln).Single().OrderId, Is.EqualTo(original[0]));
            Assert.That(world.Facilities.TryQueueProduction(Kiln, 3), Is.True);
            var next = world.Facilities.ReadProductionQueue(Kiln).Last().OrderId;
            Assert.That(next, Is.GreaterThan(original.Max()), "A cancelled saved work identity must never be reused.");
            world = Reload(world);
            Assert.That(world.Facilities.ReadProductionQueue(Kiln).Select(row => row.OrderId),
                Is.EqualTo(new[] { original[0], next }));
            Assert.That(world.Facilities.TryCancelProduction(Kiln, original[1]), Is.False,
                "A stale cancellation must not cancel the newly queued workpiece.");
            Assert.That(world.Facilities.ReadProductionQueue(Kiln).Select(row => row.Target), Is.EqualTo(new[] { 1, 3 }));
        }

        [TestCase(false)] [TestCase(true)]
        public static void YieldedWorkerHaulsThenResumesStoredBatch(bool directed)
        {
            var world=CreateStaffedScene();
            Assert.That(world.Facilities.TryWithdrawItem(Kiln,"ore",2),Is.True);Deposit(world,Kiln,"stone",2);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Resident,true,out var reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(Resident,new DungeonStory.World.CharacterOrders.OrderTarget("tactics","5:0","move"),out reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Resident,out var staged)&&staged.Cell==new CellCoord(5,0),"Stage upper worker.");
            Assert.That(world.Facilities.TryQueueProduction(Kiln,"ingot",1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln,MixedProductionOrderTests.StoneRecipe,2),Is.True);
            var queue=world.Facilities.ReadProductionQueue(Kiln);
            Assert.That(world.Facilities.TrySetProductionWorker(Kiln,queue[0].OrderId,Resident),Is.True);
            Assert.That(world.Facilities.TrySetProductionWorker(Kiln,queue[1].OrderId,Relief),Is.True);
            SetProduction(world,1);
            Assert.That(world.Residents.TrySetWorkPriority(Relief,ResidentWorkKinds.Hauling,1),Is.True);
            Until(world,()=>Order(world).RecipeKey==MixedProductionOrderTests.StoneRecipe&&Facility(world,Kiln).Progress>.05,"Start lower batch.");
            if(directed)
            {
                Assert.That(world.CharacterOrderCommands.TryIssue(Relief,new DungeonStory.World.CharacterOrders.OrderTarget("production",Kiln,MixedProductionOrderTests.StoneRecipe),out reason),Is.True,reason);
                world.Tick(.1,Ambient);
            }
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Resident,false,out reason),Is.True,reason);
            Until(world,()=>Order(world).RecipeKey=="ingot"&&Facility(world,Kiln).Progress>0,"Yield to arriving worker.");
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(3,0),"wood",1),Is.True);
            Assert.That(world.Construction.TryAddSupply("return-store",new CellCoord(6,0),8,out reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Relief,out var worker)&&worker.Bag.Count("wood")==1,
                "Yielded resident must autonomously leave and collect another hauling job.");
            var stored=world.Facilities.ReadProductionQueue(Kiln).Single(e=>e.RecipeKey==MixedProductionOrderTests.StoneRecipe);
            double retained=stored.IsCurrent?Facility(world,Kiln).Progress:stored.StoredProgress;
            Assert.That(retained,Is.GreaterThan(0));
            world=Reload(world);
            stored=world.Facilities.ReadProductionQueue(Kiln).Single(e=>e.RecipeKey==MixedProductionOrderTests.StoneRecipe);
            Assert.That(stored.IsCurrent?Facility(world,Kiln).Progress:stored.StoredProgress,Is.EqualTo(retained).Within(1e-6));
            Assert.That(world.Residents.TrySetWorkPriority(Resident,ResidentWorkKinds.Hauling,0),Is.True);
            // A second equal-priority job becomes available while the resident is still carrying the first.
            var nextHaul = new CellCoord(4, 0);
            Assert.That(world.Construction.Ground.TryDrop(nextHaul,"wood",1),Is.True);
            Until(world,()=>world.Construction.SupplySnapshots.Single(s=>s.Id=="return-store").Inventory.Count("wood")==1,
                "Stored station work must not interrupt the delivery already in progress.");
            Until(world,()=>Order(world).RecipeKey==MixedProductionOrderTests.StoneRecipe&&Facility(world,Kiln).Progress>retained,
                "The retained batch must resume before another equal-priority hauling job.");
            Assert.That(world.Construction.Ground.ReadPilesAt(nextHaul).Single(p=>p.Item=="wood").Inventory.Available("wood"),Is.EqualTo(1),
                "The next hauling job must remain unclaimed until the remembered work resumes.");
            Assert.That(world.Construction.SupplySnapshots.Single(s=>s.Id=="return-store").Inventory.Count("wood"),Is.EqualTo(1));
            // Keep the original completion assertions independent of the additional hauling opportunity.
            Assert.That(world.Residents.TrySetWorkPriority(Relief,ResidentWorkKinds.Hauling,0),Is.True);
            Until(world,()=>Order(world).QueuedOrders==0,"Finish hauling, return, and finish stored work.");
            Assert.That(Facility(world,Kiln).Inventory.Count("wood"),Is.EqualTo(3));
            Assert.That(world.Construction.SupplySnapshots.Single(s=>s.Id=="return-store").Inventory.Count("wood"),Is.EqualTo(1));
            Assert.That(Facility(world,Kiln).Inventory.Count("ingot"),Is.EqualTo(1));
            Assert.That(Facility(world,Kiln).Inventory.Count(MixedProductionOrderTests.StoneProduct),Is.EqualTo(2));
            Assert.That(world.Residents.GetRecentActivity(Relief).Count(e=>e.KindId=="journal:facility-use"&&e.Description.Contains(Kiln+" / "+MixedProductionOrderTests.StoneProduct)),Is.EqualTo(1));
            if(directed)
            {
                Assert.That(world.Residents.GetRecentActivity(Relief).Count(e=>e.Description.Contains("지시 완료")),Is.EqualTo(1));
                Assert.That(world.Residents.GetRecentActivity(Relief).Any(e=>e.Description.Contains("지시 중단")),Is.False);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void DesignatedWorkerArrivesBeforeYieldAndPendingSavePreservesWork(bool cancelPending)
        {
            var world = CreateStaffedScene();
            Assert.That(world.Facilities.TryWithdrawItem(Kiln,"ore",2),Is.True);
            Deposit(world, Kiln, "stone", 2);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Resident, true, out var reason), Is.True, reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(Resident, new DungeonStory.World.CharacterOrders.OrderTarget("tactics","5:0","move"),out reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.TryReadWorker(Resident,out var waiting) && waiting.Cell==new CellCoord(5,0),
                "The designated worker stages nearby through normal movement before the short craft begins.");
            Assert.That(world.Facilities.TryQueueProduction(Kiln, "ingot", 1), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln, MixedProductionOrderTests.StoneRecipe, 2), Is.True);
            var initial = world.Facilities.ReadProductionQueue(Kiln);
            Assert.That(world.Facilities.TrySetProductionWorker(Kiln, initial[0].OrderId, Resident), Is.True);
            Assert.That(world.Facilities.TrySetProductionWorker(Kiln, initial[1].OrderId, Relief), Is.True);
            SetProduction(world, 1);
            Until(world, () => Order(world).RecipeKey == MixedProductionOrderTests.StoneRecipe && Facility(world, Kiln).Progress > .05,
                "The eligible coworker must execute the lower order while the designated upper worker is drafted.");
            var queue = world.Facilities.ReadProductionQueue(Kiln);
            Assert.That(queue.Select(row => row.RecipeKey), Is.EqualTo(new[] { "ingot", MixedProductionOrderTests.StoneRecipe }));
            Assert.That(queue[0].IsCurrent, Is.False);
            Assert.That(queue[1].IsCurrent, Is.True);
            double beforeApproach = Facility(world, Kiln).Progress;
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Resident, false, out reason), Is.True, reason);
            Until(world, () => GridWorldPersistence.CaptureForSceneReload(world).industry.facilities.Single(row => row.id == Kiln)
                    .production.incomingWorker == Resident,
                "The higher order's worker must claim an approach while the incumbent continues working.");
            Assert.That(Order(world).RecipeKey, Is.EqualTo(MixedProductionOrderTests.StoneRecipe));
            Assert.That(Facility(world, Kiln).Progress, Is.GreaterThanOrEqualTo(beforeApproach));
            double approachingProgress = Facility(world, Kiln).Progress;
            world.Tick(.1, Ambient);
            Assert.That(Order(world).RecipeKey, Is.EqualTo(MixedProductionOrderTests.StoneRecipe),
                "An incoming claim must not switch recipes before the incoming resident arrives.");
            Assert.That(Facility(world, Kiln).Progress, Is.GreaterThan(approachingProgress));
            var saved = GridWorldPersistence.CaptureForSceneReload(world).industry.facilities.Single(row => row.id == Kiln).production;
            Assert.That(saved.worker, Is.EqualTo(Relief));
            Assert.That(saved.incomingWorker, Is.EqualTo(Resident));
            double beforeSave = Facility(world, Kiln).Progress;
            world = Reload(world);
            var restored = world.Facilities.ReadProductionQueue(Kiln);
            Assert.That(restored.Select(row => row.AssignedWorker), Is.EqualTo(new[] { Resident, Relief }));
            Assert.That(restored[1].IsCurrent, Is.True);
            Assert.That(Facility(world, Kiln).Progress, Is.EqualTo(beforeSave).Within(1e-6));
            if (cancelPending)
            {
                Assert.That(world.Facilities.TryCancelProduction(Kiln, restored[0].OrderId), Is.True);
                Assert.That(Facility(world, Kiln).Inventory.Available("ore"), Is.EqualTo(8));
                Until(world, () => Order(world).QueuedOrders == 0, "Cancelling an approaching upper request must allow the incumbent to finish.");
                Assert.That(Facility(world, Kiln).Inventory.Count(MixedProductionOrderTests.StoneProduct), Is.EqualTo(2));
                Assert.That(Facility(world, Kiln).Inventory.Count("ingot"), Is.Zero);
                Assert.That(Facility(world, Kiln).Inventory.Available("wood"), Is.EqualTo(4));
                Assert.That(SmeltingRecords(world), Is.Zero);
                return;
            }
            Until(world, () => Order(world).RecipeKey == "ingot" && Facility(world, Kiln).Progress > 0,
                "The arriving designated worker must take over the station for the higher order.");
            var stored = world.Facilities.ReadProductionQueue(Kiln).Single(row => row.RecipeKey == MixedProductionOrderTests.StoneRecipe);
            Assert.That(stored.IsCurrent, Is.False);
            Assert.That(stored.StoredProgress, Is.GreaterThanOrEqualTo(approachingProgress));
            Assert.That(stored.InProgress, Is.EqualTo(2));
            Assert.That(Facility(world, Kiln).Inventory.Available("stone"), Is.Zero);
            world = Reload(world);
            stored = world.Facilities.ReadProductionQueue(Kiln).Single(row => row.RecipeKey == MixedProductionOrderTests.StoneRecipe);
            Assert.That(stored.StoredProgress, Is.GreaterThanOrEqualTo(approachingProgress));
            Assert.That(world.Facilities.TryCancelProduction(Kiln, stored.OrderId), Is.True);
            Assert.That(Facility(world, Kiln).Inventory.Available("stone"), Is.EqualTo(2));
            Until(world, () => Order(world).QueuedOrders == 0, "The upper order must finish after the stored incumbent is cancelled.");
            var stock = Facility(world, Kiln).Inventory;
            Assert.That(stock.Count("ingot"), Is.EqualTo(1));
            Assert.That(stock.Available("ore"), Is.EqualTo(6));
            Assert.That(stock.Available("wood"), Is.EqualTo(4));
            Assert.That(stock.Count(MixedProductionOrderTests.StoneProduct), Is.Zero);
            Assert.That(SmeltingRecords(world), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(Relief).Any(row => row.KindId == "journal:facility-use" &&
                row.Description.Contains(Kiln + " / " + MixedProductionOrderTests.StoneProduct)), Is.False);
        }

        [Test]
        public static void StaffedOrdersResumeAndCancelOnlyTheUnfinishedHead()
        {
            var world = CreateStaffedScene();
            Assert.That(world.Facilities.TryQueueProduction(Kiln, 3), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln, 2), Is.True);
            ReachSecondBatch(world);
            world = ReloadSecondBatch(world);
            Assert.That(world.Facilities.TryCancelProduction(Kiln), Is.True);
            FinishSecondOrder(world);
        }

        public static GridWorld CreateStaffedScene()
        {
            var world = WorkingWorld();
            Place(world, "generator", "wood-generator", 5);
            Place(world, Kiln, "staffed-smelting-kiln", 8);
            Place(world, "checkout", "shop-checkout", 12);
            Place(world, "kitchen", "buffet-counter", 15);
            AddKilnStock(world);
            Assert.That(world.Construction.Workforce.TryAdd(Relief, new CellCoord(3, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Relief), Is.True);
            SetProduction(world, 0);
            var empty = Order(world);
            Assert.That(empty.RequiresResident, Is.True);
            Assert.That(empty.IsContinuous, Is.False);
            Assert.That(empty.Product, Is.EqualTo("ingot"));
            Assert.That(empty.UnitsPerBatch, Is.EqualTo(1));
            Assert.That(world.Facilities.TryQueueProduction(Kiln, 0), Is.False);
            Assert.That(world.Facilities.TryQueueProduction(Kiln, -1), Is.False);
            Assert.That(world.Facilities.TryQueueProduction("generator", 1), Is.False);
            Assert.That(world.Facilities.TryCancelProduction(Kiln), Is.False);
            return world;
        }

        public static void ReachSecondBatch(GridWorld world)
        {
            Assert.That(Order(world).QueuedOrders, Is.EqualTo(2));
            for (int i = 0; i < 40; i++) world.Tick(.1, Ambient);
            Assert.That(Order(world).Completed, Is.Zero);
            Assert.That(Order(world).InProgress, Is.Zero);
            AssertStock(world, 0);
            Assert.That(world.Shops.TryAssignCashier("checkout", Relief), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Relief, ResidentWorkKinds.Production, 1), Is.True);
            for (int i = 0; i < 30; i++) world.Tick(.1, Ambient);
            Assert.That(Order(world).InProgress, Is.Zero, "The fixed cashier must remain available at an idle shop.");
            AssertStock(world, 0);
            Assert.That(world.Shops.TryClearFixedStaff("checkout"), Is.True);
            SetProduction(world, 1);
            Until(world, () =>
            {
                var order = Order(world);
                Assert.That(order.InProgress, Is.InRange(0, 1), "Two eligible residents share one processor.");
                return order.Completed == 1 && order.InProgress == 1 && Facility(world, Kiln).Progress > 0;
            }, "A resident must complete one batch and start the second.");
            var workers = new[] { Resident, Relief }.Where(id =>
                world.Residents.TryRead(id, out var person) && person.ActivityId == "station-duty" && person.TargetId == Kiln).ToArray();
            Assert.That(workers, Has.Length.EqualTo(1));
            Assert.That(world.Construction.Workforce.TryReadWorker(workers[0], out var operatorAtKiln), Is.True);
            Assert.That(operatorAtKiln.Cell.X, Is.InRange(7, 10), "Smelting requires a resident at the kiln.");
            Assert.That(world.Shops.TryAssignCashier("checkout", workers[0]), Is.False);
            Assert.That(world.Shops.TryAssignCook("kitchen", workers[0]), Is.False);
            AssertSecondBatch(world);
        }

        public static GridWorld ReloadSecondBatch(GridWorld world)
        {
            var damaged = ResidentNeedTests.Save(world);
            var queue = damaged.industry.facilities.Single(row => row.id == Kiln).production;
            queue.completed = queue.orders[0].units;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(damaged, world, out var rejected, out var reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(reason, Is.Not.Empty);
            AssertSecondBatch(world);
            var legacy = ResidentNeedTests.Save(world);
            legacy.version = 41;
            // v41 predates remote fortress characters. Build that schema rather than retaining v85-only visitors.
            var fortPeople = new System.Collections.Generic.HashSet<string>(legacy.fortBodies.Select(person => person.id));
            legacy.residents.visitors = legacy.residents.visitors.Where(person => !fortPeople.Contains(person.id)).ToArray();
            legacy.equipment = legacy.equipment.Where(person => !fortPeople.Contains(person.character)).ToArray();
            legacy.fortBodies = null; legacy.campaign = null;
            var oldQueue = legacy.industry.facilities.Single(row => row.id == Kiln).production;
            oldQueue.targets = new[] { 3, 2 };
            oldQueue.orders = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var loaded, out reason), Is.True, reason);
            var migrated = loaded.Facilities.ReadProductionQueue(Kiln);
            Assert.That(migrated.Select(order => order.RecipeKey), Is.EqualTo(new[] { "ingot", "ingot" }));
            Assert.That(migrated.Select(order => order.Target), Is.EqualTo(new[] { 3, 2 }));
            var resaved = ResidentNeedTests.Save(loaded);
            Assert.That(resaved.fortBodies, Is.Empty, "Loading a pre-fortress save must not introduce recruitment or remote guards.");
            var kiln = resaved.industry.facilities.Single(row => row.id == Kiln);
            Assert.That(kiln.production.worker, Is.EqualTo(oldQueue.worker).And.Not.Empty);
            Assert.That(kiln.progress, Is.EqualTo(legacy.industry.facilities.Single(row => row.id == Kiln).progress).Within(1e-6));
            loaded = Reload(loaded);
            AssertSecondBatch(loaded);
            return loaded;
        }

        private static void AssertSecondBatch(GridWorld world)
        {
            var order = Order(world);
            Assert.That(order.QueuedOrders, Is.EqualTo(2));
            Assert.That(order.Target, Is.EqualTo(3));
            Assert.That(order.Completed, Is.EqualTo(1));
            Assert.That(order.InProgress, Is.EqualTo(1));
            Assert.That(order.Remaining, Is.EqualTo(1));
            AssertStock(world, 1);
            Assert.That(SmeltingRecords(world), Is.EqualTo(1));
        }

        public static void FinishSecondOrder(GridWorld world)
        {
            var next = Order(world);
            Assert.That(next.QueuedOrders, Is.EqualTo(1));
            Assert.That(next.Target, Is.EqualTo(2));
            Assert.That(next.Completed, Is.Zero);
            AssertStock(world, 1);
            Assert.That(SmeltingRecords(world), Is.EqualTo(1), "A cancelled batch has no completion record.");
            Until(world, () => Order(world).QueuedOrders == 0, "The next queued order must run after cancellation.");
            var idle = Reload(world);
            for (int i = 0; i < 40; i++) idle.Tick(.1, Ambient);
            var empty = Order(idle);
            Assert.That(empty.IsContinuous, Is.False);
            Assert.That(empty.Target, Is.Zero);
            Assert.That(empty.InProgress, Is.Zero);
            Assert.That(empty.Remaining, Is.Zero);
            Assert.That(empty.Completed, Is.Zero);
            Assert.That(idle.Facilities.TryCancelProduction(Kiln), Is.False);
            AssertStock(idle, 3);
            Assert.That(Facility(idle, Kiln).Inventory.Available("ore"), Is.EqualTo(4));
            Assert.That(SmeltingRecords(idle), Is.EqualTo(3));
        }

        [Test]
        public static void PausedOperatorLeavesCompletionToTheArrivingCoworker()
        {
            var world = CreateStaffedScene();
            var workforce = world.Construction.Workforce;
            Assert.That(workforce.SetPaused(Relief, true), Is.True);
            SetProduction(world, 1);
            Assert.That(world.Facilities.TryQueueProduction(Kiln, 1), Is.True);
            // The powered two-second recipe has only one world work step left.
            Until(world, () => Facility(world, Kiln).Progress > .94,
                "The first resident must reach the kiln and nearly finish the batch.");
            Assert.That(world.Residents.TryRead(Resident, out var first), Is.True);
            Assert.That(first.TargetId, Is.EqualTo(Kiln));
            double retainedProgress = Facility(world, Kiln).Progress;
            Assert.That(workforce.SetPaused(Resident, true), Is.True);
            for (int i = 0; i < 25; i++) world.Tick(.1, Ambient);
            Assert.That(Order(world).QueuedOrders, Is.EqualTo(1), "A stale presence must not complete the order.");
            Assert.That(Order(world).InProgress, Is.EqualTo(1));
            Assert.That(Facility(world, Kiln).Progress, Is.EqualTo(retainedProgress));
            var released = Facility(world, Kiln).Inventory;
            Assert.That(released.Available("ore"), Is.EqualTo(8));
            Assert.That(released.Available("wood"), Is.EqualTo(4));
            AssertStock(world, 0);
            Assert.That(SmeltingRecords(world), Is.Zero);
            world = Reload(world);
            workforce = world.Construction.Workforce;
            Assert.That(Facility(world, Kiln).Progress, Is.EqualTo(retainedProgress).Within(1e-6));
            Assert.That(Order(world).InProgress, Is.EqualTo(1));
            var cancelled = Reload(world);
            Assert.That(cancelled.Facilities.TryCancelProduction(Kiln), Is.True);
            Assert.That(Facility(cancelled, Kiln).Progress, Is.Zero);
            Assert.That(Facility(cancelled, Kiln).Inventory.Available("ore"), Is.EqualTo(10));
            Assert.That(Facility(cancelled, Kiln).Inventory.Available("wood"), Is.EqualTo(5));
            Assert.That(workforce.SetPaused(Relief, false), Is.True);
            Until(world, () => Order(world).QueuedOrders == 0, "The coworker must finish the pending order.");
            AssertStock(world, 1);
            Assert.That(SmeltingRecords(world), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(Relief).Any(e => e.KindId == "journal:facility-use" &&
                e.Description.Contains(Kiln + " / ingot")), Is.True);
        }

        [Test]
        public static void UnattendedKilnChangesFromContinuousToOrderedProduction()
        {
            var world = WorkingWorld();
            Place(world, "generator", "wood-generator", 7);
            Place(world, Kiln, "smelting-kiln", 8);
            AddKilnStock(world);
            Assert.That(world.Residents.TrySetWorkPriority(Resident, ResidentWorkKinds.Production, 0), Is.True);
            Assert.That(Order(world).RequiresResident, Is.False);
            Assert.That(Order(world).IsContinuous, Is.True);
            Until(world, () => Facility(world, Kiln).Inventory.Count("ingot") == 1, "Legacy continuous kiln must still operate.");
            Assert.That(world.Facilities.TryQueueProduction(Kiln, 1), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln, 1), Is.True);
            Assert.That(Order(world).QueuedOrders, Is.EqualTo(2), "Repeated orders are separate commands.");
            Until(world, () => Order(world).QueuedOrders == 0, "Unattended kiln must finish both orders.");
            world = Reload(world);
            for (int i = 0; i < 40; i++) world.Tick(.1, Ambient);
            AssertStock(world, 3);
            Assert.That(Order(world).IsContinuous, Is.False);
            Assert.That(SmeltingRecords(world), Is.Zero);
        }

        [Test]
        public static void UnattendedBuffetRestoresReservedIngredientsWithoutACook()
        {
            var world = CreateUnattendedBuffet();
            world = RestoreLastServing(world);
            Assert.That(world.Shops.TryCancelBuffetPlan(Counter), Is.True);
            world = ReloadPausedBuffet(world);
            Assert.That(world.Shops.TrySetBuffetPlan(Counter, BuffetPlanTests.Menu, 1, 2), Is.True);
            FinishUnattendedBuffet(world);
        }

        public static GridWorld CreateUnattendedBuffet()
        {
            var world = WorkingWorld();
            Place(world, Counter, "unattended-buffet", 8);
            Assert.That(world.Facilities.TryQueueProduction(Counter, 2), Is.False);
            Assert.That(world.Shops.TrySetMenuPrice(Counter, BuffetPlanTests.Menu, 7), Is.True);
            Assert.That(world.Shops.TrySetBuffetPlan(Counter, BuffetPlanTests.Menu, 1, 2), Is.True);
            Assert.That(world.Shops.TryAssignCook(Counter, Resident), Is.False);
            Deposit(world, Counter, Food, 3);
            Deposit(world, Counter, Water, 3);
            return world;
        }

        public static GridWorld RestoreLastServing(GridWorld world)
        {
            Until(world, () => world.Shops.TryReadBuffetPlan(Counter, BuffetPlanTests.Menu, out var p) &&
                p.InProgress == 1 && p.Ready == 1, "An unattended buffet must prepare a second serving without a cook.");
            Assert.That(Facility(world, Counter).Inventory.Available(Food), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(world.Shops.TryReadBuffetPlan(Counter, BuffetPlanTests.Menu, out var plan), Is.True);
            Assert.That(plan.InProgress, Is.EqualTo(1));
            Assert.That(plan.Remaining, Is.Zero);
            Assert.That(Facility(world, Counter).Inventory.Available(Food), Is.EqualTo(1));
            return world;
        }

        public static GridWorld ReloadPausedBuffet(GridWorld world)
        {
            Assert.That(world.Shops.TryCancelBuffetPlan(Counter), Is.False, "The same batch cannot be cancelled twice.");
            Assert.That(Facility(world, Counter).Inventory.Available(Food), Is.EqualTo(2));
            var loaded = Reload(world);
            for (int i = 0; i < 40; i++) loaded.Tick(.1, Ambient);
            Assert.That(loaded.Shops.TryReadBuffetPlan(Counter, BuffetPlanTests.Menu, out var paused), Is.True);
            Assert.That(paused.Paused, Is.True);
            Assert.That(paused.Selected, Is.True);
            Assert.That(paused.Ready, Is.EqualTo(1));
            Assert.That(paused.InProgress, Is.Zero);
            Assert.That(paused.Remaining, Is.Zero);
            Assert.That(loaded.Shops.MenuPrice(Counter, BuffetPlanTests.Menu), Is.EqualTo(7));
            var stock = Facility(loaded, Counter).Inventory;
            Assert.That(stock.Available(Food), Is.EqualTo(2));
            Assert.That(stock.Available(Water), Is.EqualTo(2));
            return loaded;
        }

        public static void FinishUnattendedBuffet(GridWorld world)
        {
            Until(world, () => Facility(world, Counter).Inventory.Count("stew") == 2, "Unattended buffet must finish its target.");
            for (int i = 0; i < 40; i++) world.Tick(.1, Ambient);
            var stock = Facility(world, Counter).Inventory;
            Assert.That(stock.Count("stew"), Is.EqualTo(2));
            Assert.That(stock.Available(Food), Is.EqualTo(1));
            Assert.That(stock.Available(Water), Is.EqualTo(1));
            Assert.That(world.Shops.TryReadCook(Counter, out _), Is.False);
            Assert.That(world.Residents.GetRecentActivity(Resident).Any(e => e.Description.Contains("주방 / stew")), Is.False);
        }

        private static void AddKilnStock(GridWorld world)
        {
            Deposit(world, "generator", "wood", 6);
            Deposit(world, Kiln, "ore", 10);
            Deposit(world, Kiln, "wood", 5);
        }

        private static void AssertStock(GridWorld world, int batches)
        {
            var stock = Facility(world, Kiln).Inventory;
            Assert.That(stock.Count("ore"), Is.EqualTo(10 - 2 * batches));
            Assert.That(stock.Count("wood"), Is.EqualTo(5 - batches));
            Assert.That(stock.Count("ingot"), Is.EqualTo(batches));
            Assert.That(stock.Count("slag"), Is.EqualTo(batches));
        }

        private static int SmeltingRecords(GridWorld world) =>
            new[] { Resident, Relief }.SelectMany(world.Residents.GetRecentActivity)
                .Where(e => e.KindId == "journal:facility-use" && e.Description.Contains(Kiln + " / ingot")).Sum(e => e.Count);

        internal static GridWorld WorkingWorld(int height = 3) => ResidentNeedTests.World(routine =>
        {
            ResidentNeedTests.HoldNeedsAtFraction(routine);
            routine.FindProperty("workSeconds").floatValue = 120;
            routine.FindProperty("freeSeconds").floatValue = 0;
        }, height: height);

        private static void SetProduction(GridWorld world, int priority)
        {
            foreach (string resident in new[] { Resident, Relief })
                Assert.That(world.Residents.TrySetWorkPriority(resident, ResidentWorkKinds.Production, priority), Is.True);
        }

        internal static void Deposit(GridWorld world, string id, string item, int count) =>
            Assert.That(world.Facilities.TryDepositItem(id, item, count), Is.True, id + " / " + item);

        internal static void Place(GridWorld world, string id, string blueprint, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x, 0), 0, out var error), Is.True, error);

        internal static FacilitySnapshot Facility(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var facility), Is.True, id);
            return facility;
        }

        internal static ProductionOrderView Order(GridWorld world)
        {
            Assert.That(world.Facilities.TryReadProduction(Kiln, out var order), Is.True);
            return order;
        }

        internal static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                out var loaded, out var error), Is.True, error);
            return loaded;
        }

        internal static void Until(GridWorld world, Func<bool> reached, string reason)
        {
            for (int i = 0; i < 250 && !reached(); i++) world.Tick(.1, Ambient);
            Assert.That(reached(), Is.True, reason);
        }
    }
}
