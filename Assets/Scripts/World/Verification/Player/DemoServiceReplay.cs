#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal static class DemoServiceReplay
    {
        [Serializable] private sealed class Window
        {
            public int frames, overBudget;
            public double meanMs, p99Ms, maxMs, overBudgetFraction, wallSeconds, gameSeconds, actualSpeed;

            internal static Window Read(List<double> samples, double simulated)
            {
                samples.Sort();
                var result = new Window { frames = samples.Count, gameSeconds = simulated };
                result.meanMs = samples.Average();
                result.p99Ms = samples[(int)Math.Ceiling(.99 * samples.Count) - 1];
                result.maxMs = samples[samples.Count - 1];
                result.overBudget = samples.Count(ms => ms > 1000d / 144);
                result.overBudgetFraction = result.overBudget / (double)result.frames;
                result.wallSeconds = result.meanMs * result.frames / 1000;
                result.actualSpeed = simulated / result.wallSeconds;
                return result;
            }
        }

        [Serializable] private sealed class Report
        {
            public string phase, actor, facility, itemInstance, material, graphicsApi;
            public bool development, frameTimingStats, profiler, hud, completed;
            public int speed, residents, width, height, mapWidth, mapHeight, stockBefore, stockAfter;
            public float renderScale;
            public Window duringService, afterService;
        }

        internal static IEnumerator Run(GridWorldBehaviour host, GridWorld seed, string inputRoot, string phase,
            string output, int speed, bool diagnostic)
        {
            const string water = "drinking-water";
            bool shower = phase == "mid-shower" || phase == "mid-piped-shower", repair = phase == "mid-equipment-repair";
            Require(!Application.isEditor && UnityEngine.Debug.isDebugBuild == diagnostic, "Expected Release timing or separate Development GC replay.");
            Require(diagnostic || !Profiler.enabled && !FrameTimingManager.IsFeatureEnabled(), "Disable profiler and frame timing stats for Release.");
            Directory.CreateDirectory(output);
            host.SetSimulationSpeed(0);
            var save = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(Path.Combine(inputRoot, phase + ".json")));
            if (!GridWorldPersistence.TryRestoreForSceneReload(save, seed, out var world, out var reason))
                throw new InvalidOperationException(phase + " restore failed: " + reason);
            host.ReplaceWorld(world, host.Coordinates);
            var report = new Report { phase = phase, speed = speed, development = UnityEngine.Debug.isDebugBuild,
                mapWidth = save.width, mapHeight = save.height,
                residents = world.Construction.Workforce.WorkerSnapshots.Count,
                frameTimingStats = FrameTimingManager.IsFeatureEnabled(), graphicsApi = SystemInfo.graphicsDeviceType.ToString() };
            Require(report.residents == 3, "Expected the three residents from the captured Demo.");
            string itemContainer = null;
            if (shower)
            {
                var worker = world.Construction.Workforce.WorkerSnapshots.Single(w =>
                    world.Residents.TryRead(w.Id, out var s) && s.ActivityId == "activity:wash" && s.UsingFacility);
                report.actor = worker.Id;
                world.Residents.TryRead(worker.Id, out var use);
                report.facility = use.TargetId; report.material = water;
                Require(use.FacilityUseSeconds > 0 && use.FacilityUseSeconds < use.FacilityUseDuration &&
                    world.Residents.TryReadHygiene(worker.Id, out var hygiene) && hygiene.Body == BodyCleanliness.Foul &&
                    ShowerUses() == 0, "Expected an unfinished shower for the foul resident.");
            }
            else
            {
                var facility = save.industry.facilities.Single(f => f.production?.hasItemService == true &&
                    f.definition == (repair ? "blacksmith-workbench" : "tailoring-workbench"));
                var service = facility.production.itemService;
                report.actor = service.worker; report.facility = facility.id; report.itemInstance = service.instance;
                report.material = repair ? "ore" : "material:cloth";
                itemContainer = IndividualContainerKey.Facility(facility.id);
                Require(service.progress > 0 && world.IndividualItems.TryRead(service.instance, out var input) &&
                    input.Reserved && input.Container == itemContainer && input.Condition < 1 &&
                    input.Item == (repair ? "equipment-item:armor:cuirass" : "equipment-item:clothing:shirt"),
                    "Expected the reserved damaged workpiece at its station.");
            }
            report.stockBefore = Stock();
            var resources = world.Facilities.TryGetSnapshot(report.facility,out var sourceStation) ? sourceStation.Definition.ServiceResources : null;
            int completionWater = resources?.Fluid != null ? resources.Units : 0;
            Require(!shower || (completionWater > 0 ? report.stockBefore >= completionWater : report.stockBefore == 2), "Expected the saved water budget for the active service.");
            Require(world.Construction.Workforce.TryReadWorker(report.actor, out var workerAt), "Missing service worker at replay start.");
            var camera = host.WorldCamera;
            camera.orthographicSize = 4;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(workerAt.Cell.X + .5f, workerAt.Cell.Y + 2.5f, -10));
            Vector3 expectedCameraPosition = camera.transform.position;
            double pausedGameSeconds = world.Facilities.SimulatedSeconds;
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            root.AddToClassList("play-hud");
            var debug = root.Q("debug-tools"); if (debug != null) debug.style.display = DisplayStyle.None;
            var during = new List<double>(8192);
            var after = new List<double>(2048);
            using var gc = diagnostic ? new GridGcTelemetry() : null;
            var cpu = diagnostic ? new long[(int)GridFrameTelemetry.CpuPart.ColonyHud + 1] : null;
            var allocations = diagnostic ? new long[cpu.Length] : null;
            // The paused simulation gives the restored actors, camera and HUD time to render before the first sample.
            bool rendered = false;
            void SawCamera(ScriptableRenderContext context, Camera source) { if (source == camera) rendered = true; }
            RenderPipelineManager.endCameraRendering += SawCamera;
            try { for (int i = 0; i < 120; ++i) yield return null; }
            finally { RenderPipelineManager.endCameraRendering -= SawCamera; }
            Require(Math.Abs(world.Facilities.SimulatedSeconds - pausedGameSeconds) < 1e-6 &&
                (camera.transform.position - expectedCameraPosition).sqrMagnitude < 1e-6 &&
                Mathf.Approximately(camera.orthographicSize, 4), "Normal scene startup must not override the paused replay warmup or service camera.");
            var hud = root.Q("colony-hud");
            report.hud = hud != null && hud.panel != null && hud.resolvedStyle.display != DisplayStyle.None && hud.worldBound.width > 0;
            report.width = Screen.width; report.height = Screen.height;
            report.renderScale = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp ? urp.renderScale : 1;
            report.profiler = Profiler.enabled;
            Require(report.hud && report.width == 2560 && report.height == 1440 && Mathf.Approximately(report.renderScale, 1) &&
                rendered && camera.isActiveAndEnabled && camera.targetTexture == null && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null,
                "Replay requires the visible QHD screen camera and colony HUD at native render scale.");
            if (gc != null)
            {
                GridFrameTelemetry.ObserveExternalFrameTiming(true, gc.ReadAllocated);
                world.MeasureAllocationsForQa(gc.ReadAllocated);
                world.TakeFrameWorkTimesForQa(false);
                gc.Begin(speed, gc.ReadAllocated());
            }
            try
            {
                long steps = world.CompletedWorkSteps;
                double startGame = world.Facilities.SimulatedSeconds;
                host.SetSimulationSpeed(speed);
                long start = Stopwatch.GetTimestamp(), previous = start;
                do
                {
                    yield return null;
                    long now = Stopwatch.GetTimestamp();
                    long observed = gc?.ReadAllocated() ?? 0;
                    if (gc != null)
                    {
                        gc.StartUpdate(observed);
                        GridFrameTelemetry.TakeExternalFrameTiming(cpu, allocations);
                        gc.RecordGame(world.CompletedWorkSteps - steps, allocations, world.TakeFrameWorkTimesForQa(true));
                        steps = world.CompletedWorkSteps;
                    }
                    during.Add(Milliseconds(previous, now)); previous = now;
                    if (shower)
                        report.completed = world.Residents.TryReadHygiene(report.actor, out var current) && current.Body == BodyCleanliness.Fresh;
                    else
                    {
                        bool exists = world.IndividualItems.TryRead(report.itemInstance, out var item);
                        report.completed = repair ? exists && item.Condition == 1 : !exists;
                    }
                    gc?.EndUpdate(gc.ReadAllocated() - observed);
                    if (Milliseconds(start, now) > 60000) throw new TimeoutException(phase + " did not finish in 60 wall seconds.");
                } while (!report.completed);
                double completedGame = world.Facilities.SimulatedSeconds;
                gc?.Finish(speed, Milliseconds(start, previous) / 1000, completedGame - startGame, output);
                report.duringService = Window.Read(during, completedGame - startGame);
                // Snapshot reads, validation, sorting, GC reporting and forced diagnostic controls are outside both intervals.
                host.SetSimulationSpeed(0);
                report.stockAfter = Stock();
                Require(shower ? ShowerUses() == 1 && report.stockAfter == report.stockBefore - completionWater
                    : repair ? report.stockAfter == report.stockBefore - 1 && world.IndividualItems.TryRead(report.itemInstance, out var finished) &&
                        finished.Container == itemContainer && !finished.Reserved && finished.Condition == 1
                    : report.stockAfter == report.stockBefore + 1 && !world.IndividualItems.TryRead(report.itemInstance, out _),
                    phase + " completed with unexpected material, identity, or journal result.");
                if (!diagnostic)
                {
                    yield return null;
                    host.SetSimulationSpeed(speed);
                    start = previous = Stopwatch.GetTimestamp();
                    do
                    {
                        yield return null;
                        long now = Stopwatch.GetTimestamp(); after.Add(Milliseconds(previous, now)); previous = now;
                    } while (Milliseconds(start, previous) < 1000);
                    report.afterService = Window.Read(after, world.Facilities.SimulatedSeconds - completedGame);
                }
                File.WriteAllText(Path.Combine(output, "replay.json"), JsonUtility.ToJson(report, true));
            }
            finally
            {
                host.SetSimulationSpeed(0);
                if (gc != null) { GridFrameTelemetry.ObserveExternalFrameTiming(false); world.MeasureAllocationsForQa(null); }
            }

            int Stock() => world.Facilities.TryGetSnapshot(report.facility, out var station)
                ? shower && station.Definition.ServiceResources?.Fluid != null
                    ? station.Reservoirs.Single(r=>r.Key==station.Definition.ServiceResources.InputReservoir).Units
                    : station.Inventory.Count(report.material) : throw new InvalidOperationException("Missing station: " + report.facility);
            int ShowerUses() => world.Residents.GetRecentActivity(report.actor)
                .Where(row => row.KindId == "journal:facility-use" && row.Description.Contains(report.facility)).Sum(row => row.Count);
        }

        private static double Milliseconds(long start, long end) => (end - start) * 1000d / Stopwatch.Frequency;
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
#endif
