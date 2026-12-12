using System;
using System.Collections;
using System.IO;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureLedgeContinuity(Camera camera, Action<string> capture, string[] people)
        {
            host.SetSimulationSpeed(0);
            var world=host.World;
            var saved=GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var isolated,out var reason),Is.True,reason);
            CharacterAppearanceVisualVerification.VerifyMotion(isolated,people[0],EvidencePath("motion-contracts.txt"));
            string actor=people[0];
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out reason),Is.True,reason);
            var upper=new CellCoord(45,10); var lower=new CellCoord(37,8);
            void Move(CellCoord cell) => Assert.That(world.CharacterOrderCommands.TryIssue(actor,
                new OrderTarget("tactics",cell.X+":"+cell.Y,"move"),out reason),Is.True,reason);
            Move(upper); host.SetSimulationSpeed(4);
            double deadline=Time.realtimeSinceStartupAsDouble+60;
            while(true)
            {
                world.Construction.Workforce.TryReadWorker(actor,out var w);
                if(w.Cell==upper && !w.NextCell.HasValue)break;
                Assert.That(Time.realtimeSinceStartupAsDouble,Is.LessThan(deadline),"normal approach to existing terrain");
                yield return null;
            }
            host.SetSimulationSpeed(0);
            camera.orthographicSize=4;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(40.5f,10.5f,-10));
            var view=host.GetComponentInChildren<GridFacilityView>();
            using var trace=new StreamWriter(EvidencePath("ledge.tsv")){AutoFlush=true};
            trace.WriteLine("clip\tframe\trealtime\tgame\tx\ty\tnextX\tnextY\tfraction\tlift\tshownX\tshownY");
            int down=0,up=0;
            foreach(var speed in new[]{1,4})
            {
                foreach(var destination in new[]{lower,upper})
                {
                    string clip=(destination==lower?"down":"up")+"-"+speed+"x";
                    string folder=EvidencePath(clip+"-frames");Directory.CreateDirectory(folder);
                    Move(destination);host.SetSimulationSpeed(speed);
                    double start=Time.realtimeSinceStartupAsDouble;
                    using var timing=new StreamWriter(Path.Combine(folder,"timing.tsv"));
                    int arrived=0;
                    for(int frame=0;frame<400;frame++)
                    {
                        while(Time.realtimeSinceStartupAsDouble<start+frame/20d)yield return null;
                        world.Construction.Workforce.TryReadWorker(actor,out var w);
                        var shown=CharacterAppearanceVisualVerification.ReadRenderedWorker(view,actor,out var renderedAt);
                        if(w.TravelLift>0 && w.NextCell.HasValue){if(w.NextCell.Value.Y>w.Cell.Y)up++;else down++;}
                        trace.WriteLine($"{clip}\t{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{renderedAt:R}\t{w.Cell.X}\t{w.Cell.Y}\t{w.NextCell?.X}\t{w.NextCell?.Y}\t{w.TravelFraction:R}\t{w.TravelLift:R}\t{shown.x:R}\t{shown.y:R}");
                        capture(Path.Combine(folder,frame.ToString("D4")+".bmp"));
                        timing.WriteLine($"{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}");
                        arrived=w.Cell==destination&&!w.NextCell.HasValue?arrived+1:0;
                        if(arrived>=12)break;
                        yield return null;
                    }
                    Assert.That(arrived,Is.GreaterThanOrEqualTo(12),clip+" normal move must finish");
                    capture(EvidencePath(clip+".png"));host.SetSimulationSpeed(0);
                }
            }
            Assert.That(up,Is.GreaterThan(0));Assert.That(down,Is.GreaterThan(0));
            File.WriteAllText(EvidencePath("ledge-result.txt"),$"PASS actual Demo terrain, directed round trip at 1x/4x; airborne frames up={up} down={down}; no terrain, actor position, needs or speed mutations.\n");
        }
    }
}
