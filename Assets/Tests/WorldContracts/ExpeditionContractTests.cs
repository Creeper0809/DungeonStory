using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ExpeditionContractTests
    {
        public const string Fort = "fort:east-watch", Lower = "lower-road", Upper = "upper-path", Gate = "gate";
        private static readonly string[] Scouts = { "한별", "다온" };
        private static readonly string[] MainForce = { "미르", "솔", "여울" };
        public static IReadOnlyList<string> ScoutCompany { get; } = Array.AsReadOnly(Scouts);
        public static IReadOnlyList<string> AssaultCompany { get; } = Array.AsReadOnly(MainForce);
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private const string HomeWorker = ResidentNeedTests.Person;
        private const double Step = .1;

        [Test]
        public static void ScoutsOpenGateAndAnotherCompanyTakesFort()
        {
            foreach (var _ in Frames()) { }
        }

        [Test]
        public static void DirectOrdersTakeFortAndPreserveCaptureAfterReload()
        {
            foreach (var _ in Frames(mainMode: ExpeditionMode.Direct)) { }
        }

        [Test]
        public static void SplitAssaultFightsBothGuardsAndReturnsWithActualWounds()
        {
            foreach (var _ in BattleFrames()) { }
        }

        public static IEnumerable<(GridWorld world, string moment)> BattleFrames(
            Action<ExpeditionMode, string[]> depart = null, Action<string, ExpeditionOrder, string[]> deploy = null)
        {
            var world = CreateWorld();
            yield return (world, "battle-map");
            if (depart == null) Assert.That(world.Campaign.TryDepart(Fort, MainForce, ExpeditionMode.Direct, out var failure), Is.True, failure);
            else depart(ExpeditionMode.Direct, MainForce);
            Assert.That(world.Campaign.Mode, Is.EqualTo(ExpeditionMode.Direct));
            yield return (world, "battle-outbound");
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege, "돌파대 도착");
            yield return (world, "battle-upper-ready");
            Send(Upper, new[] { MainForce[1] });
            yield return (world, "battle-lower-ready");
            Send(Lower, new[] { MainForce[0], MainForce[2] });
            bool restored = false, lowerDefeated = false, upperDefeated = false;
            int capturedStep = 0;
            for (int tick = 0; tick < 1800 && world.Campaign.Phase == ExpeditionPhase.Siege; tick++)
            {
                var before = world.Campaign.Members.ToDictionary(m => m.Id, m => m.Cell);
                double lower = world.Campaign.GuardRemaining(Lower), upper = world.Campaign.GuardRemaining(Upper);
                int wounds = world.Campaign.Members.Count(m => m.Wounded);
                world.Tick(Step, Ambient);
                var campaign = world.Campaign;
                if (campaign.Phase != ExpeditionPhase.Siege) break;
                Assert.That(campaign.Mode, Is.EqualTo(ExpeditionMode.Direct));
                Assert.That(campaign.Members.Any(m => m.Down), Is.False, "기존 수치의 돌파대가 쓰러졌습니다.");
                bool defeated = false;
                if (!lowerDefeated && campaign.GuardRemaining(Lower) == 0) { lowerDefeated = true; defeated = true; }
                if (!upperDefeated && campaign.GuardRemaining(Upper) == 0) { upperDefeated = true; defeated = true; }
                bool hit = (int)(lower * 10) != (int)(campaign.GuardRemaining(Lower) * 10) ||
                           (int)(upper * 10) != (int)(campaign.GuardRemaining(Upper) * 10) ||
                           campaign.Members.Count(m => m.Wounded) != wounds;
                if (defeated) yield return (world, "battle-guard-defeated");
                else if (hit) yield return (world, "battle-hit");
                else if (campaign.Members.Any(m => before[m.Id] != m.Cell)) yield return (world, "battle-step");
                else if (campaign.ObjectiveProgress * 5 >= capturedStep + 1)
                {
                    capturedStep++;
                    yield return (world, "battle-capture-progress");
                }
                if (!restored && campaign.Members.Any(m => m.Wounded))
                {
                    var source = ResidentNeedTests.Save(world);
                    double remainingLower = campaign.GuardRemaining(Lower), remainingUpper = campaign.GuardRemaining(Upper);
                    world = ProductionOrderTests.Reload(world);
                    Assert.That(world.Campaign.GuardRemaining(Lower), Is.EqualTo(remainingLower).Within(1e-8));
                    Assert.That(world.Campaign.GuardRemaining(Upper), Is.EqualTo(remainingUpper).Within(1e-8));
                    foreach (var member in world.Campaign.Members)
                        Assert.That(member.Cell, Is.EqualTo(campaign.Members.Single(m => m.Id == member.Id).Cell));
                    var target = ResidentNeedTests.Save(world);
                    foreach (var id in MainForce)
                    {
                        var parts = source.construction.workers.Single(w => w.id == id).body.parts;
                        var restoredParts = target.construction.workers.Single(w => w.id == id).body.parts;
                        foreach (var part in parts)
                            Assert.That(restoredParts.Single(p => p.slot == part.slot).health, Is.EqualTo(part.health).Within(1e-8));
                    }
                    restored = true;
                    yield return (world, "battle-restored");
                }
            }
            Assert.That(restored && lowerDefeated && upperDefeated, Is.True, "두 수비대와 실제 아군 피해를 확인해야 합니다.");
            Assert.That(world.Campaign.IsCaptured(Fort), Is.True);
            Assert.That(world.Campaign.ObjectiveProgress, Is.EqualTo(1));
            Assert.That(world.Campaign.Members.Any(m => m.Wounded), Is.True);
            yield return (world, "battle-captured");
            TransferCapturedParty(world);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "돌파대 귀환");
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Campaign.IsCaptured(Fort) && world.Campaign.LastCaptured, Is.True);
            Assert.That(world.Campaign.LastWounded, Is.GreaterThan(0));
            Assert.That(MainForce.Sum(id => Injury(world, id)), Is.GreaterThan(0));
            foreach (var id in MainForce) Assert.That(world.Residents.EnrolledResidents.Count(member => member == id), Is.EqualTo(1));
            yield return (world, "battle-home");

            void Send(string entry, string[] ids)
            {
                if (deploy == null) Assert.That(world.Campaign.TryDeploy(entry, ids, ExpeditionOrder.Assault, out var error), Is.True, error);
                else deploy(entry, ExpeditionOrder.Assault, ids);
                foreach (var id in ids) Assert.That(world.Campaign.Members.Single(m => m.Id == id).EntryId, Is.EqualTo(entry));
            }
        }

        public static IEnumerable<(GridWorld world, string moment)> Frames(
            Action<ExpeditionMode, string[]> depart = null, Action<string, ExpeditionOrder, string[]> deploy = null,
            Action withdraw = null, ExpeditionMode mainMode = ExpeditionMode.Automatic)
        {
            var world = CreateWorld();
            var fort = world.Campaign.Forts.Single(f => f.Id == Fort);
            var layout = fort.Layout;
            Assert.That(layout.IsFloor(layout.Lever) && layout.IsFloor(layout.Objective), Is.True);
            Assert.That(layout.CanStep(layout.GateOutside, layout.GateInside, false), Is.False);
            Assert.That(layout.CanStep(layout.GateOutside, layout.GateInside, true), Is.True);
            Assert.That(world.Campaign.IsGateOpen(Fort), Is.False);
            Assert.That(world.Campaign.TryDepart(Fort, new[] { Scouts[0], Scouts[0] }, ExpeditionMode.Direct, out _), Is.False);
            Assert.That(world.Campaign.TryDepart(Fort, new[] { Scouts[0], "missing-resident" }, ExpeditionMode.Direct, out _), Is.False);
            Assert.That(world.Campaign.TryDepart("missing-fort", Scouts, ExpeditionMode.Direct, out _), Is.False);
            Assert.That(world.Campaign.Members, Is.Empty);
            yield return (world, "scout-map");
            Depart(ExpeditionMode.Direct, Scouts);
            Assert.That(world.Research.TryQueue(ResearchContractTests.Medicine, out var reason), Is.True, reason);
            yield return (world, "scout-outbound");
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege, "잠입대 도착");
            Assert.That(world.Campaign.TryDeploy(Gate, Scouts, ExpeditionOrder.Assault, out _), Is.False);
            Assert.That(world.Campaign.TryDeploy("missing-entry", Scouts, ExpeditionOrder.Assault, out _), Is.False);
            Assert.That(world.Campaign.TryDeploy(Upper, new[] { Scouts[0], Scouts[0] }, ExpeditionOrder.OpenGateQuietly, out _), Is.False);
            Assert.That(world.Campaign.Members.All(m => string.IsNullOrEmpty(m.EntryId)), Is.True);
            yield return (world, "scout-siege");

            if (deploy == null) Assert.That(world.Campaign.TryDeploy(Upper, Scouts, ExpeditionOrder.OpenGateQuietly, out reason), Is.True, reason);
            else deploy(Upper, ExpeditionOrder.OpenGateQuietly, Scouts);
            Assert.That(world.Campaign.Members.All(m => m.EntryId == Upper && m.Cell == layout.EntranceCell(Upper)), Is.True);
            bool waited = false, passed = false, lever = false;
            CellCoord waitCell = default;
            string waitingId = null;
            var watchedFromCover = new HashSet<CellCoord>();
            for (int tick = 0; tick < 1800 && !world.Campaign.IsGateOpen(Fort); tick++)
            {
                var before = world.Campaign.Members.ToDictionary(m => m.Id, m => m.Cell);
                var previousGuard = world.Campaign.PatrolCell;
                int previousFacing = world.Campaign.PatrolFacing;
                world.Tick(Step, Ambient);
                var campaign = world.Campaign;
                Assert.That(campaign.AlarmRaised || campaign.IsCaptured(Fort), Is.False);
                Assert.That(campaign.Members.Any(m => m.Down || m.Wounded || m.CrossedGate), Is.False);
                foreach (var member in campaign.Members)
                    CheckStep(before[member.Id], member.Cell, campaign.GateOpen);

                bool moved = campaign.Members.Any(m => before[m.Id] != m.Cell);
                if (!waited && campaign.Members.Any(m => m.WaitingForPatrol))
                {
                    var scout = campaign.Members.First(m => m.WaitingForPatrol);
                    waitingId = scout.Id;
                    waitCell = scout.Cell;
                    Assert.That(before[waitingId], Is.EqualTo(waitCell));
                    Assert.That(campaign.PatrolSight, Is.GreaterThan(0));
                    var guards = campaign.PatrolCell;
                    for (int x = 0; x < layout.Width; x++)
                    for (int y = 0; y < layout.Height; y++)
                    {
                        var cell = new CellCoord(x, y);
                        if (layout.CanStep(waitCell, cell, false) && campaign.CanPatrolSee(cell))
                            watchedFromCover.Add(cell);
                    }
                    Assert.That(watchedFromCover, Is.Not.Empty, "다음 발을 디딜 수 있는 칸이 실제 순찰 시야에 있어야 합니다.");
                    Assert.That(campaign.CanPatrolSee(waitCell), Is.False, "잠입대는 시야 밖에서 기다려야 합니다.");
                    waited = true;
                    yield return (world, "patrol-wait");
                    var positions = campaign.Members.ToDictionary(m => m.Id, m => m.Cell);
                    int facing = campaign.PatrolFacing;
                    world = ProductionOrderTests.Reload(world);
                    Assert.That(world.Campaign.PatrolCell, Is.EqualTo(guards));
                    Assert.That(world.Campaign.PatrolFacing, Is.EqualTo(facing));
                    Assert.That(world.Campaign.Mode, Is.EqualTo(ExpeditionMode.Direct));
                    foreach (var m in world.Campaign.Members) Assert.That(m.Cell, Is.EqualTo(positions[m.Id]));
                    yield return (world, "sneak-restored");
                }
                else if (waited && !passed && campaign.Members.Single(m => m.Id == waitingId).Cell != waitCell)
                {
                    var freed = campaign.Members.Single(m => m.Id == waitingId).Cell;
                    Assert.That(watchedFromCover, Does.Contain(freed), "실제로 지나는 칸이 앞서 순찰대가 보던 칸이어야 합니다.");
                    Assert.That(campaign.CanPatrolSee(freed), Is.False);
                    passed = true;
                    yield return (world, "patrol-passed");
                }
                else if (!lever && campaign.Members.All(m => m.Cell == layout.Lever))
                {
                    lever = true;
                    yield return (world, "lever");
                }
                else if (moved) yield return (world, "sneak-step");
                else if (waited && !passed && (previousGuard != campaign.PatrolCell || previousFacing != campaign.PatrolFacing))
                    yield return (world, "patrol-turn");
            }
            Assert.That(waited && passed && lever, Is.True, "두 대원이 순찰을 피해 실제 조작대에 도착해야 합니다.");
            Assert.That(world.Campaign.IsGateOpen(Fort), Is.True);
            for (int i = 0; i < 12; i++) world.Tick(Step, Ambient);
            Assert.That(world.Campaign.Members.All(m => m.Cell == layout.Lever && !m.Wounded && !m.Down), Is.True);
            Assert.That(world.Campaign.ObjectiveProgress, Is.Zero);
            Assert.That(world.Campaign.IsCaptured(Fort), Is.False);
            Assert.That(world.Campaign.AlarmRaised, Is.False);
            CheckRejectedLegacyAndGateHistory(world);
            yield return (world, "quiet-gate");
            if (withdraw == null) Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            else withdraw();
            Assert.That(world.Campaign.IsWithdrawing, Is.True);
            var exit = layout.EntranceCell(Upper);
            var exited = new HashSet<string>();
            var back = world.Campaign.Members.ToDictionary(m => m.Id, m => m.Cell);
            bool withdrawalRestored = false;
            for (int i = 0; i < 1800 && world.Campaign.Phase == ExpeditionPhase.Siege; i++)
            {
                world.Tick(Step, Ambient);
                Assert.That(world.Campaign.AlarmRaised || world.Campaign.Members.Any(m => m.Wounded || m.Down), Is.False);
                bool moved = false;
                foreach (var m in world.Campaign.Members)
                {
                    if (string.IsNullOrEmpty(m.EntryId)) continue;
                    CheckStep(back[m.Id], m.Cell, true);
                    moved |= back[m.Id] != m.Cell;
                    back[m.Id] = m.Cell;
                    if (m.Cell == exit) exited.Add(m.Id);
                }
                if (moved && world.Campaign.Phase == ExpeditionPhase.Siege)
                {
                    if (!withdrawalRestored)
                    {
                        world = ProductionOrderTests.Reload(world);
                        Assert.That(world.Campaign.IsWithdrawing, Is.True);
                        foreach (var m in world.Campaign.Members) Assert.That(m.Cell, Is.EqualTo(back[m.Id]));
                        withdrawalRestored = true;
                    }
                    yield return (world, "retreat-step");
                }
            }
            Assert.That(withdrawalRestored, Is.True);
            Assert.That(exited, Is.EquivalentTo(Scouts), "두 대원 모두 상부 입구로 걸어서 철수해야 합니다.");
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Returning));
            var eta = world.Campaign.TravelRemaining;
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Returning));
            Assert.That(world.Campaign.TravelRemaining, Is.EqualTo(eta).Within(.00001));
            Assert.That(world.Campaign.TryWithdraw(out _), Is.False);
            yield return (world, "scout-return");
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "잠입대 귀환");
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Campaign.IsGateOpen(Fort), Is.True);
            Assert.That(world.Campaign.IsCaptured(Fort), Is.False);
            Assert.That(world.Campaign.LastWounded, Is.Zero);
            foreach (string id in Scouts) Assert.That(Injury(world, id), Is.Zero, id);
            Assert.That(world.Research.TryRead(ResearchContractTests.Medicine, out var study), Is.True);
            Assert.That(study.IsCompleted || (study.Work > 0 && study.ResearcherId == HomeWorker), Is.True);
            if (study.IsCompleted) Assert.That(world.Research.CompletionLog.Single().ResearcherId, Is.EqualTo(HomeWorker));
            yield return (world, "saved-gate");

            Assert.That(Scouts.Intersect(MainForce), Is.Empty);
            yield return (world, "main-map");
            Depart(mainMode, MainForce);
            yield return (world, "main-outbound");
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege, "본대 도착");
            if (mainMode == ExpeditionMode.Direct)
            {
                yield return (world, "main-siege");
                if (deploy == null) Assert.That(world.Campaign.TryDeploy(Gate, MainForce, ExpeditionOrder.Assault, out reason), Is.True, reason);
                else deploy(Gate, ExpeditionOrder.Assault, MainForce);
            }
            var previous = new Dictionary<string, CellCoord>();
            var crossed = new HashSet<string>();
            var reached = new HashSet<string>();
            bool outsideShot = false, insideShot = false, objectiveShot = false;
            int progressShot = 0;
            for (int tick = 0; tick < 1800 && world.Campaign.Phase == ExpeditionPhase.Siege; tick++)
            {
                var campaign = world.Campaign;
                bool moved = false;
                foreach (var m in campaign.Members)
                {
                    if (string.IsNullOrEmpty(m.EntryId)) continue;
                    Assert.That(m.EntryId, Is.EqualTo(Gate), m.Id);
                    Assert.That(layout.IsFloor(m.Cell), Is.True);
                    if (previous.TryGetValue(m.Id, out var from) && from != m.Cell)
                    {
                        CheckStep(from, m.Cell, campaign.IsGateOpen(Fort));
                        moved = true;
                        if (from == layout.GateOutside && m.Cell == layout.GateInside)
                        {
                            Assert.That(m.CrossedGate, Is.True, m.Id);
                            crossed.Add(m.Id);
                        }
                    }
                    previous[m.Id] = m.Cell;
                    Assert.That(m.CrossedGate, Is.EqualTo(crossed.Contains(m.Id)), m.Id);
                    if (m.Cell == layout.Objective) reached.Add(m.Id);
                }
                if (!outsideShot && campaign.Members.Any(m => m.Cell == layout.GateOutside))
                {
                    outsideShot = true;
                    yield return (world, "gate-outside");
                }
                else if (!insideShot && crossed.Count == MainForce.Length)
                {
                    insideShot = true;
                    yield return (world, "gate-inside");
                    world = ProductionOrderTests.Reload(world);
                    Assert.That(world.Campaign.Mode, Is.EqualTo(mainMode));
                    foreach (var m in world.Campaign.Members)
                    {
                        Assert.That(m.Cell, Is.EqualTo(previous[m.Id]), m.Id);
                        Assert.That(m.CrossedGate, Is.True, m.Id);
                    }
                }
                else if (!objectiveShot && reached.Count == MainForce.Length)
                {
                    objectiveShot = true;
                    yield return (world, "objective");
                }
                else if (campaign.ObjectiveProgress * 5 >= progressShot + 1)
                {
                    progressShot++;
                    yield return (world, "capture-progress");
                }
                else if (moved) yield return (world, "assault-step");
                world.Tick(Step, Ambient);
            }
            Assert.That(crossed, Is.EquivalentTo(MainForce), "각 대원이 닫혔던 성문 경계를 실제로 건너야 합니다.");
            Assert.That(reached, Is.EquivalentTo(MainForce), "각 대원이 점령 거점에 도착해야 합니다.");
            Assert.That(world.Campaign.IsCaptured(Fort), Is.True,
                "phase=" + world.Campaign.Phase + " objective=" + world.Campaign.ObjectiveProgress +
                " members=" + string.Join(";", world.Campaign.Members.Select(value => $"{value.Id}@{value.Cell}/down={value.Down}/order={value.Order}")) +
                " guards=" + string.Join(";", world.Campaign.Guards.Select(value => $"{value.Id}@{value.Cell}/down={value.Down}/away={value.Away}/recruited={value.Recruited}/captured={value.Captured}")));
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Returning));
            yield return (world, "captured");
            TransferCapturedParty(world);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "점령 부대 복귀");
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Campaign.IsCaptured(Fort) && world.Campaign.IsGateOpen(Fort), Is.True);
            Assert.That(world.Campaign.LastCaptured, Is.True);
            Assert.That(world.Campaign.TryDepart(Fort, MainForce, ExpeditionMode.Automatic, out _), Is.False);
            foreach (string id in Scouts.Concat(MainForce))
                Assert.That(world.Residents.EnrolledResidents.Count(x => x == id), Is.EqualTo(1), id);
            yield return (world, "victory-home");

            void Depart(ExpeditionMode mode, string[] ids)
            {
                if (depart == null) Assert.That(world.Campaign.TryDepart(Fort, ids, mode, out string error), Is.True, error);
                else depart(mode, ids);
                Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Outbound));
                Assert.That(world.Campaign.Mode, Is.EqualTo(mode));
                Assert.That(world.Campaign.Members.Select(m => m.Id), Is.EquivalentTo(ids));
                foreach (string id in ids)
                {
                    Assert.That(world.Construction.Workforce.TryReadWorker(id, out _), Is.False, id);
                    Assert.That(world.Residents.TryRead(id, out _), Is.False, id);
                    Assert.That(world.Bodies.TryReadPart(id, 0, out _), Is.True,
                        id + " body must remain observable while away from the home roster.");
                }
            }

            void CheckStep(CellCoord from, CellCoord to, bool open)
            {
                Assert.That(layout.IsFloor(to), Is.True, to.ToString());
                if (from != to) Assert.That(layout.CanStep(from, to, open), Is.True, $"{from} → {to}");
            }
        }

        [Test]
        public static void GuardWoundsSurviveWithdrawalAndReload()
        {
            var world = CreateWorld();
            var party = MainForce;
            const string quartermaster = "trait:quartermaster";
            if (!world.Residents.GetTraits(party[2]).Any(t => t.Id == quartermaster))
                Assert.That(world.Residents.TryGainTrait(party[2], quartermaster), Is.True);
            Assert.That(world.Campaign.TryDepart(Fort, party, ExpeditionMode.Direct, out var reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege, "돌파대 도착");
            Assert.That(world.Campaign.TryDeploy(Upper, new[] { party[1] }, ExpeditionOrder.Assault, out reason), Is.True, reason);
            Until(world, () => world.Campaign.AlarmRaised, "경계 중인 순찰대의 실제 시야에 노출");
            Assert.That(world.Campaign.CanPatrolSee(world.Campaign.Members.Single(m => m.Id == party[1]).Cell), Is.True);
            Assert.That(world.Campaign.TryDeploy(Lower, new[] { party[0] }, ExpeditionOrder.Assault, out reason), Is.True, reason);
            Until(world, () => world.Campaign.Members.Single(m => m.Id == party[0]).Wounded, "수비대 공격으로 실물 부상");
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Campaign.Members.Single(m => m.Id == party[0]).Wounded, Is.True);
            Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Returning, "돌파대가 입구에서 귀환길에 오름");
            var bodyParts = ResidentNeedTests.Save(world).construction.workers.Single(w => w.id == party[0]).body.parts;
            Assert.That(world.Campaign.Members.Single(m => m.Id == party[2]).Wounded, Is.False);
            world = ProductionOrderTests.Reload(world);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "부상자 귀환");
            Assert.That(world.Campaign.LastWounded, Is.GreaterThanOrEqualTo(1));
            Assert.That(Injury(world, party[0]), Is.GreaterThan(0));
            Assert.That(Injury(world, party[2]), Is.Zero);
            foreach (var saved in bodyParts)
            {
                Assert.That(world.Bodies.TryReadPart(party[0], saved.slot, out var part), Is.True);
                Assert.That(part.Health, Is.EqualTo(saved.health).Within(1e-6), saved.slot);
                Assert.That(part.Missing, Is.EqualTo(saved.missing), saved.slot);
            }
            Assert.That(world.Residents.GetTraits(party[2]).Any(t => t.Id == quartermaster), Is.True);
            foreach (string id in party)
                Assert.That(world.Residents.GetRecentActivity(id).Where(e => e.KindId == "journal:expedition" &&
                    e.Description.Contains("귀환")).Sum(e => e.Count), Is.EqualTo(1), id);
        }

        [Test]
        public static void SolidShellEntryKeepsWallAndExteriorApproachRemainsTraversable()
        {
            foreach (bool exterior in new[] { false, true })
            {
                var floor = new List<CellCoord>();
                for (int x = exterior ? 0 : 1; x <= 4; x++) floor.Add(new CellCoord(x, 0));
                var shell = new CellArea[18];
                Array.Fill(shell, CellArea.Exterior);
                for (int y = 0; y < 3; y++)
                {
                    shell[y * 6] = exterior ? CellArea.Exterior : CellArea.Blocked;
                    for (int x = 1; x <= 4; x++) shell[y * 6 + x] = CellArea.Interior;
                }
                var entry = new CellCoord(1, 0);
                var layout = new FortLayout(6, 3, floor, Array.Empty<BoundaryCoord>(),
                    Array.Empty<DungeonStory.World.Navigation.TraversalLink>(), Array.Empty<CellCoord>(),
                    new CellCoord(2, 0), new CellCoord(3, 0), entry, new CellCoord(4, 0),
                    entry, new CellCoord(2, 0), 3, .8, 3.5, .48,
                    new[] { new FortEntrance("test-entry", "Approach", entry, entry, false, true, 0, 1, .1) }, shell);
                Assert.That(layout.GetBoundary(new BoundaryCoord(1, 0, BoundaryAxis.Vertical)).Kind,
                    Is.EqualTo(exterior ? BoundaryKind.Open : BoundaryKind.Wall));
                Assert.That(layout.GetBoundary(new BoundaryCoord(1, 1, BoundaryAxis.Vertical)).Kind, Is.EqualTo(BoundaryKind.Wall));
                Assert.That(layout.CanStep(new CellCoord(0, 0), entry, false), Is.EqualTo(exterior));
            }
        }

        [Test]
        public static void PreviousFortressLayoutRestoresPartyOnItsCorrespondingFloor()
        {
            var world = CreateWorld();
            Assert.That(world.Campaign.TryDepart(Fort, Scouts, ExpeditionMode.Direct, out var reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege, "도착");
            Assert.That(world.Campaign.TryDeploy(Upper, Scouts, ExpeditionOrder.OpenGateQuietly, out reason), Is.True, reason);
            var saved = ResidentNeedTests.Save(world);
            saved.campaign.layoutRevision = 0;
            foreach (var member in saved.campaign.members) { member.x = 7; member.y = 4; }
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var restoreError), Is.True, restoreError);
            Assert.That(restored.Campaign.Members.All(m => m.Cell == new CellCoord(7, 6)), Is.True);
            Assert.That(restored.Campaign.AlarmRaised, Is.False);
            Assert.That(restored.Campaign.TryWithdraw(out reason), Is.True, reason);
            Until(restored, () => restored.Campaign.Phase == ExpeditionPhase.Home, "이전 배치에서 복원한 잠입대 귀환");
            foreach (string id in Scouts)
                Assert.That(restored.Residents.GetRecentActivity(id).Where(e => e.KindId == "journal:expedition" &&
                    e.Description.Contains("귀환")).Sum(e => e.Count), Is.EqualTo(1), id);
            saved.campaign.members[0].x = 200;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
        }

        private static void CheckRejectedLegacyAndGateHistory(GridWorld source)
        {
            var layout = source.Campaign.Forts.Single(f => f.Id == Fort).Layout;
            var legacy = ResidentNeedTests.Save(source);
            legacy.version = 55;
            legacy = UnityEngine.JsonUtility.FromJson<GridWorldSaveData>(UnityEngine.JsonUtility.ToJson(legacy));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, source, out var migrated, out var reason), Is.False);
            Assert.That(migrated, Is.Null);
            Assert.That(reason, Does.Contain("version"));

            var inconsistent = ResidentNeedTests.Save(source);
            Assert.That(inconsistent.campaign.gateWork.Single(row => row.fort == Fort && row.gateId == "main").progress, Is.EqualTo(1));
            inconsistent.campaign.gateWork.Single(row => row.fort == Fort && row.gateId == "main").progress = .5;
            inconsistent.campaign.members[0].crossedGate = true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(inconsistent, source, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(source.Campaign.IsGateOpen(Fort), Is.True);
            Assert.That(source.Campaign.Members.Select(m => m.Id), Is.EquivalentTo(Scouts));
            Assert.That(source.Campaign.Members.All(m => m.Cell == layout.Lever && m.Order == ExpeditionOrder.OpenGateQuietly), Is.True);
        }

        public static GridWorld CreateWorld()
        {
            var world = ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, height: 3, regional: true);
            Assert.That(world.Campaign.Region, Is.Not.Null);
            Assert.That(world.Campaign.Region.TryGetSite(Fort, out _), Is.True);
            int x = 2;
            foreach (string id in Scouts.Concat(MainForce))
            {
                Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(++x, 0), 4), Is.True, id);
                Assert.That(world.Residents.TryEnroll(id), Is.True, id);
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Research, 0), Is.True);
            }
            ProductionOrderTests.Place(world, "home-study", "research-bench", 2);
            Assert.That(world.Residents.TrySetWorkPriority(HomeWorker, ResidentWorkKinds.Research, 1), Is.True);
            return world;
        }

        private static double Injury(GridWorld world, string id)
        {
            int count = world.Bodies.GetPartCount(id);
            Assert.That(count, Is.GreaterThan(0), id);
            double missing = 0;
            for (int i = 0; i < count; i++)
            {
                Assert.That(world.Bodies.TryReadPart(id, i, out var part), Is.True);
                missing += part.MaxHealth - part.Health;
            }
            return missing;
        }

        private static void TransferCapturedParty(GridWorld world)
        {
            if (world.Campaign.Region == null || world.Campaign.ReturnTransferSite == null) return;
            Until(world, () => world.Campaign.AwaitingTransfer, "점령지 전이 지점 도착");
            Assert.That(world.Campaign.TryTransferHome(out var reason), Is.True, reason);
        }

        private static void Until(GridWorld world, Func<bool> condition, string expected)
        {
            for (int i = 0; i < 1800 && !condition(); i++) world.Tick(Step, Ambient);
            Assert.That(condition(), Is.True, expected + " / " + world.Campaign.Phase);
        }
    }
}
