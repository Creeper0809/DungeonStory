#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal static class GridCrowdConstructionTrial
    {
        internal const int FirstFloor = 14, FloorCount = 10, FloorPitch = 4;
        internal static int FloorAt(int index) => FirstFloor + index * FloorPitch;
        private const int SitesPerFloor = 16, WorkersPerFloor = 10;
        private const int DistrictPitch = 12, ExtendedDistrictCount = 3;
        private const int SpareWood = 24, SpareStone = 8;
        private const string SitePrefix = "crowd-site-", WorkerPrefix = "crowd-resident-";
        private static readonly string[] Designs = { "table", "lamp", "six-seat-table", "twelve-seat-table" };
        public static int OrderCount(bool extended) => FloorCount * SitesPerFloor * (extended ? ExtendedDistrictCount : 1);
        public const int WorkerCount = FloorCount * WorkersPerFloor;

        [Serializable] public sealed class WorkerRow
        {
            public string id, stage, siteId;
            public bool paused;
            public int x, y, bagWood, bagStone;
            public long pickedUnits, deliveredUnits, walkedSteps;
            public double labourSeconds;
        }

        [Serializable] public sealed class Snapshot
        {
            public int workers, pendingSites, completedSites, initialWood, initialStone;
            public int storedWood, storedStone, carriedWood, carriedStone, stagedWood, stagedStone;
            public int consumedWood, consumedStone, completedWood, completedStone;
            public int maintenancePendingSites, maintenanceConsumedWood, maintenanceConsumedStone;
            public double maintenanceWorkUnits;
            public int workshopWood, workshopStone;
            public long workshopNetWoodUsed, workshopNetStoneUsed, workshopBatches;
            public int treasuryWoodSeeded, invaderWood, groundWood, escapedWood;
            public int uniquePicked, uniqueDelivered, uniqueLabour, uniqueMoved, uniqueAllThree, uniqueAllFour;
            public int idleWorkers, toSupplyWorkers, toSiteWorkers, buildingWorkers, recoveryWorkers, returningWorkers;
            public int pausedWorkers, assignedSites, staffedBuildSites;
            public long pickedUnits, deliveredUnits, walkedSteps;
            public double labourSeconds, acceptedWorkUnits;
            public bool materialsConserved, countsMatch;
            public WorkerRow[] workerRows;
            public WorkforceMovementSample movement;
        }

        public static void AppendFloors(List<BoundaryEdit> layout, bool extended = false)
        {
            int rows = FloorCount + (extended ? (ExtendedDistrictCount - 1) * DistrictPitch : 0);
            for (int row = 0; row < rows; row++)
            {
                int y = FloorAt(row);
                for (int x = 1; x <= 22; x++)
                    layout.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
        }

        public static void Setup(GridWorld world, bool extended = false, bool industrial = false, bool sorting = false, GridDefenseTrial defense = null, bool medicalWard = false)
        {
            if (industrial || sorting) extended = false;
            int districts = extended ? ExtendedDistrictCount : 1;
            int lastRow = (districts - 1) * DistrictPitch + FloorCount - 1;
            // Standard buildings on floors 24 and 36 occupy x=21. The extended east stair uses x=20.
            int[] stairColumns = { 3, 12, extended ? 20 : 21 };
            for (int row = 1; row <= lastRow; row++)
            foreach (int x in stairColumns)
            {
                var from = new CellCoord(x, FloorAt(row - 1));
                var to = new CellCoord(x, FloorAt(row));
                var stairs = new TraversalLink($"crowd-stairs-{x}-{row}", from, to, TraversalKind.Stairs, 100);
                Require(world.TryAddTraversalLink(stairs, out var failure), "Workshop stair rejected: " + failure);
            }

            defense?.PlaceOrders(world);
            if (sorting) GridSortingTrial.PlaceOrders(world);
            else if (industrial) GridCommissionedLines.PlaceOrders(world);
            else PlaceFurnitureOrders(world, districts, extended, defense?.Objectives != null);
            int wood = SpareWood + (defense?.WorkshopInputBudget(world, "wood") ?? 0);
            int stone = SpareStone + (defense?.WorkshopInputBudget(world, "stone") ?? 0);
            foreach (var site in world.Construction.SiteSnapshots)
            {
                if (!site.Id.StartsWith(SitePrefix, StringComparison.Ordinal)) continue;
                var build = site.Definition.Construction;
                foreach (var material in build.Items)
                {
                    int units = build.Quantity(material);
                    if (material == "wood") wood += units;
                    else if (material == "stone") stone += units;
                    else throw new InvalidOperationException($"No construction stockpile for {material} on order {site.Id}.");
                }
            }
            int depotBase = (districts / 2) * DistrictPitch;
            AddStock(world, "crowd-lumber", "wood", new CellCoord(12, FloorAt(depotBase + 3)), wood);
            AddStock(world, "crowd-stone", "stone", new CellCoord(12, FloorAt(depotBase + 6)), stone);

            // Distinct spawn cells; all residents can reach every order and both stores.
            for (int row = 0; row < FloorCount; row++)
            for (int i = 0; i < WorkersPerFloor; i++)
            {
                int x = i < 5 ? 2 + i * 2 : 13 + (i - 5) * 2;
                int resident = row * WorkersPerFloor + i;
                string id = WorkerPrefix + resident;
                int y = FloorAt((resident % districts) * DistrictPitch + row);
                if (medicalWard && row == 0 && (i == 1 || i == 3))
                {
                    x--;
                    y = FloorAt(((resident - 1) % districts) * DistrictPitch);
                }
                Require(world.Construction.Workforce.TryAdd(id, new CellCoord(x, y), 4), "Resident placement rejected: " + id);
                Require(world.Construction.Workforce.SetPaused(id, true), "Resident warmup pause rejected: " + id);
            }
            WorkforceMovementSample.Track(world.Construction.Workforce);
        }

        private static void PlaceFurnitureOrders(GridWorld world, int districts, bool extended, bool includesTreasury)
        {
            Require(world.Facilities.TryDefineTable("six-seat-table", 6, 24, new BuildSpecification(6, new[] { new ConstructionMaterial("wood", 12) })), "Six-seat definition rejected.");
            Require(world.Facilities.TryDefineTable("twelve-seat-table", 12, 48, new BuildSpecification(12, new[] { new ConstructionMaterial("wood", 24) })), "Twelve-seat definition rejected.");
            for (int column = 0; column < SitesPerFloor; column++)
            for (int district = 0; district < districts; district++)
            for (int row = 0; row < FloorCount; row++)
            {
                int x = column < 8 ? 4 + column : 13 + column - 8;
                if (extended && x == 20) x = 2;
                int floorOffset = district * DistrictPitch + row;
                string id = SitePrefix + floorOffset + "-" + column;
                string design = Designs[(row + column) % Designs.Length];
                var cell = new CellCoord(x, FloorAt(floorOffset));
                if (includesTreasury && cell == GridRaidObjectiveTrial.TreasuryCell)
                    cell = GridRaidObjectiveTrial.GuardRoomFurnishing;
                Require(world.Construction.TryStart(id, design, cell, 0, out var error),
                    $"Workshop order {id} ({design}): {error}");
            }
        }

        public static void ReleaseWorkers(GridWorld world)
        {
            var workforce = world.Construction.Workforce;
            for (int i = 0; i < workforce.WorkerSnapshots.Count; i++)
                Require(workforce.SetPaused(workforce.WorkerSnapshots[i].Id, false), "Resident release rejected.");
        }

        private static void AddStock(GridWorld world, string id, string item, CellCoord cell, int units)
        {
            var construction = world.Construction;
            Require(construction.TryAddSupply(id, cell, units, out var error), $"Workshop stockpile {id}: {error}");
            Require(construction.TryDepositSupply(id, item, units), "Could not stock " + id);
        }

        public static Snapshot Capture(GridWorld world, int expectedOrders, bool recordWorkerRows = false, GridDefenseTrial defense = null)
        {
            var sample = new Snapshot();
            var assigned = new HashSet<string>(StringComparer.Ordinal);
            var staffed = new HashSet<string>(StringComparer.Ordinal);
            var workforce = world.Construction.Workforce.WorkerSnapshots;
            if (recordWorkerRows) sample.workerRows = new WorkerRow[workforce.Count];
            foreach (var stock in world.Construction.SupplySnapshots)
            {
                sample.storedWood += stock.Inventory.Count("wood");
                sample.storedStone += stock.Inventory.Count("stone");
                // Both designated stockpiles are filled to capacity before residents start.
                if (stock.Id == "crowd-lumber") sample.initialWood = stock.Inventory.Capacity;
                if (stock.Id == "crowd-stone") sample.initialStone = stock.Inventory.Capacity;
            }
            foreach (var site in world.Construction.SiteSnapshots)
            {
                if (site.Kind != ConstructionProjectKind.Build)
                {
                    sample.maintenancePendingSites++;
                    sample.maintenanceWorkUnits += site.WorkDone;
                    sample.stagedWood += site.Delivered.Count("wood"); sample.stagedStone += site.Delivered.Count("stone");
                    sample.consumedWood += site.Consumed("wood"); sample.consumedStone += site.Consumed("stone");
                    sample.maintenanceConsumedWood += site.Consumed("wood"); sample.maintenanceConsumedStone += site.Consumed("stone");
                    continue;
                }
                if (!site.Id.StartsWith(SitePrefix, StringComparison.Ordinal)) continue;
                sample.pendingSites++;
                sample.stagedWood += site.Delivered.Count("wood"); sample.stagedStone += site.Delivered.Count("stone");
                sample.consumedWood += site.Consumed("wood"); sample.consumedStone += site.Consumed("stone");
            }
            foreach (var node in world.Facilities.Snapshots)
            {
                if (!node.Id.StartsWith(SitePrefix, StringComparison.Ordinal)) continue;
                sample.completedSites++;
                sample.completedWood += node.Definition.Construction.Quantity("wood");
                sample.completedStone += node.Definition.Construction.Quantity("stone");
            }
            for (int i = 0; i < workforce.Count; i++)
            {
                var w = workforce[i];
                sample.workers++;
                if (w.Paused) sample.pausedWorkers++;
                if (w.SiteId != null)
                {
                    assigned.Add(w.SiteId);
                    if (w.Stage == ConstructionWorkerStage.Building) staffed.Add(w.SiteId);
                }
                int bagWood = w.Bag.Count("wood"), bagStone = w.Bag.Count("stone");
                sample.carriedWood += bagWood; sample.carriedStone += bagStone;
                sample.pickedUnits += w.PickedUnits; sample.deliveredUnits += w.DeliveredUnits;
                sample.labourSeconds += w.LabourSeconds; sample.acceptedWorkUnits += w.AcceptedWorkUnits;
                sample.walkedSteps += w.WalkedSteps;
                bool picked = w.PickedUnits > 0, delivered = w.DeliveredUnits > 0, worked = w.LabourSeconds > 0, moved = w.WalkedSteps > 0;
                if (picked) sample.uniquePicked++;
                if (delivered) sample.uniqueDelivered++;
                if (worked) sample.uniqueLabour++;
                if (moved) sample.uniqueMoved++;
                if (picked && delivered && worked)
                {
                    sample.uniqueAllThree++;
                    if (moved) sample.uniqueAllFour++;
                }
                switch (w.Stage)
                {
                    case ConstructionWorkerStage.Idle: sample.idleWorkers++; break;
                    case ConstructionWorkerStage.ToSupply: sample.toSupplyWorkers++; break;
                    case ConstructionWorkerStage.ToSite: sample.toSiteWorkers++; break;
                    case ConstructionWorkerStage.Building: sample.buildingWorkers++; break;
                    case ConstructionWorkerStage.ToRecovery: sample.recoveryWorkers++; break;
                    case ConstructionWorkerStage.Returning: sample.returningWorkers++; break;
                }
                if (recordWorkerRows)
                    sample.workerRows[i] = new WorkerRow { id = w.Id, paused = w.Paused, stage = w.Stage.ToString(), siteId = w.SiteId, x = w.Cell.X, y = w.Cell.Y,
                        pickedUnits = w.PickedUnits, deliveredUnits = w.DeliveredUnits, walkedSteps = w.WalkedSteps,
                        labourSeconds = w.LabourSeconds, bagWood = bagWood, bagStone = bagStone };
            }
            sample.assignedSites = assigned.Count;
            sample.staffedBuildSites = staffed.Count;
            if (recordWorkerRows)
            {
                sample.movement = WorkforceMovementSample.Read(world.Construction.Workforce);
                Require(sample.movement.walkedSteps == sample.walkedSteps, "Movement reasons disagree with the crowd's completed steps.");
            }
            defense?.Objectives?.ReadRaidStock(world, sample);
            defense?.ReadWorkshopStock(world, sample);
            int retiredWood = checked((int)world.Construction.RetiredMaintenanceCostForQa("wood"));
            int retiredStone = checked((int)world.Construction.RetiredMaintenanceCostForQa("stone"));
            sample.consumedWood += retiredWood; sample.consumedStone += retiredStone;
            sample.maintenanceConsumedWood += retiredWood; sample.maintenanceConsumedStone += retiredStone;
            sample.maintenanceWorkUnits += world.Construction.RetiredMaintenanceWorkUnitsForQa;
            sample.countsMatch = sample.initialWood > 0 && sample.initialStone > 0 &&
                sample.workers == WorkerCount && sample.pendingSites + sample.completedSites == expectedOrders;
            sample.materialsConserved = sample.storedWood + sample.carriedWood + sample.stagedWood + sample.consumedWood + sample.completedWood
                + sample.workshopWood + sample.workshopNetWoodUsed + sample.invaderWood + sample.groundWood + sample.escapedWood == sample.initialWood + sample.treasuryWoodSeeded
                && sample.storedStone + sample.carriedStone + sample.stagedStone + sample.consumedStone + sample.completedStone
                + sample.workshopStone + sample.workshopNetStoneUsed == sample.initialStone;
            return sample;
        }
        private static void Require(bool success, string message)
        { if (!success) throw new InvalidOperationException(message); }
    }
}
#endif
