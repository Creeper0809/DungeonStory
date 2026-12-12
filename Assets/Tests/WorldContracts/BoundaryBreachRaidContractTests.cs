using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class BoundaryBreachRaidContractTests
    {
        private const string Core="breach-core", Stock="breach-stock", Scout="invader:scout";
        private const int Divider=6, Width=20, Height=6;
        private static readonly EnvironmentStepInputs Air=new(20,70);
        private static readonly CellCoord Entry=new(0,0), CoreFace=new(13,0);

        [Test]
        public void ALongOrdinaryDetourBeatsEveryBoundaryAttackAndActuallyReachesTheCore()
        {
            var scene=new Scene(Layout.OpenDetour);
            scene.Enter();
            var path=scene.World.Navigation.FindPath(Entry,CoreFace,scene.Policy);
            Assert.That(path.Status,Is.EqualTo(PathStatus.Success));
            Assert.That(path.Steps.Any(step=>step.Link!=null),Is.True);
            Assert.That(path.Cost,Is.GreaterThan(13L*scene.Policy.WalkCost),"The ordinary route is deliberately longer than the direct ground route.");
            scene.Until(()=>scene.CoreHealth<scene.InitialCore);
            Assert.That(scene.UsedUpperWalkway,Is.True);
            scene.AssertAllBoundariesUndamaged();
            Assert.That(scene.World.Defense.CoreStrikes,Is.GreaterThan(0));
            scene.AssertResourceTotals();
            scene.AssertAuthoredUnchanged();
        }

        [Test]
        public void ALongDoorRouteIsBreachedBeforeTheShorterWallShortcutAndTheInvaderPassesThrough()
        {foreach(var frame in Frames())Assert.That(frame.world,Is.Not.Null);}

        public static IEnumerable<(GridWorld world,string moment)> Frames()
        {
            var scene=new Scene(Layout.DoorDetour);
            scene.Enter();
            yield return (scene.World,"실제 침입자의 핵 공격 목표 · 지상 벽과 상층 문 경로");
            Assert.That(scene.World.Navigation.FindPath(Entry,CoreFace,scene.Policy).Status,Is.EqualTo(PathStatus.Unreachable));
            var door=scene.Door.Value;
            foreach(var frame in scene.FramesUntil(()=>scene.Health(door).Health<scene.Health(door).MaximumHealth,
                "실제 침입자가 긴 문 경로를 선택해 이동 · 문 공격"))yield return frame;
            Assert.That(scene.CoreHealth,Is.EqualTo(scene.InitialCore));
            scene.AssertWallsUndamaged();
            foreach(var frame in scene.FramesUntil(()=>scene.CoreHealth<scene.InitialCore,
                "실제 침입자의 문 파괴 · 개구부 통과 · 핵 공격"))yield return frame;
            Assert.That(scene.Health(door).Broken,Is.True);
            Assert.That(scene.World.Grid.GetBoundary(door).Kind,Is.EqualTo(BoundaryKind.Open));
            Assert.That(scene.UsedUpperWalkway,Is.True);
            Assert.That(scene.CrossedDivider,Is.True);
            scene.AssertWallsUndamaged();
            scene.AssertResourceTotals();
            scene.AssertAuthoredUnchanged();
        }

        [Test]
        public void ASealedWallIsActuallyBrokenAtBothBodyHeightsAndContinuesAfterMidAttackJson()
        {
            var scene=new Scene(Layout.SealedWall);
            scene.Enter();
            Assert.That(scene.World.Navigation.FindPath(Entry,CoreFace,scene.Policy).Status,Is.EqualTo(PathStatus.Unreachable));
            var foot=new BoundaryCoord(Divider,0,BoundaryAxis.Vertical);
            var upper=new BoundaryCoord(Divider,1,BoundaryAxis.Vertical);
            scene.Until(()=>new[]{foot,upper}.Any(edge=>scene.Health(edge).Health>0 && scene.Health(edge).Health<scene.Health(edge).MaximumHealth));
            Assert.That(scene.CoreHealth,Is.EqualTo(scene.InitialCore));
            var health=scene.Barriers.ToDictionary(edge=>edge,edge=>scene.Health(edge).Health);
            var physical=new List<ItemInstanceView>();scene.World.IndividualItems.Collect(null,physical);
            string[] identities=physical.Select(item=>item.Id).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            scene.Reload();
            foreach(var item in health)Assert.That(scene.Health(item.Key).Health,Is.EqualTo(item.Value));
            physical.Clear();scene.World.IndividualItems.Collect(null,physical);
            Assert.That(physical.Select(item=>item.Id).OrderBy(id=>id,StringComparer.Ordinal),Is.EqualTo(identities));
            scene.Until(()=>scene.CoreHealth<scene.InitialCore);
            Assert.That(scene.Health(foot).Broken,Is.True);
            Assert.That(scene.Health(upper).Broken,Is.True,"The real two-cell invader must also destroy its torso-height wall.");
            Assert.That(scene.CrossedDivider,Is.True);
            Assert.That(scene.UsedUpperWalkway,Is.False);
            foreach(var edge in scene.Barriers.Where(edge=>edge.Y>=2))
                Assert.That(scene.Health(edge).Health,Is.EqualTo(scene.Health(edge).MaximumHealth));
            physical.Clear();scene.World.IndividualItems.Collect(null,physical);
            Assert.That(physical.Select(item=>item.Id).OrderBy(id=>id,StringComparer.Ordinal),Is.EqualTo(identities));
            scene.AssertResourceTotals();
            Assert.That(scene.World.Defense.Entered,Is.EqualTo(1));
            Assert.That(scene.World.Defense.LootTaken,Is.Zero);
            scene.AssertAuthoredUnchanged();
        }

        [Test]
        public void AnAuthoredDoorOpeningInvaderUsesTheSharedDoorPassageWithoutDamagingItsDoor()
        {
            var scene=new Scene(Layout.OpeningInvader);
            scene.Enter();
            Assert.That(scene.Policy.CanOpenDoors,Is.True);
            Assert.That(scene.World.Navigation.FindPath(Entry,CoreFace,scene.Policy).Status,Is.EqualTo(PathStatus.Success));
            scene.Until(()=>scene.CoreHealth<scene.InitialCore);
            Assert.That(scene.SawOpenDoor,Is.True,"The real movement executor must open the shared door before crossing it.");
            Assert.That(scene.CrossedDivider,Is.True);
            scene.AssertAllBoundariesUndamaged();
            scene.AssertResourceTotals();
            scene.AssertAuthoredUnchanged();
        }

        [Test]
        public void AnExteriorRaiderBreaksBothBodyHeightWallsBeforeArrivalAndResumesTheSameEntranceAfterJson()
        {
            var scene=new Scene(Layout.ExteriorWall);
            scene.BeginEntry();
            var access=new WorldEntrance(scene.World.Grid,scene.World.Navigation);
            for(int y=0;y<Height;y++)foreach(int x in new[]{0,Width-1})
                Assert.That(access.CanEnter(new CellCoord(x,y),scene.Policy),Is.False,"Both exterior sides must have no free body-height entrance.");
            Assert.That(scene.Current.ArrivalOffsetX,Is.LessThan(0));
            var foot=new BoundaryCoord(0,0,BoundaryAxis.Vertical);
            var upper=new BoundaryCoord(0,1,BoundaryAxis.Vertical);
            scene.Until(()=>new[]{foot,upper}.Any(edge=>scene.Health(edge).Health>0 && scene.Health(edge).Health<scene.Health(edge).MaximumHealth));
            Assert.That(scene.Current.ArrivalOffsetX,Is.LessThan(0),"The army must still be outside while the entrance wall remains in its way.");
            Assert.That(scene.Current.X,Is.LessThan(0));
            Assert.That(scene.CoreHealth,Is.EqualTo(scene.InitialCore));
            var saved=scene.Arrival;
            Assert.That(saved.entry.Coordinate,Is.EqualTo(Entry));
            var health=scene.Barriers.ToDictionary(edge=>edge,edge=>scene.Health(edge).Health);
            scene.Reload();
            Assert.That(scene.Arrival.entry.Coordinate,Is.EqualTo(Entry));
            Assert.That(scene.Arrival.arrivalOffset,Is.EqualTo(saved.arrivalOffset).Within(1e-9));
            foreach(var item in health)Assert.That(scene.Health(item.Key).Health,Is.EqualTo(item.Value));
            scene.Until(()=>scene.CoreHealth<scene.InitialCore);
            Assert.That(scene.Current.ArrivalOffsetX,Is.Zero);
            Assert.That(scene.Arrival.entry.Coordinate,Is.EqualTo(Entry));
            Assert.That(scene.Health(foot).Broken,Is.True);
            Assert.That(scene.Health(upper).Broken,Is.True);
            Assert.That(scene.CrossedDivider,Is.True);
            foreach(var edge in scene.Barriers.Where(edge=>edge.X==Width || edge.Y>=2))
                Assert.That(scene.Health(edge).Health,Is.EqualTo(scene.Health(edge).MaximumHealth),"The selected west entrance cannot be replaced with another side or unnecessary upper damage.");
            scene.AssertResourceTotals();
            scene.AssertAuthoredUnchanged();
        }

        [Test]
        public void AnExteriorDoorOpeningRaiderActuallyOpensTheClosedEntranceAndArrivesWithoutBoundaryDamage()
        {
            var scene=new Scene(Layout.ExteriorOpeningInvader);
            scene.BeginEntry();
            var door=scene.Door.Value;
            Assert.That(scene.Policy.CanOpenDoors,Is.True);
            var access=new WorldEntrance(scene.World.Grid,scene.World.Navigation);
            Assert.That(access.CanEnter(Entry,scene.Policy),Is.True);
            Assert.That(scene.World.Grid.GetBoundary(door).Kind,Is.EqualTo(BoundaryKind.ClosedDoor),"The eligibility query cannot perform the actual opening command.");
            Assert.That(scene.Current.ArrivalOffsetX,Is.LessThan(0));
            scene.Until(()=>scene.SawOpenDoor);
            Assert.That(scene.World.Grid.GetBoundary(door).Kind,Is.EqualTo(BoundaryKind.OpenDoor));
            scene.AssertAllBoundariesUndamaged();
            var saved=scene.Arrival;
            scene.Reload();
            Assert.That(scene.Arrival.entry.Coordinate,Is.EqualTo(Entry));
            Assert.That(scene.Arrival.arrivalOffset,Is.EqualTo(saved.arrivalOffset).Within(1e-9));
            scene.Until(()=>scene.CoreHealth<scene.InitialCore);
            Assert.That(scene.Current.ArrivalOffsetX,Is.Zero);
            Assert.That(scene.Arrival.entry.Coordinate,Is.EqualTo(Entry));
            Assert.That(scene.CrossedDivider,Is.True);
            scene.AssertAllBoundariesUndamaged();
            scene.AssertResourceTotals();
            scene.AssertAuthoredUnchanged();
        }

        [Test]
        public void ClosingSeveralEdgesWaitsForTheInvaderAndCommitsTheWholeBatchOnceClear()
        {
            var scene = new Scene(Layout.OpeningInvader);
            scene.Enter();
            var door = scene.Door.Value;
            scene.Until(() => scene.World.Grid.GetBoundary(door).Kind == BoundaryKind.OpenDoor &&
                scene.Current.X > door.X - .8f && scene.Current.X < door.X - .2f);
            var opened = scene.World.Grid.GetBoundary(door);
            var floor = new BoundaryCoord(2, 3, BoundaryAxis.Horizontal);
            var wall = new BoundaryCoord(1, 0, BoundaryAxis.Vertical);
            var edits = new[]
            {
                new BoundaryEdit(floor, new CellBoundary(BoundaryKind.Floor)),
                new BoundaryEdit(door, opened.WithDoorOpen(false)),
                new BoundaryEdit(wall, new CellBoundary(BoundaryKind.Wall))
            };

            Assert.That(scene.World.TryChangeBoundaries(edits, out _, out var failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.Occupied));
            Assert.That(scene.World.Grid.GetBoundary(floor).Kind, Is.EqualTo(BoundaryKind.Open));
            Assert.That(scene.World.Grid.GetBoundary(wall).Kind, Is.EqualTo(BoundaryKind.Open));
            Assert.That(scene.World.Grid.GetBoundary(door).Equals(opened), Is.True);

            scene.Until(() => scene.Current.X >= door.X + 1);
            Assert.That(scene.World.Grid.GetBoundary(door).Equals(opened), Is.True);
            Assert.That(scene.World.TryChangeBoundaries(edits, out _, out failure), Is.True, failure.ToString());
            foreach (var edit in edits)
                Assert.That(scene.World.Grid.GetBoundary(edit.Edge).Equals(edit.Value), Is.True);
            Assert.That(new BoundaryBodyQuery(scene.World.Grid, edits).IsEmpty, Is.True);
        }

        [Test]
        public void ClosingEdgesPreserveFractionalOverlapHeightAndTheFullMovingBody()
        {
            var grid = new WorldGridSimulation(12, 5, new CellData(TerrainKind.Ground, CellArea.Interior),
                Array.Empty<GasDefinition>()).Grid;
            var edits = new[]
            {
                new BoundaryEdit(new BoundaryCoord(10, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(7, 2, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(3, 2, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor))
            };
            var query = new BoundaryBodyQuery(grid, edits);
            Assert.That(query.IntersectsBody(3.75, .25, 2), Is.True);
            Assert.That(query.IntersectsBody(4, .25, 2), Is.False);
            Assert.That(query.IntersectsBody(6.5, 0, 2), Is.False);
            Assert.That(query.IntersectsBody(6.5, 0, 3), Is.True);
            Assert.That(query.IntersectsBodyMovement(new CellCoord(8, 1), new CellCoord(5, 1), 2), Is.True);
            Assert.That(query.IntersectsBodyMovement(new CellCoord(8, 1), new CellCoord(7, 1), 2), Is.False);
        }

        [Test]
        public void CommittingAClosedDoorOrWallAcrossATravellingBodyRejectsUntilThatSameInvaderClearsIt()
        {
            var scene=new Scene(Layout.OpeningInvader);
            scene.Enter();
            var edge=scene.Door.Value;
            scene.Until(()=>scene.World.Grid.GetBoundary(edge).Kind==BoundaryKind.OpenDoor &&
                scene.Current.X>edge.X-.8f && scene.Current.X<edge.X-.2f && Math.Abs(scene.Current.Y-edge.Y)<1e-5);
            var opened=scene.World.Grid.GetBoundary(edge);
            var closed=opened.WithDoorOpen(false);
            var wall=scene.World.Construction.BoundaryDefinitions.First(definition=>definition.Kind==BoundaryKind.Wall);
            var before=scene.Current;
            var integrity=scene.Health(edge);
            double bodyHealth=CharacterHealth(scene.World,before.CharacterId);
            var physical=new List<ItemInstanceView>();scene.World.IndividualItems.Collect(null,physical);
            string[] identities=physical.Select(item=>item.Id).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            foreach(var candidate in new[]{closed,new CellBoundary(BoundaryKind.Wall,profile:wall.Profile)})
            {
                Assert.That(scene.World.TryChangeBoundary(edge,candidate,out _,out var failure),Is.False);
                Assert.That(failure,Is.EqualTo(GridFailure.Occupied));
                Assert.That(scene.World.Grid.GetBoundary(edge).Equals(opened),Is.True);
                Assert.That(scene.Health(edge).Health,Is.EqualTo(integrity.Health));
                Assert.That(scene.Health(edge).DefinitionId,Is.EqualTo(integrity.DefinitionId));
                Assert.That(scene.Current.CharacterId,Is.EqualTo(before.CharacterId));
                Assert.That(scene.Current.X,Is.EqualTo(before.X));
                Assert.That(scene.Current.Y,Is.EqualTo(before.Y));
                Assert.That(scene.CoreHealth,Is.EqualTo(scene.InitialCore));
            }
            var previous=before;
            void AdvanceForward(Func<bool> finished)
            {
                foreach(var frame in scene.FramesUntil(finished,"경계 커밋 거절 뒤 같은 적의 정상 횡단"))
                {
                    var current=scene.Current;
                    Assert.That(current.CharacterId,Is.EqualTo(before.CharacterId));
                    Assert.That(current.X,Is.GreaterThanOrEqualTo(previous.X-1e-5f),"Rejecting an intersecting boundary cannot rewind a committed movement edge.");
                    double budget=Math.Max(previous.WalkingCellsPerSecond,current.WalkingCellsPerSecond)*.1;
                    Assert.That(current.X-previous.X,Is.LessThanOrEqualTo(budget+1e-4),"The same body advances only by its normal walking budget.");
                    previous=current;
                }
            }
            AdvanceForward(()=>scene.Current.X>=edge.X+1);
            Assert.That(scene.World.Grid.GetBoundary(edge).Kind,Is.EqualTo(BoundaryKind.OpenDoor),"Close the actual open door after the body clears it; the successful command must change state.");
            Assert.That(scene.World.TryChangeBoundary(edge,closed,out _,out var closeFailure),Is.True,closeFailure.ToString());
            Assert.That(scene.World.Grid.GetBoundary(edge).Equals(closed),Is.True);
            AdvanceForward(()=>scene.CoreHealth<scene.InitialCore);
            Assert.That(scene.World.Defense.Entered,Is.EqualTo(1));
            Assert.That(scene.World.Defense.ActiveCount,Is.EqualTo(1));
            Assert.That(CharacterHealth(scene.World,before.CharacterId),Is.EqualTo(bodyHealth));
            Assert.That(scene.Health(edge).Health,Is.EqualTo(integrity.Health));
            physical.Clear();scene.World.IndividualItems.Collect(null,physical);
            Assert.That(physical.Select(item=>item.Id).OrderBy(id=>id,StringComparer.Ordinal),Is.EqualTo(identities));
            scene.AssertResourceTotals();
            scene.AssertAuthoredUnchanged();
        }

        private static double CharacterHealth(GridWorld world,string actor)
        {
            double health=0;
            for(int part=0;part<world.Bodies.GetPartCount(actor);part++)
            {Assert.That(world.Bodies.TryReadPart(actor,part,out var body),Is.True);health+=body.Health;}
            return health;
        }

        internal enum Layout { OpenDetour, DoorDetour, SealedWall, OpeningInvader, ExteriorWall, ExteriorOpeningInvader }

        internal sealed class Scene
        {
            internal GridWorld World;
            internal readonly List<BoundaryCoord> Barriers=new();
            internal readonly BoundaryCoord? Door;
            internal readonly int InitialCore;
            internal bool UsedUpperWalkway,CrossedDivider,SawOpenDoor;
            private readonly Dictionary<Object,string> originals=new();
            private readonly string enemy;
            private string actor;

            internal Scene(Layout layout,SiegePlanPolicySO siege=null)
            {
                var catalog=Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                InvaderBlueprintSO opener=null;InvaderMovementSO movementClone=null;
                enemy=Scout;
                try
                {
                    using(var content=new SerializedObject(catalog))
                    {
                        var invaders=content.FindProperty("invaders");
                        InvaderBlueprintSO source=null;
                        for(int i=0;i<invaders.arraySize;i++)
                        {
                            var candidate=(InvaderBlueprintSO)invaders.GetArrayElementAtIndex(i).objectReferenceValue;
                            if(candidate.Id==Scout){source=candidate;break;}
                        }
                        Assert.That(source,Is.Not.Null);
                        using var settings=new SerializedObject(source);
                        var movement=(InvaderMovementSO)settings.FindProperty("movement").objectReferenceValue;
                        var breach=(InvaderBreachSO)settings.FindProperty("breach").objectReferenceValue;
                        Assert.That(breach,Is.Not.Null,"Apply the real invader breach migration before these contracts run.");
                        Record(source);Record(movement);Record(breach);
                        using(var authored=new SerializedObject(breach))
                        {
                            Assert.That(authored.FindProperty("canBreakDoors").boolValue,Is.True);
                            Assert.That(authored.FindProperty("canBreakWalls").boolValue,Is.True);
                            Assert.That(authored.FindProperty("damagePerStrike").doubleValue,Is.EqualTo(10));
                            Assert.That(authored.FindProperty("strikeSeconds").doubleValue,Is.EqualTo(1));
                        }
                        using(var authored=new SerializedObject(movement))
                        {
                            Assert.That(authored.FindProperty("canOpenDoors").boolValue,Is.False);
                            Assert.That(authored.FindProperty("standingHeightCells").intValue,Is.EqualTo(2));
                        }
                        if(layout==Layout.OpeningInvader || layout==Layout.ExteriorOpeningInvader || siege!=null)
                        {
                            opener=Object.Instantiate(source);movementClone=Object.Instantiate(movement);
                            using(var edit=new SerializedObject(movementClone))
                            {edit.FindProperty("canOpenDoors").boolValue=layout==Layout.OpeningInvader||layout==Layout.ExteriorOpeningInvader;edit.ApplyModifiedPropertiesWithoutUndo();}
                            using(var edit=new SerializedObject(opener))
                            {
                                edit.FindProperty("id").stringValue=siege?"invader:contract-engineer":"invader:contract-door-opener";
                                edit.FindProperty("siege").objectReferenceValue=siege;
                                edit.FindProperty("movement").objectReferenceValue=movementClone;
                                edit.ApplyModifiedPropertiesWithoutUndo();
                            }
                            enemy=opener.Id;
                            int next=invaders.arraySize;invaders.arraySize=next+1;
                            invaders.GetArrayElementAtIndex(next).objectReferenceValue=opener;
                            content.ApplyModifiedPropertiesWithoutUndo();
                        }
                    }
                    World=catalog.CreateWorld(Width,Height,new CellData(TerrainKind.Ground,CellArea.Interior));
                }
                finally{Object.DestroyImmediate(opener);Object.DestroyImmediate(movementClone);Object.DestroyImmediate(catalog);}
                Assert.That(World.Facilities.TryPlaceForSetup(Core,"dungeon-core",new CellCoord(14,0),0,out var reason),Is.True,reason);
                Assert.That(World.Facilities.TryPlaceForSetup(Stock,"warehouse",new CellCoord(17,0),0,out reason),Is.True,reason);
                Assert.That(World.Facilities.TryDepositItem(Stock,"wood",7),Is.True);
                InitialCore=CoreHealth;
                var wall=World.Construction.BoundaryDefinitions.First(row=>row.Kind==BoundaryKind.Wall);
                var door=World.Construction.BoundaryDefinitions.First(row=>row.Kind==BoundaryKind.ClosedDoor && !row.ConnectsServices);
                if(layout==Layout.OpenDetour || layout==Layout.OpeningInvader)Door=new BoundaryCoord(Divider,0,BoundaryAxis.Vertical);
                else if(layout==Layout.DoorDetour)Door=new BoundaryCoord(Divider,3,BoundaryAxis.Vertical);
                else if(layout==Layout.ExteriorOpeningInvader)Door=new BoundaryCoord(0,0,BoundaryAxis.Vertical);
                bool exterior=layout==Layout.ExteriorWall || layout==Layout.ExteriorOpeningInvader;
                foreach(int x in exterior?new[]{0,Width}:new[]{Divider})for(int y=0;y<Height;y++)
                {
                    if(layout==Layout.OpenDetour && (y==3 || y==4))continue;
                    var edge=new BoundaryCoord(x,y,BoundaryAxis.Vertical);
                    var definition=Door.HasValue && Door.Value.Equals(edge)?door:wall;
                    Assert.That(World.TryChangeBoundary(edge,new CellBoundary(definition.Kind,profile:definition.Profile),out _,out var failure),Is.True,failure.ToString());
                    Assert.That(World.Construction.TrySetBoundaryAutomaticRepair(edge,false,out reason),Is.True,reason);
                    Barriers.Add(edge);
                }
                if(layout==Layout.OpenDetour || layout==Layout.DoorDetour)
                {
                    for(int x=2;x<=10;x++)
                        Assert.That(World.TryChangeBoundary(new BoundaryCoord(x,3,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor),out _,out var failure),Is.True,failure.ToString());
                    // These real authored stair links deliberately make the detour longer
                    // than attacking the direct ground barrier. Stage priority still wins.
                    Assert.That(World.TryAddTraversalLink(new TraversalLink("breach-detour-up",new CellCoord(2,0),new CellCoord(2,3),TraversalKind.Stairs,2000),out var up),Is.True,up.ToString());
                    Assert.That(World.TryAddTraversalLink(new TraversalLink("breach-detour-down",new CellCoord(10,3),new CellCoord(10,0),TraversalKind.Stairs,2000),out var down),Is.True,down.ToString());
                }
            }

            internal void Enter()
            {
                BeginEntry();
                Until(()=>Invader.ArrivalOffsetX==0);
                Assert.That(Policy.StandingHeightCells,Is.EqualTo(2));
            }
            internal void BeginEntry()
            {
                Assert.That(World.Defense.TryAnnounceRaid("core-siege",Core,out var notice),Is.True);
                Assert.That(World.Defense.TrySendRaider(notice,enemy,Entry),Is.True);
                actor=World.Defense.ReadInvader(0).CharacterId;
            }
            internal InvaderView Current=>Invader;
            internal SavedInvader Arrival=>GridWorldPersistence.CaptureForSceneReload(World).defense.invaders.Single(row=>row.characterId==actor);
            internal TraversalPolicy Policy
            {get{Assert.That(World.Defense.TryReadTraversalPolicy(actor,out var value),Is.True);return value;}}
            private InvaderView Invader
            {get{for(int i=0;i<World.Defense.ActiveCount;i++)if(World.Defense.ReadInvader(i).CharacterId==actor)return World.Defense.ReadInvader(i);Assert.Fail("The actual raider departed before reaching the core.");return default;}}
            internal int CoreHealth
            {get{Assert.That(World.Facilities.TryGetSnapshot(Core,out var core),Is.True);return core.CoreHealth;}}
            internal BoundaryIntegrityView Health(BoundaryCoord edge)
            {Assert.That(World.Construction.TryReadBoundaryIntegrity(edge,out var value),Is.True);return value;}
            internal void Until(Func<bool> finished)
            {foreach(var frame in FramesUntil(finished,"실제 침입 목표 실행")){ }}
            internal IEnumerable<(GridWorld world,string moment)> FramesUntil(Func<bool> finished,string moment)
            {
                for(int tick=0;tick<1800 && !finished();tick++)
                {
                    World.Tick(.1,Air);
                    var current=Invader;
                    UsedUpperWalkway |= current.Y>=2.9f;
                    CrossedDivider |= current.X>=Divider;
                    SawOpenDoor |= Door.HasValue && World.Grid.GetBoundary(Door.Value).Kind==BoundaryKind.OpenDoor;
                    yield return (World,moment);
                }
                Assert.That(finished(),Is.True,"The actual objective-driven raid did not reach its next breach or core-attack stage within the existing raid verification window.");
            }
            internal void Reload()
            {
                var save=ResidentNeedTests.Save(World);
                int core=CoreHealth;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,World,out var restored,out var reason),Is.True,reason);
                World=restored;
                Assert.That(CoreHealth,Is.EqualTo(core));
                Assert.That(World.Defense.ActiveCount,Is.EqualTo(1));
                AssertResourceTotals();
            }
            internal void AssertWallsUndamaged()
            {foreach(var edge in Barriers.Where(edge=>!Door.HasValue || !Door.Value.Equals(edge)))Assert.That(Health(edge).Health,Is.EqualTo(Health(edge).MaximumHealth));}
            internal void AssertAllBoundariesUndamaged()
            {foreach(var edge in Barriers)Assert.That(Health(edge).Health,Is.EqualTo(Health(edge).MaximumHealth));}
            internal void AssertResourceTotals()
            {
                Assert.That(World.Facilities.TryGetSnapshot(Stock,out var stock),Is.True);
                Assert.That(stock.Inventory.Count("wood"),Is.EqualTo(7));
                Assert.That(stock.Inventory.Available("wood"),Is.EqualTo(7));
                int wood=World.Facilities.Snapshots.Sum(row=>row.Inventory.Count("wood"))+
                    World.Construction.Workforce.WorkerSnapshots.Sum(row=>row.Bag.Count("wood"))+
                    World.Construction.Ground.PileSnapshots.Sum(row=>row.Inventory.Count("wood"))+
                    World.Construction.SiteSnapshots.Sum(row=>row.Delivered.Count("wood"));
                for(int i=0;i<World.Defense.ActiveCount;i++)
                {var visitor=World.Defense.ReadInvader(i);if(visitor.CargoItem=="wood")wood+=visitor.CargoUnits;}
                Assert.That(wood,Is.EqualTo(7));
                Assert.That(World.Construction.SiteSnapshots,Is.Empty);
            }
            private void Record(Object source)=>originals.Add(source,JsonUtility.ToJson(source));
            internal void AssertAuthoredUnchanged()
            {foreach(var pair in originals)Assert.That(JsonUtility.ToJson(pair.Key),Is.EqualTo(pair.Value));}
        }
    }
}
