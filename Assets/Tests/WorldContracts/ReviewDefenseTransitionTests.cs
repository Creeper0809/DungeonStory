using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using Inventory = DungeonStory.World.Inventory;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewDefenseTransitionTests
    {
        private static CellCoord At(int x) => new(x, 0);
        private static DefenseSimulation Simulation(GridWorld world,SiegePlanPolicyDefinition siege=null,IRaidSiegeWorks works=null,InvaderDefinition kind=null)
        {
            var simulation = new DefenseSimulation(world.Grid, world.Navigation, world.Rooms,
                new Facilities(), new Ground(), () => false, () => { }, new Characters(), (_, _) => 1);
            simulation.Defense.ConfigureForcedMotion(new ForcedMotionProfile(10,30,4,1,.1,.3),(_,_)=>{});
            if(works!=null)simulation.Defense.ConnectSiegeWorks(works);
            simulation.Configure(new[] { kind ?? new InvaderDefinition("scout", 2,siege:siege) });
            simulation.ConfigureObjectives(new[] { RaidObjectiveDefinition.Core("siege", "공성", 100, 1, null) });
            return simulation;
        }
        private static GridWorld Geometry() => new(20, 3, new CellData(TerrainKind.Ground, CellArea.Interior));

        [Test]
        public void EmptyRiskUsesTheSharedRouteAndRestoredObservationsStayPersonal()
        {
            var world = Geometry();
            var kind = new InvaderDefinition("scout", 2, new TraversalPolicy(),
                risk: new RaidRiskPolicyDefinition(5, 30, 1, 1000, 0));
            Assert.That(world.TryAddTraversalLink(new TraversalLink("bypass", At(0), At(4), TraversalKind.Portal, 500, false), out _), Is.True);
            var simulation = Simulation(world, kind: kind);
            for (int i = 0; i < 3; i++)
                Assert.That(simulation.Defense.TryEnter("scout", At(0), At(4)), Is.True);
            long admitted = world.Navigation.ExpandedNodes;
            simulation.Advance(.1);
            Assert.That(world.Navigation.ExpandedNodes, Is.EqualTo(admitted), "No one has observed a hazard since admission.");
            for (int i = 0; i < 3; i++)
                Assert.That(simulation.Defense.ReadInvader(i).X, Is.EqualTo(.2).Within(1e-5));

            var save = simulation.Capture();
            save.invaders[0].risks = new[] { new SavedRaidRisk { x = 2, y = 0, kind = (int)RaidObservedRisk.Trap, remaining = 10 } };
            var restored = Simulation(world, kind: kind);
            restored.Restore(save, WorldCheckpoint.CurrentVersion);
            restored.Advance(.1);
            var path = new List<TraversalStep>();
            foreach (var row in save.invaders)
            {
                Assert.That(restored.Defense.TryCopyMovementPath(row.characterId, path), Is.True);
                Assert.That(path[0].To, Is.EqualTo(row.risks.Length > 0 ? At(4) : At(1)));
            }
            restored.Advance(6);
            Assert.That(restored.Defense.Escaped, Is.EqualTo(3));
        }

        [Test]
        public void FirstCombatGoalReplacesTransitRouteAndStopResumesOriginalDestination()
        {
            var simulation = Simulation(Geometry());
            Assert.That(simulation.Defense.TryEnter("scout", At(3), At(10)), Is.True);
            simulation.Advance(.25);
            string actor = simulation.Defense.ReadInvader(0).CharacterId;
            var before = simulation.Defense.ReadInvader(0);
            Assert.That(before.X, Is.GreaterThan(3).And.LessThan(4));
            double committedEnd = Math.Ceiling(before.X);
            double travelSeconds = (committedEnd - before.X + committedEnd - 1) / before.WalkingCellsPerSecond;
            Assert.That(simulation.TryMoveForCombat(actor, At(1), 1, out bool arrived), Is.True);
            Assert.That(arrived, Is.False, "A changed combat goal must finish the existing stride before walking back.");
            Assert.That(simulation.TryMoveForCombat(actor, At(1), travelSeconds - 1, out arrived), Is.True);
            Assert.That(arrived, Is.True);
            Assert.That(simulation.TryReadCombatPosition(actor, out var cell), Is.True);
            Assert.That(cell, Is.EqualTo(At(1)));
            simulation.StopCombatMovement(actor);
            simulation.Advance(.5);
            Assert.That(simulation.Defense.ReadInvader(0).X, Is.GreaterThan(1));
            Assert.That(simulation.Capture().invaders[0].goal.Coordinate, Is.EqualTo(At(10)));
            simulation.Advance(10);
            Assert.That(simulation.Defense.Escaped, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CombatDisplacementReleasesWorkFaceAndRestoresAsMarching(bool pull)
        {
            var geometry = Geometry(); var simulation = Simulation(geometry);
            Assert.That(simulation.Defense.TryAnnounceRaid("siege", "core", out var notice), Is.True);
            Assert.That(simulation.Defense.TrySendRaider(notice, "scout", At(5)), Is.True);
            simulation.Advance(.1);
            var worker = simulation.Defense.ReadInvader(0);
            Assert.That(worker.Activity, Is.EqualTo(RaidActivity.Working));
            if (pull)
            {
                Assert.That(simulation.Defense.TryApplyImpulse(worker.CharacterId,-1,0,Math.Sqrt(8),1,0),Is.True);
                for(int i=0;i<500;i++)
                {
                    simulation.Advance(.01);
                    Assert.That(simulation.Defense.TryReadMotion(worker.CharacterId,out var motion),Is.True);
                    if(!motion.Active)break;
                }
                Assert.That(simulation.Defense.TryReadMotion(worker.CharacterId,out var settled),Is.True);
                Assert.That(settled.Active,Is.False,"The displacement must finish before checking the released work face.");
            }
            else
            {
                Assert.That(simulation.TryMoveForCombat(worker.CharacterId, At(4), .5, out bool arrived), Is.True);
                Assert.That(arrived, Is.True);
            }
            Assert.That(simulation.TryReadCombatPosition(worker.CharacterId, out var displaced), Is.True);
            Assert.That(displaced, Is.EqualTo(At(4)));
            Assert.That(simulation.Defense.ReadInvader(0).Activity, Is.EqualTo(RaidActivity.Marching));
            var checkpoint = simulation.Capture();
            Assert.That(checkpoint.invaders[0].activity, Is.EqualTo((int)RaidActivity.Marching));
            Assert.That(checkpoint.invaders[0].workSeconds, Is.Zero);
            var restored = Simulation(geometry);
            Assert.DoesNotThrow(() => restored.Restore(checkpoint, WorldCheckpoint.CurrentVersion));
            Assert.That(restored.Defense.ReadInvader(0).Activity, Is.EqualTo(RaidActivity.Marching));
            Assert.That(restored.Defense.ReadInvader(0).TargetId, Is.EqualTo("core"));
            Assert.That(restored.Defense.ReadInvader(0).X, Is.EqualTo(4));
            // A zero-time mission tick leaves the displaced raider at four and lets a new raider claim five.
            Assert.That(simulation.Defense.TrySendRaider(notice, "scout", At(5)), Is.True);
            simulation.Advance(0);
            var replacement = simulation.Defense.ReadInvader(1);
            Assert.That(replacement.X, Is.EqualTo(5));
            Assert.That(replacement.Activity, Is.EqualTo(RaidActivity.Working));
        }

        [TestCase(false)] [TestCase(true)]
        public void RemovedLongClimbHandsTheActualRaidBodyToSavedGravity(bool descending)
        {
            var geometry=new GridWorld(20,8,new CellData(TerrainKind.Ground,CellArea.Interior));
            for(int x=0;x<20;x++)Assert.That(geometry.TryChangeBoundary(new BoundaryCoord(x,6,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor),out _,out _),Is.True);
            var bottom=new CellCoord(0,0);var top=new CellCoord(0,6);
            Assert.That(geometry.TryAddTraversalLink(new TraversalLink("long-climb",bottom,top,TraversalKind.Stairs,600,openingWidth:1),out _),Is.True);
            var simulation=Simulation(geometry);var source=descending?top:bottom;var goal=descending?bottom:top;
            Assert.That(simulation.Defense.TryEnter("scout",source,goal),Is.True);
            var id=simulation.Defense.ReadInvader(0).CharacterId;
            Assert.That(simulation.TryMoveForCombat(id,goal,.9,out _),Is.True);
            var before=simulation.Defense.ReadInvader(0);
            Assert.That(before.Y,Is.GreaterThan(1).And.LessThan(5));
            simulation.Defense.DetachRemovedTraversalLink("long-climb");
            Assert.That(simulation.Defense.TryReadMotion(id,out var untouched)&&!untouched.Active,Is.True,"An existing link cannot be detached.");
            Assert.That(geometry.TryRemoveTraversalLink("long-climb",out _),Is.True);
            simulation.Defense.DetachRemovedTraversalLink("long-climb");
            Assert.That(simulation.Defense.TryReadMotion(id,out var motion)&&motion.Active,Is.True);
            Assert.That(motion.Y,Is.EqualTo(before.Y).Within(1e-5));
            var save=simulation.Capture();var resumed=Simulation(geometry);
            Assert.DoesNotThrow(()=>resumed.Restore(save,WorldCheckpoint.CurrentVersion));
            Assert.That(resumed.Defense.TryReadMotion(id,out var restored)&&restored.Active,Is.True);
            Assert.That(restored.Y,Is.EqualTo(motion.Y));
            resumed.Advance(.1);
            Assert.That(resumed.Defense.TryReadMotion(id,out var falling),Is.True);
            Assert.That(falling.Y,Is.LessThan(restored.Y));
        }

        private sealed class RejectedSiege : IRaidSiegeWorks
        {
            public int Plans;public long Revision=>0;public long ReadRevision(string actor)=>0;
            public bool TryReadAssignment(string actor,out SiegeWorkPlan plan){plan=null;return false;}
            public void Reconcile(Predicate<string> available){}public void Release(string actor){}
            public bool TryPlan(string actor,string faction,CellCoord from,CellCoord destination,TraversalPolicy traversal,SiegePlanPolicyDefinition policy,out SiegeWorkPlan plan,out string reason,double movementRate=1)
            {Plans++;plan=null;reason="No supplied legal crossing in this contract.";return false;}
            public bool TryClaim(string actor,SiegeWorkPlan plan,out string reason){reason="No site.";return false;}
            public bool Advance(string actor,CellCoord position,BuilderQualifications qualifications,double seconds,out bool complete,out string reason,TraversalPolicy traversal=null)
            {complete=false;reason="No site.";return false;}
        }
        private sealed class KnownRanged : IRaidEngagement
        {
            public bool Available;public int Shots;
            public bool Advance(string actor,string target,double seconds)=>false;
            public bool AdvanceKnownRangedTarget(string actor,string target,double seconds){if(!Available)return false;Shots++;return true;}
            public void Stop(string actor){}
        }
        [TestCase(SiegeFailureAction.WaitForChange)] [TestCase(SiegeFailureAction.Retreat)]
        public void SiegeFailureRetainsItsReasonAndUsesTheAuthoredTerminalAction(SiegeFailureAction terminal)
        {
            var geometry=Geometry();var works=new RejectedSiege();
            var action=new SiegeClimbDefinition("contract:climb",null,4,1,10,new[]{new SiegeMaterial("wood",1)},100);
            var policy=new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action},preferOpenRoutes:false,
                failureActions:new[]{SiegeFailureAction.AttackKnownTargetAtRange,terminal});
            var simulation=Simulation(geometry,policy,works);var combat=new KnownRanged();simulation.ConnectPersonalCombat(combat);
            Assert.That(simulation.Defense.TryAnnounceRaid("siege","core",out var notice),Is.True);
            Assert.That(simulation.Defense.TrySendRaider(notice,"scout",At(0)),Is.True);simulation.Advance(.1);
            string actor=simulation.Defense.ReadInvader(0).CharacterId;
            for(int y=0;y<3;y++)Assert.That(geometry.TryChangeBoundary(new BoundaryCoord(5,y,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall),out _,out _),Is.True);
            simulation.Advance(.1);
            Assert.That(simulation.Defense.ReadSiegeFailure(actor),Is.EqualTo("No supplied legal crossing in this contract."));
            if(terminal==SiegeFailureAction.Retreat)
            {
                for(int i=0;i<100&&simulation.Defense.Escaped==0;i++)simulation.Advance(.1);
                Assert.That(simulation.Defense.Escaped,Is.EqualTo(1));return;
            }
            for(int i=0;i<20;i++)simulation.Advance(.1);
            int plans=works.Plans;var position=simulation.Defense.ReadInvader(0).X;
            for(int i=0;i<30;i++)simulation.Advance(.1);
            Assert.That(works.Plans,Is.EqualTo(plans),"Waiting cannot silently repeat the same failed full plan.");
            Assert.That(simulation.Defense.ReadInvader(0).X,Is.EqualTo(position));
            simulation.ReportAggression(actor,"known-defender");combat.Available=true;simulation.Advance(.1);
            Assert.That(combat.Shots,Is.GreaterThan(0));Assert.That(works.Plans,Is.EqualTo(plans));
            combat.Available=false;
            for(int y=0;y<3;y++)Assert.That(geometry.TryChangeBoundary(new BoundaryCoord(5,y,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Open),out _,out _),Is.True);
            simulation.Advance(.1);
            Assert.That(simulation.Defense.ReadSiegeFailure(actor),Is.Null,"A real topology change permits replanning and clears the rejection.");
        }

        private sealed class Target : IRaidTarget
        {
            public string Id => "core";
            public WorkArea Approach => At(6);
            public bool HasCore => true;
            public int CoreHealth => 100;
            public bool OffersLoot => false;
            public int AvailableItem(string item) => 0;
            public bool TryTransferTo(Inventory.StockInventory.TransferPort destination, string item, int units) => false;
        }
        private sealed class Facilities : IRaidFacilities
        {
            private readonly Target target = new();
            public IEnumerable<IRaidTarget> Targets { get { yield return target; } }
            public bool TryGet(string id, out IRaidTarget found) { found = id == target.Id ? target : null; return found != null; }
            public bool TryDamageCore(IRaidTarget found, int damage) => false;
            public bool IsLootItem(string item) => false;
        }
        private sealed class Ground : IRaidLootGround
        {
            public long Revision => 0;
            public bool CanDrop(CellCoord cell, string item, int units) => true;
            public bool TryDrop(CellCoord cell, string item, int units, Inventory.StockReservation goods) => goods.Consume();
        }
        private sealed class Characters : IVisitingRaiders
        {
            public string Arrive(int serial, Func<CellCoord> cell) => "raider:" + serial;
            public string ArriveArmed(int serial, Func<CellCoord> cell, IReadOnlyList<string> equipment, string species = null) => Arrive(serial, cell);
            public string Resume(int serial, Func<CellCoord> cell, string savedId, double healthRatio) => savedId;
            public void Depart(string id) { }
            public double Walking(string id) => 1;
            public bool IsDowned(string id) => false;
            public double Readiness(string id) => 1;
            public double WorkRate(string id, string taskId) => 1;
            public bool ReceiveHit(string id, uint seed, double damageFraction) => false;
            public void AdvanceNeeds(string id, double elapsed, bool working) { }
            public string SelectAction(IReadOnlyList<string> available) => CharacterActionKeys.RaidObjective;
            public bool ExecuteRoleAction(IReadOnlyList<CharacterActionOffer> offers) => false;
            public bool SupportsServing(string item, string activityId = null) => false;
            public bool TrySelectServing(string id, string item, bool urgent, out string activityId) { activityId = null; return false; }
            public bool ConsumeSelectedServing(string id, string item, string activityId) => false;
            public void RecordPlunder(string id, string warehouse, CellCoord cell, int units) { }
        }
    }
}

