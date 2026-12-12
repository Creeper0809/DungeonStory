using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Hauling;
using DungeonStory.World.Medicine;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    [Serializable]
    public struct SavedWardStop
    {
        public string patient, item;
        public bool householdCare;
    }

    [Serializable]
    public sealed class SavedWardDelivery
    {
        public string caregiver;
        public SavedWardStop[] stops;
        // Through v36 all patients on a trip received the same item.
        public string item;
        public string[] patients;
    }

    public sealed partial class MedicalOperations
    {
        private readonly List<WardDelivery> wardDeliveries = new();

        // Once collected, the worker owns the cargo and the route owns the outstanding servings.
        // A patient may leave without cancelling another patient's delivery.
        private sealed class WardDelivery
        {
            internal readonly EscortWorker Carrier;
            internal readonly IMedicalWorker Worker;
            internal readonly List<WardStop> Stops = new();

            internal WardDelivery(IMedicalWorker worker, EscortWorker carrier)
            { Worker = worker; Carrier = carrier; }

            internal void Add(CareRecipient patient, string item)
            {
                Stops.Add(new WardStop(patient, item));
                patient.Delivery = this;
            }

            internal void Remove(CareRecipient patient)
            {
                for (int i = 0; i < Stops.Count; i++)
                    if (Stops[i].Patient == patient) { RemoveAt(i); return; }
            }

            internal void RemoveAt(int index)
            {
                Stops[index].Patient.Delivery = null;
                Stops.RemoveAt(index);
            }
        }

        private readonly struct WardStop
        {
            internal readonly CareRecipient Patient;
            internal readonly string Item;

            internal WardStop(CareRecipient patient, string item)
            { Patient = patient; Item = item; }
        }

        private void BeginWardDelivery(CareRecipient first, IMedicalSupply source)
        {
            if (!workforce.TryGet(first.Helper, out var worker))
                throw new InvalidOperationException("Missing caregiver for a collected serving.");
            var route = new WardDelivery(worker, first.Traveler);
            route.Add(first, first.SupplyTrip.Item);
            first.SupplyTrip = null;
            first.Helper = null;
            first.Traveler = null;
            wardDeliveries.Add(route);

            if (source == null || careRecipients.Count < 2) return;
            var stock = source.Inventory;
            bool canLoad = false;
            for (int i = 0; i < stock.StackCount; i++)
            {
                var stack = stock.GetStack(i);
                if (stack.Available > 0 && worker.FreeCarryUnits(stack.Item) > 0) { canLoad = true; break; }
            }
            if (!canLoad) return;
            var outward = workforce.Navigation.FindPath(worker.Cell, first.Patient.Cell, worker.Policy);
            if (outward.Status != PathStatus.Success) return;
            var candidates = new BedsideStops(this, route, source);
            HaulPlanner.FillNearby<IMedicalWorker, BedsideStops, BedsideIntakePriority>(worker, first.Patient.Cell, outward.Cost,
                careRecipients.Count - 1, ref candidates);
        }

        private readonly struct BedsideStops : INearbyHaulStops<BedsideIntakePriority>
        {
            private readonly MedicalOperations medicine;
            private readonly WardDelivery route;
            private readonly IMedicalSupply source;
            internal BedsideStops(MedicalOperations medicine, WardDelivery route, IMedicalSupply source)
            { this.medicine = medicine; this.route = route; this.source = source; }

            public void Inspect(CellCoord stand, ref NearbyHaulChoice<BedsideIntakePriority> choice)
            {
                var stock = source.Inventory;
                foreach (var row in medicine.careRecipients)
                {
                    if (row.Patient.Cell != stand || !medicine.CanAssignIntake(row) || !medicine.CanCareFor(row, route.Worker.Id)) continue;
                    for (int i = 0; i < stock.StackCount; i++)
                    {
                        var stack = stock.GetStack(i);
                        if (stack.Available < 1 || route.Worker.FreeCarryUnits(stack.Item) < 1 ||
                            !medicine.bedsideIntake.TryAssessBedsideIntake(row.Patient.Id, stack.Item, medicine.matchesItem, out double urgency))
                            continue;
                        choice.Offer(row.Patient.Id, stack.Item, 1, new BedsideIntakePriority(row.Patient.Id, stack.Item, urgency));
                    }
                }
            }

            public bool TryTake(string id, string item, int units)
            {
                if (!source.TryReserve(route.Carrier.Id, item, units, out var claim)) return false;
                try
                {
                    if (!route.Worker.CollectAdditionalCareMaterial(route.Carrier, item, claim)) return false;
                    route.Add(medicine.FindCareRecipient(id), item);
                    return true;
                }
                finally { claim.Release(); }
            }
        }

        private void AdvanceWardDeliveries(double seconds)
        {
            for (int i = wardDeliveries.Count - 1; i >= 0; i--)
            {
                var route = wardDeliveries[i];
                bool mobile = actors.TryFind(route.Carrier.Id, out var caregiver) && !caregiver.IsDowned;
                for (int j = route.Stops.Count - 1; j >= 0; j--)
                {
                    var patient = route.Stops[j].Patient;
                    if (!mobile || !CanCareFor(patient, route.Worker.Id) || !CanTakeIntake(patient) || Occupies(patient.Patient.Id))
                        route.RemoveAt(j);
                }
                if (route.Stops.Count != 0)
                {
                    var next = route.Stops[0];
                    var patient = next.Patient;
                    double remaining = seconds;
                    var result = route.Carrier.MoveTo(patient.Patient.Cell, ref remaining);
                    if (result == MovementResult.Moving) continue;
                    if (result == MovementResult.Arrived) FinishBedsideIntake(patient, route, next.Item);
                    route.RemoveAt(0);
                }
                if (route.Stops.Count != 0) continue;
                FinishDelivery(route, i);
            }
        }

        // A cancelled last stop frees the carrier now, before another task can return the cargo.
        private void FinishDelivery(WardDelivery route, int index = -1)
        {
            route.Carrier.Release();
            wardDeliveries.RemoveAt(index >= 0 ? index : wardDeliveries.IndexOf(route));
        }

        private SavedWardDelivery[] CaptureWardDeliveries()
        {
            if (wardDeliveries.Count == 0) return Array.Empty<SavedWardDelivery>();
            var rows = new SavedWardDelivery[wardDeliveries.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var route = wardDeliveries[i];
                var stops = new SavedWardStop[route.Stops.Count];
                for (int j = 0; j < stops.Length; j++)
                {
                    var stop = route.Stops[j];
                    stops[j] = new SavedWardStop { patient = stop.Patient.Patient.Id, item = stop.Item, householdCare = stop.Patient is ChildCare };
                }
                rows[i] = new SavedWardDelivery { caregiver = route.Carrier.Id, stops = stops };
            }
            return rows;
        }

        private void RestoreWardDeliveries(SavedWardDelivery[] rows, int version)
        {
            if (rows == null) return;
            foreach (var row in rows)
            {
                int count = version < 37 ? row?.patients?.Length ?? 0 : row?.stops?.Length ?? 0;
                if (count == 0 || string.IsNullOrWhiteSpace(row.caregiver) ||
                    !workforce.TryGet(row.caregiver, out var worker) ||
                    !workforce.TryRestoreMedicalTravel(row.caregiver, out var carrier, MedicalTravelRole.CaregiverWithCargo))
                    throw new ArgumentException("Invalid saved ward delivery or caregiver.");
                var route = new WardDelivery(worker, carrier);
                var required = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    var stop = version < 37 ? new SavedWardStop { patient = row.patients[i], item = row.item } : row.stops[i];
                    CareRecipient patient = null;
                    if (!string.IsNullOrEmpty(stop.patient))
                    {
                        if (stop.householdCare) { children.TryGetValue(stop.patient, out var child); patient = child; }
                        else { byPatient.TryGetValue(stop.patient, out var rescueRow); patient = rescueRow; }
                    }
                    if (string.IsNullOrEmpty(stop.patient) || string.IsNullOrEmpty(stop.item) ||
                        patient == null || (patient is Rescue rescue ? !rescue.Admitted : !CanTakeIntake(patient)) || !CanCareFor(patient, row.caregiver) ||
                        patient.SupplyTrip != null || patient.Traveler != null || patient.Delivery != null || stop.patient == row.caregiver)
                        throw new ArgumentException("Invalid or duplicate ward delivery recipient: " + stop.patient);
                    required.TryGetValue(stop.item, out int previous);
                    if (!worker.HasCarriedCareUnits(stop.item, previous + 1))
                        throw new ArgumentException("Missing caregiver cargo for " + stop.item);
                    required[stop.item] = previous + 1;
                    route.Add(patient, stop.item);
                }
                wardDeliveries.Add(route);
            }
        }
    }
}
