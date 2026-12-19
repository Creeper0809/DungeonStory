using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        // Location permissions use an isolated iron-unlocked copy; no terrain,
        // liquid, lighting, materials or research on the supplied world are changed.
        private static (string layout, CellCoord firstWater, float depth, HashSet<CellCoord> lake) VerifyStartingResources(GridWorld world)
        {
            Assert.That(world, Is.Not.Null);
            Assert.That(world.Liquids, Is.Not.Null);
            var sourceWorld = world;
            var core = world.Facilities.Snapshots.Single(f => f.Definition.CoreCapacity > 0);
            int left = (world.Grid.Width - 8) / 2, right = left + 8, startY = core.Cell.Y;
            Assert.That(core.Cell.X, Is.InRange(left, right - 1));
            var walking = new TraversalPolicy(canSwim: false, standingHeightCells: 2);
            var start = new CellCoord(left, startY);
            for (int x = left; x < right; x++)
            {
                var cell = new CellCoord(x, startY);
                Assert.That(world.Navigation.CanOccupy(cell, walking), Is.True, "The central starting strip lacks dry supported standing space at " + cell);
                Assert.That(world.Navigation.FindPath(start, cell, walking).Status, Is.EqualTo(PathStatus.Success));
            }

            var natural = world.CaptureCheckpoint(false).naturalEnvironment;
            Assert.That(natural, Is.Not.Null);
            Assert.That(natural.naturalDrinkingWater, Is.Not.Null.And.Not.Empty);
            Assert.That(natural.naturalDrinkingFluid, Is.Not.Null.And.Not.Empty);
            Assert.That(world.Facilities.ItemIds.Contains(natural.naturalDrinkingWater), Is.True);
            Assert.That(world.Crops.Definitions.Where(s => !s.UsesPipeWater).SelectMany(s => s.Slots).SelectMany(s => s.Crops)
                .Any(c => c.WaterItem == natural.naturalDrinkingWater && c.WaterUnits > 0), Is.True,
                "The bound raw-water collection item has no actual carried-water cultivation consumer.");
            Assert.That(world.Crops.Definitions.Where(s => s.UsesPipeWater).SelectMany(s => s.Slots).SelectMany(s => s.Crops)
                .Any(c => c.PipeWater == natural.naturalDrinkingFluid && c.WaterUnits > 0), Is.True,
                "The bound fluid has no actual pipe-water cultivation consumer.");

            var surface = new HashSet<CellCoord>(world.Liquids.OccupiedCells.Where(cell => (cell.X < left || cell.X >= right) &&
                world.Liquids.FluidAt(cell) == natural.naturalDrinkingFluid && world.Liquids.UnitsAt(cell) > 0 &&
                world.Grid.TryGetCell(cell, out var data) && data.Area == CellArea.Exterior));
            Assert.That(surface.Count, Is.GreaterThan(0), "No actual surface water exists outside the starting strip.");
            var firstWater = surface.OrderBy(cell => StartingResourceDistance(cell.X, left, right))
                .ThenByDescending(cell => cell.Y).ThenBy(cell => cell.X).First();
            Assert.That(StartingResourceDistance(firstWater.X, left, right), Is.InRange(1, 20));
            bool lakeLeft = firstWater.X < left;
            var lake = new HashSet<CellCoord> { firstWater };
            var pending = new Queue<CellCoord>(); pending.Enqueue(firstWater);
            while (pending.Count > 0)
            {
                var cell = pending.Dequeue();
                foreach (var offset in WorkArea.Sides)
                {
                    var next = new CellCoord(cell.X + offset.X, cell.Y + offset.Y);
                    if (surface.Contains(next) && lake.Add(next)) pending.Enqueue(next);
                }
            }
            float depth = (float)lake.GroupBy(cell => cell.X).Max(column =>
                column.Sum(cell => (double)world.Liquids.UnitsAt(cell)) / world.Liquids.CapacityPerCell);
            Assert.That(depth >= 1 || Mathf.Approximately(depth, .5f), Is.True,
                "The initial lake must contain an actual half-cell shallows or at least one full cell of water; depth=" + depth);
            var banks = new HashSet<CellCoord>();
            foreach (var water in lake)
            {
                var area = ((WorkArea)water).WithUpperSideApproaches(requireIntermediateSupport: false);
                for (int i = 0; i < area.GetStandCount(walking); i++)
                {
                    var bank = area.Stand(i, walking);
                    if (StartingDryStandingCell(world, bank) && world.Navigation.CanOccupy(bank, walking) &&
                        area.CanInteract(world.Navigation, walking, bank)) banks.Add(bank);
                }
            }
            Assert.That(banks.Count, Is.GreaterThan(0), "The first actual lake needs an adjacent dry, non-swimming collection bank.");

            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var trial, out var failure), Is.True, failure);
            Assert.That(trial.Research.TryGrantUnlock("qa:resource-placement", "research:core-iron", out var grantError), Is.True, grantError);
            world = trial;
            var pump = world.Facilities.Definitions.Single(d => d.Id == "groundwater-pump");
            Assert.That(pump.Shape.MaxX + 1, Is.EqualTo(3)); Assert.That(pump.Shape.MaxY + 1, Is.EqualTo(2));
            Assert.That(pump.LiquidTransfer, Is.Not.Null);
            Assert.That(pump.LiquidTransfer.Source, Is.EqualTo(FacilityLiquidSource.ResourceSite));
            Assert.That(pump.LiquidTransfer.FluidKind, Is.EqualTo(natural.naturalDrinkingFluid));
            Assert.That(pump.FluidCapacity, Is.GreaterThan(0));
            var spring = FirstStartingSite(world, pump.LiquidTransfer.SiteDefinition);
            Assert.That(spring.PumpOnlyLiquid, Is.True);
            Assert.That(StartingResourceDistance(spring.Cell.X, left, right), Is.InRange(1, 20));
            var pumpOrigin = StartingSiteOrigin(spring, pump.LiquidTransfer.SourceOffset);
            var pumpStand = StartingUsableSite(world, pump, pumpOrigin, new CellCoord(pumpOrigin.X + 1, pumpOrigin.Y), walking);
            Assert.That(world.NaturalResourceDefinitions.Any(d => d.Id == spring.DefinitionId && d.PumpOnlyLiquid &&
                d.ResourceKind == natural.naturalDrinkingFluid && d.UnitsPerSecond > 0), Is.True);

            var extractor = world.Facilities.Definitions.Single(d => d.Id == "demo-site-extractor");
            Assert.That(extractor.Shape.MaxX + 1, Is.EqualTo(3)); Assert.That(extractor.Shape.MaxY + 1, Is.EqualTo(3));
            Assert.That(extractor.Extraction, Is.Not.Null);
            var ore = FirstStartingSite(world, extractor.Extraction.SiteDefinition);
            VerifyStartingExcavationNodes(sourceWorld, ore);
            Assert.That(StartingResourceDistance(ore.Cell.X, left, right), Is.InRange(1, 20));
            bool caveLeft = ore.Cell.X < left;
            var origin = StartingSiteOrigin(ore, extractor.Extraction.SourceOffset);
            var inside = new CellCoord(caveLeft ? origin.X - 1 : origin.X + 3, origin.Y);
            Assert.That(StartingResourceDistance(inside.X, left, right), Is.InRange(1, 20), "The actual cave entrance must lie within twenty horizontal cells.");
            Assert.That(world.Grid.TryGetCell(inside, out var cave) && cave.IsNaturalCavity, Is.True);
            for (int x = 0; x < 3; x++)
                Assert.That(world.Grid.TryGetCell(new CellCoord(origin.X + x, origin.Y), out var shelf) &&
                    shelf.Area == CellArea.Exterior && StartingDryStandingCell(world, new CellCoord(origin.X + x, origin.Y)), Is.True,
                    "The three-column extractor shelf must be dry and directly adjoin the natural cave entrance.");
            var shelfAnchor = new CellCoord(origin.X + 1, origin.Y);
            var extractorStand = StartingUsableSite(world, extractor, origin, shelfAnchor, walking);
            Assert.That(world.Navigation.FindPath(shelfAnchor, inside, walking).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.FindPath(inside, shelfAnchor, walking).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.NaturalResourceDefinitions.Any(d => d.Id == ore.DefinitionId &&
                d.ResourceKind == extractor.Extraction.ResourceKind && d.UnitsPerSecond > 0), Is.True);
            bool lakeFirst = StartingResourceDistance(firstWater.X, left, right) < StartingResourceDistance(inside.X, left, right);
            string layout = caveLeft != lakeLeft
                ? $"cave-{(caveLeft ? "left" : "right")}-lake-{(lakeLeft ? "left" : "right")}"
                : $"{(caveLeft ? "left" : "right")}-{(lakeFirst ? "lake-first" : "cave-first")}";
            if (caveLeft == lakeLeft && lakeFirst) VerifyStartingLakePassage(world, lake, banks, lakeLeft, depth, walking);
            Debug.Log($"Starting resources PASS: layout={layout},firstWater={firstWater},depth={depth:R},dryBanks={banks.Count}; " +
                $"pump={pumpOrigin},pumpStand={pumpStand}; ore={ore.Cell},entry={inside},extractorStand={extractorStand}. " +
                "Actual liquid and local terrain/placement checks only; no fixed cave length, exit, lighting, added bridge or material grant.");
            return (layout, firstWater, depth, lake);
        }

        private static void VerifyStartingExcavationNodes(GridWorld world, ResourceSiteView ore)
        {
            var nodes = world.Construction.Ground.NodeSnapshots.ToArray();
            var byCell = nodes.GroupBy(node => node.Cell).ToDictionary(group => group.Key, group => group.ToArray());
            int rockCells = 0;
            for (int y = 0; y < world.Grid.Height; y++)
            for (int x = 0; x < world.Grid.Width; x++)
            {
                var cell = new CellCoord(x, y);
                if (!world.Grid.TryGetCell(cell, out var terrain) || !terrain.IsNaturalTerrain || terrain.Area != CellArea.Blocked) continue;
                rockCells++;
                Assert.That(byCell.TryGetValue(cell, out var present) && present.Length == 1 && present[0].ExcavatesTerrain, Is.True,
                    "Every blocked natural rock cell needs exactly one excavation node: " + cell);
            }
            Assert.That(rockCells, Is.GreaterThan(0));
            foreach (var node in nodes)
            {
                Assert.That(world.Grid.TryGetCell(node.Cell, out var terrain), Is.True, "Harvest node outside the generated grid: " + node.Cell);
                if (node.ExcavatesTerrain)
                    Assert.That(terrain.IsNaturalTerrain && terrain.Area == CellArea.Blocked, Is.True,
                        "An excavation node must occupy actual blocked natural rock: " + node.Cell);
                if (terrain.Area != CellArea.Blocked)
                    Assert.That(node.Item == ore.ResourceKind || world.Facilities.MatchesItem(node.Item, "#mineral"), Is.False,
                        "Open terrain must not contain loose mineral outcrops: " + node.Cell + "/" + node.DefinitionId);
            }

            Assert.That(world.Grid.TryGetCell(ore.Cell, out var source) && source.IsNaturalTerrain && source.Area == CellArea.Blocked,
                Is.True, "The permanent entrance deposit must remain embedded in natural rock.");
            Assert.That(byCell.TryGetValue(ore.Cell, out var atSource) && atSource.Length == 1, Is.True,
                "The permanent entrance deposit needs one real mining node at its own cell.");
            var anchor = atSource[0];
            Assert.That(anchor.ExcavatesTerrain, Is.True);
            Assert.That(anchor.Item, Is.EqualTo(ore.ResourceKind), "The mining node must yield the permanent site's actual resource kind.");
            Assert.That(WorkArea.Sides.ToArray().Any(offset =>
            {
                var cell = new CellCoord(ore.Cell.X + offset.X, ore.Cell.Y + offset.Y);
                return world.Grid.TryGetCell(cell, out var terrain) && terrain.IsNaturalTerrain && terrain.Area == CellArea.Blocked &&
                    byCell.TryGetValue(cell, out var adjacent) && adjacent.Length == 1 && adjacent[0].ExcavatesTerrain &&
                    adjacent[0].DefinitionId == anchor.DefinitionId && adjacent[0].Item == anchor.Item;
            }), Is.True, "The entrance deposit needs at least one attached rock cell with the same mining source and yield.");
        }

        private static void VerifyStartingLakePassage(GridWorld world, HashSet<CellCoord> lake, HashSet<CellCoord> banks,
            bool lakeLeft, float depth, TraversalPolicy walking)
        {
            int min = lake.Min(cell => cell.X), max = lake.Max(cell => cell.X);
            var near = new HashSet<CellCoord>(banks.Where(cell => lakeLeft ? cell.X > max : cell.X < min));
            var far = new HashSet<CellCoord>(banks.Where(cell => lakeLeft ? cell.X < min : cell.X > max));
            Assert.That(near.Count, Is.GreaterThan(0), "The lake-first basin needs a dry starting-side bank.");
            Assert.That(far.Count, Is.GreaterThan(0), "The lake-first basin needs a dry bank on its cave side.");
            var a = near.OrderByDescending(cell => cell.Y).ThenBy(cell => cell.X).First();
            var b = far.OrderByDescending(cell => cell.Y).ThenBy(cell => cell.X).First();
            bool Allowed(CellCoord cell) => lake.Contains(cell) || banks.Contains(cell);
            var forward = world.Navigation.FindNearestAvoiding(a, walking, far.Contains, Allowed, out _);
            var backward = world.Navigation.FindNearestAvoiding(b, walking, near.Contains, Allowed, out _);
            if (depth >= 1)
            {
                Assert.That(forward.Status, Is.Not.EqualTo(PathStatus.Success), "Actual deep water must block a non-swimming crossing.");
                Assert.That(backward.Status, Is.Not.EqualTo(PathStatus.Success));
                var swimming = new TraversalPolicy(canSwim: true, standingHeightCells: 2);
                Assert.That(world.Navigation.FindNearestAvoiding(a, swimming, far.Contains, Allowed, out _).Status, Is.EqualTo(PathStatus.Success),
                    "The deep-water control must remain a real water crossing rather than a disconnected terrain failure.");
                Assert.That(world.Navigation.FindNearestAvoiding(b, swimming, near.Contains, Allowed, out _).Status, Is.EqualTo(PathStatus.Success));
            }
            else
            {
                Assert.That(depth, Is.EqualTo(.5f).Within(.0001f));
                Assert.That(forward.Status, Is.EqualTo(PathStatus.Success), "Actual half-cell water must permit non-swimming passage.");
                Assert.That(backward.Status, Is.EqualTo(PathStatus.Success));
                foreach (var route in new[] { forward, backward })
                {
                    Assert.That(route.Steps.All(step => step.Kind != TraversalKind.Swim), Is.True);
                    var crossed = new[] { route.Start }.Concat(route.Steps.Select(step => step.To)).Where(lake.Contains).Select(cell => cell.X).ToHashSet();
                    Assert.That(lake.Select(cell => cell.X).All(crossed.Contains), Is.True, "The shallow route must cross the actual first-lake water, not a dry bypass.");
                }
            }
            Debug.Log($"Lake-first local crossing PASS: depth={depth:R},near={a},far={b},nonSwimming={forward.Status},reverse={backward.Status}.");
        }

        private static bool StartingDryStandingCell(GridWorld world, CellCoord cell) =>
            world.Liquids.UnitsAt(cell) == 0 && world.Liquids.UnitsAt(new CellCoord(cell.X, cell.Y + 1)) == 0;
        private static int StartingResourceDistance(int x, int left, int right) => x < left ? left - x : x >= right ? x - right + 1 : 0;
        private static CellCoord StartingSiteOrigin(ResourceSiteView site, CellCoord offset) => new CellCoord(site.Cell.X - offset.X, site.Cell.Y - offset.Y);
        private static ResourceSiteView FirstStartingSite(GridWorld world, string definition)
        {
            var sites = world.NaturalResourceSites.Where(s => s.DefinitionId == definition && s.Id.EndsWith("/0", StringComparison.Ordinal)).ToArray();
            Assert.That(sites.Length, Is.EqualTo(1), "Missing or ambiguous first resource for " + definition);
            return sites[0];
        }
        private static CellCoord StartingUsableSite(GridWorld world, FacilityDefinition facility, CellCoord origin, CellCoord localAnchor, TraversalPolicy walking)
        {
            Assert.That(world.Construction.CanStart("qa:starting-resources:" + facility.Id, facility.Id, origin, 0, out var reason), Is.True,
                facility.Id + " at " + origin + ": " + reason);
            Assert.That(world.Navigation.CanOccupy(localAnchor, walking), Is.True, "The facility shelf lacks a real local standing position.");
            var area = new WorkArea(origin, facility.ShapeAt(0)).WithBodyHeightSideApproaches();
            Assert.That(world.Navigation.TryFindNearestPosition(localAnchor, walking,
                cell => area.CanInteract(world.Navigation, walking, cell), out var stand), Is.True, "The facility has no local walking work approach.");
            return stand;
        }
    }
}
