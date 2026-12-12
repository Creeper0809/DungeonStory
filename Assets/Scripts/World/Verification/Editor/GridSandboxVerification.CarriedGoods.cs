using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureCarriedGoods(GridWorld world,Camera camera,Action<string> capture,string actor)
        {
            var baseline=GridWorldPersistence.Capture(world);baseline.calendar.elapsedSeconds=100;
            baseline.weather=SavedWeatherProfile.Capture(new WeatherDefinition(73,1440,1440,1440,1,0,1,1));
            using var report=new StreamWriter(EvidencePath("carried-goods.txt"));
            using var trace=new StreamWriter(EvidencePath("carried-goods.tsv"));
            trace.WriteLine("item\tframe\trealtime\tx\tbag\tstored\tquads");
            foreach(var sample in new[]{("wood",6),("ore",4),("ration-plate",6),("water",6)})
            {
                host.SetSimulationSpeed(0);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(baseline,world,out var restored,out var reason),Is.True,reason);
                world=restored;host.ReplaceWorld(world,host.Coordinates);host.SetEnvironmentInputs(new EnvironmentStepInputs(20,70));
                Assert.That(world.Facilities.TryPlaceForSetup("carry-storage","demo-start-storage",new CellCoord(11,9),0,out reason),Is.True,reason);
                Assert.That(world.Construction.Ground.TryDrop(new CellCoord(4,9),sample.Item1,sample.Item2),Is.True);
                camera.orthographicSize=2.7f;camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(7.8f,10,-10));
                for(int i=0;i<8;i++)yield return null;
                capture(EvidencePath(sample.Item1+"-before.png"));
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,false,out reason),Is.True,reason);
                var pile=WorkforceSimulation.GroundPileKey(new CellCoord(4,9),sample.Item1);
                Assert.That(world.CharacterOrderCommands.TryIssue(actor,new OrderTarget("ground",pile),out reason),Is.True,reason);
                string folder=EvidencePath(sample.Item1+"-frames");Directory.CreateDirectory(folder);
                bool sawCarry=false,sawWalk=false,sawSprite=false,capturedCarry=false;int completeFrames=0;float startX=0;
                host.SetSimulationSpeed(1);double start=Time.realtimeSinceStartupAsDouble;
                int frame=0;
                for(;frame<400;frame++)
                {
                    while(Time.realtimeSinceStartupAsDouble<start+frame*.05)yield return null;
                    Assert.That(world.Construction.Workforce.TryReadWorker(actor,out var w),Is.True);
                    int count=w.Bag.Count(sample.Item1);float x=Mathf.Lerp(w.Cell.X,w.NextCell?.X??w.Cell.X,w.TravelFraction);
                    if(count>0){if(!sawCarry)startX=x;sawCarry=true;sawWalk|=Mathf.Abs(x-startX)>.8f;}
                    var renderers=host.GetComponentsInChildren<MeshRenderer>().Where(r=>r.name=="Carried item atlas"&&r.enabled).ToArray();
                    int quads=renderers.Sum(r=>r.GetComponent<MeshFilter>().sharedMesh.vertexCount/4);
                    sawSprite|=count>0&&quads>0;
                    world.Facilities.TryGetSnapshot("carry-storage",out var stock);int stored=stock.Inventory.Count(sample.Item1);
                    capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                    if(!capturedCarry&&count>0&&sawWalk)
                    {
                        File.Copy(Path.Combine(folder,frame.ToString("D4")+".png"),EvidencePath(sample.Item1+"-carrying.png"),true);
                        capturedCarry=true;
                    }
                    trace.WriteLine($"{sample.Item1}\t{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{x:R}\t{count}\t{stored}\t{quads}");
                    if(stored==sample.Item2&&count==0)
                    {
                        // Delivery is complete. Ordinary draft keeps the next dining-restock
                        // job from immediately moving the food again while we film empty hands.
                        if(completeFrames==0)Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out reason),Is.True,reason);
                        completeFrames++;if(completeFrames>=10)break;
                    }
                    yield return null;
                }
                host.SetSimulationSpeed(0);
                Assert.That(sawCarry&&sawWalk&&sawSprite,Is.True,"Actual moving bag and sprite required: "+sample.Item1);
                Assert.That(completeFrames,Is.GreaterThanOrEqualTo(10),"Actual delivery required: "+sample.Item1);
                Assert.That(host.GetComponentsInChildren<MeshRenderer>().Any(r=>r.name=="Carried item atlas"&&r.enabled),Is.False,"No stale carried art after deposit");
                capture(EvidencePath(sample.Item1+"-deposited.png"));
                report.WriteLine($"PASS {sample.Item1}: {sample.Item2} actual ground→bag→storage; moving sprite observed; empty bag hides cargo; frames={frame+1}.");report.Flush();trace.Flush();
            }
        }
    }
}
