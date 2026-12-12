using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureSurfaceJunctions(Camera camera,Action<string> capture)
        {
            var save=JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText("Artifacts/QA/Runs/2026-12/FullGameplay/play-02/operating-end.json"));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,host.World,out var world,out var reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(1);
            double until=Time.realtimeSinceStartupAsDouble+15;
            while(world.Exploration.Read(new CellCoord(30,24))!=DungeonStory.World.Exploration.CellKnowledge.Visible && Time.realtimeSinceStartupAsDouble<until)yield return null;
            Assert.That(world.Exploration.Read(new CellCoord(30,24)),Is.EqualTo(DungeonStory.World.Exploration.CellKnowledge.Visible));
            host.SetSimulationSpeed(0);
            void View(float x,float y,float size)
            {camera.orthographicSize=size;camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x,y,-10));}
            View(29,25.4f,8.25f);yield return null;capture(EvidencePath("overview.png"));
            View(20,26.7f,1.5f);yield return null;capture(EvidencePath("roof.png"));
            var wall=host.GetComponentsInChildren<Tilemap>().Single(m=>m.name=="Open doors");
            var key=new Vector3Int(20,24*3,0);
            var art=UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset");
            float sourceHeight=art.OpenGate.bounds.max.y;
            float coveredHeight=wall.GetSprite(key).vertices.Max(v=>v.y);
            Assert.That(coveredHeight,Is.LessThan(sourceHeight));
            var left=new BoundaryCoord(19,27,BoundaryAxis.Horizontal);
            var right=new BoundaryCoord(20,27,BoundaryAxis.Horizontal);
            var leftOriginal=world.Grid.GetBoundary(left);var rightOriginal=world.Grid.GetBoundary(right);
            Assert.That(leftOriginal.Kind,Is.EqualTo(BoundaryKind.Roof));Assert.That(rightOriginal.Kind,Is.EqualTo(BoundaryKind.Roof));
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(left,new CellBoundary(BoundaryKind.Open))},out _,out var error),Is.True,error.ToString());
            yield return null;yield return null;
            Assert.That(wall.GetSprite(key).vertices.Max(v=>v.y),Is.EqualTo(sourceHeight));
            Assert.That(wall.GetSprite(key+new Vector3Int(0,0,1)).vertices.Max(v=>v.y),Is.EqualTo(coveredHeight));
            capture(EvidencePath("one-sided-roof.png"));
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(right,new CellBoundary(BoundaryKind.Open))},out _,out error),Is.True,error.ToString());
            yield return null;yield return null;
            Assert.That(wall.GetSprite(key).vertices.Max(v=>v.y),Is.EqualTo(sourceHeight));
            Assert.That(wall.GetSprite(key),Is.SameAs(art.OpenGate));
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(left,leftOriginal),new BoundaryEdit(right,rightOriginal)},out _,out error),Is.True,error.ToString());
            yield return null;yield return null;
            Assert.That(wall.GetSprite(key).vertices.Max(v=>v.y),Is.EqualTo(coveredHeight));
            capture(EvidencePath("roof-restored.png"));
            View(41,25.3f,1.8f);yield return null;capture(EvidencePath("resource.png"));
            var resource=host.GetComponentsInChildren<TilemapRenderer>().Single(r=>r.name=="Harvest sprites");
            var terrain=host.GetComponentsInChildren<TilemapRenderer>().Single(r=>r.name=="Natural rock");
            Assert.That(resource.sortingOrder,Is.GreaterThan(terrain.sortingOrder));
            Assert.That(world.Construction.Ground.NodeSnapshots.Any(n=>n.Cell==new CellCoord(41,25)&&n.DefinitionId=="stone"),Is.True);
            File.WriteAllText(EvidencePath("junctions.txt"),$"PASS actual Demo; door cap height {sourceHeight} -> {coveredHeight} sprite units; both/one/no cap and restoration; resource order {resource.sortingOrder} > terrain {terrain.sortingOrder}; real stone at (41,25). No resource, terrain or visibility state override.");
        }
    }
}
