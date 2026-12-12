#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Navigation;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // QA observes the ordinary Demo host. It never advances a separate benchmark world.
    public static class DemoOperatingVerification
    {
        public static void ProbeDiningAccess(DemoScenarioSO scenario, string checkpoint, string output, string statePath)
        {
            var draft = scenario.CreateDraft(61429);
            if (!draft.TryChooseSettlement(draft.Region.Home, out var why)) throw new InvalidOperationException(why);
            var seed = scenario.CreateWorld(draft, out var inputs);
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Path.Combine(checkpoint, "manifest.json")));
            var saved = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(statePath ?? Path.Combine(checkpoint, "prepared.json")));
            if (!GridWorldPersistence.TryRestoreForSceneReload(saved, seed, out var world, out why))
                throw new InvalidOperationException(why);
            Directory.CreateDirectory(output);
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FRAME_BUDGET_RESUME_STEP") == "1")
            {
                const int count = 300;
                var elapsed = new double[count]; var searches = new long[count];
                for (int i = 0; i < count; i++)
                {
                    long nodes = world.Navigation.ExpandedNodes, started = Stopwatch.GetTimestamp();
                    world.Tick(.1,inputs);
                    elapsed[i] = (Stopwatch.GetTimestamp()-started)*1000d/Stopwatch.Frequency;
                    searches[i] = world.Navigation.ExpandedNodes-nodes;
                }
                using (var writer = new StreamWriter(Path.Combine(output,"resumed-work.csv")))
                {
                    writer.WriteLine("step,worldMs,expandedNodes");
                    for (int i=0;i<count;i++) writer.WriteLine(FormattableString.Invariant($"{i},{elapsed[i]:R},{searches[i]}"));
                }
                var final = GridWorldPersistence.CaptureForSceneReload(world);
                if (!GridWorldPersistence.TryRestoreForSceneReload(final,seed,out _,out why)) throw new InvalidOperationException("Resumed operation restore: "+why);
                File.WriteAllText(Path.Combine(output,"resumed-restore.txt"),"PASS actual final operating save restored, advanced 30 game seconds, captured and restored again. Headless diagnostic timings are not Release frame results.");
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FRAME_BUDGET_PREPARE_ACCESS") == "1")
            {
                // The operational fixture placed blocking turrets beside the west stair exit.
                // Build another ordinary stair into the dining floor; preserve every actor,
                // item and existing defense rather than weakening movement rules.
                var entry = new CellCoord(manifest.entryX, manifest.entryY);
                var access = new TraversalPolicy(canOpenDoors:true, canSwim:true);
                var before = world.Navigation.FindPath(entry,new CellCoord(9,12),access).Status;
                if (!world.TryAddTraversalLink(new TraversalLink("demo-dining-public-access",new CellCoord(3,9),new CellCoord(3,12),TraversalKind.Stairs,300),out var error))
                    throw new InvalidOperationException("Dining access construction: " + error);
                var proof = new System.Text.StringBuilder($"Upper entrance before={before}\n");
                foreach (string id in manifest.kitchens)
                {
                    if (!world.Facilities.TryGetSnapshot(id,out var kitchen)) throw new InvalidOperationException("Missing kitchen " + id);
                    var route = world.Navigation.FindPath(entry,kitchen.Cell,access);
                    proof.AppendLine($"{id} {kitchen.Cell} after={route.Status}");
                    if (route.Status != PathStatus.Success) throw new InvalidOperationException(proof.ToString());
                }
                string prepared = Path.Combine(output,"prepared"); Directory.CreateDirectory(prepared);
                File.WriteAllText(Path.Combine(prepared,"prepared.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                File.WriteAllText(Path.Combine(prepared,"manifest.json"),JsonUtility.ToJson(manifest,true));
                File.WriteAllText(Path.Combine(output,"access-repair.txt"),proof.ToString());
            }
            File.WriteAllText(Path.Combine(output, "dining-access.txt"), world.Shops.DescribeDiningAccessForQa(new CellCoord(manifest.entryX, manifest.entryY)));
            var detail = new System.Text.StringBuilder();
            var policy = new TraversalPolicy(canOpenDoors: true, canSwim: true, walkCost: 40);
            var small = new TraversalPolicy(canOpenDoors: true, canSwim: true, walkCost: 40, standingHeightCells: 1);
            detail.AppendLine($"Upper horizontal={world.Navigation.FindPath(new CellCoord(0,12),new CellCoord(9,12),policy).Status}");
            foreach (var link in world.Navigation.Links)
            {
                var step = new TraversalStep(link.From,link.To,link);
                detail.AppendLine($"LINK {link.Id} {link.From}->{link.To} path={world.Navigation.FindPath(link.From, link.To, policy).Status} step={world.Navigation.IsStepCurrent(step,policy)} smallStep={world.Navigation.IsStepCurrent(step,small)}");
                for (int y = Math.Min(link.From.Y, link.To.Y); y <= Math.Max(link.From.Y, link.To.Y) + 1; y++)
                {
                    var cell = new CellCoord(link.StairColumnAt(y), y);
                    var edge = new BoundaryCoord(cell.X, y, BoundaryAxis.Horizontal);
                    world.Grid.TryGetCell(cell, out var data);
                    detail.AppendLine($" {cell} area={data.Area} occupy={world.Navigation.CanOccupy(cell,policy)} floor={world.Grid.GetBoundary(edge).Kind} hole={world.Navigation.IsStairOpening(edge)}");
                    foreach (var placement in world.Grid.GetPlacements(cell)) detail.AppendLine($"   placement={placement.Id} blocks={placement.Footprint.BlocksMovement}");
                }
            }
            File.WriteAllText(Path.Combine(output, "stairs-access.txt"), detail.ToString());
        }

        [Serializable] public sealed class Manifest
        {
            public string[] residents, kitchens;
            public int entryX, entryY, goalX, goalY;
        }
        [Serializable] private sealed class Result
        {
            public string scene, api, error;
            public int speed, width, height, residents, admitted, sales, guestsAtRaid, peakGuests, peakInvaders, entered, escaped, downed;
            public int guestsWhen200Entered, activeWhen200Entered, salesAfterReopening, shots, hits;
            public int captured, prisonersInTransit;
            public int issuedGuestEquipment;
            public int frames, framesOver20ms, idleSamples, workingSamples, movingSamples, residentMeals;
            public int peakDownedResidents, peakBreakdownResidents, finalDownedResidents, finalBreakdownResidents;
            public bool editor, development, frameTimingStats, profiler, hud, passed;
            public double meanMs, p99Ms, maxMs, gameSeconds, wallSeconds, actualSpeed, pendingSeconds;
            public double worldCpuP99Ms, facilityViewCpuP99Ms, hudCpuP99Ms;
            public int gc0, gc1, gc2;
            public long decisionSlices, decisionDeadlineFlushes;
        }
#if DUNGEONSTORY_GRID_RENDERED_QA
        [Serializable] private struct SlowFrame
        {
            public int frame, customers, invaders;
            public long workSteps;
            public double frameMs, worldMs, viewMs, hudMs;
            public double residentScoreMs, residentTargetMs, residentExecutionMs, slowestStartMs;
            public string slowestStartActivity;
            public GridWorld.FrameWorkTimesForQa phases;
        }
        [Serializable] private sealed class SlowFrames { public List<SlowFrame> frames = new(1024); }
        private struct FrameLoad { internal double Seconds; internal int Guests, Invaders, Stage; }
#endif
        public static IEnumerator Prepare(GridWorldBehaviour host, string output)
        {
            Directory.CreateDirectory(output);
            string openingCheckpoint = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_FINISH_CHECKPOINT");
            if (!string.IsNullOrEmpty(openingCheckpoint))
            {
                var saved = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(openingCheckpoint));
                if (!GridWorldPersistence.TryRestoreForSceneReload(saved, host.World, out var resumed, out string why))
                    throw new InvalidOperationException("Constructed Demo restore: " + why);
                host.ReplaceWorld(resumed, host.Coordinates);
            }
            var decisions = new List<string>(8192) { "seconds\tactor\tkind\tactivity\ttarget\tphase\tholdingWork\tcarrying\tyieldable\tscore" };
            host.World.Residents.ObserveDecisionsForQa(d => decisions.Add(FormattableString.Invariant($"{d.Seconds:R}\t{d.Actor}\t{d.Kind}\t{d.Activity}\t{d.Target}\t{d.Phase}\t{d.HoldingWork}\t{d.Carrying}\t{d.Yieldable}\t{d.Score:R}")));
            var preparation = new DemoOperatingPreparation(host, output);
            var steps = string.IsNullOrEmpty(openingCheckpoint) ? preparation.Run() : preparation.OpenConstructedDungeon();
            var positions = new List<string>(8192) { "seconds\tactor\tx\ty\tnextX\tnextY\tfraction\tspeed\tstage\tactivity\taction\ttarget\tbag" };
            try
            {
                while (steps.MoveNext())
                {
                    foreach (var w in host.World.Construction.Workforce.WorkerSnapshots)
                    {
                        host.World.Residents.TryRead(w.Id, out var r);
                        positions.Add(FormattableString.Invariant($"{host.World.Facilities.SimulatedSeconds:R}\t{w.Id}\t{w.Cell.X}\t{w.Cell.Y}\t{w.NextCell?.X}\t{w.NextCell?.Y}\t{w.TravelFraction:R}\t{w.WalkingCellsPerSecond:R}\t{w.Stage}\t{r.ActivityId}\t{r.Action}\t{r.TargetId}\t{w.Bag.CountedTotal}"));
                    }
                    yield return steps.Current;
                }
            }
            finally
            {
                (steps as IDisposable)?.Dispose();
                File.WriteAllLines(Path.Combine(output, "preparation-decisions.tsv"), decisions);
                File.WriteAllLines(Path.Combine(output, "preparation-positions.tsv"), positions);
                File.WriteAllText(Path.Combine(output, "preparation-last-state.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(host.World)));
            }
            host.SetSimulationSpeed(0);
            var world = host.World;
            var entry = preparation.Entry;
            var manifest = new Manifest { residents = preparation.Residents, kitchens = preparation.Kitchens.ToArray(),
                entryX = entry.X, entryY = entry.Y, goalX = preparation.RaidGoal.X, goalY = preparation.RaidGoal.Y };
            File.WriteAllText(Path.Combine(output, "prepared.json"), JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            File.WriteAllText(Path.Combine(output, "manifest.json"), JsonUtility.ToJson(manifest, true));
        }

        public static IEnumerator Run(GridWorldBehaviour host, string checkpointFolder, string output, int speed, Action<string> capture = null)
        {
            Directory.CreateDirectory(output);
            host.SetSimulationSpeed(0);
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Path.Combine(checkpointFolder, "manifest.json")));
            var saved = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(Path.Combine(checkpointFolder, "prepared.json")));
            if (!GridWorldPersistence.TryRestoreForSceneReload(saved, host.World, out var restored, out string failure))
                throw new InvalidOperationException("Prepared Demo restore: " + failure);
            host.ReplaceWorld(restored, host.Coordinates);
            var world = host.World;
            var camera = host.WorldCamera;
            // Keep permanent access to the lake cavity after the temporary mining
            // scaffold was removed. This is a normal traversal construction command;
            // residents, injuries, inventories and needs are left in their saved state.
            var lakeBottom = new CellCoord(43, 6);
            var lakeTop = new CellCoord(43, 7);
            var accessPolicy = new DungeonStory.World.Navigation.TraversalPolicy();
            var beforeAccess = world.Navigation.FindPath(lakeBottom, lakeTop, accessPolicy).Status;
            if (!world.TryAddTraversalLink(new TraversalLink("demo-lake-maintenance-access", lakeBottom, lakeTop,
                DungeonStory.World.Navigation.TraversalKind.Stairs, 100), out var accessFailure))
                throw new InvalidOperationException("Lake access construction: " + accessFailure);
            var afterAccess = world.Navigation.FindPath(lakeBottom, lakeTop, accessPolicy).Status;
            if (afterAccess != DungeonStory.World.Navigation.PathStatus.Success)
                throw new InvalidOperationException("Lake maintenance access did not connect the real cavity.");
            File.WriteAllText(Path.Combine(output, "lake-access.txt"), "Before=" + beforeAccess + "; after=" + afterAccess +
                "; normal traversal link, no actor relocation or need changes.");
            // Stock targets include reserved restaurant ingredients. Keep enough supply
            // for the next diners while existing orders retain their own reservations.
            foreach (string kitchen in manifest.kitchens)
                if (!world.Facilities.TryRequestStock(kitchen, "survival:preserved_food", 32))
                    throw new InvalidOperationException("Restaurant replenishment target rejected: " + kitchen);
            // Ordinary player work/schedule commands: three shifts retain eight hours of
            // sleep and six hours of leisure, with twelve cooks in each shift.
            for (int i = 0; i < manifest.residents.Length; i++)
            {
                string person = manifest.residents[i];
                int offset = i % 3 * 8;
                if (!world.Residents.TrySetSchedule(person, 0, 24, ResidentScheduleSlot.Leisure) ||
                    !world.Residents.TrySetSchedule(person, (22 + offset) % 24, 8, ResidentScheduleSlot.Sleep) ||
                    !world.Residents.TrySetSchedule(person, (8 + offset) % 24, 10, ResidentScheduleSlot.Work) ||
                    !world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Cooking, i < 36 ? 1 : 3) ||
                    !world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Hauling, i < 36 ? 2 : 1))
                    throw new InvalidOperationException("Operating staff schedule rejected: " + person);
            }
            camera.orthographicSize = 10;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(14, 9.5f, -10));
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            root.AddToClassList("play-hud");
            var debug = root.Q("debug-tools"); if (debug != null) debug.style.display = DisplayStyle.None;
            // Rendering/atlas startup belongs to a separate warmup, with the simulation paused.
            for (int i = 0; i < 120; i++) yield return null;
            var samples = new List<double>(262144);
            var rows = new List<string>(1024);
            var actorRows = capture == null ? null : new List<string>(65536);
            actorRows?.Add("seconds\tactor\tx\ty\tnextX\tnextY\ttravel\tstage\tactivity\taction\ttarget\tbag\tmeals\tmood");
            rows.Add("gameSeconds\tcustomers\teating\twaiting\tsales\tactiveInvaders\tentered\tshots\thits\tmoving\tworking\tidle\tresidentMeals\tdownResidents\tbreakdowns");
            var result = new Result { speed = speed, scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                width = Screen.width, height = Screen.height, api = SystemInfo.graphicsDeviceType.ToString(),
                editor = Application.isEditor, development = UnityEngine.Debug.isDebugBuild,
                frameTimingStats = FrameTimingManager.IsFeatureEnabled(), profiler = Profiler.enabled, hud = root.ClassListContains("play-hud"),
                residents = world.Construction.Workforce.WorkerSnapshots.Count };
            int enteredBefore = world.Defense.Entered, salesBefore = world.Shops.CompletedSales, admittedBefore = world.Shops.TotalAdmitted;
            int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
            double startGame = world.Facilities.SimulatedSeconds, nextSample = startGame, nextCapture = 0;
            bool raiding = false, reopened = false;
            int raidSent = 0, afterRaidAdmitted = 0, nextKitchen = 0, filmFrame = 0, salesAtReopen = 0;
            var entry = new CellCoord(manifest.entryX, manifest.entryY);
            var visitorClothes = new List<string>();
            foreach (var worn in world.EquipmentQuery.ReadLoadout(manifest.residents[0])) visitorClothes.Add(worn.Definition.Item);
            bool AdmitVisitor(string kitchen)
            {
                if (!world.Shops.TryAdmitDiner(entry, 20, kitchen, "ration-plate")) return false;
                var guest = world.Shops.Customers[world.Shops.Customers.Count - 1];
                // Patronage can select a returning person with their physical outfit intact.
                if (world.EquipmentQuery.ReadLoadout(guest.CharacterId).Count > 0) return true;
                if (!world.TryGrantStartingEquipmentForSetup(guest.CharacterId, visitorClothes))
                    throw new InvalidOperationException("Incoming visitor's physical starting equipment was rejected.");
                result.issuedGuestEquipment += visitorClothes.Count;
                return true;
            }
            var goal = new CellCoord(manifest.goalX, manifest.goalY);
            var prisons = world.Facilities.Snapshots.Where(f => f.Definition.Id == "prison-workshop").Select(f => f.Id).ToArray();
            double nextCaptureOrder = startGame;
            if (entry == goal) throw new InvalidOperationException("Demo raid requires a reachable route from outside.");
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var gc = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_GC_PROFILE") == "1" ? new GridGcTelemetry() : null;
            var cpu = new long[(int)GridFrameTelemetry.CpuPart.ColonyHud + 1];
            var allocated = new long[cpu.Length];
            var worldCpu = new List<double>(262144); var viewCpu = new List<double>(262144); var hudCpu = new List<double>(262144);
            var frameLoads = new List<FrameLoad>(262144);
            GridFrameTelemetry.ObserveExternalFrameTiming(true, gc == null ? null : gc.ReadAllocated);
            world.MeasureAllocationsForQa(gc == null ? null : gc.ReadAllocated);
            world.TakeFrameWorkTimesForQa(false);
            long previousSteps = world.CompletedWorkSteps;
            var previousResident = world.Residents.Metrics;
            world.Residents.TakeSlowestStartForQa();
            var slow = new SlowFrames();
            var phase = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_PHASE") == "1" ? new GridFrameSpikeTrace() : null;
            gc?.Begin(speed, gc.ReadAllocated());
            result.profiler = Profiler.enabled;
