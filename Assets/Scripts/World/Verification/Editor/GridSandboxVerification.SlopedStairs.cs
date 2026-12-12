using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureSlopedStairs()
        {
            var saved = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(
                "Artifacts/QA/Runs/2026-12/TravelFacing/after-02/torch-final.json"));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,host.World,out var world,out var reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);
            host.SetSimulationSpeed(0);
            yield return null;
            yield return null;
            var terrainTiles = new List<(UnityEngine.Tilemaps.Tilemap Map, Vector3Int Key, UnityEngine.Tilemaps.TileBase Tile, Matrix4x4 Pose)>();
            foreach (var map in host.GetComponentsInChildren<UnityEngine.Tilemaps.Tilemap>())
                if (map.name == "Ground" || map.name == "Natural rock" || map.name == "Cave walking surfaces" || map.name == "Earth cut faces")
                    for (int x=41;x<=44;x++) for (int y=20;y<=24;y++) for(int z=0;z<5;z++)
                    {
                        var key=new Vector3Int(x,y*3,z);
                        terrainTiles.Add((map,key,map.GetTile(key),map.GetTransformMatrix(key)));
                    }
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            CellCoord At(int i) => new CellCoord(41+i,24-i);
            for (int i=0;i<3;i++)
                Assert.That(world.TryAddTraversalLink(new TraversalLink("demo-slope-"+i,At(i),At(i+1),TraversalKind.Walk,142),out var failure),Is.True,failure.ToString());
            Assert.That(root.Q<Button>("slope-left"),Is.Not.Null);
            Assert.That(root.Q<Button>("slope-right"),Is.Not.Null);
            string actor = world.Construction.Workforce.WorkerSnapshots.OrderBy(w => Math.Abs(w.Cell.X-41)+Math.Abs(w.Cell.Y-24)).First().Id;
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out reason),Is.True,reason);
            void Move(CellCoord destination) => Assert.That(world.CharacterOrderCommands.TryIssue(actor,
                new OrderTarget("tactics",destination.X+":"+destination.Y,"move"),out reason),Is.True,reason);
            bool Arrived(CellCoord destination) => world.Construction.Workforce.TryReadWorker(actor,out var w) && w.Cell==destination &&
                (!w.NextCell.HasValue || w.NextCell.Value==destination);
            Move(At(0)); host.SetSimulationSpeed(1);
            double approach=Time.realtimeSinceStartupAsDouble;
            while(!Arrived(At(0)) && Time.realtimeSinceStartupAsDouble-approach<45) yield return null;
            Assert.That(Arrived(At(0)),Is.True,"Resident must walk to the existing cave entrance.");
            host.WorldCamera.orthographicSize=3.6f;
            host.WorldCamera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(42.8f,23.5f,-10));
            var target=new RenderTexture(1280,720,24);target.Create();
            var pixels=new Texture2D(1280,720,TextureFormat.RGB24,false);
            var folder=EvidencePath("slope-frames");Directory.CreateDirectory(folder);
            var trace=new List<string>{"frame\tseconds\tphase\tactor\tcell\tnext\tfraction\tlift\tx\ty"};
            var view=host.GetComponentInChildren<DungeonStory.World.Presentation.GridFacilityView>();
            int frame=0,phase=0,moving=0; double began=Time.realtimeSinceStartupAsDouble,next=began;
            var destination=At(3);Move(destination);
            try
            {
                while(Time.realtimeSinceStartupAsDouble-began<60 && phase<4)
                {
                    yield return null;
                    Assert.That(world.Construction.Workforce.TryReadWorker(actor,out var w),Is.True);
                    if(w.NextCell.HasValue && w.NextCell.Value!=w.Cell)
                    { moving++; Assert.That(w.TravelLift,Is.Zero,"Sloped stairs must not use a jump arc."); }
                    if(world.CharacterOrderQuery.TryRead(actor,out var order)) Assert.That(order.State,Is.Not.EqualTo(DirectedOrderState.Failed),order.Reason);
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
                        var workers=world.Construction.Workforce.WorkerSnapshots;int index=0;while(workers[index].Id!=actor)index++;
                        var shown=view.GetDisplayedWorkerPosition(w,index);
                        trace.Add($"{frame++}\t{Time.realtimeSinceStartupAsDouble-began:F3}\t{phase}\t{actor}\t{w.Cell}\t{w.NextCell}\t{w.TravelFraction:F4}\t{w.TravelLift:F4}\t{shown.x:F5}\t{shown.y:F5}");
                        next=began+frame*.05;
                    }
                    if(Arrived(destination))
                    {
                        phase++;
                        if(phase<4) { destination=phase%2==0?At(3):At(0);Move(destination); }
                    }
                }
                Assert.That(phase,Is.EqualTo(4),"Two complete descending/ascending trips.");
                Assert.That(moving,Is.GreaterThan(30));
                var final=GridWorldPersistence.Capture(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(final,world,out var restored,out reason),Is.True,reason);
                Assert.That(restored.Navigation.Links.Count(l=>l.IsSlope),Is.EqualTo(3));
                File.WriteAllText(EvidencePath("slope-save.json"),JsonUtility.ToJson(final,true));
                host.SetSimulationSpeed(0);
                Assert.That(terrainTiles.Any(t=>t.Tile && t.Map.GetTile(t.Key)!=t.Tile),Is.True,"Slope must trim supporting terrain imagery.");
                SaveDemoGame("slope-installed.png");
                var darknessRoot=host.GetComponentsInChildren<Transform>().First(t=>t.name=="Local exploration memory").gameObject;
                darknessRoot.SetActive(false);
                SaveDemoGame("diagnostic-without-darkness-overlay.png");
                darknessRoot.SetActive(true);
                var backing=host.GetComponentsInChildren<UnityEngine.Tilemaps.Tilemap>().Single(m=>m.name=="Slope cut backing");
                Assert.That(backing.GetUsedTilesCount(),Is.GreaterThan(0),"Cutouts continue the cave wall behind the removed earth corner.");
                for(int i=0;i<3;i++) Assert.That(world.TryRemoveTraversalLink("demo-slope-"+i,out var failure),Is.True,failure.ToString());
                yield return null; yield return null;
                Assert.That(backing.GetUsedTilesCount(),Is.Zero,"Removed slopes leave no backing tiles.");
                foreach(var t in terrainTiles)
                {
                    Assert.That(t.Map.GetTile(t.Key),Is.EqualTo(t.Tile),"Removal restores original terrain tile at "+t.Key);
                    if(t.Tile)
                    {
                        var pose=t.Map.GetTransformMatrix(t.Key);
                        for(int element=0;element<16;element++) Assert.That(pose[element],Is.EqualTo(t.Pose[element]).Within(.00001f),t.Map.name+" "+t.Key);
                    }
                }
                SaveDemoGame("slope-removed.png");
                for(int i=0;i<3;i++) Assert.That(world.TryAddTraversalLink(new TraversalLink("demo-slope-"+i,At(i),At(i+1),TraversalKind.Walk,142),out var failure),Is.True,failure.ToString());
                yield return null; yield return null;
                Assert.That(terrainTiles.Any(t=>t.Tile && t.Map.GetTile(t.Key)!=t.Tile),Is.True,"Reinstallation reapplies cutouts.");
                File.WriteAllText(EvidencePath("slope-result.txt"),$"PASS actual Demo resident {actor}, 3 linked pieces, 2 round trips at 1x, zero jump lift, save restore; terrain cutouts removed/restored/reinstalled.\n");
            }
            finally
            {
                host.SetSimulationSpeed(0);File.WriteAllLines(EvidencePath("slope-trace.tsv"),trace);
                SaveDemoGame("slope-final.png");
                UnityEngine.Object.DestroyImmediate(pixels);target.Release();UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
