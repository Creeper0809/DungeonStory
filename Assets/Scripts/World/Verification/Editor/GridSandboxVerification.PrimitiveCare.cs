using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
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
        public static void VerifyPrimitiveSurvivalContracts()
        {
            RequireBatch();
            PrimitiveCareAuthoring.Install(); SanitationAuthoring.Install();
            CheckPrimitiveCareContracts();
        }
        public static void ProbePrimitiveOperatingSave()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var template = catalog.CreateNewGame(80, 20, new CellData(TerrainKind.Ground, CellArea.Exterior), seed: 61429, naturalEnvironment:
                new NaturalEnvironmentSetup(new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(),
                    Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            string root = "Artifacts/QA/Runs/2026-12/PrimitiveOperating/run-09/";
            var save = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(root + "autonomous-end.json"));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, template, out var world, out var error), Is.True, error);
            using var report = new StreamWriter(root + "route-probe.txt") { AutoFlush = true };
            foreach (string id in new[] { "서아", "태오", "나린" })
            {
                world.Construction.Workforce.TryReadWorker(id, out var worker);
                world.TryReadPerformance(id, "performance:survival:nutrition-efficiency", out double nutrition);
                world.TryReadPerformance(id, "performance:survival:movement-speed", out double speed);
                world.Bodies.TryReadCapacity(id, "capacity:walking", out double walking);
                var definition = save.construction.workers.First(w => w.id == id).traversal.CreatePolicy();
                var policy = definition.ForMobility(speed);
                var step = new DungeonStory.World.Navigation.TraversalStep(new CellCoord(37, 8), new CellCoord(36, 9));
                bool ledge = world.Navigation.TryGetStepDuration(step, policy, out double duration);
                report.WriteLine($"{id} cell={worker.Cell} nutrition={nutrition:R} speed={speed:R} walking={walking:R} ledge={ledge}/{duration:R}");
                foreach (var target in new[] { new CellCoord(36,9), new CellCoord(38,8), new CellCoord(37,9) })
                    report.WriteLine($"target={target} reachable={world.Navigation.FindPath(worker.Cell,target,policy).Status} basePolicy={world.Navigation.FindPath(worker.Cell,target,definition).Status}");
            }
            foreach (var stock in world.Construction.SupplySnapshots)
                for (int i=0; i<stock.Inventory.StackCount; i++)
                {
                    var row = stock.Inventory.GetStack(i);
                    report.WriteLine($"{stock.Id} {row.Item} count={row.Count} available={row.Available}");
                }
            using var choices = new StreamWriter(root + "restored-decisions.tsv") { AutoFlush = true };
            world.Residents.ObserveDecisionsForQa(d => choices.WriteLine($"{d.Seconds:R}\t{d.Actor}\t{d.Kind}\t{d.Activity}\t{d.Target}\t{d.Phase}\t{d.Yieldable}"));
            var input = new DungeonStory.World.Environment.EnvironmentStepInputs(10, 70);
            for (int i=0;i<1000;i++)
            {
                world.Tick(.1,input);
                if(i%50!=0)continue;
                foreach(string id in new[]{"서아","태오","나린"})
                {
                    world.Construction.Workforce.TryReadWorker(id,out var worker);
                    world.Residents.TryRead(id,out var actor);
                    report.WriteLine($"t={i/10.0} {id} cell={worker.Cell} action={actor.Action} status={actor.SelfCareStatus} meals={actor.Meals}");
                }
            }
        }
        private static void CheckPrimitiveCareContracts()
        {
            var rows = RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.LiquidContractTests))
                .Concat(RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.FluidConditionalConsumptionTests)))
                .Concat(RunContractFixture(typeof(DungeonStory.Tests.ResourceSitesContracts.DrainageContractTests)))
                .Concat(RunContractFixture(typeof(DungeonStory.Tests.ResourceSitesContracts.NaturalIntakeResidentTests)))
                .Concat(RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests)))
                .Concat(RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.PrimitiveCareBreakdownTests))).ToArray();
            File.WriteAllLines(EvidencePath("primitive-contracts.txt"), rows);
            Assert.That(rows.All(r => r.StartsWith("PASS ", StringComparison.Ordinal)), Is.True, string.Join("\n", rows.Where(r => !r.StartsWith("PASS ", StringComparison.Ordinal))));
            DungeonStory.Tests.WorldContracts.ProductionInterruptionTests.ProducerCrossesOpenDoorToTheStationsRoomBeforeCompletingWork();
            File.AppendAllText(EvidencePath("primitive-contracts.txt"), "PASS ProducerCrossesOpenDoorToTheStationsRoomBeforeCompletingWork\n");
            DungeonStory.Tests.WorldContracts.ResidentRestaurantTests.WaitingResidentCanLeaveForUrgentWaterWithoutLosingMealIngredients();
            File.AppendAllText(EvidencePath("primitive-contracts.txt"), "PASS WaitingResidentCanLeaveForUrgentWaterWithoutLosingMealIngredients\n");
        }

        private static IEnumerator CapturePrimitiveCare(Camera camera, Action<string> capture)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            using var report = new StreamWriter(EvidencePath("primitive-care.txt")) { AutoFlush = true };
            report.WriteLine("Controlled initial deficits, no facilities except the explicitly named warehouse/toilet cases. Real Demo SO, real host 4x ticks; no forced recovery. Each clip is a separate scene.");
            var failures = new List<string>();
            foreach (string scenario in new[] { "ground-food", "warehouse-food", "ground-rest", "outdoor-relief", "rough-wash", "natural-drink", "toilet-feces" })
            {
                const int width = 18, height = 14;
                var cells = new CellData[width * height]; var volumes = new List<LiquidCellVolume>();
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                {
                    int ground = x >= 7 && x <= 12 ? 5 : 7;
                    cells[y * width + x] = new CellData(TerrainKind.Ground, y <= ground ? CellArea.Blocked : CellArea.Exterior, isNaturalTerrain: y <= ground);
                    if (y > ground && y <= 7) volumes.Add(new LiquidCellVolume(new CellCoord(x,y), "water", y == 7 ? 700 : 1000));
                }
                var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior), null,
                    Array.Empty<BuilderProfileSO>(), cells, new NaturalEnvironmentSetup(new LiquidDefinition("water"), volumes,
                        Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                string actor = "생활 관찰 주민";
                Add(actor, 4);
                if (scenario == "toilet-feces")
                {
                    Assert.That(world.Facilities.TryPlaceForSetup("관찰 화장실", "toilet", new CellCoord(6,8), 0, out var placement), Is.True, placement);
                    Add("다음 이용 주민", 3);
                }
                string need = scenario switch
                {
                    "ground-food" or "warehouse-food" => "need:hunger", "ground-rest" => "need:sleep",
                    "outdoor-relief" or "toilet-feces" => "need:excretion", "rough-wash" => "need:hygiene", _ => "need:thirst"
                };
                if (scenario == "ground-food") Assert.That(world.Construction.Ground.TryDrop(new CellCoord(6,8), "food:grain", 2), Is.True);
                if (scenario == "warehouse-food")
                {
                    Assert.That(world.Facilities.TryPlaceForSetup("응급 식량 창고", "demo-start-storage", new CellCoord(2,8), 0, out var placement), Is.True, placement);
                    Assert.That(world.Facilities.TryDepositItem("응급 식량 창고", "food:grain", 2), Is.True);
                    Add("다음 식사 주민", 5);
                }
                var initial = GridWorldPersistence.Capture(world);
                foreach (var resident in initial.residents.actors)
                {
                    resident.schedule = Enumerable.Repeat(ResidentScheduleSlot.Anything, 24).ToArray();
                    foreach (var value in resident.needs) value.value = value.id == need ? .03 : 1;
                }
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(initial, world, out world, out var why), Is.True, why);
                host.SetSimulationSpeed(0); host.ReplaceWorld(world, host.Coordinates);
                camera.aspect = 1280f / 720; camera.orthographicSize = 3.7f;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(7.3f, 8.5f, -10));
                for (int i=0;i<12;i++) yield return null;
                string folder = EvidencePath(scenario + "-frames"); Directory.CreateDirectory(folder);
                using var trace = new StreamWriter(EvidencePath(scenario + ".tsv")) { AutoFlush = true };
                trace.WriteLine("frame\twall\tgame\tx\ty\taction\tactivity\tneed\tmood\twater\tpollution\tjournal");
                world.Residents.TryRead(actor, out var before);
                long waterBefore = world.Liquids.TotalUnits;
                double maxNeed = 0, minMood = before.Mood, peakPollution = 0;
                int frame = 0; double started = Time.realtimeSinceStartupAsDouble, next = started;
                double gameStart = world.Facilities.SimulatedSeconds, duration = scenario == "ground-rest" ? 75 : 45;
                bool clearedResidue = false;
                host.SetSimulationSpeed(4);
                while (world.Facilities.SimulatedSeconds - gameStart < duration)
                {
                    Assert.That(Time.realtimeSinceStartupAsDouble - started, Is.LessThan(90), "Host must advance while rendering " + scenario);
                    while (Time.realtimeSinceStartupAsDouble < next) yield return null;
                    world.Construction.Workforce.TryReadWorker(actor, out var worker);
                    world.Residents.TryRead(actor, out var state); world.Residents.TryReadNeed(actor, need, out double satisfaction);
                    double mass = ((ILiquidPollutionQuery)world.Liquids).TotalPollutionMass;
                    maxNeed = Math.Max(maxNeed, satisfaction); minMood = Math.Min(minMood, state.Mood); peakPollution = Math.Max(peakPollution, mass);
                    if (scenario == "outdoor-relief" && !clearedResidue && mass > 0 && world.Facilities.SimulatedSeconds - gameStart > 20)
                    {
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor, true, out var moveReason), Is.True, moveReason);
                        Assert.That(world.CharacterOrderCommands.TryIssue(actor,
                            new DungeonStory.World.CharacterOrders.OrderTarget("tactics", "2:8", "move"), out moveReason), Is.True, moveReason);
                        clearedResidue = true;
                    }
                    trace.WriteLine(FormattableString.Invariant($"{frame}\t{Time.realtimeSinceStartupAsDouble-started:R}\t{world.Facilities.SimulatedSeconds:R}\t{worker.Cell.X}\t{worker.Cell.Y}\t{state.Action}\t{state.ActivityId}\t{satisfaction:R}\t{state.Mood:R}\t{world.Liquids.TotalUnits}\t{mass:R}\t{world.Residents.GetRecentActivity(actor).Count}"));
                    capture(Path.Combine(folder, $"{frame:D5}.bmp")); frame++;
                    next = started + frame / 30d;
                    yield return null;
                }
                host.SetSimulationSpeed(0); capture(EvidencePath(scenario + ".png"));
                var saved = GridWorldPersistence.Capture(world);
                File.WriteAllText(EvidencePath(scenario + "-end.json"), JsonUtility.ToJson(saved,true));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out why), Is.True, why);
                Assert.That(((ILiquidPollutionQuery)restored.Liquids).TotalPollutionMass,
                    Is.EqualTo(((ILiquidPollutionQuery)world.Liquids).TotalPollutionMass).Within(.00001), "Saved pollution includes dry residue");
                Assert.That(restored.Residents.GetRecentActivity(actor).Count, Is.EqualTo(world.Residents.GetRecentActivity(actor).Count), "Restore must not add a second completion record");
                if (scenario != "natural-drink" && scenario != "toilet-feces")
                    Assert.That(saved.residents.actors.Single(row => row.id == actor).impressions.Any(effect => effect.source.StartsWith("primitive:", StringComparison.Ordinal) && effect.amount < 0), Is.True, "Actual primitive-care discomfort must be present and saved");
                bool passed = maxNeed > .30;
                if (scenario == "warehouse-food")
                {
                    Assert.That(world.Facilities.TryGetSnapshot("응급 식량 창고", out var stock), Is.True);
                    Assert.That(stock.Inventory.Count("food:grain"), Is.Zero, "Both real meals spend the two available portions.");
                    foreach (string id in new[] { actor, "다음 식사 주민" })
                    {
                        Assert.That(world.Residents.TryRead(id, out var eater), Is.True);
                        Assert.That(eater.Meals, Is.EqualTo(1), "A portion must not be reused by another eater.");
                    }
                }
                if (scenario == "outdoor-relief") passed &= peakPollution >= 8;
                if (scenario == "toilet-feces")
                {
                    Assert.That(world.Facilities.TryGetSnapshot("관찰 화장실", out var latrine), Is.True);
                    Assert.That(restored.Facilities.TryGetSnapshot("관찰 화장실", out var restoredLatrine), Is.True);
                    int visits = world.Residents.GetRecentActivity(actor).Where(row => row.KindId == "journal:facility-use" && row.Description.Contains("관찰 화장실")).Sum(row => row.Count);
                    visits += world.Residents.GetRecentActivity("다음 이용 주민").Where(row => row.KindId == "journal:facility-use" && row.Description.Contains("관찰 화장실")).Sum(row => row.Count);
                    Assert.That(visits, Is.EqualTo(2), "Both actual users must complete the dry latrine.");
                    Assert.That(latrine.Inventory.Count("raw-feces"), Is.EqualTo(visits));
                    Assert.That(restoredLatrine.Inventory.Count("raw-feces"), Is.EqualTo(visits));
                    Assert.That(world.Liquids.TotalUnits, Is.LessThanOrEqualTo(waterBefore), "The dry latrine never creates flush water.");
                }
                if (scenario == "rough-wash" || scenario == "natural-drink") passed &= world.Liquids.TotalUnits < waterBefore;
                if (!passed) failures.Add(scenario);
                report.WriteLine(FormattableString.Invariant($"{(passed?"PASS":"FAIL")} {scenario}: need .03 -> max {maxNeed:F3}, mood {before.Mood:F3} -> min {minMood:F3}; water {waterBefore}->{world.Liquids.TotalUnits}; pollution {peakPollution:F3}; journal {world.Residents.GetRecentActivity(actor).Count}; save restore PASS; frames {frame}."));
                void Add(string id, int x)
                {
                    Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(x,8), 12, bodyPlanId:"body:human",
                        origin:new CharacterOriginProfile(42,Array.Empty<InitialProficiency>(),id,"beastfolk")), Is.True);
                    Assert.That(world.Residents.TryEnroll(id), Is.True);
                    Assert.That(world.TryGrantStartingEquipmentForSetup(id,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt","equipment-item:clothing:trousers"}),Is.True);
                }
            }
            Assert.That(failures, Is.Empty, "Missing actual primitive-care recovery/cost: " + string.Join(",", failures));
        }
    }
}
