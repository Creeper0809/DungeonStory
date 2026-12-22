using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void StockHuntingTrip(GridWorld world, bool swimming)
        {
            var store = world.Facilities.Snapshots.First(f => f.Id == "demo-dungeon-stone");
            if (swimming)
                Assert.That(world.Facilities.TryDepositItem(store.Id, "tool:line-harpoon", 1), Is.True, "Supply one real tether");
            else
            {
                Assert.That(world.TryCreateIndividualItemForSetup(store.Id, "equipment-item:weapon:shortbow", out _), Is.True, "Supply one physical bow");
                Assert.That(world.Facilities.TryDepositItem(store.Id, "ammo:arrow", 6), Is.True, "Supply six real arrows");
            }
        }

        private static void VerifyWildlifeEncounters(DemoScenarioSO scenario, TextWriter log)
        {
            var draft = scenario.CreateDraft(61429);
            Assert.That(draft.TryChooseSettlement(draft.Region.Home, out var why), Is.True, why);
            var world = scenario.CreateWorld(draft, out var inputs);
            world.Tick(.2, inputs);
            var ground = world.Construction.Ground;
            var people = world.Construction.Workforce.WorkerSnapshots.Where(w => world.Residents.TryRead(w.Id, out _)).ToArray();
            double Health()
            {
                double total = 0;
                foreach (var person in people)
                    for (int i = 0; i < world.Bodies.GetPartCount(person.Id); i++)
                    {
                        Assert.That(world.Bodies.TryReadPart(person.Id, i, out var part), Is.True);
                        total += part.Health;
                    }
                return total;
            }

            // Crowded starting ground. No attack or weapon command. Damage must come from the boar's response.
            var centre = people[0].Cell;
            Assert.That(ground.TryAddNode(centre, "surface:boar", 3), Is.True);
            Assert.That(ground.TryReadWildlifeAt(centre, out var boar), Is.True);
            long boarId = boar.Wildlife.Id;
            var left = new CellCoord(centre.X - 1, centre.Y);
            var right = new CellCoord(centre.X + 1, centre.Y);
            foreach (var cell in new[]{left, right})
                Assert.That(ground.TryAddNode(cell, "surface:rabbit", 1), Is.True);
            Assert.That(ground.TryReadWildlifeAt(left, out var rabbit), Is.True);
            long rabbitId = rabbit.Wildlife.Id;
            Assert.That(ground.TryOrderHunt(rabbitId), Is.True);
            double initial = Health();
            bool warned = false, charged = false, recovered = false, ran = false;
            int wounds = 0;
            double last = initial;
            for (int i = 0; i < 80; i++)
            {
                world.Tick(.05, inputs);
                Assert.That(ground.TryReadWildlife(boarId, out boar), Is.True);
                Assert.That(ground.TryReadWildlife(rabbitId, out rabbit), Is.True);
                Assert.That(rabbit.Wildlife.Hunter, Is.Null, "No bow at start");
                if (i % 5 == 0) log.WriteLine($"boar t={i*.05:F2} {boar.Cell} {boar.Wildlife.Mood} rabbit={rabbit.Cell} resident={world.Construction.Workforce.WorkerSnapshots.First(w=>w.Id==people[0].Id).Cell}");
                warned |= boar.Wildlife.Mood == WildlifeMood.Threat;
                charged |= boar.Wildlife.Mood == WildlifeMood.Charge;
                recovered |= boar.Wildlife.Mood == WildlifeMood.Recover;
                ran |= rabbit.Cell != left && rabbit.Wildlife.Mood == WildlifeMood.Flee;
                double health = Health();
                if (health < last - .001) wounds++;
                last = health;
            }
            log.WriteLine($"Encounter: start={centre} warned={warned} charged={charged} recovered={recovered} wounds={wounds} health={initial:F3} -> {last:F3} rabbit ran={ran} now={rabbit.Cell} reason={rabbit.Wildlife.Reason}");
            Assert.That(warned && charged && recovered, Is.True);
            Assert.That(wounds, Is.EqualTo(1));
            Assert.That(ran, Is.True);
            Assert.That(ground.TryCancelHunt(rabbitId), Is.True);
            Assert.That(ground.TryReadWildlife(rabbitId, out rabbit) && rabbit.OrderedUnits == 0, Is.True);
            log.WriteLine("PASS cornered boar telegraphs, charges, injures once, recovers. Unarmed rabbit order remains attached through flight and cancels.");
        }

        // Continuous 50 ms world steps. Only inactive waiting is omitted from the exported sequence.
        // Capture has no access to wildlife damage, hit rolls, movement or completion state.
        private static IEnumerator CaptureHunting(DemoScenarioSO scenario, TextWriter log)
        {
            host.SetSimulationSpeed(0);
            VerifyHuntingSupply(scenario, log);
            VerifyWildlifeEncounters(scenario, log);
            foreach (bool swimming in new[] { false, true })
            {
                GridWorld candidate = null;
                GroundNodeSnapshot target = default;
                int selectedSeed = 0;
                for (int seed = 61429; seed < 61469 && candidate == null; seed++)
                {
                    var draft = scenario.CreateDraft(seed);
                    Assert.That(draft.TryChooseSettlement(draft.Region.Home, out var why), Is.True, why);
                    var trial = scenario.CreateWorld(draft, out var inputs);
                    trial.Tick(.2, inputs);
                    var crew = trial.Construction.Workforce.WorkerSnapshots.Where(w => trial.Residents.TryRead(w.Id, out _)).ToArray();
                    foreach (var node in trial.Construction.Ground.NodeSnapshots
                        .Where(n => n.Wildlife.Id > 0 && n.Swims == swimming && (swimming || n.DefinitionId == "surface:deer"))
                        .OrderBy(n => Math.Abs(n.Cell.X - crew[0].Cell.X)))
                    {
                        if (!trial.Exploration.IsWorkAllowed(node.Cell) || trial.Exploration.Read(node.Cell) != DungeonStory.World.Exploration.CellKnowledge.Visible)
                        { log.WriteLine($"hunt candidate seed={seed} id={node.Wildlife.Id} {node.Cell}: not visible/work allowed"); continue; }
                        if (swimming)
                        {
                            double column = trial.Liquids.DepthAt(node.Cell) * .5;
                            for (int dy = 1; dy <= 2; dy++)
                            {
                                var above = new CellCoord(node.Cell.X, node.Cell.Y + dy);
                                if (!trial.Grid.TryGetCell(above, out _) || trial.Liquids.DepthAt(above) <= 0) break;
                                column += trial.Liquids.DepthAt(above);
                            }
                            if (column > 1.5)
                            { log.WriteLine($"hunt candidate seed={seed} id={node.Wildlife.Id} {node.Cell}: fish depth={column:F2}, beyond harpoon depth"); continue; }
                        }
                        WorkArea area = node.Cell;
                        if (swimming) area = area.WithUpperSideApproaches(requireIntermediateSupport: false);
                        area = area.WithBodyHeightSideApproaches();
                        bool reachable = crew.Any(person =>
                        {
                            var policy = new TraversalPolicy(canSwim: false, standingHeightCells: 2).ForResident(person.Id);
                            return trial.Navigation.TryFindNearestPosition(person.Cell, policy,
                                at => area.CanInteract(trial.Navigation, policy, at), out _);
                        });
                        if (!reachable)
                        { log.WriteLine($"hunt candidate seed={seed} id={node.Wildlife.Id} {node.Cell}: no dry resident approach"); continue; }
                        candidate = trial; target = node; selectedSeed = seed;
                        break;
                    }
                    // Give the Editor a frame between candidate worlds, without advancing the photographed host.
                    if (candidate == null) yield return null;
                }
                Assert.That(candidate, Is.Not.Null, $"No reachable {(swimming ? "fish" : "deer")} in the capture seeds");
                StockHuntingTrip(candidate, swimming);
                foreach (var person in candidate.Construction.Workforce.WorkerSnapshots)
                {
                    if (!candidate.Residents.TryRead(person.Id, out _)) continue;
                    Assert.That(candidate.Residents.TrySetSchedule(person.Id, 0, 24, ResidentScheduleSlot.Work), Is.True);
                    Assert.That(candidate.Residents.TrySetWorkPriority(person.Id, ResidentWorkKinds.Harvesting, 0), Is.True);
                    Assert.That(candidate.Residents.TrySetWorkPriority(person.Id, ResidentWorkKinds.Hunting, 1), Is.True);
                    Assert.That(candidate.Residents.TrySetWorkPriority(person.Id, ResidentWorkKinds.Butchery, 0), Is.True);
                    Assert.That(candidate.Residents.TrySetWorkPriority(person.Id, ResidentWorkKinds.Hauling, 2), Is.True);
                }
                var tools = host.GetComponent<GridSandboxTools>();
                var scene = tools.CaptureCheckpoint();
                scene.world = GridWorldPersistence.CaptureForSceneReload(candidate);
                scene.speed = 0;
                tools.PrepareCheckpoint(scene, scenario, out _)();
                var world = host.World;
                var ground = world.Construction.Ground;
                var people = world.Construction.Workforce.WorkerSnapshots.Where(w => world.Residents.TryRead(w.Id, out _)).Select(w => w.Id).ToArray();
                int SuccessRecords() => people.Sum(id => world.Residents.GetRecentActivity(id)
                    .Where(row => row.Description.Contains(target.Item, StringComparison.Ordinal)).Sum(row => row.Count));
                int recordsBefore = SuccessRecords();
                string carriedItem = swimming ? "tool:line-harpoon" : "ammo:arrow";
                int SupplyCount(GridWorld current) =>
                    current.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(carriedItem)) +
                    current.Facilities.Snapshots.Sum(f => f.Inventory.Count(carriedItem)) +
                    current.Construction.Ground.PileSnapshots.Where(p => p.Item == carriedItem).Sum(p => p.Inventory.Count(carriedItem));
                int beforeSupply = SupplyCount(world), released = 0;
                long targetId = target.Wildlife.Id;
                string prefix = swimming ? "hunt-fish" : "hunt-deer";
                log.WriteLine($"HUNT CAPTURE {prefix} seed={selectedSeed} id={targetId} cell={target.Cell} item={target.Item} units={target.Units} step=.05 fps=20");
                Assert.That(ground.TryOrderHunt(targetId), Is.True);
                Assert.That(ground.TryOrderHunt(targetId), Is.False);
                Assert.That(ground.TryCancelHunt(targetId), Is.True);
                Assert.That(ground.TryOrderHunt(targetId), Is.True);
                var camera = host.WorldCamera;
                var previous = camera.targetTexture;
                camera.orthographicSize = 3.2f;
                const int margin = 22;
                var history = new RenderTexture[margin];
                var stream = new RenderTexture(960, 540, 24) { filterMode = FilterMode.Point };
                stream.Create();
                for (int i = 0; i < margin; i++)
                {
                    history[i] = new RenderTexture(960, 540, 0) { filterMode = FilterMode.Point };
                    history[i].Create();
                }
                int frames = 0, cursor = 0, buffered = 0, tail = 0;
                bool capturing = false, completed = false;
                int releasedSteps = 0;
                var phases = new HashSet<HuntPhase>();
                var checkpoints = new List<(HuntPhase phase, string json)>();
                HuntPhase lastPhase = HuntPhase.None;
                WildlifeMood lastMood = WildlifeMood.Calm;
                string hunter = null, butcher = null;
                double hunterPractice = 0, cookingPractice = 0;
                double Practice(string id, string skill)
                {
                    Assert.That(world.TryReadProficiency(id, skill, out double xp), Is.True, skill);
                    return xp;
                }
                Vector2 lastCenter = new(target.Cell.X + .5f, target.Cell.Y + .5f);
                try
                {
                    camera.targetTexture = stream;
                    for (int step = 0; step < 5000; step++)
                    {
                        world.Tick(.05, host.EnvironmentInputs);
                        bool exists = ground.TryReadWildlife(targetId, out var node);
                        var state = node.Wildlife;
                        if (exists)
                        {
                            if (state.Mood != WildlifeMood.Dead && state.Hunter != null && hunter != state.Hunter)
                            {
                                hunter = state.Hunter;
                                hunterPractice = Practice(hunter, "proficiency:ranged-combat");
                            }
                            if (state.Mood == WildlifeMood.Dead && butcher == null)
                            {
                                Assert.That(state.Hunter, Is.Null, "The kill must release the hunter before dressing.");
                                Assert.That(node.OrderedUnits, Is.Positive);
                                butcher = people.First(id => id != hunter);
                                cookingPractice = Practice(butcher, "proficiency:food-production");
                                Assert.That(world.Residents.TrySetWorkPriority(butcher, ResidentWorkKinds.Hunting, 0), Is.True);
                                Assert.That(world.Residents.TrySetWorkPriority(butcher, ResidentWorkKinds.Butchery, 1), Is.True);
                            }
                            if (state.Phase == HuntPhase.Dress)
                                Assert.That(state.Hunter, Is.EqualTo(butcher), "Only the assigned butcher can dress the carcass.");
                            if (state.Phase != lastPhase || state.Mood != lastMood)
                            {
                                log.WriteLine($"{prefix} t={world.Facilities.SimulatedSeconds:F2} phase={state.Phase} mood={state.Mood} health={state.Health:F2} cell={node.Cell} hunter={state.Hunter} reason={state.Reason} hit={state.Hit}");
                                if (state.Phase != lastPhase && state.Phase == HuntPhase.Flight) released++;
                                lastPhase = state.Phase; lastMood = state.Mood;
                            }
                            Vector2 subject = new(node.Cell.X + .5f, node.Cell.Y + .5f);
                            Vector2 actor = subject;
                            if (state.Hunter != null && world.Construction.Workforce.TryReadWorker(state.Hunter, out var worker))
                                actor = new Vector2(worker.Cell.X + .5f, worker.Cell.Y + .5f);
                            lastCenter = Vector2.Lerp(lastCenter, Vector2.Lerp(subject, actor, .5f), .11f);
                            // Keep the entire real flight and shoreline in view, with consistent source pixels.
                            camera.orthographicSize = Mathf.Lerp(camera.orthographicSize, Mathf.Clamp(2.15f + Mathf.Abs(subject.x - actor.x) * .225f, 2.6f, 5.8f), .08f);
                        }
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(lastCenter.x, lastCenter.y + .45f, -10));
                        yield return null;
                        UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                            new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = stream });
                        bool active = exists && state.Phase is HuntPhase.Aim or HuntPhase.Flight or HuntPhase.Reel or HuntPhase.Dress;
                        if (active)
                        {
                            if (phases.Add(state.Phase))
                                checkpoints.Add((state.Phase, JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world))));
                            if (!capturing)
                            {
                                log.WriteLine($"{prefix} segment starts at t={world.Facilities.SimulatedSeconds:F2}, pre-roll={buffered} frames, output={frames}");
                                for (int i = 0; i < buffered; i++)
                                    WriteDemoTexture(history[(cursor - buffered + i + margin) % margin], $"{prefix}-{frames++:0000}.png");
                                buffered = 0;
                            }
                            capturing = true; tail = margin;
                        }
                        if (capturing)
                        {
                            WriteDemoTexture(stream, $"{prefix}-{frames++:0000}.png");
                            if (!active && --tail <= 0) { capturing = false; buffered = 0; }
                        }
                        else
                        {
                            Graphics.Blit(stream, history[cursor]);
                            cursor = (cursor + 1) % margin;
                            buffered = Math.Min(margin, buffered + 1);
                        }
                        if (!exists && SuccessRecords() > recordsBefore)
                        {
                            completed = true;
                            if (!capturing) break;
                        }
                        if (completed && !capturing) break;
                        if (exists && state.Hunter == null && node.OrderedUnits == 0 && !completed)
                        {
                            if (++releasedSteps >= margin)
                            {
                                log.WriteLine($"{prefix} ended without success: mood={state.Mood}, health={state.Health:F2}, reason={state.Reason}");
                                break;
                            }
                        }
                        else releasedSteps = 0;
                        if (step % 100 == 99)
                            log.WriteLine($"{prefix} waiting t={world.Facilities.SimulatedSeconds:F1} frames={frames} records={SuccessRecords() - recordsBefore} at={node.Cell} hunter={state.Hunter} phase={state.Phase} reason={state.Reason}");
                    }
                    foreach (string id in people)
                    {
                        if (!world.Construction.Workforce.TryReadWorker(id, out var worker) || !world.Residents.TryRead(id, out var resident)) continue;
                        log.WriteLine($"{prefix} worker={id} cell={worker.Cell} stage={worker.Stage} action={resident.Action}");
                    }
                    log.WriteLine($"{prefix} RESULT completed={completed} records={SuccessRecords() - recordsBefore} frames={frames} phases={string.Join(",", phases)} hunter={hunter}");
                    Assert.That(completed, Is.True, prefix + " did not reach a real successful completion");
                    Assert.That(SuccessRecords() - recordsBefore, Is.EqualTo(1), "Exactly one successful hunt record");
                    Assert.That(Practice(hunter, "proficiency:ranged-combat"), Is.GreaterThan(hunterPractice));
                    if (!swimming)
                    {
                        Assert.That(butcher, Is.Not.EqualTo(hunter));
                        Assert.That(Practice(butcher, "proficiency:food-production"), Is.GreaterThan(cookingPractice));
                    }
                    Assert.That(phases, Does.Contain(HuntPhase.Aim));
                    Assert.That(phases, Does.Contain(HuntPhase.Flight));
                    Assert.That(phases, Does.Contain(swimming ? HuntPhase.Reel : HuntPhase.Dress));
                    Assert.That(SupplyCount(world), Is.EqualTo(beforeSupply - (swimming ? 0 : released)), "Physical ammunition / tether after landing");
                    log.WriteLine($"PASS {prefix} shots={released} {carriedItem} {beforeSupply} -> {SupplyCount(world)}");
                    foreach (var checkpoint in checkpoints)
                    {
                        var saved = JsonUtility.FromJson<GridWorldSaveData>(checkpoint.json);
                        foreach (var person in saved.construction.workers.Where(person => person.fieldPack || person.borrowedBow))
                            log.WriteLine($"restore {checkpoint.phase} {person.id} {person.stage} at={person.groundCell.Coordinate} food={person.fieldPack} bow={person.borrowedBow} bag={string.Join(",",person.bag.Select(stack=>stack.item+"="+stack.count))}");
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var copy, out var reason),
                            Is.True, $"{checkpoint.phase} {reason}");
                        Assert.That(copy.Construction.Ground.TryReadWildlife(targetId, out var resumed), Is.True);
                        Assert.That(resumed.Wildlife.Phase, Is.EqualTo(checkpoint.phase));
                        if (checkpoint.phase == HuntPhase.Dress)
                        {
                            Assert.That(resumed.Wildlife.Hunter, Is.EqualTo(butcher));
                            Assert.That(copy.Residents.WorkPriority(butcher, ResidentWorkKinds.Hunting), Is.Zero);
                            Assert.That(copy.Residents.WorkPriority(hunter, ResidentWorkKinds.Butchery), Is.Zero);
                        }
                        bool cancel = checkpoint.phase == HuntPhase.Aim || checkpoint.phase == HuntPhase.Flight;
                        int stock = SupplyCount(copy);
                        if (cancel) Assert.That(copy.Construction.Ground.TryCancelHunt(targetId), Is.True);
                        for (int tick = 0; tick < 130; tick++) copy.Tick(.05, host.EnvironmentInputs);
                        Assert.That(SupplyCount(copy), Is.EqualTo(stock), "No repeat release or tool loss on reload");
                        bool remains = copy.Construction.Ground.TryReadWildlife(targetId, out var after);
                        if (!cancel || swimming && checkpoint.phase == HuntPhase.Flight)
                            Assert.That(remains, Is.False, "Finish dressing or a released, successful tether after reload");
                        else if (remains) Assert.That(after.OrderedUnits, Is.Zero, "Cancelled hunt is not assigned again");
                        if (checkpoint.phase == HuntPhase.Aim)
                            Assert.That(remains && after.Wildlife.Health == resumed.Wildlife.Health, Is.True, "No hit before release");
                        log.WriteLine($"PASS {prefix} reload {checkpoint.phase}, cancel={cancel}, advanced 6.5s, conserved {stock}");
                    }
                    log.WriteLine($"PASS {prefix}: actual approach, aim, flight, {(swimming ? "reel" : "dressing")}, target removed, one success record, {frames} frames at 20fps");
                }
                finally
                {
                    camera.targetTexture = previous;
                    stream.Release(); Object.DestroyImmediate(stream);
                    foreach (var frame in history) { frame.Release(); Object.DestroyImmediate(frame); }
                }
            }
        }
    }
}
