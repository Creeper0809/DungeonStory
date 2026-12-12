using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class ExcavationContractTests
    {
        private static readonly CellData Ground = new CellData(TerrainKind.Ground, CellArea.Interior);
        private static readonly CellData Rock = new CellData(TerrainKind.Ground, CellArea.Blocked);
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static CellCoord At(int x, int y = 1) => new CellCoord(x, y);

        private static WorldGridSimulation Cavern(params CellCoord[] open)
        {
            var cells = Enumerable.Repeat(Rock, 15).ToArray();
            foreach (var cell in open) cells[cell.Y * 5 + cell.X] = Ground;
            return new WorldGridSimulation(5, 3, cells, Array.Empty<BoundaryEdit>(),
                Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
        }

        private static float Read(WorldGridSimulation world, string channel, CellCoord cell)
        {
            Assert.That(world.Environment.Query.TryGetValue(channel, cell, out float value), Is.True, channel);
            return value;
        }

        public static void RunAll()
        {
            OpeningRockMakesASupportedPassageAndInvalidatesOldPaths();
            IsolatedOpeningCreatesItsOwnEnvironment();
            JoiningRoomsPreservesExistingHeatGasAndLight();
            OpeningAnOutsideConnectionMakesTheWholeRoomExterior();
            ExcavationCannotRemoveAFacilitysNaturalSupport();
            ExcavationOrdersRequireTheWholeCellYield();
            WorkerCancellationAndReloadProduceAndHaulOneYield();
            SupportedFacilityKeepsItsOrderedRockAcrossReload();
            ResidentStandingAboveRockDefersExcavationUntilAFloorIsBuilt();
            SurfaceWorkerExcavatesDiagonallyAfterCancellationAndReload();
            UpperSideApproachCannotCrossABlockingBoundary(true);
            UpperSideApproachCannotCrossABlockingBoundary(false);
            UpperSideApproachRequiresAStandableIntermediateCell();
            SourceDefinitionsDoNotRequireAnOpenOriginButRealSourcesDo();
            CaptivityContractTests.EscortRechecksCaptiveMobilityAfterCommittedMovementWithinOneAdvance();
            NaturalLedgesConnectBothDirectionsAndRouteMaps();
            RestrictedMobilityPreservesFlatWalkingAndStairs();
            LedgesRequireOpenCornersAndHeadClearance();
            LedgesDoNotPermitVerticalOrTwoCellJumps();
            ChangingLedgeSupportInvalidatesExistingPaths();
            LedgePresentationReturnsToExactEndpoints();
            SavedLedgePoliciesPreserveCapabilitiesAndRejectInvalidData();
            LoadedLedgesUseTheExistingInventoryWeightBudget();
        }

        [Test]
        public static void OpeningRockMakesASupportedPassageAndInvalidatesOldPaths()
        {
            var world = Cavern(At(1), At(3));
            var policy = new TraversalPolicy();
            var oldPath = world.Navigation.FindPath(At(1), At(1), policy);
            Assert.That(world.Navigation.CanOccupy(At(2), policy), Is.False);
            Assert.That(world.Navigation.FindPath(At(1), At(3), policy).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.TryExcavate(At(2), out _, out var reason), Is.True, reason.ToString());
            Assert.That(world.Navigation.IsPathCurrent(oldPath, policy), Is.False);
            Assert.That(world.Navigation.CanOccupy(At(2), policy), Is.True);
            Assert.That(world.Navigation.FindPath(At(1), At(3), policy).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.Rooms.TryGetRoom(At(2), out var room), Is.True);
            Assert.That(room.CellCount, Is.EqualTo(3));
            Assert.That(room.IsExterior, Is.False);
            Assert.That(world.TryExcavate(At(2), out _, out _), Is.False);
        }

        [Test]
        public static void IsolatedOpeningCreatesItsOwnEnvironment()
        {
            var world = Cavern();
            Assert.That(world.Rooms.Count, Is.Zero);
            Assert.That(world.TryExcavate(At(2), out _, out _), Is.True);
            Assert.That(world.Rooms.TryGetRoom(At(2), out var room), Is.True);
            Assert.That(room.CellCount, Is.EqualTo(1));
            Assert.That(room.IsExterior, Is.False);
            Assert.That(Read(world, EnvironmentChannels.Temperature, At(2)), Is.EqualTo(20));
            Assert.That(Read(world, EnvironmentChannels.Smoke, At(2)), Is.Zero);
            Assert.That(Read(world, EnvironmentChannels.Light, At(2)), Is.Zero);
            world.AdvanceEnvironment(1, Ambient);
            Assert.That(Read(world, EnvironmentChannels.Temperature, At(2)), Is.EqualTo(20).Within(.001));
        }

        [Test]
        public static void JoiningRoomsPreservesExistingHeatGasAndLight()
        {
            var world = Cavern(At(1), At(3));
            var illuminated = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(At(1), EnvironmentChannels.Light, 80) });
            world.Environment.Emissions.Deposit(new[]
            {
                new EnvironmentEmission(EnvironmentChannels.Temperature, At(1), 10),
                new EnvironmentEmission(EnvironmentChannels.Smoke, At(1), 4)
            });
            world.AdvanceEnvironment(1, illuminated);
            float temperature = Read(world, EnvironmentChannels.Temperature, At(1));
            float otherTemperature = Read(world, EnvironmentChannels.Temperature, At(3));
            float smoke = Read(world, EnvironmentChannels.Smoke, At(1));
            float light = Read(world, EnvironmentChannels.Light, At(1));
            Assert.That(temperature, Is.GreaterThan(20));
            Assert.That(smoke, Is.GreaterThan(0));
            world.Environment.Emissions.Deposit(new[]
            {
                new EnvironmentEmission(EnvironmentChannels.Temperature, At(1), 6)
            });
            Assert.That(world.TryExcavate(At(2), out _, out _), Is.True);
            Assert.That(world.Rooms.AreInSameRoom(At(1), At(3)), Is.True);
            Assert.That(Read(world, EnvironmentChannels.Temperature, At(2)),
                Is.EqualTo((temperature + otherTemperature + 20) / 3).Within(.001));
            Assert.That(Read(world, EnvironmentChannels.Smoke, At(1)), Is.EqualTo(smoke));
            Assert.That(Read(world, EnvironmentChannels.Smoke, At(2)), Is.Zero);
            Assert.That(Read(world, EnvironmentChannels.Light, At(1)), Is.EqualTo(light));
            Assert.That(Read(world, EnvironmentChannels.Light, At(2)), Is.Zero);
            world.AdvanceEnvironment(1, illuminated);
            Assert.That(Read(world, EnvironmentChannels.Smoke, At(2)), Is.GreaterThan(0));
            Assert.That(Read(world, EnvironmentChannels.Light, At(2)), Is.GreaterThan(0));
            Assert.That(Read(world, EnvironmentChannels.Temperature, At(2)),
                Is.EqualTo((temperature + otherTemperature + 20 + 6) / 3).Within(.001));
        }

        [Test]
        public static void OpeningAnOutsideConnectionMakesTheWholeRoomExterior()
        {
            var world = Cavern(At(1));
            Assert.That(world.Rooms.IsExterior(At(1)), Is.False);
            Assert.That(world.TryExcavate(At(0), out _, out _), Is.True);
            Assert.That(world.Rooms.IsExterior(At(1)), Is.True);
            Assert.That(world.Rooms.AreInSameRoom(At(0), At(1)), Is.True);
            world.AdvanceEnvironment(1, new EnvironmentStepInputs(7, 70));
            Assert.That(Read(world, EnvironmentChannels.Temperature, At(1)), Is.EqualTo(7));
        }

        [Test]
        public static void ExcavationCannotRemoveAFacilitysNaturalSupport()
        {
            var world = Cavern(At(2, 2));
            var footprint = new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure,
                SupportRequirement.Floor);
            Assert.That(world.TryPlace(new PlacementRequest("supported", At(2, 2), footprint), out _, out _), Is.True);
            Assert.That(world.CanExcavate(At(2)), Is.False);
            long revision = world.Grid.Revision;
            Assert.That(world.TryExcavate(At(2), out _, out var reason), Is.False);
            Assert.That(reason, Is.EqualTo(GridFailure.WouldRemoveSupport));
            Assert.That(world.Grid.Revision, Is.EqualTo(revision));
            Assert.That(world.Grid.TryGetCell(At(2), out var cell), Is.True);
            Assert.That(cell.Area, Is.EqualTo(CellArea.Blocked));
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(2, 2, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor)) }, out _, out _), Is.True);
            Assert.That(world.TryExcavate(At(2), out _, out _), Is.True);
            Assert.That(world.Grid.TryGetPlacement("supported", out _), Is.True);
        }

        private static GridWorld WorkingWorld()
        {
            var cells = Enumerable.Repeat(Ground, 6).ToArray();
            cells[3] = Rock;
            var world = ContractFacilityContent.CreateWorld(6, 1, Ground, initialCells: cells);
            Assert.That(world.Construction.Ground.TryDefineHarvest("rock", "stone", 4, 10, true), Is.True);
            return world;
        }

        [Test]
        public static void ExcavationOrdersRequireTheWholeCellYield()
        {
            var world = WorkingWorld();
            var ground = world.Construction.Ground;
            Assert.That(ground.TryAddNode(At(3, 0), "rock", 3), Is.False);
            Assert.That(ground.TryAddNode(At(2, 0), "rock", 4), Is.False);
            Assert.That(ground.TryAddNode(At(3, 0), "rock", 4), Is.True);
            Assert.That(ground.TryOrderHarvest(At(3, 0), 2), Is.False);
            Assert.That(ground.TryOrderHarvest(At(3, 0), 4), Is.True);
            Assert.That(ground.TryOrderHarvest(At(3, 0), 4), Is.False);
            Assert.That(ground.NodeSnapshots.Single().OrderedUnits, Is.EqualTo(4));
            Assert.That(ground.PileSnapshots, Is.Empty);
        }

        private static void Until(GridWorld world, Func<bool> reached)
        {
            for (int i = 0; i < 600 && !reached(); i++) world.Tick(.1, Ambient);
            Assert.That(reached(), Is.True);
        }

        private static GridWorld Reload(GridWorld world)
        {
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }

        private static int StoneCount(GridWorld world) =>
            world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("stone")) +
            world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("stone")) +
            world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count("stone"));

        [Test]
        public static void WorkerCancellationAndReloadProduceAndHaulOneYield()
        {
            var world = WorkingWorld();
            var target = At(3, 0);
            Assert.That(world.Construction.TryAddSupply("depot", At(0, 0), 20, out _), Is.True);
            Assert.That(world.Construction.Ground.TryAddNode(target, "rock", 4), Is.True);
            Assert.That(world.Construction.Ground.TryOrderHarvest(target, 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("miner", At(2, 0), 4), Is.True);
            Until(world, () => world.Construction.Workforce.WorkerSnapshots.Single().Stage == ConstructionWorkerStage.Harvesting);
            for (int i = 0; i < 10; i++) world.Tick(.1, Ambient);
            Assert.That(world.Construction.Ground.TryCancelHarvest(target), Is.True);
            world = Reload(world);
            for (int i = 0; i < 110; i++) world.Tick(.1, Ambient);
            Assert.That(world.Grid.TryGetCell(target, out var rock), Is.True);
            Assert.That(rock.Area, Is.EqualTo(CellArea.Blocked));
            Assert.That(rock.IsExcavated, Is.False);
            Assert.That(StoneCount(world), Is.Zero);
            Assert.That(world.Construction.Ground.TryOrderHarvest(target, 4), Is.True);
            Until(world, () => world.Construction.Workforce.WorkerSnapshots.Single().Stage == ConstructionWorkerStage.Harvesting);
            for (int i = 0; i < 10; i++) world.Tick(.1, Ambient);
            world = Reload(world);
            Until(world, () => world.Construction.SupplySnapshots.Single().Inventory.Count("stone") == 4);
            Assert.That(world.Grid.TryGetCell(target, out var opened), Is.True);
            Assert.That(opened.Area, Is.EqualTo(CellArea.Interior));
            Assert.That(opened.IsExcavated, Is.True);
            Assert.That(world.Construction.Ground.NodeSnapshots, Is.Empty);
            Assert.That(StoneCount(world), Is.EqualTo(4));
            world = Reload(world);
            Assert.That(world.Grid.TryGetCell(target, out var restoredCell), Is.True);
            Assert.That(restoredCell.IsExcavated, Is.True);
            Assert.That(world.Grid.TryGetCell(At(1, 0), out var authoredCell), Is.True);
            Assert.That(authoredCell.IsExcavated, Is.False);
            var legacy = GridWorldPersistence.CaptureForSceneReload(world);
            legacy.version = 91;
            for (int i = 0; i < legacy.cells.Length; i++) legacy.cells[i] &= 0xffff;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var legacyWorld, out var reason), Is.True, reason);
            Assert.That(legacyWorld.Grid.TryGetCell(target, out var legacyCell), Is.True);
            Assert.That(legacyCell.IsExcavated, Is.False);
            var invalid = GridWorldPersistence.CaptureForSceneReload(world);
            invalid.cells[0] = (int)TerrainKind.Ground + ((int)CellArea.Blocked << 8) + (1 << 16);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False);
            for (int i = 0; i < 150; i++) world.Tick(.1, Ambient);
            Assert.That(StoneCount(world), Is.EqualTo(4));
            Assert.That(world.Construction.Ground.TryOrderHarvest(target, 4), Is.False);
        }
        private static GridWorld SupportedRockWorld()
        {
            var cells = Enumerable.Repeat(Rock, 18).ToArray();
            for (int x = 0; x < 3; x++) cells[6 + x] = Ground;
            cells[2 * 6 + 3] = Ground;
            cells[2 * 6 + 4] = Ground;
            var world = ContractFacilityContent.CreateWorld(6, 3, Ground, initialCells: cells);
            Assert.That(world.Construction.Ground.TryDefineHarvest("rock", "stone", 4, 2, true), Is.True);
            Assert.That(world.Construction.TryAddSupply("depot", At(0), 20, out _), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("miner", At(2), 4), Is.True);
            return world;
        }

        [Test]
        public static void SupportedFacilityKeepsItsOrderedRockAcrossReload()
        {
            var world = SupportedRockWorld();
            var target = At(3);
            Assert.That(world.Facilities.TryPlaceForSetup("supported-table", "table", At(3, 2), 0, out var reason), Is.True, reason);
            Assert.That(world.Construction.Ground.TryAddNode(target, "rock", 4), Is.True);
            Assert.That(world.Construction.Ground.TryOrderHarvest(target, 4), Is.True);
            world = Reload(world);
            Assert.That(world.Facilities.TryGetSnapshot("supported-table", out _), Is.True);
            Assert.That(world.Construction.Ground.TryReadNode(target, out var node), Is.True);
            Assert.That(node.Units, Is.EqualTo(4));
            Assert.That(node.OrderedUnits, Is.EqualTo(4));
            for (int i = 0; i < 80; i++) world.Tick(.1, Ambient);
            Assert.That(world.Grid.TryGetCell(target, out var rock), Is.True);
            Assert.That(rock.Area, Is.EqualTo(CellArea.Blocked));
            Assert.That(rock.IsExcavated, Is.False);
            Assert.That(StoneCount(world), Is.Zero);
            Assert.That(world.Construction.Ground.TryReadNode(target, out node), Is.True);
            Assert.That(node.Units, Is.EqualTo(4));
            Assert.That(node.OrderedUnits, Is.EqualTo(4));
        }

        [Test]
        public static void ResidentStandingAboveRockDefersExcavationUntilAFloorIsBuilt()
        {
            var world = SupportedRockWorld();
            var target = At(3);
            var above = At(3, 2);
            Assert.That(world.Construction.Workforce.TryAdd("standing-resident", above, 4), Is.True);
            Assert.That(world.Construction.Workforce.SetPaused("standing-resident", true), Is.True);
            Assert.That(world.Construction.Ground.TryAddNode(target, "rock", 4), Is.True);
            Assert.That(world.Construction.Ground.TryOrderHarvest(target, 4), Is.True);
            for (int i = 0; i < 80; i++) world.Tick(.1, Ambient);
            Assert.That(world.Grid.TryGetCell(target, out var rock), Is.True);
            Assert.That(rock.Area, Is.EqualTo(CellArea.Blocked));
            Assert.That(rock.IsExcavated, Is.False);
            Assert.That(StoneCount(world), Is.Zero);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == "standing-resident").Cell, Is.EqualTo(above));
            Assert.That(world.Navigation.CanOccupy(above, new TraversalPolicy()), Is.True);
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(above.X, above.Y, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            Until(world, () => world.Construction.SupplySnapshots.Single().Inventory.Count("stone") == 4);
            Assert.That(world.Grid.TryGetCell(target, out var opened), Is.True);
            Assert.That(opened.Area, Is.EqualTo(CellArea.Interior));
            Assert.That(opened.IsExcavated, Is.True);
            Assert.That(world.Navigation.CanOccupy(above, new TraversalPolicy()), Is.True);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == "standing-resident").Cell, Is.EqualTo(above));
            Assert.That(StoneCount(world), Is.EqualTo(4));
        }
        private static GridWorld SurfaceExcavationWorld()
        {
            var cells = Enumerable.Repeat(Rock, 10).ToArray();
            for (int x = 0; x < 5; x++) cells[5 + x] = Ground;
            var world = ContractFacilityContent.CreateWorld(5, 2, Ground, initialCells: cells);
            Assert.That(world.Construction.Ground.TryDefineHarvest("rock", "stone", 4, 2, true), Is.True);
            Assert.That(world.Construction.Ground.TryAddNode(At(2, 0), "rock", 4), Is.True);
            Assert.That(world.Construction.Ground.TryOrderHarvest(At(2, 0), 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("surface-miner", At(1), 4), Is.True);
            return world;
        }

        [Test]
        public static void SurfaceWorkerExcavatesDiagonallyAfterCancellationAndReload()
        {
            var world = SurfaceExcavationWorld();
            var target = At(2, 0);
            WorkArea area = target;
            area = area.WithUpperSideApproaches().ExcludingStand(At(2));
            Assert.That(area.CanInteract(world.Navigation, new TraversalPolicy(), At(2)), Is.False);
            Assert.That(area.CanInteract(world.Navigation, new TraversalPolicy(), At(1)), Is.True);
            Until(world, () => world.Construction.Workforce.WorkerSnapshots.Single().Stage == ConstructionWorkerStage.Harvesting);
            world.Tick(.2, Ambient);
            Assert.That(world.Construction.Ground.TryCancelHarvest(target), Is.True);
            world = Reload(world);
            for (int i = 0; i < 30; i++) world.Tick(.1, Ambient);
            Assert.That(world.Grid.TryGetCell(target, out var rock), Is.True);
            Assert.That(rock.Area, Is.EqualTo(CellArea.Blocked));
            Assert.That(StoneCount(world), Is.Zero);
            Assert.That(world.Construction.Ground.TryOrderHarvest(target, 4), Is.True);
            Until(world, () => world.Construction.Workforce.WorkerSnapshots.Single().Stage == ConstructionWorkerStage.Harvesting);
            world.Tick(.2, Ambient);
            world = Reload(world);
            Until(world, () => world.Construction.Ground.NodeSnapshots.Count == 0);
            Assert.That(world.Grid.TryGetCell(target, out var excavated), Is.True);
            Assert.That(excavated.IsExcavated, Is.True);
            Assert.That(StoneCount(world), Is.EqualTo(4));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Cell, Is.EqualTo(At(1)));
            // The excavation completes from the surface before a separate hauling task starts.
            Assert.That(world.Navigation.CanOccupy(At(1), new TraversalPolicy()), Is.True);
            world = Reload(world);
            Assert.That(StoneCount(world), Is.EqualTo(4));
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void UpperSideApproachCannotCrossABlockingBoundary(bool wall)
        {
            var world = SurfaceExcavationWorld();
            var target = At(2, 0);
            WorkArea area = target;
            area = area.WithUpperSideApproaches().ExcludingStand(At(2));
            var edge = wall ? new BoundaryCoord(2, 1, BoundaryAxis.Vertical)
                : new BoundaryCoord(2, 1, BoundaryAxis.Horizontal);
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(wall ? BoundaryKind.Wall : BoundaryKind.Floor), out _, out _), Is.True);
            Assert.That(area.CanInteract(world.Navigation, new TraversalPolicy(), At(1)), Is.False);
            // Block the other upper side too, so the worker cannot simply walk around this wall.
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 1, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            for (int i = 0; i < 40; i++) world.Tick(.1, Ambient);
            Assert.That(StoneCount(world), Is.Zero);
            Assert.That(world.Grid.TryGetCell(target, out var rock), Is.True);
            Assert.That(rock.Area, Is.EqualTo(CellArea.Blocked));
        }

        [Test]
        public static void UpperSideApproachRequiresAStandableIntermediateCell()
        {
            var world = Cavern(At(1));
            WorkArea area = At(2, 0);
            area = area.WithUpperSideApproaches().ExcludingStand(At(2));
            Assert.That(world.Navigation.CanOccupy(At(1), new TraversalPolicy()), Is.True);
            Assert.That(area.CanInteract(world.Navigation, new TraversalPolicy(), At(1)), Is.False);
        }
        [Test]
        public static void SourceDefinitionsDoNotRequireAnOpenOriginButRealSourcesDo()
        {
            var world = Cavern(At(2));
            var environment = world.Environment;
            Assert.DoesNotThrow(() => environment.ValidateSourceDefinition(EnvironmentChannels.Temperature, 4, 0));
            Assert.DoesNotThrow(() => environment.ValidateSourceDefinition(EnvironmentChannels.Smoke, 4, 0));
            Assert.Throws<ArgumentException>(() => environment.ValidateSourceDefinition("missing-channel", 4, 0));
            Assert.Throws<ArgumentException>(() => environment.ValidateSourceDefinition(EnvironmentChannels.Smoke, 4, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => environment.ValidateSourceDefinition(EnvironmentChannels.Light, 101, 0));
            Assert.Throws<ArgumentException>(() => environment.ValidateSource(new EnvironmentSource(At(0, 0), EnvironmentChannels.Temperature, 4)));
            Assert.DoesNotThrow(() => environment.ValidateSource(new EnvironmentSource(At(2), EnvironmentChannels.Temperature, 4)));
            Assert.Throws<ArgumentException>(() => world.AdvanceEnvironment(1,
                new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(At(0, 0), EnvironmentChannels.Temperature, 4) })));
        }

        [Test]
        public static void NaturalLedgesConnectBothDirectionsAndRouteMaps()
        {
            var lower = At(1, 0); var upper = At(2);
            var world = Cavern(lower, At(1), upper);
            var policy = new TraversalPolicy();
            foreach (var from in new[] { lower, upper })
            {
                var to = from == lower ? upper : lower;
                var path = world.Navigation.FindPath(from, to, policy);
                Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
                Assert.That(path.Steps.Count, Is.EqualTo(1));
                Assert.That(path.Steps[0].IsLedge, Is.True);
                Assert.That(world.Navigation.IsStepCurrent(path.Steps[0], policy), Is.True);
                foreach (bool toward in new[] { false, true })
                {
                    var route = world.Navigation.MapRoutes(from, policy, toward).PathToOrFrom(to);
                    Assert.That(route.Status, Is.EqualTo(PathStatus.Success));
                    Assert.That(route.Steps.Single().From, Is.EqualTo(toward ? to : from));
                    Assert.That(route.Steps.Single().To, Is.EqualTo(toward ? from : to));
                }
            }
        }

        [Test]
        public static void RestrictedMobilityPreservesFlatWalkingAndStairs()
        {
            var lower = At(1, 0); var upper = At(2);
            var world = Cavern(At(0, 0), lower, At(1), upper);
            var policy = new TraversalPolicy(canOpenDoors: false, access: 4, walkCost: 80);
            var restricted = policy.ForMobility(.49);
            Assert.That(policy.ForMobility(.5), Is.SameAs(policy));
            Assert.That(policy.ForMobility(.2), Is.SameAs(restricted));
            Assert.That(restricted.ForMobility(0), Is.SameAs(restricted));
            Assert.That(world.Navigation.FindPath(lower, upper, restricted).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.Navigation.IsStepCurrent(new TraversalStep(lower, upper), restricted), Is.False);
            Assert.That(world.Navigation.FindPath(At(0, 0), lower, restricted).Cost, Is.EqualTo(80));
            Assert.That(world.TryAddTraversalLink(new TraversalLink("ledge-stairs", lower, upper,
                TraversalKind.Stairs, 120, requiredAccess: 4), out _), Is.True);
            var stairs = world.Navigation.FindPath(lower, upper, restricted);
            Assert.That(stairs.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(stairs.Steps.Single().Kind, Is.EqualTo(TraversalKind.Stairs));
            Assert.That(world.Navigation.IsStepCurrent(stairs.Steps.Single(), restricted), Is.True);
        }

        [Test]
        public static void LedgesRequireOpenCornersAndHeadClearance()
        {
            var lower = At(1, 0); var upper = At(2); var policy = new TraversalPolicy();
            for (int obstruction = 0; obstruction < 3; obstruction++)
            {
                var world = obstruction == 2 ? Cavern(lower, upper) : Cavern(lower, At(1), upper);
                if (obstruction < 2)
                {
                    var edge = obstruction == 0 ? new BoundaryCoord(2, 1, BoundaryAxis.Vertical)
                        : new BoundaryCoord(1, 1, BoundaryAxis.Horizontal);
                    Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(edge,
                        new CellBoundary(obstruction == 0 ? BoundaryKind.Wall : BoundaryKind.Floor)) }, out _, out _), Is.True);
                }
                foreach (var from in new[] { lower, upper })
                {
                    var to = from == lower ? upper : lower;
                    Assert.That(world.Navigation.IsStepCurrent(new TraversalStep(from, to), policy), Is.False);
                    Assert.That(world.Navigation.FindPath(from, to, policy).Status, Is.EqualTo(PathStatus.Unreachable));
                    Assert.That(world.Navigation.MapRoutes(from, policy, false).PathToOrFrom(to).Status,
                        Is.EqualTo(PathStatus.Unreachable));
                }
            }
        }

        [Test]
        public static void LedgesDoNotPermitVerticalOrTwoCellJumps()
        {
            var world = Cavern(At(1, 0), At(1), At(2, 2));
            var policy = new TraversalPolicy();
            Assert.That(world.Navigation.CanOccupy(At(2, 2), policy), Is.True);
            Assert.That(world.Navigation.FindPath(At(1, 0), At(2, 2), policy).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.Navigation.IsStepCurrent(new TraversalStep(At(1, 0), At(2, 2)), policy), Is.False);
            var vertical = Cavern(At(1, 0), At(1));
            Assert.That(vertical.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor)) }, out _, out _), Is.True);
            Assert.That(vertical.Navigation.CanOccupy(At(1), policy), Is.True);
            Assert.That(vertical.Navigation.FindPath(At(1, 0), At(1), policy).Status, Is.EqualTo(PathStatus.Unreachable));
        }

        [Test]
        public static void ChangingLedgeSupportInvalidatesExistingPaths()
        {
            var lower = At(1, 0); var upper = At(2);
            var world = Cavern(lower, At(1), upper); var policy = new TraversalPolicy();
            var path = world.Navigation.FindPath(lower, upper, policy);
            Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.TryExcavate(At(2, 0), out _, out _), Is.True);
            Assert.That(world.Navigation.IsPathCurrent(path, policy), Is.False);
            Assert.That(world.Navigation.IsStepCurrent(path.Steps.Single(), policy), Is.False);
            Assert.That(world.Navigation.CanOccupy(upper, policy), Is.False);
        }

        [Test]
        public static void LedgePresentationReturnsToExactEndpoints()
        {
            foreach (var from in new[] { At(1, 0), At(2) })
            {
                var to = from == At(1, 0) ? At(2) : At(1, 0);
                var step = new TraversalStep(from, to);
                Assert.That(step.PositionLift(0), Is.Zero);
                Assert.That(step.PositionLift(1), Is.Zero);
                Assert.That(step.PositionLift(.5), Is.GreaterThan(0));
                // Both travel directions clear the upper lip with space for the feet.
                double upper=Math.Max(from.Y,to.Y);
                foreach(double t in new[]{.3,.5,.7})
                    Assert.That(from.Y+(to.Y-from.Y)*t+step.PositionLift(t),Is.GreaterThan(upper));
                double leftSlope=(step.PositionLift(.5)-step.PositionLift(.499))/.001;
                double rightSlope=(step.PositionLift(.501)-step.PositionLift(.5))/.001;
                Assert.That(Math.Abs(leftSlope-rightSlope),Is.LessThan(.01),"No cusp at the middle of a jump.");
                var stairs = new TraversalStep(from, to, new TraversalLink("stairs", from, to, TraversalKind.Stairs, 100));
                Assert.That(stairs.IsLedge, Is.False);
                Assert.That(stairs.PositionLift(.5), Is.Zero);
            }
        }

        [Test]
        public static void SavedLedgePoliciesPreserveCapabilitiesAndRejectInvalidData()
        {
            var saved = SavedTraversalPolicy.Capture(new TraversalPolicy(canStepLedges: false, minimumLedgeWalking: .7));
            Assert.That(saved.ledgeVersion, Is.EqualTo(1));
            var restored = saved.CreatePolicy();
            Assert.That(restored.CanStepLedges, Is.False);
            Assert.That(restored.MinimumLedgeWalking, Is.EqualTo(.7));
            saved.ledgeVersion = 0;
            restored = saved.CreatePolicy();
            Assert.That(restored.CanStepLedges, Is.True);
            Assert.That(restored.MinimumLedgeWalking, Is.EqualTo(.5));
            saved.ledgeVersion = 2;
            Assert.Throws<ArgumentException>(() => saved.CreatePolicy());
            saved.ledgeVersion = 1;
            foreach (double invalid in new[] { -.1, double.NaN, double.PositiveInfinity })
            {
                saved.minimumLedgeWalking = invalid;
                Assert.Throws<ArgumentOutOfRangeException>(() => saved.CreatePolicy());
            }
        }

        [Test]
        public static void LoadedLedgesUseTheExistingInventoryWeightBudget()
        {
            var bag = new DungeonStory.World.Inventory.StockInventory(4, massGrams: _ => 1000);
            Assert.That(bag.TryAdd("stone", 4), Is.True);
            var load = bag.RemainingLoad();
            Assert.That(load.Full, Is.True);
            Assert.That(load.IsOverloaded, Is.False, "A full legal bag can still use a low ledge.");
            Assert.That(bag.RemainingLoad(.75).IsOverloaded, Is.True, "Reduced carrying capacity preserves the load but forbids a ledge.");
            Assert.That(bag.Count("stone"), Is.EqualTo(4));
            Assert.That(bag.RemainingLoad(1).IsOverloaded, Is.False);
        }
    }
}
