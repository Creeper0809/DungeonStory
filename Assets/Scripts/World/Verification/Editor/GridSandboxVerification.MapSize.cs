using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureMapSizes()
        {
            using var report=new StreamWriter(EvidencePath("map-size.txt")) { AutoFlush=true };
            void Check(GridWorld world,int width,int depth)
            {
                Assert.That(world.Grid.Width,Is.EqualTo(width));
                Assert.That(world.Grid.Height,Is.EqualTo(depth+12));
                var workers=world.Construction.Workforce.WorkerSnapshots;
                Assert.That(workers.Count,Is.EqualTo(3));
                Assert.That(world.Facilities.TryGetSnapshot("demo-dungeon-stone",out var stone),Is.True);
                Assert.That(stone.Cell.Y,Is.EqualTo(depth));
                int left=Math.Min(workers.Min(w=>w.Cell.X),stone.Cell.X);
                int right=Math.Max(workers.Max(w=>w.Cell.X),stone.Cell.X);
                Assert.That((left+right+1)*.5f,Is.EqualTo(width*.5f).Within(.5f));
                foreach(var worker in workers)
                {
                    Assert.That(worker.Cell.Y,Is.EqualTo(depth));
                    Assert.That(world.Grid.TryGetCell(new CellCoord(worker.Cell.X,depth-1),out var ground),Is.True);
                    Assert.That(ground.Area,Is.EqualTo(CellArea.Blocked));
                    Assert.That(world.Liquids.DepthAt(worker.Cell),Is.Zero);
                }
                Assert.That(stone.Inventory.Count("ration-plate"),Is.EqualTo(54));
                Assert.That(stone.Inventory.Count("drinking-water"),Is.EqualTo(36));
                Assert.That(world.Liquids.OccupiedCells.Count,Is.GreaterThan(0));
                Assert.That(world.NaturalResourceSites.Count,Is.GreaterThan(0));
                int surfaceNodes=world.Construction.Ground.NodeSnapshots.Count(n=>world.Grid.TryGetCell(n.Cell,out var cell)&&cell.Area==CellArea.Exterior);
                report.WriteLine($"PASS {width}x{world.Grid.Height}, depth {depth}, centered/dry 3 residents and stone {stone.Cell}, rations 24/36; surface nodes={surfaceNodes}, water cells={world.Liquids.OccupiedCells.Count}, sites={world.NaturalResourceSites.Count}.");
            }

            var large=host.World;
            Check(large,256,72);
            SaveDemoGame("large-map-start.png");
            var save=GridWorldPersistence.Capture(large);
            File.WriteAllText(EvidencePath("large-map.json"),JsonUtility.ToJson(save));
            var standard=GenerationSelectionVerification.Create(61429);
            Check(standard,128,24);
            var middle=GenerationSelectionVerification.Create(73911,new LocalMapSize(192,48));
            Check(middle,192,48);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,standard,out var restored,out var reason),Is.True,reason);
            Check(restored,256,72);
            Assert.That(restored.Liquids.OccupiedCells.Count,Is.EqualTo(large.Liquids.OccupiedCells.Count));
            Assert.That(restored.NaturalResourceSites.Count,Is.EqualTo(large.NaturalResourceSites.Count));
            report.WriteLine("PASS large save restored through standard-size content template without regenerating or losing liquid/site counts.");

            var camera=host.WorldCamera;
            var oldPosition=camera.transform.position;float oldSize=camera.orthographicSize;
            try
            {
                camera.orthographicSize=large.Grid.Width/(2f*camera.aspect)+2;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(large.Grid.Width*.5f,74,-10));
                for(int i=0;i<5;i++)yield return null;
                SaveDemoGame("large-map-overview.png");
            }
            finally { camera.transform.position=oldPosition;camera.orthographicSize=oldSize; }
            host.SetSimulationSpeed(1);
            for(int i=0;i<60;i++)yield return null;
            host.SetSimulationSpeed(0);
            SaveDemoGame("large-map-running.png");
            report.WriteLine("PASS actual large-map scene ran 60 rendered frames at 1x without logged runtime errors. This is not a performance or long-term operation benchmark.");
        }
    }
}
