using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureAutonomousOperating(GridWorld world, Camera camera, Action<string> capture, string[] people)
        {
            host.SetSimulationSpeed(0);
            Assert.That(world.Facilities.TryGetSnapshot("demo-supplies", out var supply), Is.True);
            Assert.That(people.Length, Is.GreaterThanOrEqualTo(2));
            int x0 = supply.Cell.X - 28, y0 = supply.Cell.Y;
            string folder = EvidencePath("autonomous-frames"); Directory.CreateDirectory(folder);
            using var report = new StreamWriter(EvidencePath("autonomous-operation.txt")) { AutoFlush = true };
            using var frames = new StreamWriter(EvidencePath("autonomous-frames.tsv"));
            using var actors = new StreamWriter(EvidencePath("autonomous-actors.tsv"));
            using var motion=new StreamWriter(EvidencePath("autonomous-motion.tsv"));
            motion.WriteLine("frame\twallSeconds\tgameSeconds\tactor\tdisplayX\tdisplayY\tlogicalX\tlogicalY\twalkingCellsPerSecond\tsourcePixel\tflatOrdinary\tdisplayStepX\tallowedStepX\taction\trenderedSeconds");
            var figureView=host.GetComponentInChildren<DungeonStory.World.Presentation.GridFacilityView>();
            var previousMotion=new Dictionary<string,(double time,Vector2 point,double speed,bool ordinary)>();
            var sourcePixels=new Dictionary<string,float>();
            var motionFailures=new List<string>(); int motionComparisons=0;
            foreach(string id in people)
            {
                world.Construction.Workforce.TryReadWorker(id,out var worker);
                float scale=(worker.Autonomy&ResidentAutonomy.Move)==0?.55f:(worker.Autonomy&ResidentAutonomy.Sleep)==0?.70f:(worker.Autonomy&ResidentAutonomy.Work)==0?.84f:1;
                sourcePixels[id]=scale*DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.NativeMotionPixelSize(world,id,host);
            }
            frames.WriteLine("frame\twallSeconds\tgameSeconds\tkitchen\tsmith\tcustomerCount\tsales\tresidentMeals\tswordsProduced\tsmithProgress\tkitchenProgress");
            actors.WriteLine("wallSeconds\tgameSeconds\tactor\tx\ty\tnextX\tnextY\ttravel\tstage\tactivity\taction\ttarget\tbagUnits\tmeals\tmood\tuseProgress\tmealProgress\tneeds");
            report.WriteLine("Actual Demo new-game world, existing residents/layout/needs/schedules. Real host simulation at 4x; capture aims for 30 fps over 90 wall seconds. Frame timestamps report capture I/O delays. No manual world ticks, need edits or draft commands.");
            using var decisions = new StreamWriter(EvidencePath("autonomous-decisions.tsv"));
            decisions.WriteLine("seconds\tactor\tkind\tactivity\ttarget\tphase\tholdingWork\tcarrying\tyieldable\tscore");
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEMO_STALL") == "1")
                world.Residents.ObserveDecisionsForQa(d => decisions.WriteLine($"{d.Seconds:R}\t{d.Actor}\t{d.Kind}\t{d.Activity}\t{d.Target}\t{d.Phase}\t{d.HoldingWork}\t{d.Carrying}\t{d.Yieldable}\t{d.Score:R}"));
            for (int i = 0; i < supply.Inventory.StackCount; i++)
            {
                var row = supply.Inventory.GetStack(i);
                report.WriteLine($"INITIAL_STOCK {row.Item}={row.Count}");
            }
            foreach (var input in new[] { ("ingot", 6), ("stone", 10), ("survival:preserved_food", 6) })
            {
                Assert.That(world.Construction.Ground.TryDrop(new CellCoord(x0 + 30, y0), input.Item1, input.Item2), Is.True, "Recording-only raw input " + input.Item1);
                report.WriteLine($"CONTROLLED_INPUT ground +{input.Item2} {input.Item1}; original store capacity preserved");
            }
            Assert.That(world.Residents.TrySetWorkPriority(people[0], ResidentWorkKinds.Cooking, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(people[1], ResidentWorkKinds.Production, 1), Is.True);
            report.WriteLine($"PRIORITY cook={people[0]}, producer={people[1]}; only their named work priority changed. Other priorities and all schedules retained.");
            bool smithStarted = world.Construction.TryStart("autonomous-smith", "blacksmith-workbench", new CellCoord(x0 + 19, y0), 0, out var smithReason);
            bool kitchenStarted = world.Construction.TryStart("autonomous-kitchen", "restaurant-kitchen", new CellCoord(x0 + 25, y0), 0, out var kitchenReason);
            report.WriteLine($"BUILD_COMMAND smith={smithStarted} reason={smithReason}; kitchen={kitchenStarted} reason={kitchenReason}");
            int swords = 0, admitted = 0; bool queued = false, cook = false, rendered = false;
            double nextGuest = 0, nextActorSample = 0;
            void Production(string actor, string facility, string item, int units)
            {
                report.WriteLine($"PRODUCTION game={world.Facilities.SimulatedSeconds:R} actor={actor} facility={facility} item={item} units={units}");
                if (facility == "autonomous-smith" && item == "equipment-item:weapon:longsword") swords += units;
            }
            world.Facilities.ProductionCompleted += Production;
            double begin = Time.realtimeSinceStartupAsDouble;
            int frame = 0;
            try
            {
                host.SetSimulationSpeed(4);
                while (Time.realtimeSinceStartupAsDouble - begin < 90)
                {
                    double wall = Time.realtimeSinceStartupAsDouble - begin;
                    double game = world.Facilities.SimulatedSeconds;
                    if (!rendered && wall > 35)
                    {
                        rendered = true;
                        foreach (var map in host.GetComponentsInChildren<UnityEngine.Tilemaps.Tilemap>(true))
                        {
                            var renderer = map.GetComponent<UnityEngine.Tilemaps.TilemapRenderer>();
                            if (!map.transform.parent.name.Contains("Facility")) continue;
                            report.WriteLine($"FACILITY_RENDER {map.name} active={map.gameObject.activeInHierarchy} tiles={map.GetUsedTilesCount()} cells={map.cellBounds} local={map.localBounds} renderer={renderer.bounds} enabled={renderer.enabled} material={renderer.sharedMaterial.shader.name}");
                        }
                    }
                    bool smith = world.Facilities.TryGetSnapshot("autonomous-smith", out var smithView);
                    bool kitchen = world.Facilities.TryGetSnapshot("autonomous-kitchen", out var kitchenView);
                    if (smith && !queued)
                    {
                        queued = world.Facilities.TryQueueProduction("autonomous-smith", "outfitting:longsword", 3);
                        report.WriteLine($"QUEUE_COMMAND game={game:R} accepted={queued} recipe=outfitting:longsword units=3");
                        if (!queued) throw new InvalidOperationException("Built smith rejected the recording production order.");
                    }
                    if (kitchen && !cook)
                    {
                        cook = world.Shops.TryAssignCook("autonomous-kitchen", people[0]);
                        if (cook)
                        {
                            bool price = world.Shops.TrySetMenuPrice("autonomous-kitchen", "ration-plate", 3);
                            report.WriteLine($"COOK_COMMAND game={game:R} assigned={cook} priceAccepted={price}");
                        }
                    }
                    if (cook && admitted < 3 && wall >= nextGuest)
                    {
                        bool accepted = world.Shops.TryAdmitDiner(new CellCoord(x0, y0), 10, "autonomous-kitchen", "ration-plate");
                        report.WriteLine($"CONTROLLED_DINER_ARRIVAL wall={wall:R} game={game:R} accepted={accepted}");
                        if (accepted) admitted++;
                        nextGuest = wall + 12;
                    }
                    float focus = wall < 30 ? 19 : wall < 60 ? 25 : 21;
                    float size = wall < 60 ? 6.3f : 9f;
                    camera.orthographicSize = Mathf.Lerp(camera.orthographicSize, size, .1f);
                    camera.transform.position = Vector3.Lerp(camera.transform.position,
                        host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x0 + focus, y0 + 1.4f, -10)), .1f);
                    int meals = 0;
                    foreach (string id in people)
                        if (world.Residents.TryRead(id, out var resident)) meals += resident.Meals;
                    if (game >= nextActorSample)
                    {
                        foreach (string id in people)
                        {
                            if (!world.Construction.Workforce.TryReadWorker(id, out var worker) || !world.Residents.TryRead(id, out var resident)) continue;
                            var needs = new StringBuilder();
                            for (int n = 0; n < world.Residents.NeedCount; n++)
                            {
                                string key = world.Residents.GetNeedId(n);
                                if (world.Residents.TryReadNeed(id, key, out double value)) needs.Append(key).Append('=').Append(value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
                            }
                            actors.WriteLine($"{wall:R}\t{game:R}\t{id}\t{worker.Cell.X}\t{worker.Cell.Y}\t{worker.NextCell?.X}\t{worker.NextCell?.Y}\t{worker.TravelFraction:R}\t{worker.Stage}\t{resident.ActivityId}\t{resident.Action}\t{resident.TargetId}\t{worker.Bag.CountedTotal}\t{resident.Meals}\t{resident.Mood:R}\t{resident.FacilityUseProgress:R}\t{resident.StockedMealProgress:R}\t{needs}");
                        }
                        nextActorSample = game + 1;
                        actors.Flush();
                    }
                    for(int index=0;index<world.Construction.Workforce.WorkerSnapshots.Count;index++)
                    {
                        var worker=world.Construction.Workforce.WorkerSnapshots[index];
                        if(!sourcePixels.TryGetValue(worker.Id,out float pixel) || !world.Residents.TryRead(worker.Id,out var resident))continue;
                        var point=DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.ReadRenderedWorker(figureView,worker.Id,out double renderedSeconds);
                        var next=worker.NextCell ?? worker.Cell;
                        var logical=new Vector2(Mathf.Lerp(worker.Cell.X,next.X,worker.TravelFraction)+.5f,
                            Mathf.Lerp(worker.Cell.Y,next.Y,worker.TravelFraction));
                        bool ordinary=!worker.IsCarried && worker.TravelLift==0 && next.Y==worker.Cell.Y && worker.WalkingCellsPerSecond>0;
                        float stepX=0; double allowed=0;
                        if(previousMotion.TryGetValue(worker.Id,out var sameClock) && sameClock.ordinary && ordinary &&
                            renderedSeconds==sameClock.time && Mathf.Abs(point.x-sameClock.point.x)>pixel+1e-5)
                            motionFailures.Add(FormattableString.Invariant($"frame={frame} actor={worker.Id} position changed at the same rendered clock"));
                        if(previousMotion.TryGetValue(worker.Id,out var previous) && previous.ordinary && ordinary && renderedSeconds>previous.time)
                        {
                            stepX=Mathf.Abs(point.x-previous.point.x);
                            // One source pixel covers rounding at both ends; locomotion and
                            // local furniture alignment must not add their velocities.
                            allowed=Math.Max(previous.speed,worker.WalkingCellsPerSecond)*(renderedSeconds-previous.time)+pixel;
                            motionComparisons++;
                            if(stepX>allowed+1e-5)
                                motionFailures.Add(FormattableString.Invariant($"frame={frame} actor={worker.Id} dx={stepX:R} allowed={allowed:R} action={resident.Action}"));
                        }
                        previousMotion[worker.Id]=(renderedSeconds,point,worker.WalkingCellsPerSecond,ordinary);
                        motion.WriteLine(FormattableString.Invariant($"{frame}\t{wall:R}\t{game:R}\t{worker.Id}\t{point.x:R}\t{point.y:R}\t{logical.x:R}\t{logical.y:R}\t{worker.WalkingCellsPerSecond:R}\t{pixel:R}\t{ordinary}\t{stepX:R}\t{allowed:R}\t{resident.Action}\t{renderedSeconds:R}"));
                    }
                    capture(Path.Combine(folder, $"{frame:D5}.bmp"));
                    frames.WriteLine($"{frame}\t{wall:R}\t{game:R}\t{kitchen}\t{smith}\t{world.Shops.Customers.Count}\t{world.Shops.CompletedSales}\t{meals}\t{swords}\t{smithView.Progress:R}\t{kitchenView.Progress:R}");
                    frame++;
                    yield return null;
                    while (Time.realtimeSinceStartupAsDouble < begin + frame / 30d) yield return null;
                }
                host.SetSimulationSpeed(0);
                File.WriteAllText(EvidencePath("autonomous-end.json"), JsonUtility.ToJson(DungeonStory.World.Persistence.GridWorldPersistence.Capture(world), true));
                foreach (var stock in world.Construction.SupplySnapshots)
                    for (int i = 0; i < stock.Inventory.StackCount; i++)
                    {
                        var stack = stock.Inventory.GetStack(i);
                        report.WriteLine($"SUPPLY_END id={stock.Id} cell={stock.Cell} item={stack.Item} count={stack.Count} available={stack.Available}");
                    }
                report.WriteLine($"OBSERVED_END frames={frame} wall={Time.realtimeSinceStartupAsDouble-begin:R} game={world.Facilities.SimulatedSeconds:R} admitted={admitted} sales={world.Shops.CompletedSales} swordsProduced={swords} guestsRemaining={world.Shops.Customers.Count}");
                foreach (var order in world.Facilities.ReadProductionQueue("autonomous-smith"))
                    report.WriteLine($"QUEUE_END id={order.OrderId} recipe={order.RecipeKey} completed={order.Completed} target={order.Target} inProgress={order.InProgress} progress={order.StoredProgress:R} worker={order.AssignedWorker}");
                motion.Flush();
                File.WriteAllLines(EvidencePath("autonomous-motion-violations.txt"),motionFailures);
                report.WriteLine($"MOTION ordinary horizontal frame comparisons={motionComparisons}; speed violations={motionFailures.Count}; source pixel rounding allowance; carried/vertical/ledge movement excluded from this bound and retained in trace.");
                Assert.That(motionComparisons,Is.GreaterThan(0));
                Assert.That(motionFailures,Is.Empty,string.Join("\n",motionFailures.Take(12)));
                Assert.That(swords, Is.EqualTo(3), "The real production order must finish instead of cycling station assignments.");
                Assert.That(world.Shops.CompletedSales, Is.GreaterThanOrEqualTo(3), "Admitted guests must finish actual service.");
            }
            finally
            {
                world.Facilities.ProductionCompleted -= Production;
                host.SetSimulationSpeed(0);
            }
            var defense = CaptureAutonomousDefense(camera, capture, report);
            try { while (defense.MoveNext()) yield return defense.Current; }
            finally { (defense as IDisposable)?.Dispose(); }
        }

        private static IEnumerator CaptureAutonomousDefense(Camera camera, Action<string> capture, StreamWriter report)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = catalog.CreateWorld(18, 14, new CellData(TerrainKind.Ground, CellArea.Interior),
                null, Array.Empty<BuilderProfileSO>(), naturalEnvironment: new NaturalEnvironmentSetup(
                    new LiquidDefinition("water", 100, 20, .1), Array.Empty<LiquidCellVolume>(),
                    Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            for (int x = 0; x < 18; x++)
                Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(x, 9, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)) }, out _, out var floorReason), Is.True, floorReason.ToString());
            // A separate elevated support strip lets the turret overlook the invaders' walking level.
            for (int x = 10; x <= 13; x++)
                Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(x, 10, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)) }, out _, out var supportReason), Is.True, supportReason.ToString());
            Assert.That(world.Facilities.TryPlaceForSetup("autonomous-watch", "watch-turret", new CellCoord(11, 10), 0, out var reason), Is.True, reason);
            var target = camera.targetTexture;
            host.ReplaceWorld(world, host.Coordinates);
            camera.targetTexture = target;
            camera.orthographicSize = 5.35f;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(9, 10.25f, -10));
            string folder = EvidencePath("defense-frames"); Directory.CreateDirectory(folder);
            using var frames = new StreamWriter(EvidencePath("defense-frames.tsv"));
            frames.WriteLine("frame\twallSeconds\tgameSeconds\tshots\thits\tdown");
            report.WriteLine("DEFENSE_CONTROLLED_FIXTURE separate 18x14 Demo-catalog map; floor, elevated watch turret and explicit brute arrivals. No crew claimed; turret uses actual game combat/body damage. Real host 4x for 15 wall seconds.");
            double begin = Time.realtimeSinceStartupAsDouble; int frame = 0, arrivals = 0;
            try
            {
                host.SetSimulationSpeed(4);
                while (Time.realtimeSinceStartupAsDouble - begin < 15)
                {
                    double wall = Time.realtimeSinceStartupAsDouble - begin;
                    if (arrivals < 4 && wall >= arrivals * 2)
                    {
                        bool accepted = world.Defense.TryEnter("invader:brute", new CellCoord(1, 9), new CellCoord(17, 9));
                        report.WriteLine($"DEFENSE_ARRIVAL wall={wall:R} accepted={accepted}");
                        arrivals++;
                    }
                    capture(Path.Combine(folder, $"{frame:D5}.bmp"));
                    frames.WriteLine($"{frame}\t{wall:R}\t{world.Facilities.SimulatedSeconds:R}\t{world.Defense.Shots}\t{world.Defense.Hits}\t{world.Defense.DownedCount}");
                    frame++; yield return null;
                    while (Time.realtimeSinceStartupAsDouble < begin + frame / 30d) yield return null;
                }
                report.WriteLine($"DEFENSE_OBSERVED_END frames={frame} wall={Time.realtimeSinceStartupAsDouble-begin:R} shots={world.Defense.Shots} hits={world.Defense.Hits} down={world.Defense.DownedCount}");
            }
            finally { host.SetSimulationSpeed(0); }
        }
    }
}
