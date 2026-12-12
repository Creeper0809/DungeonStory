using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using Unity.Profiling;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureWeatherMist()
        {
            var scene = new RenderTexture(2560, 1440, 24) { filterMode = FilterMode.Point }; scene.Create();
            var preview = new RenderTexture(1280, 720, 0); preview.Create();
            var readback = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            var prior = host.WorldCamera.targetTexture;
            host.WorldCamera.targetTexture = scene;
            var report = new StringBuilder();
            var edited = GridWorldPersistence.Capture(host.World);
            var recorder = Recorder.Get("DungeonStory.WeatherPresentation"); recorder.enabled = true;
            using var allocations = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
            using var gcTime = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "GC.Collect", 1);
            long allocationStart = allocations.Valid ? allocations.CurrentValue : 0;
            var allocationControl = new byte[8192];
            long allocationDelta = allocations.Valid ? allocations.CurrentValue-allocationStart : 0;
            GC.KeepAlive(allocationControl);
            bool allocationSupported = allocations.Valid && allocationDelta >= 8192;
            report.AppendLine($"Profiler allocation 8192B control={allocationDelta}B, supported={allocationSupported}; diagnostic only, includes whole Demo/QA, no forced collection.");
            try
            {
                foreach (var stage in new[] { ("rain", 100.0, WeatherKind.Rain, 1f), ("snow", 21100.0, WeatherKind.Snow, .6f), ("snowstorm", 21100.0, WeatherKind.Snow, 1f) })
                {
                    var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(edited));
                    data.calendar.elapsedSeconds = stage.Item2;
                    data.weather = SavedWeatherProfile.Capture(new WeatherDefinition(73, 1440, 1440, 1440, 1, 1, stage.Item4, stage.Item4));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, host.World, out var next, out var failure), Is.True, failure);
                    host.ReplaceWorld(next, host.Coordinates); host.SetSimulationSpeed(0);
                    for (int i = 0; i < 15; i++) yield return null;
                    Assert.That(next.Weather.Kind, Is.EqualTo(stage.Item3));
                    var filter = host.GetComponent<GridView>().GetComponentsInChildren<MeshFilter>().Single(f => f.name == "Rain and snow");
                    var renderer = filter.GetComponent<MeshRenderer>();
                    var mesh = filter.sharedMesh;
                    Assert.That(renderer.enabled, Is.True);
                    Assert.That(ShaderUtil.GetShaderMessages(renderer.sharedMaterial.shader).Any(m => m.severity.ToString() == "Error"), Is.False);
                    var shapes = new List<Vector3>(); mesh.GetUVs(0, shapes);
                    int drawn = mesh.GetSubMesh(0).vertexCount;
                    Assert.That(drawn, Is.InRange(4, 2624*4));
                    Assert.That(mesh.subMeshCount, Is.EqualTo(1));
                    int mistCount = shapes.Take(drawn).Count(s => s.z == 1)/4;
                    Assert.That(mistCount, Is.GreaterThan(0).And.LessThanOrEqualTo(256));
                    var points = mesh.vertices;
                    var sizes = new HashSet<int>();
                    for (int i = 0; i < drawn; i += 4)
                        if (shapes[i].z == 0 || shapes[i].z == 2)
                            sizes.Add(Mathf.RoundToInt(Vector3.Distance(points[i],points[i+1])*100000));
                    Assert.That(sizes.Count, Is.GreaterThan(1), "Pixel clusters retain different apparent sizes.");
                    // Vertex shader snaps the final camera projection; CPU mesh coordinates stay continuous.
                    // Check the authored pixel-cluster dimensions here and inspect the actual raster capture.
                    var pixelShapes = new List<Vector2>(); mesh.GetUVs(1, pixelShapes);
                    for (int i = 0; i < drawn; i += 4)
                        if (shapes[i].z == 0 || shapes[i].z == 2)
                        {
                            Assert.That(pixelShapes[i].x, Is.GreaterThanOrEqualTo(1));
                            Assert.That(pixelShapes[i].y, Is.GreaterThanOrEqualTo(1));
                            Assert.That(pixelShapes[i].x, Is.EqualTo(Mathf.Round(pixelShapes[i].x)));
                            Assert.That(pixelShapes[i].y, Is.EqualTo(Mathf.Round(pixelShapes[i].y)));
                        }
                    var toCell = host.Coordinates.CellToWorld.inverse * filter.transform.localToWorldMatrix;
                    var roofTops = new int[next.Grid.Width];
                    foreach (var edge in next.Grid.SolidBoundaries())
                        if (edge.Axis == BoundaryAxis.Horizontal) roofTops[edge.X] = Math.Max(roofTops[edge.X], edge.Y);
                    for (int i = 0; i < drawn; i += 4)
                    {
                        // Sample inside each quad; zero-width shared roof edges are not interior coverage.
                        for (int corner = 0; corner < 4; corner++)
                        {
                            var center = (points[i]+points[i+1]+points[i+2]+points[i+3])*.25f;
                            var p = toCell.MultiplyPoint3x4(Vector3.Lerp(center, points[i+corner], .99f));
                            int column = Mathf.FloorToInt(p.x);
                            if (column >= 0 && column < next.Grid.Width)
                                Assert.That(p.y, Is.GreaterThanOrEqualTo(roofTops[column]), "Weather/mist must remain above actual roofs.");
                        }
                        if (shapes[i].z == 1)
                        {
                            var basePoint = toCell.MultiplyPoint3x4((points[i]+points[i+1])*.5f);
                            int column = Mathf.FloorToInt(basePoint.x);
                            if (column >= 0 && column < next.Grid.Width)
                                Assert.That(basePoint.y, Is.EqualTo(roofTops[column]+.001f).Within(.01f), "Mist must touch the visible roof, not unroofed Interior cells.");
                        }
                    }
                    float paused = renderer.sharedMaterial.GetFloat("_WeatherTime");
                    for (int i = 0; i < 5; i++) yield return null;
                    Assert.That(renderer.sharedMaterial.GetFloat("_WeatherTime"), Is.EqualTo(paused));
                    Assert.That(mesh.vertices, Is.EqualTo(points));
                    host.SetSimulationSpeed(1);
                    for (int i = 0; i < 10; i++) yield return null;
                    Assert.That(renderer.sharedMaterial.GetFloat("_WeatherTime"), Is.GreaterThan(paused));
                    host.SetSimulationSpeed(0);
                    for (int i = 0; i < 3; i++) yield return null;
                    SaveDemoGame(stage.Item1 + "-mist.png");
                    report.AppendLine($"PASS {stage.Item1}: one draw, {drawn/4} quads including {mistCount} outdoor mist strips; shader, room exclusion, pause/resume, {sizes.Count} distinct particle widths.");
                    float maxPixels = 0;
                    for (int i = 0; i < drawn; i += 4)
                        if (shapes[i].z == 0 || shapes[i].z == 2) maxPixels = Mathf.Max(maxPixels, pixelShapes[i].x);
                    report.AppendLine($"Default camera {stage.Item1}: largest drawn particle width={maxPixels:F0}px.");
                    var exposure = new List<Vector4>(); mesh.GetUVs(1, exposure);
                    int trails = 0; float longestTrail = 0;
                    for (int i = 0; i < drawn; i += 4)
                        if (shapes[i].z == 2 && (exposure[i].z != 0 || exposure[i].w != 0))
                        {
                            trails++;
                            longestTrail = Mathf.Max(longestTrail, Mathf.Abs(exposure[i].z), Mathf.Abs(exposure[i].w));
                            Assert.That(exposure[i].z, Is.EqualTo(Mathf.Round(exposure[i].z)));
                            Assert.That(exposure[i].w, Is.EqualTo(Mathf.Round(exposure[i].w)));
                        }
                    Assert.That(longestTrail, Is.LessThanOrEqualTo(8));
                    if (stage.Item1 == "snowstorm") Assert.That(trails, Is.GreaterThan(100));
                    else Assert.That(trails, Is.Zero, "Ordinary snow and rain must retain their existing shapes.");
                    report.AppendLine($"Pixel wakes {stage.Item1}: {trails} particles, max offset {longestTrail:F0}px; head width remains {maxPixels:F0}px, one quad per particle.");
                    if (stage.Item1 == "snow")
                    {
                        float originalSize = host.WorldCamera.orthographicSize;
                        try
                        {
                            host.WorldCamera.orthographicSize = originalSize*.5f;
                            for (int i = 0; i < 10; i++) yield return null;
                            SaveDemoGame("snow-zoom.png");
                        }
                        finally { host.WorldCamera.orthographicSize = originalSize; }
                        for (int i = 0; i < 10; i++) yield return null;
                    }

                    foreach (int speed in new[] { 3, 4 })
                    {
                        string[] stages = { "Particles", "Occlusion", "Quads", "Upload" };
                        var costs = stages.Select(s => Recorder.Get("DungeonStory.Weather"+s)).ToArray();
                        var totals = new double[costs.Length];
                        foreach (var cost in costs) cost.enabled = true;
                        var samples = new List<double>(180);
                        host.SetSimulationSpeed(speed);
                        for (int i = 0; i < 20; i++) yield return null;
                        int gc0 = GC.CollectionCount(0); long heap = GC.GetTotalMemory(false);
                        long frameBytes = 0, collectionNs = 0;
                        for (int i = 0; i < 180; i++)
                        {
                            yield return null;
                            if (recorder.elapsedNanoseconds > 0) samples.Add(recorder.elapsedNanoseconds / 1000000.0);
                            for (int j = 0; j < costs.Length; j++) totals[j] += costs[j].elapsedNanoseconds/1000000.0;
                            if (allocationSupported) frameBytes += allocations.LastValue;
                            if (gcTime.Valid) collectionNs += gcTime.LastValue;
                        }
                        for (int j = 0; j < costs.Length; j++)
                        { report.AppendLine($"Diagnostic {stage.Item1} x{speed} {stages[j]} mean={totals[j]/180:F4}ms (nested samples, instrumentation enabled)."); costs[j].enabled = false; }
                        int collections = GC.CollectionCount(0)-gc0; long heapDelta = GC.GetTotalMemory(false)-heap;
                        report.AppendLine($"Diagnostic whole Demo/QA GC: allocationSupported={allocationSupported}, meanBytesPerFrame={(allocationSupported ? frameBytes/180.0 : -1):F1}, autoGen0={collections}, collectionCounterAvailable={gcTime.Valid}, recordedCollectionMs={collectionNs/1000000.0:F4}; unsupported counters do not imply zero cost.");
                        samples.Sort();
                        report.AppendLine(samples.Count > 0
                            ? $"Editor weather submission CPU only {stage.Item1} x{speed}: n={samples.Count}, mean={samples.Average():F4}ms p99={samples[(int)((samples.Count-1)*.99)]:F4}ms; whole-scene gen0={collections}, heap delta={heapDelta}B. Excludes GPU; not Release/full-frame performance."
                            : $"Editor weather CPU recorder unsupported {stage.Item1} x{speed}; whole-scene gen0={collections}, heap delta={heapDelta}B.");
                    }
                    if (stage.Item1 != "snowstorm") continue;
                    Assert.That(maxPixels, Is.LessThanOrEqualTo(3), "Storm density must not enlarge the accepted snow flakes.");
                    // Actual 1x camera frames; PNG encoding is deferred until capture has finished.
                    host.SetSimulationSpeed(1);
                    var frames = new byte[240][]; var stamps = new double[240];
                    double start = Time.realtimeSinceStartupAsDouble;
                    for (int i = 0; i < frames.Length; i++)
                    {
                        while (Time.realtimeSinceStartupAsDouble < start + i/30.0) yield return null;
                        // A native-pixel crop avoids smoothing or dropping thin rain during downsampling.
                        host.WorldCamera.Render();
                        Graphics.Blit(scene, preview, new Vector2(.5f, .5f), new Vector2(0, 1f/3));
                        var active = RenderTexture.active; RenderTexture.active = preview;
                        readback.ReadPixels(new Rect(0,0,1280,720), 0, 0, false);
                        RenderTexture.active = active;
                        frames[i] = readback.GetRawTextureData<byte>().ToArray();
                        stamps[i] = Time.realtimeSinceStartupAsDouble;
                        if (i % 20 == 0) CheckWeatherGeometry(filter);
                        yield return null;
                    }
                    host.SetSimulationSpeed(0);
                    string directory = EvidencePath(stage.Item1 + "-frames"); Directory.CreateDirectory(directory);
                    for (int i = 0; i < frames.Length; i++)
                    {
                        readback.LoadRawTextureData(frames[i]);
                        File.WriteAllBytes(Path.Combine(directory, i.ToString("D3")+".png"), readback.EncodeToPNG());
                    }
                    File.WriteAllLines(Path.Combine(directory,"timestamps.txt"), stamps.Select(t => t.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
                    report.AppendLine($"Actual 1x {stage.Item1} camera capture: {frames.Length} frames, {(frames.Length-1)/(stamps[stamps.Length-1]-stamps[0]):F2} fps; native-pixel QHD crop x0 y240 1280x720. GIF encoding must use recorded intervals.");
                    // Edit the same Inspector fields in memory, then restore the asset without saving it.
                    var palette = WorldSiteArtSO.Resolve(Resources.Load<WorldSiteArtSO>("DungeonSiteArt")); // the sandbox scene's palette
                    string paletteJson = EditorJsonUtility.ToJson(palette);
                    bool wasDirty = EditorUtility.IsDirty(palette);
                    try
                    {
                        int stormQuads = mesh.GetSubMesh(0).vertexCount;
                        var serialized = new SerializedObject(palette);
                        var snow = serialized.FindProperty("snow");
                        snow.FindPropertyRelative("stormDensityMultiplier").floatValue = 1;
                        snow.FindPropertyRelative("stormWind").floatValue = -5.5f;
                        snow.FindPropertyRelative("gustStrength").floatValue = 0;
                        snow.FindPropertyRelative("stormMistDensity").floatValue = 0;
                        snow.FindPropertyRelative("stormTrailSeconds").floatValue = 0;
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                        float offset = renderer.sharedMaterial.GetFloat("_WindOffset");
                        host.SetSimulationSpeed(1);
                        for (int i = 0; i < 12; i++) yield return null;
                        Assert.That(renderer.sharedMaterial.GetFloat("_MistDensity"), Is.Zero);
                        Assert.That(renderer.sharedMaterial.GetFloat("_WindOffset"), Is.LessThan(offset));
                        Assert.That(mesh.GetSubMesh(0).vertexCount, Is.LessThan(stormQuads));
                        mesh.GetUVs(1, exposure);
                        for (int i = 0; i < mesh.GetSubMesh(0).vertexCount; i += 4)
                            Assert.That(exposure[i].z == 0 && exposure[i].w == 0, Is.True, "SO must disable the entire wake.");
                        Assert.That(palette.SnowAppearance.ParticleCellWidth, Is.EqualTo(.02f));
                        report.AppendLine("PASS SO Inspector changes reduce particle count, reverse the wind and disable mist; snow width remains .02 cell. Asset restored without saving.");
                    }
                    finally
                    {
                        EditorJsonUtility.FromJsonOverwrite(paletteJson, palette);
                        if (!wasDirty) EditorUtility.ClearDirty(palette);
                    }
                    var impacts = Recorder.Get("DungeonStory.WeatherWallImpact"); impacts.enabled = true;
                    var originalEdges = new List<BoundaryEdit>();
                    for (int y = 0; y < next.Grid.Height; y++)
                    {
                        var edge = new BoundaryCoord(1, y, BoundaryAxis.Vertical);
                        originalEdges.Add(new BoundaryEdit(edge, next.Grid.GetBoundary(edge)));
                    }
                    try
                    {
                        foreach (var kind in new[] { BoundaryKind.Wall, BoundaryKind.Open, BoundaryKind.ClosedDoor })
                        {
                            var edits = originalEdges.Select(e => new BoundaryEdit(e.Edge, new CellBoundary(kind))).ToArray();
                            Assert.That(next.TryChangeBoundaries(edits, out _, out var editFailure), Is.True, editFailure.ToString());
                            host.SetSimulationSpeed(4);
                            int blocked = 0;
                            for (int i = 0; i < 120; i++)
                            {
                                yield return null;
                                blocked += impacts.sampleBlockCount;
                                if (i % 10 == 0) CheckWeatherGeometry(filter);
                            }
                            if (kind != BoundaryKind.Open) Assert.That(blocked, Is.GreaterThan(0), "Strong wind must encounter the actual wall/closed door.");
                            report.AppendLine($"PASS actual boundary {kind}: {blocked} swept wall impacts at 4x; no weather quad crosses solid wall or roof. Geometry invalidated after boundary change.");
                        }
                    }
                    finally
                    {
                        impacts.enabled = false;
                        Assert.That(next.TryChangeBoundaries(originalEdges, out _, out var restoreFailure), Is.True, restoreFailure.ToString());
                        host.SetSimulationSpeed(0);
                    }
                }
                long before = GC.GetAllocatedBytesForCurrentThread(); var probe = new byte[4096];
                long probeBytes = GC.GetAllocatedBytesForCurrentThread()-before; GC.KeepAlive(probe);
                report.AppendLine($"Allocation counter 4096B control={probeBytes}B; {(probeBytes >= 4096 ? "counter supported; no per-render allocation capture performed" : "unsupported; do not infer zero allocations")}. GC duration unsupported. Capture/encoding allocations excluded from CPU sample windows.");
                var clear = GridWorldPersistence.Capture(host.World); clear.weather = new SavedWeatherProfile();
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(clear, host.World, out var clearWorld, out var error), Is.True, error);
                host.ReplaceWorld(clearWorld, host.Coordinates);
                for (int i = 0; i < 10; i++) yield return null;
                var dry = host.GetComponent<GridView>().GetComponentsInChildren<MeshRenderer>().Single(f => f.name == "Rain and snow");
                Assert.That(dry.enabled, Is.False, "Clear weather must remove both precipitation and mist.");
                report.AppendLine("PASS clear weather disables the whole weather draw. Domain/schedule/save contracts unchanged.");
                File.WriteAllText(EvidencePath("weather-mist.txt"), report.ToString());
            }
            finally
            {
                recorder.enabled = false; host.SetSimulationSpeed(0); host.WorldCamera.targetTexture = prior;
                scene.Release(); preview.Release();
                UnityEngine.Object.DestroyImmediate(scene); UnityEngine.Object.DestroyImmediate(preview); UnityEngine.Object.DestroyImmediate(readback);
            }
        }

        private static void CheckWeatherGeometry(MeshFilter filter)
        {
            var mesh = filter.sharedMesh;
            var points = mesh.vertices;
            var shapes = new List<Vector3>(); mesh.GetUVs(0, shapes);
            var toCell = host.Coordinates.CellToWorld.inverse * filter.transform.localToWorldMatrix;
            var grid = host.World.Grid;
            var roofs = new int[grid.Width];
            var walls = new List<BoundaryCoord>();
            foreach (var edge in grid.SolidBoundaries())
                if (edge.Axis == BoundaryAxis.Horizontal) roofs[edge.X] = Math.Max(roofs[edge.X], edge.Y);
                else if (grid.GetBoundary(edge).IsSolid) walls.Add(edge);
            for (int i = 0; i < mesh.GetSubMesh(0).vertexCount; i += 4)
            {
                var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
                for (int c = 0; c < 4; c++)
                {
                    var p = toCell.MultiplyPoint3x4(points[i+c]);
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
                for (int x = Math.Max(0, Mathf.FloorToInt(min.x+.0001f)); x <= Math.Min(grid.Width-1, Mathf.FloorToInt(max.x-.0001f)); x++)
                    if (min.y < roofs[x]-.0001f) Assert.Fail($"Weather penetrates roof at {x}: {min.y} < {roofs[x]}.");
                if (shapes[i].z == 1) continue; // Mist strips are already clipped to outdoor columns.
                foreach (var wall in walls)
                    if (min.x < wall.X && max.x > wall.X && min.y < wall.Y+1 && max.y > wall.Y)
                        Assert.Fail($"Weather penetrates solid vertical boundary {wall.X},{wall.Y}.");
            }
        }
    }
}
