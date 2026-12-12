using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Medicine;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public enum RescuePhase { Waiting, Approaching, Carrying, WalkingToBed, InBed }

    public readonly struct RescueView
    {
        public string BedId { get; }
        public string RescuerId { get; }
        public RescuePhase Phase { get; }
        internal RescueView(string bed, string rescuer, RescuePhase phase)
        { BedId = bed; RescuerId = rescuer; Phase = phase; }
    }

    [Serializable] public sealed class SavedRescue
    {
        public string patient, bed, helper;
        public RescuePhase phase;
        public SavedFieldAid aid;
        public string requestedProcedure, requestedSlot;
        public SavedMedicalTissueSelection[] tissueSelections;
        public int stage;
    }

    public sealed partial class MedicalOperations
    {
        // Physiology raises a transition. Only active patients take part in triage.
        private sealed class Rescue : CareRecipient
        {
            internal BodyVitals Vitals;
            internal MedicalBed? Bed;
            internal CellCoord BedCell => Bed.Value.Cell;
            internal ResidentRescueCarry Carry;
            internal MedicalProcedure Treatment;
            internal string Slot;
            internal MedicalProcedure RequestedProcedure;
            internal string RequestedSlot;
            internal MedicalTissueSelection[] TissueSelections;
            internal int Stage;
            internal bool SelfWalking, Admitted, ReviewBedsideProcedure;
            internal double Retry;
            internal RescuePhase Phase => Admitted ? RescuePhase.InBed : SelfWalking ? RescuePhase.WalkingToBed :
                Carry == null ? RescuePhase.Waiting : Carry.Carrying ? RescuePhase.Carrying : RescuePhase.Approaching;
        }

        private readonly FacilityCareAccess facilities;
        private readonly List<string> collapsed = new();
        private readonly List<Rescue> patients = new();
        private readonly Dictionary<string, Rescue> byPatient = new(StringComparer.Ordinal);

        private void OnCollapse(string id) => collapsed.Add(id);
        private bool PatientAvailable(string id) =>
            byPatient.TryGetValue(id, out var rescue) && rescue.Bed != null || bedsideIntake.CanReceiveTreatment(id);

        public bool TryReadRescue(string patientId, out RescueView view)
        {
            view = default;
            if (patients.Count == 0 || patientId == null || !byPatient.TryGetValue(patientId, out var row)) return false;
            view = new RescueView(row.Bed?.Id, row.Delivery?.Carrier.Id ?? row.Helper, row.Phase);
            return true;
        }

        public void ReleaseLocalCareForDeparture(string patientId)
        {
            if(patientId==null)throw new ArgumentNullException(nameof(patientId));
            if(changing)throw new InvalidOperationException("Cannot depart during a medical command.");
            collapsed.RemoveAll(id=>id==patientId);
            if(occupied.TryGetValue(patientId,out var order))End(order, TreatmentResult.Interrupted, "현지 이탈로 중단");
            if(byPatient.TryGetValue(patientId,out var rescue))
            {
                ClearRequestedCare(rescue,"현지 이탈로 중단");
                var delivery=rescue.Delivery;
                EndRescue(rescue);patients.Remove(rescue);
                if(delivery!=null && delivery.Stops.Count==0)FinishDelivery(delivery);
            }
            if(children.TryGetValue(patientId,out var child))
            {
                var delivery=child.Delivery;
                child.Delivery?.Remove(child);EndChildTask(child);ReleaseEvacuation(child);
                children.Remove(patientId);careRecipients.Remove(child);
                if(delivery!=null && delivery.Stops.Count==0)FinishDelivery(delivery);
            }
        }

        private Rescue AddPatient(WorldActor patient)
        {
            var row = new Rescue { Patient = patient };
            byPatient.Add(patient.Id, row);
            patients.Add(row);
            careRecipients.Add(row);
            return row;
        }

        private static int CompareUrgency(Rescue a, Rescue b) =>
            MedicalTriage.ComparePatients(a.Vitals, a.Patient.Id, b.Vitals, b.Patient.Id);
        private static readonly Comparison<Rescue> UrgencyComparison = CompareUrgency;

        private void RefreshUnavailableBeds()
        {
            foreach (var row in patients)
            {
                if (row.Bed == null || facilities.TryReadMedicalBed(row.Bed.Value.Id, out _)) continue;
                string patient = row.Patient.Id;
                if (occupied.TryGetValue(patient, out var order) && order.Treatment.PatientId == patient)
                    End(order, TreatmentResult.Interrupted, "병상 사용 중단");
                var delivery = row.Delivery;
                delivery?.Remove(row);
                if (delivery != null && delivery.Stops.Count == 0) FinishDelivery(delivery);
                DropJourney(row);
                if (!facilities.ReleaseMedicalBed(row.Bed.Value.Id, patient))
                    throw new InvalidOperationException("Could not release unavailable medical bed " + row.Bed.Value.Id + " for " + patient + ".");
                bool admitted = row.Admitted;
                if (admitted) workforce.ReleaseMedicalRest(patient);
                row.Bed = null;
                row.Admitted = false;
                row.Retry = 0;
                if (admitted) record(patient, "병상 사용 중단 · 시설 파괴", row.Patient.Cell);
            }
        }

        internal void AdvanceRescue(double seconds)
        {
            RefreshUnavailableBeds();
            ReconcileExpiredSupplies();
            if (collapsed.Count != 0)
            {
                foreach (string id in collapsed)
                    if (!byPatient.ContainsKey(id) && workforce.ContainsWorker(id) &&
                        actors.TryFind(id, out var patient) && patient.IsDowned) AddPatient(patient);
                collapsed.Clear();
            }
            SyncChildren();
            if (careRecipients.Count == 0 && wardDeliveries.Count == 0) return;
            for (int i = patients.Count - 1; i >= 0; i--)
            {
                var row = patients[i];
                if (!workforce.ContainsWorker(row.Patient.Id) && !captiveAvailable(row.Patient.Id))
                {
                    if (occupied.TryGetValue(row.Patient.Id, out var active) && active.Treatment.PatientId == row.Patient.Id)
                        End(active, TreatmentResult.Interrupted, "구금 환자 상태 변경으로 중단");
                    ClearRequestedCare(row, "구금 환자 상태 변경으로 중단");
                    EndRescue(row); patients.RemoveAt(i); continue;
                }
                actors.Bodies.TryReadVitals(row.Patient.Id, out row.Vitals);
                if ((!row.Vitals.IsDowned || !workforce.ContainsWorker(row.Patient.Id)) && !Occupies(row.Patient.Id) && (row.Bed == null || row.Admitted) &&
                    row.RequestedProcedure == null && !(row.Admitted && NeedsBedsideTreatment(row.Patient.Id)))
                {
                    EndRescue(row);
                    patients.RemoveAt(i);
                }
            }
            foreach (var child in children.Values) AdvanceFamilyEvacuation(child, seconds);
            AdvanceWardDeliveries(seconds);
            if (patients.Count > 1) patients.Sort(UrgencyComparison);
            foreach (var row in patients) AdvancePatient(row, seconds);
            foreach (var row in children.Values) AdvanceChildCare(row, seconds);
            DispatchBedsideIntake(seconds);
            foreach (var row in patients)
                if (row.ReviewBedsideProcedure && row.Traveler == null && row.Delivery == null)
                    DispatchAid(row, bedsideOnly: true);
        }

        private void AdvancePatient(Rescue row, double seconds)
        {
            row.ReviewBedsideProcedure = false;
            string id = row.Patient.Id;
            if (Occupies(id))
            {
                if (row.SupplyTrip != null) DropJourney(row);
                return;
            }
            row.Retry = Math.Max(0, row.Retry - seconds);
            if (row.Carry != null)
            {
                var result = row.Carry.Advance(row.BedCell, ref seconds);
                if (result == MovementResult.Arrived) Admit(row);
                else if (result != MovementResult.Moving) DropJourney(row);
                return;
            }
            if (row.SupplyTrip?.PreparingHands == true)
            {
                if (row.Treatment == null || !actors.TryFind(row.Helper, out var clinician) || clinician.IsDowned ||
                    !CanCareFor(row, row.Helper) || !row.SupplyTrip.HasUsableSupply(workforce, row.Helper))
                { DropJourney(row); return; }
                if (prepareHands?.Invoke(row.Helper) == true) return;
                row.SupplyTrip.TryResumeAfterPreparation(workforce, row.Helper, out row.Traveler);
                return;
            }
            if (row.Traveler != null)
            {
                var trip = row.SupplyTrip;
                var treatment = row.Treatment;
                if (trip != null && treatment == null) { AdvanceFeedingPickup(row, seconds); return; }
                string slot = row.Slot;
                if (trip != null && (!actors.TryFind(row.Helper, out var responder) || responder.IsDowned ||
                    !(treatment != null ? IsStageApplicable(treatment, id, slot, row.Stage, trip.Tissue, requireCollected: false) : CanTakeIntake(row))))
                { DropJourney(row); return; }
                CellCoord goal = row.SelfWalking ? row.BedCell : trip?.PickupCell ?? row.Patient.Cell;
                var result = row.Traveler.MoveTo(goal, ref seconds);
                if (result == MovementResult.Moving) return;
                if (result != MovementResult.Arrived) { DropJourney(row); return; }
                if (row.SelfWalking) { Admit(row); return; }
                if (trip?.PickupCell != null)
                {
                    if (!trip.Collect(workforce, row.Traveler, carryingFactor(row.Helper))) DropJourney(row);
                    return;
                }
                string clinician = row.Helper;
                if (treatment != null && trip?.Collected == true && trip.Tissue == null)
                {
                    // A handwash owns ordinary resident movement; keep this patient's collected trip attached.
                    row.Traveler.Release(); row.Traveler = null;
                    if (prepareHands?.Invoke(clinician) == true)
                    { trip.PrepareHands(); return; }
                }
                var tissue = trip?.TakeTissue();
                bool fromBag = trip?.Collected == true && tissue == null;
                DropJourney(row);
                if (treatment != null && !Start(treatment.Id, clinician, id, slot, null, null, out _, fromBag, row.Stage, tissue) && tissue != null)
                    ReturnTissue(clinician, tissue);
                // Older saves may contain an approach without a selected procedure. Reassess at the patient.
                row.Retry = 0;
                return;
            }
            if (row.Delivery != null || row.Retry > 0) return;
            row.Retry = 1;
            string selectedOrgan = SelectedTissue(row, row.Stage);
            if (selectedOrgan != null)
            {
                // A valid selection may be temporarily reserved. Dispatch must acquire that exact instance.
                if (!tissueBank.TryReadChoice(row.RequestedProcedure.GetStage(row.Stage), id, row.RequestedSlot, selectedOrgan, out _))
                { ClearRequestedCare(row, "선택한 장기를 사용할 수 없어 중단"); return; }
            }
            else if (row.RequestedProcedure != null && !IsStageApplicable(row.RequestedProcedure, id, row.RequestedSlot, row.Stage))
            { ClearRequestedCare(row, "처치 조건 변경"); return; }
            if (!workforce.ContainsWorker(id) && captiveAvailable(id))
            {
                // Custody retains the patient's location; only the clinician and supplies travel.
                if (row.RequestedProcedure != null) DispatchAid(row, bedsideOnly: false);
                return;
            }
            if (!row.Admitted && (row.Bed != null || facilities.HasVacantMedicalBed()))
            {
                if (row.RequestedProcedure != null && !row.Patient.IsDowned && row.Bed == null &&
                    workforce.TryGet(id, out var patientWorker) &&
                    facilities.TryFindMedicalBed(row.Patient.Cell, workforce.Navigation, patientWorker.Policy, out var destination) &&
                    facilities.TryBookMedicalBed(destination.Value.Id, id, false))
                {
                    if (workforce.TryReserveMedicalTravel(id, destination.Value.Cell, out row.Traveler, patientTravel: true))
                    { row.Bed = destination; row.SelfWalking = true; return; }
                    if (!facilities.ReleaseMedicalBed(destination.Value.Id, id))
                        throw new InvalidOperationException("Could not release a rejected patient journey's bed.");
                }
                if (row.Bed != null && !row.Patient.IsDowned &&
                    workforce.TryReserveMedicalTravel(id, row.BedCell, out row.Traveler, patientTravel: true))
                { row.SelfWalking = true; return; }
                if (AssignWorker(row, worker => BeginRescue(row, worker))) return;
            }
            DispatchAid(row, bedsideOnly: false);
            row.ReviewBedsideProcedure = row.Admitted && row.Traveler == null;
        }

        private bool BeginRescue(Rescue row, IMedicalWorker worker)
        {
            MedicalBed? destination = null;
            // The workforce checks this rescuer's route to the patient before checking the loaded leg.
            if (!workforce.TryReserveRescue(worker.Id, row.Patient.Id, SelectBed, out var carry)) return false;
            if (row.Bed == null && !facilities.TryBookMedicalBed(destination.Value.Id, row.Patient.Id, false))
            {
                carry.Release();
                return false;
            }
            row.Bed = destination;
            row.Carry = carry;
            return true;

            bool SelectBed(TraversalPolicy policy)
            {
                var navigation = workforce.Navigation;
                if (row.Bed != null)
                {
                    destination = row.Bed; // Preserve the patient's bed on a handover or reload.
                    return navigation.FindPath(row.Patient.Cell, row.BedCell, policy).Status == PathStatus.Success;
                }
                return facilities.TryFindMedicalBed(row.Patient.Cell, navigation, policy, out destination);
            }
        }

        private bool AssignWorker(CareRecipient row, Predicate<IMedicalWorker> reserve, bool urgentEvacuation = false)
        {
            // Try the closest available worker first, then alternatives when the route is blocked.
            IMedicalWorker nearest = null;
            long shortest = long.MaxValue;
            var workers = workforce.Workers;
            foreach (var worker in workers)
            {
                long distance = Math.Abs((long)worker.Cell.X - row.Patient.Cell.X) + Math.Abs((long)worker.Cell.Y - row.Patient.Cell.Y);
                if (distance < shortest && Eligible(worker))
                { shortest = distance; nearest = worker; }
            }
            if (nearest == null) return false;
            if (Claim(nearest)) return true;
            foreach (var worker in workers)
                if (worker != nearest && Eligible(worker) && Claim(worker)) return true;
            return false;

            bool Eligible(IMedicalWorker worker) => worker.Id != row.Patient.Id && !byPatient.ContainsKey(worker.Id) &&
                CanCareFor(row, worker.Id) && (urgentEvacuation || worker.CanDispatchForCare && available(worker.Id));
            bool Claim(IMedicalWorker worker)
            {
                bool ok = reserve(worker);
                if (ok) row.Helper = worker.Id;
                return ok;
            }
        }

        private void DispatchAid(Rescue row, bool bedsideOnly)
        {
            if (rules == null) return;
            string patient = row.Patient.Id;
            if (row.RequestedProcedure != null)
            {
                if (!row.Admitted && !captiveAvailable(patient)) return;
                var requested = row.RequestedProcedure;
                if (AssignWorker(row, worker => rate(worker.Id, requested.Speed) > 0 &&
                    supplyDispatch.TryDispatchStage(workforce, tissueBank, individualItems, requested.GetStage(row.Stage), patient,
                        row.RequestedSlot, worker, row.Patient.Cell, carryingFactor(worker.Id), value => ReturnTissue(worker.Id, value),
                        out row.SupplyTrip, out row.Traveler, SelectedTissue(row, row.Stage))))
                { row.Treatment = requested; row.Slot = row.RequestedSlot; }
                return;
            }
            foreach (var rule in rules.Values)
            {
                if (bedsideOnly ? rule.FieldAid || !rule.BedsideCare : !rule.FieldAid) continue;
                string item = rule.RequiredItemId;
                if (item != null && !HasStock(item, rule.RequiredItemCount)) continue;
                if (rule.TryFindSlot(actors, patient, out var slot) && CanRequestStages(rule, patient, slot) &&
                    AssignWorker(row, worker => rate(worker.Id, rule.Speed) > 0 &&
                        supplyDispatch.TryDispatch(workforce, item, rule.RequiredItemCount, worker, row.Patient.Cell, out row.SupplyTrip, out row.Traveler)))
                {
                    row.Treatment = rule; row.Slot = slot;
                    if (rule.StageCount > 1) { row.RequestedProcedure = rule; row.RequestedSlot = slot; row.Stage = 0; }
                    return;
                }
            }

            bool HasStock(string item, int count)
            {
                foreach (var store in workforce.Supplies)
                    if (store.Available(item) >= count) return true;
                return false;
            }
        }

        private bool NeedsBedsideTreatment(string patient)
        {
            if (rules == null) return false;
            foreach (var rule in rules.Values)
                if (rule.BedsideCare && !rule.FieldAid && rule.TryFindSlot(actors, patient, out var slot) && CanRequestStages(rule, patient, slot)) return true;
            return false;
        }

        private void DropJourney(Rescue row)
        {
            row.Treatment = null; row.Slot = null;
            row.Carry?.Release();
            row.Carry = null;
            ReleaseCareJourney(row);
            row.SelfWalking = false;
        }

        private void Admit(Rescue row)
        {
            string helper = row.Helper;
            DropJourney(row);
            if (!workforce.TryHoldMedicalRest(row.Patient.Id)) return;
            row.Admitted = true;
            record(row.Patient.Id, "병상 도착 · " + row.Bed.Value.Id, row.Patient.Cell);
            if (helper != null) record(helper, row.Patient.Id + " · 병상 인계", row.Patient.Cell);
            row.Retry = 0;
        }

        private void EndRescue(Rescue row)
        {
            row.Delivery?.Remove(row);
            DropJourney(row);
            if (row.Admitted)
            {
                workforce.ReleaseMedicalRest(row.Patient.Id);
                record(row.Patient.Id, "퇴상", row.Patient.Cell);
            }
            if (row.Bed != null) facilities.ReleaseMedicalBed(row.Bed.Value.Id, row.Patient.Id);
            byPatient.Remove(row.Patient.Id);
            careRecipients.Remove(row);
        }

        private SavedRescue[] CaptureRescues()
        {
            var rows = new SavedRescue[patients.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var p = patients[i];
                rows[i] = new SavedRescue { patient = p.Patient.Id, bed = p.Bed?.Id, helper = p.Helper, phase = p.Phase,
                    requestedProcedure = p.RequestedProcedure?.Id, requestedSlot = p.RequestedSlot, stage = p.Stage,
                    tissueSelections = CaptureTissueSelections(p),
                    aid = p.SupplyTrip?.Capture(p.Treatment?.Id, p.Slot, p.Stage) };
            }
            return rows;
        }

        private void RestoreRescues(SavedRescue[] rows)
        {
            if (rows == null) return;
            foreach (var saved in rows)
            {
                if (saved == null || (!workforce.ContainsWorker(saved.patient) &&
                    (!captiveAvailable(saved.patient) || string.IsNullOrEmpty(saved.requestedProcedure) ||
                        !string.IsNullOrEmpty(saved.bed) || saved.phase != RescuePhase.Waiting)) ||
                    !actors.TryFind(saved.patient, out var actor) || byPatient.ContainsKey(saved.patient))
                    throw new ArgumentException("Missing or duplicate rescue patient.");
                var row = AddPatient(actor);
                if (!string.IsNullOrEmpty(saved.requestedProcedure))
                {
                    if (rules == null || !rules.TryGetValue(saved.requestedProcedure, out row.RequestedProcedure) ||
                        !actors.Bodies.TryReadPart(actor.Id, saved.requestedSlot, out _) || saved.stage < 0 || saved.stage >= row.RequestedProcedure.StageCount)
                        throw new ArgumentException("Invalid requested medical procedure for " + actor.Id);
                    row.RequestedSlot = saved.requestedSlot;
                    row.Stage = saved.stage;
                }
                else if (!string.IsNullOrEmpty(saved.requestedSlot) || saved.stage != 0) throw new ArgumentException("Medical request is missing its procedure.");
                RestoreTissueSelections(row, saved.tissueSelections);
                string helper = string.IsNullOrEmpty(saved.helper) ? null : saved.helper;
                if (!string.IsNullOrEmpty(saved.bed) && (!facilities.TryReadMedicalBed(saved.bed, out row.Bed) ||
                    !facilities.TryBookMedicalBed(saved.bed, actor.Id, true)))
                    throw new ArgumentException("Invalid saved medical bed for " + actor.Id);
                bool valid;
                switch (saved.phase)
                {
                    case RescuePhase.InBed:
                        valid = row.Bed != null && actor.Cell == row.BedCell && workforce.TryHoldMedicalRest(actor.Id, true);
                        row.Admitted = valid;
                        break;
                    case RescuePhase.Approaching:
                    case RescuePhase.Carrying:
                        valid = row.Bed != null && workforce.TryRestoreRescue(helper, actor.Id,
                            saved.phase == RescuePhase.Carrying, out row.Carry);
                        break;
                    case RescuePhase.WalkingToBed:
                        valid = row.Bed != null && helper == null && workforce.TryRestoreMedicalTravel(actor.Id, out row.Traveler, MedicalTravelRole.Patient);
                        row.SelfWalking = valid;
                        break;
                    case RescuePhase.Waiting:
                        valid = true;
                        break;
                    default: valid = false; break;
                }
                if (!valid) throw new ArgumentException("Invalid rescue journey for " + actor.Id);
                if (saved.aid?.HasPayload == true)
                {
                    string item = saved.aid.intakeItem;
                    if (saved.phase != RescuePhase.Waiting && saved.phase != RescuePhase.InBed || helper == actor.Id)
                        throw new ArgumentException("Invalid saved care assignment for " + actor.Id);
                    if (!string.IsNullOrEmpty(item))
                    {
                        if (!row.Admitted || !string.IsNullOrEmpty(saved.aid.procedure) || !string.IsNullOrEmpty(saved.aid.slot) || !facilities.ItemIds.Contains(item))
                            throw new ArgumentException("Invalid bedside intake item for " + actor.Id);
                    }
                    else
                    {
                        if (rules == null || saved.aid.procedure == null || !rules.TryGetValue(saved.aid.procedure, out row.Treatment) ||
                            !(row.Treatment.FieldAid || row.Admitted && row.Treatment.BedsideCare ||
                                (row.Admitted || captiveAvailable(actor.Id)) && row.RequestedProcedure == row.Treatment && row.RequestedSlot == saved.aid.slot) ||
                            !actors.Bodies.TryReadPart(actor.Id, saved.aid.slot, out _))
                            throw new ArgumentException("Invalid saved treatment for " + actor.Id);
                        row.Slot = saved.aid.slot;
                        if (saved.aid.stage != row.Stage || row.RequestedProcedure != null &&
                            !MatchesRequest(row, saved.aid.procedure, saved.aid.slot, saved.aid.stage))
                            throw new ArgumentException("Saved pickup and requested treatment disagree: " + actor.Id);
                        string chosen = SelectedTissue(row, row.Stage);
                        if (chosen != null && saved.aid.tissue != chosen) throw new ArgumentException("Saved pickup differs from the selected organ.");
                        item = row.Treatment.GetStage(row.Stage).RequiredItemId;
                    }
                    bool restored = row.Treatment != null ? CareSupplyTrip.TryRestoreStage(workforce, tissueBank, individualItems,
                        row.Treatment.GetStage(row.Stage), saved.aid, actor.Id, row.Slot, helper, carryingFactor(helper),
                        value => ReturnTissue(helper, value), out row.SupplyTrip, out row.Traveler) :
                        CareSupplyTrip.TryRestore(workforce, item, 1, saved.aid, helper, out row.SupplyTrip, out row.Traveler);
                    if (!restored)
                        throw new ArgumentException("Invalid saved care supply journey for " + actor.Id);
                }
                else if (saved.phase == RescuePhase.Waiting || saved.phase == RescuePhase.InBed)
                {
                    if (helper != null && !workforce.TryRestoreMedicalTravel(helper, out row.Traveler))
                        throw new ArgumentException("Invalid saved field responder for " + actor.Id);
                }
                row.Helper = helper;
                // Prior versions saved an already-collected serving on its one patient.
                if (row.SupplyTrip?.Collected == true && row.Treatment == null)
                    BeginWardDelivery(row, null);
            }
        }
    }
}
