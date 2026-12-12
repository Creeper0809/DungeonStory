using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentEscapeNavigationTests
    {
        private const int Width = 256;
        private static readonly CellCoord Start = new CellCoord(2, 0);
        private static readonly CellCoord ThroughDoor = new CellCoord(1, 0);
        private static readonly CellCoord ThroughPortal = new CellCoord(190, 0);
        private static readonly BoundaryCoord Door = new BoundaryCoord(2, 0, BoundaryAxis.Vertical);
        private static readonly EnvironmentStepInputs Leak = new EnvironmentStepInputs(20, 70,
            new[] { new EnvironmentSource(Start, EnvironmentChannels.ToxicGas, 100) });

        public static void Verify()
        {
            ResidentTakesCheapestPermittedExit(2, 4, true);
            ResidentTakesCheapestPermittedExit(2, 100, false);
            ResidentTakesCheapestPermittedExit(0, 4, false);
            IncomingOnlyPortalCannotReleaseATrappedResident();
            ResidentStaysWhenTheWholeFloorIsUnsafe();
        }

        private static GridWorld World()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            return catalog.CreateWorld(Width, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        }

        private static GridWorld SetUp(out TraversalLink incoming)
        {
            var world = World();
            Assert.That(world.TryChangeBoundary(Door, new CellBoundary(BoundaryKind.ClosedDoor, 2), out _, out _), Is.True);
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 0, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            incoming = new TraversalLink("inbound", new CellCoord(80, 0), Start, TraversalKind.Portal, 1, false);
            Assert.That(world.TryAddTraversalLink(incoming, out _), Is.True);
            return world;
        }

        private static void Expose(GridWorld world, TraversalPolicy policy)
        {
            Assert.That(world.Construction.Workforce.TryAdd("resident", Start, 4, policy), Is.True);
            // Exposure starts before enrollment so the worker cannot move before the route is observed.
            world.Tick(.25, Leak);
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.ToxicGas, Start, out float gas), Is.True);
            Assert.That(gas, Is.GreaterThanOrEqualTo(10));
            Assert.That(world.Residents.TryEnroll("resident"), Is.True);
        }

        private static TraversalPolicy Policy(int access, int doorCost) => new TraversalPolicy(access: (uint)access,
            walkCost: 2, doorCost: doorCost, environmentLimits: new[]
            {
                new TraversalLimit(EnvironmentChannels.ToxicGas, 0, 3)
            });

        [TestCase(2, 4, true)]
        [TestCase(2, 100, false)]
        [TestCase(0, 4, false)]
        public static void ResidentTakesCheapestPermittedExit(int access, int doorCost, bool throughDoor)
        {
            var world = SetUp(out var incoming);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("exit", Start, ThroughPortal, TraversalKind.Portal, 80, false), out _), Is.True);
            var policy = Policy(access, doorCost);
            Expose(world, policy);
            Assert.That(world.Navigation.IsStepCurrent(new TraversalStep(Start, incoming.From, incoming), policy), Is.False);
            Assert.That(world.Navigation.IsStepCurrent(new TraversalStep(ThroughDoor, Start), Policy(2, 4)), Is.False);
            var destination = throughDoor ? ThroughDoor : ThroughPortal;
            long before = world.Navigation.ExpandedNodes;
            for (int i = 0; i < 40 && world.Construction.Workforce.WorkerSnapshots[0].Cell == Start; i++)
                world.Tick(.1, Leak);
            long expanded = world.Navigation.ExpandedNodes - before;
            Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Cell, Is.EqualTo(destination));
            Assert.That(world.Grid.GetBoundary(Door).Kind, Is.EqualTo(throughDoor ? BoundaryKind.OpenDoor : BoundaryKind.ClosedDoor));
            Assert.That(world.Grid.GetBoundary(Door).RequiredAccess, Is.EqualTo(2u));
            Assert.That(expanded, Is.InRange(1L, (long)Width / 8), "A nearby safe exit must not require a whole-map cost field.");
            // Ordinary reachability still rejects entry into the origin after the evacuation.
            Assert.That(world.Navigation.FindPath(ThroughDoor, Start, Policy(2, 4)).Status, Is.EqualTo(PathStatus.Unreachable));
        }

        [Test]
        public static void IncomingOnlyPortalCannotReleaseATrappedResident()
        {
            var world = SetUp(out _);
            Expose(world, Policy(0, 4));
            for (int i = 0; i < 15; i++) world.Tick(.1, Leak);
            Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Cell, Is.EqualTo(Start));
            Assert.That(world.Residents.TryRead("resident", out var actor), Is.True);
            Assert.That(actor.Evacuating, Is.True);
            Assert.That(actor.EvacuationDestination.HasValue, Is.False);
            Assert.That(world.Grid.GetBoundary(Door).Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
        }

        [Test]
        public static void ResidentStaysWhenTheWholeFloorIsUnsafe()
        {
            var world = World();
            var vents = new EnvironmentSource[Width];
            for (int i = 0; i < vents.Length; i++)
                vents[i] = new EnvironmentSource(new CellCoord(i, 0), EnvironmentChannels.ToxicGas, 100);
            var pollution = new EnvironmentStepInputs(20, 70, vents);
            Assert.That(world.Construction.Workforce.TryAdd("resident", Start, 4), Is.True);
            world.Tick(.25, pollution);
            Assert.That(world.Residents.TryEnroll("resident"), Is.True);
            long before = world.Navigation.ExpandedNodes;
            for (int i = 0; i < 10 && world.Navigation.ExpandedNodes == before; i++) world.Tick(.1, pollution);
            long expanded = world.Navigation.ExpandedNodes - before;
            Assert.That(world.Residents.TryRead("resident", out var actor), Is.True);
            Assert.That(actor.Evacuating && !actor.EvacuationDestination.HasValue, Is.True);
            Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Cell, Is.EqualTo(Start));
        }
    }
}
