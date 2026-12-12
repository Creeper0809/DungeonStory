using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RecedingWaterTraversalTests
    {
        private sealed class Water : ITraversalMedium
        {
            public long TraversalRevision { get; private set; }
            public IReadOnlyList<CellCoord> OccupiedCells { get; } = Array.AsReadOnly(new[] { new CellCoord(1, 0), new CellCoord(1, 1) });
            private bool receded;
            public float DepthAt(CellCoord cell) => cell.X != 1 ? 0 : cell.Y == 0 ? receded ? .6f : 1 : cell.Y == 1 && !receded ? 1 : 0;
            public void Recede() { receded = true; TraversalRevision++; }
        }
        private static (WorldGridSimulation world, Water water) Create(bool floor = false)
        {
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 12).ToArray();
            var edges = floor ? new[] { new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)) } : Array.Empty<BoundaryEdit>();
            var world = new WorldGridSimulation(3, 4, cells, edges, Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
            var water = new Water(); world.BindFluidMedium(water);
            return (world, water);
        }
        public static void Verify()
        {
            RecededSurfaceDescendsBeforeWalking();
            StandingFloorPreventsFallingThroughIt();
            NormalWalkingDoesNotClimbIntoAir();
            DirectedMoveReplansFromTheRealCellWhenOneUnitSurfaceWaterRecedes(false);
            DirectedMoveReplansFromTheRealCellWhenOneUnitSurfaceWaterRecedes(true);
        }
        [Test]
        public static void RecededSurfaceDescendsBeforeWalking()
        {
            var (world, water) = Create(); var policy = new TraversalPolicy(canSwim: true);
            var from = new CellCoord(1, 1); var goal = new CellCoord(0, 0);
            Assert.That(world.Navigation.CanOccupy(from, policy), Is.True);
            water.Recede();
            Assert.That(world.Navigation.CanOccupy(from, policy), Is.False);
            var route = world.Navigation.FindPath(from, goal, policy);
            Assert.That(route.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(route.Steps[0].IsFall, Is.True);
            Assert.That(route.Steps[0].To, Is.EqualTo(new CellCoord(1, 0)));
            Assert.That(route.Steps[0].PositionFraction(.5), Is.EqualTo(.25));
            Assert.That(world.Navigation.IsStepCurrent(route.Steps[0], policy), Is.True);
            Assert.That(world.Navigation.MapRoutes(from, policy, false).PathToOrFrom(goal).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.MapRoutes(goal, policy, true).PathToOrFrom(from).Status, Is.EqualTo(PathStatus.Success));
        }
        [Test]
        public static void StandingFloorPreventsFallingThroughIt()
        {
            var (world, water) = Create(true); water.Recede();
            var step = new TraversalStep(new CellCoord(1, 1), new CellCoord(1, 0));
            Assert.That(world.Navigation.IsStepCurrent(step, new TraversalPolicy(canSwim: true)), Is.False);
        }
        [Test]
        public static void NormalWalkingDoesNotClimbIntoAir()
        {
            var (world, water) = Create(); water.Recede(); var policy = new TraversalPolicy(canSwim: true);
            Assert.That(world.Navigation.FindPath(new CellCoord(1, 0), new CellCoord(1, 1), policy).Status, Is.EqualTo(PathStatus.Blocked));
            Assert.That(world.Navigation.IsStepCurrent(new TraversalStep(new CellCoord(1, 0), new CellCoord(1, -1)), policy), Is.False);
        }

        private sealed class RecedingSurface : ITraversalMedium
        {
            private readonly IReadOnlyList<CellCoord> cells = Array.AsReadOnly(Enumerable.Range(1, 4)
                .SelectMany(x => new[] { new CellCoord(x, 0), new CellCoord(x, 1) }).ToArray());
            private bool receded;
            public long TraversalRevision { get; private set; }
            public IReadOnlyList<CellCoord> OccupiedCells => cells;
            public float DepthAt(CellCoord cell) => cell.X < 1 || cell.X > 4 ? 0 :
                cell.Y == 0 ? 1 : cell.Y == 1 && !receded ? .001f : 0;
            internal void Recede() { receded = true; TraversalRevision++; }
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void DirectedMoveReplansFromTheRealCellWhenOneUnitSurfaceWaterRecedes(bool blockTarget)
        {
            const string actor = "receding-surface-worker";
            var world = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset").CreateWorld(8, 4,
                new CellData(TerrainKind.Ground, CellArea.Interior));
            var water = new RecedingSurface();
            world.Navigation.BindMedium(water);
            var origin = new CellCoord(2, 1);
            var goal = new CellCoord(5, 0);
            var policy = new TraversalPolicy(canSwim: true, standingHeightCells: 2);
            Assert.That(world.Construction.Workforce.TryAdd(actor, origin, 12, policy), Is.True);
            Assert.That(world.Residents.TryEnroll(actor), Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor, true, out var reason), Is.True, reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(actor, new OrderTarget("tactics", "5:0", "move"), out reason), Is.True, reason);

            bool began = false;
            for (int tick = 0; tick < 100; tick++)
            {
                world.Tick(.1, new EnvironmentStepInputs(20, 70));
                Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var moving), Is.True);
                if (moving.Cell == origin && moving.NextCell.HasValue && moving.TravelFraction > .1f && moving.TravelFraction < .7f)
                { began = true; break; }
            }
            Assert.That(began, Is.True, "The water must recede during the admitted swimming step.");
            var oldSteps = new List<TraversalStep>();
            Assert.That(world.TryCopyCharacterMovementPath(actor, oldSteps), Is.True);
            Assert.That(oldSteps[0].Kind, Is.EqualTo(TraversalKind.Swim));
            water.Recede();
            Assert.That(world.Navigation.IsStepCurrent(oldSteps[0], policy), Is.False);
            Assert.That(world.Navigation.CanOccupy(origin, policy), Is.False);
            var replacement = world.Navigation.FindPath(origin, goal, policy);
            Assert.That(replacement.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(replacement.Steps[0].IsFall, Is.True);
            if (blockTarget)
            {
                for (int y = 0; y < 4; y++)
                    Assert.That(world.TryChangeBoundary(new BoundaryCoord(5, y, BoundaryAxis.Vertical),
                        new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                Assert.That(world.Navigation.FindPath(origin, goal, policy).Status, Is.Not.EqualTo(PathStatus.Success));
            }

            bool finished = false;
            string lastState = null;
            var transitions = new List<string>();
            for (int tick = 0; tick < 400; tick++)
            {
                world.Tick(.1, new EnvironmentStepInputs(20, 70));
                Assert.That(world.CharacterOrderQuery.TryRead(actor, out var order), Is.True);
                Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var current), Is.True);
                string state = $"cell={current.Cell}, next={current.NextCell}, fraction={current.TravelFraction:F3}, " +
                    $"stage={current.Stage}, order={order.Id}/{order.Label}/{order.State}, reason={order.Reason}";
                if (state != lastState)
                {
                    transitions.Add($"tick={tick}: {state}");
                    if (transitions.Count > 12) transitions.RemoveAt(0);
                    lastState = state;
                }
                var recent = world.Residents.GetRecentActivity(actor);
                var interruption = recent.FirstOrDefault(entry => entry.Description.Contains("지시 중단") &&
                    entry.Description.Contains("여기로 이동"));
                bool rejected = interruption.Description != null;
                if (blockTarget && rejected)
                {
                    Assert.That(interruption.Description, Does.Contain("경로가 끊겼습니다"));
                    Assert.That(current.Cell, Is.EqualTo(origin), "An invalid swimming step must not complete through the removed surface.");
                    Assert.That(current.NextCell, Is.Null);
                    finished = true; break;
                }
                Assert.That(rejected, Is.False, interruption.Description + "\n" + string.Join("\n", transitions));
                Assert.That(order.State, Is.Not.EqualTo(DirectedOrderState.Failed), order.Reason);
                if (!blockTarget && current.Cell == goal && !current.NextCell.HasValue && order.Label == "징집")
                { finished = true; break; }
            }
            string activity = string.Join("\n", world.Residents.GetRecentActivity(actor).Select(entry => entry.Description));
            var remaining = new List<TraversalStep>();
            world.TryCopyCharacterMovementPath(actor, remaining);
            string route = string.Join("; ", remaining.Select(step => $"{step.From}->{step.To} {step.Kind} fall={step.IsFall}"));
            Assert.That(finished, Is.True, "A valid replacement must arrive; an actually sealed target must fail without endlessly retrying.\n" +
                string.Join("\n", transitions) + "\nRemaining route: " + route + "\nRecent activity:\n" + activity);
            Assert.That(world.CharacterOrderQuery.IsDrafted(actor), Is.True);
        }
    }
}
