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
    public static class GuardLifeTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private const string Hunger = "need:hunger";
        private const double Step = .1;

        [Test]
        public static void CustomersRaidersAndResidentsKeepTheirNeedsThroughReload()
        {
            var world = ResidentNeedTests.World(_ => { });
            const string resident = ResidentNeedTests.Person;
            ProductionOrderTests.Place(world, "shelf", "shop-shelf", 3);
            ProductionOrderTests.Place(world, "checkout", "shop-checkout", 12);
            ProductionOrderTests.Deposit(world, "shelf", "drinking-water", 2);
            Assert.That(world.Shops.TryAssignCashier("checkout", resident), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10), Is.True);
            string shopper = world.Shops.Customers.Single().CharacterId;
            world = AdvanceAndReload(world, (resident, CharacterAllegiance.Ally), (shopper, CharacterAllegiance.Neutral));
            Assert.That(world.Shops.Customers.Single().CharacterId, Is.EqualTo(shopper));
            world = ResidentNeedTests.World(_ => { });
            Assert.That(world.Defense.TryEnter("invader:scout", new CellCoord(18, 0), new CellCoord(2, 0)), Is.True);
            string invader = world.Defense.ReadInvader(0).CharacterId;
            world = AdvanceAndReload(world, (invader, CharacterAllegiance.Hostile));
            Assert.That(world.Defense.ReadInvader(0).CharacterId, Is.EqualTo(invader));

            static GridWorld AdvanceAndReload(GridWorld current, params (string id, CharacterAllegiance side)[] roles)
            {
                var before = roles.ToDictionary(pair => pair.id, pair => ReadHunger(current, pair.id));
                current.Tick(.5, Ambient);
                var after = roles.ToDictionary(pair => pair.id, pair => ReadHunger(current, pair.id));
                current = ProductionOrderTests.Reload(current);
                foreach (var (id, side) in roles)
                {
                    Assert.That(after[id], Is.LessThan(before[id]), id);
                    Assert.That(ReadHunger(current, id), Is.EqualTo(after[id]).Within(1e-6), id);
                    Assert.That(current.Residents.TryReadAllegiance(id, out var actual), Is.True, id);
                    Assert.That(actual, Is.EqualTo(side), id);
                    Assert.That(current.Bodies.GetPartCount(id), Is.Positive, id);
                }
                return current;
            }
        }

        [Test]
        public static void PatrollerEatsReturnsToDutyAndReturnsInCustodyWithTheSameInjuries()
        {
            foreach (var _ in Frames()) { }
        }

        public static IEnumerable<(GridWorld world, string id, string moment)> Frames(System.Func<GridWorld> create = null)
        {
            var world = create == null ? ResidentNeedTests.World(_ => { }) : create();
            const string prison = "return-prison";
            ProductionOrderTests.Place(world, prison, "prison-workshop", 11);
            const string scout = ResidentNeedTests.Person;
            Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort, new[] { scout }, ExpeditionMode.Direct,
                out var reason), Is.True, reason);
            for (int tick = 0; tick < 1800 && world.Campaign.Phase == ExpeditionPhase.Outbound; tick++) world.Tick(Step, Ambient);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Siege));
            var fort = world.Campaign.Forts.Single(f => f.Id == world.Campaign.FortId);
            var patrol = world.Campaign.Guards.Single(g => g.IsPatrol);
            var observedGuards = world.Campaign.Guards;
            string id = patrol.Id;
            Assert.That(world.Campaign.TryCaptureGuard(id, prison, out _), Is.False, "No expedition member has deployed yet.");
            Assert.That(patrol.Activity, Is.EqualTo(ExpeditionGuardActivity.Duty));
            Assert.That(world.Bodies.GetPartCount(id), Is.Positive, id);
            yield return (world, id, "patrol");
            bool patrolMoved = false, sought = false, ate = false, resumed = false, reloadedOnWay = false;
            CellCoord interruptedAt = patrol.Cell;
            for (int tick = 0; tick < 2400 && !resumed; tick++)
            {
                var previous = patrol;
                var beforeNeeds = world.Campaign.Guards.ToDictionary(g => g.Id, g => ReadHunger(world, g.Id));
                int stock = world.Campaign.RationsRemaining;
                world.Tick(Step, Ambient);
                Assert.That(observedGuards.Single(g => g.Id == id).Cell, Is.EqualTo(world.Campaign.Guards.Single(g => g.Id == id).Cell));
                patrol = ReadGuard();
                if (patrol.Cell != previous.Cell)
                    Assert.That(fort.Layout.CanStep(previous.Cell, patrol.Cell, world.Campaign.GateOpen), Is.True,
                        $"Guard moved from {previous.Cell} to {patrol.Cell}.");
                var diners = world.Campaign.Guards.Where(g => ReadHunger(world, g.Id) > beforeNeeds[g.Id] + 1e-6).ToArray();
                Assert.That(stock - world.Campaign.RationsRemaining, Is.EqualTo(diners.Length), "Each serving consumes one ration.");
                foreach (var diner in diners) Assert.That(diner.Cell, Is.EqualTo(fort.DiningCell), diner.Id);
                string moment = null;
                if (diners.Any(g => g.Id == id))
                {
                    Assert.That(sought, Is.True);
                    ate = true;
                    moment = "meal";
                }
                else if (patrol.Activity == ExpeditionGuardActivity.GoingToMeal)
                {
                    if (!sought) interruptedAt = previous.Cell;
                    if (!sought || patrol.Cell != previous.Cell) moment = "to-meal";
                    sought = true;
                }
                else if (patrol.Activity == ExpeditionGuardActivity.ReturningToDuty && patrol.Cell != previous.Cell)
                    moment = "return";
                else if (patrol.Activity == ExpeditionGuardActivity.Duty && ate)
                {
                    Assert.That(patrol.Cell, Is.EqualTo(interruptedAt), "The guard must rejoin the interrupted patrol.");
                    resumed = true;
                    moment = "duty";
                }
                else if (!patrolMoved && patrol.Activity == ExpeditionGuardActivity.Duty && patrol.Cell != previous.Cell)
                {
                    patrolMoved = true;
                    moment = "patrol-step";
                }
                if (moment != null) yield return (world, id, moment);
                if (sought && !ate && !reloadedOnWay)
                {
                    double hunger = ReadHunger(world, id);
                    int remaining = world.Campaign.RationsRemaining;
                    world = ProductionOrderTests.Reload(world);
                    observedGuards = world.Campaign.Guards;
                    var restored = ReadGuard();
                    Assert.That(restored.Cell, Is.EqualTo(patrol.Cell));
                    Assert.That(restored.Activity, Is.EqualTo(patrol.Activity));
                    Assert.That(ReadHunger(world, id), Is.EqualTo(hunger).Within(1e-6));
                    Assert.That(world.Campaign.RationsRemaining, Is.EqualTo(remaining));
                    patrol = restored;
                    reloadedOnWay = true;
                    yield return (world, id, "route-reload");
                }
            }
            Assert.That(patrolMoved && sought && reloadedOnWay && ate && resumed, Is.True,
                $"Patrol did not finish a meal and return to duty. Activity={patrol.Activity}, food={world.Campaign.RationsRemaining}, hunger={ReadHunger(world, id)}");
            var post = patrol.Cell;
            for (int tick = 0; tick < 120 && patrol.Cell == post; tick++)
            {
                world.Tick(Step, Ambient);
                patrol = ReadGuard();
            }
            Assert.That(patrol.Activity, Is.EqualTo(ExpeditionGuardActivity.Duty));
            Assert.That(fort.Layout.CanStep(post, patrol.Cell, world.Campaign.GateOpen), Is.True, "The patroller must move on after returning.");
            yield return (world, id, "resumed-step");

            Assert.That(world.Campaign.TryDeploy(patrol.EntryId, new[] { scout }, ExpeditionOrder.Assault, out reason), Is.True, reason);
            bool wounded = false;
            for (int tick = 0; tick < 1800 && world.Campaign.Phase == ExpeditionPhase.Siege; tick++)
            {
                var previousScout = world.Campaign.Members.Single().Cell;
                world.Tick(Step, Ambient);
                patrol = ReadGuard();
                if (world.Campaign.CanCaptureGuard(id, prison))
                {
                    wounded = true;
                    break;
                }
                if (previousScout != world.Campaign.Members.Single().Cell) yield return (world, id, "approach");
            }
            Assert.That(wounded, Is.True, "The deployed soldier must injure the patroller in combat.");
            var body = ReadBody(world, id);
            Assert.That(body.Any(part => part.Health < part.MaxHealth), Is.True);
            double preRecruitHunger = ReadHunger(world, id);
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out _), Is.False);
            yield return (world, id, "wounded");
            world = ProductionOrderTests.Reload(world);
            Assert.That(ReadGuard().Wounded, Is.True);
            AssertPreserved();
            yield return (world, id, "wound-reload");
            Assert.That(world.Campaign.TryCaptureGuard(id, prison, out reason), Is.True, reason);
            AssertCaptured();
            AssertPreserved();
            var invalidReturn = ResidentNeedTests.Save(world);
            invalidReturn.captivity.returning[0].escort = "missing-expedition-member";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalidReturn, world, out _, out _), Is.False);
            AssertCaptured();
            yield return (world, id, "captured");
            world = ProductionOrderTests.Reload(world);
            AssertCaptured();
            AssertPreserved();
            yield return (world, id, "capture-reload");
            Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            bool restoredOnReturn = false;
            bool blockedReturnObserved = false;
            var homePassage = new BoundaryCoord(5, 0, BoundaryAxis.Vertical);
            for (int tick = 0; tick < 2400 && world.Campaign.Phase != ExpeditionPhase.Home; tick++)
            {
                world.Tick(Step, Ambient);
                if (!restoredOnReturn && world.Campaign.Phase == ExpeditionPhase.Returning)
                {
                    world = ProductionOrderTests.Reload(world);
                    restoredOnReturn = true;
                    Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(homePassage, new CellBoundary(BoundaryKind.Wall)) }, out _, out _), Is.True);
                }
                if (restoredOnReturn && !blockedReturnObserved && !string.IsNullOrEmpty(world.Campaign.ReturnProblem))
                {
                    Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Returning));
                    Assert.That(world.Captivity.TryRead(id, out _), Is.False);
                    Assert.That(world.Captivity.Occupied(prison), Is.EqualTo(1));
                    world = ProductionOrderTests.Reload(world);
                    Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Returning));
                    Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(homePassage, new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
                    blockedReturnObserved = true;
                }
            }
            Assert.That(restoredOnReturn, Is.True);
            Assert.That(blockedReturnObserved, Is.True);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home), world.Campaign.ReturnProblem);
            Assert.That(world.Captivity.TryRead(id, out var captive), Is.True);
            Assert.That(captive.PrisonId, Is.EqualTo(prison));
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out _), Is.False);
            Assert.That(world.Captivity.Occupied(prison), Is.EqualTo(1));
            Assert.That(ReadHunger(world, id), Is.LessThanOrEqualTo(preRecruitHunger));
            yield return (world, id, "returned-prisoner");
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Captivity.TryRead(id, out _), Is.True);
            Assert.That(world.Captivity.Occupied(prison), Is.EqualTo(1));
            yield return (world, id, "prisoner-reload");
            var previousCaptiveCell = captive.Cell;
            for (int tick = 0; tick < 1200; tick++)
            {
                Assert.That(world.Captivity.TryRead(id, out captive), Is.True);
                if (!captive.InTransit) break;
                world.Tick(Step, Ambient);
                Assert.That(world.Captivity.TryRead(id, out captive), Is.True);
                if (captive.Cell == previousCaptiveCell) continue;
                previousCaptiveCell = captive.Cell;
                yield return (world, id, "escort");
            }
            Assert.That(captive.InTransit, Is.False, "The returning prisoner must reach the actual prison.");
            Assert.That(world.Captivity.Occupied(prison), Is.EqualTo(1));
            yield return (world, id, "detained");

            ExpeditionGuardView ReadGuard() => world.Campaign.Guards.Single(g => g.Id == id);
            void AssertCaptured()
            {
                Assert.That(ReadGuard().Captured, Is.True);
                Assert.That(ReadGuard().Recruited, Is.False);
                Assert.That(world.Campaign.TryCaptureGuard(id, prison, out _), Is.False);
                Assert.That(world.Construction.Workforce.TryReadWorker(id, out _), Is.False);
                Assert.That(world.Captivity.TryRead(id, out _), Is.False, "The prisoner has not returned to the settlement yet.");
                Assert.That(world.Captivity.Occupied(prison), Is.EqualTo(1));
                Assert.That(world.Residents.EnrolledResidents.Count(member => member == id), Is.Zero);
                Assert.That(world.Residents.TryReadAllegiance(id, out var side), Is.True);
                Assert.That(side, Is.EqualTo(CharacterAllegiance.Hostile));
            }
            void AssertPreserved()
            {
                Assert.That(ReadHunger(world, id), Is.EqualTo(preRecruitHunger).Within(1e-6), id);
                var current = ReadBody(world, id);
                Assert.That(current.Select(p => p.Id), Is.EquivalentTo(body.Select(p => p.Id)));
                foreach (var part in body)
                {
                    var matched = current.Single(p => p.Id == part.Id);
                    Assert.That(matched.Health, Is.EqualTo(part.Health).Within(1e-6), part.Id);
                    Assert.That(matched.AcuteLoss, Is.EqualTo(part.AcuteLoss).Within(1e-6), part.Id);
                    Assert.That(matched.LastingLoss, Is.EqualTo(part.LastingLoss).Within(1e-6), part.Id);
                    Assert.That(matched.PermanentLoss, Is.EqualTo(part.PermanentLoss).Within(1e-6), part.Id);
                    Assert.That(matched.Missing, Is.EqualTo(part.Missing), part.Id);
                }
            }
        }

        public static double ReadHunger(GridWorld world, string id) => ResidentNeedTests.Read(world, id, Hunger);

        public static BodyPartSnapshot[] ReadBody(GridWorld world, string id)
        {
            var result = new BodyPartSnapshot[world.Bodies.GetPartCount(id)];
            Assert.That(result.Length, Is.Positive, id);
            for (int i = 0; i < result.Length; i++) Assert.That(world.Bodies.TryReadPart(id, i, out result[i]), Is.True, id);
            return result;
        }
    }
}