#endif
            double begin = Time.realtimeSinceStartupAsDouble;
            double nextAdmission = startGame, nextRaidAdmission = startGame;
            long previous = Stopwatch.GetTimestamp();
#if DUNGEONSTORY_GRID_RENDERED_QA
            phase?.Begin(previous);
#endif
            host.SetSimulationSpeed(speed);
            try
            {
                // Two calendar days cover service, the raid, evacuation and reopening.
                while (world.Facilities.SimulatedSeconds - startGame < 1200)
                {
                    yield return null;
                    long now = Stopwatch.GetTimestamp();
                    double ms = (now - previous) * 1000d / Stopwatch.Frequency;
#if DUNGEONSTORY_GRID_RENDERED_QA
                    GridFrameTelemetry.TakeExternalFrameTiming(cpu, allocated);
                    double factor = 1000d / Stopwatch.Frequency;
                    worldCpu.Add(cpu[0] * factor);
                    frameLoads.Add(new FrameLoad { Seconds = world.Facilities.SimulatedSeconds - startGame,
                        Guests = world.Shops.Customers.Count, Invaders = world.Defense.ActiveCount, Stage = reopened ? 2 : raiding ? 1 : 0 });
                    viewCpu.Add(cpu[(int)GridFrameTelemetry.CpuPart.FacilityView] * factor);
                    hudCpu.Add(cpu[(int)GridFrameTelemetry.CpuPart.Hud] * factor);
                    phase?.Record(previous, now, cpu[0] * factor, 0, 0, 0, 0, 0);
#endif
                    previous = now;
                    samples.Add(ms);
                    if (ms > 20) result.framesOver20ms++;
#if DUNGEONSTORY_GRID_RENDERED_QA
                    long qaBytes = gc?.ReadAllocated() ?? 0;
                    gc?.StartUpdate(qaBytes);
                    var workTimes = world.TakeFrameWorkTimesForQa(gc != null || ms > 20);
                    var residentTiming = world.Residents.Metrics;
                    var slowestStart = world.Residents.TakeSlowestStartForQa();
                    gc?.RecordGame(world.CompletedWorkSteps - previousSteps, allocated, workTimes);
                    if (ms > 20) slow.frames.Add(new SlowFrame { frame = samples.Count, customers = world.Shops.Customers.Count,
                        invaders = world.Defense.ActiveCount, workSteps = world.CompletedWorkSteps - previousSteps,
                        frameMs = ms, worldMs = cpu[0] * factor, viewMs = viewCpu[viewCpu.Count - 1],
                        hudMs = hudCpu[hudCpu.Count - 1], phases = workTimes,
                        residentScoreMs = (residentTiming.ScoreTicks - previousResident.ScoreTicks) * factor,
                        residentTargetMs = (residentTiming.TargetPathTicks - previousResident.TargetPathTicks) * factor,
                        residentExecutionMs = (residentTiming.ExecutionTicks - previousResident.ExecutionTicks) * factor,
                        slowestStartMs = slowestStart.Ticks * factor, slowestStartActivity = slowestStart.Activity });
                    previousResident = residentTiming;
                    previousSteps = world.CompletedWorkSteps;
#endif
                    double game = world.Facilities.SimulatedSeconds;
                    double wall = Time.realtimeSinceStartupAsDouble - begin;
                    if (wall > 600) throw new TimeoutException("Demo operation exceeded ten wall minutes; inspect operation trace.");
                    if (!raiding && game >= nextAdmission)
                    {
                        nextAdmission = game + .25;
                        // Admission uses normal seats, ingredients, wallets and navigation. Refill departures
                        // until real service has completed and 100 visitors are present together.
                        for (int attempt = 0; attempt < 4 && world.Shops.Customers.Count < 100; attempt++)
                        {
                            string kitchen = manifest.kitchens[nextKitchen++ % manifest.kitchens.Length];
                            AdmitVisitor(kitchen);
                        }
                        if (world.Shops.Customers.Count >= 100 && world.Shops.CompletedSales - salesBefore >= 10)
                        {
                            raiding = true; result.guestsAtRaid = world.Shops.Customers.Count;
                        }
                    }
                    if (raiding && raidSent < 200 && game >= nextRaidAdmission)
                    {
                        nextRaidAdmission = game + .05;
                        for (int i = 0; i < 4 && raidSent < 200; i++)
                        {
                            string kind = raidSent % 4 < 2 ? "invader:scout" : "invader:brute";
                            if (!world.Defense.TryEnter(kind, entry, goal))
                                throw new InvalidOperationException("Demo raid admission rejected at " + raidSent + "; guests=" + world.Shops.Customers.Count);
                            raidSent++;
                            if (raidSent == 200)
                            { result.guestsWhen200Entered = world.Shops.Customers.Count; result.activeWhen200Entered = world.Defense.ActiveCount; }
                        }
                    }
                    if (raidSent == 200 && !world.Defense.RaidInProgress && (reopened || world.Shops.Customers.Count == 0))
                    {
                        if (!reopened)
                        { reopened = world.Shops.TryReopen(); if (reopened) salesAtReopen = world.Shops.CompletedSales; }
                        // A returning visitor can legitimately leave without buying when
                        // their existing body lowers the spending budget. Observe twenty
                        // actual sales, rather than assuming every admission is a sale.
                        if (reopened && world.Shops.CompletedSales - salesAtReopen < 20 &&
                            world.Shops.Customers.Count < 20 && game >= nextAdmission)
                        {
                            nextAdmission = game + .25;
                            string kitchen = manifest.kitchens[nextKitchen++ % manifest.kitchens.Length];
                            if (AdmitVisitor(kitchen)) afterRaidAdmitted++;
                        }
                    }
                    if (raidSent == 200 && game >= nextCaptureOrder)
                    {
                        for (int i = world.Defense.ActiveCount - 1; i >= 0; i--)
                        {
                            var enemy = world.Defense.ReadInvader(i);
                            if (!enemy.IsDowned) continue;
                            foreach (string prison in prisons)
                                if (world.Captivity.HasVacancy(prison) && world.TryCaptureInvader(enemy.CharacterId, prison, out _))
                                { result.captured++; break; }
                        }
                        nextCaptureOrder = game + .5;
                    }
                    result.peakGuests = Math.Max(result.peakGuests, world.Shops.Customers.Count);
                    result.peakInvaders = Math.Max(result.peakInvaders, world.Defense.ActiveCount);
                    if (game >= nextSample)
                    {
                        int moving = 0, working = 0, idle = 0, meals = 0, eating = 0, waiting = 0, down = 0, breakdowns = 0;
                        foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                        {
                            if (worker.NextCell.HasValue && worker.NextCell.Value != worker.Cell) moving++;
                            if (!world.Residents.TryRead(worker.Id, out var resident)) continue;
                            if (world.Bodies.TryReadVitals(worker.Id, out var vitals) && vitals.IsDowned) down++;
                            if (!string.IsNullOrEmpty(resident.BreakdownId)) breakdowns++;
                            actorRows?.Add(FormattableString.Invariant($"{game-startGame:R}\t{worker.Id}\t{worker.Cell.X}\t{worker.Cell.Y}\t{worker.NextCell?.X}\t{worker.NextCell?.Y}\t{worker.TravelFraction:R}\t{worker.Stage}\t{resident.ActivityId}\t{resident.Action}\t{resident.TargetId}\t{worker.Bag.CountedTotal}\t{resident.Meals}\t{resident.Mood:R}"));
                            meals += resident.Meals;
                            if (resident.Action == "Idle") idle++;
                            if (resident.ActivityId == "activity:work" || resident.Action == "Working") working++;
                        }
                        foreach (var customer in world.Shops.Customers)
                        { if (customer.Phase.ToString() == "Eating") eating++; if (customer.Phase.ToString() is "Waiting" or "AwaitingMeal") waiting++; }
                        result.idleSamples += idle; result.workingSamples += working; result.movingSamples += moving; result.residentMeals = meals;
                        result.peakDownedResidents = Math.Max(result.peakDownedResidents, down);
                        result.peakBreakdownResidents = Math.Max(result.peakBreakdownResidents, breakdowns);
                        result.finalDownedResidents = down; result.finalBreakdownResidents = breakdowns;
                        rows.Add(FormattableString.Invariant($"{game-startGame:R}\t{world.Shops.Customers.Count}\t{eating}\t{waiting}\t{world.Shops.CompletedSales-salesBefore}\t{world.Defense.ActiveCount}\t{world.Defense.Entered-enteredBefore}\t{world.Defense.Shots}\t{world.Defense.Hits}\t{moving}\t{working}\t{idle}\t{meals}\t{down}\t{breakdowns}"));
                        nextSample = game + 1;
                    }
                    if (capture != null && wall >= nextCapture)
                    {
                        string frames = Path.Combine(output, "frames"); Directory.CreateDirectory(frames);
                        capture(Path.Combine(frames, $"{filmFrame++:D5}.bmp")); nextCapture = wall + 1d / 30;
                    }
#if DUNGEONSTORY_GRID_RENDERED_QA
                    gc?.EndUpdate(gc.ReadAllocated() - qaBytes);
#endif
                    result.prisonersInTransit = 0;
                    foreach (var prisoner in world.Captivity.Prisoners) if (prisoner.InTransit) result.prisonersInTransit++;
                    if (capture != null && reopened && world.Shops.CompletedSales - salesAtReopen >= 20 && world.Shops.Customers.Count == 0 && result.prisonersInTransit == 0) break;
                }
                result.entered = world.Defense.Entered - enteredBefore; result.escaped = world.Defense.Escaped;
                result.downed = world.Defense.DownedCount; result.sales = world.Shops.CompletedSales - salesBefore;
                result.salesAfterReopening = reopened ? world.Shops.CompletedSales - salesAtReopen : 0;
                result.shots = world.Defense.Shots; result.hits = world.Defense.Hits;
                result.admitted = world.Shops.TotalAdmitted - admittedBefore;
                result.passed = result.residents == 100 && result.guestsAtRaid >= 100 && result.entered == 200 &&
                    result.guestsWhen200Entered > 0 && result.hits > 0 && reopened && result.salesAfterReopening >= 20 && world.Shops.Customers.Count == 0 && result.prisonersInTransit == 0;
                if (!result.passed) result.error = "Operating acceptance incomplete; inspect occupancy, raid and reopening counters.";
            }
            finally
            {
                host.SetSimulationSpeed(0);
                result.gameSeconds = world.Facilities.SimulatedSeconds - startGame;
                result.wallSeconds = Time.realtimeSinceStartupAsDouble - begin;
                result.actualSpeed = result.gameSeconds / result.wallSeconds;
                result.pendingSeconds = world.PendingFrameSeconds;
                result.frames = samples.Count;
                result.gc0 = GC.CollectionCount(0)-gc0; result.gc1 = GC.CollectionCount(1)-gc1; result.gc2 = GC.CollectionCount(2)-gc2;
#if DUNGEONSTORY_GRID_RENDERED_QA
                result.decisionSlices = world.ResidentDecisionSlicesForQa;
                result.decisionDeadlineFlushes = world.ResidentDecisionDeadlineFlushesForQa;
                File.WriteAllText(Path.Combine(output, "admission-diagnostics.txt"),
                    "Dining tuples: Attempts, Successes, Eligible menu choices, RouteRejected menu choices, SeatRejected, IngredientsRejected\n" +
                    "Customers=" + world.Shops.CustomerDiningDiagnostics + "\nResidents=" + world.Shops.ResidentDiningDiagnostics +
                    "\nAdmission=" + world.Shops.AdmissionDiagnostics + "\n");
                GridFrameTelemetry.ObserveExternalFrameTiming(false);
                world.MeasureAllocationsForQa(null);
                var gcSummary = gc?.Finish(speed, result.wallSeconds, result.gameSeconds);
                using (var writer = new StreamWriter(Path.Combine(output, "frames.csv")))
                {
                    writer.WriteLine("frame,frameMs,worldMs,facilityViewMs,hudMs,gameSeconds,customers,invaders,stage");
                    for (int i = 0; i < samples.Count; i++)
                        writer.WriteLine(FormattableString.Invariant($"{i},{samples[i]:R},{worldCpu[i]:R},{viewCpu[i]:R},{hudCpu[i]:R},{frameLoads[i].Seconds:R},{frameLoads[i].Guests},{frameLoads[i].Invaders},{frameLoads[i].Stage}"));
                }
                File.WriteAllText(Path.Combine(output, "slow-frames.json"), JsonUtility.ToJson(slow));
#endif
                if (samples.Count > 0) { result.meanMs = samples.Average(); samples.Sort(); result.p99Ms = samples[(int)Math.Ceiling(samples.Count*.99)-1]; result.maxMs = samples[samples.Count-1]; }
#if DUNGEONSTORY_GRID_RENDERED_QA
                double P99(List<double> values) { values.Sort(); return values.Count == 0 ? 0 : values[(int)Math.Ceiling(values.Count*.99)-1]; }
                result.worldCpuP99Ms = P99(worldCpu); result.facilityViewCpuP99Ms = P99(viewCpu); result.hudCpuP99Ms = P99(hudCpu);
                phase?.Write("demo-" + speed); phase?.RestoreLoop();
#endif
                File.WriteAllLines(Path.Combine(output, "operation.tsv"), rows);
                if (actorRows != null) File.WriteAllLines(Path.Combine(output, "actors.tsv"), actorRows);
                File.WriteAllText(Path.Combine(output, "result.json"), JsonUtility.ToJson(result, true));
                File.WriteAllText(Path.Combine(output, "end.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
#if DUNGEONSTORY_GRID_RENDERED_QA
                if (gcSummary != null) File.WriteAllText(Path.Combine(output,"gc.json"), JsonUtility.ToJson(gcSummary,true));
#endif
            }
            if (!result.passed) throw new InvalidOperationException(result.error);
        }
    }
}
#endif
