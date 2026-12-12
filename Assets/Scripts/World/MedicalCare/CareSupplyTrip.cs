using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Hauling;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Medicine;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    [Serializable] public sealed class SavedFieldAid
    {
        public string procedure, slot, stock, intakeItem;
        public string tissue;
        public int stage;
        public int pickupX, pickupY;
        public bool collected, preparingHands;
        // JsonUtility can materialize an absent nested object as a row of empty/default fields.
        internal bool HasPayload => collected || preparingHands || pickupX != 0 || pickupY != 0 ||
            !string.IsNullOrEmpty(procedure) || !string.IsNullOrEmpty(slot) ||
            !string.IsNullOrEmpty(stock) || !string.IsNullOrEmpty(intakeItem) || !string.IsNullOrEmpty(tissue) || stage != 0;
    }

    // The store owns the claim until pickup. The carried units then live in the worker's ordinary bag.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(TryDispatch))]
    internal sealed class CareSupplyTrip
    {
        internal string Item { get; }
        internal bool Collected { get; private set; }
        internal bool PreparingHands { get; private set; }
        internal void PrepareHands() => PreparingHands = true;
        internal bool TryResumeAfterPreparation(MedicalWorkforce workforce, string helper, out EscortWorker traveler)
        {
            if (!workforce.TryResumeCollectedMedicalTravel(helper, Item, count, out traveler)) return false;
            PreparingHands = false; return true;
        }
        private readonly int count;
        internal bool HasUsableSupply(MedicalWorkforce workforce, string worker) => Tissue != null ? Tissue.IsUsable : Item == null ||
            (Collected ? workforce.TryGet(worker, out var carrier) &&
                (PreparingHands ? carrier.HasRetainedMedicalCargo(Item, count) : carrier.HasCarriedCareUnits(Item, count)) : claim.IsUsable);
        internal MedicalTissueExchange Tissue { get; private set; }
        private ItemInstances instances;
        private Action<MedicalTissueExchange> returnTissue;
        internal MedicalTissueExchange TakeTissue() { var value = Tissue; Tissue = null; return value; }
        internal IMedicalSupply PickupSource => store;
        internal CellCoord? PickupCell => store == null ? null : stand;
        private IMedicalSupply store;
        private PickupReservation claim;
        private readonly CellCoord stand;

        private CareSupplyTrip(string item, int count, IMedicalSupply store, CellCoord stand,
            PickupReservation claim, bool collected)
        {
            Item = item; this.count = count; this.store = store; this.stand = stand;
            this.claim = claim; Collected = collected;
        }

        // One dispatch at a time uses these world-owned candidate buffers. Claims and journeys
        // keep their own state after the candidate lists have been cleared.
        internal sealed class Dispatcher
        {
            private readonly List<CellCoord> stands = new();
            private readonly List<IMedicalSupply> sources = new();
            private readonly List<ItemInstanceView> tissueChoices = new();
            private readonly List<string> tissueIds = new();
            private bool dispatching;

            internal bool TryDispatch(MedicalWorkforce workforce, string item, int count,
                IMedicalWorker worker, CellCoord patient, out CareSupplyTrip trip, out EscortWorker traveler)
            {
                if (dispatching) throw new InvalidOperationException("Cannot reenter care supply selection.");
                dispatching = true;
                try { return CareSupplyTrip.TryDispatch(workforce, item, count, worker, patient, stands, sources, out trip, out traveler); }
                finally { stands.Clear(); sources.Clear(); dispatching = false; }
            }

            internal bool TryDispatchStage(MedicalWorkforce workforce, TissueBank tissues, ItemInstances instances,
                MedicalStage stage, string patientId, string slot, IMedicalWorker worker, CellCoord patient,
                double factor, Action<MedicalTissueExchange> returnTissue, out CareSupplyTrip trip, out EscortWorker traveler,
                string selectedInstance = null)
            {
                if (stage.IndividualInput == null && stage.IndividualOutput == null)
                    return TryDispatch(workforce, stage.RequiredItemId, stage.RequiredItemCount, worker, patient, out trip, out traveler);
                trip = null; traveler = null;
                if (dispatching) throw new InvalidOperationException("Cannot reenter care supply selection.");
                dispatching = true;
                MedicalTissueExchange exchange = null;
                try
                {
                    IMedicalSupply source = null; CellCoord pickup = patient; string instance = null;
                    if (stage.IndividualInput != null)
                    {
                        tissues.CollectCompatible(stage, patientId, slot, tissueChoices);
                        foreach (var candidate in tissueChoices)
                        {
                            if (selectedInstance != null && candidate.Id != selectedInstance) continue;
                            foreach (var supply in workforce.Supplies)
                            {
                                if (candidate.Container != IndividualContainerKey.Facility(supply.Id)) continue;
                                var area = supply.Area;
                                for (int i = 0; i < area.StandCount; i++)
                                    if (area.AccessibleFrom(workforce.Navigation, worker.Policy, i, area.Stand(i)))
                                    { stands.Add(area.Stand(i)); sources.Add(supply); tissueIds.Add(candidate.Id); }
                            }
                        }
                        int selected = workforce.Navigation.CheapestWaypoint(worker.Cell, patient, worker.Policy, stands);
                        if (selected < 0) return false;
                        source = sources[selected]; pickup = stands[selected]; instance = tissueIds[selected];
                    }
                    if (!tissues.TryBook(stage, patientId, slot, worker.Id, instance, factor, out exchange)) return false;
                    if (!workforce.TryReserveMedicalTravel(worker.Id, pickup, out traveler)) { exchange.Release(); return false; }
                    trip = new CareSupplyTrip(null, 0, source, pickup, default, false)
                    { Tissue = exchange, instances = instances, returnTissue = returnTissue };
                    return true;
                }
                finally { stands.Clear(); sources.Clear(); tissueChoices.Clear(); tissueIds.Clear(); dispatching = false; }
            }
        }

        private static bool TryDispatch(MedicalWorkforce workforce, string item, int count,
            IMedicalWorker worker, CellCoord patient, List<CellCoord> stands, List<IMedicalSupply> sources,
            out CareSupplyTrip trip, out EscortWorker traveler)
        {
            trip = null; traveler = null;
            IMedicalSupply source = null;
            CellCoord pickup = patient;
            PickupReservation claim = default;
            if (item != null)
            {
                if (count <= 0 || worker.FreeCarryUnits(item) < count) return false;
                var navigation = workforce.Navigation;
                var policy = worker.Policy;
                foreach (var candidate in workforce.Supplies)
                {
                    if (candidate.Available(item) < count) continue;
                    var area = candidate.Area;
                    for (int i = 0; i < area.StandCount; i++)
                    {
                        var cell = area.Stand(i);
                        if (!area.AccessibleFrom(navigation, policy, i, cell)) continue;
                        stands.Add(cell);
                        sources.Add(candidate);
                    }
                }
                int selected = navigation.CheapestWaypoint(worker.Cell, patient, policy, stands);
                if (selected < 0) return false;
                source = sources[selected]; pickup = stands[selected];
                if (!source.TryReserve(worker.Id, item, count, out claim)) return false;
            }
            if (!workforce.TryReserveMedicalTravel(worker.Id, pickup, out traveler))
            { claim.Release(); return false; }
            trip = new CareSupplyTrip(item, count, source, pickup, claim, false);
            return true;
        }

        internal bool Collect(MedicalWorkforce workforce, EscortWorker responder, double currentCapacityFactor = 1)
        {
            if (Tissue != null)
            {
                if (store == null || responder.Cell != stand || !workforce.TryGetSupply(store.Id, out var supply) || supply != store ||
                    !workforce.TryGet(responder.Id, out var carrier) ||
                    !store.Area.CanInteract(workforce.Navigation, responder.Policy, stand) ||
                    !instances.TryRead(Tissue.Instance, out var physical) || physical.Container != IndividualContainerKey.Facility(store.Id) ||
                    !new ReservedIndividualDelivery(responder.Id, physical.Item, Tissue.Reservation)
                        .TryCollect(responder.Id, IndividualContainerKey.Character(responder.Id), currentCapacityFactor)) return false;
                carrier.PauseForItemHandling();
                store = null; Collected = true; return true;
            }
            if (store == null || responder.Cell != stand || !workforce.TryGetSupply(store.Id, out var current) ||
                current != store || !store.Area.CanInteract(workforce.Navigation, responder.Policy, stand) ||
                !workforce.TryGet(responder.Id, out var worker) ||
                !worker.CollectFieldMaterial(responder, Item, claim)) return false;
            claim = default; store = null; Collected = true;
            return true;
        }

        internal void Release()
        {
            claim.Release();
            if (Tissue != null) { var value = TakeTissue(); returnTissue(value); }
        }

        internal SavedFieldAid Capture(string procedure, string slot, int stage = 0) => new SavedFieldAid
        {
            procedure = procedure, slot = slot, intakeItem = procedure == null ? Item : null, stock = store?.Id, collected = Collected, preparingHands = PreparingHands,
            pickupX = store == null ? 0 : stand.X, pickupY = store == null ? 0 : stand.Y,
            tissue = Tissue?.Instance, stage = stage
        };

        internal static bool TryRestoreStage(MedicalWorkforce workforce, TissueBank bank, ItemInstances instances,
            MedicalStage stage, SavedFieldAid row, string patient, string slot, string helper, double factor,
            Action<MedicalTissueExchange> returnTissue, out CareSupplyTrip trip, out EscortWorker traveler)
        {
            if (stage.IndividualInput == null && stage.IndividualOutput == null)
                return TryRestore(workforce, stage.RequiredItemId, stage.RequiredItemCount, row, helper, out trip, out traveler);
            trip = null; traveler = null;
            if (row.preparingHands) return false;
            if (!workforce.TryGet(helper, out _) || !bank.TryResume(stage, patient, slot, helper, row.tissue, out var exchange, factor)) return false;
            IMedicalSupply supply = null;
            var stand = new CellCoord(row.pickupX, row.pickupY);
            bool valid = stage.IndividualOutput != null ? !row.collected && string.IsNullOrEmpty(row.stock) :
                instances.TryRead(row.tissue, out var view) && (row.collected ?
                    string.IsNullOrEmpty(row.stock) && view.Container == IndividualContainerKey.Character(helper) :
                    workforce.TryGetSupply(row.stock, out supply) && view.Container == IndividualContainerKey.Facility(supply.Id) && workforce.ContainsCell(stand) && IsApproach(supply, stand));
            if (!valid || !workforce.TryRestoreMedicalTravel(helper, out traveler)) { exchange.Release(); return false; }
            trip = new CareSupplyTrip(null, 0, supply, stand, default, row.collected)
            { Tissue = exchange, instances = instances, returnTissue = returnTissue };
            return true;
        }

        internal static bool TryRestore(MedicalWorkforce workforce, string item, SavedFieldAid row,
            string helper, out CareSupplyTrip trip, out EscortWorker traveler) =>
            TryRestore(workforce, item, 1, row, helper, out trip, out traveler);

        internal static bool TryRestore(MedicalWorkforce workforce, string item, int count, SavedFieldAid row,
            string helper, out CareSupplyTrip trip, out EscortWorker traveler)
        {
            trip = null; traveler = null;
            if (helper == null || !workforce.TryGet(helper, out var worker) || row.preparingHands && (!row.collected || string.IsNullOrEmpty(row.procedure))) return false;
            IMedicalSupply source = null;
            PickupReservation claim = default;
            var pickup = new CellCoord(row.pickupX, row.pickupY);
            if (row.collected)
            {
                if (item == null || !string.IsNullOrEmpty(row.stock) || !(row.preparingHands ? worker.HasRetainedMedicalCargo(item, count) : worker.CanResumeClinicalWork(item, count))) return false;
            }
            else if (item != null)
            {
                if (!workforce.TryGetSupply(row.stock, out source) || !workforce.ContainsCell(pickup)) return false;
                if (count <= 0 || !IsApproach(source, pickup) || !source.TryReserve(helper, item, count, out claim)) return false;
            }
            else if (!string.IsNullOrEmpty(row.stock)) return false;
            if (!row.preparingHands && !workforce.TryRestoreMedicalTravel(helper, out traveler,
                    row.collected ? MedicalTravelRole.CaregiverWithCargo : MedicalTravelRole.Caregiver))
            { claim.Release(); return false; }
            trip = new CareSupplyTrip(item, count, source, pickup, claim, row.collected) { PreparingHands = row.preparingHands };
            return true;
        }

        private static bool IsApproach(IMedicalSupply source, CellCoord cell)
        {
            for (int i = 0; i < source.Area.StandCount; i++)
                if (source.Area.Stand(i) == cell) return true;
            return false;
        }
    }
}
