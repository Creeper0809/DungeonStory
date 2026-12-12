using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureCaveTorch()
        {
            bool descent = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAVE_DESCENT") == "1";
            bool grounding = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAVE_GROUNDING") == "1";
            string checkpoint = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_CAVE_TORCH_CHECKPOINT");
            bool deep = !string.IsNullOrWhiteSpace(checkpoint);
            if (descent) Assert.That(deep, Is.True, "Descent capture resumes the actual completed entrance checkpoint.");
            if (deep)
            {
                var savedStart = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(checkpoint));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(savedStart,host.World,out var resumed,out var restoreFailure),Is.True,restoreFailure);
                host.ReplaceWorld(resumed,host.Coordinates);
            }
            var world=host.World;
            var targets=new List<CellCoord>();
            for(int x=deep?42:41;x<=(descent?44:deep?54:41);x++) for(int y=24-(x-41);y<27-(x-41);y++) targets.Add(new CellCoord(x,y));
            var rock=targets.Where(c=>world.Grid.TryGetCell(c,out var data)&&data.Area==CellArea.Blocked).ToArray();
            foreach(var cell in rock)
                if (!world.Construction.Ground.PendingExcavationPlans.Contains(cell))
                    Assert.That(world.Construction.Ground.TryRequestExcavationPlan(cell),Is.True,cell.ToString());
            foreach(string id in world.Residents.EnrolledResidents)
            {
                Assert.That(world.Residents.TrySetWorkPriority(id,ResidentWorkKinds.Harvesting,1),Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id,ResidentWorkKinds.Construction,1),Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id,ResidentWorkKinds.Hauling,1),Is.True);
            }
            int Dug()=>rock.Count(c=>world.Grid.TryGetCell(c,out var d)&&d.IsExcavated);
            string torch=deep?"qa-built-inner-cave-torch":"qa-built-cave-torch";
            var supports = deep && !descent ? new[] { new CellCoord(44,21),new CellCoord(47,18),new CellCoord(50,15),new CellCoord(53,12) } : Array.Empty<CellCoord>();
            var supportStarted = Enumerable.Range(0,supports.Length).Select(i=>world.Facilities.Contains("qa-route-torch-"+i)||world.Construction.SiteSnapshots.Any(s=>s.Id=="qa-route-torch-"+i)).ToArray();
            var at=descent?new CellCoord(44,21):deep?new CellCoord(48,10):new CellCoord(41,24);
            string builder=null;
            world.Construction.ProjectCompleted+=completion=>{if(completion.TargetId==torch)builder=completion.Actor;};
            host.WorldCamera.orthographicSize=descent?4:deep?5:6;
            host.WorldCamera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(descent?new Vector3(43,23,-10):deep?new Vector3(49,14,-10):new Vector3(40,25,-10));
            var target=new RenderTexture(1280,720,24);target.Create();
            var pixels=new Texture2D(1280,720,TextureFormat.RGB24,false);
            var facingTrace=new List<string>{"frame\tactor\tx\ty\tfacing\tcell\tnext\tfraction\tstage"};
            var figures=host.GetComponentInChildren<DungeonStory.World.Presentation.GridFacilityView>();
            var trace=new List<string>{"frame\tseconds\tstage\tdug\tlight\tworkers"};
            var folder=EvidencePath("torch-frames");Directory.CreateDirectory(folder);
            int frame=0;bool ordered=false,sawDelivery=false,sawWork=false;
            float beforeLight=0;double began=Time.realtimeSinceStartupAsDouble,next=began,completed=-1;
            double groundedAt = -1;
            var falls = new List<string> { "seconds\tfrom\tto\titem\tunits" };
            void OnFall(CellCoord from, CellCoord to, string item, int units) =>
                falls.Add($"{Time.realtimeSinceStartupAsDouble-began:F3}\t{from}\t{to}\t{item}\t{units}");
            world.Construction.Ground.ItemSettled += OnFall;
            host.SetSimulationSpeed(descent?1:4);
            try
            {
                while(Time.realtimeSinceStartupAsDouble-began<(descent?180:deep?400:150))
                {
                    yield return null;
                    for(int i=0;i<supports.Length;i++)
                    {
                        var cell=supports[i];
                        if(supportStarted[i] || !world.Grid.TryGetCell(cell,out var terrain) || terrain.Area==CellArea.Blocked ||
                            !world.Grid.TryGetCell(new CellCoord(cell.X,cell.Y+1),out var head) || head.Area==CellArea.Blocked ||
                            !world.Grid.TryGetCell(new CellCoord(cell.X,cell.Y+2),out var top) || top.Area==CellArea.Blocked)continue;
                        if(world.Construction.TryStart("qa-route-torch-"+i,"cave-torch",cell,0,out _))supportStarted[i]=true;
                    }
                    if (grounding && Dug() == rock.Length)
                    {
                        if (groundedAt < 0) groundedAt = Time.realtimeSinceStartupAsDouble;
                        if (Time.realtimeSinceStartupAsDouble - groundedAt > 5) break;
                    }
                    if(!grounding&&!ordered&&Dug()==rock.Length&&(!deep||descent||world.Facilities.Contains("qa-route-torch-3")))
                    {
                        world.Environment.Query.TryGetValue("light",at,out beforeLight);
                        SaveDemoGame("torch-before.png");
                        Assert.That(world.Construction.TryStart(torch,"cave-torch",at,0,out var reason),Is.True,reason);
                        ordered=true;host.SetSimulationSpeed(1);
                        host.WorldCamera.orthographicSize=descent?4:deep?4:6;
                        host.WorldCamera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(descent?new Vector3(43,23,-10):deep?new Vector3(48,12,-10):new Vector3(40,25,-10));
                    }
                    foreach(var site in world.Construction.SiteSnapshots)
                        if(site.Id==torch){sawDelivery|=site.Delivered.Count("wood")>0;sawWork|=site.WorkDone>0;}
                    if(world.Facilities.Contains(torch)&&completed<0)completed=Time.realtimeSinceStartupAsDouble;
                    if(Time.realtimeSinceStartupAsDouble>=next)
                    {
                        var previous=RenderTexture.active;
                        try
                        {
                            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(host.WorldCamera,
                                new UnityEngine.Rendering.RenderPipeline.StandardRequest{destination=target});
                            RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,1280,720),0,0);pixels.Apply();
                            File.WriteAllBytes(Path.Combine(folder,$"{frame:D5}.png"),pixels.EncodeToPNG());
                        }
                        finally{RenderTexture.active=previous;}
                        world.Environment.Query.TryGetValue("light",at,out float light);
                        trace.Add($"{frame++}\t{Time.realtimeSinceStartupAsDouble-began:F3}\t{(completed>=0?"lit":ordered?"building":"digging")}\t{Dug()}\t{light:F3}\t"+
                            string.Join(";",world.Construction.Workforce.WorkerSnapshots.Select(w=>$"{w.Id}:{w.Cell}:{w.Stage}")));
                        foreach(var worker in world.Construction.Workforce.WorkerSnapshots)
                            if(figures && figures.TryReadRenderedFacing(worker.Id,out var facing))
                            {
                                var shown=figures.GetDisplayedWorkerPosition(worker,0);
                                facingTrace.Add($"{frame-1}\t{worker.Id}\t{shown.x:F5}\t{shown.y:F5}\t{facing:F3}\t{worker.Cell}\t{worker.NextCell}\t{worker.TravelFraction:F4}\t{worker.Stage}");
                            }
                        next=descent ? began+frame*.05 : Time.realtimeSinceStartupAsDouble+(!deep||ordered?.05:1);
                        if(frame%20==0) File.WriteAllLines(EvidencePath("torch-trace.tsv"),trace);
                    }
                    if(completed>=0&&Time.realtimeSinceStartupAsDouble-completed>5)break;
                }
                Assert.That(Dug(),Is.EqualTo(rock.Length),"Ordinary excavation must open the approach.");
                if (grounding)
                {
                    Assert.That(falls.Count, Is.GreaterThan(1), "Capture must contain committed item falls.");
                    foreach (var pile in world.Construction.Ground.PileSnapshots)
                        Assert.That(world.Grid.FindDropLanding(pile.Cell), Is.EqualTo(pile.Cell), "Unsupported pile: " + pile.Cell);
                    foreach (var node in world.Construction.Ground.NodeSnapshots)
                        if (!node.ExcavatesTerrain)
                            Assert.That(world.Grid.FindDropLanding(node.Cell), Is.EqualTo(node.Cell), "Unsupported node: " + node.Cell);
                    var checkpointAfterFall = GridWorldPersistence.Capture(world);
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpointAfterFall, world, out var afterFall, out var fallFailure), Is.True, fallFailure);
                    var originalPiles = world.Construction.Ground.PileSnapshots;
                    var restoredPiles = afterFall.Construction.Ground.PileSnapshots;
                    Assert.That(restoredPiles.Count, Is.EqualTo(originalPiles.Count));
                    foreach (var pile in originalPiles)
                        Assert.That(restoredPiles.Any(p => p.Cell.Equals(pile.Cell) && p.Item == pile.Item &&
                            p.Inventory.Count(p.Item) == pile.Inventory.Count(pile.Item)), Is.True);
                    File.WriteAllText(EvidencePath("grounding-result.txt"), $"PASS {Dug()} excavated cells, {falls.Count-1} committed falls, all loose piles/harvest nodes supported, landed quantities and positions restored.\n");
                    yield break;
                }
                Assert.That(world.Facilities.Contains(torch),Is.True,"Resident must finish the torch through ordinary construction.");
                Assert.That(sawDelivery&&sawWork,Is.True,"Capture must include actual delivered wood and construction work.");
                Assert.That(builder,Is.Not.Null.And.Not.Empty);
                Assert.That(world.Environment.Query.TryGetValue("light",at,out float after),Is.True);
                Assert.That(after,Is.GreaterThan(beforeLight));
                Assert.That(world.Residents.GetRecentActivity(builder).Any(e=>e.Description.Contains("시설 건설 완료")),Is.True);
                SaveDemoGame("torch-installed.png");
                var saved=GridWorldPersistence.Capture(world);
                File.WriteAllText(EvidencePath("torch-save.json"),JsonUtility.ToJson(saved,true));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out var failure),Is.True,failure);
                Assert.That(restored.Facilities.Contains(torch),Is.True);
                foreach (var pile in world.Construction.Ground.PileSnapshots)
                    Assert.That(world.Grid.FindDropLanding(pile.Cell), Is.EqualTo(pile.Cell), "Unsupported loose pile: " + pile.Cell);
                foreach (var node in world.Construction.Ground.NodeSnapshots)
                    if (!node.ExcavatesTerrain)
                        Assert.That(world.Grid.FindDropLanding(node.Cell), Is.EqualTo(node.Cell), "Unsupported harvest node: " + node.Cell);
                File.WriteAllText(EvidencePath("torch-result.txt"),$"PASS ordinary demo excavation {Dug()}, wood delivery/work, builder={builder}, light {beforeLight}->{after}, build journal and restore. Terrain/actor positions were not replaced.\n");
            }
            finally
            {
                world.Construction.Ground.ItemSettled -= OnFall;
                File.WriteAllLines(EvidencePath("ground-falls.tsv"), falls);
                host.SetSimulationSpeed(0);File.WriteAllLines(EvidencePath("torch-trace.tsv"),trace);File.WriteAllLines(EvidencePath("facing-trace.tsv"),facingTrace);
                File.WriteAllText(EvidencePath("torch-final.json"),JsonUtility.ToJson(GridWorldPersistence.Capture(world),true));
                SaveDemoGame("torch-final.png");
                UnityEngine.Object.DestroyImmediate(pixels);target.Release();UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}

