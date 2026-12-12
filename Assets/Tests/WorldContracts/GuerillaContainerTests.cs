using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class GuerillaContainerTests
    {
        public const string Actor = "잠입 운반원", Second = "동행 운반원", Fort = ExpeditionContractTests.Fort;
        private static readonly EnvironmentStepInputs Air = new(20,70);
        public static GridWorld CreateWorld(bool physical = false)
        {
            var world = physical ? FortRecruitmentTests.CreateWorld(initialWeapons: 3, additionalPersonnel: 0) : ExpeditionContractTests.CreateWorld();
            foreach (var id in new[] { Actor, Second })
            {
                Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(1,0), physical ? 20 : 4), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
            }
            Assert.That(world.Campaign.TryDepart(Fort, new[] { Actor, Second }, ExpeditionMode.Direct, out var reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege);
            Assert.That(world.Campaign.TryDeploy(ExpeditionContractTests.Lower, new[] { Actor, Second }, ExpeditionOrder.Hold, out reason), Is.True, reason);
            return world;
        }
        public static string Item(GridWorld world, string container = "pantry") => world.Campaign.Forts.Single(f=>f.Id==Fort).Containers.Single(c=>c.Id==container).Items[0];
        public static int Carried(GridWorld world, string actor, string item)
        {
            var saved = world.CaptureCheckpoint(false);
            var worker = saved.construction.workers.Single(w=>w.id==actor);
            return (worker.bag?.Where(s=>s.item==item).Sum(s=>s.count) ?? 0) +
                (worker.food?.Where(s=>s.item==item).Sum(s=>s.units) ?? 0) +
                (saved.itemInstances?.Count(s=>s.container==IndividualContainerKey.Character(actor)&&s.item==item) ?? 0);
        }
        public static void Until(GridWorld world, Func<bool> done)
        {
            for (int i=0;i<1800 && !done();i++) world.Tick(.05,Air);
            Assert.That(done(),Is.True,"Interaction failed to progress: "+world.Campaign.Phase+" / "+string.Join(";",world.Campaign.Members.Select(m=>m.Id+":"+m.Cell+":"+m.Order+":"+m.InteractionResult)));
        }
        [Test] public static void UnconqueredChestIsTakenAndReturnsAfterPendingAndCompletedReload()
        {
            var world=CreateWorld(); string item=Item(world);
            Assert.That(world.Campaign.TryTakeFromContainer(Actor,"pantry",item,2,out var reason),Is.True,reason);
            world=ProductionOrderTests.Reload(world); // Intent resumes, contents have not moved remotely.
            Assert.That(Carried(world,Actor,item),Is.Zero);
            Until(world,()=>world.Campaign.Members.Single(m=>m.Id==Actor).Order==ExpeditionOrder.Hold);
            Assert.That(Carried(world,Actor,item),Is.EqualTo(2));
            Assert.That(world.Campaign.IsContainerOpened("pantry"),Is.True);
            Assert.That(world.Campaign.AlarmRaised,Is.False);
            Assert.That(world.Campaign.ObjectiveProgress,Is.Zero);
            Assert.That(world.Campaign.IsCaptured(Fort),Is.False);
            world=ProductionOrderTests.Reload(world);
            Assert.That(Carried(world,Actor,item),Is.EqualTo(2));
            Assert.That(world.Campaign.IsContainerOpened("pantry"),Is.True);
            Assert.That(world.Campaign.TryWithdraw(out reason),Is.True,reason);
            Until(world,()=>world.Campaign.Phase==ExpeditionPhase.Home);
            Assert.That(Carried(world,Actor,item),Is.EqualTo(2));
            Assert.That(world.Campaign.LastCaptured,Is.False);
            Assert.That(world.Residents.GetRecentActivity(Actor).Where(e=>e.Description.Contains("가져왔다")).Sum(e=>e.Count),Is.EqualTo(1));
        }
        [Test] public static void CancelBeforeArrivalDoesNotOpenOrMoveStockAndRejectsBadTargets()
        {
            var world=CreateWorld(); string item=Item(world);
            Assert.That(world.Campaign.TryTakeFromContainer(Actor,"missing",item,1,out _),Is.False);
            Assert.That(world.Campaign.TryTakeFromContainer(Actor,"pantry","wood",1,out _),Is.False);
            Assert.That(world.Campaign.TryTakeFromContainer(Actor,"pantry",item,0,out _),Is.False);
            Assert.That(world.Campaign.TryDeploy(ExpeditionContractTests.Lower,new[]{Actor},ExpeditionOrder.TakeFromContainer,out _),Is.False);
            Assert.That(world.Campaign.TryTakeFromContainer(Actor,"pantry",item,10,out var reason),Is.True,reason);
            Assert.That(world.Campaign.TryWithdraw(out reason),Is.True,reason);
            world=ProductionOrderTests.Reload(world);
            Until(world,()=>world.Campaign.Phase==ExpeditionPhase.Home);
            Assert.That(Carried(world,Actor,item),Is.Zero);
            Assert.That(world.CaptureCheckpoint(false).campaign.otherGarrisons.Single(g=>g.fort==Fort).openedContainers,Is.Empty);
            Assert.That(world.Residents.GetRecentActivity(Actor).Any(e=>e.Description.Contains("가져왔다")),Is.False);
        }
        [Test] public static void TwoCollectorsRespectCarryLimitAndDoNotDuplicateTheSameStock()
        {
            var world=CreateWorld(); string item=Item(world);
            Assert.That(world.Campaign.TryReadContainer("pantry",out var before),Is.True);
            int available=before.Items.Single(s=>s.Item==item).Available;
            foreach(var id in new[]{Actor,Second}) Assert.That(world.Campaign.TryTakeFromContainer(id,"pantry",item,int.MaxValue,out var reason),Is.True,reason);
            Until(world,()=>world.Campaign.Members.All(m=>m.Order==ExpeditionOrder.Hold));
            int first=Carried(world,Actor,item), second=Carried(world,Second,item);
            Assert.That(first,Is.InRange(1,4)); Assert.That(second,Is.InRange(0,4));
            Assert.That(world.Campaign.TryReadContainer("pantry",out var after),Is.True);
            // Fortress production continues during the walk; its replenishment is not duplicated cargo.
            Assert.That(after.Items.Single(s=>s.Item==item).Available,Is.GreaterThanOrEqualTo(0));
            Assert.That(first+second,Is.LessThanOrEqualTo(available));
            var restored=ProductionOrderTests.Reload(world);
            Assert.That(Carried(restored,Actor,item)+Carried(restored,Second,item),Is.EqualTo(first+second));
        }
        [Test] public static void PhysicalWeaponFromRealArmoryKeepsItsIdentityThroughWithdrawal()
        {
            var world=CreateWorld(physical:true); string item=Item(world,"armory");
            var available=world.CaptureCheckpoint(false).itemInstances.Where(i=>i.container=="fort-armory:"+Fort&&i.item==item&&string.IsNullOrEmpty(i.reservation)).Select(i=>i.id).ToArray();
            Assert.That(available,Is.Not.Empty);
            Assert.That(world.Campaign.TryTakeFromContainer(Actor,"armory",item,1,out var reason),Is.True,reason);
            Until(world,()=>world.Campaign.Members.Single(m=>m.Id==Actor).Order==ExpeditionOrder.Hold);
            var taken=world.CaptureCheckpoint(false).itemInstances.Single(i=>i.container==IndividualContainerKey.Character(Actor)&&i.item==item);
            Assert.That(available,Does.Contain(taken.id));
            world=HexCampaignTests.Reload(world);
            Assert.That(world.Campaign.TryWithdraw(out reason),Is.True,reason);
            Until(world,()=>world.Campaign.Phase==ExpeditionPhase.Home);
            Assert.That(world.CaptureCheckpoint(false).itemInstances.Single(i=>i.id==taken.id).container,Is.EqualTo(IndividualContainerKey.Character(Actor)));
            Assert.That(world.Campaign.IsCaptured(Fort),Is.False);
        }
    }
}
