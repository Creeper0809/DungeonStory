using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Campaign;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureFirstHospitality()
        {
            var world = host.World;
            const string core = "demo-dungeon-stone";
            using var report = new StreamWriter(EvidencePath("first-hospitality.txt")) { AutoFlush = true };
            int resumeAfter = 0;
            var resumeFile = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_FIRST_HOSPITALITY_RESUME");
            if (!string.IsNullOrEmpty(resumeFile))
            {
                Assert.That(new[] { "02-first-beds-state.json", "02b-early-buffet-state.json", "02d-food-expansion-state.json", "02e-material-reserve-state.json", "03-small-site-state.json", "06-bedroom-state.json", "08-workshops-state.json", "09-weapon-state.json", "09-food-stable-state.json", "09-remove-wet-smith-state.json", "09-bridges-state.json", "09a-indoor-materials-state.json", "09b-indoor-construction-state.json", "09c-indoor-light-state.json", "10-food-ready-state.json", "11-guard-preparation-state.json", "11-spear-resume.json", "11-spear-production-state.json", "11-scout-arrival-state.json" }, Does.Contain(Path.GetFileName(resumeFile)), "Resume an actual construction, hauling or production checkpoint; retain its physical stock and jobs.");
                var saved = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(resumeFile));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var resumedWorld, out var reason), Is.True, reason);
                world = resumedWorld; host.ReplaceWorld(world, host.Coordinates);
                resumeAfter = Path.GetFileName(resumeFile) switch { "09-food-stable-state.json" => 9, "09a-indoor-materials-state.json" => 9, "09b-indoor-construction-state.json" => 9, "09c-indoor-light-state.json" => 9, "10-food-ready-state.json" => 9, "11-guard-preparation-state.json" => 9, "11-spear-resume.json" => 9, "11-spear-production-state.json" => 9, "11-scout-arrival-state.json" => 9, "09-weapon-state.json" => 9, "08-workshops-state.json" => 8, "06-bedroom-state.json" => 6, "02d-food-expansion-state.json" => 4, "02e-material-reserve-state.json" => 4, "02b-early-buffet-state.json" => 3, _ => 2 };
                if (Path.GetFileName(resumeFile) is "09-remove-wet-smith-state.json" or "09-bridges-state.json") resumeAfter = 9;
                report.WriteLine($"RESUME from {resumeFile}; completed early construction checkpoint={resumeAfter}; runtimeClock={world.Facilities.SimulatedSeconds:F2}");
            }
            Assert.That(world.Facilities.TryGetSnapshot(core, out var stone), Is.True);
            if (resumeAfter >= 9) Assert.That(world.Facilities.Snapshots.Count, Is.InRange(10, 13));
            else Assert.That(world.Facilities.Snapshots.Count, Is.EqualTo(resumeAfter == 0 ? 1 : resumeAfter == 2 ? 3 : resumeAfter == 3 ? 5 : resumeAfter == 4 ? 7 : resumeAfter == 6 ? 8 : 11));
            if (resumeAfter >= 2)
            {
                Assert.That(world.Facilities.TryGetSnapshot("first-bed", out var firstBed) && firstBed.Definition.Id == "bed" && firstBed.Cell == new CellCoord(stone.Cell.X - 7, stone.Cell.Y), Is.True);
                Assert.That(world.Facilities.TryGetSnapshot("second-bed", out var secondBed) && secondBed.Definition.Id == "bed" && secondBed.Cell == new CellCoord(stone.Cell.X - 4, stone.Cell.Y), Is.True);
            }
            var people = world.Construction.Workforce.WorkerSnapshots.Select(w => w.Id).ToArray();
            Assert.That(people.Length, Is.EqualTo(3));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.Capture(world), world, out var motionWorld, out var motionError), Is.True, motionError);
            CharacterAppearanceVisualVerification.VerifyMotion(motionWorld, people[0], EvidencePath("motion-contracts.txt"));
            int y = stone.Cell.Y, left = stone.Cell.X - 10, divider = stone.Cell.X - 1, publicLeft = stone.Cell.X + 5, right = publicLeft + 3;
            int publicY = y;
            Assert.That(world.Construction.Workforce.TryReadTraversalPolicy(people[0], out var policy), Is.True);
            int height = policy.StandingHeightCells;
            report.WriteLine($"START real Demo {world.Grid.Width}x{world.Grid.Height}, core={stone.Cell}, people=3; build bounds {left}..{right} y={y} height={height}");
            File.WriteAllText(EvidencePath("start.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(world), true));
            // Player work priorities: one farmer/cook remains near crops while two builders fetch materials.
            foreach (var id in people)
                foreach (var work in new[] { ResidentWorkKinds.Harvesting, ResidentWorkKinds.Hauling, ResidentWorkKinds.Construction, ResidentWorkKinds.Production, ResidentWorkKinds.Cooking, ResidentWorkKinds.Cultivation })
                {
                    bool foodWork = work == ResidentWorkKinds.Cooking || work == ResidentWorkKinds.Cultivation;
                    int priority = id == people[2] ? (work == ResidentWorkKinds.Cooking ? 1 : work == ResidentWorkKinds.Cultivation || work == ResidentWorkKinds.Hauling ? 2 : 0) : foodWork ? 3 : (work == ResidentWorkKinds.Hauling || work == ResidentWorkKinds.Harvesting) ? 2 : 1;
                    Assert.That(world.Residents.TrySetWorkPriority(id, work, priority), Is.True);
                }
            // Establish a farmer before material stockpiling can keep cultivation at priority 3.
            Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Cultivation, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Construction, 2), Is.True);
            double day = GridWorldPersistence.Capture(world).calendar.secondsPerDay;
            int bows = 0, cookedRations = 0, carried = 0, completed = 0, residentCookedMeals = 0;
            double restoredClockOffset = 0;
            double GameSeconds() => restoredClockOffset + world.Facilities.SimulatedSeconds;
            string phase = "setup";
            void Production(string actor, string facility, string item, int units)
            {
                report.WriteLine($"PRODUCE phase={phase} {world.Facilities.SimulatedSeconds:F2} {actor} {facility} {item} {units}");
                if (item == "equipment-item:weapon:shortbow") bows += units;
            }
            void Built(ConstructionCompletion completion)
            { completed++; report.WriteLine($"BUILD phase={phase} {world.Facilities.SimulatedSeconds:F2} {completion.Actor} {completion.TargetId} {completion.Kind}"); }
            void Meal(string actor, string item, int units)
            {
                if (Array.IndexOf(people, actor) < 0) return;
                if (item == "food:grain-ration") residentCookedMeals += units;
                report.WriteLine($"MEAL phase={phase} t={GameSeconds():F2} actor={actor} item={item} units={units} cookedMeals={residentCookedMeals}");
            }
            void Bind()
            {
                world.Facilities.ProductionCompleted += Production; world.Construction.ProjectCompleted += Built; world.Residents.MealConsumed += Meal;
                world.Residents.ObserveDecisionsForQa(d => { if (d.Kind != "urgent") report.WriteLine($"DECISION phase={phase} {d.Seconds:F2} {d.Actor} {d.Kind} {d.Activity} {d.Target} {d.Phase} work={d.HoldingWork} carrying={d.Carrying} score={d.Score:F2}"); });
            }
            void Unbind() { world.Facilities.ProductionCompleted -= Production; world.Construction.ProjectCompleted -= Built; world.Residents.MealConsumed -= Meal; }
            Bind();
            report.WriteLine("MATERIAL budget wood=41: beds6 + bedroom roof9 + resident door2 + workshops8 + shortbow3 + one torch2 + buffet2 + three soil planters9; pavilion roof omitted; gather both accessible forests before excavation.");
            // Only stage the material needed by the next actual player construction commands.
            void Request(string item, int targetUnits, CellCoord near)
            {
                Assert.That(world.Facilities.TryRequestStock(core, item, targetUnits), Is.True);
                int secured = Stock(item) + world.Construction.Ground.PileSnapshots.Where(p => p.Item == item).Sum(p => p.Inventory.Count(item)) +
                    world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(item));
                var nodes = world.Construction.Ground.NodeSnapshots.Where(n => n.Item == item && !n.ExcavatesTerrain)
                    .Where(n =>
                    {
                        WorkArea area = n.Cell;
                        area = area.WithBodyHeightSideApproaches();
                        return world.Navigation.TryFindNearestPosition(stone.Cell, policy,
                            stand => area.CanInteract(world.Navigation, policy, stand), out _);
                    }).ToArray();
                secured += nodes.Sum(n => n.OrderedUnits);
                foreach (var node in nodes.OrderBy(n => Math.Abs(n.Cell.X - near.X) + Math.Abs(n.Cell.Y - near.Y)))
                {
                    if (secured >= targetUnits) break;
                    int units = Math.Min(node.Units - node.OrderedUnits, targetUnits - secured);
                    if (units <= 0) continue;
                    Assert.That(world.Construction.Ground.TryOrderHarvest(node.Cell, units), Is.True);
                    secured += units; report.WriteLine($"HARVEST phase={phase} order {item} {node.Cell} {units}");
                }
                Assert.That(secured, Is.GreaterThanOrEqualTo(targetUnits), "Actual generated material source: " + item);
            }
            var cuts = new List<CellCoord>();
            var camera = host.WorldCamera;
            camera.orthographicSize = 7;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(stone.Cell.X + .5f, y + 2.5f, -10));
            var target = new RenderTexture(1280, 720, 24); target.Create();
            var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            byte[] bitmap = new byte[54 + 1280 * 720 * 3];
            using (var writer = new BinaryWriter(new MemoryStream(bitmap)))
            {
                writer.Write((ushort)0x4d42); writer.Write(bitmap.Length); writer.Write(0); writer.Write(54);
                writer.Write(40); writer.Write(1280); writer.Write(720); writer.Write((ushort)1); writer.Write((ushort)24);
                writer.Write(0); writer.Write(1280 * 720 * 3); for (int i = 0; i < 4; i++) writer.Write(0);
            }
            void ReadPixels()
            {
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                var old = RenderTexture.active; RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0, false); RenderTexture.active = old;
            }
            void Still(string name) { ReadPixels(); File.WriteAllBytes(EvidencePath(name + ".png"), pixels.EncodeToPNG()); }
            long GrainHarvests()
            {
                long total = 0;
                foreach (var farmId in new[] { "first-farm", "second-farm", "third-farm" })
                    foreach (var slot in new[] { "slot-1", "slot-2", "slot-3" })
                        if (world.Crops.TryRead(farmId, slot, out var plot)) total += plot.Harvests;
                return total;
            }
            void PlantCompletedFields()
            {
                foreach (var farmId in new[] { "second-farm", "third-farm" })
                    foreach (var slot in new[] { "slot-1", "slot-2", "slot-3" })
                        if (world.Crops.TryRead(farmId, slot, out var plot) && string.IsNullOrEmpty(plot.SelectedCrop))
                            Assert.That(world.Crops.TrySelectCrop(farmId, slot, "sun-grain", out var reason, true), Is.True, reason);
            }
            bool BuildingStarted() => world.Construction.SiteSnapshots.Any(s => s.WorkDone > 0);
            bool ApproachingBed() => world.Construction.Workforce.WorkerSnapshots.Any(w =>
                world.Residents.TryRead(w.Id, out var r) && r.ActivityId == "activity:sleep" &&
                world.Facilities.TryGetSnapshot(r.TargetId, out var bed) && Math.Abs(w.Cell.X - bed.Cell.X) <= 4);
            bool CheckCuts() => cuts.All(cell => world.Grid.TryGetCell(cell, out var data) && data.Area != CellArea.Blocked);
            int Stock(string item) => world.Facilities.TryGetSnapshot(core, out var depot) ? depot.Inventory.Count(item) : 0;
            bool observedFirstWarning = false;
            if (!string.IsNullOrEmpty(resumeFile))
            {
                var previousReport = Path.Combine(Path.GetDirectoryName(resumeFile), "first-hospitality.txt");
                var raid = world.CampaignProgress.ReadFirstRaid();
                string prefix = $"PASS actual first warning plan={raid.PlanId} preparation=";
                if (raid.Phase == FirstRaidPhase.Active && File.Exists(previousReport))
                {
                    string evidence = File.ReadLines(previousReport).FirstOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal));
                    if (evidence != null)
                    {
                        observedFirstWarning = true;
                        report.WriteLine(evidence);
                        report.WriteLine($"Warning observation retained from actual checkpoint report: {previousReport}");
                    }
                }
            }
            IEnumerator Run(string name, Func<bool> finished, double maxGameSeconds, Func<bool> filmWhen = null, Action update = null, int captureSpeed = 4)
            {
                phase = name;
                report.WriteLine($"PHASE {name} begin={GameSeconds():F2}");
                double begin = GameSeconds(), nextReport = begin, nextFrame = 0, clipStart = -1;
                int frame = 0, completedAtBegin = completed;
                int shownSpeed = 4;
                string folder = EvidencePath(name + "-frames"); Directory.CreateDirectory(folder);
                using var timing = new StreamWriter(EvidencePath(name + "-frames.tsv")) { AutoFlush = true };
                timing.WriteLine("frame\treal\tgame\tspeed");
                host.SetSimulationSpeed(4);
                while (!finished() && GameSeconds() - begin < maxGameSeconds)
                {
                    yield return null;
                    update?.Invoke();
                    double now = Time.realtimeSinceStartupAsDouble, game = GameSeconds();
                    var warning = world.CampaignProgress.ReadFirstRaid();
                    if (!observedFirstWarning && warning.Phase == FirstRaidPhase.Active &&
                        world.Defense.PlanQuery.TryReadPlan(warning.PlanId, out var issued) && issued.PreparationRemaining > 0)
                    {
                        Assert.That(issued.Planned, Is.EqualTo(1)); observedFirstWarning = true;
                        report.WriteLine($"PASS actual first warning plan={warning.PlanId} preparation={issued.PreparationRemaining:F2}");
                    }
                    // Dining preparation uses its own batch, not FacilityProduction's completion event.
                    // No grain rations are supplied externally: observed ready stock proves real cooking.
                    if (world.Facilities.TryGetSnapshot("first-buffet", out var prepared))
                        cookedRations = Math.Max(cookedRations, prepared.Inventory.Count("food:grain-ration"));
                    carried = Math.Max(carried, world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.CountedTotal));
                    if (game >= nextReport)
                    {
                        nextReport = game + 30;
                        report.WriteLine($"STATE {name} t={game:F1} wood={Stock("wood")} stone={Stock("stone")} straw={Stock("resource:grass-straw")} sites={world.Construction.SiteSnapshots.Count} guests={world.Shops.Customers.Count} revenue={world.Shops.Revenue} grainHarvests={GrainHarvests()} cookedGrainRations={cookedRations}");
                        var firstRaid = world.CampaignProgress.ReadFirstRaid();
                        report.WriteLine($"FIRST RAID {firstRaid.Phase} remaining={firstRaid.RemainingSeconds:F1} plan={firstRaid.PlanId}");
                        foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                        {
                            world.Residents.TryRead(worker.Id, out var resident);
                            report.WriteLine($"ACTOR {worker.Id} {worker.Cell} next={worker.NextCell} stage={worker.Stage} activity={resident.ActivityId} action={resident.Action} target={resident.TargetId} bag={worker.Bag.CountedTotal}");
                        }
                        foreach (var site in world.Construction.SiteSnapshots) report.WriteLine($"SITE {site.Id} work={site.WorkDone:F2}/{site.WorkRequired:F2} delivered={site.Delivered.CountedTotal}");
                        File.WriteAllText(EvidencePath("latest-state.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(world), true));
                    }
                    if (clipStart < 0 && (filmWhen == null || filmWhen() || captureSpeed == 4 && completed > completedAtBegin))
                    { clipStart = now; nextFrame = now; shownSpeed = captureSpeed; host.SetSimulationSpeed(shownSpeed); }
                    if (clipStart >= 0 && now - clipStart >= 14 && shownSpeed != 4)
                    { shownSpeed = 4; host.SetSimulationSpeed(4); }
                    if (clipStart >= 0 && now - clipStart < 14 && now >= nextFrame)
                    {
                        nextFrame += .05; ReadPixels(); var data = pixels.GetRawTextureData<byte>();
                        for (int p = 0; p < data.Length; p += 3)
                        { bitmap[p + 54] = data[p + 2]; bitmap[p + 55] = data[p + 1]; bitmap[p + 56] = data[p]; }
                        File.WriteAllBytes(Path.Combine(folder, frame.ToString("D4") + ".bmp"), bitmap);
                        timing.WriteLine($"{frame++}\t{now:R}\t{game:R}\t{shownSpeed}");
                    }
                }
                host.SetSimulationSpeed(0);
                Still(name);
                File.WriteAllText(EvidencePath(name + "-state.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(world), true));
                Assert.That(finished(), Is.True, "Actual operating stage did not finish: " + name);
                report.WriteLine($"PASS {name} gameSeconds={GameSeconds()-begin:F2} frames={frame}");
            }
            void Queue(IEnumerable<BoundaryEdit> edits)
            { Assert.That(world.Construction.TryPlanBoundaries(edits.ToArray(), out var reason), Is.True, reason); }
            BoundaryEdit Edge(int x, int row, BoundaryAxis axis, BoundaryKind kind, DoorAdmission admission = null) =>
                new(new BoundaryCoord(x, row, axis), new CellBoundary(kind, 0, admission));
            void Facility(string id, string type, int x, int? row = null)
            { Assert.That(world.Construction.TryStart(id, type, new CellCoord(x, row ?? y), 0, out var reason), Is.True, reason); }
            try
            {
                if (resumeAfter == 0)
                {
                    for (int x = stone.Cell.X - 18; x <= stone.Cell.X + 18; x++)
                    {
                        Assert.That(world.Grid.TryGetCell(new CellCoord(x, y - 1), out var ground) && ground.Area == CellArea.Blocked, Is.True, "Starting land support " + x);
                        Assert.That(world.Grid.TryGetCell(new CellCoord(x, y), out var air) && air.Area != CellArea.Blocked, Is.True, "Starting land clearance " + x);
                    }
                    camera.orthographicSize = 15;
                    Still("00-central-land");
                    camera.orthographicSize = 7;
                    report.WriteLine("PASS actual fresh central flat building land; original three residents and six-day rations.");
                }
                Still("00-start");
                IEnumerator stage;
                if (resumeAfter < 2)
                {
                    // First fell one nearby authored tree, then provide sleep before expanding.
                    var firstTree = world.Construction.Ground.NodeSnapshots.Where(n => n.Item == "wood" && !n.ExcavatesTerrain)
                        .OrderBy(n => Math.Abs(n.Cell.X - stone.Cell.X)).First();
                    Assert.That(world.Construction.Ground.TryOrderHarvest(firstTree.Cell, firstTree.Units), Is.True);
                    Assert.That(world.Facilities.TryRequestStock(core, "wood", firstTree.Units), Is.True);
                    report.WriteLine($"HARVEST first tree {firstTree.Cell} {firstTree.Units}");
                    stage = Run("01-first-wood", () => Stock("wood") >= 4, day * 2,
                        () => world.Construction.Workforce.WorkerSnapshots.Any(w => w.Bag.CountedTotal > 0));
                    while (stage.MoveNext()) yield return stage.Current;
                    Facility("first-bed", "bed", stone.Cell.X - 7);
                    Facility("second-bed", "bed", stone.Cell.X - 4);
                    stage = Run("02-first-beds", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted);
                    while (stage.MoveNext()) yield return stage.Current;
                }
                // Food is established while the two actual beds and initial meals still support the workers.
                if (resumeAfter < 3)
                {
                    Facility("first-farm", "soil-planter", stone.Cell.X + 2, y);
                    stage = Run("02a-farm", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted);
                    while (stage.MoveNext()) yield return stage.Current;
                    foreach (var slot in new[] { "slot-1", "slot-2", "slot-3" })
                        Assert.That(world.Crops.TrySelectCrop("first-farm", slot, "sun-grain", out var cropReason, true), Is.True, cropReason);
                    Assert.That(world.Facilities.TryRequestStock(core, "raw-water", 9), Is.True);
                    Assert.That(world.Facilities.TryRequestStock(core, "food:grain", 9), Is.True);
                    Facility("first-buffet", "unattended-buffet", publicLeft, publicY);
                    stage = Run("02b-early-buffet", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted);
                    while (stage.MoveNext()) yield return stage.Current;
                }
                Assert.That(world.Facilities.TryGetSnapshot("first-farm", out var farm) && farm.Definition.Id == "soil-planter" && farm.Cell == new CellCoord(stone.Cell.X + 2, y), Is.True);
                Assert.That(world.Facilities.TryGetSnapshot("first-buffet", out var buffet) && buffet.Definition.Id == "unattended-buffet" && buffet.Cell == new CellCoord(publicLeft, publicY), Is.True);
                Assert.That(world.Shops.TrySetMenuOffer("first-buffet", "buffet-cultivation-grain-ration", true, 3), Is.True);
                Assert.That(world.Shops.TrySetBuffetPlan("first-buffet", "buffet-cultivation-grain-ration", 3, 6), Is.True);
                Assert.That(world.Facilities.TryRequestStock("first-buffet", "survival:preserved_food", 0), Is.True);
                Assert.That(world.Facilities.TryRequestStock("first-buffet", "drinking-water", 0), Is.True);
                Assert.That(world.Facilities.TryRequestStock("first-buffet", "food:grain", 9), Is.True);
                Assert.That(world.Facilities.TryRequestStock("first-buffet", "raw-water", 3), Is.True);
                Assert.That(world.Facilities.TryRequestStock(core, "food:grain", 0), Is.True);
                // The farm consumes stock from storage; it does not dispatch lake collection itself.
                Assert.That(world.Facilities.TryRequestStock(core, "raw-water", 9), Is.True);
                if (!world.Shops.IsEvacuating) Assert.That(world.Shops.TryReopen(), Is.True);
                else report.WriteLine("Visitor admission remains closed by actual raid pressure; resident food preparation continues.");
                report.WriteLine("FOOD live farm repeats three sun-grain slots; actual lake water hauling; grain 1 + raw-water 1 cooks each grain ration; existing initial food remains unchanged.");
                if (resumeAfter < 6)
                {
                    // Three residents need more than one three-slot planter. Expand food before the house shell.
                    // Collect west-side materials before cutting the higher bedroom ledge.
                    if (resumeAfter < 4)
                    {
                    Request("wood", 32, stone.Cell);
                    stage = Run("02c-farm-material", () => Stock("wood") >= 6, day * 2);
                    while (stage.MoveNext()) yield return stage.Current;
                    Facility("second-farm", "soil-planter", stone.Cell.X + 11, y);
                    Facility("third-farm", "soil-planter", stone.Cell.X + 14, y);
                    stage = Run("02d-food-expansion", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted, PlantCompletedFields);
                    while (stage.MoveNext()) yield return stage.Current;
                    }
                    foreach (var farmId in new[] { "second-farm", "third-farm" })
                        foreach (var slot in new[] { "slot-1", "slot-2", "slot-3" })
                            Assert.That(world.Crops.TrySelectCrop(farmId, slot, "sun-grain", out var cropReason, true), Is.True, cropReason);
                    Request("wood", 26, stone.Cell);
                    // Multiple forest trips share the two builders with water hauling and the normal night schedule.
                    stage = Run("02e-material-reserve", () => Stock("wood") >= 26, day * 3);
                    while (stage.MoveNext()) yield return stage.Current;
                    foreach (int x in Enumerable.Range(left, 3))
                    {
                        var cell = new CellCoord(x, y);
                        if (!world.Grid.TryGetCell(cell, out var data) || data.Area != CellArea.Blocked) continue;
                        if (!world.Construction.Ground.PendingExcavationPlans.Contains(cell) &&
                            !(world.Construction.Ground.TryReadNode(cell, out var orderedCut) && orderedCut.OrderedUnits > 0))
                            Assert.That(world.Construction.Ground.TryRequestExcavationPlan(cell), Is.True);
                        cuts.Add(cell);
                    }
                    Request("wood", 13, stone.Cell);
                    Request("stone", 12, stone.Cell);
                    stage = Run("03-small-site", () => CheckCuts() && Stock("wood") >= 13 && Stock("stone") >= 12, day * 2);
                    while (stage.MoveNext()) yield return stage.Current;
                    Queue(Enumerable.Range(left, divider - left).Select(x => Edge(x, y, BoundaryAxis.Horizontal, BoundaryKind.Floor)));
                    stage = Run("04-bedroom-floor", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted);
                    while (stage.MoveNext()) yield return stage.Current;
                    Facility("third-bed", "bed", left);
                    stage = Run("05-third-bed", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted);
                    while (stage.MoveNext()) yield return stage.Current;
                    var shell = Enumerable.Range(left, divider - left).Select(x => Edge(x, y + height, BoundaryAxis.Horizontal, BoundaryKind.Roof)).ToList();
                    foreach (int x in new[] { left, divider })
                        for (int row = y; row < y + height; row++)
                            shell.Add(Edge(x, row, BoundaryAxis.Vertical, x == divider && row == y ? BoundaryKind.ClosedDoor : BoundaryKind.Wall,
                                x == divider && row == y ? new DoorAdmission(DoorAdmissionMode.Residents) : null));
                    Queue(shell);
                    bool restored = false;
                    stage = Run("06-bedroom", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted, () =>
                    {
                        if (restored || !world.Construction.SiteSnapshots.Any(s => s.Delivered.CountedTotal > 0 || s.WorkDone > 0)) return;
                        var save = GridWorldPersistence.Capture(world);
                        File.WriteAllText(EvidencePath("pending-building.json"), JsonUtility.ToJson(save, true));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var copy, out var reason), Is.True, reason);
                        Assert.That(copy.Construction.SiteSnapshots.Count, Is.EqualTo(world.Construction.SiteSnapshots.Count));
                        foreach (var site in world.Construction.SiteSnapshots)
                        {
                            var other = copy.Construction.SiteSnapshots.Single(s => s.Id == site.Id);
                            Assert.That(other.WorkDone, Is.EqualTo(site.WorkDone));
                            Assert.That(other.Delivered.CountedTotal, Is.EqualTo(site.Delivered.CountedTotal));
                        }
                        double beforeRestore = GameSeconds();
                        Unbind(); world = copy; restoredClockOffset = beforeRestore - world.Facilities.SimulatedSeconds;
                        host.ReplaceWorld(world, host.Coordinates); Bind(); restored = true;
                        report.WriteLine("PASS live pending building restored with exact material/work claims; continuing actual jobs.");
                    });
                    while (stage.MoveNext()) yield return stage.Current;
                    Assert.That(restored, Is.True);
                }
                Assert.That(world.Facilities.TryGetSnapshot("third-bed", out var thirdBed) && thirdBed.Definition.Id == "bed" && thirdBed.Cell == new CellCoord(left, y), Is.True);
                Assert.That(world.Grid.GetBoundary(new BoundaryCoord(divider, y, BoundaryAxis.Vertical)).Admission.Mode, Is.EqualTo(DoorAdmissionMode.Residents));
                foreach (var bedCell in new[] { thirdBed.Cell, new CellCoord(stone.Cell.X - 7, y), new CellCoord(stone.Cell.X - 4, y) })
                    Assert.That(world.Rooms.TryGetRoom(bedCell, out var bedRoom) && bedRoom.IsEnclosed, Is.True, "Actual completed bedroom must enclose its beds.");
                if (resumeAfter < 8)
                {
                Request("wood", 13, new CellCoord(publicLeft, publicY));
                Request("stone", 5, stone.Cell);
                Request("resource:grass-straw", 8, new CellCoord(publicLeft + 1, publicY));
                stage = Run("07-workshop-material", () => Stock("wood") >= 13 && Stock("stone") >= 5 && Stock("resource:grass-straw") >= 8, day * 2);
                while (stage.MoveNext()) yield return stage.Current;
                Queue(new[] { Edge(right, publicY, BoundaryAxis.Horizontal, BoundaryKind.Floor) });
                stage = Run("07b-workshop-platform", () => world.Construction.SiteSnapshots.Count == 0, day, BuildingStarted);
                while (stage.MoveNext()) yield return stage.Current;
                Facility("first-tailor", "tailoring-workbench", stone.Cell.X + 1);
                Facility("first-smith", "blacksmith-workbench", right, publicY);
                Facility("first-private-light", "cave-torch", divider);
                stage = Run("08-workshops", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted);
                while (stage.MoveNext()) yield return stage.Current;
                }
                if (resumeAfter < 9)
                {
                // Construction reserves are no longer needed. Route the remaining material to the
                // ordered workstation batches through normal stock-target commands.
                foreach (var item in new[] { "wood", "stone", "resource:grass-straw" })
                    Assert.That(world.Facilities.TryRequestStock(core, item, 0), Is.True);
                Assert.That(world.Facilities.TryRequestStock("first-tailor", "resource:grass-straw", 4), Is.True);
                Assert.That(world.Facilities.TryRequestStock("first-tailor", "material:cloth", 0), Is.True);
                Assert.That(world.Facilities.TryRequestStock("first-smith", "wood", 3), Is.True);
                Assert.That(world.Facilities.TryRequestStock("first-smith", "material:cloth", 1), Is.True);
                Assert.That(world.Facilities.TryQueueProduction("first-tailor", "outfitting:cloth", 2), Is.True);
                Assert.That(world.Facilities.TryQueueProduction("first-smith", "outfitting:shortbow", 1), Is.True);
                stage = Run("09-weapon", () => bows == 1, day * 2,
                    () => world.Facilities.TryGetSnapshot("first-tailor", out var workingTailor) && workingTailor.Progress > 0 ||
                          world.Facilities.TryGetSnapshot("first-smith", out var workingSmith) && workingSmith.Progress > 0);
                while (stage.MoveNext()) yield return stage.Current;
                }
                else
                {
                    var produced = new List<ItemInstanceView>();
                    world.IndividualItems.Collect(null, produced);
                    bows = produced.Count(item => item.Item == "equipment-item:weapon:shortbow");
                    Assert.That(bows, Is.EqualTo(1), "Resume must retain the actually crafted bow.");
                }
                // A three-person settlement keeps a farmer and cook while one builder expands it.
                // These are ordinary player work priorities; needs and the night schedule remain active.
                Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Cultivation, 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Construction, 2), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Production, 2), Is.True);
                long harvestsBeforeStabilizing = GrainHarvests();
                if (Path.GetFileName(resumeFile) is not ("09-food-stable-state.json" or "09-remove-wet-smith-state.json" or "09-bridges-state.json" or "09a-indoor-materials-state.json" or "09b-indoor-construction-state.json" or "09c-indoor-light-state.json" or "10-food-ready-state.json" or "11-guard-preparation-state.json" or "11-spear-resume.json" or "11-spear-production-state.json" or "11-scout-arrival-state.json"))
                {
                stage = Run("09-food-stable", () => GrainHarvests() > harvestsBeforeStabilizing && residentCookedMeals > 0 &&
                    world.Facilities.TryGetSnapshot("first-buffet", out var foodBuffer) && foodBuffer.Inventory.Count("food:grain-ration") >= 3,
                    day * 2, () => GrainHarvests() > harvestsBeforeStabilizing);
                while (stage.MoveNext()) yield return stage.Current;
                }
                foreach (var item in new[] { "wood", "material:cloth" })
                    Assert.That(world.Facilities.TryRequestStock("first-smith", item, 0), Is.True);
                // The old checkpoint predates water placement validation; empty and remove its wet smithy.
                var instances = new List<ItemInstanceView>();
                world.IndividualItems.Collect(null, instances);
                var craftedBow = instances.Single(item => item.Item == "equipment-item:weapon:shortbow");
                string armed = people.FirstOrDefault(id => world.EquipmentQuery.ReadLoadout(id).Any(item => item.Instance == craftedBow.Id && item.Usable));
                if (armed == null)
                {
                    armed = people.First(id => world.EquipmentQuery.EvaluateEquip(id, craftedBow.Id).Allowed);
                    Assert.That(world.Equipment.TryRequestEquip(armed, craftedBow.Id, out var equipReason), Is.True, equipReason);
                }
                if (world.Facilities.TryGetSnapshot("first-smith", out var oldSmith) && oldSmith.Cell.Y < publicY)
                {
                foreach (var item in new[] { "wood", "material:cloth", "ingot" })
                    Assert.That(world.Facilities.TryRequestStock("first-smith", item, 0), Is.True);
                Assert.That(world.Facilities.TryRequestStock(core, "material:cloth", 2), Is.True);
                stage = Run("09-remove-wet-smith", () => world.EquipmentQuery.ReadLoadout(armed).Any(item => item.Instance == craftedBow.Id && item.Usable) &&
                    world.Facilities.TryGetSnapshot("first-smith", out var emptySmith) && emptySmith.Inventory.CountedTotal == 0, day);
                while (stage.MoveNext()) yield return stage.Current;
                Assert.That(world.TryRemove("first-smith", out _, out var removeError), Is.True, removeError.ToString());
                }
                // Enclose the actual working facilities with player construction commands.
                // The grain field between the two rooms remains outdoors and receives daylight.
                bool WorkRoomsEnclosed() => new[] { "first-buffet", "first-smith", "first-tailor" }.All(id =>
                    world.Facilities.TryGetSnapshot(id, out var facility) &&
                    world.Rooms.TryGetRoom(facility.Cell, out var room) && room.IsEnclosed);
                if (!WorkRoomsEnclosed())
                {
                    if (world.Construction.SiteSnapshots.Count == 0)
                    {
                    Request("wood", 22, stone.Cell);
                    Request("stone", 15, stone.Cell);
                    // Place normal construction orders now: builders can take delivered material
                    // while harvesters gather the rest, just as in player operation.
                    var rooms = new List<BoundaryEdit>();
                    // Public kitchen and smithy on the protected dry starting land.
                    for (int x = publicLeft; x < right + 3; x++)
                    {
                        int floor = publicY;
                        rooms.Add(Edge(x, floor, BoundaryAxis.Horizontal, BoundaryKind.Floor));
                        rooms.Add(Edge(x, publicY + height, BoundaryAxis.Horizontal, BoundaryKind.Roof));
                    }
                    for (int row = publicY; row < publicY + height; row++)
                        rooms.Add(Edge(publicLeft, row, BoundaryAxis.Vertical,
                            row == publicY ? BoundaryKind.ClosedDoor : BoundaryKind.Wall));
                    for (int row = publicY; row < publicY + height; row++)
                        rooms.Add(Edge(right + 3, row, BoundaryAxis.Vertical,
                            row == publicY ? BoundaryKind.ClosedDoor : BoundaryKind.Wall));
                    // Small adjoining workroom for the existing tailor; no roof over the field.
                    for (int x = stone.Cell.X; x < stone.Cell.X + 2; x++)
                    {
                        rooms.Add(Edge(x, y, BoundaryAxis.Horizontal, BoundaryKind.Floor));
                        rooms.Add(Edge(x, y + height, BoundaryAxis.Horizontal, BoundaryKind.Roof));
                    }
                    for (int row = y; row < y + height; row++)
                    {
                        rooms.Add(Edge(stone.Cell.X, row, BoundaryAxis.Vertical,
                            row == y ? BoundaryKind.ClosedDoor : BoundaryKind.Wall));
                        rooms.Add(Edge(stone.Cell.X + 2, row, BoundaryAxis.Vertical,
                            row == y ? BoundaryKind.ClosedDoor : BoundaryKind.Wall));
                    }
                    Queue(rooms);
                    }
                    stage = Run("09b-indoor-construction", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted);
                    while (stage.MoveNext()) yield return stage.Current;
                }
                if (!world.Facilities.TryGetSnapshot("first-public-light", out _))
                {
                    if (!world.Construction.SiteSnapshots.Any(site => site.Id == "first-public-light"))
                        Facility("first-public-light", "cave-torch", right + 1, publicY);
                    stage = Run("09c-indoor-light", () => world.Construction.SiteSnapshots.Count == 0, day, BuildingStarted);
                    while (stage.MoveNext()) yield return stage.Current;
                }
                foreach (var facility in new[] { "first-buffet", "first-smith", "first-tailor" })
                {
                    Assert.That(world.Facilities.TryGetSnapshot(facility, out var indoor), Is.True);
                    Assert.That(world.Rooms.TryGetRoom(indoor.Cell, out var room) && room.IsEnclosed, Is.True,
                        "Actual completed room must enclose " + facility);
                }
                report.WriteLine("PASS actual enclosed kitchen and workshops, outdoor grain field; no instant building placement.");
                // Completed builders now cover farming and logistics separately. Harvests
                // still need an actual carrier before the cook can use the grain.
                Assert.That(world.Residents.TrySetWorkPriority(people[0], ResidentWorkKinds.Cultivation, 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(people[0], ResidentWorkKinds.Cooking, 2), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Hauling, 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Cultivation, 2), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Cooking, 2), Is.True);
                report.WriteLine("PLAYER priorities: one farmer, one carrier, one cook after construction and crafting.");
                stage = Run("10-food-ready", () => cookedRations > 0 &&
                    world.Facilities.TryGetSnapshot("first-buffet", out var readyBuffet) && readyBuffet.Inventory.Count("food:grain-ration") >= 6,
                    day * 2, () => cookedRations > 0);
                while (stage.MoveNext()) yield return stage.Current;
                Assert.That(GrainHarvests(), Is.GreaterThan(0));
                Assert.That(cookedRations, Is.GreaterThan(0));
                var entrance = Enumerable.Range(0, world.Grid.Height)
                    .Select(row => new CellCoord(world.Grid.Width - 1, row))
                    .First(cell => world.Navigation.CanOccupy(cell, policy));
                if (world.Defense.RaidInProgress)
                {
                    // Open the resident route to the western forest before ordering its timber.
                    var westDoor = new BoundaryCoord(left, y, BoundaryAxis.Vertical);
                    if (world.Grid.GetBoundary(westDoor).Kind == BoundaryKind.Wall)
                        Queue(new[] { Edge(left, y, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor,
                            new DoorAdmission(DoorAdmissionMode.Residents)) });
                    if (!world.Facilities.TryGetSnapshot("first-prison", out _))
                        Facility("first-prison", "prison-workshop", left - 1, y);
                    stage = Run("11-guard-preparation", () => world.Construction.SiteSnapshots.Count == 0, day * 2, BuildingStarted);
                    while (stage.MoveNext()) yield return stage.Current;
                    var guards = people.Where(id => id != armed).ToArray();
                    var spears = new List<ItemInstanceView>();
                    bool SpearsMade()
                    {
                        spears.Clear(); world.IndividualItems.Collect(null, spears);
                        return spears.Count(item => item.Item == "equipment-item:weapon:spear") == 1;
                    }
                    if (!SpearsMade())
                    {
                    Request("wood", 2, stone.Cell);
                    Request("stone", 1, stone.Cell);
                    Assert.That(world.Facilities.TryRequestStock("first-smith", "wood", 2), Is.True);
                    Assert.That(world.Facilities.TryRequestStock("first-smith", "stone", 1), Is.True);
                    // Release material keep targets at other stores; the smith owns the current demand.
                    foreach (var item in new[] { "wood", "stone" })
                        Assert.That(world.Facilities.TryRequestStock(core, item, 0), Is.True);
                    Assert.That(world.Facilities.TryRequestStock("first-prison", "stone", 0), Is.True);
                    if (!world.Facilities.ReadProductionQueue("first-smith").Any(order => order.RecipeKey == "outfitting:spear"))
                        Assert.That(world.Facilities.TryQueueProduction("first-smith", "outfitting:spear", 1), Is.True);
                    Assert.That(world.Residents.TrySetWorkPriority(guards[0], ResidentWorkKinds.Production, 1), Is.True);
                    }
                    stage = Run("11-spear-production", SpearsMade, day * 2,
                        () => world.Facilities.TryGetSnapshot("first-smith", out var smith) && smith.Progress > 0);
                    while (stage.MoveNext()) yield return stage.Current;
                    var weapons = spears.Where(item => item.Item == "equipment-item:weapon:spear").ToArray();
                    var equipOffers = new List<CharacterOrderOffer>();
                    for (int index = 0; index < weapons.Length; index++)
                        if (!world.EquipmentQuery.ReadLoadout(guards[index]).Any(item => item.Instance == weapons[index].Id && item.Usable))
                        {
                            bool CanEquip()
                            {
                                world.CharacterOrderQuery.CollectOffers(guards[index], new OrderObject("individual", weapons[index].Id), equipOffers);
                                return equipOffers.Any(offer => offer.Allowed && offer.Target.Source == "equip" && offer.Target.Id == weapons[index].Id);
                            }
                            stage = Run("11-guard-unload", CanEquip, day);
                            while (stage.MoveNext()) yield return stage.Current;
                            Assert.That(world.CharacterOrderCommands.TryIssue(guards[index],
                                new OrderTarget("equip", weapons[index].Id), out var reason), Is.True, reason);
                        }
                    stage = Run("11-guard-equipment", () => world.EquipmentQuery.ReadLoadout(guards[0])
                        .Any(item => item.Usable && item.Definition.Id == "weapon:spear"), day);
                    while (stage.MoveNext()) yield return stage.Current;
                    foreach (var item in new[] { "wood", "stone" })
                        Assert.That(world.Facilities.TryRequestStock("first-smith", item, 0), Is.True);
                    stage = Run("11-guard-provisions", () => world.Facilities.TryGetSnapshot("first-buffet", out var provisions) &&
                        provisions.Inventory.Count("food:grain-ration") >= 6, day * 2,
                        () => world.Facilities.TryGetSnapshot("first-buffet", out var cooking) && cooking.Progress > 0);
                    while (stage.MoveNext()) yield return stage.Current;
                    stage = Run("11-scout-arrival", () => world.Defense.ActiveCount > 0, day);
                    while (stage.MoveNext()) yield return stage.Current;
                    Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
                    var scout = world.Defense.ReadInvader(0);
                    // Assemble the spear carrier and supporting defender before advancing.
                    int rallyX = left - 6;
                    foreach (var guard in guards)
                    {
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(guard, true, out var draftReason), Is.True, draftReason);
                        var rally = Enumerable.Range(0, world.Grid.Height).OrderBy(row => Math.Abs(row - y)).Select(row => new CellCoord(rallyX, row))
                            .First(cell => world.Navigation.CanOccupy(cell, policy));
                        Assert.That(world.CharacterOrderCommands.TryIssue(guard,
                            new OrderTarget("tactics", $"{rally.X}:{rally.Y}", "move"), out var moveReason), Is.True, moveReason);
                    }
                    stage = Run("11-rally", () => guards.All(id => world.Construction.Workforce.TryReadWorker(id, out var worker) && worker.Cell.X == rallyX), day);
                    while (stage.MoveNext()) yield return stage.Current;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(4, scout.Y + 2.5f, -10));
                    foreach (var guard in guards)
                    {
                        Assert.That(world.CharacterOrderCommands.TryIssue(guard,
                            new OrderTarget("tactics", scout.CharacterId, "attack"), out var attackReason), Is.True, attackReason);
                    }
                    stage = Run("11-scout-defense", () => world.Defense.ReadInvader(0).IsDowned, day * 2,
                        () => guards.Any(id => world.Construction.Workforce.TryReadWorker(id, out var guard) && guard.Cell.X < 3), captureSpeed: 1);
                    while (stage.MoveNext()) yield return stage.Current;
                    foreach (var guard in guards)
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(guard, false, out var draftReason), Is.True, draftReason);
                    Assert.That(world.TryCaptureInvader(scout.CharacterId, "first-prison", out var captureReason), Is.True, captureReason);
                    report.WriteLine("PASS first scout fought through normal directed attacks and captured with the existing custody command.");
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(stone.Cell.X + .5f, y + 2.5f, -10));
                }
                Assert.That(world.Shops.TryReopen(), Is.True, "Reopen only after actual raid resolution.");
                Assert.That(world.TryOpenPatronEntrance(entrance, 100, out var entranceError), Is.True, entranceError);
                bool visiting = false, enteredPrivate = false;
                long beforeRevenue = world.Shops.Revenue;
                stage = Run("12-hospitality", () => visiting && world.Shops.Revenue > beforeRevenue && residentCookedMeals > 0, day * 2,
                    () => world.Shops.Customers.Any(c => c.Cell.X < right + 2), () =>
                    {
                        foreach (var customer in world.Shops.Customers)
                        {
                            visiting |= customer.Cell.X >= publicLeft && customer.Cell.X < right + 3 && customer.Cell.Y >= y && customer.Cell.Y <= publicY;
                            enteredPrivate |= customer.Cell.X >= left && customer.Cell.X < divider && customer.Cell.Y == y;
                        }
                    }, captureSpeed: 1);
                while (stage.MoveNext()) yield return stage.Current;
                Assert.That(enteredPrivate, Is.False, "Guests entered resident-only room.");
                camera.orthographicSize = 9;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(stone.Cell.X + 3, y + 2.5f, -10));
                double operationBegin = GameSeconds();
                stage = Run("13-operating-life", () => GameSeconds() - operationBegin >= 56, day);
                while (stage.MoveNext()) yield return stage.Current;
                Assert.That(carried, Is.GreaterThan(0));
                stage = Run("14-armament", () => world.EquipmentQuery.ReadLoadout(armed).Any(item => item.Instance == craftedBow.Id && item.Usable), day);
                while (stage.MoveNext()) yield return stage.Current;
                stage = Run("15-first-warning", () => observedFirstWarning, day * 2);
                while (stage.MoveNext()) yield return stage.Current;
                Assert.That(observedFirstWarning, Is.True);
                report.WriteLine("PASS actual first raid issued after settlement preparation; single scout and preparation warning were observed before arrival.");
                var end = GridWorldPersistence.Capture(world);
                File.WriteAllText(EvidencePath("operating.json"), JsonUtility.ToJson(end, true));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(end, world, out var resumed, out var endError), Is.True, endError);
                Assert.That(resumed.Shops.Revenue, Is.EqualTo(world.Shops.Revenue));
                Assert.That(resumed.Grid.GetBoundary(new BoundaryCoord(divider, y, BoundaryAxis.Vertical)).Admission.Mode, Is.EqualTo(DoorAdmissionMode.Residents));
                foreach (var id in people)
                    foreach (var entry in world.Residents.GetRecentActivity(id)) report.WriteLine($"JOURNAL {id} {entry.KindId}: {entry.Description} count={entry.Count}");
                report.WriteLine($"PASS completed={completed}, bows={bows}, grainHarvests={GrainHarvests()}, observedCookedRationsAtLeast={cookedRations}, residentCookedMeals={residentCookedMeals}, revenue={world.Shops.Revenue-beforeRevenue}, guestsStayedPublic={!enteredPrivate}; final checkpoint restored.");
                Still("13-operating");
            }
            finally
            {
                host.SetSimulationSpeed(0); Unbind(); target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}

