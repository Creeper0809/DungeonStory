using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CapturePrecipitationCycle()
        {
            var camera = host.WorldCamera;
            var oldTarget = camera.targetTexture;
            var oldPosition = camera.transform.position;
            float oldSize = camera.orthographicSize;
            var target = new RenderTexture(960, 540, 24) { filterMode = FilterMode.Point }; target.Create();
            var pixels = new Texture2D(960, 540, TextureFormat.RGB24, false);
            var frames = new List<byte[]>(); var stamps = new List<double>();
            var trace = new List<string>(); var report = new StringBuilder();
            double deadline = Time.realtimeSinceStartupAsDouble + 120, advancedSeconds = 0;
            string folder = EvidencePath("precipitation-frames"); Directory.CreateDirectory(folder);
            void Check()
            {
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                if (Time.realtimeSinceStartupAsDouble > deadline) throw new TimeoutException("Precipitation capture exceeded 120 real seconds.");
            }
            double SnowTotal() => host.World.SurfacePrecipitation.SnowCells.Sum(c => host.World.SurfacePrecipitation.SnowWaterEquivalentAt(c));
            void RestoreWeather(double elapsed, bool clear)
            {
                host.SetSimulationSpeed(0);
                var data = GridWorldPersistence.Capture(host.World);
                data.calendar.elapsedSeconds = elapsed;
                data.weather = SavedWeatherProfile.Capture(new WeatherDefinition(73, 1440, 1440, 1440, 1,
                    clear ? 0 : 1, 1, 1));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, host.World, out var next, out var error), Is.True, error);
                host.ReplaceWorld(next, host.Coordinates);
            }
            void Snapshot(string name)
            {
                camera.Render(); var active = RenderTexture.active; RenderTexture.active = target;
                try { pixels.ReadPixels(new Rect(0, 0, 960, 540), 0, 0, false); }
                finally { RenderTexture.active = active; }
                File.WriteAllBytes(EvidencePath("precipitation-" + name + ".png"), pixels.EncodeToPNG());
                File.WriteAllText(EvidencePath("precipitation-" + name + "-world.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(host.World), true));
            }
            void Frame(string stage)
            {
                camera.Render(); var active = RenderTexture.active; RenderTexture.active = target;
                try { pixels.ReadPixels(new Rect(0, 0, 960, 540), 0, 0, false); }
                finally { RenderTexture.active = active; }
                double now = Time.realtimeSinceStartupAsDouble;
                frames.Add(pixels.GetRawTextureData<byte>().ToArray()); stamps.Add(now);
                trace.Add(string.Join("\t", now.ToString("R", CultureInfo.InvariantCulture), stage,
                    advancedSeconds.ToString("R", CultureInfo.InvariantCulture),
                    host.World.Facilities.SimulatedSeconds.ToString("R", CultureInfo.InvariantCulture), host.World.Liquids.TotalUnits,
                    SnowTotal().ToString("R", CultureInfo.InvariantCulture),
                    host.World.SurfacePrecipitation.RetainedRainUnits.ToString("R", CultureInfo.InvariantCulture),
                    host.World.SurfacePrecipitation.OverflowUnits.ToString("R", CultureInfo.InvariantCulture)));
            }
            try
            {
                Assert.That(host.World.Liquids, Is.Not.Null); Assert.That(host.World.SurfacePrecipitation, Is.Not.Null);
                // Prefer an existing authored roof with a dry room below; on outdoor-start demos without
                // a pre-built roof, select an exposed natural ground column near the settlement center.
                var roofCandidate = host.World.Grid.SolidBoundaries().Where(e => e.Axis == BoundaryAxis.Horizontal &&
                    host.World.Grid.GetBoundary(e).Kind == BoundaryKind.Roof && e.Y > 0 && e.Y < host.World.Grid.Height &&
                    host.World.Grid.TryGetCell(new CellCoord(e.X, e.Y), out var top) && top.Area != CellArea.Blocked &&
                    host.World.Liquids.UnitsAt(new CellCoord(e.X, e.Y - 1)) == 0 &&
                    !Enumerable.Range(e.Y + 1, host.World.Grid.Height - e.Y).Any(y =>
                        !host.World.Grid.GetBoundary(new BoundaryCoord(e.X, y, BoundaryAxis.Horizontal)).TransmitsLiquid ||
                        y < host.World.Grid.Height && host.World.Grid.TryGetCell(new CellCoord(e.X, y), out var above) && above.Area == CellArea.Blocked))
                    .OrderBy(e => Math.Abs(e.X - host.World.Grid.Width / 2)).ToArray();
                CellCoord roofCell, roomCell;
                bool hasRoof = roofCandidate.Length > 0;
                if (hasRoof)
                {
                    var roof = roofCandidate[0];
                    roofCell = new CellCoord(roof.X, roof.Y); roomCell = new CellCoord(roof.X, roof.Y - 1);
                }
                else
                {
                    var surfaceCandidates = new List<CellCoord>();
                    for (int x = 1; x < host.World.Grid.Width - 1; x++)
                    for (int y = host.World.Grid.Height - 2; y >= 1; y--)
                    {
                        var c = new CellCoord(x, y);
                        var below = new CellCoord(x, y - 1);
                        if (!host.World.Grid.TryGetCell(c, out var cell) || cell.Area == CellArea.Blocked) continue;
                        if (!host.World.Grid.TryGetCell(below, out var ground) || ground.Area != CellArea.Blocked) continue;
                        if (host.World.Liquids.UnitsAt(c) != 0) break;
                        bool skyClear = !Enumerable.Range(y + 1, host.World.Grid.Height - y).Any(uy =>
                            !host.World.Grid.GetBoundary(new BoundaryCoord(x, uy, BoundaryAxis.Horizontal)).TransmitsLiquid ||
                            uy < host.World.Grid.Height && host.World.Grid.TryGetCell(new CellCoord(x, uy), out var above) && above.Area == CellArea.Blocked);
                        if (skyClear) surfaceCandidates.Add(c);
                        break;
                    }
                    Assert.That(surfaceCandidates.Count, Is.GreaterThan(0), "Expected at least one exposed surface cell.");
                    roofCell = surfaceCandidates.OrderBy(c => Math.Abs(c.X - host.World.Grid.Width / 2)).First();
                    roomCell = new CellCoord(roofCell.X, roofCell.Y - 1);
                }
                camera.targetTexture = target;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(roofCell.X + .5f, hasRoof ? roofCell.Y - 1 : roofCell.Y + 1.2f, -10));
                camera.orthographicSize = 5.3f;
                double initialSnow = SnowTotal(), snowPeak = 0;
                foreach (string stage in new[] { "rain", "snow", "melt" })
                {
                    RestoreWeather(stage == "snow" ? 21100 : 100, stage == "melt");
                    camera.targetTexture = target;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(roofCell.X + .5f, hasRoof ? roofCell.Y - 1 : roofCell.Y + 1.2f, -10));
                    camera.orthographicSize = 5.3f;
                    for (int settle = 0; settle < 3; settle++) { Check(); yield return null; }
                    Assert.That(host.World.Weather.Kind, Is.EqualTo(stage == "rain" ? WeatherKind.Rain : stage == "snow" ? WeatherKind.Snow : WeatherKind.Clear));
                    long waterBefore = host.World.Liquids.TotalUnits;
                    int roofBefore = host.World.Liquids.UnitsAt(roofCell);
                    double snowBefore = SnowTotal(), gameBefore = host.World.Facilities.SimulatedSeconds;
                    Snapshot(stage + "-before");
                    host.SetSimulationSpeed(1);
                    double stageStarted = Time.realtimeSinceStartupAsDouble;
                    double nextFrame = stageStarted;
                    double targetGameSeconds = stage == "rain" ? 320 : 800;
                    double manualStep = stage == "rain" ? 2 : 4;
                    while (host.World.Facilities.SimulatedSeconds - gameBefore < targetGameSeconds ||
                        Time.realtimeSinceStartupAsDouble - stageStarted < 6)
                    {
                        Check();
                        // The same public Tick used by ordinary gameplay advances all AI, resources and environment.
                        if (host.World.Facilities.SimulatedSeconds - gameBefore < targetGameSeconds)
                        { host.World.Tick(manualStep, host.EnvironmentInputs); advancedSeconds += manualStep; }
                        while (Time.realtimeSinceStartupAsDouble < nextFrame) { Check(); yield return null; }
                        Frame(stage); nextFrame = Time.realtimeSinceStartupAsDouble + .04;
                        yield return null;
                    }
                    host.SetSimulationSpeed(0);
                    for (int settle = 0; settle < 3; settle++) { Check(); yield return null; }
                    double gameElapsed = host.World.Facilities.SimulatedSeconds - gameBefore;
                    double snowAfter = SnowTotal();
                    Assert.That(host.World.Liquids.UnitsAt(roomCell), Is.Zero, "Rain and melt must not penetrate the selected existing roof.");
                    if (stage == "rain") Assert.That(host.World.Liquids.UnitsAt(roofCell), Is.GreaterThan(roofBefore), "Rain must pool on the actual roof.");
                    if (stage == "snow")
                    {
                        Assert.That(snowAfter, Is.GreaterThan(snowBefore)); snowPeak = snowAfter;
                        var saved = GridWorldPersistence.Capture(host.World);
                        var savedCells = host.World.SurfacePrecipitation.SnowCells.ToArray();
                        var savedValues = savedCells.Select(c => host.World.SurfacePrecipitation.SnowWaterEquivalentAt(c)).ToArray();
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, host.World, out var restored, out var failure), Is.True, failure);
                        Assert.That(restored.Liquids.TotalUnits, Is.EqualTo(host.World.Liquids.TotalUnits));
                        Assert.That(restored.SurfacePrecipitation.SnowCells, Is.EquivalentTo(savedCells));
                        for (int i = 0; i < savedCells.Length; i++) Assert.That(restored.SurfacePrecipitation.SnowWaterEquivalentAt(savedCells[i]), Is.EqualTo(savedValues[i]).Within(1e-8));
                        host.ReplaceWorld(restored, host.Coordinates);
                        for (int settle = 0; settle < 3; settle++) { Check(); yield return null; }
                        report.AppendLine("PASS full snow world save/restore: each snow cell and water-equivalent amount retained, liquid total retained.");
                    }
                    if (stage == "melt") Assert.That(snowAfter, Is.LessThan(snowBefore), "Clear warm weather must melt accumulated snow.");
                    double springMax = host.World.NaturalResourceDefinitions.Where(d => d.EmitsLiquid).Sum(d =>
                        d.UnitsPerSecond * host.World.NaturalResourceSites.Count(s => s.DefinitionId == d.Id)) * gameElapsed;
                    report.AppendLine($"PASS {stage}: gameSeconds={gameElapsed:R}, waterTotal={waterBefore}->{host.World.Liquids.TotalUnits}, snowWaterEquivalent={snowBefore:R}->{snowAfter:R}, roofUnits={roofBefore}->{host.World.Liquids.UnitsAt(roofCell)}, belowRoofUnits={host.World.Liquids.UnitsAt(roomCell)}; separate natural spring maximumInput={springMax:R}. Spring cap/cycle and facility withdrawals remain active; total water change alone is not attributed to precipitation.");
                    Snapshot(stage + "-after");
                }
                Assert.That(snowPeak, Is.GreaterThan(initialSnow));
                report.AppendLine("Controlled inputs: existing Demo world; saved weather profile and calendar elapsed only; normal public Tick(2s rain; 4s snow/melt) compresses state progression while host speed1 animates weather and continues ordinary gameplay. Phase gameSeconds use the public facility simulation clock and include both manual and automatic progression; explicitManualGameSeconds trace is logged separately; no direct liquid/snow/terrain edits. Frames target 25fps with actual timestamps, 960x540 close-up. Editor visual evidence, not Release performance acceptance.");
            }
            finally
            {
                host.SetSimulationSpeed(0); camera.targetTexture = oldTarget;
                camera.transform.position = oldPosition; camera.orthographicSize = oldSize;
                for (int i = 0; i < frames.Count; i++)
                { pixels.LoadRawTextureData(frames[i]); File.WriteAllBytes(Path.Combine(folder, i.ToString("D4") + ".png"), pixels.EncodeToPNG()); }
                File.WriteAllLines(Path.Combine(folder, "timestamps.txt"), stamps.Select(t => t.ToString("R", CultureInfo.InvariantCulture)));
                File.WriteAllLines(EvidencePath("precipitation-trace.tsv"), new[] { "realSeconds\tstage\texplicitManualGameSeconds\tfacilitySimulatedSeconds\twaterUnits\tsnowWaterEquivalent\tretainedRain\toverflow" }.Concat(trace));
                File.WriteAllText(EvidencePath("precipitation-play.txt"), report.ToString());
                UnityEngine.Object.DestroyImmediate(pixels); target.Release(); UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}


