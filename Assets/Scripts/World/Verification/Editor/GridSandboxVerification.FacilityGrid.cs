using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureFacilityGrid() => CaptureFacilityComparison(true, false, false);
        private static IEnumerator CaptureRoofJunctions() => CaptureFacilityComparison(false, true, false);
        private static IEnumerator CaptureBoundaryRefactor() => CaptureFacilityComparison(true, true, true);

        private static IEnumerator CaptureFacilityComparison(bool verifyFacilities, bool verifyRoof, bool restorePrevious)
        {
            var world = host.World;
            using var report = new StreamWriter(EvidencePath("facility-grid.txt")) { AutoFlush = true };
            Assert.That(world.Facilities.TryGetSnapshot("demo-dungeon-stone", out var core), Is.True);
            int y = core.Cell.Y, left = core.Cell.X - 15;
            report.WriteLine("Controlled visual fixture in actual new Demo; facilities/walls installed through setup commands. Not a resident-built progression recording.");
            report.WriteLine($"New game core at {core.Cell}; native grid = 64px; character original canvas unchanged.");
            var edges = new List<BoundaryEdit>();
            for (int x = left; x < left + 13; x++)
            {
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, y + 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
            foreach (int x in new[] { left, left + 4, left + 8, left + 13 })
                for (int row = y; row < y + 3; row++)
                    edges.Add(new BoundaryEdit(new BoundaryCoord(x, row, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(edges, out _, out var edgeError), Is.True, edgeError.ToString());
            var types = new[] { "tailoring-workbench", "bed", "restaurant-kitchen" };
            for (int i = 0; i < types.Length; i++)
            {
                var cell = new CellCoord(left + i * 4, y);
                Assert.That(world.Facilities.TryPlaceForSetup("grid-proof-" + i, types[i], cell, 0, out var error), Is.True, types[i] + ": " + error);
                Assert.That(world.Facilities.TryGetSnapshot("grid-proof-" + i, out var facility), Is.True);
                Assert.That(facility.Definition.Shape.MaxX, Is.EqualTo(2));
                Assert.That(facility.Definition.Shape.MaxY, Is.EqualTo(1));
                report.WriteLine($"PASS {types[i]} at {cell}: {facility.Definition.Shape.MaxX+1}x{facility.Definition.Shape.MaxY+1} cells.");
            }
            var restored = world;
            if (verifyFacilities)
            {
                Assert.That(world.Facilities.TryPlaceForSetup("overlap-proof", "tailoring-workbench", new CellCoord(left+2, y), 0, out var overlap), Is.False);
                report.WriteLine("PASS horizontal overlap rejected: " + overlap);
                var upper = new CellCoord(left, y + 1);
                Assert.That(world.Facilities.TryPlaceForSetup("upper-proof", "tailoring-workbench", upper, 0, out var upperError), Is.False);
                report.WriteLine("PASS upper overlap rejected: " + upperError);
                Assert.That(world.Facilities.TryGetSnapshot("grid-proof-0", out var bench), Is.True);
                foreach (var origin in new[] { new CellCoord(left+2,y), upper })
                {
                    Assert.That(world.Grid.CanPlace(new PlacementRequest("grid-overlap", origin, bench.Definition.Shape), out var failure), Is.False);
                    Assert.That(failure, Is.EqualTo(GridFailure.Occupied));
                }
                report.WriteLine("PASS spatial occupancy rejects both overlaps independently of network ports.");
                var saved = GridWorldPersistence.Capture(world);
                File.WriteAllText(EvidencePath("grid-state.json"), JsonUtility.ToJson(saved));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out restored, out var restoreError), Is.True, restoreError);
                host.ReplaceWorld(restored, host.Coordinates);
                Assert.That(restored.Facilities.Snapshots.Count, Is.EqualTo(world.Facilities.Snapshots.Count));
                report.WriteLine("PASS current footprint save restore; no duplicate facilities.");
            }
            var camera = host.WorldCamera;
            camera.orthographicSize = 5.625f;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(left + 6.5f, y + 1.5f, -10));
            var target = new RenderTexture(1280, 720, 24); target.Create();
            var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            try
            {
                for (int i = 0; i < 50; i++) yield return null;
                void Capture(string name)
                {
                    RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                    var previous = RenderTexture.active; RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0, false);
                    RenderTexture.active = previous;
                    File.WriteAllBytes(EvidencePath(name + ".png"), pixels.EncodeToPNG());
                }
                Capture("facility-grid-room");
                if (verifyRoof)
                {
                    var roof = RoofJunctionVerification.Capture(host, left, y, camera, Capture, report.WriteLine);
                    try { while (roof.MoveNext()) yield return roof.Current; }
                    finally { (roof as System.IDisposable)?.Dispose(); }
                }
                report.WriteLine($"Capture: camera orthographic size {camera.orthographicSize}; 1280x720; native64 source art, no source resampling.");
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(core.Cell.X + 1, y + 1.5f, -10));
                for (int i = 0; i < 15; i++) yield return null;
                Capture("facility-grid-core");
                if (restorePrevious)
                {
                    var previous = BoundaryRefactorVerification.RestorePreviousWorld(host.World, EvidencePath("boundary-refactor.txt"));
                    host.ReplaceWorld(previous, host.Coordinates);
                    for (int frame = 0; frame < 20; frame++) yield return null;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(left + 6.5f, y + 1.5f, -10));
                    for (int frame = 0; frame < 10; frame++) yield return null;
                    Capture("previous-save-restored");
                    camera.orthographicSize = 7;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(core.Cell.X-24,y-3,-10));
                    for(int frame=0;frame<10;frame++)yield return null;
                    Capture("terrain-and-cave");
                    var movement = CaptureRestoredMovement(Capture);
                    try { while(movement.MoveNext()) yield return movement.Current; }
                    finally { (movement as System.IDisposable)?.Dispose(); }
                }
            }
            finally { Object.DestroyImmediate(pixels); target.Release(); Object.DestroyImmediate(target); }
        }

        private static IEnumerator CaptureRestoredMovement(System.Action<string> capture, string reportName = "boundary-refactor.txt")
        {
            var world = host.World;
            var worker = world.Construction.Workforce.WorkerSnapshots[0];
            CellCoord destination=default;bool found=false;
            foreach(var candidateWorker in world.Construction.Workforce.WorkerSnapshots)
            {
                Assert.That(world.Construction.Workforce.TryReadTraversalPolicy(candidateWorker.Id,out var policy),Is.True);
                for(int distance=4;distance<=10 && !found;distance++)
                foreach(int direction in new[]{1,-1})
                {
                    var candidate=new CellCoord(candidateWorker.Cell.X+direction*distance,candidateWorker.Cell.Y);
                    if(!world.Grid.Contains(candidate)||!world.Navigation.CanOccupy(candidate,policy))continue;
                    var route=world.Navigation.FindPath(candidateWorker.Cell,candidate,policy);
                    if(route.Status!=PathStatus.Success || route.Steps.Count<4)continue;
                    destination=candidate;worker=candidateWorker;found=true;break;
                }
                if(found)break;
            }
            Assert.That(found,Is.True,"Restored real Demo needs a traversable nearby route.");
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(worker.Id,true,out var reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(worker.Id,new OrderTarget("tactics",$"{destination.X}:{destination.Y}","move"),out reason),Is.True,reason);
            var camera=host.WorldCamera;
            camera.orthographicSize=4.5f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3((worker.Cell.X+destination.X+1)*.5f,worker.Cell.Y+1.5f,-10));
            Directory.CreateDirectory(EvidencePath("restored-move"));
            double initialSeconds=world.Facilities.SimulatedSeconds;
            host.SetSimulationSpeed(1);
            int arrivalFrames=0,frames=0;
            var captureTimes = new System.Collections.Generic.List<string> { "frame\trealtime\tgameSeconds" };
            double captureStart = Time.realtimeSinceStartupAsDouble;
            try
            {
                for(;frames<240;frames++)
                {
                    // This iterator is also driven by Editor.update, which does not interpret yield instructions.
                    while (Time.realtimeSinceStartupAsDouble < captureStart + (frames + 1) * .05) yield return null;
                    double sampledAt = Time.realtimeSinceStartupAsDouble;
                    capture("restored-move/frame-"+frames.ToString("D3"));
                    captureTimes.Add(System.FormattableString.Invariant($"{frames}\t{sampledAt:F6}\t{world.Facilities.SimulatedSeconds:F6}"));
                    if(world.Construction.Workforce.WorkerSnapshots.First(w=>w.Id==worker.Id).Cell==destination)arrivalFrames++;
                    if(arrivalFrames>=10)break;
                }
            }
            finally { host.SetSimulationSpeed(0); File.WriteAllLines(EvidencePath("restored-move/frames.tsv"), captureTimes); }
            Assert.That(arrivalFrames,Is.GreaterThanOrEqualTo(10),"Restored actor must really reach the ordered destination.");
            Assert.That(world.Facilities.SimulatedSeconds,Is.GreaterThan(initialSeconds));
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(worker.Id,false,out reason),Is.True,reason);
            var saved=GridWorldPersistence.Capture(world);
            File.WriteAllText(EvidencePath("after-movement.json"),JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var continued,out reason),Is.True,reason);
            host.ReplaceWorld(continued,host.Coordinates);
            File.AppendAllText(EvidencePath(reportName),$"PASS restored actor moves through real navigation and host ticks at1x, arrives without position writes; capture samples={frames+1}; subsequent save restore succeeds.\n");
        }
    }
}
