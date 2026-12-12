using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
namespace DungeonStory.Tests.WorldContracts
{
    public static class TrapdoorRearmContractTests
    {
        private static readonly BoundaryCoord Hatch=new(3,3,BoundaryAxis.Horizontal);
        [Test]
        public static void AutomaticOpeningFallsThenRearmingWaitsForTheWholeBodyWithoutAnotherActivationClaim()
        {
            var f=new Fixture();f.Simulation.Advance(0);
            Assert.That(f.World.Grid.GetBoundary(Hatch).Kind,Is.EqualTo(BoundaryKind.OpenDoor));
            Assert.That(f.Supply.Commits,Is.EqualTo(1));
            var motion=new ForcedMotionState();var cell=new CellCoord(3,3);
            Assert.That(motion.Advance(f.World.Navigation,new TraversalPolicy(),new ForcedMotionProfile(24,20,8,2,.06,.6),cell,.2,
                next=>{cell=next;f.Occupants.Cell=next;},_=>{}),Is.True);
            Assert.That(motion.View.Y,Is.LessThan(3));
            f.Occupants.X=motion.View.X;f.Occupants.Y=motion.View.Y;
            Assert.That(Hatch.IntersectsBody(f.Occupants.X,f.Occupants.Y,2),Is.True);
            f.Simulation.Advance(1);
            Assert.That(f.World.Grid.GetBoundary(Hatch).Kind,Is.EqualTo(BoundaryKind.OpenDoor));
            Assert.That(f.Supply.Preparations,Is.EqualTo(1));Assert.That(f.Supply.Commits,Is.EqualTo(1));
            Assert.That(f.Simulation.Tuning.Read("mechanism").Reason,Does.Contain("occupied"));
            motion.Advance(f.World.Navigation,new TraversalPolicy(),new ForcedMotionProfile(24,20,8,2,.06,.6),cell,.8,
                next=>{cell=next;f.Occupants.Cell=next;},_=>{});
            f.Occupants.X=motion.View.X;f.Occupants.Y=motion.View.Y;f.Occupants.Active=false;
            Assert.That(Hatch.IntersectsBody(f.Occupants.X,f.Occupants.Y,2),Is.False);
            f.Simulation.Advance(0);
            Assert.That(f.World.Grid.GetBoundary(Hatch).Kind,Is.EqualTo(BoundaryKind.ClosedDoor),"The mechanism must reset even with no target.");
            Assert.That(f.Supply.Commits,Is.EqualTo(1));
            f.Occupants.Cell=new CellCoord(3,3);f.Occupants.X=3;f.Occupants.Y=3;f.Occupants.Active=true;
            f.Simulation.Advance(0);
            Assert.That(f.World.Grid.GetBoundary(Hatch).Kind,Is.EqualTo(BoundaryKind.OpenDoor));Assert.That(f.Supply.Commits,Is.EqualTo(2));
        }
        [Test]
        public static void RestoreOfAnOpenMechanismAtZeroCooldownKeepsTheSameBodyClosingGuard()
        {
            var original=new Fixture();original.Simulation.Advance(0);original.Occupants.Y=2.4;original.Simulation.Advance(1);
            var saved=original.Simulation.Capture();var restored=new Fixture();
            Assert.That(restored.World.TrySetBoundaryOpen(Hatch,true,_=>false,out _,out _),Is.True);
            restored.Occupants.Y=2.4;restored.Simulation.Restore(saved,WorldCheckpoint.CurrentVersion);restored.Simulation.Advance(0);
            Assert.That(restored.World.Grid.GetBoundary(Hatch).Kind,Is.EqualTo(BoundaryKind.OpenDoor));Assert.That(restored.Supply.Commits,Is.Zero);
            restored.Occupants.Active=false;restored.Occupants.Y=0;restored.Simulation.Advance(0);
            Assert.That(restored.World.Grid.GetBoundary(Hatch).Kind,Is.EqualTo(BoundaryKind.ClosedDoor));Assert.That(restored.Supply.Preparations,Is.Zero);
        }
        [Test]
        public static void AMechanismActsOnItsInstalledOriginWhenItsSensorSelectsAnAdjacentActor()
        {
            var f=new Fixture();f.Occupants.Cell=new CellCoord(4,3);f.Occupants.X=4;f.Simulation.Advance(0);
            Assert.That(f.World.Grid.GetBoundary(Hatch).Kind,Is.EqualTo(BoundaryKind.OpenDoor));
            Assert.That(f.Simulation.Defense.Shots,Is.EqualTo(1));
            Assert.That(f.World.Grid.GetBoundary(new BoundaryCoord(4,3,BoundaryAxis.Horizontal)).Kind,Is.EqualTo(BoundaryKind.Open));
        }
        private sealed class Fixture
        {
            internal readonly WorldGridSimulation World=new(8,8,new CellData(TerrainKind.Ground,CellArea.Interior),Array.Empty<GasDefinition>());
            internal readonly Occupants Occupants=new();internal readonly Supply Supply=new();internal readonly DefenseSimulation Simulation;
            internal Fixture()
            {
                var solid=new BoundaryTransmission(true,false,false,.01,0);var open=new BoundaryTransmission(false,true,true,.2,.5f);
                var profile=new BoundaryProfile("test:horizontal-panel",BoundaryKind.ClosedDoor,2,solid,open,axis:BoundaryAxis.Horizontal);
                Assert.That(World.TryChangeBoundaries(new[]{new BoundaryEdit(Hatch,new CellBoundary(BoundaryKind.ClosedDoor,profile:profile))},out _,out _),Is.True);
                var loadout=new TrapLoadoutDefinition(Array.Empty<TrapLoadoutSelection>(),DefenseArea.Circle(2),DefenseTrigger.Presence,DefenseTarget.Nearest,DefenseEligibility.Hostile);
                var frame=new TrapFrameDefinition("test:resettable-mechanism",Array.Empty<TrapSlotDefinition>(),0,2,1,false,loadout,
                    fixedEffects:new[]{TrapEffectDefinition.Boundary(BoundaryAxis.Horizontal,0,0,true,restoreOnRearm:true)});
                Simulation=new DefenseSimulation(World.Grid,World.Navigation,World.Rooms,new Facilities(),new Ground(),()=>false,()=>{},new Characters(),(_,_)=>1);
                Simulation.BindOccupants(Occupants);Simulation.ConnectEffects(new Effects(World,Occupants));Simulation.Install(new Emplacement(frame,Supply));
                Assert.That(Simulation.Tuning.TrySetArmed("mechanism",true,out var reason),Is.True,reason);
            }
        }
        private sealed class Emplacement : IDefenseEmplacement,ITunableDefenseEmplacement
        {
            public string Id=>"mechanism";public CellCoord Cell=>new(3,3);public int Rotation=>0;public bool Powered=>true;
            public TrapFrameDefinition Frame {get;}public IDefenseSupply Supply {get;}
            public DefenseWeapon Weapon {get;}=new(DefenseArea.Circle(2),DefenseTrigger.Presence,DefenseTarget.Nearest,1,.5);
            internal Emplacement(TrapFrameDefinition frame,IDefenseSupply supply){Frame=frame;Supply=supply;}
        }
        private sealed class Occupants : IDefenseOccupants
        {
            internal bool Active=true;internal CellCoord Cell=new(3,3);internal double X=3,Y=3;
            public int Count=>1;public DefenseOccupant Read(int index)=>new("falling-actor",1,Cell,new CellCoord(7,3),(float)X,(float)Y,Active,true,false);
            public bool IsDowned(string actor)=>false;public bool TryLegacyHit(string actor,uint seed,double injury)=>throw new InvalidOperationException();
        }
        private sealed class Effects : IDefenseEffects,IBoundaryTrapEffects
        {
            private readonly WorldGridSimulation world;private readonly Occupants occupants;
            internal Effects(WorldGridSimulation world,Occupants occupants){this.world=world;this.occupants=occupants;}
            private bool Occupied(BoundaryCoord edge)=>edge.IntersectsBody(occupants.X,occupants.Y,2);
            public bool CanOpenBoundary(BoundaryCoord edge,bool open,out string reason)
            {reason=!open&&Occupied(edge)?"boundary occupied":null;return reason==null&&world.Grid.CanChangeBoundaries(new[]{new BoundaryEdit(edge,world.Grid.GetBoundary(edge).WithDoorOpen(open))},out _);}
            public bool TryOpenBoundary(BoundaryCoord edge,bool open)=>world.TrySetBoundaryOpen(edge,open,Occupied,out _,out _);
            public bool CanApply(TrapEffectPreview effect,string actor,CellCoord cell,out string reason){reason=null;return true;}
            public bool TryImpact(string actor,WeaponVerb attack,double damage,double penetration)=>false;public bool TryHeat(CellCoord cell,double amount)=>false;
            public bool TryIgnite(CellCoord cell,double amount)=>false;public bool TryChannel(CellCoord cell,string channel,double amount)=>false;
            public bool TryStatus(string actor,AmmunitionEffects status,double potency,double duration)=>false;
        }
        private sealed class Supply : IDefenseSupply
        {
            internal int Preparations,Commits;
            public void RestoreProtection(TrapLoadoutDefinition loadout,bool installed){}
            public bool TryRequestLoadout(TrapLoadoutDefinition loadout,out string reason){reason=null;return true;}
            public bool TryReadReady(TrapLoadoutDefinition loadout,out string reason){reason=null;return true;}
            public bool TryPrepare(TrapLoadoutDefinition loadout,string owner,out IDefenseActivationClaim claim,out string reason){Preparations++;claim=new Claim(this);reason=null;return true;}
            private sealed class Claim : IDefenseActivationClaim
            {private readonly Supply owner;internal Claim(Supply owner)=>this.owner=owner;public bool Commit(out string reason){owner.Commits++;reason=null;return true;}public void Release(){}}
        }
        private sealed class Facilities : IRaidFacilities
        {public IEnumerable<IRaidTarget> Targets=>Array.Empty<IRaidTarget>();public bool TryGet(string id,out IRaidTarget target){target=null;return false;}public bool TryDamageCore(IRaidTarget target,int damage)=>false;public bool IsLootItem(string item)=>false;}
        private sealed class Ground : IRaidLootGround
        {public long Revision=>0;public bool CanDrop(CellCoord cell,string item,int units)=>false;public bool TryDrop(CellCoord cell,string item,int units,StockReservation goods)=>false;}
        private sealed class Characters : IVisitingRaiders
        {
            public string Arrive(int serial,Func<CellCoord> cell)=>"raider:"+serial;
            public string ArriveArmed(int serial,Func<CellCoord> cell,IReadOnlyList<string> equipment,string species=null)=>Arrive(serial,cell);
            public string Resume(int serial,Func<CellCoord> cell,string savedId,double health)=>savedId;public void Depart(string id){}
            public double Walking(string id)=>1;public bool IsDowned(string id)=>false;public double Readiness(string id)=>1;public double WorkRate(string id,string task)=>1;
            public bool ReceiveHit(string id,uint seed,double damage)=>false;public void AdvanceNeeds(string id,double seconds,bool working){}
            public string SelectAction(IReadOnlyList<string> available)=>CharacterActionKeys.RaidObjective;public bool ExecuteRoleAction(IReadOnlyList<CharacterActionOffer> offers)=>false;
            public bool SupportsServing(string item,string activity=null)=>false;public bool TrySelectServing(string id,string item,bool urgent,out string activity){activity=null;return false;}
            public bool ConsumeSelectedServing(string id,string item,string activity)=>false;public void RecordPlunder(string id,string warehouse,CellCoord cell,int units){}
        }
    }
}
