using System.Linq;
using DungeonStory.World.Runtime;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewResidentTransitionTests
    {
        [Test]
        public void PendingOrderBlocksDepartureAndUnenrollUntilCancelled()
        {
            var world=ExpeditionContractTests.CreateWorld();
            string actor=ExpeditionContractTests.ScoutCompany[0];
            ProductionOrderTests.Place(world,"review-store","warehouse",12);
            var cell=new CellCoord(0,0);
            Assert.That(world.Construction.Ground.TryDrop(cell,"wood",2),Is.True);
            var target=new OrderTarget("ground",WorkforceSimulation.GroundPileKey(cell,"wood"));
            Assert.That(world.CharacterOrderCommands.TryIssue(actor,target,out var reason),Is.True,reason);
            Assert.That(world.Residents.TryUnenroll(actor),Is.False);
            Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort,new[]{actor},ExpeditionMode.Direct,out _),Is.False);
            Assert.That(world.CharacterOrderQuery.TryRead(actor,out var waiting),Is.True);
            Assert.That(waiting.State,Is.EqualTo(DirectedOrderState.Pending));
            world=CharacterOrdersTests.Reload(world);
            Assert.That(world.CharacterOrderCommands.TryCancel(actor,out reason),Is.True,reason);
            Assert.That(world.Residents.TryUnenroll(actor),Is.True);
            world=CharacterOrdersTests.Reload(world);
            Assert.That(world.CharacterOrderQuery.TryRead(actor,out _),Is.False);
            Assert.That(world.Residents.TryEnroll(actor),Is.True);
            Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort,new[]{actor},ExpeditionMode.Direct,out reason),Is.True,reason);
            Assert.DoesNotThrow(()=>CharacterOrdersTests.Reload(world));
        }

        [Test]
        public void DraftBlocksUnenrollUntilExplicitUndraft()
        {
            var world=EquipmentWorldTests.Create();string actor=EquipmentWorldTests.Actor;
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out var reason),Is.True,reason);
            Assert.That(world.Residents.TryUnenroll(actor),Is.False);
            world=CharacterOrdersTests.Reload(world);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,false,out reason),Is.True,reason);
            Assert.That(world.Residents.TryUnenroll(actor),Is.True);
            Assert.DoesNotThrow(()=>CharacterOrdersTests.Reload(world));
        }

        [Test]
        public void LocalRaiderExitRetiresItsPhysicalEquipmentBeforeIdentityRemoval()
        {
            var world=EquipmentWorldTests.Create();
            Assert.That(world.Defense.TryEnter(world.Defense.InvaderKinds[0],new CellCoord(0,0),new CellCoord(2,0)),Is.True);
            string actor=world.Defense.ReadInvader(0).CharacterId;
            if(world.EquipmentQuery.ReadLoadout(actor).Count==0)
                Assert.That(world.TryGrantStartingEquipmentForSetup(actor,new[]{EquipmentWorldTests.Shirt}),Is.True);
            var items=new System.Collections.Generic.List<DungeonStory.World.Inventory.ItemInstanceView>();
            string bag=DungeonStory.World.Inventory.IndividualContainerKey.Character(actor);
            world.IndividualItems.Collect(bag,items);Assert.That(items.Count,Is.GreaterThan(0));
            string[] identities=items.Select(i=>i.Id).ToArray();
            for(int i=0;i<300 && world.Defense.Escaped==0;i++)world.Tick(.1,new EnvironmentStepInputs(20,70));
            Assert.That(world.Defense.Escaped,Is.EqualTo(1));
            foreach(string id in identities)Assert.That(world.IndividualItems.TryRead(id,out _),Is.False);
            Assert.That(world.EquipmentQuery.ReadLoadout(actor),Is.Empty);
            Assert.DoesNotThrow(()=>CharacterOrdersTests.Reload(world));
        }

        [Test]
        public void UnarmedAssaultDamagesAnArmedGuardAndRestoresItsWounds()
        {
            var world=ExpeditionContractTests.CreateWorld();
            Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort,ExpeditionContractTests.AssaultCompany,ExpeditionMode.Direct,out var reason),Is.True,reason);
            var air=new EnvironmentStepInputs(20,70);
            for(int i=0;i<2000 && world.Campaign.Phase!=ExpeditionPhase.Siege;i++)world.Tick(.1,air);
            Assert.That(world.Campaign.Phase,Is.EqualTo(ExpeditionPhase.Siege));
            var guard=world.Campaign.Guards.First(g=>g.EntryId==ExpeditionContractTests.Lower);
            var melee=world.EquipmentQuery.Definitions.First(d=>d.Features.Any(f=>f.Weapon!=null && f.Weapon.MagazineCapacity==0 && f.Weapon.EffectiveRange<=1.5));
            Assert.That(world.TryGrantStartingEquipmentForSetup(guard.Id,new[]{melee.Item}),Is.True);
            Assert.That(world.EquipmentQuery.TryReadWeapon(guard.Id,out _),Is.True);
            foreach(string id in ExpeditionContractTests.AssaultCompany)
                Assert.That(world.EquipmentQuery.TryReadWeapon(id,out _),Is.False,"Fixture assault members must be unarmed.");
            double before=world.Campaign.GuardRemaining(ExpeditionContractTests.Lower);
            Assert.That(world.Campaign.TryDeploy(ExpeditionContractTests.Lower,ExpeditionContractTests.AssaultCompany,ExpeditionOrder.Assault,out reason),Is.True,reason);
            for(int i=0;i<1800 && world.Campaign.Phase==ExpeditionPhase.Siege && world.Campaign.GuardRemaining(ExpeditionContractTests.Lower)>=before;i++)world.Tick(.1,air);
            double after=world.Campaign.GuardRemaining(ExpeditionContractTests.Lower);
            Assert.That(after,Is.LessThan(before),"An equipped guard must not bypass unarmed assault retaliation.");
            world=CharacterOrdersTests.Reload(world);
            Assert.That(world.Campaign.GuardRemaining(ExpeditionContractTests.Lower),Is.EqualTo(after).Within(1e-8));
        }

        private sealed class DraftControl : IOrderActorControl,IOrderDraftControl
        {
            public bool Exists(string actor)=>actor=="actor";
            public bool CanIssue(string actor,out string reason){reason=null;return true;}
            public bool CanStart(string actor,out string reason){reason="urgent";return false;}
            public bool CanResume(string actor)=>false;
            public bool TryPrepare(string actor,out string reason)=>CanStart(actor,out reason);
            public bool CanDraft(string actor,out string reason){reason=null;return true;}
            public bool TryPrepareDraft(string actor,out string reason){reason="urgent";return false;}
            public void EndDraft(string actor){}
            public void Finish(string actor){}
            public void Record(string actor,string detail){}
        }
        private sealed class DraftSource : IDraftedWorkSource
        {
            public string Key=>"draft";
            public void CollectOffers(string actor,OrderObject target,System.Collections.Generic.List<CharacterOrderOffer> output){}
            public bool Evaluate(string actor,OrderTarget target,out string reason){reason=null;return true;}
            public bool TryStart(string actor,OrderTarget target,out string reason){reason=null;return true;}
            public bool IsRunning(string actor,OrderTarget target)=>false;
            public bool TryCancel(string actor,OrderTarget target,out string reason){reason=null;return true;}
            public string Describe(OrderTarget target)=>"tactical";
        }
        [Test]
        public void NewOrderSuspensionChangesRevisionEvenIfDraftWasAlreadyBlocked()
        {
            var orders=new DirectedOrders(new DraftControl(),new DraftSource());
            Assert.That(orders.TrySetDrafted("actor",true,out _),Is.True);
            orders.Advance("actor");
            Assert.That(orders.TryIssue("actor",new OrderTarget("draft","destination"),out _),Is.True);
            long revision=orders.Revision;
            orders.Advance("actor");
            Assert.That(orders.Revision,Is.GreaterThan(revision));
            Assert.That(orders.TryRead("actor",out var row) && row.State==DirectedOrderState.Suspended,Is.True);
            revision=orders.Revision;orders.Advance("actor");Assert.That(orders.Revision,Is.EqualTo(revision));
        }
    }
}
