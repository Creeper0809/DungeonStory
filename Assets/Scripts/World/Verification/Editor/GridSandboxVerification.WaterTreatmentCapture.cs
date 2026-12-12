using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
        private static IEnumerator CaptureWaterTreatment()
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
            // Controlled small layout, real authored production/transport/AI. The pool has a finite 200 units.
            var roof = new List<BoundaryEdit>();
            for (int x = 2; x <= 12; x++) roof.Add(new BoundaryEdit(new BoundaryCoord(x, 4, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            for (int y = 1; y < 4; y++)
            {
                roof.Add(new BoundaryEdit(new BoundaryCoord(2, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                roof.Add(new BoundaryEdit(new BoundaryCoord(13, y, BoundaryAxis.Vertical), new CellBoundary(y == 1 ? BoundaryKind.OpenDoor : BoundaryKind.Wall)));
            }
            Assert.That(world.TryChangeBoundaries(roof, out _, out var boundaryError), Is.True, boundaryError.ToString());
            Place("water-store", "demo-start-storage", 4, 1);
            Place("water-commons", "demo-commons-table", 6, 1);
            Place("water-boil", "water-boiling-stove", 10, 1);
            Place("water-collect", "shore-water-collector", 16, 1);
            Assert.That(world.Facilities.TryDepositItem("water-store", "wood", 20), Is.True);
            Assert.That(world.Facilities.TryDepositItem("water-commons", "ration-plate", 18), Is.True);
            Assert.That(world.Facilities.TryRequestStock("water-store", "drinking-water", 12), Is.True);
            for (int i = 0; i < 3; i++)
            {
                string id = new[] { "하린", "다온", "미르" }[i];
                Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(7 + i, 1), 8), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
                Assert.That(world.Residents.TrySetSchedule(id, 0, 24, ResidentScheduleSlot.Work), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Production, i == 1 ? 2 : 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Hauling, i == 1 ? 1 : 2), Is.True);
            }
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            var previous = camera.targetTexture;
            var target = new RenderTexture(960, 360, 24) { filterMode = FilterMode.Point }; target.Create();
            var pixels = new Texture2D(960, 360, TextureFormat.RGB24, false);
            var frames = new List<byte[]>(); var stamps = new List<double>(); var rows = new List<string>();
            string folder = EvidencePath("water-treatment-frames"); Directory.CreateDirectory(folder);
            bool restored = false, delivered = false; double completeAt = -1, advancedSeconds = 0;
            var air = new EnvironmentStepInputs(20, 70);
            camera.targetTexture = target; camera.aspect = 960f / 360;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(11, 3, -10));
            camera.orthographicSize = 4.3f;
            double deadline = Time.realtimeSinceStartupAsDouble + 110;
            try
            {
                for (int i = 0; i < 10; i++) yield return null;
                SaveDemoGame("water-treatment-before.png");
                for (int frame = 0; frame < 600; frame++)
                {
                    if (Time.realtimeSinceStartupAsDouble > deadline) throw new TimeoutException("Water treatment capture timed out.");
                    host.World.Tick(.25, air); advancedSeconds += .25;
                    if (!restored && host.World.Facilities.TryGetSnapshot("water-boil", out var boiling) && boiling.Progress > 0)
                    {
                        var save = GridWorldPersistence.Capture(host.World);
                        long water = host.World.Liquids.TotalUnits;
                        File.WriteAllText(EvidencePath("water-treatment-mid-order.json"), JsonUtility.ToJson(save, true));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, host.World, out var loaded, out var reason), Is.True, reason);
                        Assert.That(loaded.Liquids.TotalUnits, Is.EqualTo(water));
                        host.ReplaceWorld(loaded, host.Coordinates); restored = true;
                    }
                    world = host.World;
                    int stored = Count("water-store", "drinking-water");
                    if (stored >= 4 && completeAt < 0) { delivered = true; completeAt = advancedSeconds; }
                    rows.Add(string.Join("\t", frame, advancedSeconds.ToString("R", CultureInfo.InvariantCulture), world.Liquids.TotalUnits,
                        Count("water-collect", "raw-water"), Count("water-boil", "raw-water"), Count("water-boil", "drinking-water"), stored,
                        string.Join(";", world.Construction.Workforce.WorkerSnapshots.Select(w => $"{w.Id}:{w.Stage}:{w.Cell}:bag={w.Bag.CountedTotal}"))));
                    yield return null;
                    camera.Render(); var old = RenderTexture.active; RenderTexture.active = target;
                    try { pixels.ReadPixels(new Rect(0, 0, 960, 360), 0, 0, false); }
                    finally { RenderTexture.active = old; }
                    frames.Add(pixels.GetRawTextureData<byte>().ToArray()); stamps.Add(Time.realtimeSinceStartupAsDouble);
                    if (completeAt >= 0 && advancedSeconds - completeAt >= 6) break;
                    double next = Time.realtimeSinceStartupAsDouble + .04;
                    while (Time.realtimeSinceStartupAsDouble < next) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                }
                Assert.That(restored, Is.True, "A resident must start boiling before the mid-order save.");
                Assert.That(delivered, Is.True, "Ordinary hauling must put actual boiled water in storage.");
                SaveDemoGame("water-treatment-after.png");
                File.WriteAllText(EvidencePath("water-treatment-play.txt"), "PASS actual resident intake, raw-water hauling, wood-fired boiling, mid-order full world restore, clean-water delivery to storage.\nControlled fixture: 24x8 dry-bank layout, finite 200-unit pool, 3 residents, 20 wood and 18 rations, ordinary work priorities, four authored facilities. Time advanced .25 game seconds per captured frame; original AI, needs, reservations and production enabled.\n");
            }
            finally
            {
                host.SetSimulationSpeed(0); camera.targetTexture = previous;
                for (int i = 0; i < frames.Count; i++) { pixels.LoadRawTextureData(frames[i]); File.WriteAllBytes(Path.Combine(folder, i.ToString("D4") + ".png"), pixels.EncodeToPNG()); }
                File.WriteAllLines(Path.Combine(folder, "timestamps.txt"), stamps.Select(t => t.ToString("R", CultureInfo.InvariantCulture)));
                File.WriteAllLines(EvidencePath("water-treatment-trace.tsv"), new[] { "frame\tgameSeconds\tlake\tcollectorRaw\tstoveRaw\tstoveClean\tstoredClean\tworkers" }.Concat(rows));
                UnityEngine.Object.DestroyImmediate(pixels); target.Release(); UnityEngine.Object.DestroyImmediate(target);
            }
            void Place(string id, string definition, int x, int y) => Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, y), 0, out var reason), Is.True, reason);
            int Count(string facility, string item) { Assert.That(world.Facilities.TryGetSnapshot(facility, out var value), Is.True); return value.Inventory.Count(item); }
        }
    }
}
