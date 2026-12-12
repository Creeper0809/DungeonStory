using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureFloorVisibility(Camera camera,Action<string> capture)
        {
            var save=JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText("Artifacts/QA/Runs/2026-12/FullGameplay/play-02/operating-end.json"));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,host.World,out var world,out var reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            world.Facilities.TryGetSnapshot("demo-supplies",out var supplies);
            int floor=supplies.Cell.Y;
            camera.orthographicSize=8.25f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(29,floor+1.4f,-10));
            host.SetSimulationSpeed(1);
            double readyBy=Time.realtimeSinceStartupAsDouble+15;
            while(world.Exploration.Read(new CellCoord(30,floor))!=DungeonStory.World.Exploration.CellKnowledge.Visible && Time.realtimeSinceStartupAsDouble<readyBy)yield return null;
            Assert.That(world.Exploration.Read(new CellCoord(30,floor)),Is.EqualTo(DungeonStory.World.Exploration.CellKnowledge.Visible));
            for(int i=0;i<5;i++)yield return null;
            capture(EvidencePath("floor-start.png"));
            string folder=EvidencePath("floor-frames");Directory.CreateDirectory(folder);
            using var log=new StreamWriter(EvidencePath("floor-visibility.txt")){AutoFlush=true};
            using var trace=new StreamWriter(EvidencePath("floor-actors.tsv"));
            trace.WriteLine("frame\tgameSeconds\tactor\tx\ty\tstage");
            host.SetSimulationSpeed(1);double began=Time.realtimeSinceStartupAsDouble;
            for(int frame=0;frame<240;frame++)
            {
                while(Time.realtimeSinceStartupAsDouble<began+frame*.05)yield return null;
                capture(Path.Combine(folder,$"{frame:D4}.bmp"));
                if(frame%10==0)foreach(var w in world.Construction.Workforce.WorkerSnapshots)
                    trace.WriteLine($"{frame}\t{world.Facilities.SimulatedSeconds:R}\t{w.Id}\t{w.Cell.X}\t{w.Cell.Y}\t{w.Stage}");
                yield return null;
            }
            host.SetSimulationSpeed(0);yield return null;
            capture(EvidencePath("floor-final.png"));
            var texture=(Texture2D)Shader.GetGlobalTexture("_DungeonLocalKnowledge");
            float Depth(int x,int y)
            {
                var read=AsyncGPUReadback.Request(texture,0,TextureFormat.RGBAFloat);
                read.WaitForCompletion();Assert.That(read.hasError,Is.False);
                return read.GetData<Color>()[y*texture.width+x].g;
            }
            float faceDepth=Depth(30,floor);
            Assert.That(faceDepth,Is.GreaterThan(0));
            log.WriteLine($"floor={floor} depth={faceDepth:R} cell={host.Coordinates.CellWidth},{host.Coordinates.CellHeight} viewport={camera.rect}");
            var screen=new Texture2D(2,2,TextureFormat.RGB24,false);
            Assert.That(screen.LoadImage(File.ReadAllBytes(EvidencePath("floor-final.png"))),Is.True);
            Color32 At(float x,float y)
            {
                var p=camera.WorldToViewportPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x,y,0)));
                // The live HUD reserves space below the camera. Viewport coordinates are local
                // to that rectangle, whereas the captured PNG contains the entire output.
                var rect=camera.rect;p.x=rect.x+p.x*rect.width;p.y=rect.y+p.y*rect.height;
                Color32 value=screen.GetPixel(Mathf.FloorToInt(p.x*screen.width),Mathf.FloorToInt(p.y*screen.height));
                log.WriteLine($"sample {x},{y} pixel={p.x*screen.width},{p.y*screen.height} color={value}");
                return value;
            }
            int black=0,face=0;
            for(int x=21;x<=32;x++)
            {
                var deep=At(x+.5f,floor-2);
                if(deep.r==0 && deep.g==0 && deep.b==0)black++;
                var edge=At(x+.5f,floor-faceDepth*.65f);
                if(edge.r+edge.g+edge.b>20)face++;
            }
            Assert.That(black,Is.EqualTo(12),"Unlit underground remains fully black.");
            Assert.That(face,Is.GreaterThanOrEqualTo(9),"Authored floor face is rendered below the logical boundary.");
            UnityEngine.Object.DestroyImmediate(screen);
            // A suspended floor's ownership appears/disappears with the actual boundary, without a new visibility rule.
            var edgeAt=new BoundaryCoord(30,floor+1,BoundaryAxis.Horizontal);
            var original=world.Grid.GetBoundary(edgeAt);
            Assert.That(original.Kind,Is.EqualTo(BoundaryKind.Open));
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(edgeAt,new CellBoundary(BoundaryKind.Floor))},out _,out var error),Is.True,error.ToString());
            yield return null;yield return null;capture(EvidencePath("boundary-added.png"));
            Assert.That(Depth(30,floor+1),Is.GreaterThan(.1f));
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(edgeAt,original)},out _,out error),Is.True,error.ToString());
            yield return null;yield return null;capture(EvidencePath("boundary-restored.png"));
            Assert.That(Depth(30,floor+1),Is.EqualTo(0));
            log.WriteLine($"PASS actual Demo 1x/240 frames/20fps; underground black {black}/12; floor face visible {face}/12; depth={faceDepth:R} cells; floor placement/removal updates ownership. No exploration-state override.");
        }
    }
}
