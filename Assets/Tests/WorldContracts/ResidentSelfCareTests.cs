using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentSelfCareTests
    {
        private const string Person = "carrier", Site = "work", Depot = "stock", Table = "dining";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static readonly BoundaryCoord Door = new BoundaryCoord(8, 0, BoundaryAxis.Vertical);

        public static void Verify()
        {
            RestBeforeWorkWhileAnUnavailableBedLeavesWorkPossible(true);
            RestBeforeWorkWhileAnUnavailableBedLeavesWorkPossible(false);
            CriticalHungerSwitchesFromBedOnlyAfterFoodCanBeSecured();
            SecuresFoodBeforeInterruptingWorkAndYieldsToGasAfterReload();
            DeliversCarriedMaterialsBeforeTakingASeat();
            VisitorCommandsCannotConsumeAnEnrolledResidentsPortion();
            DiningOwnershipSurvivesEnrollmentAndLegacySeatsCanBeReleased();
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void RestBeforeWorkWhileAnUnavailableBedLeavesWorkPossible(bool offerBed)
        {
            const string resident = ResidentNeedTests.Person;
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, "need:sleep", .45f, 0);
                settings.FindProperty("freeSeconds").floatValue = 0;
            });
            var construction = world.Construction;
            Assert.That(construction.TryAddSupply(Depot, new CellCoord(0, 0), 8, out var why), Is.True, why);
            Assert.That(construction.TryDepositSupply(Depot, "wood", 4), Is.True);
            Assert.That(construction.TryStart(Site, "table", new CellCoord(15, 0), 0, out why), Is.True, why);
            if (offerBed)
                Assert.That(world.Facilities.TryPlaceForSetup("bedside", "bed", new CellCoord(5, 0), 0, out why), Is.True, why);
            world.Tick(.2, Ambient);
            Assert.That(world.Residents.TryRead(resident, out var actor), Is.True);
            if (offerBed)
            {
                Assert.That(actor.TargetId, Is.EqualTo("bedside"));
                Assert.That(actor.WorkOrders, Is.Zero);
            }
            else Assert.That(actor.WorkOrders, Is.Positive);
        }

        [Test]
        public static void CriticalHungerSwitchesFromBedOnlyAfterFoodCanBeSecured()
        {
            const string resident = ResidentNeedTests.Person;
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, "need:sleep", .4f, 0);
                ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, .9f, .04f);
            });
            Assert.That(world.Facilities.TryPlaceForSetup("patient-bed", "bed", new CellCoord(2, 0), 0, out var why), Is.True, why);
            Assert.That(world.Facilities.TryPlaceForSetup(Table, "table", new CellCoord(8, 0), 0, out why), Is.True, why);
            world.Tick(19, Ambient);
            Assert.That(ResidentNeedTests.Read(world, resident, ResidentNeedTests.Hunger), Is.LessThan(.2));
            Assert.That(world.Facilities.TryGetSnapshot("patient-bed", out var bed) && bed.OccupiedSeats == 1, Is.True,
                "An empty canteen must not evict the resident.");
            Assert.That(world.Facilities.TryDepositItem(Table, "meal", 1), Is.True);
            for (int i = 0; i < 200; i++)
            {
                world.Tick(.1, Ambient);
                if (world.Residents.TryRead(resident, out var actor) && actor.TargetId == Table)
                    Assert.That(world.Facilities.TryGetSnapshot("patient-bed", out bed) && bed.OccupiedSeats == 0, Is.True);
                if (actor.Meals == 1) break;
            }
            Assert.That(world.Residents.TryRead(resident, out var fed) && fed.Meals == 1, Is.True);
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var canteen) && canteen.Inventory.Count("meal") == 0, Is.True);
        }

        private static GridWorld Hall(int depotX)
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var schedule = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            try
            {
                using var settings = new SerializedObject(schedule);
                // This fixture checks the retained-control branch during a long delivery.
                settings.FindProperty("baseMood").floatValue = 1f;
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, .9f, .2f);
                ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Thirst, 1, 0);
                settings.FindProperty("freeSeconds").floatValue = 0;
                settings.ApplyModifiedPropertiesWithoutUndo();
                using var content = new SerializedObject(catalog);
                content.FindProperty("residentRoutine").objectReferenceValue = schedule;
                content.ApplyModifiedPropertiesWithoutUndo();
                var world = catalog.CreateWorld(128, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                Assert.That(world.Construction.TryAddSupply(Depot, new CellCoord(depotX, 0), 8, out var reason), Is.True, reason);
                Assert.That(world.Construction.TryDepositSupply(Depot, "wood", 4), Is.True);
                Assert.That(world.Construction.TryStart(Site, "table", new CellCoord(114, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryPlaceForSetup(Table, "table", new CellCoord(2, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Construction.Workforce.TryAdd(Person, new CellCoord(12, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Person), Is.True);
                return world;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(schedule);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }
        private static ResidentSnapshot Actor(GridWorld world)
        {
            Assert.That(world.Residents.TryRead(Person, out var actor), Is.True);
            return actor;
        }
        private static ConstructionWorkerSnapshot Worker(GridWorld world)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(Person, out var worker), Is.True);
            return worker;
        }
        private static void Until(GridWorld world, Func<bool> condition, string reason, EnvironmentStepInputs inputs = null)
        {
            for (int i = 0; i < 1500 && !condition(); i++) world.Tick(.1, inputs ?? Ambient);
            Assert.That(condition(), Is.True, reason);
        }
        private static int Seats(GridWorld world)
        {
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var table), Is.True);
            return table.OccupiedSeats;
        }

        [Test]
        public static void SecuresFoodBeforeInterruptingWorkAndYieldsToGasAfterReload()
        {
            var world = Hall(94);
            Assert.That(world.TryChangeBoundary(Door, new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            Until(world, () => Actor(world).SelfCareStatus == "No seat with available stock #food", "Empty table must leave the worker on the job.");
            Assert.That(world.Construction.Workforce.AssignedUnits(Site, "wood"), Is.EqualTo(4));
            Assert.That(world.Facilities.TryDepositItem(Table, "meal", 1), Is.True);
            Until(world, () => Actor(world).SelfCareStatus == "No reachable service for #food", "A wall must protect the current order from an infeasible interruption.");
            Assert.That(Seats(world), Is.Zero);
            Assert.That(world.Construction.Workforce.AssignedUnits(Site, "wood"), Is.EqualTo(4));
            Assert.That(world.TryChangeBoundary(Door, new CellBoundary(BoundaryKind.OpenDoor), out _, out _), Is.True);
            Until(world, () => Seats(world) == 1, "Opening the door must let the resident reserve food.");
            Assert.That(Actor(world).SelfCareStatus, Is.EqualTo("Urgent self-care"));
            Assert.That(world.Construction.Workforce.AssignedUnits(Site, "wood"), Is.Zero);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var issue), Is.True, issue);
            Assert.That(Seats(loaded), Is.EqualTo(1));
            Assert.That(loaded.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, Worker(loaded).Cell, 100, out _, out issue), Is.True, issue);
            Until(loaded, () => Actor(loaded).Evacuating, "Gas must preempt the self-care meal.");
            Assert.That(Seats(loaded), Is.Zero);
            Assert.That(Actor(loaded).Meals, Is.Zero);
            var vents = new EnvironmentSource[loaded.Grid.CellCount];
            for (int x = 0; x < vents.Length; x++)
                vents[x] = new EnvironmentSource(new CellCoord(x, 0), EnvironmentChannels.Ventilation, 100);
            Until(loaded, () => Actor(loaded).Meals == 1, "After clearance the resident must consume the real portion.",
                new EnvironmentStepInputs(20, 70, vents));
            Assert.That(ResidentNeedTests.Read(loaded, Person, ResidentNeedTests.Hunger), Is.GreaterThan(.2));
            Assert.That(loaded.Facilities.TryGetSnapshot(Table, out var table), Is.True);
            Assert.That(table.Inventory.Count("meal"), Is.Zero);
            Until(loaded, () => loaded.Construction.Workforce.AssignedUnits(Site, "wood") == 4, "Construction must resume.");
        }

        [Test]
        public static void VisitorCommandsCannotConsumeAnEnrolledResidentsPortion()
        {
            var world = Hall(94);
            var dining = world.Facilities;
            Assert.That(dining.TryDepositItem(Table, "meal", 2), Is.True);
            Assert.That(dining.TryReserveSeat(Table, Person, out _), Is.False);
            Assert.That(Seats(world), Is.Zero);
            Assert.That(dining.TryReserveSeat(Table, "visitor", out _), Is.True);
            Assert.That(dining.TryEat(Table, "visitor", "meal"), Is.True);
            Assert.That(dining.TryReleaseSeat(Table, "visitor"), Is.True);
            Until(world, () => Actor(world).TargetId == Table, "The resident should reserve the remaining portion.");

            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var error), Is.True, error);
            var table = loaded.Facilities;
            Assert.That(table.TryReserveSeat(Table, Person, out _), Is.False);
            Assert.That(table.TryEat(Table, Person, "meal"), Is.False);
            Assert.That(table.TryReleaseSeat(Table, Person), Is.False);
            Assert.That(table.TryGetSnapshot(Table, out var reserved), Is.True);
            Assert.That(reserved.Inventory.Count("meal"), Is.EqualTo(1));
            Assert.That(reserved.OccupiedSeats, Is.EqualTo(1));
            Assert.That(Actor(loaded).Meals, Is.Zero);
            Until(loaded, () => Actor(loaded).Meals == 1, "Only arrival and consumption should complete the meal.");
            Assert.That(ResidentNeedTests.Read(loaded, Person, ResidentNeedTests.Hunger), Is.GreaterThan(.2));
            Assert.That(table.TryGetSnapshot(Table, out var eaten), Is.True);
            Assert.That(eaten.Inventory.Count("meal"), Is.Zero);
            Assert.That(eaten.OccupiedSeats, Is.Zero);
        }

        [Test]
        public static void DiningOwnershipSurvivesEnrollmentAndLegacySeatsCanBeReleased()
        {
            var world = Hall(94);
            const string arrival = "arrival";
            Assert.That(world.Construction.Workforce.TryAdd(arrival, new CellCoord(3, 0), 4), Is.True);
            Assert.That(world.Facilities.TryReserveSeat(Table, arrival, out int seat), Is.True);
            Assert.That(world.Residents.TryEnroll(arrival), Is.False);
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var occupied), Is.True);
            Assert.That(occupied.SeatHolder(seat), Is.EqualTo(arrival));

            var save = GridWorldPersistence.CaptureForSceneReload(world);
            // Older saves could contain a visitor seat under an already enrolled resident's ID.
            Array.Find(save.industry.facilities, row => row.id == Table).seats[seat] = Person;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var legacy, out var reason), Is.True, reason);
            Assert.That(legacy.Facilities.TryDepositItem(Table, "meal", 1), Is.True);
            Assert.That(legacy.Facilities.TryEat(Table, Person, "meal"), Is.False);
            Assert.That(legacy.Facilities.TryReleaseSeat(Table, Person), Is.True);
            Until(legacy, () => Actor(legacy).Meals == 1, "The legacy owner should resume normal dining after release.");

            Assert.That(world.Facilities.TryReleaseSeat(Table, arrival), Is.True);
            Assert.That(world.Residents.TryEnroll(arrival), Is.True);
            Assert.That(world.Facilities.TryReserveSeat(Table, arrival, out _), Is.False);
        }

        [Test]
        public static void DeliversCarriedMaterialsBeforeTakingASeat()
        {
            var world = Hall(13);
            Until(world, () => Worker(world).Bag.Count("wood") == 4, "Worker must physically collect the delivery.");
            Assert.That(world.Facilities.TryDepositItem(Table, "meal", 1), Is.True);
            Until(world, () => Actor(world).SelfCareStatus == "Finishing delivery before self-care", "Hunger should arise in transit.");
            Assert.That(Seats(world), Is.Zero);
            Assert.That(world.Construction.Workforce.AssignedUnits(Site, "wood"), Is.EqualTo(4));
            Until(world, () => Seats(world) == 1, "Worker must take the free seat after unloading.");
            Assert.That(Worker(world).Bag.Total, Is.Zero);
            Assert.That(world.Construction.SiteSnapshots[0].Delivered.Count("wood"), Is.EqualTo(4));
            Until(world, () => Actor(world).Meals == 1, "The delivered materials must not prevent eating.");
        }
    }
}
