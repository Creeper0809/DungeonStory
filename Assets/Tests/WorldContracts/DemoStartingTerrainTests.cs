using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using NUnit.Framework;

namespace DungeonStory.World.Contracts.Tests
{
    public sealed class DemoStartingTerrainTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void PausedSceneRestoreRebuildsDaylightOrExplicitLampBeforeAnyTick(bool lamp)
        {
            var world = new DungeonStory.World.Runtime.GridWorld(7, 3,
                new CellData(TerrainKind.Ground, lamp ? CellArea.Interior : CellArea.Exterior));
            var at = new CellCoord(2, 0);
            var inputs = new EnvironmentStepInputs(20, lamp ? 0 : 70, lamp
                ? new[] { new EnvironmentSource(at, EnvironmentChannels.Light, 80, 3) }
                : Array.Empty<EnvironmentSource>());
            world.RefreshLighting(inputs);
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Light, at, out var before), Is.True);
            Assert.That(before, Is.GreaterThan(20));
            double seconds = world.Facilities.SimulatedSeconds;
            double stepRemainder = world.Facilities.SecondsSinceLastStep;
            var saved = DungeonStory.World.Persistence.GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(saved, world,
                out var restored, out var failure), Is.True, failure);
            Assert.That(restored.Environment.Query.TryGetValue(EnvironmentChannels.Light, at, out var after), Is.True);
            Assert.That(after, Is.EqualTo(before).Within(.001f), "A paused load must rebuild its real lighting before the first simulation tick.");
            Assert.That(restored.Facilities.SimulatedSeconds, Is.EqualTo(seconds));
            Assert.That(restored.Facilities.SecondsSinceLastStep, Is.EqualTo(stepRemainder));
            restored.Environment.ReadDirectLight(out var origins, out var strengths);
            int index = at.Y * restored.Grid.Width + at.X;
            if (lamp)
            {
                Assert.That(strengths[index], Is.GreaterThan(0));
                Assert.That(origins[index], Is.EqualTo(at));
            }
            else Assert.That(strengths[index], Is.Zero, "Daylight is not an authored local lamp.");
            var withoutLamp = new EnvironmentStepInputs(20, 5);
            restored.RefreshLighting(withoutLamp);
            restored.Environment.ReadDirectLight(out origins, out strengths);
            Assert.That(strengths[index], Is.Zero, "Removing a paused light source must clear its direct-light query.");
            Assert.That(restored.Environment.Query.TryGetValue(EnvironmentChannels.Light, at, out var removed), Is.True);
            Assert.That(removed, Is.LessThan(after));
            restored.RefreshLighting(withoutLamp);
            Assert.That(restored.Environment.Query.TryGetValue(EnvironmentChannels.Light, at, out var repeated), Is.True);
            Assert.That(repeated, Is.EqualTo(removed).Within(.001f));
            Assert.That(restored.Facilities.SimulatedSeconds, Is.EqualTo(seconds));
            Assert.That(restored.Facilities.SecondsSinceLastStep, Is.EqualTo(stepRemainder));
        }

        private static readonly TerrainStartFootprint Start = new TerrainStartFootprint(
            2, 9, 8, 3, CellArea.Exterior, true, 2);
        private static readonly TraversalPolicy Walking = new TraversalPolicy(
            allowedKinds: TraversalKind.Walk, standingHeightCells: 3);

        [Test]
        public void SupportedDemoDimensions_KeepNearbyLandmarksAndLocalInstallationSpace()
        {
            foreach (int seed in new[] { 61429, 73911, -16 })
            foreach (int width in new[] { 128, 192, 256 })
            foreach (int depth in new[] { 24, 48, 72 })
            for (int relief = 0; relief <= 5; relief++)
            {
                var profile = Profile(width, depth, relief, GenerationFrequency.Rare);
                var result = Generate(seed, width, depth, profile);
                string context = $"seed={seed}, width={width}, depth={depth}, relief={relief}";
                CheckLandmarks(result, depth, true, context);
                CheckRepeat(result, Generate(seed, width, depth, profile), context);
            }
        }

        [Test]
        public void DifferentSeeds_ReproduceSixLayoutsAndVaryLakeDepthAndCaveShape()
        {
            var observed = new List<(int caveSide, int caveGap, int lakeSide, int lakeGap, int pumpSide, int pumpGap,
                int caveLength, int caveDepth, double lakeDepth, bool secondOpening)>();
            var profile = Profile(128, 24, 3, GenerationFrequency.Rare);
            foreach (int seed in Enumerable.Range(0, 62).Concat(new[] { 61429, 73911 }))
            {
                var result = Generate(seed, 128, 24, profile);
                string context = "variation seed=" + seed;
                observed.Add(CheckLandmarks(result, 24, true, context));
                CheckRepeat(result, Generate(seed, 128, 24, profile), context);
            }
            UnityEngine.Debug.Log("Starting landmarks (cave/lake/pump side and gap, length, cave depth, water depth, second opening): " + string.Join(" | ", observed));
            Assert.AreEqual(4, observed.Select(value => (value.caveSide, value.lakeSide)).Distinct().Count(),
                "The cave and first lake must independently cover both same-side and opposite-side combinations.");
            Assert.AreEqual(6, observed.Select(value => (value.caveSide, value.lakeSide,
                order: value.caveSide == value.lakeSide ? Math.Sign(value.caveGap - value.lakeGap) : 0)).Distinct().Count(),
                "Both sides must support a lake before the cave, a cave before the lake, and opposite-side placement.");
            Assert.AreEqual(4, observed.Select(value => (value.caveSide, value.pumpSide)).Distinct().Count(),
                "The pump must be able to appear on either side independently of the cave.");
            foreach (int side in new[] { -1, 1 })
            {
                Assert.Greater(observed.Where(value => value.caveSide == side).Select(value => value.caveGap).Distinct().Count(), 1,
                    "The cave entrance needs more than one distance on side " + side);
                Assert.Greater(observed.Where(value => value.lakeSide == side).Select(value => value.lakeGap).Distinct().Count(), 1,
                    "The first lake needs more than one distance on side " + side);
                Assert.Greater(observed.Where(value => value.pumpSide == side).Select(value => value.pumpGap).Distinct().Count(), 1,
                    "The reserved pump source needs more than one distance on side " + side);
            }
            Assert.AreEqual(2, observed.Select(value => value.secondOpening).Distinct().Count(),
                "The surface cave can end in rock or open back to the surface.");
            var lakeFirst = observed.Where(value => value.caveSide == value.lakeSide && value.lakeGap < value.caveGap).ToArray();
            Assert.IsTrue(lakeFirst.Any(value => value.lakeDepth == .5), "Lake-first layouts must include shallow water.");
            Assert.IsTrue(lakeFirst.Any(value => value.lakeDepth > .5), "Lake-first layouts must also include deep water.");
            var caveFirst = observed.Where(value => value.caveSide == value.lakeSide && value.caveGap < value.lakeGap).ToArray();
            Assert.Greater(caveFirst.Select(value => value.caveLength).Distinct().Count(), 1, "Cave-first roofed passages must vary in length.");
            Assert.Greater(caveFirst.Select(value => value.caveDepth).Distinct().Count(), 1, "Cave-first floors must vary in depth.");
        }

        [Test]
        public void FirstDaylight_ReachesOpenCaveBeforeTimeAdvancesAndCannotBeReset()
        {
            var open = new CellData(TerrainKind.Ground, CellArea.Exterior);
            var cave = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            var simulation = new WorldGridSimulation(2, 1, new[] { open, cave },
                Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), Array.Empty<GasDefinition>());
            var environment = simulation.Environment;
            Assert.Throws<ArgumentNullException>(() => environment.InitializeLighting(null));
            environment.InitializeLighting(new EnvironmentStepInputs(20, 80));
            var entrance = new CellCoord(1, 0);
            Assert.IsTrue(environment.Query.TryGetValue(EnvironmentChannels.Light, entrance, out var level));
            Assert.Greater(level, 0);
            Assert.Throws<InvalidOperationException>(() => environment.InitializeLighting(new EnvironmentStepInputs(20, 0)));
            Assert.IsTrue(environment.Query.TryGetValue(EnvironmentChannels.Light, entrance, out var after));
            Assert.AreEqual(level, after);
        }

        [Test]
        public void ExposedFloorPreference_MovesOrdinaryPatchesToCaveEdges()
        {
            // Compare the same caves and patch frequencies without any reserved deposit or lakes.
            int CountExposed(bool prefer)
            {
                var rule = new ResourceSiteGenerationRule("vein", "mineral", GenerationFrequency.Frequent,
                    preferExposedCaveFloor: prefer);
                var settings = new LocalGenerationSettings(3, 0, 0, 1, 3, 0, 0);
                var profile = new LocalTerrainProfile(24, 3, 6, 2, 1000, new[] { rule }, 0,
                    caves: new LocalCaveProfile(1, 18, 3, 3), distribution: settings);
                int count = 0;
                foreach (int seed in new[] { 61429, 73911, -16, 1217 })
                {
                    var result = Generate(seed, 128, 24, profile);
                    var cells = result.CopyCells();
                    count += result.Sites.Count(site => HasCavityClearance(result, cells, site.Cell.X, site.Cell.Y + 1));
                }
                return count;
            }
            int ordinary = CountExposed(false), preferred = CountExposed(true);
            UnityEngine.Debug.Log($"Exposed cave deposits across four paired maps: {ordinary} -> {preferred}");
            Assert.Greater(preferred, ordinary);
        }

        [Test]
        public void OptionalDistributionsOff_KeepWaterAndCaveButRespectDisabledOre()
        {
            foreach (int seed in new[] { 61429, 73911 })
            {
                var result = Generate(seed, 128, 24, Profile(128, 24, 3, GenerationFrequency.None));
                CheckLandmarks(result, 24, false, "optional distributions off, seed=" + seed);
                Assert.IsFalse(result.Sites.Any(site => site.RuleKey == "ore"));
            }
        }

        [Test]
        public void LandmarkGuaranteeDisabled_PreservesOrdinaryAllOffGeneration()
        {
            var profile = Profile(128, 24, 3, GenerationFrequency.None, false);
            var result = Generate(61429, 128, 24, profile);
            Assert.IsEmpty(result.Lakes);
            Assert.IsEmpty(result.Sites);
            Assert.IsFalse(result.CopyCells().Any(cell => cell.IsNaturalCavity));
        }

        [Test]
        public void InsufficientStartingSpace_RejectsInsteadOfDroppingRequiredLandmarks()
        {
            var profile = Profile(16, 24, 3, GenerationFrequency.Rare);
            Assert.Throws<ArgumentException>(() => Generate(61429, 16, 24, profile));
        }

        private static LocalTerrainProfile Profile(int width, int depth, int relief,
            GenerationFrequency oreFrequency, bool guarantee = true)
        {
            // Optional lakes, caves and harvest distributions are off.
            var settings = new LocalGenerationSettings(relief, 0, 0, 1, 0, 0, 0,
                new LocalMapSize(width, depth), new[]
                {
                    new ResourceSiteFrequency("spring", GenerationFrequency.None),
                    new ResourceSiteFrequency("ore", oreFrequency)
                });
            var rules = new[]
            {
                new ResourceSiteGenerationRule("spring", "demo-water-source", GenerationFrequency.None,
                    minimumY: 2, surfaceClearance: 3, edgeMargin: 2, preferExposedCaveFloor: true,
                    patchWidth: 16, patchHeight: 12, minimumSpacing: 4,
                    startingPlacement: guarantee ? StartingResourcePlacement.NearSettlement : StartingResourcePlacement.None),
                new ResourceSiteGenerationRule("ore", "demo-ore-source", oreFrequency,
                    minimumY: 1, surfaceClearance: 1, excludeStartColumns: true,
                    patchWidth: 12, patchHeight: 10, minimumSpacing: 3,
                    startingPlacement: guarantee ? StartingResourcePlacement.CaveEntrance : StartingResourcePlacement.None)
            };
            return new LocalTerrainProfile(depth, relief, 6, 2, 1000, rules,
                lakeCount: 0, surfaceLakeCount: 0, distribution: settings,
                guaranteeStartingLandmarks: guarantee);
        }

        private static LocalTerrainResult Generate(int seed, int width, int depth, LocalTerrainProfile profile)
            => LocalTerrainGenerator.Generate(seed, "home/demo-start", width, depth + 12, profile, Start);

        private static (int caveSide, int caveGap, int lakeSide, int lakeGap, int pumpSide, int pumpGap,
            int caveLength, int caveDepth, double lakeDepth, bool secondOpening)
            CheckLandmarks(LocalTerrainResult result, int surface, bool expectOre, string context)
        {
            var cells = result.CopyCells();
            int left = Start.X + result.StartOffset.X, right = left + Start.Width;
            int Side(int x) => x < left ? -1 : 1;
            int Gap(int x) => x < left ? left - x : x - right + 1;
            Assert.AreEqual((result.Width - Start.Width) / 2, left, context);
            Assert.AreEqual(surface, Start.Y + result.StartOffset.Y, context);
            for (int x = left - 2; x < right + 2; x++)
            {
                Assert.AreEqual(CellArea.Blocked, At(result, cells, x, surface - 1).Area, context);
                for (int y = surface; y < surface + 3; y++)
                    Assert.AreEqual(CellArea.Exterior, At(result, cells, x, y).Area, context);
            }
            // With optional distributions off these volumes belong to the guaranteed first lake.
            var water = result.Lakes.Where(value => value.Units > 0 &&
                At(result, cells, value.Cell.X, value.Cell.Y).Area == CellArea.Exterior).ToArray();
            Assert.IsNotEmpty(water, context);
            var firstWater = water.OrderBy(value => Gap(value.Cell.X)).ThenByDescending(value => value.Cell.Y).First().Cell;
            Assert.IsTrue(firstWater.X < left || firstWater.X >= right, context);
            Assert.LessOrEqual(Gap(firstWater.X), 20, context);
            var wet = new HashSet<CellCoord>(result.Lakes.Where(value => value.Units > 0).Select(value => value.Cell));
            var geometry = WorldGridSimulation.CreateGeometryQueries(result.Width, result.Height, cells,
                Array.Empty<BoundaryEdit>(), Array.Empty<TraversalLink>());
            var liquid = new LiquidSimulation(geometry.Grid, new LiquidDefinition("water", 1000, 1000));
            foreach (var volume in result.Lakes)
                Assert.IsTrue(liquid.TryDeposit(volume.Cell, "water", volume.Units), context);
            geometry.Navigation.BindMedium(liquid);

            var source = result.Sites.Single(site => site.RuleKey == "spring" &&
                site.InstanceKey.EndsWith("/0", StringComparison.Ordinal));
            Assert.AreEqual("demo-water-source", source.DefinitionKey, context);
            Assert.IsTrue(source.Cell.X + 2 < left || source.Cell.X >= right, context);
            Assert.LessOrEqual(Gap(source.Cell.X), 20, context);
            CheckInstallationShelf(result, cells, source.Cell, wet, context + " pump");
            for (int dx = 0; dx < 3; dx++)
                CheckDryWalkingBothWays(geometry.Navigation, new CellCoord(left, surface),
                    new CellCoord(source.Cell.X + dx, source.Cell.Y + 1), wet, context + " pump");

            // Locate the entrance from the external shelf, independently of settlement access.
            var ores = result.Sites.Where(site => site.RuleKey == "ore").ToArray();
            CellCoord? shelf = null;
            if (expectOre)
            {
                var ore = ores.Single(site => site.InstanceKey.EndsWith("/0", StringComparison.Ordinal));
                Assert.AreEqual("demo-ore-source", ore.DefinitionKey, context);
                shelf = ore.Cell;
            }
            else
            {
                Assert.IsEmpty(ores, context);
                foreach (int x in Enumerable.Range(Math.Max(1, left - 20), Math.Min(result.Width - 3, right + 20) - Math.Max(1, left - 20)).OrderBy(Gap))
                for (int y = 1; y + 3 < result.Height && !shelf.HasValue; y++)
                {
                    if (!(x + 2 < left || x >= right)) continue;
                    int entranceX = x < left ? x - 1 : x + 3;
                    if (Gap(entranceX) <= 20 && IsInstallationShelf(result, cells, new CellCoord(x, y), wet) &&
                        HasCavityClearance(result, cells, entranceX, y + 1) &&
                        At(result, cells, entranceX, y).Area == CellArea.Blocked)
                        shelf = new CellCoord(x, y);
                }
            }
            Assert.IsTrue(shelf.HasValue, "The natural cave needs an adjacent dry three-column external shelf. " + context);
            var anchor = shelf.Value;
            Assert.IsTrue(anchor.X + 2 < left || anchor.X >= right, context);
            Assert.LessOrEqual(Gap(anchor.X), 20, context);
            CheckInstallationShelf(result, cells, anchor, wet, context + " cave shelf");
            var entrance = new CellCoord(anchor.X < left ? anchor.X - 1 : anchor.X + 3, anchor.Y + 1);
            Assert.LessOrEqual(Gap(entrance.X), 20, context);
            Assert.AreEqual(CellArea.Blocked, At(result, cells, entrance.X, entrance.Y - 1).Area, context);
            Assert.IsTrue(HasCavityClearance(result, cells, entrance.X, entrance.Y), context);
            for (int dy = 0; dy < 3; dy++) Assert.IsFalse(wet.Contains(new CellCoord(entrance.X, entrance.Y + dy)), context);
            var face = new CellCoord(entrance.X < anchor.X ? anchor.X : anchor.X + 2, entrance.Y);
            foreach (var route in CheckDryWalkingBothWays(geometry.Navigation, face, entrance, wet, context + " local entrance"))
                Assert.AreEqual(1, route.Steps.Count, "The entrance must directly adjoin the shelf at the same height. " + context);

            int bankX = firstWater.X - Side(firstWater.X), bankY = result.Height - 1;
            while (bankY > 0 && At(result, cells, bankX, bankY - 1).Area != CellArea.Blocked) bankY--;
            var bank = new CellCoord(bankX, bankY);
            Assert.IsFalse(wet.Contains(bank), context);
            Assert.AreEqual(CellArea.Blocked, At(result, cells, bankX, bankY - 1).Area, context);
            Assert.IsTrue(geometry.Navigation.CanOccupy(bank, Walking), "Water collection needs a local dry standing bank. " + context);
            Assert.LessOrEqual(Math.Abs(bankY - firstWater.Y), 1, context + " local water reach");

            var caveCells = ReadCavity(result, cells, entrance);
            Assert.IsTrue(caveCells.Any(cell => HasRoof(result, cells, cell)), "The natural cave must contain roofed air. " + context);
            foreach (var column in water.GroupBy(value => value.Cell.X))
            {
                int bedY = column.Min(value => value.Cell.Y) - 1;
                Assert.AreEqual(CellArea.Blocked, At(result, cells, column.Key, bedY).Area,
                    "The lake needs retaining rock even where the cave passes beneath it. " + context);
            }
            double lakeDepth = CheckLakeDepthAndNonSwimmingMovement(water, liquid, geometry.Navigation, context);
            bool secondOpening = caveCells.Any(c => At(result, cells, c.X + Side(entrance.X), c.Y).Area == CellArea.Exterior);
            return (Side(entrance.X), Gap(entrance.X), Side(firstWater.X), Gap(firstWater.X), Side(source.Cell.X), Gap(source.Cell.X),
                caveCells.Select(cell => cell.X).Distinct().Count(), surface - caveCells.Min(cell => cell.Y), lakeDepth, secondOpening);
        }

        private static void CheckRepeat(LocalTerrainResult result, LocalTerrainResult repeated, string context)
        {
            CollectionAssert.AreEqual(result.CopyCells(), repeated.CopyCells(), context);
            CollectionAssert.AreEqual(result.Lakes.ToArray(), repeated.Lakes.ToArray(), context);
            CollectionAssert.AreEqual(result.Sites.ToArray(), repeated.Sites.ToArray(), context);
        }

        private static double CheckLakeDepthAndNonSwimmingMovement(GeneratedLakeCell[] water, LiquidSimulation liquid,
            NavigationService navigation, string context)
        {
            var columns = water.GroupBy(value => value.Cell.X).OrderBy(group => group.Key).ToArray();
            double maximum = 0;
            foreach (var column in columns)
            {
                double depth = column.Sum(value => value.Units) / 1000d;
                Assert.GreaterOrEqual(depth, .5, context);
                Assert.LessOrEqual(depth, 2, context);
                Assert.AreEqual(Math.Round(depth * 2), depth * 2, "Lake depths use half-cell increments. " + context);
                var bottom = column.OrderBy(value => value.Cell.Y).First().Cell;
                Assert.AreEqual(depth == .5, navigation.CanOccupy(bottom, Walking),
                    "Actual liquid must allow shallow standing and reject deep standing without swimming. " + context);
                maximum = Math.Max(maximum, depth);
            }
            Assert.IsFalse(Walking.CanSwim, context);
            var from = columns.First().OrderBy(value => value.Cell.Y).First().Cell;
            var to = columns.Last().OrderBy(value => value.Cell.Y).First().Cell;
            foreach (var route in new[] { navigation.FindPath(from, to, Walking), navigation.FindPath(to, from, Walking) })
            {
                if (maximum == .5)
                {
                    CheckWalking(route, context + " shallow lake");
                    Assert.IsTrue(route.Steps.Any(step => liquid.DepthAt(step.To) > 0), context);
                }
                else Assert.AreNotEqual(PathStatus.Success, route.Status, "Deep lake water must block a non-swimmer. " + context);
            }
            return maximum;
        }

        private static HashSet<CellCoord> ReadCavity(LocalTerrainResult result, CellData[] cells, CellCoord entrance)
        {
            var found = new HashSet<CellCoord> { entrance };
            var pending = new Queue<CellCoord>(); pending.Enqueue(entrance);
            while (pending.Count > 0)
            {
                var cell = pending.Dequeue();
                foreach (var next in new[] { new CellCoord(cell.X - 1, cell.Y), new CellCoord(cell.X + 1, cell.Y),
                    new CellCoord(cell.X, cell.Y - 1), new CellCoord(cell.X, cell.Y + 1) })
                    if (next.X >= 0 && next.X < result.Width && next.Y >= 0 && next.Y < result.Height &&
                        At(result, cells, next.X, next.Y).IsNaturalCavity && found.Add(next)) pending.Enqueue(next);
            }
            return found;
        }

        private static bool HasRoof(LocalTerrainResult result, CellData[] cells, CellCoord cell)
        {
            int y = cell.Y;
            while (y < result.Height && At(result, cells, cell.X, y).IsNaturalCavity) y++;
            return y < result.Height && At(result, cells, cell.X, y).Area == CellArea.Blocked;
        }

        private static bool IsInstallationShelf(LocalTerrainResult result, CellData[] cells, CellCoord source, HashSet<CellCoord> wet)
        {
            for (int dx = 0; dx < 3; dx++)
            {
                if (At(result, cells, source.X + dx, source.Y).Area != CellArea.Blocked) return false;
                for (int y = source.Y + 1; y < result.Height; y++)
                    if (At(result, cells, source.X + dx, y).Area != CellArea.Exterior || wet.Contains(new CellCoord(source.X + dx, y))) return false;
            }
            return true;
        }

        private static void CheckInstallationShelf(LocalTerrainResult result, CellData[] cells, CellCoord source,
            HashSet<CellCoord> wet, string context)
        {
            for (int dx = 0; dx < 3; dx++)
            {
                Assert.AreEqual(CellArea.Blocked, At(result, cells, source.X + dx, source.Y).Area, context);
                Assert.IsFalse(wet.Contains(new CellCoord(source.X + dx, source.Y)), context);
                for (int y = source.Y + 1; y < result.Height; y++)
                {
                    Assert.AreEqual(CellArea.Exterior, At(result, cells, source.X + dx, y).Area, context);
                    Assert.IsFalse(wet.Contains(new CellCoord(source.X + dx, y)), "Installation space must remain dry. " + context);
                }
            }
        }

        private static PathResult[] CheckDryWalkingBothWays(NavigationService navigation, CellCoord from, CellCoord to,
            HashSet<CellCoord> wet, string context)
        {
            var routes = new[] { navigation.FindPath(from, to, Walking), navigation.FindPath(to, from, Walking) };
            foreach (var route in routes)
            {
                CheckWalking(route, context);
                Assert.IsFalse(wet.Contains(route.Start), context);
                foreach (var step in route.Steps)
                    Assert.IsFalse(wet.Contains(step.To), "The local approach must remain dry. " + context);
            }
            return routes;
        }

        private static bool HasCavityClearance(LocalTerrainResult result, CellData[] cells, int x, int y)
            => y + 2 < result.Height && At(result, cells, x, y).IsNaturalCavity &&
                At(result, cells, x, y + 1).IsNaturalCavity && At(result, cells, x, y + 2).IsNaturalCavity;

        private static CellData At(LocalTerrainResult result, CellData[] cells, int x, int y)
            => cells[y * result.Width + x];

        private static void CheckWalking(PathResult path, string context)
        {
            Assert.AreEqual(PathStatus.Success, path.Status, context);
            foreach (var step in path.Steps)
            {
                Assert.AreEqual(TraversalKind.Walk, step.Kind, context);
                Assert.LessOrEqual(Math.Abs(step.To.X - step.From.X), 1, context);
                Assert.LessOrEqual(Math.Abs(step.To.Y - step.From.Y), 1, context);
            }
        }
    }
}
