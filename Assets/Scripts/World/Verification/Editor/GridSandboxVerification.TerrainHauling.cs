using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureTerrainHauling(Camera camera,Action<string> capture,string[] people)
        {
            host.SetSimulationSpeed(0);
            var world=host.World;var ground=world.Construction.Ground;
            bool surfaceAudit=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SURFACE_OCCLUSION")=="1";
            bool diagnose=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_DOOR_STOCK")=="1";
            bool waterDoor=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_DOOR")=="1";
            if(waterDoor)
            {
                var tests=new DungeonStory.World.Contracts.Tests.DoorPassagesTests();
                tests.OpenPassageStaysOpenUntilLastTravellerClearsAndThenCloses();
                tests.RestoredOpenDoorClosesWithoutSavingTransientTimer();
                tests.CustomerOpensClosedDoorAndDoorClosesAfterArrival();
                CharacterAppearanceVisualVerification.VerifyMotion(world,people[0],EvidencePath("motion-contract.txt"));
            }
            using var log=new StreamWriter(EvidencePath("terrain-haul.txt")){AutoFlush=true};
            var targets=new[]{"wood","stone"}.Select(item=>ground.NodeSnapshots
                .Where(n=>!n.ExcavatesTerrain&&n.Item==item&&n.Cell.X>=45)
                .OrderByDescending(n=>n.Cell.X).First()).ToArray();
            var before=targets.ToDictionary(n=>n.Item,n=>Stored(n.Item));
            foreach(var node in targets)
            {
                Assert.That(ground.TryOrderHarvest(node.Cell,node.Units),Is.True);
                log.WriteLine($"ORDER {node.Item} cell={node.Cell} units={node.Units} initialStored={before[node.Item]}");
            }
            for(int i=0;i<people.Length;i++)
            {
                Assert.That(world.Residents.TrySetWorkPriority(people[i],ResidentWorkKinds.Harvesting,i<2?1:0),Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(people[i],ResidentWorkKinds.Hauling,i<2?2:1),Is.True);
            }
            log.WriteLine("Actual Demo, existing nodes and warehouse, six residents; two harvesting priorities and ordinary hauling. No position/needs/material/terrain injection. Entire capture at 1x.");
            var view=host.GetComponentInChildren<GridFacilityView>();
            var doorStates=new Dictionary<DungeonStory.World.Spatial.BoundaryCoord,DungeonStory.World.Spatial.BoundaryKind>();
            int doorOpened=0,doorClosed=0;
            for(int y=0;y<world.Grid.Height;y++)for(int x=0;x<=world.Grid.Width;x++)
            {
                var edge=new DungeonStory.World.Spatial.BoundaryCoord(x,y,DungeonStory.World.Spatial.BoundaryAxis.Vertical);
                var kind=world.Grid.GetBoundary(edge).Kind;
                if(kind==DungeonStory.World.Spatial.BoundaryKind.OpenDoor||kind==DungeonStory.World.Spatial.BoundaryKind.ClosedDoor)doorStates.Add(edge,kind);
            }
            var doorEdges=doorStates.Keys.ToArray();
            var previous=new Dictionary<string,ConstructionWorkerSnapshot>();
            var shownBefore=new Dictionary<string,(Vector2 p,double time)>();
            var stalled=new Dictionary<string,double>();
            int up=0,down=0,loadedUp=0,loadedDown=0,frame=0,completed=0;
            double worstStall=0,maxShownJump=0;
            string phase="field";string folder=EvidencePath("field-frames");Directory.CreateDirectory(folder);
            camera.orthographicSize=waterDoor?4.5f:7.5f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(waterDoor?new Vector3(38,10,-10):new Vector3(52,11.5f,-10));
            for(int i=0;i<8;i++)yield return null;
            capture(EvidencePath("field-before.png"));
            using var trace=new StreamWriter(EvidencePath("movement.tsv")){AutoFlush=true};
            trace.WriteLine("frame\tphase\treal\tgame\tactor\tstage\tpaused\tx\ty\tnextX\tnextY\tfraction\tlift\tspeed\twood\tstone\tshownX\tshownY\tshownTime\tstalled");
            using var timing=new StreamWriter(EvidencePath("frames.tsv")){AutoFlush=true};
            timing.WriteLine("frame\tphase\treal\tgame\twoodRemaining\tstoneRemaining\twoodStored\tstoneStored");
            double start=Time.realtimeSinceStartupAsDouble,next=start,deadline=start+(diagnose?90:220),lastGame=world.Facilities.SimulatedSeconds;
            host.SetSimulationSpeed(diagnose?4:1);
            try
            {
                while(Time.realtimeSinceStartupAsDouble<deadline)
                {
                    while(Time.realtimeSinceStartupAsDouble<next)yield return null;
                    double now=Time.realtimeSinceStartupAsDouble,game=world.Facilities.SimulatedSeconds,dt=game-lastGame;
                    lastGame=game;
                    if(waterDoor && !diagnose && frame==3100)
                    {
                        host.SetSimulationSpeed(4);
                        log.WriteLine("END VISUAL CAPTURE: first155 real seconds1x; continuing ordinary work4x to complete stored quantity checks.");
                    }
                    foreach(var edge in doorEdges)
                    {
                        var state=world.Grid.GetBoundary(edge).Kind;
                        if(state==doorStates[edge])continue;
                        if(state==DungeonStory.World.Spatial.BoundaryKind.OpenDoor)doorOpened++;
                        if(state==DungeonStory.World.Spatial.BoundaryKind.ClosedDoor)doorClosed++;
                        log.WriteLine($"DOOR frame={frame} game={game:F3} edge={edge.X},{edge.Y} {doorStates[edge]}->{state}");
                        doorStates[edge]=state;
                    }
                    foreach(string id in people)
                    {
                        Assert.That(world.Construction.Workforce.TryReadWorker(id,out var w),Is.True);
                        int cargo=w.Bag.Count("wood")+w.Bag.Count("stone");
                        if(previous.TryGetValue(id,out var old))
                        {
                            bool sameEdge=w.Cell==old.Cell&&w.NextCell==old.NextCell;
                            bool noAdvance=sameEdge&&Math.Abs(w.TravelFraction-old.TravelFraction)<.000001f;
                            stalled[id]=w.NextCell.HasValue&&!w.Paused&&noAdvance?stalled[id]+dt:0;
                            worstStall=Math.Max(worstStall,stalled[id]);
                            Assert.That(stalled[id],Is.LessThan(3),"unpaused pending movement stalled: "+id+" "+w.Stage);
                            if(w.NextCell.HasValue&&w.NextCell.Value.Y!=w.Cell.Y&&!sameEdge)
                            {
                                if(w.NextCell.Value.Y>w.Cell.Y){up++;if(cargo>0)loadedUp++;}
                                else{down++;if(cargo>0)loadedDown++;}
                            }
                        }
                        else stalled[id]=0;
                        var shown=CharacterAppearanceVisualVerification.ReadRenderedWorker(view,id,out double shownTime);
                        if(shownBefore.TryGetValue(id,out var prior)&&shownTime>prior.time&&w.Cell.X>=37&&previous[id].Cell.X>=37)
                        {
                            float delta=Mathf.Abs(shown.x-prior.p.x);
                            maxShownJump=Math.Max(maxShownJump,delta);
                            if(delta>Math.Max(.25,w.WalkingCellsPerSecond*(shownTime-prior.time)*1.5))
                                log.WriteLine($"MOTION_REVIEW actor={id} frame={frame} dx={delta:F4} dt={shownTime-prior.time:F4} speed={w.WalkingCellsPerSecond:F3} stage={w.Stage}");
                        }
                        shownBefore[id]=(shown,shownTime);previous[id]=w;
                        trace.WriteLine($"{frame}\t{phase}\t{now-start:R}\t{game:R}\t{id}\t{w.Stage}\t{w.Paused}\t{w.Cell.X}\t{w.Cell.Y}\t{w.NextCell?.X}\t{w.NextCell?.Y}\t{w.TravelFraction:R}\t{w.TravelLift:R}\t{w.WalkingCellsPerSecond:R}\t{w.Bag.Count("wood")}\t{w.Bag.Count("stone")}\t{shown.x:R}\t{shown.y:R}\t{shownTime:R}\t{stalled[id]:R}");
                    }
                    int wood=Remaining(targets[0]),stone=Remaining(targets[1]);
                    bool allStored=targets.All(n=>Stored(n.Item)==before[n.Item]+n.Units)&&
                        people.All(id=>world.Construction.Workforce.TryReadWorker(id,out var w)&&w.Bag.Count("wood")+w.Bag.Count("stone")==0)&&
                        ground.PileSnapshots.All(p=>p.Item!="wood"&&p.Item!="stone");
                    if(!waterDoor&&phase=="field"&&wood==0&&stone==0&&previous.Values.Any(w=>w.Cell.X<38&&w.Cell.X>25&&w.Bag.Count("wood")+w.Bag.Count("stone")>0))
                    {
                        phase="deposit";folder=EvidencePath("deposit-frames");Directory.CreateDirectory(folder);
                        camera.orthographicSize=5.625f;
                        camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(29,10.5f,-10));
                        log.WriteLine($"CAMERA_CUT frame={frame} game={game:F2} field to existing warehouse");
                    }
                    if(!diagnose && (surfaceAudit ? frame>=700 && frame<880 : (!waterDoor || frame>=300 && frame<3100)))capture(Path.Combine(folder,$"{frame:D5}.bmp"));
                    if(surfaceAudit && (frame==740 || frame==820))CaptureSurfaceLayers(camera,capture,frame);
                    timing.WriteLine($"{frame}\t{phase}\t{now-start:R}\t{game:R}\t{wood}\t{stone}\t{Stored("wood")}\t{Stored("stone")}");
                    if(frame%200==0)log.WriteLine($"PROGRESS frame={frame} game={game:F2} remaining={wood}/{stone} stored={Stored("wood")}/{Stored("stone")} worstStall={worstStall:F3}");
                    completed=wood==0&&stone==0&&allStored?completed+1:0;
                    frame++;next=start+frame/20d;
                    if(surfaceAudit && frame>=880)break;
                    if(completed>=20)break;
                    yield return null;
                }
                if(surfaceAudit)
                {
                    log.WriteLine($"PASS surface capture current Demo; frames={frame} worstPendingStall={worstStall:F4}");
                    yield break;
                }
                File.WriteAllText(EvidencePath("final-world.json"),JsonUtility.ToJson(DungeonStory.World.Persistence.GridWorldPersistence.Capture(world),true));
                foreach(var pile in ground.PileSnapshots)log.WriteLine("FINAL PILE "+JsonUtility.ToJson(pile));
                foreach(string id in people)
                    foreach(var entry in world.Residents.GetRecentActivity(id))
                        log.WriteLine($"FINAL JOURNAL {id}: {entry.KindId} {entry.Description} count={entry.Count}");
                Assert.That(completed,Is.GreaterThanOrEqualTo(20),"both original resource nodes fully harvested and stored, no loose/carry remainder");
                Assert.That(up>0&&down>0&&loadedUp>0&&loadedDown>0,Is.True,"empty and loaded ledge movement in both directions");
                capture(EvidencePath("warehouse-complete.png"));
                if(waterDoor)
                {
                    Assert.That(doorOpened,Is.GreaterThan(0));Assert.That(doorClosed,Is.GreaterThan(0));
                    log.WriteLine($"DOOR PASS opens={doorOpened} closes={doorClosed}");
                }
                foreach(string id in people)
                    foreach(var entry in world.Residents.GetRecentActivity(id))
                        log.WriteLine($"JOURNAL {id}: {entry.KindId} {entry.Description} count={entry.Count}");
                log.WriteLine($"PASS actual harvest and delivery; up={up} down={down} loadedUp={loadedUp} loadedDown={loadedDown} worstPendingStall={worstStall:F4} maxOutdoorShownStepX={maxShownJump:F4} frames={frame}");
            }
            finally{host.SetSimulationSpeed(0);}
            int Stored(string item)=>world.Facilities.Snapshots.Sum(f=>f.Inventory.Count(item));
            int Remaining(GroundNodeSnapshot node)=>ground.TryReadNode(node.Cell,out var current)?current.Units:0;
        }
    }
}
