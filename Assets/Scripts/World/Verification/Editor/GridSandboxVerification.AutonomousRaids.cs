using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Campaign;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyAutonomousRaids()
        {
            RequireBatch();
            bool failed = false;
            using (var results = new StreamWriter(EvidencePath("autonomous-contracts.txt")) { AutoFlush = true })
            {
                foreach (var fixture in new[] { typeof(AutonomousRaidContractTests), typeof(RaidOriginSupplyContractTests),
                    typeof(CampaignPacingTests), typeof(FirstRaidContractTests), typeof(RaidPlanContractTests), typeof(RaidObjectiveContractTests) })
                    foreach (string result in RunContractFixture(fixture))
                    {
                        results.WriteLine(result);
                        failed |= !result.StartsWith("PASS ", StringComparison.Ordinal);
                    }
            }
            var scenario = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            RunAutonomousRaidTrial(scenario);
            Assert.That(failed, Is.False, "See autonomous-contracts.txt.");
        }

        private static void RunAutonomousRaidTrial(DemoScenarioSO scenario)
        {
            using var report = new StreamWriter(EvidencePath("autonomous-raid-trace.txt")) { AutoFlush = true };
            report.WriteLine("Demo seed 61429, default home, no player orders or injected discovery.");
            var draft = scenario.CreateDraft(61429);
            Assert.That(draft.TryChooseSettlement(draft.Region.Home, out var reason), Is.True, reason);
            var world = scenario.CreateWorld(draft, out var inputs);
            GridWorldSaveData Snapshot() => GridWorldPersistence.CaptureForSceneReload(world);
            void Reload(GridWorldSaveData snapshot)
            {
                var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(snapshot));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out var failure), Is.True, failure);
                world = restored;
            }
            var initial = Snapshot();
            Assert.That(initial.strategicCampaign.autonomyVersion, Is.EqualTo(1));
            string legacy = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAID_LEGACY");
            if (!string.IsNullOrEmpty(legacy))
            {
                var oldWorld = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(legacy));
                Assert.That(oldWorld.strategicCampaign.autonomyVersion, Is.Zero);
                Reload(oldWorld);
                var adopted = Snapshot();
                Assert.That(adopted.strategicCampaign.autonomyVersion, Is.EqualTo(1));
                Assert.That(adopted.strategicCampaign.now, Is.EqualTo(oldWorld.strategicCampaign.now).Within(.0001));
                CollectionAssert.AreEquivalent(oldWorld.strategicCampaign.sources.Select(s => (s.source, s.sequence)),
                    adopted.strategicCampaign.sources.Select(s => (s.source, s.sequence)));
                report.WriteLine("PASS prior demo save, campaign clock and issued sequences preserved.");
                Reload(initial);
            }
            string withdrawal = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAID_WITHDRAWAL");
            if (!string.IsNullOrEmpty(withdrawal))
            {
                var priorSave = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(withdrawal));
                Assert.That(priorSave.defense.raidSchedule, Is.Not.Empty);
                Reload(priorSave);
                Assert.That(Snapshot().defense.raidSchedule, Is.Empty);
                report.WriteLine("PASS prior withdrawal checkpoint restored and its empty local schedule retired.");
                Reload(initial);
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool scouted = false, observed = false, reported = false, attacked = false;
            long scoutId = 0;
            bool arrived = false;
            string previous = null;
            double initialAwareness = world.CampaignProgress.ReadAwareness();
            for (int tick = 0; tick < 60000; tick++)
            {
                world.Tick(.2, inputs);
                var signal = world.CampaignProgress.ReadRaidSignal();
                var first = world.CampaignProgress.ReadFirstRaid();
                bool known = world.Defense.PlanQuery.TryReadPlan(signal.PlanId, out var plan);
                if (tick % 10 == 0)
                {
                    var status = $"{signal.Kind} plan={signal.PlanId} site={plan.SourceSiteId} marching={plan.Marching} problem={plan.Problem} local={world.Defense.ActiveCount} entered={world.Defense.Entered} first={first.Phase}";
                    if (status != previous || tick % 1500 == 0)
                    {
                        var campaign = Snapshot().strategicCampaign;
                        report.WriteLine($"t={campaign.now:0.0} wall={watch.Elapsed.TotalSeconds:0.0} {status} leads=" +
                            string.Join(" ", campaign.autonomy.sites.Select(s => $"{s.site}:{s.leads:F3}/{s.confidence:F3}/{s.returned}")));
                        previous = status;
                    }
                }
                if (!scouted && signal.Kind == RaidSignalKind.Scouting)
                {
                    Assert.That(known && plan.Planned == 1 && first.Phase == FirstRaidPhase.Waiting, Is.True);
                    scoutId = signal.PlanId;
                    var outgoing = Snapshot();
                    File.WriteAllText(EvidencePath("raid-scout.json"), JsonUtility.ToJson(outgoing));
                    Reload(outgoing);
                    Assert.That(world.CampaignProgress.ReadRaidSignal().PlanId, Is.EqualTo(scoutId));
                    scouted = true;
                }
                if (scouted && !observed && world.Defense.Entered > 0 && tick % 5 == 0)
                {
                    var local = Snapshot();
                    if (local.strategicCampaign.autonomy.sites.Any(s => s.planId == scoutId && !string.IsNullOrEmpty(s.observer)))
                    {
                        Assert.That(world.CampaignProgress.ReadAwareness(), Is.LessThanOrEqualTo(initialAwareness));
                        Assert.That(local.defense.raidSchedule.Any(p => p.remaining == 0 && !local.defense.invaders.Any(a => a.planId == p.planId)), Is.False);
                        report.WriteLine("PASS observation without a delivered report, JSON reload during withdrawal.");
                        File.WriteAllText(EvidencePath("raid-observed.json"), JsonUtility.ToJson(local));
                        Reload(local);
                        observed = true;
                    }
                }
                if (observed && !reported && tick % 5 == 0 && world.Defense.ActiveCount == 0 && world.CampaignProgress.ReadAwareness() > initialAwareness)
                {
                    var returned = Snapshot();
                    if (returned.strategicCampaign.autonomy.sites.Any(s => s.confidence > 0))
                    {
                        report.WriteLine($"PASS report t={returned.strategicCampaign.now} awareness={world.CampaignProgress.ReadAwareness()}");
                        reported = true;
                    }
                }
                if (!attacked && signal.Kind == RaidSignalKind.Mobilizing)
                {
                    Assert.That(reported || observed && Snapshot().strategicCampaign.autonomy.sites.Any(s => s.confidence > 0), Is.True,
                        "No strike without actual reconnaissance and a returning witness.");
                    Assert.That(known && first.Phase == FirstRaidPhase.Active && first.PlanId == signal.PlanId && first.PlanId != scoutId, Is.True);
                    var attack = Snapshot();
                    report.WriteLine($"PASS attack t={attack.strategicCampaign.now} plan={plan.PlanId} strength={plan.Planned}");
                    File.WriteAllText(EvidencePath("raid-attack.json"), JsonUtility.ToJson(attack));
                    Reload(attack);
                    attacked = true;
                }
                if (!arrived && attacked && world.Defense.Entered > 1 && world.Defense.ActiveCount > 0)
                {
                    var arrival = Snapshot();
                    Assert.That(arrival.defense.invaders.Any(actor => actor.planId == first.PlanId), Is.True);
                    report.WriteLine($"PASS hostile arrival t={arrival.strategicCampaign.now} entered={world.Defense.Entered} wall={watch.Elapsed.TotalSeconds}");
                    File.WriteAllText(EvidencePath("raid-arrival.json"), JsonUtility.ToJson(arrival));
                    Reload(arrival);
                    arrived = true;
                }
                if (arrived && world.Defense.CoreStrikes > 0)
                {
                    var impact = Snapshot();
                    report.WriteLine($"PASS dungeon core strike t={impact.strategicCampaign.now} strikes={impact.defense.coreStrikes} entered={impact.defense.entered}");
                    return;
                }
                if (world.DemoEnded || watch.Elapsed.TotalSeconds > 145) break;
            }
            File.WriteAllText(EvidencePath("raid-stop.json"), JsonUtility.ToJson(Snapshot()));
            Assert.Fail("No confirmed hostile arrival and core strike. See autonomous-raid-trace.txt and raid-stop.json.");
        }

        private static IEnumerable CaptureRaidHud(DemoScenarioSO scenario, VisualElement root)
        {
            RunAutonomousRaidTrial(scenario);
            var tools = host.GetComponent<GridSandboxTools>();
            var scene = tools.CaptureCheckpoint();
            scene.speed = 0;
            foreach (string step in new[] { "scout", "attack", "arrival" })
            {
                scene.world = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(EvidencePath("raid-" + step + ".json")));
                tools.PrepareCheckpoint(scene, scenario, out _)();
                if (step == "arrival")
                {
                    var visitor = scene.world.defense.invaders.First(v => v.planId == scene.world.strategicCampaign.firstRaid.planId);
                    var cell = visitor.cell.Coordinate;
                    host.WorldCamera.orthographicSize = 6;
                    host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                        new Vector3(cell.X + .5f, cell.Y + 2.5f, -10));
                }
                foreach (var frame in DemoRunFrames(16)) yield return frame;
                var letter = root.Q("first-raid-warning");
                Assert.That(letter, Is.Not.Null, step);
                Assert.That(letter.worldBound.width, Is.GreaterThan(20), step);
                var history = root.Q<ScrollView>("event-notifications");
                Assert.That(letter.parent, Is.SameAs(history.parent), step);
                Assert.That(letter.worldBound.yMax, Is.LessThanOrEqualTo(history.worldBound.yMin + 1), step);
                foreach (var row in history.Query<Button>("discovery-read").ToList())
                    Assert.That(row.parent.worldBound.height, Is.GreaterThanOrEqualTo(row.worldBound.height), step);
                Assert.That(letter.Query<Label>().ToList().Any(l => l.text.Contains(step == "scout" ? "정찰" : "토벌")), Is.True, step);
                SaveDemoGame("raid-" + step + ".png");
            }
        }
    }
}
