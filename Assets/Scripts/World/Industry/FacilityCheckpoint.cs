using DungeonStory.World.Inventory;
using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Persistence
{
    [Serializable] public struct SavedFacilityStack
    {
        public string item;
        public int count;

        public static SavedFacilityStack[] Capture(InventorySnapshot inventory, SavedStockLot[] food = null)
        {
            if (food is { Length: > 0 })
            {
                var rows = new List<SavedFacilityStack>();
                for (int i = 0; i < inventory.StackCount; i++)
                {
                    var entry = inventory.GetStack(i); bool inLots = false;
                    for (int n = 0; n < food.Length; n++) if (food[n].item == entry.Item) { inLots = true; break; }
                    if (!inLots) rows.Add(new SavedFacilityStack { item = entry.Item, count = entry.Count });
                }
                return rows.ToArray();
            }
            var result = new SavedFacilityStack[inventory.StackCount];
            for (int i = 0; i < result.Length; i++)
            {
                var entry = inventory.GetStack(i);
                result[i] = new SavedFacilityStack { item = entry.Item, count = entry.Count };
            }
            return result;
        }
        public static InventoryStack[] Decode(SavedFacilityStack[] stacks)
        {
            if (stacks == null) throw new ArgumentException("Missing physical inventory.");
            var entries = new InventoryStack[stacks.Length];
            for (int i = 0; i < entries.Length; i++)
                entries[i] = new InventoryStack(stacks[i].item, stacks[i].count);
            return entries;
        }
    }
    [Serializable] public sealed class SavedFluidLot
    {
        public string origin, quality;
        public int units;
        public double pollutionMass;

        internal static SavedFluidLot[] Capture(FluidLotSnapshot lots)
        {
            if (lots.Count == 0 || lots.Count == 1 && lots[0].Origin == null && lots[0].Quality == null && lots[0].PollutionMass == 0) return null;
            var rows = new SavedFluidLot[lots.Count];
            for (int i = 0; i < rows.Length; i++)
                rows[i] = new SavedFluidLot { origin = lots[i].Origin, quality = lots[i].Quality, units = lots[i].Units, pollutionMass = lots[i].PollutionMass };
            return rows;
        }

        internal static FluidLot[] Decode(SavedFluidLot[] rows)
        {
            if (rows == null || rows.Length == 0) return null;
            return Array.ConvertAll(rows, row => row == null ? throw new ArgumentException("Missing saved fluid lot.")
                : new FluidLot(string.IsNullOrEmpty(row.origin) ? null : row.origin,
                    string.IsNullOrEmpty(row.quality) ? null : row.quality, row.units, row.pollutionMass));
        }
    }
    [Serializable] public struct SavedProductionEntry
    {
        public long id;
        public string recipe, assignedWorker;
        public int priority;
        public int units, completed;
        public bool started;
        public double progress;
    }
    [Serializable] public sealed class SavedProductionPlan
    {
        public string workIdentity;
        public string recipe;
        public int start,target;
        public DungeonStory.World.Production.ProductionStockScope scope;
        public bool paused,refilling,started;
        public double progress;
    }
    [Serializable] public sealed class SavedProductionQueue
    {
        public bool hasItemService;
        public SavedItemService itemService;
        public SavedHeldItemService[] heldItemServices;
        public long lastId;
        public int[] targets; // Version 41 used the facility default for every order.
        public SavedProductionEntry[] orders;
        public int completed;
        public bool started;
        public string worker, incomingWorker;
        public SavedProductionPlan[] plans;
        public string automaticRecipe;
    }
    [Serializable] public sealed class SavedItemService
    { public string rule, instance, worker; public double progress; }
    [Serializable] public sealed class SavedHeldItemService
    { public string rule, instance; public double progress; public bool resumed; }
    [Serializable] public sealed class SavedShelfOffer
    {
        public string key, item;
    }
    [Serializable] public sealed class SavedFacilityReservoir
    {
        public string key, fluid;
        public SavedFluidLot[] lots;
    }
    [Serializable] public sealed class SavedFacility
    {
        public string id, definition, frameMaterial, fluid, filter, destination, item, claim;
        public SavedShelfOffer[] shelfOffers;
        public int rotation, units, target;
        public int coreHealth;
        public bool hasDurability;
        public double durability;
        public bool automaticRepair;
        public int repairPriority;
        public float rate;
        public double credit, progress, fuelRemaining;
        public double pumpRemainder;
        public double capturedPollutionMass;
        public bool usesDrainageControl, drainageCalling;
        public double drainageStartDepth, drainageStopDepth;
        public long disposedUnits;
        public bool exportingStock;
        public SavedFacilityStack[] stockTargets;
        public SavedFluidLot[] fluidLots;
        public SavedFacilityReservoir[] reservoirs;
        public bool usesProductionOrders;
        public SavedProductionQueue production;
        public SavedFacilityStack[] stock;
        public SavedStockLot[] food;
        public bool usesThermalControl;
        public double thermalTarget;
        public string[] seats;
        public SavedFacilityAttachment[] attachments;
    }
    [Serializable] public sealed class FacilityCheckpoint
    {
        public double remainder;
        public SavedFacility[] facilities;
        public bool includesMaterialDurability;
        public bool includesFrameMaterials;
        public long stateChangeSequence;
        public double stateHistoryTime;
        public Industry.SavedFacilityStateChange[] stateChanges;

        internal static FacilityCheckpoint Capture(FacilitySystem system)
        {
            var snapshot = new FacilityCheckpoint { includesMaterialDurability = true, includesFrameMaterials = true,
                remainder = system.SecondsSinceLastStep, facilities = new SavedFacility[system.Nodes.Count],
                stateChangeSequence=system.StateChangeSequence,stateHistoryTime=system.StateHistoryTime,stateChanges=system.CaptureStateChanges() };
            var requests = new List<KeyValuePair<string, int>>();
            for (int i = 0; i < system.Nodes.Count; i++)
            {
                var facility = system.Nodes[i];
                var node = facility.Snapshot();
                var food = facility.CaptureFood();
                var stock = SavedFacilityStack.Capture(node.Inventory, food);
                system.CopyStockTargets(node.Id, requests);
                var targets = requests.Count == 0 ? Array.Empty<SavedFacilityStack>() : new SavedFacilityStack[requests.Count];
                for (int j = 0; j < targets.Length; j++)
                    targets[j] = new SavedFacilityStack { item = requests[j].Key, count = requests[j].Value };
                var fluidLots = SavedFluidLot.Capture(node.FluidLots);
                var production = facility.CaptureProduction();
                var seats = new string[node.Definition.Seats];
                for (int slot = 0; slot < seats.Length; slot++) seats[slot] = node.SeatHolder(slot);
                snapshot.facilities[i] = new SavedFacility { id = node.Id, definition = node.Definition.Id, rotation = node.Rotation,
                    frameMaterial = node.Definition.FrameMaterialId,
                    fluid = node.FluidKind, units = fluidLots == null ? node.FluidUnits : 0, fluidLots = fluidLots, reservoirs = CaptureReservoirs(node.Reservoirs), filter = node.Filter, destination = node.DestinationId,
                    item = node.Item, target = node.DestinationId == null ? node.Target : 0, rate = node.Rate, credit = node.Credit, progress = production?.hasItemService == true ? 0 : node.Progress,
                    claim = node.ClaimId, fuelRemaining = node.FuelRemaining, pumpRemainder = facility.PumpRemainder, capturedPollutionMass = node.CapturedPollutionMass, coreHealth = node.CoreHealth,
                    usesDrainageControl = node.Drainage.HasValue, drainageCalling = node.Drainage?.Calling ?? false,
                    drainageStartDepth = node.Drainage?.StartDepth ?? 0, drainageStopDepth = node.Drainage?.StopDepth ?? 0,
                    hasDurability = node.Definition.Durability != null, durability = node.Durability,
                    automaticRepair = node.AutomaticRepair, repairPriority = node.RepairPriority,
                    shelfOffers = CaptureShelfOffers(facility.ShelfOffers), usesProductionOrders = production != null, production = production,
                    stockTargets = targets, disposedUnits = node.DisposedUnits, exportingStock = facility.ExportingStock,
                    usesThermalControl = node.Cooling.HasValue, thermalTarget = node.Cooling?.Target ?? 0,
                    stock = stock, food = food, seats = seats, attachments = facility.CaptureAttachments() };
            }
            return snapshot;
        }

        // Installed facilities and their unfinished work must use the same registered variant.
        public static FacilityDefinition ResolveFrameMaterial(FacilityDefinition blueprint, string frameMaterial,
            bool includesFrameMaterials, string id)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));
            if (!includesFrameMaterials || blueprint.FrameMaterialId == null)
            {
                if (!string.IsNullOrEmpty(frameMaterial))
                    throw new ArgumentException("Unexpected frame material for " + id + ": " + frameMaterial);
                return blueprint;
            }
            if (string.IsNullOrEmpty(frameMaterial) || !blueprint.TrySelectMaterial(frameMaterial, out var selected))
                throw new ArgumentException("Missing or invalid frame material for " + id + ": " + frameMaterial);
            return selected;
        }

        internal void Restore(FacilitySystem system, Grid grid, int version)
        {
            Require(facilities != null, "Missing facilities.");
            system.RestoreStateChanges(stateChanges,stateChangeSequence,stateHistoryTime,grid);
            var claims = new string[facilities.Length];
            for (int i = 0; i < facilities.Length; i++)
            {
                var saved = facilities[i];
                Require(saved != null && saved.rotation >= 0 && saved.rotation < 4, "Invalid facility orientation.");
                if (!system.TryGetDefinition(saved.definition, out var blueprint) || !grid.TryGetPlacement(saved.id, out var placement))
                    throw new ArgumentException("Missing facility placement or definition.");
                var definition = ResolveFrameMaterial(blueprint, saved.frameMaterial, includesFrameMaterials, saved.id);
                Require(placement.Footprint.HasSameShapeAndRules(definition.ShapeAt(saved.rotation)), "Facility footprint differs.");
                Require(saved.seats != null, "Missing facility seats.");
                // Older worlds did not record integrity or a repair policy for these facilities.
                bool initialize = !includesMaterialDurability && definition.Durability?.FromMaterials == true;
                if (initialize)
                    Require(!saved.hasDurability && saved.durability == 0 && !saved.automaticRepair && saved.repairPriority == 0,
                        "Unexpected legacy facility durability: " + saved.id);
                var stock = SavedFacilityStack.Decode(saved.stock);
                system.RestoreFacility(saved.id, definition, placement.Origin, saved.rotation, stock, saved.seats,
                    (saved.fluid, saved.units), (Optional(saved.item), Optional(saved.filter), Optional(saved.destination),
                    saved.target, saved.rate, saved.credit, saved.progress), SavedFluidLot.Decode(saved.fluidLots), saved.fuelRemaining,
                    version >= 15 ? saved.coreHealth : definition.CoreCapacity, saved.food,
                    initialize || saved.hasDurability, initialize ? definition.Durability.Capacity : saved.durability,
                    version, saved.reservoirs);
                system.TryGet(saved.id, out var restoredNode);
                if (version >= 82 && !initialize)
                {
                    if (definition.Durability != null)
                    {
                        Require(saved.repairPriority >= 1 && saved.repairPriority <= 4, "Invalid repair priority: " + saved.id);
                        restoredNode.ConfigureRepair(saved.automaticRepair, saved.repairPriority);
                    }
                    else Require(!saved.automaticRepair && saved.repairPriority == 0, "Unexpected repair policy: " + saved.id);
                }
                restoredNode.RestorePumpRemainder(saved.pumpRemainder);
                restoredNode.RestoreCapturedPollution(saved.capturedPollutionMass);
                restoredNode.RestoreDrainage(saved.usesDrainageControl, saved.drainageStartDepth, saved.drainageStopDepth, saved.drainageCalling, version);
                restoredNode.RestoreDisposal(saved.disposedUnits);
                restoredNode.RestoreExportStock(saved.exportingStock);
                restoredNode.RestoreCooling(saved.usesThermalControl, saved.thermalTarget, version);
                restoredNode.RestoreAttachments(saved.attachments);
                if (version >= 41 && saved.usesProductionOrders)
                {
                    Require(saved.production != null, "Missing production queue for " + saved.id);
                    system.TryGet(saved.id, out var node);
                    node.RestoreProduction(saved.production, saved.progress, version);
                }
                else if (version >= 41 && (definition.Recipe != null && (definition.RequiresProductionResident || version >= 76 && definition.ProductionPlans.Count > 0) ||
                    saved.production != null && (saved.production.targets is { Length: > 0 } || saved.production.orders is { Length: > 0 } || saved.production.completed != 0 ||
                    saved.production.started || !string.IsNullOrEmpty(saved.production.worker) ||
                    version >= 76 && (saved.production.plans is { Length: > 0 } || !string.IsNullOrEmpty(saved.production.automaticRecipe)))))
                    throw new ArgumentException("Unexpected or missing production queue: " + saved.id);
                Require(system.TryRestoreShelfOffers(saved.id, saved.shelfOffers), "Invalid or missing shelf offers: " + saved.id);
                if (saved.stockTargets != null)
                    foreach (var target in saved.stockTargets)
                        Require(system.TryRestoreStockTarget(saved.id, target.item, target.count),
                            "Invalid or duplicate destination stock request: " + saved.id);
                restoredNode.FinishRestoreAttachments();
                if (restoredNode.Ruined)
                {
                    if (saved.production != null && (saved.production.started || !string.IsNullOrEmpty(saved.production.worker) ||
                        saved.production.orders is { Length: > 0 } || !string.IsNullOrEmpty(saved.production.automaticRecipe)))
                        throw new ArgumentException("Ruined facility has active production: " + saved.id);
                    restoredNode.DetachRestockWork();
                }
                claims[i] = Optional(saved.claim);
            }
            // A destination can appear later in placement order. Publish shipments only after all ports exist.
            if (version < 6)
                foreach (var row in facilities)
                    system.RestoreLegacyEjectorTarget(row.destination, row.item, row.target);
            system.RestoreShipmentClaims(claims, allowBlockedDestination: version <= 12);
            system.NotifyRestoredInstallations();
        }
        private static string Optional(string value) => string.IsNullOrEmpty(value) ? null : value;
        private static SavedFacilityReservoir[] CaptureReservoirs(IReadOnlyList<FluidReservoirView> source)
        {
            var saved = new SavedFacilityReservoir[source.Count];
            for (int i = 0; i < saved.Length; i++)
            {
                var lots = new SavedFluidLot[source[i].Lots.Count];
                for (int j = 0; j < lots.Length; j++)
                { var lot = source[i].Lots[j]; lots[j] = new SavedFluidLot { origin = lot.Origin, quality = lot.Quality, units = lot.Units, pollutionMass = lot.PollutionMass }; }
                saved[i] = new SavedFacilityReservoir { key = source[i].Key, fluid = source[i].Kind, lots = lots };
            }
            return saved;
        }
        private static SavedShelfOffer[] CaptureShelfOffers(IReadOnlyList<ShelfOfferView> source)
        {
            var saved = new SavedShelfOffer[source.Count];
            for (int i = 0; i < saved.Length; i++) saved[i] = new SavedShelfOffer { key = source[i].Key, item = source[i].Item };
            return saved;
        }
        private static void Require(bool valid, string message)
        {
            if (!valid) throw new ArgumentException(message);
        }
    }
}

