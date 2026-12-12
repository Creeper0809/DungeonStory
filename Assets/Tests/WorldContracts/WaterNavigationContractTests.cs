using System;
using System.Linq;
using DungeonStory.World.Navigation;
using DungeonStory.World.Environment;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using DungeonStory.World.Persistence;
using DungeonStory.World.Liquids;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class WaterNavigationContractTests
    {
        private sealed class Medium : ITraversalMedium
        {
            private readonly float[] depths;
            private readonly int width;
            private readonly List<CellCoord> occupied = new();
            public IReadOnlyList<CellCoord> OccupiedCells => occupied;
            public long TraversalRevision { get; private set; }
            internal Medium(int width, int height) { this.width = width; depths = new float[width * height]; }
            public float DepthAt(CellCoord cell) => depths[cell.Y * width + cell.X];
            internal void Set(CellCoord cell, float depth)
            {
                depths[cell.Y * width + cell.X] = depth;
                occupied.Remove(cell); if (depth > 0) occupied.Add(cell);
                TraversalRevision++;
            }
        }
        private static CellCoord At(int x, int y = 0) => new CellCoord(x, y);
        private static WorldGridSimulation World(int width, int height, params BoundaryEdit[] edges) =>
            new WorldGridSimulation(width, height,
                Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), width * height).ToArray(),
                edges, Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
        private static BoundaryEdit Floor(int x) => new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));

        [Test]
        public void SurfaceWetnessKeepsWalkingSpeedAndWadingInvalidatesTheRoute()
        {
            var world = World(2, 1, Floor(0), Floor(1));
            var water = new LiquidSimulation(world.Grid, new LiquidDefinition("water", 1000, 10));
            world.Navigation.BindMedium(water);
            var policy = new TraversalPolicy();
            Assert.That(water.TryDeposit(At(1), "water", 3), Is.True);
            var wetPath = world.Navigation.FindPath(At(0), At(1), policy);
            Assert.That(wetPath.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(wetPath.Cost, Is.EqualTo(100), "A thin surface film must not halve walking speed.");
            Assert.That(water.TryDeposit(At(1), "water", 47), Is.True);
            Assert.That(world.Navigation.IsPathCurrent(wetPath, policy), Is.False);
            var wading = world.Navigation.FindPath(At(0), At(1), policy);
            Assert.That(wading.Cost, Is.EqualTo(200));
            Assert.That(water.TryWithdraw(At(1), "water", 47, () => true), Is.True);
            Assert.That(world.Navigation.IsPathCurrent(wading, policy), Is.False);
            Assert.That(world.Navigation.FindPath(At(0), At(1), policy).Cost, Is.EqualTo(100));
            Assert.That(water.TotalUnits, Is.EqualTo(3));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FullImmersionPreservesGasAndBlocksTransitUntilDrainage(bool dense)
        {
            const int width = 64, floodedX = 31;
            var edges = new List<BoundaryEdit>
            {
                new BoundaryEdit(new BoundaryCoord(0, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(width, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall))
            };
            for (int x = 0; x < width; x++) edges.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            var world = new WorldGridSimulation(width, 1,
                Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), width).ToArray(),
                edges, Array.Empty<PlacementRequest>(), new[] { new GasDefinition("test-gas", .5f, 1, halfLifeSeconds: 1) });
            var water = new Medium(width, 1);
            world.BindFluidMedium(water);
            var emissions = new List<EnvironmentEmission>();
            for (int x = dense ? 0 : floodedX; x <= floodedX; x++) emissions.Add(new EnvironmentEmission("test-gas", At(x), 100));
            world.Environment.Emissions.Deposit(emissions.ToArray());
            var ambient = new EnvironmentStepInputs(20, 0);
            world.AdvanceEnvironment(.25, ambient);
            Assert.That(world.Environment.Query.TryGetValue("test-gas", At(floodedX), out float before), Is.True);
            world.AdvanceEnvironment(.125, ambient); // Invalidate an already prepared dense band when the water arrives.
            water.Set(At(floodedX), 1);
            Assert.That(world.Environment.CanReceiveEmission("test-gas", At(floodedX)), Is.False);
            world.AdvanceEnvironment(.125, ambient);
            world.AdvanceEnvironment(1, ambient);
            Assert.That(world.Environment.Query.TryGetValue("test-gas", At(floodedX), out float retained), Is.True);
            Assert.That(retained, Is.EqualTo(before));
            Assert.That(world.Environment.Query.TryGetValue("test-gas", At(floodedX + 1), out float blocked), Is.True);
            Assert.That(blocked, Is.Zero);
            water.Set(At(floodedX), 0);
            world.AdvanceEnvironment(.25, ambient);
            Assert.That(world.Environment.Query.TryGetValue("test-gas", At(floodedX + 1), out float resumed), Is.True);
            Assert.That(resumed, Is.GreaterThan(0));
        }

        [Test]
        public void BoundDepthReplacesLegacyWaterAndShallowWaterKeepsStructuralSupport()
        {
            var world = new WorldGridSimulation(2, 2,
                Enumerable.Repeat(new CellData(TerrainKind.DeepWater, CellArea.Interior), 4).ToArray(),
                Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
            var water = new Medium(2, 2);
            world.Navigation.BindMedium(water);
            var policy = new TraversalPolicy();
            Assert.That(world.Navigation.CanOccupy(At(0), policy), Is.True);
            water.Set(At(1), .64f);
            var path = world.Navigation.FindPath(At(0), At(1), policy);
            Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(path.Cost, Is.EqualTo(200));
            water.Set(At(0, 1), .64f);
            Assert.That(world.Navigation.CanOccupy(At(0, 1), policy), Is.False);
        }

        [Test]
        public void FloodInvalidatesCachedPathsAndRouteSnapshotsThenDrainRestoresWalking()
        {
            var world = World(3, 1, Floor(0), Floor(1), Floor(2));
            var water = new Medium(3, 1);
            world.Navigation.BindMedium(water);
            var policy = new TraversalPolicy();
            var path = world.Navigation.FindPath(At(0), At(2), policy);
            var routes = world.Navigation.MapRoutes(At(0), policy, false);
            Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
            water.Set(At(1), .65f);
            Assert.That(world.Navigation.IsPathCurrent(path, policy), Is.False);
            Assert.That(world.Navigation.IsPathCurrent(routes.PathToOrFrom(At(2)), policy), Is.False);
            Assert.That(world.Navigation.FindPath(At(0), At(2), policy).Status, Is.Not.EqualTo(PathStatus.Success));
            water.Set(At(1), 0);
            Assert.That(world.Navigation.FindPath(At(0), At(2), policy).Status, Is.EqualTo(PathStatus.Success));
            Assert.Throws<InvalidOperationException>(() => world.Navigation.BindMedium(new Medium(3, 1)));
        }

        [Test]
        public void FloodedNonswimmerCanLeaveSupportedOriginButCannotEnterDeepWater()
        {
            var world = World(3, 1, Floor(0), Floor(1), Floor(2));
            var water = new Medium(3, 1);
            world.Navigation.BindMedium(water);
            water.Set(At(1), 1);
            var policy = new TraversalPolicy();
            Assert.That(world.Navigation.CanOccupy(At(1), policy), Is.False);
            var escape = world.Navigation.FindPath(At(1), At(0), policy);
            Assert.That(escape.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.IsStepCurrent(escape.Steps[0], policy), Is.True);
            Assert.That(world.Navigation.FindPath(At(0), At(2), policy).Status, Is.Not.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.MapRoutes(At(0), policy, true).TryGetCost(At(1), out _), Is.True);
        }

        [Test]
        public void NonswimmerCanClimbSupportedNaturalLedgeOutOfSuddenDeepFlood()
        {
            var rock = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var ground = new CellData(TerrainKind.Ground, CellArea.Interior);
            var cells = Enumerable.Repeat(rock, 6).ToArray();
            cells[0] = ground; cells[3] = ground; cells[4] = ground;
            var world = new WorldGridSimulation(3, 2, cells, Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
            var water = new Medium(3, 2);
            world.BindFluidMedium(water);
            CellCoord origin = At(0), refuge = At(1, 1);
            var policy = new TraversalPolicy();
            var dry = world.Navigation.FindPath(origin, refuge, policy);
            Assert.That(dry.Status, Is.EqualTo(PathStatus.Success));
            water.Set(origin, 1);
            Assert.That(world.Navigation.IsPathCurrent(dry, policy), Is.False);
            var escape = world.Navigation.FindNearest(origin, policy, cell => cell == refuge, out var destination);
            Assert.That(escape.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(destination, Is.EqualTo(refuge));
            Assert.That(escape.Steps.Single().IsLedge, Is.True);
            Assert.That(escape.Steps.Single().Kind, Is.EqualTo(TraversalKind.Walk));
            Assert.That(world.Navigation.IsStepCurrent(escape.Steps.Single(), policy), Is.True);
            Assert.That(world.Navigation.MapRoutes(refuge, policy, true).TryGetCost(origin, out _), Is.True);
            Assert.That(world.Navigation.FindPath(refuge, origin, policy).Status, Is.Not.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.FindPath(origin, refuge, policy.ForMobility(.1)).Status, Is.Not.EqualTo(PathStatus.Success));
        }

        [Test]
        public void SupportedShallowBankUsesNaturalLedgeInBothDirectionsWithoutLinks()
        {
            var rock=new CellData(TerrainKind.Ground,CellArea.Blocked);
            var open=new CellData(TerrainKind.Ground,CellArea.Interior);
            var cells=Enumerable.Repeat(rock,6).ToArray();
            cells[0]=open;cells[3]=open;cells[4]=open;
            var world=new WorldGridSimulation(3,2,cells,Array.Empty<BoundaryEdit>(),Array.Empty<PlacementRequest>(),ContractFacilityContent.CompileGases());
            var water=new Medium(3,2);world.BindFluidMedium(water);
            var lower=At(0);var upper=At(1,1);var policy=new TraversalPolicy();
            foreach(float depth in new[]{.25f,.64f})
            {
                water.Set(lower,depth);
                foreach(var origin in new[]{lower,upper})
                {
                    var target=origin==lower?upper:lower;
                    var path=world.Navigation.FindPath(origin,target,policy);
                    Assert.That(path.Status,Is.EqualTo(PathStatus.Success));
                    Assert.That(path.Steps.Single().IsLedge,Is.True);
                    Assert.That(path.Steps.Single().Link,Is.Null);
                    Assert.That(world.Navigation.TryGetStepDuration(path.Steps.Single(),policy,out double seconds),Is.True);
                    Assert.That(seconds,Is.EqualTo(policy.WalkCost/100.0),"A natural hop uses one horizontal step time, not a doubled airborne interval.");
                    Assert.That(world.Navigation.IsStepCurrent(path.Steps.Single(),policy),Is.True);
                    Assert.That(world.Navigation.FindPath(origin,target,policy.ForMobility(.1)).Status,Is.Not.EqualTo(PathStatus.Success));
                }
            }
            water.Set(lower,.65f);
            Assert.That(world.Navigation.FindPath(upper,lower,policy).Status,Is.Not.EqualTo(PathStatus.Success),"Deep water is not a nonswimmer landing site.");
        }

        [Test]
        public void BoundLedgeCurveControlsForwardReverseRoutesAndInvalidatesCachedTiming()
        {
            var rock=new CellData(TerrainKind.Ground,CellArea.Blocked);
            var open=new CellData(TerrainKind.Ground,CellArea.Interior);
            var cells=Enumerable.Repeat(rock,6).ToArray();cells[0]=open;cells[3]=open;cells[4]=open;
            var world=new WorldGridSimulation(3,2,cells,Array.Empty<BoundaryEdit>(),Array.Empty<PlacementRequest>(),ContractFacilityContent.CompileGases());
            var lower=At(0);var upper=At(1,1);var policy=new TraversalPolicy();
            var old=world.Navigation.FindPath(lower,upper,policy);
            var samples=Enumerable.Range(0,65).Select(i=>(float)(4*(i/64.0)*(1-i/64.0))).ToArray();
            var motion=new LedgeMotionDefinition(.75,samples);
            world.Navigation.BindLedgeMotion(motion);samples[32]=0;
            Assert.That(world.Navigation.IsPathCurrent(old,policy),Is.False);
            foreach(var origin in new[]{lower,upper})
            {
                var target=origin==lower?upper:lower;
                var path=world.Navigation.FindPath(origin,target,policy);
                Assert.That(path.Cost,Is.EqualTo(75));
                Assert.That(path.Steps.Single().PositionLift(.5),Is.EqualTo(1));
                Assert.That(world.Navigation.TryGetStepDuration(path.Steps.Single(),policy,out var duration),Is.True);
                Assert.That(duration,Is.EqualTo(.75));
                var reverse=world.Navigation.MapRoutes(target,policy,true).PathToOrFrom(origin);
                Assert.That(reverse.Cost,Is.EqualTo(path.Cost));
                Assert.That(reverse.Steps.Single().PositionLift(.5),Is.EqualTo(1));
            }
            Assert.Throws<InvalidOperationException>(()=>world.Navigation.BindLedgeMotion(LedgeMotionDefinition.Default));
            samples[0]=1;
            Assert.Throws<ArgumentException>(()=>new LedgeMotionDefinition(1,samples));
        }

        [Test]
        public void OneCellHighShallowPassageBelowSealedWaterRemainsWalkableForAShortBody()
        {
            var ceiling=new BoundaryCoord(0,1,BoundaryAxis.Horizontal);
            var world=World(1,3,Floor(0),new BoundaryEdit(ceiling,new CellBoundary(BoundaryKind.Floor)));
            var water=new Medium(1,3);world.Navigation.BindMedium(water);
            water.Set(At(0),.2f);water.Set(At(0,1),1);
            // This tunnel has one cell of headroom; the default two-cell body cannot enter it.
            var shortBody = new TraversalPolicy(standingHeightCells: 1);
            Assert.That(world.Navigation.CanOccupy(At(0),new TraversalPolicy()),Is.False);
            Assert.That(world.Navigation.CanOccupy(At(0),shortBody),Is.True);
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(ceiling,new CellBoundary(BoundaryKind.Open))},out _,out _),Is.True);
            Assert.That(world.Navigation.CanOccupy(At(0),shortBody),Is.False,
                "Removing the seal connects the shallow standing cell to water above it.");
        }

        [Test]
        public void SwimmingPolicyPreservesCustomPostureAndRejectsInvalidSavedValues()
        {
            var saved=JsonUtility.FromJson<SavedTraversalPolicy>(JsonUtility.ToJson(SavedTraversalPolicy.Capture(
                new TraversalPolicy(canSwim:true,swimmingBodyDepth:.68f))));
            Assert.That(saved.CreatePolicy().SwimmingBodyDepth,Is.EqualTo(.68f));
            Assert.That(saved.CreatePolicy().ForMobility(.1).SwimmingBodyDepth,Is.EqualTo(.68f));
            saved.swimmingBodyDepth=1;
            Assert.Throws<ArgumentOutOfRangeException>(()=>saved.CreatePolicy());
            saved.swimmingVersion=2;
            Assert.Throws<ArgumentException>(()=>saved.CreatePolicy());
            saved.swimmingVersion=0;
            Assert.That(saved.CreatePolicy().SwimmingBodyDepth,Is.EqualTo(.55f),"Pre-swimming saves retain the original default posture");
        }

        [Test]
        public void SwimmerCrossesPartialSurfaceAboveDeepWaterAndRechecksMobility()
        {
            var world = World(4, 3);
            var water = new Medium(4, 3);
            world.Navigation.BindMedium(water);
            for (int x = 0; x < 4; x++) { water.Set(At(x), 1); water.Set(At(x, 1), .2f); }
            var policy = new TraversalPolicy(canSwim: true);
            Assert.That(world.Navigation.TryGetSwimmingSurface(At(1, 1), out float line), Is.True);
            Assert.That(line, Is.EqualTo(.2f));
            Assert.That(world.Navigation.TryGetSwimmingSurface(At(1), out _), Is.False);
            var path = world.Navigation.FindPath(At(0, 1), At(3, 1), policy);
            Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(path.Cost, Is.EqualTo(900));
            Assert.That(path.Steps.All(step => step.Kind == TraversalKind.Swim && step.From.Y == 1 && step.To.Y == 1), Is.True);
            var reverse = world.Navigation.MapRoutes(At(3, 1), policy, true).PathToOrFrom(At(0, 1));
            Assert.That(reverse.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(reverse.Cost, Is.EqualTo(path.Cost));
            Assert.That(world.Navigation.FindPath(At(0), At(3), policy).Status, Is.Not.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.IsStepCurrent(path.Steps[0], policy.ForMobility(.1)), Is.False);
            Assert.That(policy.ForMobility(0).CanSwim, Is.False);
            water.Set(At(1, 2), .1f);
            Assert.That(world.Navigation.IsPathCurrent(path, policy), Is.False);
            Assert.That(world.Navigation.IsStepCurrent(path.Steps[0], policy), Is.False);
        }

        [Test]
        public void SwimmingEntersAndLeavesSupportedBankWithoutAllowingDryAirTravel()
        {
            var world = World(3, 3, new BoundaryEdit(new BoundaryCoord(0, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            var water = new Medium(3, 3);
            world.Navigation.BindMedium(water);
            water.Set(At(1), 1); water.Set(At(2), 1);
            var policy = new TraversalPolicy(canSwim: true);
            foreach (bool reverse in new[] { false, true })
            {
                var start = reverse ? At(2) : At(0, 1);
                var target = reverse ? At(0, 1) : At(2);
                var path = world.Navigation.FindPath(start, target, policy);
                Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
                Assert.That(path.Steps.All(step => step.Kind == TraversalKind.Swim), Is.True);
                Assert.That(world.Navigation.MapRoutes(target, policy, true).PathToOrFrom(start).Cost, Is.EqualTo(path.Cost));
            }
            Assert.That(world.Navigation.FindPath(At(0, 1), At(1, 1), policy).Status, Is.Not.EqualTo(PathStatus.Success));
        }

        [Test]
        public void SwimmingSurfaceRequiresOpenHeadroomAndConnectedWaterBelow()
        {
            var world = World(2, 3);
            var water = new Medium(2, 3);
            world.Navigation.BindMedium(water);
            water.Set(At(0), 1); water.Set(At(0, 1), .2f);
            Assert.That(world.Navigation.TryGetSwimmingSurface(At(0, 1), out _), Is.True);
            var ceiling = new BoundaryCoord(0, 2, BoundaryAxis.Horizontal);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(ceiling, new CellBoundary(BoundaryKind.Roof)) }, out _, out _), Is.True);
            Assert.That(world.Navigation.TryGetSwimmingSurface(At(0, 1), out _), Is.False);
            water.Set(At(1, 1), .2f);
            Assert.That(world.Navigation.TryGetSwimmingSurface(At(1, 1), out _), Is.False);
        }

        [TestCase(BoundaryKind.Wall)]
        [TestCase(BoundaryKind.Floor)]
        [TestCase(BoundaryKind.Roof)]
        [TestCase(BoundaryKind.ClosedDoor)]
        public void SolidBoundariesBlockSwimmingByPassageOrByClosingTheBreathingSurface(BoundaryKind kind)
        {
            bool verticalBoundary = kind == BoundaryKind.Wall || kind == BoundaryKind.ClosedDoor;
            int width = verticalBoundary ? 2 : 1, height = verticalBoundary ? 1 : 2;
            var destination = verticalBoundary ? At(1) : At(0, 1);
            var edge = verticalBoundary ? new BoundaryCoord(1, 0, BoundaryAxis.Vertical) : new BoundaryCoord(0, 1, BoundaryAxis.Horizontal);
            var world = World(width, height, new BoundaryEdit(edge, new CellBoundary(kind)));
            var water = new Medium(width, height);
            world.Navigation.BindMedium(water);
            water.Set(At(0), 1); water.Set(destination, 1);
            var policy = new TraversalPolicy(canSwim: true);
            Assert.That(world.Navigation.CanOccupy(destination, policy), Is.True);
            Assert.That(world.Navigation.CanOccupy(At(0), policy), Is.EqualTo(verticalBoundary));
            Assert.That(world.Navigation.TryGetSwimmingSurface(At(0), out _), Is.EqualTo(verticalBoundary),
                "A horizontal floor or roof seals the lower cell's breathing surface; a vertical wall does not.");
            Assert.That(world.Navigation.FindPath(At(0), destination, policy).Status,
                Is.EqualTo(verticalBoundary ? PathStatus.Unreachable : PathStatus.Blocked));
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
            Assert.That(world.Navigation.FindPath(At(0), destination, policy).Status == PathStatus.Success, Is.EqualTo(verticalBoundary));
            if (!verticalBoundary)
            {
                Assert.That(world.Navigation.TryGetSwimmingSurface(At(0), out _), Is.False,
                    "After opening the seal, the lower cell is submerged beneath the upper wet cell.");
                Assert.That(world.Navigation.CanOccupy(At(0), policy), Is.False);
            }
        }
    }
}
