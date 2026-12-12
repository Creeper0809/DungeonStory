using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureFoodSelfSufficiency(Camera camera, Action<string> capture, string[] people)
        {
            var world = host.World;
            world.Facilities.TryGetSnapshot("demo-supplies", out var store);
            int x0 = store.Cell.X - 28, y0 = store.Cell.Y;
            using var log = new StreamWriter(EvidencePath("food-chain.txt")) { AutoFlush = true };
            using var trace = new StreamWriter(EvidencePath("food-chain.tsv")) { AutoFlush = true };
            trace.WriteLine("game\tactor\tx\ty\tstage\tactivity\taction\ttarget\tbag\tmeals");
            int initial = store.Inventory.Count("ration-plate"), eaten = 0, cooked = 0, raw = 0;
            Assert.That(initial, Is.EqualTo(48));
            log.WriteLine($"ACTUAL_DEMO residents={people.Length} initialRations={initial}; no resource/need/progress injection. Player-equivalent construction, stock targets and work priorities only.");
            void Meal(string actor, string item, int units)
            {
                if (Array.IndexOf(people, actor) < 0) return;
                if (item == "ration-plate") eaten += units;
                if (item == "food:grain-ration") cooked += units;
                if (item == "food:grain") raw += units;
                log.WriteLine($"MEAL game={world.Facilities.SimulatedSeconds:F2} actor={actor} item={item} units={units} initialConsumed={eaten} cooked={cooked} raw={raw}");
            }
            world.Residents.MealConsumed += Meal;
            var farms = new List<string>();
            var planted = new HashSet<string>();
            var clips = new HashSet<string>();
            try
            {
                for (int i = 0; i < people.Length; i++)
                {
                    world.Residents.TrySetWorkPriority(people[i], ResidentWorkKinds.Construction, 1);
                    world.Residents.TrySetWorkPriority(people[i], ResidentWorkKinds.Cooking, i == 0 ? 1 : 3);
                    world.Residents.TrySetWorkPriority(people[i], ResidentWorkKinds.Cultivation, i == 1 || i == 2 ? 1 : 3);
                    world.Residents.TrySetWorkPriority(people[i], ResidentWorkKinds.Hauling, i >= 3 ? 1 : 2);
                }
                Assert.That(world.Construction.TryStart("food-kitchen", "restaurant-kitchen", new CellCoord(x0 + 25, y0), 0, out var reason), Is.True, reason);
                // Try normal build commands on outdoor land; rejected candidates do not change terrain.
                for (int x = 39; x < 61 && farms.Count < 3; x += 3)
                    for (int y = y0 - 2; y <= y0 + 3; y++)
                    {
                        string id = "food-field-" + farms.Count;
                        bool reachable = true;
                        for (int offset = 0; offset < 3; offset++)
                            reachable &= world.Navigation.FindPath(store.Cell, new CellCoord(x0 + x + offset, y), new TraversalPolicy(canSwim: true)).Status == PathStatus.Success;
                        if (!reachable) continue;
                        if (!world.Construction.TryStart(id, "soil-planter", new CellCoord(x0 + x, y), 0, out reason)) continue;
                        farms.Add(id); log.WriteLine($"BUILD {id} cell={x0+x},{y}"); break;
                    }
                Assert.That(farms.Count, Is.GreaterThanOrEqualTo(2), "No valid outdoor fields near actual Demo.");
                Assert.That(world.Facilities.TryRequestStock("demo-supplies", "raw-water", 24), Is.True);
                Assert.That(world.Facilities.TryRequestStock("demo-supplies", "food:grain", 24), Is.True);
                bool kitchenReady = false;
                double begin = Time.realtimeSinceStartupAsDouble, nextLog = 0, nextShot = 0;
                host.SetSimulationSpeed(4);
                while (Time.realtimeSinceStartupAsDouble - begin < 1200)
                {
                    double game = world.Facilities.SimulatedSeconds;
                    foreach (var id in farms)
                    {
                        if (planted.Contains(id) || !world.Facilities.TryGetSnapshot(id, out _)) continue;
                        for (int s = 1; s <= 3; s++) Assert.That(world.Crops.TrySelectCrop(id, "slot-" + s, "sun-grain", out reason), Is.True, reason);
                        planted.Add(id); log.WriteLine($"CROP_PLAN game={game:F2} facility={id}");
                    }
                    if (!kitchenReady && world.Facilities.TryGetSnapshot("food-kitchen", out _))
                    {
                        Assert.That(world.Facilities.TryRequestStock("food-kitchen", "food:grain", 9), Is.True);
                        Assert.That(world.Facilities.TryRequestStock("food-kitchen", "raw-water", 4), Is.True);
                        Assert.That(world.Shops.TrySetMenuOffer("food-kitchen", "cultivation-grain-ration", true, 3), Is.True);
                        kitchenReady = true; log.WriteLine($"KITCHEN_READY game={game:F2}");
                    }
                    string clip = null; float focus = x0 + 25;
                    foreach (var id in planted)
                        for (int s = 1; s <= 3; s++)
                        {
                            world.Crops.TryRead(id, "slot-" + s, out var p);
                            string key = p.Job == CultivationJob.Sow ? "sowing" : p.Job == CultivationJob.Harvest ? "harvesting" : null;
                            if (eaten >= initial && key != null && p.Status == CultivationStatus.Working && !clips.Contains(key)) { clip = key; focus = p.Cell.X + 1; }
                        }
                    foreach (string id in people)
                    {
                        if (eaten >= initial && !clips.Contains("cooking") && world.Shops.TryReadCookDuty(id, out bool carrying) && !carrying &&
                            world.Construction.Workforce.TryReadWorker(id, out var chef) && Math.Abs(chef.Cell.X - (x0 + 25)) <= 3)
                        { clip = "cooking"; focus = x0 + 25; }
                        if (eaten >= initial && !clips.Contains("dining") && world.Shops.TryReadResidentMeal(id, out _, out var phase, out _) && phase == ShopPhase.Eating)
                        { clip = "dining"; focus = x0 + 23; }
                    }
                    if (clip != null)
                    {
                        clips.Add(clip); host.SetSimulationSpeed(1);
                        camera.orthographicSize = 4.5f;
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(focus, y0 + 1.5f, -10));
                        string folder = EvidencePath(clip + "-frames"); Directory.CreateDirectory(folder);
                        using var timing = new StreamWriter(Path.Combine(folder, "timing.tsv"));
                        double start = Time.realtimeSinceStartupAsDouble;
                        log.WriteLine($"CLIP {clip} game={game:F2} initialConsumed={eaten} rate=1x fps=20");
                        for (int frame = 0; frame < 240; frame++)
                        {
                            while (Time.realtimeSinceStartupAsDouble < start + frame / 20d) yield return null;
                            capture(Path.Combine(folder, frame.ToString("D4") + ".bmp"));
                            timing.WriteLine($"{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}");
                            yield return null;
                        }
                        capture(EvidencePath(clip + ".png"));
                        host.SetSimulationSpeed(4);
                    }
                    if (game >= nextLog)
                    {
                        log.WriteLine($"STATE game={game:F1} eaten={eaten} cooked={cooked} raw={raw} fields={planted.Count} kitchen={kitchenReady}");
                        foreach (var id in planted) for (int s = 1; s <= 3; s++)
                        { world.Crops.TryRead(id, "slot-" + s, out var p); log.WriteLine($"PLOT {id}/{s} crop={p.GrowingCrop} stage={p.Stage} growth={p.Growth:F1} moisture={p.Moisture:F2} damage={p.Damage:F2} harvests={p.Harvests} job={p.Job} status={p.Status} worker={p.Worker}"); }
                        foreach (string id in people)
                        { world.Residents.TryRead(id, out var r); world.Construction.Workforce.TryReadWorker(id, out var w); trace.WriteLine($"{game:F2}\t{id}\t{w.Cell.X}\t{w.Cell.Y}\t{w.Stage}\t{r.ActivityId}\t{r.Action}\t{r.TargetId}\t{w.Bag.CountedTotal}\t{r.Meals}"); }
                        nextLog = game + 30;
                    }
                    if (game >= nextShot)
                    {
                        File.WriteAllText(EvidencePath("food-checkpoint.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                        camera.orthographicSize = 8;
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x0 + 34, y0 + 1.5f, -10));
                        capture(EvidencePath("latest.png")); nextShot = game + 120;
                    }
                    if (eaten >= initial && cooked >= 3 && clips.Count >= 4) break;
                    yield return null;
                }
                log.WriteLine($"RESULT initialConsumed={eaten}/{initial} cookedMeals={cooked} rawMeals={raw} clips={string.Join(",",clips)}");
                Assert.That(eaten, Is.EqualTo(initial), "All initial rations must be actually eaten.");
                Assert.That(cooked, Is.GreaterThanOrEqualTo(3), "Actual residents must consume their crop meals.");
                Assert.That(clips.Count, Is.EqualTo(4));
                log.WriteLine("PASS actual initial food consumed, autonomous sow/harvest/cook/eat observed.");
            }
            finally { host.SetSimulationSpeed(0); world.Residents.MealConsumed -= Meal; }
        }
    }
}
