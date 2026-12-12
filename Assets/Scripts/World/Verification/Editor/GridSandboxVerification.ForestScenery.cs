using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureForestScenery(Camera camera,Action<string> capture)
        {
            host.SetSimulationSpeed(0);
            using var log=new StreamWriter(EvidencePath("forest-scenery.txt")){AutoFlush=true};
            var tests=new DungeonStory.World.Contracts.Tests.TerrainGenerationContractTests();
            tests.SurfaceLakes_AreOpenFiniteBasinsSeparateFromUndergroundWaterAndResources(7,0,80,1,1);
            tests.SurfaceLakes_AreOpenFiniteBasinsSeparateFromUndergroundWaterAndResources(814,3,80,1,1);
            tests.SurfaceLakes_AreOpenFiniteBasinsSeparateFromUndergroundWaterAndResources(-16,5,100,2,2);
            tests.SurfaceLakes_RejectInsufficientSeparateSpaceAndInvalidDepth();
            tests.NarrowSurfaceLake_KeepsShallowBanksAndFitsSmallValidTerrain();
            tests.MultipleLakesAndSites_KeepDistinctVolumesAndIndependentStableKeys();
            tests.ZeroResourceCounts_KeepTerrainWithoutAddingSitesOrWater();
            log.WriteLine("PASS surface lake generation: 3 profiles, refusal boundary, existing multiple and zero counts");
            var world=host.World;var grid=world.Grid;
            var water=world.Liquids.OccupiedCells.Where(c=>grid.TryGetCell(c,out var data)&&data.Area==CellArea.Exterior).ToArray();
            Assert.That(water.Length,Is.GreaterThan(4),"Actual Demo has surface water beyond its small spring");
            var springX=world.NaturalResourceSites.Where(s=>s.EmitsLiquid).Select(s=>s.Cell.X).ToArray();
            var lake=water.Where(c=>springX.All(x=>Math.Abs(x-c.X)>2)).ToArray();
            Assert.That(lake.Length,Is.GreaterThan(4),"Finite surface lake outside the infinite spring");
            foreach(var node in world.Construction.Ground.NodeSnapshots.Where(n=>!n.ExcavatesTerrain))
                Assert.That(world.Liquids.DepthAt(node.Cell),Is.LessThan(.08f),"Natural resource is on dry ground: "+node.Cell);
            var saved=GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out var reason),Is.True,reason);
            foreach(var cell in lake)Assert.That(restored.Liquids.DepthAt(cell),Is.EqualTo(world.Liquids.DepthAt(cell)).Within(.002f));
            log.WriteLine("PASS actual new Demo surface lake cells="+lake.Length+"; dry harvest nodes; stored finite water restored");
            var tree=UnityEditor.AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>("Assets/Settings/World/SandboxContent/Tree symbol.asset");
            Assert.That(tree.GroundTreeVariantCount,Is.GreaterThanOrEqualTo(7));
            Assert.That(tree.ReadGroundTreeVariant(tree.GroundTreeVariantCount-1).Trunk.rect.height,Is.GreaterThan(400));
            for(int i=0;i<12;i++)yield return null;
            var props=host.GetComponentsInChildren<Tilemap>().First(m=>m.name=="Meadow and shore props");
            int propCount=props.GetTilesBlock(props.cellBounds).Count(t=>t!=null);
            Assert.That(propCount,Is.GreaterThan(0));
            log.WriteLine("PASS native tall tree variants + actual scenery tiles="+propCount);
            var tallest=world.Construction.Ground.NodeSnapshots.Where(n=>!n.ExcavatesTerrain && n.Item=="wood")
                .OrderByDescending(n=>tree.ReadGroundTreeVariant((int)(unchecked((uint)n.Cell.X*73856093u^(uint)n.Cell.Y*19349663u)%(uint)tree.GroundTreeVariantCount)).Trunk.rect.height).First();
            var actualVariant=tree.ReadGroundTreeVariant((int)(unchecked((uint)tallest.Cell.X*73856093u^(uint)tallest.Cell.Y*19349663u)%(uint)tree.GroundTreeVariantCount));
            log.WriteLine("Actual harvestable tree="+tallest.Cell+" sprite="+actualVariant.Trunk.name+" units="+tallest.Units);
            float lx=(float)lake.Average(c=>c.X)+.5f,ly=lake.Max(c=>c.Y)+1;
            foreach(var view in new[]{(name:"forest-lake",x:lx,y:ly+2,size:7f),
                (name:"forest-tall",x:tallest.Cell.X+.5f,y:tallest.Cell.Y+3.5f,size:5.2f),
                (name:"world-overview",x:grid.Width*.5f,y:10f,size:grid.Width/(2f*camera.aspect)+.5f)})
            {
                camera.orthographicSize=view.size;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(view.x,view.y,-10));
                for(int i=0;i<8;i++)yield return null;
                capture(EvidencePath(view.name+".png"));
            }
            log.WriteLine("PASS actual new Demo captures; no tree/water injection; no resident activity produced by initial scenery");
        }
    }
}
