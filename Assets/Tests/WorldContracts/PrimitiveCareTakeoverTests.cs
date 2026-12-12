using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PrimitiveCareTakeoverTests
    {
        private const string Person = "takeover-resident", Bed = "takeover-bed", Table = "takeover-table", Warehouse = "takeover-store";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [TestCase("need:hygiene")]
        [TestCase("need:thirst")]
        public void BedReleasesItsSeatWhenNaturalCareTakesOverAndLaterMealsStillReserve(string need)
        {
            var world = SleepingWorld(water: true);
            world = RestoreNeeds(world, ("need:sleep", .8), (need, .03));
            Until(world, () => Read(world).ActivityId == (need == "need:hygiene" ? "activity:wash" : "activity:drink"),
                "The real natural-water care must take over the bed.");
            Assert.That(BedSeats(world), Is.Zero, "Seatless care must not restore the old bed claim.");
            Until(world, () => Need(world, need) > .4, "Natural care must finish through actual water consumption.");
            Assert.That(BedSeats(world), Is.Zero);
            FinishOrdinaryMeal(world);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BedReleasesItsSeatWhenStoredMealTakesOver(bool stockpile)
        {
            var world = SleepingWorld(water: false);
            string reason;
            if (stockpile) Assert.That(world.Construction.TryAddSupply(Warehouse, new CellCoord(8, 1), 8, out reason), Is.True, reason);
            else Assert.That(world.Facilities.TryPlaceForSetup(Warehouse, "demo-start-storage", new CellCoord(8, 1), 0, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply(Warehouse, "survival:preserved_food", 1), Is.True);
            world = RestoreNeeds(world, ("need:sleep", .8), ("need:hunger", .03));
            Until(world, () => Read(world).TargetId == Warehouse, "The real warehouse pickup must replace sleep.");
            Assert.That(BedSeats(world), Is.Zero);
            int meals = Read(world).Meals;
            Until(world, () => Read(world).Meals > meals, "The reserved physical warehouse meal must be consumed.");
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == Warehouse).Inventory.Count("survival:preserved_food"), Is.Zero);
            FinishOrdinaryMeal(world);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StoredDrinkingWaterWithoutAServiceSeatMovesAndConsumesOneSafeUnit(bool stockpile)
        {
            var world = SleepingWorld(water: true);
            string reason;
            if (stockpile) Assert.That(world.Construction.TryAddSupply(Warehouse, new CellCoord(12, 1), 8, out reason), Is.True, reason);
            else Assert.That(world.Facilities.TryPlaceForSetup(Warehouse, "demo-start-storage", new CellCoord(12, 1), 0, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply(Warehouse, "drinking-water", 1), Is.True);
            Assert.That(world.Construction.TryAddSupply("nearby-raw-water", new CellCoord(10, 1), 8, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("nearby-raw-water", "raw-water", 1), Is.True);
            long pool = world.Liquids.TotalUnits;
            int meals = Read(world).Meals;
            world = RestoreNeeds(world, ("need:sleep", .8), ("need:thirst", .03));
            Assert.That(world.Construction.Workforce.TryReadWorker(Person, out var before), Is.True);
            Until(world, () => Read(world).ActivityId == "activity:drink" && Read(world).TargetId == Warehouse,
                "Safe stored drinking water must be selected before the closer raw-water stock or natural pool.");
            Assert.That(BedSeats(world), Is.Zero);
            Assert.That(Stored(world, Warehouse, "drinking-water"), Is.EqualTo(1), "Selection must reserve, not consume remotely.");
            Until(world, () => Need(world, "need:thirst") > .4, "Actual pickup must consume the reserved drinking water and relieve thirst.");
            Assert.That(world.Construction.Workforce.TryReadWorker(Person, out var after), Is.True);
            Assert.That(after.Cell.X, Is.GreaterThan(before.Cell.X), "The resident must approach the actual supply before consumption.");
            Assert.That(Stored(world, Warehouse, "drinking-water"), Is.Zero);
            Assert.That(Stored(world, "nearby-raw-water", "raw-water"), Is.EqualTo(1));
            Assert.That(world.Liquids.TotalUnits, Is.EqualTo(pool));
            Assert.That(Read(world).Meals, Is.EqualTo(meals), "Drinking must retain its non-meal purpose.");
        }

        [Test]
        public void PreferredSafePickupAboveEmergencyThresholdSurvivesJsonReloadAndConsumesOnlyOnArrival()
        {
            var action=AssetDatabase.LoadAssetAtPath<ResidentMealSO>("Assets/Settings/World/WaterCycle/Water action-activity_drink.asset");
            Assert.That(action,Is.Not.Null);
            using(var settings=new SerializedObject(action))
                Assert.That(settings.FindProperty("preferDirectPickup").boolValue,Is.True,"The actual Demo water action must author direct pickup preference.");
            var world=SleepingWorld(water:true);
            Assert.That(world.Facilities.TryPlaceForSetup(Warehouse,"demo-start-storage",new CellCoord(10,1),0,out var reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply(Warehouse,"drinking-water",1),Is.True);
            Assert.That(world.Construction.TryAddSupply("nearby-raw-water",new CellCoord(5,1),8,out reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply("nearby-raw-water","raw-water",1),Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("distant-drink-table","table",new CellCoord(17,1),0,out reason),Is.True,reason);
            Assert.That(world.Facilities.TryDepositItem("distant-drink-table","drinking-water",1),Is.True);
            long pool=world.Liquids.TotalUnits;
            int meals=Read(world).Meals;
            world=RestoreNeeds(world,("need:sleep",.8),("need:thirst",.4));
            Assert.That(world.Construction.Workforce.TryReadWorker(Person,out var before),Is.True);
            Until(world,()=>Read(world).ActivityId=="activity:drink" && Read(world).TargetId==Warehouse,
                "Safe direct pickup must precede distant seated service above the emergency threshold.");
            Assert.That(BedSeats(world),Is.Zero);
            Assert.That(Stored(world,Warehouse,"drinking-water"),Is.EqualTo(1));
            Assert.That(Available(world,Warehouse,"drinking-water"),Is.Zero,"The selected physical unit must be reserved before saving.");
            string json=JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
            var saved=JsonUtility.FromJson<GridWorldSaveData>(json);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);
            world=loaded;
            Assert.That(Stored(world,Warehouse,"drinking-water"),Is.EqualTo(1),"Reload must not consume a pending pickup remotely.");
            Until(world,()=>Need(world,"need:thirst")>.6,"The restored resident must approach and consume the safe unit.");
            Assert.That(world.Construction.Workforce.TryReadWorker(Person,out var after),Is.True);
            Assert.That(after.Cell.X,Is.GreaterThan(before.Cell.X));
            for(int i=0;i<20;i++)world.Tick(.1,Ambient);
            Assert.That(Stored(world,Warehouse,"drinking-water"),Is.Zero);
            Assert.That(Stored(world,"nearby-raw-water","raw-water"),Is.EqualTo(1));
            Assert.That(world.Facilities.TryGetSnapshot("distant-drink-table",out var table),Is.True);
            Assert.That(table.Inventory.Count("drinking-water"),Is.EqualTo(1));
            Assert.That(world.Liquids.TotalUnits,Is.EqualTo(pool));
            Assert.That(Read(world).Meals,Is.EqualTo(meals));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void UrgentDrinkInterruptsLoadedDeliveryPreservesCargoAndResumesAfterReload(bool restock, bool nearlyThere = false)
        {
            var world=SleepingWorld(water:false,beginSleeping:false);
            world=RestoreNeeds(world,("need:sleep",1),("need:hunger",1),("need:thirst",1));
            Assert.That(world.Residents.TrySetSchedule(Person,0,24,ResidentScheduleSlot.Work),Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Person,ResidentWorkKinds.Construction,1),Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Person,ResidentWorkKinds.Hauling,1),Is.True);
            Assert.That(world.Construction.TryAddSupply("work-materials",new CellCoord(10,1),8,out var reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply("work-materials","wood",4),Is.True);
            if(restock)
            {
                Assert.That(world.Facilities.TryPlaceForSetup("pending-work","demo-start-storage",new CellCoord(13,1),0,out reason),Is.True,reason);
                Assert.That(world.Facilities.TryRequestStock("pending-work","wood",4),Is.True);
            }
            else Assert.That(world.Construction.TryStart("pending-work","table",new CellCoord(15,1),0,out reason),Is.True,reason);
            Until(world,()=>world.Construction.Workforce.WorkerSnapshots.Single(w=>w.Id==Person).Bag.Count("wood")>0,"The worker must physically pick up construction cargo.");
            int carried=world.Construction.Workforce.WorkerSnapshots.Single(w=>w.Id==Person).Bag.Count("wood");
            Assert.That(world.Construction.TryAddSupply(Warehouse,new CellCoord(9,1),8,out reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply(Warehouse,"drinking-water",1),Is.True);
            if (nearlyThere)
            {
                world=RestoreNeeds(world,("need:thirst",.39));
                Until(world,()=>world.Facilities.TryGetSnapshot("pending-work",out var destination) &&
                    destination.Inventory.Count("wood")==4,"A loaded worker should complete a nearby delivery at the start of the care band.");
                Assert.That(Stored(world,Warehouse,"drinking-water"),Is.EqualTo(1));
                Until(world,()=>Stored(world,Warehouse,"drinking-water")==0,"The pending drink should follow delivery.");
                return;
            }
            world=RestoreNeeds(world,("need:thirst",.03));
            Until(world,()=>Read(world).ActivityId=="activity:drink" && Read(world).TargetId==Warehouse,"Urgent thirst must interrupt the loaded delivery before arrival.");
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single(w=>w.Id==Person).Bag.Count("wood"),Is.EqualTo(carried));
            Assert.That(Stored(world,Warehouse,"drinking-water"),Is.EqualTo(1));
            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);world=loaded;
            Until(world,()=>Need(world,"need:thirst")>.4,"The loaded worker must physically reach and consume the drink after reload.");
            Assert.That(Stored(world,Warehouse,"drinking-water"),Is.Zero);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single(w=>w.Id==Person).Bag.Count("wood"),Is.EqualTo(carried));
            bool Delivered()=>world.Facilities.TryGetSnapshot("pending-work",out var node) && (!restock || node.Inventory.Count("wood")==4);
            for(int i=0;i<500 && !Delivered();i++)
            {
                world.Tick(.1,Ambient);
                if(restock)Assert.That(Stored(world,"work-materials","wood"),Is.Zero,"Resuming delivery must not return the same load to storage first.");
            }
            Assert.That(Delivered(),Is.True,"After care the preserved materials must reach the actual consumer.");
            if(restock)Assert.That(Stored(world,"work-materials","wood"),Is.Zero,"The loaded materials must not take an unnecessary return trip before delivery.");
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single(w=>w.Id==Person).Bag.Count("wood"),Is.Zero);
        }

        [Test]
        public void StoredRawWaterIsEmergencyOnlyAndRestoresWithoutDuplicatingConsumption()
        {
            var world=SleepingWorld(water:false);
            Assert.That(world.Construction.TryAddSupply(Warehouse,new CellCoord(12,1),8,out var reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply(Warehouse,"raw-water",1),Is.True);
            world=RestoreNeeds(world,("need:sleep",.8),("need:thirst",.4));
            for(int i=0;i<30;i++)world.Tick(.1,Ambient);
            Assert.That(Available(world,Warehouse,"raw-water"),Is.EqualTo(1),"Raw water must retain its emergency gate.");
            int meals=Read(world).Meals;
            world=RestoreNeeds(world,("need:thirst",.03));
            Until(world,()=>Read(world).TargetId==Warehouse && Read(world).ActivityId=="activity:drink","Stored raw water must be available during thirst emergency without a lake or service seat.");
            Assert.That(Stored(world,Warehouse,"raw-water"),Is.EqualTo(1));
            Assert.That(Available(world,Warehouse,"raw-water"),Is.Zero);
            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);
            world=loaded;
            Until(world,()=>Need(world,"need:thirst")>.4,"Physical raw water pickup must relieve thirst after restore.");
            Assert.That(Stored(world,Warehouse,"raw-water"),Is.Zero);
            Assert.That(Read(world).Meals,Is.EqualTo(meals));
        }

        [Test]
        public void ActiveUnloadedWorkCanYieldToSafePickupAndCancellationReleasesTheDrink()
        {
            var world=SleepingWorld(water:false);
            world=RestoreNeeds(world,("need:sleep",1),("need:hunger",1),("need:thirst",1));
            Assert.That(world.Residents.TrySetSchedule(Person,0,24,ResidentScheduleSlot.Work),Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Person,ResidentWorkKinds.Construction,1),Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Person,ResidentWorkKinds.Hauling,1),Is.True);
            Assert.That(world.Construction.TryAddSupply("work-materials",new CellCoord(10,1),8,out var reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply("work-materials","wood",4),Is.True);
            Assert.That(world.Construction.TryStart("pending-work","table",new CellCoord(13,1),0,out reason),Is.True,reason);
            Until(world,()=>Read(world).ActivityId=="activity:work","The resident must actually start work before care is requested.");
            Assert.That(world.Construction.Workforce.TryReadWorker(Person,out var worker),Is.True);
            Assert.That(worker.Bag.Count("wood"),Is.Zero,"This boundary concerns an active worker without carried goods.");
            Assert.That(world.Construction.TryAddSupply(Warehouse,new CellCoord(9,1),8,out reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply(Warehouse,"drinking-water",1),Is.True);
            world=RestoreNeeds(world,("need:thirst",.03));
            Until(world,()=>Read(world).ActivityId=="activity:drink" && Read(world).TargetId==Warehouse,
                "An active unloaded worker must be able to reserve safe direct care.");
            Assert.That(Stored(world,Warehouse,"drinking-water"),Is.EqualTo(1));
            Assert.That(Available(world,Warehouse,"drinking-water"),Is.Zero);
            Assert.That(world.Residents.TryUnenroll(Person),Is.True);
            Assert.That(Stored(world,Warehouse,"drinking-water"),Is.EqualTo(1));
            Assert.That(Available(world,Warehouse,"drinking-water"),Is.EqualTo(1),"Cancelling care must release its reservation without consumption.");
            Assert.That(Stored(world,"work-materials","wood"),Is.EqualTo(4),"Interrupting the unloaded approach must preserve its physical materials.");
        }

        [Test]
        public void StoredDrinkCancellationReleasesItsReservationAndReloadConsumesItOnce()
        {
            var world = SleepingWorld(water: false);
            Assert.That(world.Construction.TryAddSupply(Warehouse, new CellCoord(12, 1), 8, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply(Warehouse, "drinking-water", 1), Is.True);
            world = RestoreNeeds(world, ("need:sleep", .8), ("need:thirst", .03));
            Until(world, () => Read(world).ActivityId == "activity:drink" && Read(world).TargetId == Warehouse,
                "Expected an actual reserved warehouse drink before cancellation.");
            Assert.That(Available(world, Warehouse, "drinking-water"), Is.Zero);
            Assert.That(world.Residents.TryUnenroll(Person), Is.True);
            Assert.That(Stored(world, Warehouse, "drinking-water"), Is.EqualTo(1));
            Assert.That(Available(world, Warehouse, "drinking-water"), Is.EqualTo(1), "Cancellation must release the physical unit.");
            Assert.That(world.Residents.TryEnroll(Person), Is.True);
            Until(world, () => Read(world).ActivityId == "activity:drink" && Read(world).TargetId == Warehouse,
                "The released unit must support the next genuine pickup attempt.");
            int meals = Read(world).Meals;
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var error), Is.True, error);
            world = loaded;
            Assert.That(Stored(world, Warehouse, "drinking-water"), Is.EqualTo(1), "A pending pickup is not a consumed serving.");
            Until(world, () => Need(world, "need:thirst") > .4, "The restored resident must reselect and complete its real drink.");
            Assert.That(Stored(world, Warehouse, "drinking-water"), Is.Zero);
            Assert.That(Read(world).Meals, Is.EqualTo(meals));
            saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out loaded, out error), Is.True, error);
            world = loaded;
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(Stored(world, Warehouse, "drinking-water"), Is.Zero);
            Assert.That(Read(world).Meals, Is.EqualTo(meals));
        }

        private static int Stored(GridWorld world, string supply, string item) =>
            world.Construction.SupplySnapshots.Single(s => s.Id == supply).Inventory.Count(item);

        [TestCase(.02, true)]
        [TestCase(.23, false)]
        public void MoreUrgentDrinkCanReplaceMealTravelWithoutOscillatingOrLosingFood(double thirst, bool replaces)
        {
            var world = SleepingWorld(water: false, beginSleeping: false);
            Assert.That(world.Facilities.TryDepositItem(Table, "ration-plate", 1), Is.True);
            world = RestoreNeeds(world, ("need:hunger", .25), ("need:thirst", 1), ("need:sleep", 1));
            Until(world, () => Read(world).ActivityId == "activity:eat" && Read(world).TargetId == Table,
                "The resident must first reserve a real meal and start travelling.");
            Assert.That(world.Construction.TryAddSupply(Warehouse, new CellCoord(9, 1), 8, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply(Warehouse, "drinking-water", 1), Is.True);
            world = RestoreNeeds(world, ("need:hunger", .25), ("need:thirst", thirst));
            int meals = Read(world).Meals;
            if (replaces)
            {
                Until(world, () => Read(world).ActivityId == "activity:drink", "A clearly more urgent drink must replace the pending meal visit.");
                Assert.That(Read(world).Meals, Is.EqualTo(meals));
                Assert.That(world.Facilities.TryGetSnapshot(Table, out var table), Is.True);
                Assert.That(table.OccupiedSeats, Is.Zero);
                Assert.That(table.Inventory.Count("ration-plate"), Is.EqualTo(1), "Cancelling the visit must preserve the uneaten food.");
                Until(world, () => Need(world, "need:thirst") > .4, "The replacement must reach and consume its reserved water.");
                Assert.That(Stored(world, Warehouse, "drinking-water"), Is.Zero);
            }
            else
            {
                for (int i = 0; i < 10; i++) world.Tick(.1, Ambient);
                Assert.That(Read(world).ActivityId, Is.EqualTo("activity:eat"), "Similar urgency must retain the existing meal instead of oscillating.");
                Assert.That(Available(world, Warehouse, "drinking-water"), Is.EqualTo(1));
            }
            Until(world, () => Read(world).Meals > meals, "The original food must remain available for actual consumption.");
        }
        [TestCase(true)]
        [TestCase(false)]
        public void DirectFoodPickupCanYieldToDrinkAndFailedReplacementKeepsItsClaim(bool waterAvailable)
        {
            var world=SleepingWorld(water:false,beginSleeping:false,thirstDrain:.1f);
            Assert.That(world.Construction.TryAddSupply("direct-food",new CellCoord(12,1),8,out var reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply("direct-food","survival:preserved_food",1),Is.True);
            Assert.That(world.Construction.TryAddSupply(Warehouse,new CellCoord(9,1),8,out reason),Is.True,reason);
            if(waterAvailable)Assert.That(world.Construction.TryDepositSupply(Warehouse,"drinking-water",1),Is.True);
            world=RestoreNeeds(world,("need:hunger",.18),("need:thirst",.3),("need:sleep",1));
            Until(world,()=>Read(world).ActivityId=="activity:eat" && Read(world).TargetId=="direct-food",
                "The resident must reserve actual seatless food before its thirst overtakes hunger.");
            Assert.That(Available(world,"direct-food","survival:preserved_food"),Is.Zero);
            int meals=Read(world).Meals;
            if(waterAvailable)
            {
                Until(world,()=>Read(world).ActivityId=="activity:drink","A more urgent drink must replace an existing direct pickup.");
                Assert.That(Read(world).Meals,Is.EqualTo(meals));
                Assert.That(Available(world,"direct-food","survival:preserved_food"),Is.EqualTo(1));
                Assert.That(Available(world,Warehouse,"drinking-water"),Is.Zero,"Stopping the old pickup must not cancel the replacement drink.");
                var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out reason),Is.True,reason);
                world=loaded;
                Until(world,()=>Stored(world,Warehouse,"drinking-water")==0,"Reloaded care must consume exactly the physical drink.");
            }
            else
            {
                for(int i=0;i<25;i++)world.Tick(.1,Ambient);
                Assert.That(Read(world).ActivityId,Is.EqualTo("activity:eat"));
                Assert.That(Available(world,"direct-food","survival:preserved_food"),Is.Zero,"Rejected care must retain the old reservation.");
            }
            Until(world,()=>Read(world).Meals==meals+1,"The preserved food must still be eaten once.");
            Assert.That(Stored(world,"direct-food","survival:preserved_food"),Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PendingToiletTripUsesNewCloserAvailableSeatWithoutLosingItsOriginalClaim(bool usable)
        {
            var world=SleepingWorld(water:false,beginSleeping:false);
            Assert.That(world.Facilities.TryPlaceForSetup("far-toilet","toilet",new CellCoord(12,1),0,out var reason),Is.True,reason);
            world=RestoreNeeds(world,("need:excretion",.03),("need:sleep",1),("need:thirst",1),("need:hunger",1));
            Until(world,()=>Read(world).TargetId=="far-toilet","The old, more distant toilet must be reserved first.");
            Assert.That(world.Facilities.TryPlaceForSetup("near-toilet",usable?"toilet":"flush-toilet",new CellCoord(9,1),0,out reason),Is.True,reason);
            if(usable)
            {
                Until(world,()=>Read(world).TargetId=="near-toilet","A newly available shorter route must release the distant seat.");
                Assert.That(world.Facilities.TryGetSnapshot("far-toilet",out var original),Is.True);
                Assert.That(original.OccupiedSeats,Is.Zero);
            }
            else
            {
                for(int i=0;i<5;i++)world.Tick(.1,Ambient);
                Assert.That(Read(world).TargetId,Is.EqualTo("far-toilet"),"An unwatered flush toilet must not discard a valid reservation.");
            }
            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out reason),Is.True,reason);
            world=loaded;
            Until(world,()=>Need(world,"need:excretion")>.4,"The retained or replacement physical toilet must complete after reload.");
        }

        private static int Available(GridWorld world, string supply, string item) =>
            world.Construction.SupplySnapshots.Single(s => s.Id == supply).Inventory.Available(item);

        [Test]
        public void FailedNaturalAlternativeKeepsTheOriginalOccupiedBed()
        {
            var world = SleepingWorld(water: false);
            world = RestoreNeeds(world, ("need:sleep", .8), ("need:hygiene", .03));
            for (int i = 0; i < 10; i++) world.Tick(.1, Ambient);
            Assert.That(Read(world).ActivityId, Is.EqualTo("activity:sleep"));
            Assert.That(Read(world).TargetId, Is.EqualTo(Bed));
            Assert.That(Read(world).UsingFacility, Is.True);
            Assert.That(BedSeats(world), Is.EqualTo(1), "A refused replacement must preserve the existing visit.");
            Assert.That(Need(world, "need:hygiene"), Is.EqualTo(.03).Within(.001));
        }

        [Test]
        public void SeatlessGroundRestCanYieldToAnActualUrgentMeal()
        {
            var world = SleepingWorld(water: false, bed: false, hungerDrain: .025f);
            Assert.That(Read(world).GroundRest, Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup(Warehouse, "demo-start-storage", new CellCoord(8, 1), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(Warehouse, "survival:preserved_food", 1), Is.True);
            int meals = Read(world).Meals;
            // Fifty seconds is shorter than this authored sixty-second ground rest.
            // The resident must interrupt the seatless visit, rather than wait for it to finish.
            Until(world, () => Read(world).TargetId == Warehouse, "An urgent pickup must replace ground rest without requiring a retained service seat.");
            Assert.That(Read(world).GroundRest, Is.False);
            Until(world, () => Read(world).Meals > meals, "The actual replacement meal must finish.");
            Assert.That(world.Facilities.TryGetSnapshot(Warehouse, out var store), Is.True);
            Assert.That(store.Inventory.Count("survival:preserved_food"), Is.Zero);
        }

        private static GridWorld SleepingWorld(bool water, bool bed = true, float hungerDrain = 0, bool beginSleeping = true, float thirstDrain = 0)
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            ResidentRoutineSO routine;
            using (var content = new SerializedObject(catalog))
                routine = Object.Instantiate((ResidentRoutineSO)content.FindProperty("residentRoutine").objectReferenceValue);
            try
            {
                using (var settings = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(settings);
                    ResidentNeedTests.ConfigureNeed(settings, "need:sleep", beginSleeping ? .1f : 1f, 0);
                    if (thirstDrain > 0) ResidentNeedTests.ConfigureNeed(settings, "need:thirst", .3f, thirstDrain);
                    if (hungerDrain > 0) ResidentNeedTests.ConfigureNeed(settings, "need:hunger", .95f, hungerDrain);
                    settings.FindProperty("maxBreakdownChance").floatValue = 0;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var content = new SerializedObject(catalog))
                {
                    content.FindProperty("residentRoutine").objectReferenceValue = routine;
                    content.ApplyModifiedPropertiesWithoutUndo();
                }
                // A lower one-cell pool cannot flow into its dry supported banks.
                const int width=20,height=4;
                var cells = new CellData[width*height];
                for (int x = 0; x < 20; x++)
                {
                    cells[x] = new CellData(TerrainKind.Ground, x == 16 ? CellArea.Interior : CellArea.Blocked);
                    for(int y=1;y<height;y++)cells[width*y+x] = new CellData(TerrainKind.Ground, CellArea.Interior);
                }
                var volumes = water ? new[] { new LiquidCellVolume(new CellCoord(16, 0), "water", 1000) } : Array.Empty<LiquidCellVolume>();
                var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior), null,
                    Array.Empty<BuilderProfileSO>(), cells, new NaturalEnvironmentSetup(new LiquidDefinition("water"), volumes,
                        Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                string reason;
                if (bed) Assert.That(world.Facilities.TryPlaceForSetup(Bed, "bed", new CellCoord(2, 1), 0, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryPlaceForSetup(Table, "table", new CellCoord(6, 1), 0, out reason), Is.True, reason);
                Assert.That(world.Construction.Workforce.TryAdd(Person, new CellCoord(1, 1), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Person), Is.True);
                Assert.That(world.Residents.TrySetSchedule(Person, 0, 24, ResidentScheduleSlot.Anything), Is.True);
                if (bed && beginSleeping)
                {
                    Until(world, () => Read(world).UsingFacility && Read(world).TargetId == Bed, "The resident must actually occupy and use a bed first.");
                    Assert.That(BedSeats(world), Is.EqualTo(1));
                }
                else if (beginSleeping) Until(world, () => Read(world).GroundRest, "The resident must actually begin authored ground rest.");
                return world;
            }
            finally { Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }

        private static GridWorld RestoreNeeds(GridWorld world, params (string need, double value)[] changes)
        {
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            var resident = saved.residents.actors.Single(row => row.id == Person);
            foreach (var change in changes) resident.needs.Single(row => row.id == change.need).value = change.value;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }
        private static void FinishOrdinaryMeal(GridWorld world)
        {
            Assert.That(world.Facilities.TryDepositItem(Table, "ration-plate", 1), Is.True);
            world = RestoreNeeds(world, ("need:sleep", .8), ("need:hygiene", .8), ("need:thirst", .8), ("need:hunger", .03));
            int meals = Read(world).Meals;
            Until(world, () => Read(world).TargetId == Table, "The same resident must reserve a subsequent real dining seat.");
            Until(world, () => Read(world).Meals > meals, "The following ordinary reserved meal must complete.");
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var table), Is.True);
            Assert.That(table.Inventory.Count("ration-plate"), Is.Zero);
            Assert.That(BedSeats(world), Is.Zero);
        }
        private static int BedSeats(GridWorld world)
        {
            Assert.That(world.Facilities.TryGetSnapshot(Bed, out var bed), Is.True);
            return bed.OccupiedSeats;
        }
        private static ResidentSnapshot Read(GridWorld world)
        { Assert.That(world.Residents.TryRead(Person, out var actor), Is.True); return actor; }
        private static double Need(GridWorld world, string id)
        { Assert.That(world.Residents.TryReadNeed(Person, id, out var value), Is.True); return value; }
        private static void Until(GridWorld world, Func<bool> done, string message)
        {
            for (int i = 0; i < 500 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, message);
        }
    }
}
