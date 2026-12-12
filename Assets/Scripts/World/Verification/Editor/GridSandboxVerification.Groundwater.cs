using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureGenerationFrequency(Camera camera,Action<string> capture)
        {
            var lines=new List<string>();
            foreach(int seed in new[]{61429,73911})
            {
                var world=GenerationSelectionVerification.Create(seed);
                host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(1);
                for(int i=0;i<40;i++)yield return null;
                host.SetSimulationSpeed(0);
                var root=host.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement;
                root.style.display=UnityEngine.UIElements.DisplayStyle.None;
                for(int i=0;i<12;i++)yield return null;
                camera.orthographicSize=38;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(64,24,-10));
                for(int i=0;i<8;i++)yield return null;
                capture(EvidencePath("seed-"+seed+".png"));
                var cells=new HashSet<CellCoord>(world.Liquids.OccupiedCells);
                var queue=new Queue<CellCoord>();var surface=new List<int>();var underground=new List<int>();
                while(cells.Count>0)
                {
                    var first=cells.First();cells.Remove(first);queue.Enqueue(first);int min=first.X,max=first.X;
                    while(queue.Count>0)
                    {
                        var c=queue.Dequeue();min=Math.Min(min,c.X);max=Math.Max(max,c.X);
                        foreach(var n in new[]{new CellCoord(c.X-1,c.Y),new CellCoord(c.X+1,c.Y),new CellCoord(c.X,c.Y-1),new CellCoord(c.X,c.Y+1)})
                            if(cells.Remove(n))queue.Enqueue(n);
                    }
                    world.Grid.TryGetCell(first,out var data);
                    (data.Area==CellArea.Exterior?surface:underground).Add(max-min+1);
                }
                var saved=GridWorldPersistence.Capture(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out var error),Is.True,error);
                Assert.That(restored.Liquids.TotalUnits,Is.EqualTo(world.Liquids.TotalUnits));
                CollectionAssert.AreEqual(world.NaturalResourceSites.Select(s=>s.Id+":"+s.Cell),restored.NaturalResourceSites.Select(s=>s.Id+":"+s.Cell));
                lines.Add($"PASS seed={seed}: surface lakes {surface.Count} widths [{string.Join(",",surface)}]; underground lakes {underground.Count} widths [{string.Join(",",underground)}]; water sources {world.NaturalResourceSites.Count(s=>s.PumpOnlyLiquid)}; ore {world.NaturalResourceSites.Count(s=>!s.PumpOnlyLiquid)}; water {world.Liquids.TotalUnits}; restore exact water/sites.");
                root.style.display=UnityEngine.UIElements.DisplayStyle.Flex;
            }
            File.WriteAllLines(EvidencePath("frequency-results.txt"),lines);
        }

        private static void VerifyGroundwaterContracts()
        {
            var lines = new List<string>();
            var failures = new List<Exception>();
            foreach (var type in new[] { typeof(DungeonStory.Tests.ResourceSitesContracts.FacilityNaturalResourceContractTests),
                typeof(DungeonStory.World.Contracts.Tests.TerrainGenerationContractTests) })
            foreach (var method in type.GetMethods().Where(m => m.GetCustomAttribute<TestAttribute>() != null || m.GetCustomAttributes<TestCaseAttribute>().Any()))
            foreach (var args in method.GetCustomAttributes<TestCaseAttribute>().Select(c => c.Arguments).DefaultIfEmpty(Array.Empty<object>()))
            {
                var test = Activator.CreateInstance(type);
                try { method.Invoke(test,args); lines.Add("PASS " + method.Name + " " + string.Join(",",args)); }
                catch (TargetInvocationException e) { lines.Add("FAIL " + method.Name + " " + e.InnerException); failures.Add(e.InnerException); }
                finally { foreach (var teardown in type.GetMethods().Where(m => m.GetCustomAttribute<TearDownAttribute>() != null)) teardown.Invoke(test,null); }
            }
            File.WriteAllLines(EvidencePath("contracts.txt"),lines);
            if (failures.Count > 0) throw new AggregateException(failures);
            lines.AddRange(GenerationSelectionVerification.Verify());
            File.WriteAllLines(EvidencePath("contracts.txt"),lines);
        }

        private static IEnumerator CaptureGroundwater(Camera camera,Action<string> capture)
        {
            var world=host.World;host.SetSimulationSpeed(0);
            var sources=world.NaturalResourceSites.Where(s=>s.PumpOnlyLiquid).ToArray();
            Assert.That(sources.Length,Is.GreaterThan(0));
            Assert.That(world.NaturalResourceSites.Any(s=>s.EmitsLiquid),Is.False);
            foreach(var s in sources) Assert.That(s.Cell.Y,Is.LessThan(21));
            void View(float x,float y,float size)
            {camera.orthographicSize=size;camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x,y,-10));}
            View(84,25,17);for(int i=0;i<8;i++)yield return null;capture(EvidencePath("generated-lakes.png"));
            var site=sources.First(s=>Enumerable.Range(-1,3).All(dx=>
                world.Grid.TryGetCell(new CellCoord(s.Cell.X+dx,s.Cell.Y+1),out var c)&&c.Area!=CellArea.Blocked&&
                world.Grid.TryGetCell(new CellCoord(s.Cell.X+dx,s.Cell.Y),out var f)&&f.Area==CellArea.Blocked));
            var at=new CellCoord(site.Cell.X,site.Cell.Y+1);
            var hudRoot=host.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement;
            hudRoot.style.display=UnityEngine.UIElements.DisplayStyle.None;
            Assert.That(world.Facilities.TryPlaceForSetup("groundwater-film-light","cave-torch",new CellCoord(at.X+1,at.Y),0,out var error),Is.True,error);
            View(at.X+.5f,at.Y+1,3.8f);
            host.SetSimulationSpeed(1);
            for(int i=0;i<40;i++)yield return null;
            host.SetSimulationSpeed(0);
            capture(EvidencePath("underground-source.png"));
            Assert.That(world.Facilities.TryPlaceForSetup("groundwater-film-pump","groundwater-pump",at,0,out error),Is.True,error);
            Assert.That(world.Facilities.TryPlaceForSetup("groundwater-film-power","generator",new CellCoord(at.X-1,at.Y),0,out error),Is.True,error);
            // Controlled equipment installation in the actual generated cave; generation and source location are unchanged.
            string frames=EvidencePath("pump-frames");Directory.CreateDirectory(frames);
            var trace=new List<string>{"frame\trealSeconds\ttank\tworldWater"};
            host.SetSimulationSpeed(1);
            double began=Time.realtimeSinceStartupAsDouble,next=began;
            for(int frame=0;frame<120;frame++)
            {
                while(Time.realtimeSinceStartupAsDouble<next)yield return null;
                world.Facilities.TryGetSnapshot("groundwater-film-pump",out var pump);
                trace.Add(FormattableString.Invariant($"{frame}\t{Time.realtimeSinceStartupAsDouble-began:F3}\t{pump.FluidUnits}\t{world.Liquids.TotalUnits}"));
                capture(Path.Combine(frames,frame.ToString("D4")+".png"));next+=.05;
                yield return null;
            }
            host.SetSimulationSpeed(0);
            world.Facilities.TryGetSnapshot("groundwater-film-pump",out var finalPump);
            Assert.That(finalPump.FluidUnits,Is.GreaterThan(0));
            capture(EvidencePath("groundwater-pump.png"));
            var saved=GridWorldPersistence.Capture(world);
            File.WriteAllText(EvidencePath("world.json"),JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out var reason),Is.True,reason);
            restored.Facilities.TryGetSnapshot("groundwater-film-pump",out var restoredPump);
            Assert.That(restoredPump.FluidUnits,Is.EqualTo(finalPump.FluidUnits));
            Assert.That(restored.NaturalResourceSites.Count(s=>s.PumpOnlyLiquid),Is.EqualTo(sources.Length));
            Assert.That(restored.Liquids.TotalUnits,Is.EqualTo(world.Liquids.TotalUnits));
            hudRoot.style.display=UnityEngine.UIElements.DisplayStyle.Flex;
            File.WriteAllLines(EvidencePath("pump.tsv"),trace);
            File.WriteAllText(EvidencePath("result.txt"),$"PASS actual seeded Demo, {sources.Length} underground sources, no automatic emitters; pump tank {finalPump.FluidUnits}; source/tank/world water checkpoint restore. Capture 120 frames at target20fps, 1x. Pump/generator/torch placed through QA setup; no claim of resident construction.");
        }
    }
}
