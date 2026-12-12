using System.Linq;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class NearestCultivationStationTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void DistantPlotStaysFreeForLocalWorkersThenOpensToAnIdleWorker(bool addLocal)
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings, .8f);
                settings.FindProperty("workSeconds").floatValue = 10000;
                settings.FindProperty("freeSeconds").floatValue = 0;
                settings.FindProperty("maximumStationTravelSeconds").floatValue = 4;
            });
            void SetFarmer(string id)
            {
                Assert.That(world.Residents.TrySetSchedule(id, 0, 24, ResidentScheduleSlot.Work), Is.True);
                foreach (var work in world.Residents.WorkDefinitions)
                    Assert.That(world.Residents.TrySetWorkPriority(id, work.Id, work.Id == ResidentWorkKinds.Cultivation ? 1 : 0), Is.True);
            }
            SetFarmer(ResidentNeedTests.Person);
            Assert.That(world.Facilities.TryPlaceForSetup("plot", "soil-planter", new CellCoord(14, 0), 0, out var why), Is.True, why);
            Assert.That(world.Crops.TrySelectCrop("plot", "slot-1", "sun-grain", out why), Is.True, why);
            var input = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 20; i++) world.Tick(.05, input);
            Assert.That(world.Crops.TryRead("plot", "slot-1", out var plot), Is.True);
            Assert.That(plot.Worker, Is.Null.Or.Empty);
            if (addLocal)
            {
                Assert.That(world.Construction.Workforce.TryAdd("local", new CellCoord(12, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll("local"), Is.True);
                SetFarmer("local");
            }
            for (int i = 0; i < 120 && string.IsNullOrEmpty(plot.Worker); i++)
            {
                world.Tick(.05, input);
                Assert.That(world.Crops.TryRead("plot", "slot-1", out plot), Is.True);
            }
            Assert.That(plot.Worker, Is.EqualTo(addLocal ? "local" : ResidentNeedTests.Person));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NewProductionUsesNearestReadyStationAndPreservesItsClaimOnReload(bool nearHasInputs)
        {
            var world=ResidentNeedTests.World(settings=>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings,.8f);
                settings.FindProperty("workSeconds").floatValue=10000;
                settings.FindProperty("freeSeconds").floatValue=0;
            },height:3);
            string worker=ResidentNeedTests.Person;
            Assert.That(world.Residents.TrySetSchedule(worker,0,24,ResidentScheduleSlot.Work),Is.True);
            foreach(var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(worker,work.Id,work.Id==ResidentWorkKinds.Production?1:0),Is.True);
            foreach(var row in new[]{("far",14),("near",4)})
            {
                Assert.That(world.Facilities.TryPlaceForSetup(row.Item1,"blacksmith-workbench",new CellCoord(row.Item2,0),0,out var why),Is.True,why);
                if(row.Item1=="far" || nearHasInputs)
                {
                    Assert.That(world.Facilities.TryDepositItem(row.Item1,"ingot",2),Is.True);
                    Assert.That(world.Facilities.TryDepositItem(row.Item1,"wood",1),Is.True);
                }
                Assert.That(world.Facilities.TryQueueProduction(row.Item1,"outfitting:longsword",1),Is.True);
            }
            string expected=nearHasInputs?"near":"far";
            for(int i=0;i<100;i++)
            {
                world.Tick(.05,new EnvironmentStepInputs(20,70));
                if(world.Residents.TryRead(worker,out var candidate) && candidate.TargetId==expected)break;
            }
            world.Residents.TryRead(worker,out var resident);
            Assert.That(resident.TargetId,Is.EqualTo(expected),"Activity: "+resident.Action);
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(saved.industry.facilities.Single(f=>f.id==expected).production.worker,Is.EqualTo(worker));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);
            world=loaded;
            Assert.That(GridWorldPersistence.CaptureForSceneReload(world).industry.facilities.Single(f=>f.id==expected).production.worker,Is.EqualTo(worker));
            Assert.That(world.Residents.TrySetWorkPriority(worker,ResidentWorkKinds.Production,0),Is.True);
            Assert.That(world.Facilities.ReadProductionQueue(expected).All(o=>o.AssignedWorker!=worker),Is.True);
            Assert.That(GridWorldPersistence.CaptureForSceneReload(world).industry.facilities.Single(f=>f.id==expected).production.worker,Is.Null.Or.Empty);
            Assert.That(world.Facilities.ReadProductionQueue(expected).Count,Is.EqualTo(1),"Cancelling a journey preserves unfinished work.");
        }
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        public void NewFarmWorkChoosesNearestAvailablePlotAndReleasesOnDisable(bool withdrawNear, bool restore)
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings, .8f);
                settings.FindProperty("workSeconds").floatValue = 10000;
                settings.FindProperty("freeSeconds").floatValue = 0;
            });
            string worker = ResidentNeedTests.Person;
            foreach (var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(worker, work.Id, work.Id == ResidentWorkKinds.Cultivation ? 1 : 0), Is.True);
            foreach (var row in new[] { ("far", 14), ("near", 4) })
            {
                Assert.That(world.Facilities.TryPlaceForSetup(row.Item1, "soil-planter", new CellCoord(row.Item2,0), 0, out var why), Is.True, why);
                Assert.That(world.Crops.TrySelectCrop(row.Item1,"slot-1","sun-grain",out why), Is.True, why);
            }
            if (withdrawNear)
                Assert.That(world.Crops.TrySelectCrop("near", "slot-1", null, out _), Is.True);
            string expected = withdrawNear ? "far" : "near";
            CultivationPlotView selected = default;
            for (int i=0;i<50;i++)
            {
                world.Tick(.05,new EnvironmentStepInputs(20,70));
                Assert.That(world.Crops.TryRead(expected,"slot-1",out selected),Is.True);
                if (selected.Worker == worker) break;
            }
            Assert.That(selected.Worker, Is.EqualTo(worker));
            Assert.That(world.Crops.TryRead(withdrawNear ? "near" : "far","slot-1",out var other), Is.True);
            Assert.That(other.Worker, Is.Null.Or.Empty, "Selecting a job must not claim other plots.");
            if (restore)
            {
                var saved = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var why),Is.True,why);
                world=loaded;
                Assert.That(world.Crops.TryRead(expected,"slot-1",out selected),Is.True);
                Assert.That(selected.Worker,Is.EqualTo(worker));
            }
            Assert.That(world.Residents.TrySetWorkPriority(worker,ResidentWorkKinds.Cultivation,0),Is.True);
            Assert.That(world.Crops.TryRead(expected,"slot-1",out selected),Is.True);
            Assert.That(selected.Worker,Is.Null.Or.Empty);
            Assert.That(selected.Harvests,Is.Zero,"A cancelled journey cannot complete a harvest.");
        }
    }
}
