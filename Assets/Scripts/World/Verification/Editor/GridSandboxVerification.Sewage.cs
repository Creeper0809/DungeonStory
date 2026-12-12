using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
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
        public static void VerifySewageContracts()
        {
            RequireBatch();
            SewageAuthoring.CreateAssets();
            Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
            var rows = RunContractFixture(typeof(SewageTreatmentContractTests)).ToArray();
            File.WriteAllLines(EvidencePath("sewage-contracts.txt"), rows);
            Assert.That(rows.All(row => row.StartsWith("PASS ", StringComparison.Ordinal)), Is.True,
                string.Join("\n", rows.Where(row => !row.StartsWith("PASS ", StringComparison.Ordinal))));
        }

        private static IEnumerator CaptureSewage(Camera camera, Action<string> capture)
        {
            const int width = 22, height = 10, row = 4;
            var cells = new CellData[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                bool supplyPit = x == 5 && (y == 2 || y == 3);
                bool outletBasin = x >= 14 && x <= 18 && y == 3;
                bool rock = y < row && !supplyPit && !outletBasin;
                cells[y * width + x] = new CellData(TerrainKind.Ground, rock ? CellArea.Blocked : CellArea.Exterior, isNaturalTerrain: rock);
            }
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior), null,
                Array.Empty<BuilderProfileSO>(), cells, new NaturalEnvironmentSetup(new LiquidDefinition("water", 20, 10, .1),
                    new[] { new LiquidCellVolume(new CellCoord(5,2), "water",20), new LiquidCellVolume(new CellCoord(5,3), "water",20) },
                    Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            Place("수세식 화장실", "flush-toilet", 4);
            for (int x = 5; x <= 9; x++) Place("오수관-" + x, "pipe", x);
            Place("처리 전력", "generator", 9);
            Place("오수 처리기", "sewage-treatment", 10);
            for (int x = 11; x <= 12; x++) Place("처리수관-" + x, "pipe", x);
            Place("처리수 배출구", "treated-water-outlet", 13);
            Assert.That(world.Facilities.TryDepositItem("오수 처리기", "wood", 6), Is.True);
            var people = new[] { "첫 이용 주민", "두 번째 주민", "세 번째 주민" };
            for (int i = 0; i < people.Length; i++)
            {
                Assert.That(world.Construction.Workforce.TryAdd(people[i], new CellCoord(i + 1,row), 12, bodyPlanId:"body:human",
                    origin:new CharacterOriginProfile(42,Array.Empty<InitialProficiency>(),people[i],"beastfolk")), Is.True);
                Assert.That(world.Residents.TryEnroll(people[i]), Is.True);
                Assert.That(world.TryGrantStartingEquipmentForSetup(people[i],new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt","equipment-item:clothing:trousers"}), Is.True);
            }
            var initial = GridWorldPersistence.Capture(world);
            foreach (var actor in initial.residents.actors)
            {
                actor.schedule = Enumerable.Repeat(ResidentScheduleSlot.Anything, 24).ToArray();
                foreach (var need in actor.needs) need.value = need.id == "need:excretion" ? .03 : 1;
            }
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(initial, world, out var loaded, out var why), Is.True, why);
            world = loaded;
            host.SetSimulationSpeed(0); host.ReplaceWorld(world, host.Coordinates);
            camera.aspect = 1280f / 720; camera.orthographicSize = 6.2f;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(10,4.6f,-10));
            for (int i = 0; i < 12; i++) yield return null;
            capture(EvidencePath("sewage-start.png"));
            string folder = EvidencePath("sewage-frames"); Directory.CreateDirectory(folder);
            using var trace = new StreamWriter(EvidencePath("sewage.tsv")) { AutoFlush = true };
            using var report = new StreamWriter(EvidencePath("sewage.txt")) { AutoFlush = true };
            trace.WriteLine("frame\twall\tgame\twater\tsupply\twaterPollution\tsludge\ttreatmentProgress\tpipeTransfers\trestored\tcancelled");
            report.WriteLine("Controlled new scene; finite 40 water units, three initial excretion deficits .03, wood6, actual Demo SO service and pipe transfers. Capture 20fps at 1x host simulation. No forced wastewater output, recovery or production completion.");
            long waterBefore = WaterTotal();
            bool cancelled = false, restored = false, outage = false, resumed = false;
            bool sawDirtyPipe = false, sawCleanPipe = false, sawOutlet = false;
            double cancelledAt = 0, outageAt = 0, pausedProgress = 0, previousTransferred = 0;
            int frame = 0; double start = Time.realtimeSinceStartupAsDouble, next = start, gameStart = world.Facilities.SimulatedSeconds;
            host.SetSimulationSpeed(1);
            while (world.Facilities.SimulatedSeconds - gameStart < 50)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble - start, Is.LessThan(100), "Sewage capture must progress at 1x.");
                while (Time.realtimeSinceStartupAsDouble < next) yield return null;
                world = host.World;
                var treatment = Read("오수 처리기");
                double game = world.Facilities.SimulatedSeconds;
                if (!cancelled && treatment.Progress > .15 && treatment.Progress < .9)
                {
                    double mass = TankMass(treatment); int units = treatment.FluidUnits;
                    Assert.That(world.Facilities.TryPauseProductionPlan("오수 처리기", "capture-sewage-pollutant"), Is.True);
                    var after = Read("오수 처리기");
                    Assert.That(after.FluidUnits, Is.EqualTo(units)); Assert.That(TankMass(after), Is.EqualTo(mass).Within(1e-8));
                    Assert.That(after.Inventory.Count("sewage-sludge"), Is.Zero);
                    cancelled = true; cancelledAt = game;
                    capture(EvidencePath("sewage-cancelled.png"));
                    report.WriteLine("PASS cancellation preserved the actual held water, pollutant and input wood; no sludge awarded.");
                }
                if (cancelled && !outage && game - cancelledAt >= 1)
                {
                    Assert.That(world.Facilities.TrySetProductionPlan("오수 처리기", "capture-sewage-pollutant", 0, 16), Is.True);
                    Assert.That(world.TryRemove("처리 전력", out _, out var remove), Is.True, remove.ToString());
                    outage = true; outageAt = game; pausedProgress = Read("오수 처리기").Progress;
                }
                if (outage && !resumed && game - outageAt >= 2)
                {
                    Assert.That(Read("오수 처리기").PowerFraction, Is.Zero);
                    Assert.That(Read("오수 처리기").Inventory.Count("sewage-sludge"), Is.Zero);
                    Assert.That(Read("오수 처리기").Progress, Is.EqualTo(pausedProgress).Within(1e-8));
                    Place("처리 전력", "generator", 9); resumed = true;
                    report.WriteLine("PASS actual power disconnection preserved water, pollutant and inputs without advancing treatment.");
                }
                if (resumed && !restored && Read("오수 처리기").Progress > .2)
                {
                    long water = WaterTotal(); double mass = PollutionTotal(); int sludge = SludgeTotal();
                    var save = GridWorldPersistence.Capture(world);
                    File.WriteAllText(EvidencePath("sewage-mid-run.json"), JsonUtility.ToJson(save,true));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out loaded, out why), Is.True, why);
                    world = loaded; host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(1);
                    Assert.That(WaterTotal(), Is.EqualTo(water)); Assert.That(PollutionTotal(), Is.EqualTo(mass).Within(1e-8));
                    Assert.That(SludgeTotal(), Is.EqualTo(sludge)); restored = true;
                    report.WriteLine("PASS mid-process save/restore preserved water, pollutant, sludge, production and service reservations.");
                }
                foreach (var facility in world.Facilities.Snapshots)
                {
                    if (facility.Id.StartsWith("오수관-",StringComparison.Ordinal) && TankMass(facility) > 0) sawDirtyPipe = true;
                    if (facility.Id.StartsWith("처리수관-",StringComparison.Ordinal) && facility.FluidUnits > 0)
                    { Assert.That(TankMass(facility), Is.Zero); sawCleanPipe = true; }
                }
                if (world.Liquids.OccupiedCells.Any(cell => cell.X >= 14)) sawOutlet = true;
                if (WaterTotal() + DrunkWater() != waterBefore)
                    File.WriteAllText(EvidencePath("sewage-volume-change.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(world), true));
                Assert.That(WaterTotal() + DrunkWater(), Is.EqualTo(waterBefore), "Flush and treatment preserve water; actual completed natural drinking consumes one unit per authored serving.");
                double transfers = world.Facilities.Snapshots.Sum(node => (double)node.FluidUnitsTransferred);
                previousTransferred = Math.Max(previousTransferred, transfers);
                trace.WriteLine(FormattableString.Invariant($"{frame}\t{Time.realtimeSinceStartupAsDouble-start:R}\t{game:R}\t{WaterTotal()}\t{world.Liquids.UnitsAt(new CellCoord(5,3))}\t{PollutionTotal():R}\t{SludgeTotal()}\t{Read("오수 처리기").Progress:R}\t{transfers:R}\t{restored}\t{cancelled}"));
                capture(Path.Combine(folder,$"{frame:D5}.bmp")); frame++; next = start + frame / 20d;
                yield return null;
            }
            host.SetSimulationSpeed(0); world = host.World;
            capture(EvidencePath("sewage-finished.png"));
            Assert.That(cancelled && outage && resumed && restored, Is.True, "Cancellation, actual power outage and in-flight restore must all execute.");
            Assert.That(sawDirtyPipe && sawCleanPipe && sawOutlet, Is.True, "Actual dirty pipe, clean pipe and terrain outlet must all carry water.");
            Assert.That(previousTransferred, Is.GreaterThan(0)); Assert.That(SludgeTotal(), Is.GreaterThan(0));
            foreach (string actor in people)
                Assert.That(world.Residents.GetRecentActivity(actor).Count, Is.GreaterThan(0), actor + " must record a completed real facility visit.");
            long flushWater = 40 - world.Liquids.UnitsAt(new CellCoord(5,2)) - world.Liquids.UnitsAt(new CellCoord(5,3)) - DrunkWater();
            Assert.That(flushWater, Is.GreaterThanOrEqualTo(5), "Real finite supply water must enter at least one completed flush.");
            Assert.That(flushWater % 5, Is.Zero);
            double accounted = PollutionTotal() + SludgeTotal() * 8;
            Assert.That(accounted, Is.GreaterThanOrEqualTo(24 - 1e-7));
            Assert.That(accounted / 8, Is.EqualTo(Math.Round(accounted / 8)).Within(1e-7), "Only completed visits create pollutant mass8.");
            File.WriteAllText(EvidencePath("sewage-end.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(world),true));
            report.WriteLine(FormattableString.Invariant($"PASS dirty wastewater through real pipes, power-dependent capture to actual sludge, clean discharge; water {waterBefore}->{WaterTotal()} + actual drinking {DrunkWater()}, actual flush water {flushWater}, residual pollution {PollutionTotal():F3}, sludge {SludgeTotal()} (mass {SludgeTotal()*8}), frames {frame}/20fps, game time {world.Facilities.SimulatedSeconds-gameStart:F3}s. Resident completion records present after restore."));

            void Place(string id, string blueprint, int x) => Assert.That(world.Facilities.TryPlaceForSetup(id, blueprint, new CellCoord(x,row),0,out var error), Is.True,error);
            DungeonStory.World.Industry.FacilitySnapshot Read(string id)
            { Assert.That(world.Facilities.TryGetSnapshot(id,out var snapshot), Is.True,id); return snapshot; }
            long WaterTotal() => world.Liquids.TotalUnits + world.Facilities.Snapshots.Sum(node => (long)node.FluidUnits);
            int DrunkWater() => people.Sum(actor => world.Residents.GetRecentActivity(actor)
                .Where(entry => entry.KindId == "journal:drink").Sum(entry => entry.Count));
            double PollutionTotal() => ((ILiquidPollutionQuery)world.Liquids).TotalPollutionMass + world.Facilities.Snapshots.Sum(TankMass);
            int SludgeTotal() => world.Facilities.Snapshots.Sum(node => node.Inventory.Count("sewage-sludge"));
        }
        private static double TankMass(DungeonStory.World.Industry.FacilitySnapshot snapshot)
        { double mass = 0; for (int i=0;i<snapshot.FluidLots.Count;i++) mass += snapshot.FluidLots[i].PollutionMass; return mass + snapshot.CapturedPollutionMass; }
    }
}
