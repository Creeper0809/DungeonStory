using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureCoreResearch()
        {
            const string core = "demo-dungeon-stone", upgrade = "research:core-iron", fragment = "item:ancient-core-fragment";
            const string foundation = "research:core-upgrade-foundation", cutter = "core-proof-stonecutter";
            var world = host.World; var camera = host.WorldCamera;
            string resumePath = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CORE_RESEARCH_RESUME");
            bool preparedInputs = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CORE_RESEARCH_INPUTS") == "prepared-supply";
            if (!string.IsNullOrEmpty(resumePath))
            {
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(resumePath)), world, out var resumed, out var resumeFailure), Is.True, resumeFailure);
                world = resumed; host.ReplaceWorld(world, host.Coordinates);
            }
            Assert.That(world.Facilities.TryGetSnapshot(core, out var stone), Is.True);
            var people = world.Construction.Workforce.WorkerSnapshots.Select(w => w.Id).Where(id => world.Residents.TryRead(id, out _)).ToArray();
            Assert.That(people.Length, Is.EqualTo(3));
            using var log = new StreamWriter(EvidencePath("core-research-play.txt")) { AutoFlush = true };
            using var trace = new StreamWriter(EvidencePath("core-research-frames.tsv")) { AutoFlush = true };
            trace.WriteLine("clip\tframe\trealtime\tgame\tproject\twork\tactive\tsubmitted\tbag");
            log.WriteLine("Actual Demo scene seed61429, original three residents; resume=" + resumePath);
            log.WriteLine(preparedInputs ? "Controlled material-supply fixture: SO-authored upgrade quantities are placed in one physical supply. Progress, hauling, consumption, needs and movement remain real. This run does not prove natural acquisition of the prepared materials." : "Public research/harvest/excavation/construction commands; no inventory, completion or actor-position injection.");
            log.WriteLine("Trade balance=" + world.Trade.Balance);
            camera.orthographicSize = 5.5f;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(stone.Cell.X + 1, stone.Cell.Y + 2.5f, -10));
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var point = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(stone.Cell.X + .5f, stone.Cell.Y + .5f, 0));
            Assert.That(host.Selection.TrySelect(point), Is.True);
            host.GetComponent<GridSandboxTools>().SendMessage("Apply", host.Selection.SelectedCell.Value, SendMessageOptions.RequireReceiver);
            for (int i = 0; i < 6; i++) yield return null;
            for (int i = 0; i < people.Length + 2 && host.GetComponent<GridSandboxTools>().SelectedFacilityId != core; i++)
            { Submit(root.Q<Button>("facility-next")); for (int j = 0; j < 3; j++) yield return null; }
            Assert.That(host.GetComponent<GridSandboxTools>().SelectedFacilityId, Is.EqualTo(core));
            Assert.That(root.Q("research-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CORE_RESEARCH") == "inspect")
            {
                Assert.That(root.Q<Button>("facility-upgrade").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                for (int i = 0; i < 8; i++) yield return null;
                Assert.That(world.Research.CurrentStage.Id, Is.EqualTo("stage:iron"));
                Assert.That(root.Q<Label>("selection-summary").text, Is.EqualTo("던전석"));
                Assert.That(root.Q<Label>("selection-facts").text, Does.Contain("Lv.2"));
                SaveDemoGame("core-iron-inspector.png");
                string researcher = world.Research.CompletionLog.Last().ResearcherId;
                Assert.That(world.Residents.GetRecentActivity(researcher).Where(e => e.Description.Contains("연구 완료 · 던전석 Lv.2 업그레이드 이용", StringComparison.Ordinal)).Sum(e => e.Count), Is.EqualTo(1));
                Assert.That(world.Construction.TryStart("core-proof-iron-kiln", "staffed-smelting-kiln", new CellCoord(stone.Cell.X - 20, stone.Cell.Y), 0, out var buildFailure), Is.True, buildFailure);
                host.SetSimulationSpeed(4);
                var build = Wait(() => world.Facilities.Contains("core-proof-iron-kiln"), 120, "newly unlocked iron kiln construction");
                while (build.MoveNext()) yield return build.Current;
                host.SetSimulationSpeed(0);
                SaveDemoGame("core-iron-kiln-built.png");
                RoundTrip("iron-kiln-built");
                Assert.That(world.Facilities.Contains("core-proof-iron-kiln"), Is.True);
                Assert.That(world.Residents.GetRecentActivity(researcher).Where(e => e.Description.Contains("연구 완료 · 던전석 Lv.2 업그레이드 이용", StringComparison.Ordinal)).Sum(e => e.Count), Is.EqualTo(1));
                log.WriteLine("PASS restored iron inspector, actual newly unlocked kiln construction, kiln checkpoint and exactly one upgrade activity record.");
                yield break;
            }
            Assert.That(world.Research.CurrentStage.Id, Is.EqualTo("stage:primitive"));
            DemoRunClick(root, "research-open");
            foreach (var frame in DemoRunFrames(5)) yield return frame;
            CheckStudyCatalog(root);
            SaveDemoGame("core-research-initial.png");
            DemoRunClick(root, "research-open");
            foreach (var id in people)
            {
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Harvesting, id == people[0] ? 2 : 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Hauling, id == people[0] ? 2 : 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Construction, id == people[0] ? 2 : 1), Is.True);
            }
            Assert.That(world.Residents.TrySetWorkPriority(people[0], ResidentWorkKinds.Research, 1), Is.True);
            var previousTarget = camera.targetTexture;
            var target = new RenderTexture(1280, 720, 24); target.Create();
            var pixels = new Texture2D(1280, 720, TextureFormat.RGBA32, false);
            byte[] bitmap = new byte[54 + 1280 * 720 * 4];
            using (var writer = new BinaryWriter(new MemoryStream(bitmap)))
            { writer.Write((ushort)0x4d42); writer.Write(bitmap.Length); writer.Write(0); writer.Write(54); writer.Write(40); writer.Write(1280); writer.Write(720); writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(0); writer.Write(1280 * 720 * 4); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0); }
            try
            {
                string[] foundations = { "shelter", "hearth", "trade", "defense", "archive" };
                foreach (string key in foundations)
                {
                    string project = "research:core-" + key;
                    if (world.Research.TryRead(project, out var existing) && existing.IsCompleted) { log.WriteLine("PRESERVED completed " + project); continue; }
                    if (!existing.IsQueued) Queue(project);
                    host.SetSimulationSpeed(4);
                    var wait = Wait(() => world.Research.TryRead(project, out var state) && state.IsActive, 90, "research arrival " + key);
                    while (wait.MoveNext()) yield return wait.Current;
                    if (key == "shelter")
                    { var clip = Clip("foundation", project, 8); while (clip.MoveNext()) yield return clip.Current; host.SetSimulationSpeed(4); }
                    wait = Wait(() => world.Research.TryRead(project, out var state) && state.IsCompleted, 120, "research completion " + key);
                    while (wait.MoveNext()) yield return wait.Current;
                    host.SetSimulationSpeed(0);
                    log.WriteLine("COMPLETE " + project + " game=" + world.Facilities.SimulatedSeconds);
                    if (key == "shelter")
                    {
                        // Real resources are gathered while later foundations are being researched.
                        foreach (string item in new[] { "wood", "stone" })
                        {
                            int ordered = 0;
                            foreach (var node in world.Construction.Ground.NodeSnapshots.Where(n => n.Item == item && !n.ExcavatesTerrain)
                                .OrderBy(n => Math.Abs(n.Cell.X - stone.Cell.X)))
                            {
                                if (!world.Construction.Ground.TryOrderHarvest(node.Cell, node.Units)) continue;
                                ordered += node.Units; log.WriteLine("HARVEST " + item + " " + node.Cell + " units=" + node.Units);
                                if (ordered >= 24) break;
                            }
                            Assert.That(ordered, Is.GreaterThan(0), "Actual source required: " + item);
                        }
                        foreach (var site in new[] {
                            (id: "core-proof-basin", definition: "washbasin", x: stone.Cell.X + 5),
                            (id: "core-proof-toilet", definition: "toilet", x: stone.Cell.X + 10),
                            (id: "core-proof-storage", definition: "demo-start-storage", x: stone.Cell.X + 15),
                            (id: "core-proof-bed1", definition: "bed", x: stone.Cell.X - 5),
                            (id: "core-proof-bed2", definition: "bed", x: stone.Cell.X - 10),
                            (id: "core-proof-bed3", definition: "bed", x: stone.Cell.X - 15) })
                        {
                            Assert.That(world.Construction.TryStart(site.id, site.definition, new CellCoord(site.x, stone.Cell.Y), 0, out var why), Is.True, why);
                            log.WriteLine("BUILD " + site.id + " " + site.definition);
                        }
                    }
                    if (key == "hearth") RoundTrip("foundations");
                }
                Assert.That(world.Facilities.IsConstructionUnlocked("research-bench"), Is.True);
                var built = Wait(() => world.Facilities.Contains("core-proof-storage") && world.Facilities.Contains("core-proof-basin") && world.Facilities.Contains("core-proof-toilet"), 120, "basic services construction");
                host.SetSimulationSpeed(4); while (built.MoveNext()) yield return built.Current; host.SetSimulationSpeed(0);
                Assert.That(world.Facilities.IsConstructionUnlocked("stonecutter"), Is.True);
                Assert.That(world.Research.Projects.Single(p => p.Id == foundation).RequiredWork, Is.EqualTo(1050));
                Assert.That(world.Research.Projects.Single(p => p.Id == upgrade).RequiredWork, Is.EqualTo(30));
                var upgradeMaterials = world.Research.Projects.Single(p => p.Id == upgrade).Materials;
                Assert.That(upgradeMaterials.Single(m => m.Item == "dressed-stone").Units, Is.EqualTo(24));
                Assert.That(upgradeMaterials.Any(m => m.Item == "stone"), Is.False);
                if (!world.Research.TryRead(foundation, out var priorFoundation) || !priorFoundation.IsCompleted)
                    Assert.That(world.Research.TryUpgradeAt(upgrade, core, out _), Is.False,
                        "Five foundations cannot bypass the upgrade-foundation research.");
                if (!preparedInputs)
                {
                    // This branch gathers and processes real finite material; the prepared branch below
                    // instead supplies the exact authored upgrade material and makes no acquisition claim.
                    OrderSurface("wood", 6 + upgradeMaterials.Where(m => m.Item == "wood").Sum(m => m.Units));
                    OrderSurface("stone", 28);
                    if (!world.Facilities.Contains(cutter) && !world.Construction.SiteSnapshots.Any(s => s.Id == cutter))
                    {
                        int firstX = Math.Max(0, stone.Cell.X - 32);
                        var plot = Enumerable.Range(firstX, Math.Min(world.Grid.Width, stone.Cell.X + 33) - firstX)
                            .Select(x => new CellCoord(x, stone.Cell.Y)).OrderBy(c => Math.Abs(c.X - stone.Cell.X))
                            .First(c => world.Construction.CanStart(cutter, "stonecutter", c, 0, out _));
                        Assert.That(world.Construction.TryStart(cutter, "stonecutter", plot, 0, out var why), Is.True, why);
                        log.WriteLine("BUILD " + cutter + " " + plot);
                    }
                    host.SetSimulationSpeed(4);
                    var construction = Wait(() => world.Facilities.Contains(cutter), 180, "real stonecutter construction");
                    while (construction.MoveNext()) yield return construction.Current;
                    host.SetSimulationSpeed(0);
                    Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Production, 1), Is.True);
                    Assert.That(world.Facilities.TryQueueProduction(cutter, "cut-stone", 24), Is.True);
                    host.SetSimulationSpeed(4);
                    var production = Wait(() => Owned("dressed-stone") >= 24, 180, "actual dressed-stone production");
                    while (production.MoveNext()) yield return production.Current;
                    host.SetSimulationSpeed(0);
                    log.WriteLine("PRODUCED dressed-stone=24 through actual cut-stone orders");
                    RoundTrip("dressed-stone-produced");
                }
                if (!world.Research.TryRead(foundation, out var foundationState) || !foundationState.IsCompleted)
                {
                    if (!foundationState.IsQueued) Queue(foundation);
                    host.SetSimulationSpeed(4);
                    // 1050 work at 4x with a 50% active-work allowance, plus station arrival.
                    double budget = world.Research.Projects.Single(p => p.Id == foundation).RequiredWork / (4 * .5) + 90;
                    var preparation = Wait(() => world.Research.TryRead(foundation, out var state) && state.IsCompleted,
                        budget, "upgrade foundation research");
                    while (preparation.MoveNext()) yield return preparation.Current;
                    host.SetSimulationSpeed(0);
                    RoundTrip("upgrade-foundation-complete");
                }
                Assert.That(world.Facilities.IsConstructionUnlocked("staffed-smelting-kiln"), Is.False);
                Assert.That(world.Research.TryQueueAt("research:field-medicine", core, out _), Is.False);
                Queue(upgrade);
                Assert.That(world.Research.TryRead(upgrade, out var preparing) && !preparing.MaterialSubmitted, Is.True);
                SaveDemoGame("core-upgrade-materials.png");
                RoundTrip("upgrade-preparation");

                // A finite underground resource selected from the actual generated Demo map.
                var fragments = world.Construction.Ground.NodeSnapshots.Where(n => n.Item == fragment && n.Cell.Y < stone.Cell.Y).ToArray();
                Assert.That(fragments, Is.Not.Empty, "Generated caves must contain an actual core-fragment source.");
                if (preparedInputs)
                {
                    Assert.That(world.Construction.Ground.NodeSnapshots.Any(n => n.Item == "ore"), Is.True, "The generated Demo also contains natural iron ore.");
                    Assert.That(world.Construction.TryAddSupply("core-proof-upgrade-inputs", new CellCoord(stone.Cell.X + 3, stone.Cell.Y), 64, out var supplyFailure), Is.True, supplyFailure);
                    foreach (var input in world.Research.Projects.Single(p => p.Id == upgrade).Materials)
                    {
                        Assert.That(world.Construction.TryDepositSupply("core-proof-upgrade-inputs", input.Item, input.Units), Is.True);
                        log.WriteLine("CONTROLLED INPUT " + input.Item + "=" + input.Units);
                    }
                }
                else
                {
                var selected = fragments.OrderBy(n => Math.Min(Math.Abs(n.Cell.X - (stone.Cell.Y - n.Cell.Y) - stone.Cell.X), Math.Abs(n.Cell.X + (stone.Cell.Y - n.Cell.Y) - stone.Cell.X))).First();
                RequestRamp(selected.Cell);
                var ores = world.Construction.Ground.NodeSnapshots.Where(n => n.Item == "ore")
                    .OrderBy(n => Math.Abs(n.Cell.X - stone.Cell.X) + Math.Abs(n.Cell.Y - stone.Cell.Y)).ToArray();
                Assert.That(ores, Is.Not.Empty, "Native iron ore deposits must be present.");
                int oreOrdered = 0;
                foreach (var ore in ores)
                {
                    RequestRamp(ore.Cell);
                    if (!ore.ExcavatesTerrain) Assert.That(world.Construction.Ground.TryOrderHarvest(ore.Cell, ore.Units), Is.True);
                    oreOrdered += ore.Units;
                    log.WriteLine("ORE " + ore.Cell + " units=" + ore.Units);
                    if (oreOrdered >= 8) break;
                }
                Assert.That(world.Construction.Ground.TryOrderHarvest(selected.Cell, selected.Units), Is.True);
                log.WriteLine("FRAGMENT actual node=" + selected.Cell);
                }
                bool savedCarry = false, filmedHaul = false;
                host.SetSimulationSpeed(4);
                double began = Time.realtimeSinceStartupAsDouble;
                while (!Submitted() && Time.realtimeSinceStartupAsDouble - began < 360)
                {
                    if (world.Facilities.Contains("core-proof-basin") && world.Facilities.RequestedStock("core-proof-basin", "drinking-water") == 0)
                        Assert.That(world.Facilities.TryRequestStock("core-proof-basin", "drinking-water", 4), Is.True);
                    yield return null;
                    bool carrying = world.Construction.Workforce.WorkerSnapshots.Any(w => w.Bag.Count(fragment) > 0);
                    if (!carrying) continue;
                    if (!savedCarry) { host.SetSimulationSpeed(0); RoundTrip("fragment-carrying"); savedCarry = true; }
                    if (!filmedHaul)
                    {
                        var carrier = world.Construction.Workforce.WorkerSnapshots.First(w => w.Bag.Count(fragment) > 0);
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(carrier.Cell.X, carrier.Cell.Y + 2, -10));
                        var clip = Clip("material-haul", upgrade, 8); while (clip.MoveNext()) yield return clip.Current;
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(stone.Cell.X + 1, stone.Cell.Y + 2.5f, -10));
                        filmedHaul = true; host.SetSimulationSpeed(4);
                    }
                }
                Assert.That(Submitted(), Is.True, "Actual gathered materials must all arrive at the core. See worker trace.");
                Assert.That(savedCarry && filmedHaul, Is.True);
                host.SetSimulationSpeed(0); RoundTrip("submitted-upgrade");
                Assert.That(world.Research.TryCancelUpgrade(upgrade, core, out _), Is.True);
                host.SetSimulationSpeed(1); for (int i = 0; i < 30; i++) yield return null; host.SetSimulationSpeed(0);
                RoundTrip("submitted-cancelled"); Queue(upgrade);
                Assert.That(Submitted(), Is.True, "Requeue must retain the paid materials.");
                host.SetSimulationSpeed(1);
                var working = Wait(() => world.Research.TryRead(upgrade, out var state) && state.IsActive, 60, "upgrade resumes");
                while (working.MoveNext()) yield return working.Current;
                var upgradeClip = Clip("iron-upgrade", upgrade, 10); while (upgradeClip.MoveNext()) yield return upgradeClip.Current;
                host.SetSimulationSpeed(4);
                var finish = Wait(() => world.Research.CurrentStage.Id == "stage:iron", 180, "iron completion");
                while (finish.MoveNext()) yield return finish.Current;
                host.SetSimulationSpeed(0);
                Assert.That(world.Facilities.IsConstructionUnlocked("staffed-smelting-kiln"), Is.True);
                Assert.That(world.Research.CompletionLog.Count, Is.EqualTo(7));
                RoundTrip("iron-complete");
                Assert.That(world.Research.CurrentStage.Id, Is.EqualTo("stage:iron"));
                Assert.That(world.Research.CompletionLog.Count, Is.EqualTo(7));
                SaveDemoGame("core-iron-complete.png");
                foreach (string person in people)
                    foreach (var entry in world.Residents.GetRecentActivity(person)) log.WriteLine($"JOURNAL {person} {entry.KindId} {entry.Description} count={entry.Count}");
                log.WriteLine("PASS five foundations plus upgrade foundation; inputMode=" + (preparedInputs ? "prepared physical upgrade materials" : "actual gathering and dressed-stone production") + "; carrying/preparation/submitted/cancelled/completed JSON, no second submission, seven unique completions and iron construction unlock.");
            }
            finally
            { host.SetSimulationSpeed(0); camera.targetTexture = previousTarget; target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels); }

            int Owned(string item) => world.Facilities.Snapshots.Sum(f => f.Inventory.Count(item)) +
                world.Construction.SupplySnapshots.Where(s => s.IsStockpile).Sum(s => s.Inventory.Count(item)) +
                world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(item)) +
                world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(item));
            void OrderSurface(string item, int needed)
            {
                int secured = Owned(item);
                foreach (var node in world.Construction.Ground.NodeSnapshots.Where(n => n.Item == item && !n.ExcavatesTerrain)
                    .OrderBy(n => Math.Abs(n.Cell.X - stone.Cell.X)))
                {
                    secured += node.OrderedUnits;
                    if (secured >= needed) continue;
                    int units = Math.Min(node.Units - node.OrderedUnits, needed - secured);
                    if (units <= 0 || !world.Construction.Ground.TryOrderHarvest(node.Cell, node.OrderedUnits + units)) continue;
                    secured += units;
                    log.WriteLine("HARVEST stonecutter input " + item + " " + node.Cell + " units=" + units);
                }
                Assert.That(secured, Is.GreaterThanOrEqualTo(needed), "Generated surface input required: " + item);
            }
            void RequestRamp(CellCoord destination)
            {
                int depth = stone.Cell.Y - destination.Y;
                int direction = Math.Abs(destination.X - depth - stone.Cell.X) <= Math.Abs(destination.X + depth - stone.Cell.X) ? 1 : -1;
                int startX = destination.X - direction * depth;
                for (int step = 1; step <= depth; step++)
                for (int y = stone.Cell.Y - step; y < stone.Cell.Y - step + 3; y++)
                {
                    var cell = new CellCoord(startX + direction * step, y);
                    if (world.Grid.TryGetCell(cell, out var terrain) && terrain.Area == CellArea.Blocked)
                        Assert.That(world.Construction.Ground.TryRequestExcavationPlan(cell), Is.True, "Excavation request " + cell);
                }
                log.WriteLine("RAMP to=" + destination + " start=" + startX + "," + stone.Cell.Y + " depth=" + depth);
            }
            bool Submitted() => world.Research.TryRead(upgrade, out var state) && state.MaterialSubmitted;
            void Queue(string id)
            {
                if (id == upgrade)
                    Assert.That(world.Research.TryUpgradeAt(id, core, out var failure), Is.True, failure);
                else
                {
                    Assert.That(world.Research.TryQueueAt(id, core, out var reason), Is.True, reason);
                }
                log.WriteLine("QUEUE " + id + " game=" + world.Facilities.SimulatedSeconds);
            }
            void RoundTrip(string name)
            {
                string json = JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
                File.WriteAllText(EvidencePath(name + ".json"), json);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json), world, out var restored, out var reason), Is.True, reason);
                world = restored; host.ReplaceWorld(world, host.Coordinates);
                log.WriteLine("RESTORED " + name + " completion=" + world.Research.CompletionLog.Count);
            }
            IEnumerator Wait(Func<bool> ready, double seconds, string phase)
            {
                double start = Time.realtimeSinceStartupAsDouble, next = start + 10;
                while (!ready() && Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    if (Time.realtimeSinceStartupAsDouble >= next)
                    {
                        log.WriteLine("WAIT " + phase + " localGame=" + world.Facilities.SimulatedSeconds);
                        foreach (string queued in world.Research.Queue)
                            if (world.Research.TryRead(queued, out var research))
                                log.WriteLine($"RESEARCH {queued} {research.Work}/{research.RequiredWork} active={research.IsActive} submitted={research.MaterialSubmitted}");
                        foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                            if (world.Residents.TryRead(worker.Id, out var resident))
                                log.WriteLine($"RESIDENT {worker.Id} {worker.Cell} {worker.Stage} activity={resident.ActivityId} action={resident.Action} target={resident.TargetId} evacuating={resident.Evacuating} mood={resident.Mood} care={resident.SelfCareStatus}");
                        next += 10;
                    }
                    yield return null;
                }
                if (!ready())
                {
                    File.WriteAllText(EvidencePath("failed-world.json"), JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                    SaveDemoGame("failed-world.png");
                }
                if (!ready()) foreach (var worker in world.Construction.Workforce.WorkerSnapshots) log.WriteLine("STALLED " + phase + " " + worker.Id + " " + worker.Cell + " " + worker.Stage);
                Assert.That(ready(), Is.True, phase);
            }
            IEnumerator Clip(string name, string project, double seconds)
            {
                string folder = EvidencePath(name + "-frames"); Directory.CreateDirectory(folder);
                host.SetSimulationSpeed(1);
                double start = Time.realtimeSinceStartupAsDouble, next = start; int frame = 0;
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    if (Time.realtimeSinceStartupAsDouble < next) { yield return null; continue; }
                    camera.targetTexture = target;
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera, new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = target });
                    var active = RenderTexture.active;
                    try { RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); pixels.Apply(); }
                    finally { RenderTexture.active = active; camera.targetTexture = previousTarget; }
                    var data = pixels.GetRawTextureData<byte>();
                    for (int i = 0; i < data.Length; i += 4) { bitmap[54 + i] = data[i + 2]; bitmap[55 + i] = data[i + 1]; bitmap[56 + i] = data[i]; bitmap[57 + i] = 255; }
                    File.WriteAllBytes(Path.Combine(folder, frame.ToString("D5") + ".bmp"), bitmap);
                    world.Research.TryRead(project, out var state);
                    trace.WriteLine($"{name}\t{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}\t{project}\t{state.Work:R}\t{state.IsActive}\t{state.MaterialSubmitted}\t{world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.CountedTotal)}");
                    frame++; next = start + frame * .05;
                    yield return null;
                }
                log.WriteLine("CLIP " + name + " frames=" + frame + " seconds=" + (Time.realtimeSinceStartupAsDouble - start));
            }
            void Submit(Button button)
            { Assert.That(button.enabledInHierarchy, Is.True); using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit); }
        }
    }
}
