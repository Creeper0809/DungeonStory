using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using NUnit.Framework;
using DungeonStory.World.Residents;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyResidentBreakdownContracts()
        {
            RequireBatch();
            PrimitiveCareAuthoring.Install(); SanitationAuthoring.Install(); ResidentBreakdownAuthoring.Install();
            var rows=RunContractFixture(typeof(ResidentBreakdownEpisodeTests)).ToArray();
            File.WriteAllLines(EvidencePath("breakdown-episode-contracts.txt"),rows);
            Assert.That(rows.Length,Is.GreaterThanOrEqualTo(22),"Eighteen actions plus natural trigger, invalid save, ground food and interruption.");
            Assert.That(rows.All(r=>r.StartsWith("PASS ",StringComparison.Ordinal)),Is.True,string.Join("\n",rows.Where(r=>!r.StartsWith("PASS ",StringComparison.Ordinal))));
        }
        private static IEnumerator CaptureBreakdownEpisodes(Camera camera,Action<string> capture)
        {
            string folder=EvidencePath("breakdown-episodes");Directory.CreateDirectory(folder);
            using var report=new StreamWriter(Path.Combine(folder,"observations.txt")){AutoFlush=true};
            report.WriteLine("Controlled valid saved episodes select the eighteen authored variants; FoodBinge uses the natural sustained-need trigger. Real Demo definitions, inventory, pollution, helper relationships and actual host 4x ticks. Real body/appearance and granted starting clothes. No manual Tick or forced phase completion. Clips target 30 fps using the shared uncompressed bitmap capture; actual frame timestamps are recorded and at least 20 captured fps is required. Functional completion/save/cancel assertions are in breakdown-episode-contracts.txt.");
            var completed=new List<string>();
            foreach(var kind in ResidentBreakdownEpisodeTests.Kinds)
            {
                host.SetSimulationSpeed(0);
                var world=ResidentBreakdownEpisodeTests.CreateScenario(kind,kind==ResidentBreakdownKind.FoodBinge);
                host.ReplaceWorld(world,host.Coordinates);
                camera.orthographicSize=6.2f;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(10,2.5f,-10));
                string clip=Path.Combine(folder,kind.ToString());Directory.CreateDirectory(clip);
                using var trace=new StreamWriter(Path.Combine(clip,"frames.tsv")){AutoFlush=true};
                trace.WriteLine("frame\twallSeconds\tgameSeconds\tactor\tx\ty\tnextX\tnextY\ttravel\tbreakdown\tphase\telapsed\taction\tactivity\ttarget\tusing\tbag\twater\tpollution\tneed");
                File.WriteAllText(Path.Combine(clip,"initial.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world),true));
                for(int i=0;i<5;i++)yield return null;
                capture(Path.Combine(clip,"initial.png"));
                double duration=kind==ResidentBreakdownKind.BedFixation?50:
                    kind==ResidentBreakdownKind.HypervigilantSleep?45:kind==ResidentBreakdownKind.ExhaustionCollapse?40:12;
                double begin=Time.realtimeSinceStartupAsDouble,nextFrame=begin;
                int frame=0;bool seen=false;var phases=new HashSet<string>();
                host.SetSimulationSpeed(4);
                while(Time.realtimeSinceStartupAsDouble-begin<duration)
                {
                    if(Time.realtimeSinceStartupAsDouble<nextFrame){yield return null;continue;}
                    double wall=Time.realtimeSinceStartupAsDouble-begin,game=world.Facilities.SimulatedSeconds;
                    foreach(var worker in world.Construction.Workforce.WorkerSnapshots)
                    {
                        if(!world.Residents.TryRead(worker.Id,out var actor))continue;
                        string needId=new[]{"need:hunger","need:thirst","need:sleep","need:excretion","need:hygiene","need:fun"}[((int)kind-1)/3];
                        world.Residents.TryReadNeed(worker.Id,needId,out double need);
                        if(worker.Id==ResidentBreakdownEpisodeTests.ScenarioActor)
                        {seen|=actor.BreakdownKind==kind;phases.Add(actor.Action??"");}
                        trace.WriteLine(FormattableString.Invariant($"{frame}\t{wall:R}\t{game:R}\t{worker.Id}\t{worker.Cell.X}\t{worker.Cell.Y}\t{worker.NextCell?.X}\t{worker.NextCell?.Y}\t{worker.TravelFraction:R}\t{actor.BreakdownKind}\t{actor.BreakdownPhase}\t{actor.BreakdownElapsed:R}\t{actor.Action}\t{actor.ActivityId}\t{actor.TargetId}\t{actor.UsingFacility}\t{worker.Bag.CountedTotal}\t{world.Liquids.TotalUnits}\t{((ILiquidPollutionQuery)world.Liquids).TotalPollutionMass:R}\t{need:R}"));
                    }
                    capture(Path.Combine(clip,$"{frame:D4}.bmp"));frame++;
                    nextFrame=begin+frame/30d;
                    yield return null;
                }
                double actualSeconds=Time.realtimeSinceStartupAsDouble-begin,actualFps=frame/actualSeconds;
                host.SetSimulationSpeed(0);
                capture(Path.Combine(clip,"end.png"));
                File.WriteAllText(Path.Combine(clip,"end.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world),true));
                report.WriteLine($"{(seen?"OBSERVED":"MISSING")} {kind}: frames={frame}; plannedWallSeconds={duration}; actualWallSeconds={actualSeconds:R}; capturedFps={actualFps:R}; gameSeconds={world.Facilities.SimulatedSeconds:R}; phases={string.Join(" / ",phases)}");
                Assert.That(actualFps,Is.GreaterThanOrEqualTo(20),"The actual motion footage must retain at least 20 captured fps.");
                Assert.That(seen,Is.True,"The real host must execute the selected variant: "+kind);
                Assert.That(frame,Is.GreaterThan(1));completed.Add(kind.ToString());
            }
            report.WriteLine("CAPTURED "+completed.Count+" authored variants. Read each trace to distinguish observed action phases from completed recovery.");
            Assert.That(completed.Count,Is.EqualTo(18));
        }
    }
}
