using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static readonly string[] waterCarriers = { "하린", "다온", "미르" };
        private static GridWorld ManualWaterWorld()
        {
            const int width = 24, height = 8;
            var cells = new CellData[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                bool ground = y == 0 && x != 17 && x != 18;
                var area = ground ? CellArea.Blocked : x >= 2 && x <= 12 && y >= 1 && y < 4 ? CellArea.Interior : CellArea.Exterior;
                cells[y * width + x] = new CellData(TerrainKind.Ground, area, isNaturalTerrain: ground);
            }
            var setup = new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                new[] { new LiquidCellVolume(new CellCoord(17, 0), "water", 100), new LiquidCellVolume(new CellCoord(18, 0), "water", 100) },
                Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>());
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(WaterCycleAuthoring.CatalogPath);
            var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior), null,
                Array.Empty<BuilderProfileSO>(), cells, setup);
            var edges = new List<BoundaryEdit>();
            for (int x = 2; x <= 12; x++) edges.Add(new BoundaryEdit(new BoundaryCoord(x, 4, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            for (int y = 1; y < 4; y++)
            {
                edges.Add(new BoundaryEdit(new BoundaryCoord(2, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                edges.Add(new BoundaryEdit(new BoundaryCoord(13, y, BoundaryAxis.Vertical), new CellBoundary(y == 1 ? BoundaryKind.OpenDoor : BoundaryKind.Wall)));
            }
            Assert.That(world.TryChangeBoundaries(edges, out _, out var failure), Is.True, failure.ToString());
            Place("water-store", "demo-start-storage", 4);
            Place("water-commons", "demo-commons-table", 7);
            Assert.That(world.Facilities.TryDepositItem("water-commons", "ration-plate", 12), Is.True);
            Assert.That(world.Facilities.TryDepositItem("water-commons", "drinking-water", 12), Is.True);
            Assert.That(world.Facilities.TryRequestStock("water-store", "raw-water", 6), Is.True);
            foreach (var id in waterCarriers)
            {
                Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(9, 1), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
                Assert.That(world.Residents.TrySetSchedule(id, 0, 24, ResidentScheduleSlot.Work), Is.True);
                foreach (string kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(id, kind, kind == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            }
            return world;
            void Place(string id, string definition, int x) =>
                Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 1), 0, out var reason), Is.True, reason);
        }
        private static int StoredRaw(GridWorld world)
        { Assert.That(world.Facilities.TryGetSnapshot("water-store", out var store), Is.True); return store.Inventory.Count("raw-water"); }
        private static long TotalRaw(GridWorld world) => world.Liquids.TotalUnits + world.Facilities.Snapshots.Sum(f => (long)f.Inventory.Count("raw-water")) +
            world.Construction.Workforce.WorkerSnapshots.Sum(w => (long)w.Bag.Count("raw-water"));
        private static string ManualWaterState(GridWorld world) => string.Join(";", world.Construction.Workforce.WorkerSnapshots.Select(w =>
            $"{w.Id}:{w.Stage}:{w.Cell}:source={w.SourceId}:units={w.Units}:bag={w.Bag.Count("raw-water")}"));
        private static void VerifyManualWaterContracts()
        {
            WaterCycleAuthoring.EnsureAssets();
            Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
            var results = new List<string>();
            try
            {
                var fixture = new NaturalWaterCollectionTests();
                foreach (var method in typeof(NaturalWaterCollectionTests).GetMethods().Where(m => m.GetCustomAttribute<TestAttribute>() != null))
                { method.Invoke(fixture, null); results.Add("PASS " + method.Name); }
                var world = ManualWaterWorld(); var air = new EnvironmentStepInputs(20, 70);
                Until(() => world.Construction.Workforce.WorkerSnapshots.Count(w => w.Stage == ConstructionWorkerStage.ToRestockSupply) == 2);
                Assert.That(world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Units), Is.EqualTo(6));
                Assert.That(world.Liquids.TotalUnits, Is.EqualTo(200)); Restore("before-pickup");
                var selected = world.Construction.Workforce.WorkerSnapshots.First(w => w.Stage == ConstructionWorkerStage.ToRestockSupply).Id;
                Assert.That(world.Construction.Workforce.SetPaused(selected, true), Is.True);
                Assert.That(world.Liquids.TotalUnits, Is.EqualTo(200));
                Assert.That(world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Units), Is.LessThan(6));
                Assert.That(world.Construction.Workforce.SetPaused(selected, false), Is.True);
                Until(() => world.Construction.Workforce.WorkerSnapshots.Any(w => w.Bag.Count("raw-water") > 0));
                Restore("carrying");
                int bagged = world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("raw-water"));
                Assert.That(world.Facilities.TryRequestStock("water-store", "raw-water", 0), Is.True);
                Assert.That(world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("raw-water")), Is.EqualTo(bagged));
                Assert.That(TotalRaw(world), Is.EqualTo(200)); Restore("cancelled-target");
                Assert.That(world.Facilities.TryRequestStock("water-store", "raw-water", 6), Is.True);
                Until(() => StoredRaw(world) == 6 && world.Construction.Workforce.WorkerSnapshots.All(w => w.Bag.Count("raw-water") == 0));
                Restore("completed");
                for (int i = 0; i < 30; i++) world.Tick(.1, air);
                Assert.That(StoredRaw(world), Is.EqualTo(6)); Assert.That(TotalRaw(world), Is.EqualTo(200));
                Assert.That(world.Liquids.TotalUnits, Is.EqualTo(194));
                results.Add("PASS autonomous shared hauling: target6, capacity4, two claims total6; cancellation before/after pickup; four full-world restores; 200 units conserved, final lake194+store6.");
                void Until(Func<bool> done)
                {
                    for (int i = 0; i < 600 && !done(); i++) { world.Tick(.05, air); Assert.That(TotalRaw(world), Is.EqualTo(200)); }
                    Assert.That(done(), Is.True, ManualWaterState(world));
                }
                void Restore(string name)
                {
                    var save = GridWorldPersistence.CaptureForSceneReload(world);
                    File.WriteAllText(EvidencePath("manual-water-" + name + ".json"), JsonUtility.ToJson(save, true));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var reason), Is.True, reason);
                    world = loaded; Assert.That(TotalRaw(world), Is.EqualTo(200));
                }
            }
            catch (Exception error) { results.Add("FAIL " + error); throw; }
            finally { File.WriteAllLines(EvidencePath("manual-water-contracts.txt"), results); }
        }
        private static IEnumerator CaptureManualWater()
        {
            var world = ManualWaterWorld();
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var camera = host.WorldCamera; var previous = camera.targetTexture;
            var target = new RenderTexture(960, 360, 24) { filterMode = FilterMode.Point }; target.Create();
            var pixels = new Texture2D(960, 360, TextureFormat.RGB24, false);
            var frames = new List<byte[]>(); var stamps = new List<double>(); var rows = new List<string>();
            string folder = EvidencePath("manual-water-frames"); Directory.CreateDirectory(folder);
            camera.targetTexture = target; camera.aspect = 960f / 360;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(11, 3, -10)); camera.orthographicSize = 4.3f;
            double elapsed = 0, completedAt = -1; bool restored = false, sawTwo = false, sawCargo = false;
            var air = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 10; i++) yield return null;
            double last = Time.realtimeSinceStartupAsDouble;
            try
            {
                while (elapsed < 40)
                {
                    double now = Time.realtimeSinceStartupAsDouble, delta = now - last; last = now;
                    world.Tick(delta, air); elapsed += delta;
                    var workers = world.Construction.Workforce.WorkerSnapshots;
                    sawTwo |= workers.Count(w => w.Stage == ConstructionWorkerStage.ToRestockSupply) == 2;
                    sawCargo |= workers.Any(w => w.Bag.Count("raw-water") > 0);
                    Assert.That(TotalRaw(world), Is.EqualTo(200)); Assert.That(StoredRaw(world), Is.LessThanOrEqualTo(6));
                    foreach (var worker in workers) Assert.That(worker.Bag.Overweight, Is.False);
                    if (!restored && sawCargo)
                    {
                        var save = GridWorldPersistence.CaptureForSceneReload(world);
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var reason), Is.True, reason);
                        world = loaded; host.ReplaceWorld(world, host.Coordinates); restored = true;
                    }
                    if (StoredRaw(world) == 6 && completedAt < 0) completedAt = elapsed;
                    rows.Add(string.Join("\t", frames.Count, elapsed.ToString("R", CultureInfo.InvariantCulture), world.Liquids.TotalUnits,
                        StoredRaw(world), ManualWaterState(world)));
                    yield return null;
                    camera.Render(); var old = RenderTexture.active; RenderTexture.active = target;
                    try { pixels.ReadPixels(new Rect(0, 0, 960, 360), 0, 0, false); } finally { RenderTexture.active = old; }
                    frames.Add(pixels.GetRawTextureData<byte>().ToArray()); stamps.Add(Time.realtimeSinceStartupAsDouble);
                    if (completedAt >= 0 && elapsed - completedAt >= 4) break;
                    double next = Time.realtimeSinceStartupAsDouble + .04;
                    while (Time.realtimeSinceStartupAsDouble < next) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                }
                Assert.That(sawTwo && sawCargo && restored && StoredRaw(world) == 6, Is.True, ManualWaterState(world));
                File.WriteAllText(EvidencePath("manual-water-play.txt"), "PASS real residents, finite shore, no collector, shared target/claims, mass limit, cargo and full-world restore. Lake194 + store6 = initial200. Actual elapsed game time at 1x.\n" +
                    string.Join("\n", waterCarriers.SelectMany(id => world.Residents.GetRecentActivity(id).Select(a => id + ": " + a.Description))));
                SaveDemoGame("manual-water-complete.png");
            }
            finally
            {
                camera.targetTexture = previous; host.SetSimulationSpeed(0);
                for (int i = 0; i < frames.Count; i++) { pixels.LoadRawTextureData(frames[i]); File.WriteAllBytes(Path.Combine(folder, i.ToString("D4") + ".png"), pixels.EncodeToPNG()); }
                File.WriteAllLines(Path.Combine(folder, "timestamps.txt"), stamps.Select(t => t.ToString("R", CultureInfo.InvariantCulture)));
                File.WriteAllLines(EvidencePath("manual-water-trace.tsv"), new[] { "frame\tseconds\tlake\tstored\tworkers" }.Concat(rows));
                UnityEngine.Object.DestroyImmediate(pixels); target.Release(); UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
