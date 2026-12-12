using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    [Serializable] public sealed class SavedChildCare
    {
        public string child, caregiver, restActivity, restService, restSupply;
        public double elapsed;
        public SavedFieldAid pickup;
        public bool evacuating, carrying;
        public SavedCell refuge;
    }

    public sealed partial class MedicalOperations
    {
        private abstract class CareRecipient
        {
            internal WorldActor Patient;
            internal string Helper;
            internal EscortWorker Traveler;
            internal CareSupplyTrip SupplyTrip;
            internal WardDelivery Delivery;
        }

        private sealed class ChildCare : CareRecipient
        {
            internal string RestActivity, RestService, RestSupply;
            internal double Elapsed, EvacuationRetry;
            internal bool Evacuating;
            internal CellCoord Refuge;
            internal ResidentRescueCarry Carry;
        }

        private readonly List<CareRecipient> careRecipients = new();
        private readonly Dictionary<string, ChildCare> children = new(StringComparer.Ordinal);
        private long dependentRevision = -1;

        private void SyncChildren()
        {
            if (dependentRevision == bedsideIntake.DependentRevision) return;
            var current = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bedsideIntake.DependentCount; i++)
            {
                string id = bedsideIntake.DependentAt(i);
                current.Add(id);
                if (children.ContainsKey(id)) continue;
                if (!actors.TryFind(id, out var child)) throw new InvalidOperationException("Missing dependent " + id);
                var row = new ChildCare { Patient = child };
                children.Add(id, row);
                careRecipients.Add(row);
            }
            for (int i = careRecipients.Count - 1; i >= 0; i--)
                if (careRecipients[i] is ChildCare row && !current.Contains(row.Patient.Id))
                {
                    row.Delivery?.Remove(row);
                    EndChildTask(row);
                    ReleaseEvacuation(row);
                    children.Remove(row.Patient.Id);
                    careRecipients.RemoveAt(i);
                }
            dependentRevision = bedsideIntake.DependentRevision;
        }

        private CareRecipient FindCareRecipient(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (byPatient.TryGetValue(id, out var patient)) return patient;
            return children.TryGetValue(id, out var child) ? child : null;
        }

        public bool TryReadChildcare(string child, out string caregiver, out string task)
        {
            caregiver = task = null;
            if (child == null || !children.TryGetValue(child, out var row)) return false;
            caregiver = row.Delivery?.Carrier.Id ?? row.Helper;
            if (caregiver == null) return false;
            task = row.Carry != null ? (row.Carry.Carrying ? "carrying-to-refuge" : "approaching-refuge") :
                row.RestActivity == null ? "feeding" : "soothing";
            if (row.RestService != null)
                task = row.RestSupply != null ? "carrying-to-bed" : "soothing";
            return true;
        }

        private static bool NeedsHelp(CareRecipient row, ResidentAutonomy action) =>
            (row.Patient.Autonomy & (ResidentAutonomy.Move | action)) != (ResidentAutonomy.Move | action);
        private bool CanHelpChild(CareRecipient row) => !row.Patient.IsDowned &&
            !Occupies(row.Patient.Id) && !byPatient.ContainsKey(row.Patient.Id);
        private bool CanCareFor(CareRecipient row, string caregiver) =>
            !(row is ChildCare) || bedsideIntake.CanGuard(row.Patient.Id, caregiver);

        private void TryDispatchRest(ChildCare row)
        {
            if (row.Evacuating || row.Traveler != null || row.Carry != null || row.Delivery != null || !NeedsHelp(row, ResidentAutonomy.Sleep) || !CanHelpChild(row)) return;
            string child = row.Patient.Id;
            AssignWorker(row, worker =>
            {
                if (!bedsideIntake.TryBookAssistedRest(child, place =>
                {
                    var path = workforce.Navigation.FindPath(row.Patient.Cell, place.Cell, worker.Policy);
                    return path.Status == PathStatus.Success ? path.Cost : (long?)null;
                }, out var activity, out var service, out var supply)) return false;

                bool reserved = service.Id == null
                    ? workforce.TryReserveMedicalTravel(worker.Id, row.Patient.Cell, out row.Traveler)
                    : workforce.TryCarryToRefuge(worker.Id, child, cell => cell == service.Cell,
                        bedsideIntake.InterruptForFamilyEvacuation, out _, out row.Carry);
                if (!reserved)
                {
                    if (service.Id != null) bedsideIntake.EndRestAtService(child, service.Id);
                    return false;
                }
                row.RestActivity = activity;
                row.RestService = service.Id;
                row.RestSupply = supply;
                return true;
            });
        }

        private void AdvanceFeedingPickup(CareRecipient row, double seconds)
        {
            var trip = row.SupplyTrip;
            if (CanTakeIntake(row) && CanCareFor(row, row.Helper) &&
                actors.TryFind(row.Helper, out var guardian) && !guardian.IsDowned && trip.PickupCell is { } pickup)
            {
                var result = row.Traveler.MoveTo(pickup, ref seconds);
                if (result == MovementResult.Moving) return;
                var source = trip.PickupSource;
                if (result == MovementResult.Arrived && trip.Collect(workforce, row.Traveler))
                { BeginWardDelivery(row, source); return; }
            }
            ReleaseCareJourney(row);
        }

        private static void ReleaseCareJourney(CareRecipient row)
        {
            row.SupplyTrip?.Release();
            row.SupplyTrip = null;
            row.Traveler?.Release();
            row.Traveler = null;
            row.Helper = null;
        }

        private void AdvanceChildCare(ChildCare row, double seconds)
        {
            if (row.Evacuating || row.Traveler == null && row.Carry == null) return;
            if (row.SupplyTrip != null) { AdvanceFeedingPickup(row, seconds); return; }
            if (!NeedsHelp(row, ResidentAutonomy.Sleep) || !CanHelpChild(row) || !CanCareFor(row, row.Helper) ||
                !actors.TryFind(row.Helper, out var guardian) || guardian.IsDowned)
            { EndChildTask(row); return; }
            if (row.RestService != null && !bedsideIntake.IsRestPlaceSafe(row.RestService))
            { EndChildTask(row); return; }
            MovementResult move;
            if (row.Carry != null)
            {
                if (!bedsideIntake.TryReadAssistedRestPlace(row.RestService, out var bed))
                { EndChildTask(row); return; }
                move = row.Carry.Advance(bed.Cell, ref seconds);
            }
            else move = row.Traveler.MoveTo(row.Patient.Cell, ref seconds);
            if (move == MovementResult.Moving) return;
            if (move == MovementResult.Arrived && row.Carry != null)
            {
                row.Traveler = row.Carry.FinishTransport();
                row.Carry = null;
            }
            if (move == MovementResult.Arrived &&
                bedsideIntake.TryAttendRest(row.Patient.Id, row.RestActivity, row.RestService, ref row.RestSupply, seconds, ref row.Elapsed, out bool finished))
            {
                if (!finished) return;
                record(row.Patient.Id, "보호자 재우기 · " + row.Helper, row.Patient.Cell);
                record(row.Helper, "보호자 재우기 · " + row.Patient.Id, guardian.Cell);
            }
            EndChildTask(row);
        }

        private void EndChildTask(ChildCare row)
        {
            if (row.RestActivity != null) bedsideIntake.EndAttendedRest(row.Patient.Id);
            if (row.RestService != null)
            {
                bedsideIntake.EndRestAtService(row.Patient.Id, row.RestService);
                row.Carry?.Release();
                row.Carry = null;
            }
            ReleaseCareJourney(row);
            row.RestActivity = row.RestService = row.RestSupply = null;
            row.Elapsed = 0;
        }

        private SavedChildCare[] CaptureChildCare()
        {
            List<SavedChildCare> rows = null;
            foreach (var child in children.Values)
                if (child.Traveler != null || child.Carry != null || child.Evacuating)
                    (rows ??= new()).Add(new SavedChildCare { child = child.Patient.Id, caregiver = child.Helper,
                        evacuating = child.Evacuating, carrying = child.Carry?.Carrying == true,
                        refuge = new SavedCell(child.Refuge), restActivity = child.RestActivity, elapsed = child.Elapsed,
                        restService = child.RestService, restSupply = child.RestSupply, pickup = child.SupplyTrip?.Capture(null, null) });
            return rows?.ToArray();
        }

        private void RestoreChildCare(SavedChildCare[] rows)
        {
            foreach (var saved in rows ?? Array.Empty<SavedChildCare>())
            {
                if (saved == null || string.IsNullOrEmpty(saved.child) || !children.TryGetValue(saved.child, out var child) ||
                    child.Traveler != null || child.Carry != null || child.Evacuating ||
                    ((!saved.evacuating || !string.IsNullOrEmpty(saved.caregiver)) && !CanCareFor(child, saved.caregiver)) ||
                    !double.IsFinite(saved.elapsed) || saved.elapsed < 0 || !CanHelpChild(child))
                    throw new ArgumentException("Invalid saved childcare recipient or guardian.");
                child.Helper = saved.caregiver;
                if (saved.evacuating)
                {
                    if ((child.Patient.Autonomy & ResidentAutonomy.Move) != 0 || saved.pickup?.HasPayload == true ||
                        !string.IsNullOrEmpty(saved.restActivity) || !string.IsNullOrEmpty(saved.restService) || !string.IsNullOrEmpty(saved.restSupply) || saved.elapsed != 0)
                        throw new ArgumentException("Invalid household evacuation state.");
                    child.Evacuating = true;
                    child.Refuge = saved.refuge.Coordinate;
                    if (string.IsNullOrEmpty(child.Helper))
                    {
                        child.Helper = null;
                        if (saved.carrying) throw new ArgumentException("Missing carrying guardian.");
                    }
                    else if (!workforce.ContainsCell(child.Refuge) || !workforce.TryRestoreRescue(child.Helper, saved.child,
                        saved.carrying, out child.Carry, allowHeldCargo: true))
                        throw new ArgumentException("Invalid saved evacuation journey.");
                }
                else if (!string.IsNullOrEmpty(saved.restService))
                {
                    bool arrived = string.IsNullOrEmpty(saved.restSupply);
                    if (!NeedsHelp(child, ResidentAutonomy.Sleep) || saved.pickup?.HasPayload == true ||
                        !bedsideIntake.TryReadAssistedRestPlace(saved.restService, out var bed) ||
                        (arrived ? child.Patient.Cell != bed.Cell || saved.carrying : saved.elapsed != 0) ||
                        !bedsideIntake.RestoreAssistedRest(saved.child, saved.restActivity, saved.restService, arrived ? null : saved.restSupply, arrived) ||
                        !(arrived ? workforce.TryRestoreMedicalTravel(child.Helper, out child.Traveler) && child.Traveler.Cell == bed.Cell
                            : workforce.TryRestoreRescue(child.Helper, saved.child, saved.carrying, out child.Carry)))
                        throw new ArgumentException("Invalid saved assisted sleep booking.");
                    child.RestActivity = saved.restActivity;
                    child.RestService = saved.restService;
                    child.RestSupply = arrived ? null : saved.restSupply;
                    child.Elapsed = saved.elapsed;
                    if (arrived && !bedsideIntake.TryAttendRest(saved.child, child.RestActivity, child.RestService, ref child.RestSupply, 0, ref child.Elapsed, out _, restoring: true))
                        throw new ArgumentException("Invalid saved assisted sleep progress.");
                }
                else if (saved.carrying || !string.IsNullOrEmpty(saved.restSupply)) throw new ArgumentException("Unexpected carried child or rest supply.");
                else if (saved.pickup?.HasPayload == true)
                {
                    var item = saved.pickup.intakeItem;
                    if (string.IsNullOrEmpty(item) || !string.IsNullOrEmpty(saved.restActivity) || saved.elapsed != 0 ||
                        !CanTakeIntake(child) || !string.IsNullOrEmpty(saved.pickup.procedure) || saved.pickup.collected ||
                        !CareSupplyTrip.TryRestore(workforce, item, saved.pickup, child.Helper, out child.SupplyTrip, out child.Traveler))
                        throw new ArgumentException("Invalid saved childcare food pickup.");
                }
                else
                {
                    if (string.IsNullOrEmpty(saved.restActivity) || !NeedsHelp(child, ResidentAutonomy.Sleep) ||
                        !workforce.TryRestoreMedicalTravel(child.Helper, out child.Traveler))
                        throw new ArgumentException("Invalid saved guardian rest assignment.");
                    child.RestActivity = saved.restActivity;
                    child.Elapsed = saved.elapsed;
                    if (child.Elapsed > 0 && (child.Traveler.Cell != child.Patient.Cell ||
                        !bedsideIntake.TryAttendRest(child.Patient.Id, child.RestActivity, null, ref child.RestSupply, 0, ref child.Elapsed, out _, restoring: true)))
                        throw new ArgumentException("Invalid saved attended rest progress.");
                }
            }
        }
    }
}
