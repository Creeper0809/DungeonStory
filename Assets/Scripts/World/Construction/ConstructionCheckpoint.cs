using ConstructionSite = DungeonStory.World.Construction.ConstructionSite<DungeonStory.World.Construction.IConstructionBlueprint>;
using System;
using DungeonStory.World.Hauling;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Persistence
{
    [Serializable] public sealed class SavedBuildSite
    {
        public string id, definition, frameMaterial, phaseId;
        public bool isBoundary;
        public SavedBoundaryConstruction boundary;
        public SavedCell cell;
        public int rotation;
        public bool cancelled;
        public double work;
        public int kind, priority;
        public double repairPoints;
        public SavedFacilityStack[] stock;
        public SavedStockLot[] food;
    }
    [Serializable] public sealed class SavedConstructionBoundaryValue
    {
        public int kind, admission;
        public uint access;
        public bool connectsServices;
        public string profileId;
        public string[] residents;
        internal static SavedConstructionBoundaryValue Capture(CellBoundary value) => new()
        {
            kind = (int)value.Kind, access = value.RequiredAccess, admission = (int)value.Admission.Mode, connectsServices = value.ConnectsServices,
            residents = new List<string>(value.Admission.ResidentIds).ToArray(),profileId=value.Profile.Id
        };
        internal CellBoundary Decode(Func<string,BoundaryProfile> resolve)
        {
            if (kind < 0 || kind > (int)BoundaryKind.Roof || residents == null)
                throw new ArgumentException("Invalid saved construction boundary.");
            var profile=string.IsNullOrEmpty(profileId)?null:resolve(profileId);
            if ((BoundaryKind)kind==BoundaryKind.Open && profile!=null) profile=profile.AsOpening();
            return new CellBoundary((BoundaryKind)kind, access, new DoorAdmission((DoorAdmissionMode)admission, residents), connectsServices,profile);
        }
    }
    [Serializable] public sealed class SavedBoundaryConstruction
    {
        public int x, y, axis;
        public SavedConstructionBoundaryValue before, after;
        internal static SavedBoundaryConstruction Capture(BoundaryConstruction.Project project) => new()
        {
            x = project.Edge.X, y = project.Edge.Y, axis = (int)project.Edge.Axis,
            before = SavedConstructionBoundaryValue.Capture(project.Before), after = SavedConstructionBoundaryValue.Capture(project.After)
        };
        internal BoundaryConstruction.Project Decode(Func<string,BoundaryProfile> resolve)
        {
            if ((uint)axis > 1 || before == null || after == null) throw new ArgumentException("Invalid saved boundary project.");
            return new BoundaryConstruction.Project(new BoundaryCoord(x, y, (BoundaryAxis)axis), before.Decode(resolve), after.Decode(resolve));
        }
    }
    [Serializable] public sealed class SavedBoundaryIntegrity
    {
        public int x,y,axis;
        public string definition;
        public double health;
        public bool automatic,broken;
        public SavedConstructionBoundaryValue[] original;
    }
    [Serializable] public sealed class SavedSupplyPile
    {
        public string id;
        public int capacity;
        public SavedFacilityStack[] stock;
        public SavedStockLot[] food;
    }
    [Serializable] public sealed class SavedGroundStock
    {
        public SavedCell cell;
        public string item;
        public int units;
        public SavedStockLot[] food;
    }
    [Serializable] public sealed class SavedHarvestNode
    {
        public SavedCell cell;
        public string item, definition;
        public int units, ordered;
        public double partialYield, growthElapsed;
    }
    [Serializable] public struct SavedHaulDrop
    {
        public string site, item, destinationKind;
        public bool restock; // Read only for saves before v53.
        public int units;
    }
    [Serializable] public sealed class SavedShipmentLoad
    {
        public string carrier;
        public int units;
    }
    [Serializable] public sealed class SavedOutboundShipment
    {
        public bool settlementRequired;
        public string id, source, item;
        public SavedCell destination;
        public int open;
        public int unsecured;
        public SavedShipmentLoad[] loads;
    }
    [Serializable] public sealed class SavedConstructionWorker
    {
        public DungeonStory.World.Navigation.SavedForcedMotion motion;
        public string id, site, source, item, destinationKind;
        public SavedCell cell;
        public bool paused, capturedAway;
        public int capacity, stage, units;
        public SavedFacilityStack[] bag;
        public SavedStockLot[] food;
        public SavedHaulDrop[] drops;
        public SavedCell groundCell, accessStart, accessEnd;
        public string accessSite, provisionSource;
        public double accessWork;
        public bool fieldPack, borrowedBow;
        public bool usedGroundDetour, legacyOverweightBag, externalDispatch;
        public SavedTraversalPolicy traversal;
        public SavedBody body;
        public string[] qualifications;
        public SavedWorkProficiency[] proficiencies; // Read only for v29 migration.
    }
    [Serializable] public sealed class ConstructionCheckpoint
    {
        public SavedHarvestNode[] harvestNodes;
        public SavedWildlife[] wildlife;
        public long lastWildId;
        public SavedCell[] pendingExcavationPlans;
        public SavedGroundStock[] groundStock;
        public SavedBuildSite[] sites;
        public bool includesFrameMaterials;
        public SavedSupplyPile[] piles;
        public SavedConstructionWorker[] workers;
        public SavedOutboundShipment[] shipments;
        public SavedBoundaryIntegrity[] boundaryIntegrity;

        internal static ConstructionCheckpoint Capture(ConstructionSystem system)
        {
            system.Maintenance.Reconcile();
            var result = new ConstructionCheckpoint { includesFrameMaterials = true, sites = new SavedBuildSite[system.SiteSnapshots.Count],
                workers = new SavedConstructionWorker[system.Workforce.AllWorkers.Count] };
            result.shipments = system.Shipments.Capture();
            result.boundaryIntegrity=system.Boundaries.Integrity.Capture();
            var ground = system.Ground;
            result.pendingExcavationPlans = new SavedCell[ground.PendingExcavationPlans.Count];
            for (int i = 0; i < result.pendingExcavationPlans.Length; i++) result.pendingExcavationPlans[i] = new SavedCell(ground.PendingExcavationPlans[i]);
            var wildlife = new List<SavedWildlife>();
            foreach (var n in ground.Nodes) if (n.Wild != null) wildlife.Add(SavedWildlife.Capture(n));
            result.wildlife = wildlife.ToArray();
            result.lastWildId = ground.LastWildId;
            result.harvestNodes = new SavedHarvestNode[ground.NodeSnapshots.Count];
            for (int i = 0; i < ground.NodeSnapshots.Count; i++)
            {
                var n = ground.NodeSnapshots[i];
                result.harvestNodes[i] = new SavedHarvestNode { cell = new SavedCell(n.Cell), definition = n.DefinitionId, units = n.Units, ordered = ground.Nodes[i].ManualOrderedUnits, partialYield = n.PartialYield, growthElapsed = ground.Nodes[i].GrowthElapsed };
            }
            result.groundStock = new SavedGroundStock[ground.PileSnapshots.Count];
            for (int i = 0; i < ground.PileSnapshots.Count; i++)
            {
                var p = ground.Piles[i]; var food = p.CaptureFood();
                result.groundStock[i] = new SavedGroundStock { cell = new SavedCell(p.Cell), item = p.Item,
                    units = food.Length == 0 ? p.Inventory.Count(p.Item) : 0, food = food };
            }
            var piles = new List<SavedSupplyPile>();
            foreach (var supply in system.Supplies)
                if (supply.IsStockpile)
                {
                    var food = supply.CaptureFood();
                    piles.Add(new SavedSupplyPile { id = supply.Id, capacity = supply.Inventory.Capacity,
                        stock = SavedFacilityStack.Capture(supply.Inventory, food), food = food });
                }
            result.piles = piles.ToArray();
            for (int i = 0; i < result.sites.Length; i++)
            {
                var s = system.Sites[i]; var food = s.CaptureFood();
                bool isBoundary = system.Boundaries.TryGet(s.Id, out var project);
                result.sites[i] = new SavedBuildSite { id = s.Id, definition = s.Definition.Id, cell = new SavedCell(s.Cell),
                    frameMaterial = (s.Definition as FacilityDefinition)?.FrameMaterialId,
                    isBoundary = isBoundary, boundary = isBoundary ? SavedBoundaryConstruction.Capture(project) : null,
                    rotation = s.Rotation, cancelled = s.IsCancelled, phaseId = s.Specification.StageAt(s.WorkDone).Id, work = s.WorkDone,
                    kind = (int)s.Kind, priority = s.Kind == ConstructionProjectKind.Build ? 0 : s.Priority, repairPoints = s.RepairPoints,
                    stock = SavedFacilityStack.Capture(s.Delivered, food), food = food };
            }
            int workerIndex = 0;
            foreach (var w in system.Workforce.AllWorkers)
            {
                var job = w.JobToResume();
                var food = w.CaptureFood();
                var worker = new SavedConstructionWorker
                {
                    capturedAway=w.CapturedAway,motion=w.Navigation.Motion.Capture(), id = w.Id, cell = new SavedCell(w.Cell), paused = w.Paused, stage = (int)job.stage, externalDispatch = w.ExternalDispatch,
                    source = w.SourceId, site = w.SiteId, item = job.item, units = w.Units, destinationKind = w.DeliveryKind,
                    capacity = w.Bag.Capacity, bag = SavedFacilityStack.Capture(w.Bag, food), food = food,
                    legacyOverweightBag = w.Bag.Overweight, traversal = SavedTraversalPolicy.Capture(w.Navigation.Definition),
                    body = w.CaptureBody(), qualifications = new string[w.Qualifications.Ids.Count], usedGroundDetour = w.UsedGroundDetour
                };
                w.CaptureAccess(worker);
                w.CaptureProvisions(worker);
                worker.borrowedBow = w.HoldsBorrowedBow;
                result.workers[workerIndex++] = worker;
                for (int j = 0; j < worker.qualifications.Length; j++) worker.qualifications[j] = w.Qualifications.Ids[j];
                if (w.Stage == ConstructionWorkerStage.GroundPickup || w.Stage == ConstructionWorkerStage.Harvesting)
                    worker.groundCell = new SavedCell(w.GroundPickupCell);
                if (w.Drops != null && w.Drops.Count > 0)
                {
                    var drops = new SavedHaulDrop[w.Drops.Count];
                    for (int j = 0; j < drops.Length; j++)
                        drops[j] = new SavedHaulDrop { site = w.Drops[j].SiteId, item = w.Drops[j].Item, units = w.Drops[j].Units, destinationKind = ((IWorkDeliveryDestination)w.Drops[j].Destination).DeliveryKind };
                    worker.drops = drops;
                }
            }
            return result;
        }
        internal void Restore(ConstructionSystem system, Grid grid, FacilitySimulation facilities, int version)
        {
            IConstructionSites reservations = facilities;
            Require(system.Ground.RestoreExcavationPlans(version <= 101 ? Array.Empty<SavedCell>() : pendingExcavationPlans), "Invalid or missing pending excavation plans.");
            Require(sites != null && piles != null && workers != null, "Missing construction records.");
            system.Boundaries.Integrity.Restore(boundaryIntegrity);
            if (version >= 5)
            {
                Require(harvestNodes != null && groundStock != null, "Missing ground resources.");
                foreach (var n in harvestNodes)
                    Require(n != null && system.Ground.TryAddNode(n.cell.Coordinate, version >= 6 ? n.definition : n.item, n.units) &&
                        (n.ordered == 0 || system.Ground.RestoreOrder(n.cell.Coordinate, n.ordered, n.definition)), "Invalid harvest node or order.");
                system.Ground.RestoreWildlife(wildlife, lastWildId);
                foreach (var p in groundStock)
                    Require(p != null && !system.Ground.TryGetPile(p.cell.Coordinate, p.item, out _) &&
                        system.Ground.RestorePile(p.cell.Coordinate, p.item, p.units, p.food), "Invalid ground stack.");
            }
            foreach (var p in piles)
            {
                Require(p != null && p.capacity > 0 && !facilities.Facilities.Contains(p.id), "Invalid stockpile.");
                if (!grid.TryGetPlacement(p.id, out var placed)) throw new ArgumentException("Missing stockpile placement.");
                Require(placed.Footprint.HasSameShapeAndRules(ConstructionSystem.StockpileShape), "Invalid stockpile footprint.");
                system.RegisterStockpile(p.id, placed.Origin, p.capacity, SavedFacilityStack.Decode(p.stock), p.food);
            }
            foreach (var s in sites)
            {
                if (s == null || string.IsNullOrWhiteSpace(s.id) || string.IsNullOrWhiteSpace(s.definition) || !grid.Contains(s.cell.Coordinate))
                    throw new ArgumentException("Invalid site definition or position.");
                IConstructionBlueprint definition;
                BoundaryConstruction.Project boundary = null;
                if (s.isBoundary)
                {
                    Require(s.boundary != null, "Missing boundary construction payload.");
                    Require(string.IsNullOrEmpty(s.frameMaterial), "Unexpected frame material on boundary: " + s.id);
                    Require(system.Boundaries.TryGetDefinition(s.definition, out var boundaryDefinition), "Missing boundary construction definition.");
                    definition = boundaryDefinition; boundary = s.boundary.Decode(system.Boundaries.ResolveProfile);
                }
                else
                {
                    Require(reservations.TryGetDefinition(s.definition, out var facilityDefinition), "Missing facility construction definition.");
                    definition = FacilityCheckpoint.ResolveFrameMaterial(facilityDefinition, s.frameMaterial, includesFrameMaterials, s.id);
                }
                var kind = version >= 82 ? (ConstructionProjectKind)s.kind : ConstructionProjectKind.Build;
                int priority = version >= 82 && kind != ConstructionProjectKind.Build ? s.priority : 3;
                double repairPoints = version >= 82 ? s.repairPoints : 0;
                Require((uint)kind <= (uint)ConstructionProjectKind.Demolish && priority >= 1 && priority <= 4 &&
                    !system.TryGetSite(s.id, out _), "Invalid or duplicate construction project.");
                if (kind == ConstructionProjectKind.Build)
                    Require(!system.HasSupply(s.id) && !facilities.Facilities.Contains(s.id) && repairPoints == 0, "Duplicate construction site ID.");
                var specification = kind == ConstructionProjectKind.Build ? definition.Construction : definition is BoundaryConstructionDefinition boundaryBlueprint
                    ? system.Boundaries.MaintenanceSpecification(boundaryBlueprint,kind,repairPoints)
                    : system.Maintenance.Recreate(definition as FacilityDefinition ?? throw new ArgumentException("Invalid maintenance blueprint."), kind, repairPoints);
                var site = ConstructionSite.FromSaved(s.id, s.cell.Coordinate, definition, s.rotation, s.work, s.cancelled, SavedFacilityStack.Decode(s.stock), s.food,
                    inventory => system.BindStorage?.Invoke(inventory, s.id, s.cell.Coordinate, s.food), specification, kind, repairPoints, priority, boundary == null ? null : WorkArea.ForBoundary(boundary.Edge));
                Require(version < 6 || s.phaseId == specification.StageAt(s.work).Id, "Construction phase differs from the saved definition.");
                bool placedSite = grid.TryGetPlacement(s.id, out var placed);
                if (boundary != null)
                {
                    Require(!placedSite, "Boundary construction must not own a facility placement.");
                    system.Boundaries.Restore(site, boundary);
                }
                else if (kind != ConstructionProjectKind.Build)
                    system.Maintenance.Restore(site);
                else if (s.cancelled)
                    Require(!placedSite, "A cancelled site still owns a placement.");
                else
                {
                    Require(placedSite && placed.Origin == site.Cell && placed.Footprint.HasSameShapeAndRules(definition.ShapeAt(s.rotation)) &&
                        reservations.RestoreSiteReservation(site.Cell, (FacilityDefinition)definition, s.rotation), "Invalid reserved site.");
                }
                system.RegisterSite(site);
            }
            // Construction clearance is derived from the restored sites before harvest progress and claims resume.
            if (version >= 6)
                foreach (var n in harvestNodes)
                    Require(system.Ground.RestorePartialYield(n.cell.Coordinate, n.definition, n.partialYield) &&
                        system.Ground.RestoreGrowth(n.cell.Coordinate, n.definition, n.growthElapsed), "Invalid harvest or growth progress.");
            if (version >= 54) system.Shipments.Restore(shipments);
            foreach (var s in workers)
            {
                if (s == null || version >= 6 && s.traversal == null || version < 5 && s.stage > (int)ConstructionWorkerStage.Returning ||
                    version < 20 && s.stage > (int)ConstructionWorkerStage.Harvesting ||
                    !system.Workforce.TryRestoreWorker(s.id, s.cell.Coordinate, s.capacity, SavedFacilityStack.Decode(s.bag),
                        version >= 6 ? s.traversal.CreatePolicy() : null, version < 6 || s.legacyOverweightBag,
                        version >= 6 ? new BuilderQualifications(s.qualifications) : null, s.body, version, s.food)
                    || !system.Workforce.TryGet(s.id, out var w) || version >= 6 && w.Bag.Overweight != s.legacyOverweightBag) throw new ArgumentException("Invalid saved worker.");
                w.Navigation.Motion.Restore(s.motion,w.Cell);
                if (s.externalDispatch && version >= 6) w.RestoreDispatchControl();
                List<HaulLine> drops = null;
                if (s.drops != null && s.drops.Length > 0)
                {
                    drops = new List<HaulLine>(s.drops.Length);
                    bool legacyRestock = s.stage == (int)ConstructionWorkerStage.ToRestockSupply ||
                        s.stage == (int)ConstructionWorkerStage.ToRestockDestination;
                    foreach (var drop in s.drops)
                    {
                        string item = version < 38 ? s.item : drop.item;
                        string kind = version >= 53 ? drop.destinationKind : (version < 38 ? legacyRestock : drop.restock)
                            ? RestockDemand.DeliveryKind : ConstructionSite.DeliveryKind;
                        var destination = system.FindDelivery(kind, drop.site, item);
                        Require(destination != null, "Missing saved delivery destination: " + drop.site);
                        drops.Add(new HaulLine(destination, item, drop.units, destination.Use));
                    }
                }
                Require(w.RestoreProvisions(s), $"Invalid carried field supplies for {s.id}, stage {s.stage}, item {s.item}, cell {s.groundCell.Coordinate}.");
                Require(system.Workforce.RestoreJob(w, (ConstructionWorkerStage)s.stage, Optional(s.site),
                    Optional(s.source), Optional(s.item), s.units, s.paused, drops, s.groundCell.Coordinate, s.usedGroundDetour, version < 6, s.destinationKind, version < 53), "Invalid saved work assignment.");
                Require(w.RestoreHuntingKit(s.borrowedBow), "Invalid saved hunting gear.");
                Require(w.RestoreAccess(s), "Invalid installation assignment.");
            }
            system.Ground.ValidateHunts();
            system.Shipments.ValidateRestoredLoads();
            // All physical and inbound claims must coexist before unreachable routes may release any of them.
            foreach (var worker in system.Workforce.Workers)
            {
                if (worker.CanWork || !worker.HasAssignedWork) worker.RestorePickupRoute();
                else
                {
                    Require(version < 50, "Saved worker lacks the autonomy to carry out the assignment: " + worker.Id);
                    worker.ResetJob();
                }
            }
        }
        private static string Optional(string s) => string.IsNullOrEmpty(s) ? null : s;
        private static void Require(bool ok, string error) { if (!ok) throw new ArgumentException(error); }
    }
}

