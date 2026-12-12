using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FortGateCardinalityContractTests
    {
        [Test]
        public void AuthoredScoutingOpensGateAndWithdrawsWithTheSameBodies()
        {
            bool operated = false;
            foreach (var frame in ExpeditionContractTests.Frames())
            {
                if (frame.moment != "quiet-gate") continue;
                var world = frame.world;
                Assert.That(world.Campaign.TryReadGateSummary(ExpeditionContractTests.Fort, out var summary), Is.True);
                Assert.That(summary.AllOpen, Is.True);
                var before = world.CaptureCheckpoint(false);
                world = ProductionOrderTests.Reload(world);
                foreach (string id in ExpeditionContractTests.ScoutCompany)
                    Assert.That(world.CaptureCheckpoint(false).construction.workers.Single(worker => worker.id == id).body.parts.Select(part => part.health),
                        Is.EqualTo(before.construction.workers.Single(worker => worker.id == id).body.parts.Select(part => part.health)));
                Assert.That(world.Campaign.TryWithdraw(out var reason), Is.True, reason);
                for (int i = 0; i < 1800 && world.Campaign.Phase != ExpeditionPhase.Home; i++)
                    world.Tick(.1, new DungeonStory.World.Environment.EnvironmentStepInputs(20, 70));
                Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
                world = ProductionOrderTests.Reload(world);
                Assert.That(world.Campaign.TryReadGateSummary(ExpeditionContractTests.Fort, out summary), Is.True);
                Assert.That(summary.AllOpen, Is.True);
                foreach (string id in ExpeditionContractTests.ScoutCompany)
                    Assert.That(world.Residents.GetRecentActivity(id).Where(entry => entry.Description.Contains("성문을 열었다")).Sum(entry => entry.Count), Is.EqualTo(1));
                operated = true;
                break;
            }
            Assert.That(operated, Is.True);
        }

        private const string Fort = "fort:gate-cardinality";
        private static readonly string[] Company = { "scout-a", "scout-b", "reserve" };
        private sealed class Roster : IExpeditionRoster
        {
            private readonly HashSet<string> away = new();
            internal readonly List<string> Records = new();
            public double Walking(string id) => 1;
            public void AdvanceNeeds(string id, double seconds, bool working) { }
            public bool CanLeave(string id) => Company.Contains(id) && !away.Contains(id);
            public bool TryLeave(string id) => CanLeave(id) && away.Add(id);
            public bool TryRestoreAway(string id) => Company.Contains(id) && away.Add(id);
            public void Return(string id) => away.Remove(id);
            public bool TryHit(string id, uint seed, double fraction) => false;
            public bool TryReadCondition(string id, out bool down, out bool wounded) { down = wounded = false; return Company.Contains(id); }
            public void Record(string id, string detail, (string site, CellCoord cell)? field) => Records.Add(detail);
        }
        private sealed class Guards : IExpeditionGuards
        {
            public void Bind(string id, string fort, string entry, bool expectExisting, string species = null) => throw new InvalidOperationException("This fortress has no guards.");
            public string SelectAtPost(string id, double seconds, string food, bool foodAvailable, bool bedAvailable, bool working, out string servingActivity) => throw new InvalidOperationException();
            public string BeginRest(string id) => throw new InvalidOperationException();
            public bool AdvanceRest(string id, string activity, double seconds, ref double elapsed, out bool completed) => throw new InvalidOperationException();
            public bool TryRead(string id, out ExpeditionGuardCondition state) { state = default; return false; }
            public bool TryHit(string id, uint seed, double fraction) => false;
            public bool TryEat(string id, string item, string activity, string fort, CellCoord cell) => false;
            public bool CanCapture(string id, string prison, string escort) => false;
            public bool TryCapture(string id, string fort, string escort, CellCoord cell, string prison, out string reason) { reason = "No guards."; return false; }
            public bool ReturnCaptured(string id, Predicate<string> returningEscort) => false;
            public void RestoreLegacyReadiness(string id, double fraction) => throw new InvalidOperationException();
        }
        private sealed class Fixture
        {
            internal readonly FortDefinition Fort;
            internal readonly Roster Roster = new();
            internal readonly ExpeditionSimulation Simulation;
            internal ExpeditionMap Map => Simulation.Map;
            internal Fixture(FortDefinition fort)
            {
                Fort = fort; Simulation = new ExpeditionSimulation(Roster, () => true, new Guards());
                var region = HexWorld.Generate(new HexWorldDefinition(2, 2, 1, "road",
                    new[] { new HexTerrain("road", "길", 1, 1, true, 0xbda780) },
                    new[] { new HexSiteRule(Fort.Id, Fort.Label, 1, 2, true) }), 61429);
                Simulation.Configure(new[] { fort }, region, new TravelPartyDefinition("expedition", "원정대", "player", new TravelProfile("walking", 1), true));
            }
            internal void Until(Func<bool> condition)
            {
                for (int i = 0; i < 400 && !condition(); i++) Simulation.Advance(.1);
                Assert.That(condition(), Is.True, "원정 상태: " + Map.Phase);
            }
            internal void Depart()
            {
                Assert.That(Map.TryDepart(Fort.Id, Company, ExpeditionMode.Direct, out var reason, Map.IsCaptured(Fort.Id) ? Fort.Id : null), Is.True, reason);
                Until(() => Map.Phase == ExpeditionPhase.Siege);
            }
            internal ExpeditionCheckpoint Save() => JsonUtility.FromJson<ExpeditionCheckpoint>(JsonUtility.ToJson(Simulation.Capture()));
            internal Fixture Reload()
            {
                var next = new Fixture(Fort); next.Simulation.Restore(Save(), WorldCheckpoint.CurrentVersion);
                Assert.That(next.Roster.Records, Is.Empty, "복원은 활동 기록을 다시 발행하지 않습니다.");
                return next;
            }
        }
        private static FortEntrance Entry(string id, int x, bool requires = false, bool targets = false, string gate = null) =>
            new(id, id, new CellCoord(x, 0), new CellCoord(x, 0), requires, targets, 0, 1, 0, gate);
        private static FortGate[] Gates(int count) => Enumerable.Range(0, count)
            .Select(i => new FortGate("gate-" + i, new CellCoord(2 + i * 3, 0), new CellCoord(3 + i * 3, 0), new CellCoord(1 + i * 3, 0))).ToArray();
        private static FortLayout Layout(FortGate[] gates, FortEntrance[] entries) => new(10, 3,
            Enumerable.Range(0, 10).Select(x => new CellCoord(x, 0)).ToArray(), Array.Empty<BoundaryCoord>(), Array.Empty<TraversalLink>(),
            Array.Empty<CellCoord>(), new CellCoord(2, 0), new CellCoord(3, 0), new CellCoord(1, 0), new CellCoord(8, 0),
            new CellCoord(0, 0), new CellCoord(1, 0), 1, .1, .1, .1, entries,
            shell: Enumerable.Repeat(CellArea.Interior, 30).ToArray(), gates: gates, usesLegacyPatrol: false);
        private static FortDefinition Definition(FortLayout layout, double capture = 100) =>
            new(Fort, "성문 검사 요새", .5, .5, .1, .2, capture, layout, new CellCoord(8, 0), "ration", 0);
        private static void Summary(ExpeditionMap map, int total, int open)
        {
            Assert.That(map.TryReadGateSummary(Fort, out var summary), Is.True);
            Assert.That(summary.TotalCount, Is.EqualTo(total)); Assert.That(summary.OpenCount, Is.EqualTo(open));
            Assert.That(summary.AnyOpen, Is.EqualTo(open > 0)); Assert.That(summary.AllOpen, Is.EqualTo(total > 0 && open == total));
        }

        [Test]
        public void IndependentTravelRejectsAStaffedFortBeforeChangingItsConfiguredWorld()
        {
            var emptyLayout = Layout(Array.Empty<FortGate>(), new[] { Entry("open", 0) });
            var f = new Fixture(Definition(emptyLayout));
            var originalRegion = f.Map.Region;
            var originalForts = f.Map.Forts;
            var guardedEntry = new FortEntrance("guarded", "수비 진입로", new CellCoord(0, 0), new CellCoord(0, 0), false, false, 1, 1, 0);
            var guardedLayout = Layout(Array.Empty<FortGate>(), new[] { guardedEntry });
            var guarded = new FortDefinition(Fort, "수비대 요새", .5, .5, .1, .2, 2, guardedLayout,
                new CellCoord(8, 0), "ration", 0, guardSpecies: "human", ownerFaction: "enemy");
            var player = new TravelPartyDefinition("expedition", "원정대", "player", new TravelProfile("walking", 1), true);
            Assert.Throws<ArgumentException>(() => f.Simulation.Configure(new[] { guarded }, originalRegion, player));
            Assert.That(f.Map.Forts, Is.SameAs(originalForts));
            Assert.That(f.Map.Forts.Single(), Is.SameAs(f.Fort));
            Assert.That(f.Map.Region, Is.SameAs(originalRegion));
            Assert.That(f.Map.Phase, Is.EqualTo(ExpeditionPhase.Home));
            Assert.That(f.Map.Members, Is.Empty);
            foreach (var actor in Company) Assert.That(f.Roster.CanLeave(actor), Is.True);
            f.Depart();
            Summary(f.Map, 0, 0);
        }

        [Test]
        public void ExplicitNoGateFortCanBeAssaultedReturnedAndRevisitedAfterJsonRestore()
        {
            var entry = Entry("open", 0); var layout = Layout(Array.Empty<FortGate>(), new[] { entry });
            Assert.That(layout.Gates, Is.Empty);
            Assert.That(layout.TryGetGateFor(entry, out _), Is.False);
            Assert.Throws<ArgumentException>(() => layout.GateFor(entry));
            Assert.That(layout.TryGetGateFor(null, out _), Is.False);
            Assert.Throws<ArgumentException>(() => layout.GateFor(null));
            Assert.Throws<InvalidOperationException>(() => { _ = layout.GateOutside; });
            Assert.Throws<InvalidOperationException>(() => { _ = layout.GateInside; });
            Assert.Throws<InvalidOperationException>(() => { _ = layout.Lever; });
            var f = new Fixture(Definition(layout, 2)); f.Depart(); Summary(f.Map, 0, 0);
            Assert.Throws<InvalidOperationException>(() => { _ = f.Map.GateProgress; });
            Assert.Throws<InvalidOperationException>(() => { _ = f.Map.GateOpen; });
            Assert.That(f.Map.TryDeploy(entry.Id, new[] { Company[0] }, ExpeditionOrder.Assault, out var reason), Is.True, reason);
            f.Until(() => f.Map.ObjectiveProgress > 0);
            f = f.Reload();
            Assert.That(f.Map.TryWithdraw(out reason), Is.True, reason);
            f.Until(() => f.Map.Phase == ExpeditionPhase.Home);
            Assert.That(f.Map.IsCaptured(Fort), Is.False); Summary(f.Map, 0, 0);
            f = f.Reload(); f.Depart(); Summary(f.Map, 0, 0);
            Assert.That(f.Map.TryDeploy(entry.Id, new[] { Company[0] }, ExpeditionOrder.Assault, out reason), Is.True, reason);
            f.Until(() => f.Map.AwaitingTransfer);
            Assert.That(f.Map.IsCaptured(Fort), Is.True); Summary(f.Map, 0, 0);
            f = f.Reload();
            Assert.That(f.Map.TryTransferHome(out reason), Is.True, reason);
            f.Until(() => f.Map.Phase == ExpeditionPhase.Home);
            Assert.That(f.Map.IsCaptured(Fort), Is.True); Summary(f.Map, 0, 0);
        }

        [Test]
        public void TwoGatesOpenIndependentlyAndClosedEntryCannotUseAnotherOpenGate()
        {
            var gates = Gates(2);
            var a = Entry("operate-a", 0, targets: true, gate: gates[0].Id);
            var b = Entry("operate-b", 4, targets: true, gate: gates[1].Id);
            var through = Entry("through-b", 5, requires: true, gate: gates[1].Id);
            var unlinked = Entry("open", 8);
            var layout = Layout(gates, new[] { a, b, through, unlinked });
            Assert.That(layout.TryGetGateFor(a, out var linked), Is.True); Assert.That(linked, Is.SameAs(gates[0]));
            Assert.That(layout.TryGetGateFor(unlinked, out _), Is.False);
            Assert.Throws<ArgumentException>(() => layout.GateFor(unlinked));
            Assert.Throws<InvalidOperationException>(() => { _ = layout.Lever; });
            Assert.Throws<InvalidOperationException>(() => { _ = layout.GateOutside; });
            Assert.Throws<InvalidOperationException>(() => { _ = layout.GateInside; });
            var f = new Fixture(Definition(layout)); f.Depart(); Summary(f.Map, 2, 0);
            Assert.Throws<InvalidOperationException>(() => { _ = f.Map.GateProgress; });
            Assert.Throws<InvalidOperationException>(() => { _ = f.Map.GateOpen; });
            Assert.That(f.Map.TryDeploy(a.Id, new[] { Company[0] }, ExpeditionOrder.OpenGateQuietly, out var reason), Is.True, reason);
            f.Until(() => f.Map.ReadGateProgress(gates[0]) == 1);
            Summary(f.Map, 2, 1); Assert.That(f.Map.ReadGateProgress(gates[1]), Is.Zero);
            Assert.That(f.Map.TryDeploy(through.Id, new[] { Company[2] }, ExpeditionOrder.Hold, out _), Is.False);
            foreach (bool crossed in new[] { false, true })
            {
                var invalid = f.Save(); var member = invalid.members.Single(row => row.id == Company[2]);
                member.entry = through.Id; member.x = 5; member.y = 0; member.order = ExpeditionOrder.Hold; member.crossedGate = crossed;
                var candidate = new Fixture(f.Fort);
                Assert.Throws<ArgumentException>(() => candidate.Simulation.Restore(invalid, WorldCheckpoint.CurrentVersion));
                Summary(f.Map, 2, 1); Assert.That(f.Map.ReadGateProgress(gates[1]), Is.Zero);
                Assert.That(f.Map.Members.Single(row => row.Id == Company[2]).EntryId, Is.Null.Or.Empty);
            }
            f = f.Reload(); Summary(f.Map, 2, 1);
            Assert.That(f.Map.ReadGateProgress(gates[0]), Is.EqualTo(1)); Assert.That(f.Map.ReadGateProgress(gates[1]), Is.Zero);
            Assert.That(f.Map.TryDeploy(b.Id, new[] { Company[1] }, ExpeditionOrder.OpenGateQuietly, out reason), Is.True, reason);
            f.Until(() => f.Map.ReadGateProgress(gates[1]) == 1); Summary(f.Map, 2, 2);
            f = f.Reload(); Summary(f.Map, 2, 2);
        }

        [Test]
        public void LegacyNullCreatesOneGateAndExplicitGateRequiresAnEntryReference()
        {
            var legacyEntry = Entry("operate", 0, targets: true);
            var legacy = Layout(null, new[] { legacyEntry });
            Assert.That(legacy.Gates.Count, Is.EqualTo(1));
            Assert.That(legacy.GateFor(legacyEntry), Is.SameAs(legacy.Gates[0]));
            Assert.That(legacy.GateOutside, Is.EqualTo(new CellCoord(2, 0)));
            Assert.Throws<ArgumentException>(() => Layout(Gates(1), new[] { legacyEntry }));
            Assert.Throws<ArgumentException>(() => Layout(Gates(2), new[] { legacyEntry }));
            var gates = Gates(1); var explicitEntry = Entry("operate", 0, targets: true, gate: gates[0].Id);
            var explicitLayout = Layout(gates, new[] { explicitEntry });
            Assert.That(explicitLayout.GateFor(explicitEntry), Is.SameAs(gates[0]));
            Assert.That(explicitLayout.Lever, Is.EqualTo(gates[0].Lever));
        }
    }
}
