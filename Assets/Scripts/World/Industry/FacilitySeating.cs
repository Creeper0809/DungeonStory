using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Industry
{
    // Residents and visitors identify themselves by stable actor ID. Only the seat owner may use or release it.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(TryReserve), nameof(TryOccupy),
        "DungeonStory.World.Residents.IResidentServices." + nameof(IResidentServices.TrySwitchVisit),
        "DungeonStory.World.Residents.IResidentServices." + nameof(IResidentServices.TryBook),
        "DungeonStory.World.Residents.IResidentServices." + nameof(IResidentServices.TryBeginUse),
        "DungeonStory.World.Residents.IResidentServices." + nameof(IResidentServices.ReadLocations),
        "DungeonStory.World.Residents.IResidentServices." + nameof(IResidentServices.TryOffer),
        "DungeonStory.World.Residents.IResidentServices." + nameof(IResidentServices.EndVisit))]
    internal sealed class FacilitySeating : IResidentServices
    {
        private readonly IReadOnlyList<FacilityNode> nodes;
        private readonly IReadOnlyDictionary<string, FacilityNode> byId;
        private readonly Func<long> layoutRevision, availabilityRevision;
        private readonly Func<string, string, bool> matches;
        private readonly Dictionary<string, FacilityNode> owners = new Dictionary<string, FacilityNode>(StringComparer.Ordinal);
        private readonly Dictionary<string, StockReservation?> visits = new Dictionary<string, StockReservation?>(StringComparer.Ordinal);
        private readonly HashSet<string> completedUses = new(StringComparer.Ordinal);
        private readonly HashSet<string> restaurantSeats = new(StringComparer.Ordinal);
        private readonly HashSet<string> medicalPatients = new(StringComparer.Ordinal);

        private string switchingActor;
        private Action<string, IReadOnlyList<FoodExposureDose>> consumedFood;
        internal void BindFoodConsumption(Action<string, IReadOnlyList<FoodExposureDose>> consume)
        { if (consumedFood != null || consume == null) throw new InvalidOperationException("Service food safety already bound or missing."); consumedFood = consume; }
        private FacilityNode retainedSeat;

        internal FacilitySeating(IReadOnlyList<FacilityNode> nodes, IReadOnlyDictionary<string, FacilityNode> byId,
            Func<long> layoutRevision, Func<long> availabilityRevision, Func<string, string, bool> matches)
        {
            this.nodes = nodes;
            this.byId = byId;
            this.layoutRevision = layoutRevision;
            this.availabilityRevision = availabilityRevision;
            this.matches = matches;
        }

        long IResidentServices.LayoutRevision => layoutRevision();
        long IResidentServices.AvailabilityRevision => availabilityRevision();
        string IResidentServices.SeatHolder(string location, int slot) => byId[location].SeatHolder(slot);
        bool IResidentServices.HoldsSeat(string actor) => actor != null && owners.TryGetValue(actor, out var node) && node.Operational;
        bool IResidentServices.IsDiningLocation(string location) => location != null && byId.TryGetValue(location,out var node) &&
            node.Operational && node.Definition.IsDiningTable;

        bool IResidentServices.TryHoldSeat(string location, string actor)
        {
            if (actor == null || location == null || !byId.TryGetValue(location, out var node) || !node.Operational ||
                node.Definition.Seats <= 0 || medicalPatients.Contains(actor) || restaurantSeats.Contains(actor)) return false;
            if (visits.TryGetValue(actor, out var claim)) return claim == null && Owns(location, actor, out _);
            // This is occupancy only: it neither opens a tap nor grants a second service completion.
            if (owners.ContainsKey(actor) ? !Owns(location, actor, out _) : !TryReserve(node, actor, out _)) return false;
            visits.Add(actor, null);
            return true;
        }

        bool IResidentServices.TryReadSeatPosition(string location, string actor, out DungeonStory.World.Spatial.CellCoord cell, out float offsetX)
        {
            cell = default; offsetX = 0;
            return Owns(location, actor, out var node) && node.Operational &&
                node.Definition.TryReadSeatPosition(node.Cell, node.Rotation, node.FindSeat(actor), out cell, out offsetX);
        }

        bool IResidentServices.TrySwitchVisit(string actor, Func<bool> tryStartReplacement)
        {
            if (actor == null || tryStartReplacement == null || switchingActor != null ||
                !owners.TryGetValue(actor, out var previous)) return false;
            bool ordinary = visits.TryGetValue(actor, out var claim);
            bool completed = completedUses.Remove(actor);
            if (!ordinary && !restaurantSeats.Contains(actor)) return false;

            // Keep the original seat and portion held until the replacement care commits.
            // Natural intake and field care can succeed without claiming another seat.
            switchingActor = actor;
            retainedSeat = previous;
            owners.Remove(actor);
            if (ordinary) visits.Remove(actor);
            else restaurantSeats.Remove(actor);
            bool started = false;
            try
            {
                started = tryStartReplacement();
                return started;
            }
            finally
            {
                switchingActor = null;
                retainedSeat = null;
                if (started)
                {
                    claim?.Release();
                    previous.TryVacateSeat(actor);
                }
                else
                {
                    if (owners.Remove(actor, out var tentative))
                    {
                        if (visits.Remove(actor, out var portion)) portion?.Release();
                        completedUses.Remove(actor);
                        restaurantSeats.Remove(actor);
                        tentative.TryVacateSeat(actor);
                    }
                    owners.Add(actor, previous);
                    if (ordinary) visits.Add(actor, claim);
                    else restaurantSeats.Add(actor);
                    if (completed) completedUses.Add(actor);
                }
            }
        }

        void IResidentServices.ReadLocations(string facilityTag, List<ServiceLocation> result)
        {
            result.Clear();
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                var definition = node.Definition;
                if (node.Operational && MatchesService(definition, facilityTag) && (facilityTag != null || definition.Capacity > 0))
                    result.Add(new ServiceLocation(node.Id, node.Cell, definition.Seats));
            }
        }

        bool IResidentServices.TryOffer(string tableId, ResidentServiceRequest request, out string item)
        {
            item = null;
            if (tableId == null || !byId.TryGetValue(tableId, out var table) || !table.Operational ||
                table.OccupiedSeats >= table.Definition.Seats) return false;
            if (!CanStartService(table, request)) return false;
            if (table.Definition.ServiceResources?.UsesFluid == true) return AcceptsServiceFluid(table, request);
            if (request.ItemTag == null) return true;
            item = table.FindAvailableItem(request.ItemTag, (candidate, tag) => request.AllowsItem(candidate) && matches(candidate, tag));
            return item != null;
        }

        bool IResidentServices.TryBook(string tableId, string actor, ResidentServiceRequest request, string item, bool restoring, bool resumingUse)
        {
            if (tableId == null || !byId.TryGetValue(tableId, out var table) || !table.Operational || visits.ContainsKey(actor) || medicalPatients.Contains(actor)) return false;
            if (resumingUse && (!restoring || request.ItemTag != null && table.Definition.ServiceResources?.UsesFluid != true)) return false;
            if (!CanStartService(table, request, resumingUse, restoring)) return false;
            if (request.ItemTag == null || table.Definition.ServiceResources?.UsesFluid == true)
            {
                if (table.Definition.ServiceResources?.UsesFluid == true && !AcceptsServiceFluid(table, request)) return false;
                if (item != null) return false;
                if (restoring ? !Owns(table.Id, actor, out _) : owners.ContainsKey(actor) || !TryReserve(table, actor, out _)) return false;
                visits.Add(actor, null);
                if (resumingUse) table.OpenServiceTap(actor);
                return true;
            }
            if (string.IsNullOrEmpty(item) || !request.AllowsItem(item) || !matches(item, request.ItemTag)) return false;
            if (restoring ? !Owns(table.Id, actor, out _) : owners.ContainsKey(actor) || !TryReserve(table, actor, out _)) return false;
            if (!table.ReservePortion(actor, item, out var claim))
            {
                if (!restoring) TryRelease(table.Id, actor);
                return false;
            }
            visits.Add(actor, claim);
            return true;
        }

        private static bool MatchesService(FacilityDefinition definition, string facilityTag) =>
            !definition.IsRestaurantKitchen && definition.Seats > 0 && definition.ServiceTag == facilityTag;

        private bool AcceptsServiceFluid(FacilityNode table, ResidentServiceRequest request)
        {
            string fluid = table.Definition.ServiceResources.Fluid;
            return request.AllowsItem(fluid) && (request.ItemTag == null || matches(fluid, request.ItemTag));
        }

        private static bool CanStartService(FacilityNode table, ResidentServiceRequest request, bool resumingUse = false, bool restoring = false) =>
            MatchesService(table.Definition, request.FacilityTag) &&
            (restoring || table.CanCompleteServiceResources()) &&
            (table.Definition.ServiceResources != null || request.ItemTag != null || request.FacilityTag != null &&
                (resumingUse || table.Definition.FindInteraction(FacilityInteractionKind.Tap) == null));

        bool IResidentServices.TryBeginUse(string tableId, string actor)
        {
            if (!Owns(tableId, actor, out var table) || !table.Operational || !visits.TryGetValue(actor, out var claim)) return false;
            if (completedUses.Contains(actor) || claim.HasValue && !claim.Value.Consume()) return false;
            visits[actor] = null;
            table.OpenServiceTap(actor);
            return true;
        }

        bool IResidentServices.EndVisit(string tableId, string actor, bool consume)
        {
            if (!Owns(tableId, actor, out _)) return false;
            if (!visits.TryGetValue(actor, out var claim)) return false;
            var exposures = consume ? claim?.ReadFoodExposures() : null;
            if (consume && claim?.Consume() != true) return false;
            if (!consume) claim?.Release();
            visits.Remove(actor);
            completedUses.Remove(actor);
            if (exposures?.Count > 0) consumedFood?.Invoke(actor, exposures);
            return TryRelease(tableId, actor);
        }

        bool IResidentServices.DefersUseRecovery(string location) =>
            location != null && byId.TryGetValue(location, out var node) &&
                (node.Definition.ServiceDischarge != null || node.Definition.ServiceResources != null);

        bool IResidentServices.TryCompleteUse(string location, string actor)
        {
            if (!Owns(location, actor, out var table) || !visits.ContainsKey(actor) || completedUses.Contains(actor) || !table.TryCompleteServiceUse()) return false;
            completedUses.Add(actor);
            return true;
        }

        internal bool TryReserve(FacilityNode table, string actor, out int slot)
        {
            slot = -1;
            if (table == null || !table.Operational || string.IsNullOrWhiteSpace(actor) || medicalPatients.Contains(actor) ||
                actor == switchingActor && table == retainedSeat) return false;
            if (owners.TryGetValue(actor, out var existing))
            {
                if (existing != table) return false;
                slot = table.FindSeat(actor);
                return slot >= 0;
            }
            slot = table.FindSeat(null);
            return slot >= 0 && TryOccupy(table, slot, actor);
        }

        internal bool TryOccupy(FacilityNode table, int slot, string actor)
        {
            if (!table.Operational || string.IsNullOrWhiteSpace(actor) || owners.ContainsKey(actor) || !table.TryOccupySeat(slot, actor)) return false;
            owners.Add(actor, table);
            return true;
        }

        internal void ReleaseManualVisitorSeat(string actor)
        {
            if (owners.TryGetValue(actor, out var table)) TryRelease(table.Id, actor);
        }

        internal bool TryRelease(string tableId, string actor)
        {
            if (!Owns(tableId, actor, out var table) || visits.ContainsKey(actor) || restaurantSeats.Contains(actor) ||
                medicalPatients.Contains(actor) || !table.TryVacateSeat(actor)) return false;
            owners.Remove(actor);
            return true;
        }

        internal bool TryEat(string tableId, string actor, string item)
        {
            if (!Owns(tableId, actor, out var table) || !table.Operational || visits.ContainsKey(actor) ||
                restaurantSeats.Contains(actor) || medicalPatients.Contains(actor) || table.Definition.IsRestaurantKitchen) return false;
            foreach (string tag in table.Definition.MealTags)
                if (matches(item, tag)) return table.TryWithdraw(item, 1);
            return false;
        }

        internal bool BookDining(FacilityNode table, string actor, bool restoring)
        {
            if (!table.Operational || string.IsNullOrEmpty(actor) || !table.Definition.IsDiningTable || visits.ContainsKey(actor) || medicalPatients.Contains(actor)) return false;
            if (restoring ? !Owns(table.Id, actor, out _) : owners.ContainsKey(actor) || !TryReserve(table, actor, out _)) return false;
            return restaurantSeats.Add(actor);
        }

        internal void ReleaseDining(string table, string actor)
        {
            if (!Owns(table, actor, out _) || visits.ContainsKey(actor)) return;
            restaurantSeats.Remove(actor);
            TryRelease(table, actor);
        }

        internal bool BookMedicalBed(string id, string patient, bool restoring)
        {
            if (id == null || string.IsNullOrWhiteSpace(patient) || !byId.TryGetValue(id, out var bed) ||
                !bed.Operational || !bed.Definition.IsMedicalBed || medicalPatients.Contains(patient)) return false;
            if (restoring)
            {
                if (!Owns(id, patient, out _) || visits.ContainsKey(patient) || restaurantSeats.Contains(patient)) return false;
            }
            else if (owners.ContainsKey(patient) || !TryReserve(bed, patient, out _)) return false;
            medicalPatients.Add(patient);
            return true;
        }

        internal bool ReleaseMedicalBed(string id, string patient)
        {
            if (!Owns(id, patient, out var bed) || !medicalPatients.Contains(patient) || !bed.TryVacateSeat(patient))
                return false;
            medicalPatients.Remove(patient);
            owners.Remove(patient);
            return true;
        }

        private bool Owns(string id, string actor, out FacilityNode table)
        {
            table = null;
            return actor != null && owners.TryGetValue(actor, out table) && table.Id == id;
        }
    }
}

