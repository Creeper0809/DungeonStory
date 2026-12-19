using DungeonStory.World.Inventory;
using DungeonStory.World.Content;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RaidObjectiveContractTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private const string Scout = "invader:scout";

        [Test]
        public static void TransitCheckpointAtItsExitCommitsDepartureOnceOnResume()
        {
            var source=World();
            Assert.That(source.Defense.TryEnter(Scout,At(0),At(3)),Is.True);
            Until(source,()=>source.Defense.ReadInvader(0).ArrivalOffsetX==0);
            var saved=GridWorldPersistence.CaptureForSceneReload(source);
            // This durable state also occurs when combat leaves the transit goal and
            // stops mid-stride. Fractional navigation is intentionally not serialized.
            saved.defense.invaders[0].cell=saved.defense.invaders[0].goal;
            var json=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(json,source,out var loaded,out var error),Is.True,error);
            Assert.That(loaded.Defense.ActiveCount,Is.EqualTo(1));
            Assert.That(loaded.Defense.Escaped,Is.Zero);
            loaded.Tick(.1,Air);
            Assert.That(loaded.Defense.ActiveCount,Is.Zero);
            Assert.That(loaded.Defense.Escaped,Is.EqualTo(1));
            loaded=Reload(loaded);loaded.Tick(.1,Air);
            Assert.That(loaded.Defense.Escaped,Is.EqualTo(1));
        }

        [TestCase(false)] [TestCase(true)]
        public static void RemovedTargetMidStrideKeepsPositionBeforeRetreatAndCannotExitEarly(bool reload)
        {
            var world=World();Place(world,"core","dungeon-core",6);
            Assert.That(world.Defense.TryAnnounceRaid("core-siege","core",out var notice),Is.True);
            Assert.That(world.Defense.TrySendRaider(notice,Scout,At(0)),Is.True);
            Until(world,()=>world.Defense.ReadInvader(0).X>.3f && world.Defense.ReadInvader(0).X<.7f);
            var before=world.Defense.ReadInvader(0);
            Assert.That(world.TryRemove("core",out _,out _),Is.True);
            world.Tick(.1,Air);
            Assert.That(world.Defense.ActiveCount,Is.EqualTo(1),"The entry cell is not an exit while an outgoing step is in progress.");
            var after=world.Defense.ReadInvader(0);
            Assert.That(after.X,Is.GreaterThanOrEqualTo(before.X));
            Assert.That(after.X-before.X,Is.LessThanOrEqualTo(before.WalkingCellsPerSecond*.1+1e-5));
            Assert.That(after.Activity,Is.EqualTo(RaidActivity.Retreating));
            if(reload)world=Reload(world);
            else
            {
                bool completedFirstEdge=false;
                for(int i=0;i<200 && world.Defense.ActiveCount>0;i++)
                {
                    before=world.Defense.ReadInvader(0);world.Tick(.1,Air);
                    if(world.Defense.ActiveCount==0)break;
                    after=world.Defense.ReadInvader(0);
                    completedFirstEdge |= GridWorldPersistence.CaptureForSceneReload(world).defense.invaders[0].cell.Coordinate==At(1);
                    Assert.That(Mathf.Abs(after.X-before.X),Is.LessThanOrEqualTo(before.WalkingCellsPerSecond*.1+1e-5));
                }
                Assert.That(completedFirstEdge,Is.True,"The committed edge completes before the return route.");
            }
            Until(world,()=>world.Defense.ActiveCount==0);
            Assert.That(world.Defense.Escaped,Is.EqualTo(1));
            Assert.That(Reload(world).Defense.Escaped,Is.EqualTo(1));
        }

        [Test]
        public static void ABlockedRaidStrideKeepsItsProgressUntilTheActualEdgeReopens()
        {
            var world=World();Place(world,"core","dungeon-core",6);
            Assert.That(world.Defense.TryAnnounceRaid("core-siege","core",out var notice),Is.True);
            Assert.That(world.Defense.TrySendRaider(notice,Scout,At(0)),Is.True);
            Until(world,()=>world.Defense.ReadInvader(0).X>.3f && world.Defense.ReadInvader(0).X<.7f);
            var before=world.Defense.ReadInvader(0);
            // Block passage by access rule at mid-stride without building a solid wall through the actor.
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(1,0,BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.OpenDoor,requiredAccess:uint.MaxValue),out _,out var failure),Is.True,failure.ToString());
            world.Tick(.1,Air);
            Assert.That(world.Defense.ReadInvader(0).X,Is.EqualTo(before.X).Within(.00001));
            Edge(world,1,BoundaryKind.Open);
            world.Tick(.1,Air);
            var after=world.Defense.ReadInvader(0);
            Assert.That(after.X,Is.GreaterThan(before.X));
            Assert.That(after.X-before.X,Is.LessThanOrEqualTo(before.WalkingCellsPerSecond*.1+1e-5));
            Until(world,()=>world.Defense.Escaped==1);
        }

        public static void Verify()
        {
            SiegeRequiresAFreeAdjacentFaceAndFinishesAfterReload();
            LootTravelsInTheRaidersBagAndCanBeRecovered();
            DowningKeepsLootUntilGroundSpaceIsAvailable();
            ReservedUnitsStayWithTheConstructionWorker();
            RebuiltTargetRejectsTheEarlierWarning();
            ScheduledRaidWaitsForEvacuationAndProtectsTheShopUntilTheLastExit();
            DirectRaidAdmissionStartsWhileExistingCustomersEvacuate(false);
            DirectRaidAdmissionStartsWhileExistingCustomersEvacuate(true);
            ReloadBetweenEntriesPreservesTheArrivalIntervalAndHeadcount();
            BlockedScheduledEntryKeepsItsPlaceAndDoesNotRetargetARebuiltCore();
            Debug.Log("RAID_OBJECTIVES: preview, adjacency, face capacity, core defeat, cargo exit/drop, evacuation, scheduled entries, shop reopening and reload verified.");
        }

        [Test]
        public static void SiegeRequiresAFreeAdjacentFaceAndFinishesAfterReload()
        {
            var w = World();
            Place(w, "core", "dungeon-core", 6);
            Assert.That(w.Defense.TryAnnounceRaid("warehouse-raid", "core", out _), Is.False);
            Assert.That(w.Defense.TryAnnounceRaid("core-siege", "core", out var notice), Is.True);
            Assert.That(notice.Label, Is.Not.Empty);
            Assert.That(w.Defense.ActiveCount, Is.Zero);
            for (int i = 0; i < 3; i++) Assert.That(w.Defense.TrySendRaider(notice, Scout, At(0)), Is.True);
            w.Tick(2, Air);
            Assert.That(Core(w), Is.EqualTo(30), "No damage in transit.");
            Until(w, () => Working(w) == 1);
            Assert.That(Enumerable.Range(0, 3).Select(w.Defense.ReadInvader)
                .Single(a => a.Activity == RaidActivity.Working).X, Is.EqualTo(5));
            Assert.That(Core(w), Is.EqualTo(30));
            Edge(w, 6, BoundaryKind.ClosedDoor);
            w.Tick(2, Air);
            Assert.That(Core(w), Is.EqualTo(30), "No strike through the closed door.");
            // An unoccupied open door automatically shuts again during work. Keep this face accessible across reload.
            Edge(w, 6, BoundaryKind.Open);
            Until(w, () => w.Defense.CoreStrikes == 1);
            Assert.That(Core(w), Is.EqualTo(20));
            w.Tick(.4, Air);
            w = Reload(w);
            Assert.That(Core(w), Is.EqualTo(20));
            w.Tick(.4, Air);
            Assert.That(w.Defense.CoreStrikes, Is.EqualTo(1), "Reload duplicated an in-flight strike.");
            Until(w, () => w.Defense.DestroyedCores == 1);
            Assert.That(w.Defense.CoreStrikes, Is.EqualTo(3));
            Assert.That(Core(w), Is.Zero);
            Assert.That(w.Defense.TryAnnounceRaid("core-siege", "core", out _), Is.False);
            Until(w, () => w.Defense.ActiveCount == 0);
            Assert.That(w.Defense.Escaped, Is.EqualTo(3));
            Assert.That(Reload(w).Defense.DestroyedCores, Is.EqualTo(1));
        }

        [Test]
        public static void LootTravelsInTheRaidersBagAndCanBeRecovered()
        {
            var w = World();
            Place(w, "store", "warehouse", 6);
            Assert.That(w.Facilities.TryDepositItem("store", "wood", 3), Is.True);
            Assert.That(w.Defense.TryAnnounceRaid("warehouse-raid", "store", out var notice), Is.True);
            Assert.That(w.Defense.TrySendRaider(notice, Scout, At(0)), Is.True);
            Until(w, () => w.Defense.LootTaken > 0);
            var carrier = w.Defense.ReadInvader(0);
            Assert.That(carrier.X, Is.EqualTo(5));
            Assert.That(carrier.CargoItem, Is.EqualTo("wood"));
            Assert.That(carrier.CargoUnits, Is.EqualTo(2));
            Assert.That(carrier.Activity, Is.EqualTo(RaidActivity.Retreating));
            Assert.That(Stock(w).Count("wood"), Is.EqualTo(1));
            Assert.That(w.Defense.LootEscaped, Is.Zero);
            var intercepted = Reload(w);
            w = Reload(w);
            w.Tick(1, Air);
            Assert.That(w.Defense.ReadInvader(0).X, Is.LessThan(5));
            Assert.That(w.Defense.LootEscaped, Is.Zero);
            Until(w, () => w.Defense.ActiveCount == 0);
            Assert.That(w.Defense.LootEscaped, Is.EqualTo(2));
            Assert.That(w.Defense.LootTaken, Is.EqualTo(2));
            Assert.That(Stock(w).Count("wood"), Is.EqualTo(1));

            string captive = intercepted.Defense.ReadInvader(0).CharacterId;
            Assert.That(intercepted.Bodies.TryInjure(captive, "leg:left", 100), Is.True);
            Assert.That(intercepted.Bodies.TryInjure(captive, "leg:right", 100), Is.True);
            intercepted.Tick(.1, Air);
            Assert.That(intercepted.Defense.ActiveCount, Is.EqualTo(1));
            Assert.That(intercepted.Defense.ReadInvader(0).IsDowned, Is.True);
            Assert.That(intercepted.Defense.ReadInvader(0).Readiness, Is.Zero);
            Assert.That(intercepted.Defense.ReadInvader(0).CargoUnits, Is.Zero);
            Assert.That(intercepted.Defense.LootDropped, Is.EqualTo(2));
            Assert.That(intercepted.Defense.LootEscaped, Is.Zero);
            var recovered = Reload(intercepted);
            Assert.That(recovered.Construction.Ground.PileSnapshots.Single().Inventory.Count("wood"), Is.EqualTo(2));
            var legacy = GridWorldPersistence.CaptureForSceneReload(recovered);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, recovered, out var migrated, out var reason), Is.True, reason);
            Assert.That(migrated.Defense.Defeated, Is.Zero);
            Assert.That(migrated.Defense.DownedCount, Is.EqualTo(1));
            Assert.That(migrated.Defense.LootDropped, Is.EqualTo(2));
            Assert.That(migrated.Construction.Ground.PileSnapshots.Single().Inventory.Count("wood"), Is.EqualTo(2));
        }

        [Test]
        public static void DowningKeepsLootUntilGroundSpaceIsAvailable()
        {
            var world = World();
            Place(world, "store", "warehouse", 6);
            Assert.That(world.Facilities.TryDepositItem("store", "wood", 2), Is.True);
            Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "store", out var notice), Is.True);
            Assert.That(world.Defense.TrySendRaider(notice, Scout, At(0)), Is.True);
            Until(world, () => world.Defense.LootTaken == 2);
            for (int x = 0; x <= 5; x++)
                Assert.That(world.Construction.Ground.TryDrop(At(x), "wood", int.MaxValue), Is.True);
            Assert.That(world.TryRecruitCharacter(world.Defense.ReadInvader(0).CharacterId), Is.False);
            string downed = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.Bodies.TryInjure(downed, "leg:left", 100), Is.True);
            Assert.That(world.Bodies.TryInjure(downed, "leg:right", 100), Is.True);
            world.Tick(.1, Air);
            Assert.That(world.Defense.Defeated, Is.Zero);
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
            Assert.That(world.Defense.ReadInvader(0).IsDowned, Is.True);
            Assert.That(world.Defense.LootDropped, Is.Zero);
            world = Reload(world);
            world.Tick(.3, Air);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            var pending = saved.defense.pendingLoot.Single();
            Assert.That(pending.units, Is.EqualTo(2));
            Assert.That(pending.item, Is.EqualTo("wood"));
            var cell = pending.cell.Coordinate;
            pending.units++;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(world.Construction.Workforce.TryAdd("hauler", cell, 4), Is.True);
            Until(world, () => world.Defense.LootDropped == 2);
            var settled = Reload(world);
            Assert.That(settled.Defense.Defeated, Is.Zero);
            Assert.That(settled.Defense.ActiveCount, Is.EqualTo(1));
            Assert.That(settled.Defense.ReadInvader(0).IsDowned, Is.True);
            Assert.That(settled.Defense.LootEscaped, Is.Zero);
            Assert.That(settled.Defense.LootTaken, Is.EqualTo(2));
            Assert.That(GridWorldPersistence.CaptureForSceneReload(settled).defense.pendingLoot, Is.Empty);
            settled.Tick(.2, Air);
            Assert.That(settled.Defense.LootDropped, Is.EqualTo(2));
        }

        [Test]
        public static void ReservedUnitsStayWithTheConstructionWorker()
        {
            var w = World();
            Place(w, "store", "warehouse", 9);
            Assert.That(w.Facilities.TryDepositItem("store", "wood", 5), Is.True);
            var jobs = w.Construction;
            Assert.That(jobs.TryStart("table-job", "table", At(4), 0, out _), Is.True);
            Assert.That(jobs.Workforce.TryAdd("builder", At(0), 4), Is.True);
            Assert.That(jobs.Workforce.SetExternalDispatch("builder", true), Is.True);
            Assert.That(jobs.Workforce.TryAssignSite("builder", "table-job"), Is.True);
            Assert.That(Stock(w).Available("wood"), Is.EqualTo(1));
            Assert.That(w.Defense.TryAnnounceRaid("warehouse-raid", "store", out var notice), Is.True);
            Assert.That(w.Defense.TrySendRaider(notice, Scout, At(8)), Is.True);
            Until(w, () => w.Defense.LootTaken > 0);
            Assert.That(w.Defense.LootTaken, Is.EqualTo(1));
            Assert.That(Stock(w).Available("wood"), Is.Zero);
            Until(w, () => w.Facilities.TryGetSnapshot("table-job", out _));
            Assert.That(w.Defense.LootEscaped, Is.EqualTo(1));
        }

        [Test]
        public static void RebuiltTargetRejectsTheEarlierWarning()
        {
            var w = World();
            Place(w, "core", "dungeon-core", 6);
            Assert.That(w.Defense.TryAnnounceRaid("core-siege", "core", out var old), Is.True);
            Assert.That(w.Defense.TrySendRaider(old, Scout, At(0)), Is.True);
            w.Tick(.5, Air);
            Assert.That(w.TryRemove("core", out _, out _), Is.True);
            Place(w, "core", "dungeon-core", 6);
            Assert.That(w.Defense.TrySendRaider(old, Scout, At(0)), Is.False);
            w = Reload(w);
            Until(w, () => w.Defense.ActiveCount == 0);
            Assert.That(Core(w), Is.EqualTo(30));
        }

        [Test]
        public static void DownedCustomerIsCarriedOutBeforeTheRaidAcrossReload()
        {
            var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine), height: 3);
            Place(world, "shelf", "shop-shelf", 5);
            Place(world, "checkout", "shop-checkout", 12);
            Place(world, "store", "warehouse", 18);
            Assert.That(world.Facilities.TryDepositItem("shelf", "drinking-water", 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem("store", "wood", 4), Is.True);
            Assert.That(world.Shops.TryAdmit(At(0), 10, 1), Is.True);
            Until(world, () => world.Shops.Customers.Single().BasketUnits == 1);
            var guest = world.Shops.Customers.Single();
            Assert.That(world.Bodies.TryInjure(guest.CharacterId, "brain", 100), Is.True);
            Assert.That(world.Bodies.TryReadVitals(guest.CharacterId, out var vitals) && vitals.IsDowned, Is.True);
            Assert.That(world.Defense.TryScheduleRaid("warehouse-raid", "store", Scout, At(19), 1, 1, out var reason), Is.True, reason);
            Until(world, () =>
            {
                return world.Defense.Entered == 1 && world.Shops.Customers.Single().Cell.X < guest.Cell.X;
            });
            world = Reload(world);
            Assert.That(world.Defense.Entered, Is.EqualTo(1));
            Assert.That(world.Shops.Customers.Count, Is.EqualTo(1));
            Assert.That(world.Shops.IsEvacuating, Is.True);
            Until(world, () => world.Shops.Customers.Count == 0);
            Assert.That(world.Shops.TotalExited, Is.EqualTo(1));
            Assert.That(world.Shops.ReturnedUnits, Is.EqualTo(1));
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Until(world, () => world.Defense.Entered == 1);
        }

        [Test]
        public static void ScheduledRaidWaitsForEvacuationAndProtectsTheShopUntilTheLastExit()
        {
            const string cashier = ResidentNeedTests.Person, water = "drinking-water";
            var world = ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, height: 3);
            Place(world, "shelf", "shop-shelf", 3);
            Place(world, "checkout", "shop-checkout", 12);
            Place(world, "store", "warehouse", 18);
            Assert.That(world.Facilities.TryDepositItem("shelf", water, 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem("store", "wood", 4), Is.True);
            Assert.That(world.Shops.TryAssignCashier("checkout", cashier), Is.True);
            Assert.That(world.Shops.TryAdmit(At(0), 10, 1), Is.True);
            Until(world, () => world.Shops.Customers.Single().BasketUnits == 1);

            var entry = At(19);
            Assert.That(world.Defense.TryScheduleRaid("warehouse-raid", "store", Scout, entry, 2, 12, out var reason), Is.True, reason);
            Assert.That(world.Defense.TryScheduleRaid("warehouse-raid", "store", Scout, At(0), 3, 1, out reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            world.Tick(.1, Air);
            world = Reload(world);
            Assert.That(world.Defense.TryReadRaid(out var raid), Is.True);
            Assert.That(raid.Label, Is.Not.Empty);
            Assert.That(raid.TargetId, Is.EqualTo("store"));
            Assert.That(raid.InvaderKind, Is.EqualTo(Scout));
            Assert.That(raid.Entry, Is.EqualTo(entry));
            Assert.That(raid.Planned, Is.EqualTo(2));
            Assert.That(raid.Remaining, Is.EqualTo(1));
            Assert.That(raid.Active, Is.EqualTo(1));
            Assert.That(raid.WaitingForCustomers, Is.False);
            Assert.That(world.Shops.Customers.Count, Is.EqualTo(1), "Existing shoppers evacuate while the raid enters.");
            Assert.That(WaterUnits(world), Is.EqualTo(2), WaterOwners(world));
            var invalid = GridWorldPersistence.CaptureForSceneReload(world);
            invalid.shops.closed = false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False,
                "An operating shop cannot be restored alongside an active raid.");
            Assert.That(world.Shops.IsEvacuating, Is.True);
            Assert.That(world.Shops.TryAdmit(At(0), 10, 1), Is.False);
            Assert.That(world.Shops.TryReopen(), Is.False);
            Until(world, () => world.Shops.Customers.Count == 0);
            Assert.That(world.Shops.ReturnedUnits, Is.EqualTo(1));
            Assert.That(WaterUnits(world), Is.EqualTo(2), WaterOwners(world));
            world = Reload(world);
            Assert.That(world.Shops.ReturnedUnits, Is.EqualTo(1));
            Assert.That(WaterUnits(world), Is.EqualTo(2), WaterOwners(world));
            Assert.That(world.Shops.CompletedSales, Is.Zero);

            Until(world, () => world.Defense.Escaped == 1);
            Assert.That(world.Defense.TryReadRaid(out raid), Is.True);
            Assert.That(raid.Remaining, Is.EqualTo(1));
            Assert.That(raid.Active, Is.Zero);
            Assert.That(world.Defense.RaidInProgress, Is.True);
            Assert.That(world.Shops.TryReopen(), Is.False, "The second raider has yet to enter.");
            Until(world, () => world.Defense.Entered == 2);
            Assert.That(world.Defense.TryReadRaid(out raid), Is.True);
            Assert.That(raid.Remaining, Is.Zero);
            Assert.That(raid.Active, Is.EqualTo(1));
            Assert.That(world.Shops.TryReopen(), Is.False, "The final raider is still inside.");
            Until(world, () => world.Defense.Escaped == 2 && !world.Defense.RaidInProgress);
            Assert.That(world.Defense.LootEscaped, Is.EqualTo(4));
            Assert.That(Stock(world).Count("wood"), Is.Zero);
            Assert.That(world.Shops.TryReopen(), Is.True);
            Assert.That(world.Shops.TryAdmit(At(0), 10, 1), Is.True);
            Until(world, () => world.Shops.TotalExited == 2);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(3));
            Assert.That(world.Residents.GetRecentActivity(cashier).Where(row => row.KindId == "journal:checkout")
                .Sum(row => row.Count), Is.EqualTo(1));

            // Evacuation returns unpaid stock to the ground. Ordinary hauling may
            // already hold it or have delivered it to any accepting facility.
            // Needs are held full in this fixture, so consumption is not an owner.
            static long WaterUnits(GridWorld current) =>
                current.Facilities.Snapshots.Sum(f => (long)f.Inventory.Count(water)) +
                current.Construction.Workforce.WorkerSnapshots.Sum(w => (long)w.Bag.Count(water)) +
                current.Construction.Ground.PileSnapshots.Sum(p => (long)p.Inventory.Count(water)) +
                current.Shops.Customers.Sum(c => (long)c.BasketUnits);
            static string WaterOwners(GridWorld current) => "Physical water owners: " +
                string.Join("; ", current.Facilities.Snapshots.Select(f => $"facility:{f.Id}={f.Inventory.Count(water)}")) + "; " +
                string.Join("; ", current.Construction.Workforce.WorkerSnapshots.Select(w => $"worker:{w.Id}={w.Bag.Count(water)}")) +
                $"; ground={current.Construction.Ground.PileSnapshots.Sum(p => (long)p.Inventory.Count(water))}; " +
                $"basket={current.Shops.Customers.Sum(c => c.BasketUnits)}";
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void DirectRaidAdmissionStartsWhileExistingCustomersEvacuate(bool objective)
        {
            var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine), height: 3);
            Place(world, "shelf", "shop-shelf", 5);
            Place(world, "checkout", "shop-checkout", 12);
            Place(world, "store", "warehouse", 18);
            Assert.That(world.Facilities.TryDepositItem("shelf", "drinking-water", 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem("store", "wood", 4), Is.True);
            Assert.That(world.Shops.TryAdmit(At(0), 10, 1), Is.True);
            Until(world, () => world.Shops.Customers.Single().BasketUnits == 1);
            if (objective)
            {
                Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "store", out var notice), Is.True);
                Assert.That(world.Defense.TrySendRaider(notice, Scout, At(19)), Is.True);
            }
            else Assert.That(world.Defense.TryEnter(Scout, At(19), At(16)), Is.True);
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
            Assert.That(world.Shops.Customers.Count, Is.EqualTo(1));
            Assert.That(world.Shops.IsEvacuating, Is.True);
            world = Reload(world);
            Assert.That(world.Shops.TryAdmit(At(0), 10, 1), Is.False);
            Until(world, () => world.Shops.TotalExited == 1 && world.Defense.ActiveCount == 0);
            Assert.That(world.Shops.ReturnedUnits, Is.EqualTo(1));
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Shops.TryReopen(), Is.True);
        }

        [Test]
        public static void ReloadBetweenEntriesPreservesTheArrivalIntervalAndHeadcount()
        {
            const double interval = 8;
            var control = LocalScheduledWorld();
            Place(control, "store", "warehouse", 6);
            Assert.That(control.Facilities.TryDepositItem("store", "wood", 4), Is.True);
            Assert.That(control.Defense.TryScheduleRaid("warehouse-raid", "store", Scout, At(0), 2, interval, out var reason), Is.True, reason);
            Until(control, () => control.Defense.Entered == 1);
            string first = control.Defense.ReadInvader(0).CharacterId;
            control.Tick(2.8, Air);
            var restored = Reload(Reload(control));
            Assert.That(restored.Defense.ReadInvader(0).CharacterId, Is.EqualTo(first));
            Assert.That(restored.Defense.TryReadRaid(out var raid), Is.True);
            Assert.That(raid.Remaining, Is.EqualTo(1));
            for (int step = 29; step <= 81; step++)
            {
                control.Tick(.1, Air);
                restored.Tick(.1, Air);
                Assert.That(restored.Defense.Entered, Is.EqualTo(control.Defense.Entered), $"After {step} tenths since the first entry.");
                if (step < 79) Assert.That(restored.Defense.Entered, Is.EqualTo(1), "Second entry preceded its interval.");
            }
            Assert.That(control.Defense.Entered, Is.EqualTo(2));
            restored = Reload(restored);
            Until(restored, () => restored.Defense.Escaped == 2 && !restored.Defense.RaidInProgress);
            restored.Tick(interval, Air);
            Assert.That(restored.Defense.Entered, Is.EqualTo(2));
            Assert.That(restored.Defense.LootEscaped, Is.EqualTo(4));
            Assert.That(Stock(restored).Count("wood"), Is.Zero);
        }

        [Test]
        public static void BlockedScheduledEntryKeepsItsPlaceAndDoesNotRetargetARebuiltCore()
        {
            var world = MultiCellCoreScheduledWorld();
            Place(world, "core", "dungeon-core", 6);
            Assert.That(world.Defense.TryScheduleRaid("core-siege", "core", Scout, At(0), 2, .3, out var error), Is.True, error);
            Edge(world, 0, BoundaryKind.ClosedDoor);
            world.Tick(1, Air);
            // The local schedule retains its blocked entrance until that boundary opens.
            Until(world, () => world.Defense.TryReadRaid(out var arrived) && arrived.EntryBlocked);
            world = Reload(world);
            Assert.That(world.Defense.TryReadRaid(out var blocked), Is.True);
            Assert.That(blocked.EntryBlocked, Is.True);
            Assert.That(blocked.Remaining, Is.EqualTo(2));
            Assert.That(world.Shops.TryReopen(), Is.False);
            Edge(world, 0, BoundaryKind.OpenDoor);
            Until(world, () => world.Defense.Entered == 1);
            Assert.That(world.TryRemove("core", out _, out _), Is.True);
            Place(world, "core", "dungeon-core", 6);
            world = Reload(world);
            Until(world, () => !world.Defense.RaidInProgress);
            Assert.That(Core(world), Is.EqualTo(30));
            Assert.That(world.Defense.Escaped, Is.EqualTo(2));
            Assert.That(world.Shops.TryReopen(), Is.True);
        }

        private static GridWorld MultiCellCoreScheduledWorld() => AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
            "Assets/Settings/World/SandboxContent/WorldCatalog.asset").CreateWorld(20, 3,
                new CellData(TerrainKind.Ground, CellArea.Interior));

        // These contracts exercise local admission schedules. The GridSandbox definition
        // now configures Campaign readiness and intentionally rejects source-less plans.
        private static GridWorld LocalScheduledWorld() => AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
            "Assets/Settings/World/SandboxContent/WorldCatalog.asset").CreateWorld(20, 1,
                new CellData(TerrainKind.Ground, CellArea.Interior));
        private static CellCoord At(int x) => new(x, 0);
        private static GridWorld World() => AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset").CreateWorld();
        private static void Place(GridWorld w, string id, string kind, int x) =>
            Assert.That(w.Facilities.TryPlaceForSetup(id, kind, At(x), 0, out var error), Is.True, error);
        private static void Edge(GridWorld w, int x, BoundaryKind kind) =>
            Assert.That(w.TryChangeBoundary(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(kind), out _, out _), Is.True);
        private static int Working(GridWorld w) => Enumerable.Range(0, w.Defense.ActiveCount)
            .Count(i => w.Defense.ReadInvader(i).Activity == RaidActivity.Working);
        private static int Core(GridWorld w)
        { Assert.That(w.Facilities.TryGetSnapshot("core", out var target), Is.True); return target.CoreHealth; }
        private static InventorySnapshot Stock(GridWorld w)
        { Assert.That(w.Facilities.TryGetSnapshot("store", out var target), Is.True); return target.Inventory; }
        private static GridWorld Reload(GridWorld w)
        {
            var saved = GridWorldPersistence.CaptureForSceneReload(w);
            var roundTrip = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(roundTrip, w, out var loaded, out var error), Is.True, error);
            return loaded;
        }
        private static void Until(GridWorld w, System.Func<bool> condition)
        {
            for (int i = 0; i < 1800 && !condition(); i++) w.Tick(.1, Air);
            if (!condition())
            {
                string state = string.Join(", ", Enumerable.Range(0, w.Defense.ActiveCount).Select(w.Defense.ReadInvader)
                    .Select(actor => $"{actor.Activity}@{actor.X},{actor.Y} targeting {actor.TargetId} down={actor.IsDowned}"));
                Assert.Fail($"Expected raid transition did not occur. Raid {state} entered={w.Defense.Entered} escaped={w.Defense.Escaped} strikes={w.Defense.CoreStrikes} destroyed={w.Defense.DestroyedCores} customers={w.Shops.Customers.Count}");
            }
        }
    }
}
