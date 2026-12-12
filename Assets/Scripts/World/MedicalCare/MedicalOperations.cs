using DungeonStory.World.Medicine;
using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Hauling;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public readonly struct MedicalProcedureView
    {
        public string Id { get; }
        public string Label { get; }
        public string RequiredItemId { get; }
        public int RequiredItemCount { get; }
        public IReadOnlyList<int> TissueStages { get; }
        internal MedicalProcedureView(MedicalProcedure rule)
        {
            Id = rule.Id; Label = rule.Label; RequiredItemId = rule.RequiredItemId; RequiredItemCount = rule.RequiredItemCount;
            var stages = new List<int>();
            for (int i = 0; i < rule.StageCount; i++) if (rule.GetStage(i).IndividualInput != null) stages.Add(i);
            TissueStages = stages.AsReadOnly();
        }
    }

    public readonly struct MedicalTissueSelection
    {
        public int Stage { get; }
        public string Instance { get; }
        public MedicalTissueSelection(int stage, string instance) { Stage = stage; Instance = instance; }
    }
    public readonly struct MedicalTissueChoiceView
    {
        public string Instance { get; }
        public string Donor { get; }
        public double Function { get; }
        public double PreservationSeconds { get; }
        internal MedicalTissueChoiceView(MedicalTissueView tissue)
        { Instance = tissue.Item.Id; Donor = tissue.Donor; Function = tissue.Function; PreservationSeconds = tissue.Item.PreservationSeconds; }
    }
    [Serializable] public sealed class SavedMedicalTissueSelection
    { public int stage; public string instance; }

    public readonly struct MedicalOrderView
    {
        public string Label { get; }
        public string ClinicianId { get; }
        public double Progress { get; }
        internal MedicalOrderView(string label, string clinician, double progress)
        { Label = label; ClinicianId = clinician; Progress = progress; }
    }

    [Serializable] public sealed class MedicalCheckpoint
    {
        public uint randomState;
        public SavedMedicalOrder[] orders;
        public SavedRescue[] rescues;
        public SavedWardDelivery[] wardDeliveries;
        public SavedChildCare[] childcare;
        public SavedMedicalTissue[] tissues;
        public SavedMedicalTissueReturn[] tissueReturns;
    }

    [Serializable] public sealed class SavedMedicalOrder
    {
        public string procedure, clinician, patient, slot, supply;
        public string tissue;
        public int stage;
        public bool captive, fromBag;
        public double work;
        public long clinicianInjury, patientInjury;
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Advance), nameof(AdvanceRescue), nameof(AdvancePatient), nameof(DispatchAid), nameof(DispatchBedsideIntake), nameof(AssignWorker),
        nameof(AddPatient), nameof(BeginRescue), nameof(Admit), nameof(EndRescue), nameof(DropJourney), nameof(AdvanceWardDeliveries), nameof(RefreshUnavailableBeds))]
    public sealed partial class MedicalOperations
    {
        private Func<string, bool> prepareHands;
        private Action<string, string> treatmentContact;
        internal void BindHygiene(Func<string, bool> prepare, Action<string, string> complete)
        {
            if (prepareHands != null || prepare == null || complete == null) throw new InvalidOperationException("Medical hygiene already bound or missing.");
            prepareHands = prepare; treatmentContact = complete;
        }
        private sealed class Order
        {
            internal MedicalTreatment Treatment;
            internal IMedicalWorker Operator, PatientWorker;
            internal string Supply;
            internal PickupReservation Material;
            internal IMedicalSupply Stock;
            internal bool FromBag;
            internal MedicalTissueExchange Tissue;
            internal SavedMedicalOrder Capture() => new SavedMedicalOrder
            {
                procedure = Treatment.Procedure.Id, patient = Treatment.PatientId, clinician = Treatment.ClinicianId, slot = Treatment.Slot,
                supply = Supply, work = Treatment.Work, captive = PatientWorker == null, fromBag = FromBag,
                clinicianInjury = Treatment.ClinicianInjury, patientInjury = Treatment.PatientInjury,
                stage = Treatment.Stage, tissue = Tissue?.Instance
            };
        }

        private readonly MedicalWorkforce workforce;
        private readonly CareSupplyTrip.Dispatcher supplyDispatch = new();
        private readonly ActorPopulation actors;
        private readonly ItemInstances individualItems;
        private readonly TissueBank tissueBank;
        private readonly Func<string, double> carryingFactor;
        private readonly Func<string,string,double> rate;
        private readonly Action<string,string,CellCoord> record;
        private readonly Action<string,string,double> credit;
        private readonly Func<string,bool> captiveAvailable, available;
        private readonly Func<bool> commandsAllowed;
        private Dictionary<string,MedicalProcedure> rules;
        private readonly List<Order> orders = new();
        private readonly Dictionary<string,Order> occupied = new(StringComparer.Ordinal);
        private uint randomState = 0x8a5cd789u;
        private bool changing;
        public IReadOnlyList<MedicalProcedureView> Procedures { get; private set; } = Array.Empty<MedicalProcedureView>();
        public bool TryFindFieldAid(string id, out MedicalProcedure procedure)
        {
            procedure = null;
            return id != null && rules != null && rules.TryGetValue(id, out procedure) && procedure.FieldAid;
        }

        internal MedicalOperations(MedicalWorkforce workforce, FacilityCareAccess facilities, IResidentCare intake, ActorPopulation actors, Func<string,string,double> rate,
            Action<string,string,CellCoord> record, Action<string,string,double> credit,
            Func<string,bool> captiveAvailable, Func<string,bool> available, Func<bool> commandsAllowed,
            ItemInstances items, Func<string, double> carryingFactor)
        {
            this.facilities = facilities;
            bedsideIntake = intake;
            matchesItem = facilities.MatchesItem;
            actors.Collapsed += OnCollapse;
            this.workforce = workforce; this.actors = actors; this.rate = rate; this.record = record;
            this.credit = credit; this.captiveAvailable = captiveAvailable; this.available = available;
            this.commandsAllowed = commandsAllowed;
            individualItems = items;
            this.carryingFactor = carryingFactor ?? (_ => 1);
            tissueBank = items == null ? null : new TissueBank(actors, items, this.carryingFactor);
        }

        internal void Configure(MedicalProcedure[] definitions)
        {
            if (rules != null || orders.Count != 0) throw new InvalidOperationException("Medical procedures are already bound.");
            var catalog = new Dictionary<string,MedicalProcedure>(StringComparer.Ordinal);
            var views = new MedicalProcedureView[definitions.Length];
            for (int i = 0; i < definitions.Length; i++)
            {
                var rule = definitions[i];
                if (rule == null || !catalog.TryAdd(rule.Id, rule)) throw new ArgumentException("Missing or duplicate procedure.");
                views[i] = new MedicalProcedureView(rule);
            }
            rules = catalog;
            tissueBank?.Configure(catalog.Values);
            Procedures = Array.AsReadOnly(views);
        }

        internal void CopyDefinitionsTo(MedicalOperations target)
        { target.rules = rules; target.Procedures = Procedures; if (rules != null) target.tissueBank?.Configure(rules.Values); }

        internal bool Occupies(string actor) => actor != null && occupied.ContainsKey(actor);
        public bool TryRead(string patientId, out MedicalOrderView view)
        {
            view = default;
            if (patientId == null || !occupied.TryGetValue(patientId, out var order) || order.Treatment.PatientId != patientId) return false;
            var treatment = order.Treatment;
            string label = treatment.Procedure.StageCount == 1 ? treatment.Procedure.Label : treatment.Procedure.Label + " · " + treatment.StageDefinition.Label;
            view = new MedicalOrderView(label, treatment.ClinicianId, (treatment.Stage + treatment.Progress) / treatment.Procedure.StageCount);
            return true;
        }

        public bool HasRequest(string patient) => patient != null && byPatient.TryGetValue(patient, out var row) && row.RequestedProcedure != null;
        private static bool MatchesRequest(Rescue request, string procedure, string slot, int stage) =>
            request.RequestedProcedure != null && request.RequestedProcedure.Id == procedure &&
            request.RequestedSlot == slot && request.Stage == stage;

        public bool CanRequest(string procedure, string patient, string slot, out string reason,
            IReadOnlyList<MedicalTissueSelection> tissues = null)
        {
            if (!AcceptsStart(out reason)) return false;
            if (rules == null || procedure == null || !rules.TryGetValue(procedure, out var rule) ||
                (!workforce.ContainsWorker(patient) && !captiveAvailable(patient)) || !actors.TryFind(patient, out _) || Occupies(patient) || HasRequest(patient) ||
                !CanRequestStages(rule, patient, slot) || byPatient.TryGetValue(patient, out var existing) &&
                (existing.Traveler != null || existing.Carry != null || existing.Delivery != null))
            { reason = "해당 부위에 요청할 수 없는 처치입니다."; return false; }
            if (!CheckTissueSelections(rule, patient, slot, tissues))
            { reason = "선택한 장기를 사용할 수 없습니다."; return false; }
            reason = null; return true;
        }
        public bool TryRequest(string procedure, string patient, string slot, out string reason,
            IReadOnlyList<MedicalTissueSelection> tissues = null)
        {
            if (!CanRequest(procedure, patient, slot, out reason, tissues)) return false;
            changing = true;
            try
            {
                actors.TryFind(patient, out var actor);
                if (!byPatient.TryGetValue(patient, out var row)) row = AddPatient(actor);
                row.RequestedProcedure = rules[procedure]; row.RequestedSlot = slot; row.Retry = 0;
                if (tissues != null && tissues.Count > 0)
                {
                    row.TissueSelections = new MedicalTissueSelection[tissues.Count];
                    for (int i = 0; i < tissues.Count; i++) row.TissueSelections[i] = tissues[i];
                }
                record(patient, row.RequestedProcedure.Label + " 요청", actor.Cell);
                return true;
            }
            finally { changing = false; }
        }
        private void ClearRequestedCare(Rescue row, string reason)
        {
            if (row.RequestedProcedure == null) return;
            var label = row.RequestedProcedure.Label;
            row.RequestedProcedure = null; row.RequestedSlot = null; row.Stage = 0; row.TissueSelections = null;
            string helper = row.Helper;
            bool carried = row.SupplyTrip?.Collected == true;
            DropJourney(row);
            if (carried && workforce.TryGet(helper, out var worker)) worker.ReturnRemainingCargo();
            if (reason != null) record(row.Patient.Id, label + " " + reason, row.Patient.Cell);
        }

        public void ReadSupplyChoices(string procedureId, string clinicianId, List<string> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            result.Clear();
            if (procedureId == null || rules == null || !rules.TryGetValue(procedureId, out var rule) ||
                rule.RequiredItemId == null || !workforce.TryGet(clinicianId, out var worker)) return;
            foreach (var stock in workforce.Supplies)
                if (CanSupply(stock, worker, rule.RequiredItemId, rule.RequiredItemCount, false)) result.Add(stock.Id);
        }

        private bool CanSupply(IMedicalSupply stock, IMedicalWorker worker, string item, int count, bool restoring) =>
            stock.Available(item) >= count && (restoring ||
                stock.Area.CanInteract(workforce.Navigation, worker.Policy, worker.Cell));

        private bool AcceptsStart(out string reason)
        {
            if (changing || !commandsAllowed()) { reason = "월드가 작업을 처리하고 있습니다."; return false; }
            reason = null;
            return true;
        }

        public bool CanStart(string procedureId, string clinicianId, string patientId, string slotId, string supplyId, out string reason) =>
            AcceptsStart(out reason) && CheckStart(procedureId, clinicianId, patientId, slotId, supplyId, null, false, null, out reason);

        public bool TryStart(string procedureId, string clinicianId, string patientId, string slotId, string supplyId, out string reason)
        {
            if (!AcceptsStart(out reason)) return false;
            if (!CheckStart(procedureId, clinicianId, patientId, slotId, supplyId, null, false, null, out reason)) return false;
            if (prepareHands?.Invoke(clinicianId) == true)
                return byPatient.TryGetValue(patientId, out var request) && MatchesRequest(request, procedureId, slotId, 0) ||
                    TryRequest(procedureId, patientId, slotId, out reason);
            changing = true;
            try { return Start(procedureId, clinicianId, patientId, slotId, supplyId, null, out reason); }
            finally { changing = false; }
        }

        private bool Start(string procedureId, string clinicianId, string patientId, string slotId, string supplyId,
            SavedMedicalOrder restore, out string reason, bool fromBag = false, int stage = 0, MedicalTissueExchange tissue = null)
        {
            var order = new Order();
            fromBag |= restore?.fromBag == true;
            stage = restore?.stage ?? stage;
            if (!CheckStart(procedureId, clinicianId, patientId, slotId, supplyId, restore, fromBag, order, out reason, stage, tissue)) return false;
            if (restore == null && prepareHands?.Invoke(clinicianId) == true)
            { reason = "집도의가 손을 씻고 있습니다."; return false; }

            string item = order.Treatment.RequiredItemId;
            int count = order.Treatment.RequiredItemCount;
            if (fromBag && !order.Operator.ReserveFieldMaterial(item, count, out order.Material))
            { reason = "담당자가 운반한 처치 재료를 확보할 수 없습니다."; return false; }
            if (order.Stock != null && !order.Stock.TryReserve(clinicianId, item, count, out order.Material))
            { reason = MissingSupply; return false; }
            order.Operator.HoldForMedicine(true);
            order.PatientWorker?.HoldForMedicine(true);
            occupied.Add(clinicianId, order); occupied.Add(patientId, order);
            orders.Add(order);
            return true;
        }

        private const string MissingSupply = "집도의가 닿는 보관소에 예약 가능한 수술 재료가 필요합니다.";

        private bool CheckStart(string procedureId, string clinicianId, string patientId, string slotId, string supplyId,
            SavedMedicalOrder restore, bool fromBag, Order order, out string reason, int stage = 0, MedicalTissueExchange tissue = null)
        {
            if (rules == null || procedureId == null || !rules.TryGetValue(procedureId, out var rule))
            { reason = "등록된 의료 처치가 없습니다."; return false; }
            if (stage < 0 || stage >= rule.StageCount) { reason = "수술 단계가 잘못되었습니다."; return false; }
            var step = rule.GetStage(stage);
            if (fromBag && step.RequiredItemId == null || clinicianId == patientId || !actors.TryFind(clinicianId, out var clinician) || !actors.TryFind(patientId, out var patient) ||
                Occupies(clinicianId) || Occupies(patientId) || !workforce.TryGet(clinicianId, out var worker) ||
                !(restore != null ? worker.CanResumeClinicalWork(fromBag ? step.RequiredItemId : null, step.RequiredItemCount) :
                    fromBag ? worker.CanAttendWithFieldMaterial(step.RequiredItemId, step.RequiredItemCount) : worker.CanAttendBedside))
            { reason = "다른 일을 맡지 않은 집도의와 별도의 환자가 필요합니다."; return false; }
            bool requested = byPatient.TryGetValue(patientId, out var request) && request.RequestedProcedure != null;
            if (requested && !MatchesRequest(request, procedureId, slotId, stage))
            { reason = "요청한 처치와 시술 종류, 부위 또는 단계가 다릅니다."; return false; }
            if (!requested && rule.StageCount > 1)
            { reason = "단계별 수술은 병상 처치를 요청해 진행합니다."; return false; }
            bool captive = captiveAvailable(patientId);
            IMedicalWorker patientWorker = null;
            if (captive ? restore != null && !restore.captive :
                !workforce.TryGet(patientId, out patientWorker) || !patientWorker.CanReceiveBedsideCare || restore?.captive == true)
            { reason = "환자가 진료를 받을 수 없습니다."; return false; }
            if (string.IsNullOrWhiteSpace(slotId) || !actors.Bodies.TryReadPart(patientId,slotId,out _) ||
                (restore == null && (!AtBedside(worker, patient.Cell) || !available(clinicianId) || (!captive && !PatientAvailable(patientId)) ||
                clinician.IsDowned || rate(clinicianId, rule.Speed) <= 0 || !rule.IsApplicable(actors, patientId, slotId, stage, tissue))))
            { reason = "집도의가 환자 곁에서 해당 부위를 처치할 수 없습니다."; return false; }
            string supply = fromBag || step.RequiredItemId == null ? null : supplyId;
            MedicalTreatment treatment = null;
            // JsonUtility round-trips an absent optional stock ID as an empty string.
            if (restore != null && (supply == null ? !string.IsNullOrEmpty(restore.supply) : restore.supply != supply))
            { reason = "저장된 수술 재료의 공급처가 일치하지 않습니다."; return false; }
            if (order != null && !rule.TryPrepare(actors, clinicianId, patientId, slotId, restore?.work ?? 0,
                    restore?.clinicianInjury ?? clinician.InjuryRevision, restore?.patientInjury ?? patient.InjuryRevision, out treatment, stage, tissue))
            { reason = "저장된 수술의 진행도 또는 부상 기록이 잘못되었습니다."; return false; }
            if (fromBag && !(rule.FieldAid || rule.BedsideCare || requested))
            { reason = "담당자가 운반한 처치 재료를 확보할 수 없습니다."; return false; }
            IMedicalSupply stock = null;
            if (!fromBag && step.RequiredItemId != null && (!workforce.TryGetSupply(supplyId, out stock) ||
                !CanSupply(stock, worker, step.RequiredItemId, step.RequiredItemCount, restore != null)))
            { reason = MissingSupply; return false; }
            if (order != null)
            {
                order.Treatment = treatment; order.Operator = worker; order.PatientWorker = patientWorker;
                order.FromBag = fromBag; order.Supply = supply; order.Stock = stock;
                order.Tissue = tissue;
            }
            reason = null; return true;
        }

        private bool AtBedside(IMedicalWorker worker, CellCoord patient) => worker.Cell == patient ||
            workforce.Navigation.CanInteractAcross(worker.Cell,patient,worker.Policy);

        public bool TryCancel(string patientId)
        {
            if (changing || !commandsAllowed() || patientId == null) return false;
            occupied.TryGetValue(patientId, out var order);
            if (order != null && order.Treatment.PatientId != patientId || order == null && !HasRequest(patientId)) return false;
            changing = true;
            try
            {
                if (order != null) End(order, TreatmentResult.Interrupted, "취소");
                else ClearRequestedCare(byPatient[patientId], "취소");
                return true;
            }
            finally { changing = false; }
        }

        internal void Advance(double seconds)
        {
            RefreshUnavailableBeds();
            AdvanceTissueReturns(seconds);
            if (orders.Count == 0) return;
            changing = true;
            try
            {
                for (int i = orders.Count-1; i >= 0; i--)
                {
                    var order = orders[i];
                    var treatment = order.Treatment;
                    if (!available(treatment.ClinicianId) || !AtBedside(order.Operator, treatment.PatientCell) ||
                        (order.PatientWorker == null ? !captiveAvailable(treatment.PatientId) : !PatientAvailable(treatment.PatientId)) ||
                        order.Stock != null && !order.Stock.Area.CanInteract(workforce.Navigation, order.Operator.Policy, order.Operator.Cell))
                    { End(order, TreatmentResult.Interrupted); continue; }
                    var result = treatment.Advance(seconds, rate, ref randomState, order.Material.StockClaim);
                    if (result == TreatmentResult.InProgress) continue;
                    if (result == TreatmentResult.Completed)
                    {
                        treatmentContact?.Invoke(treatment.ClinicianId, treatment.PatientId);
                        credit(treatment.ClinicianId, treatment.Procedure.Speed, 1);
                    }
                    End(order, result);
                }
            }
            finally { changing = false; }
        }

        private void End(Order order, TreatmentResult result, string interruption = null)
        {
            var treatment = order.Treatment;
            // Completed/expired stock already settled its claim. A held claim must really release.
            if (order.Material.StockClaim.State == Inventory.StockReservationState.Held && !order.Material.StockClaim.Release())
                throw new InvalidOperationException("Could not release medical material for " + treatment.PatientId);
            occupied.Remove(treatment.ClinicianId); occupied.Remove(treatment.PatientId); orders.Remove(order);
            order.Operator.HoldForMedicine(false); order.PatientWorker?.HoldForMedicine(false);
            if (order.FromBag) order.Operator.ReturnRemainingCargo();
            if (order.Tissue != null) ReturnTissue(treatment.ClinicianId, order.Tissue);
            if (byPatient.TryGetValue(treatment.PatientId, out var request) &&
                MatchesRequest(request, treatment.Procedure.Id, treatment.Slot, treatment.Stage))
            {
                if (result == TreatmentResult.Completed && treatment.Stage + 1 < treatment.Procedure.StageCount)
                { request.Stage = treatment.Stage + 1; request.Retry = 0; }
                else ClearRequestedCare(request, null);
            }
            string outcome = result switch
            {
                TreatmentResult.Completed => "완료",
                TreatmentResult.Failed => "실패",
                TreatmentResult.Interrupted => interruption ?? "중단",
                _ => throw new ArgumentOutOfRangeException(nameof(result))
            };
            string completedLabel = treatment.Procedure.StageCount == 1 ? treatment.Procedure.Label : treatment.Procedure.Label + " · " + treatment.StageDefinition.Label;
            string partLabel = actors.Bodies.TryReadPart(treatment.PatientId, treatment.Slot, out var treatedPart) ? treatedPart.Label : null;
            string patientName = actors.ReadDisplayName(treatment.PatientId);
            record(treatment.PatientId, completedLabel + " " + outcome + (partLabel == null ? "" : " · " + partLabel), treatment.PatientCell);
            record(treatment.ClinicianId, (patientName == null ? "" : patientName + " · ") + completedLabel + " " + outcome, treatment.ClinicianCell);
        }

        internal MedicalCheckpoint Capture()
        {
            RefreshUnavailableBeds();
            ReconcileExpiredSupplies();
            var rows = new SavedMedicalOrder[orders.Count];
            for (int i = 0; i < rows.Length; i++) rows[i] = orders[i].Capture();
            return new MedicalCheckpoint { randomState = randomState, orders = rows, rescues = CaptureRescues(), wardDeliveries = CaptureWardDeliveries(), childcare = CaptureChildCare(),
                tissues = tissueBank?.Capture(), tissueReturns = CaptureTissueReturns() };
        }

        private void ReconcileExpiredSupplies()
        {
            for (int i = orders.Count - 1; i >= 0; i--)
                if (orders[i].Treatment.RequiredItemId != null && !orders[i].Material.IsUsable || orders[i].Tissue?.IsUsable == false)
                    End(orders[i], TreatmentResult.Interrupted, "재료 부패로 중단");
            foreach (var row in patients)
            {
                if (row.SupplyTrip != null && !row.SupplyTrip.HasUsableSupply(workforce, row.Helper)) DropJourney(row);
                if (row.TissueSelections == null) continue;
                foreach (var choice in row.TissueSelections)
                    if (choice.Stage >= row.Stage && !tissueBank.TryReadChoice(row.RequestedProcedure.GetStage(choice.Stage),
                        row.Patient.Id, row.RequestedSlot, choice.Instance, out _))
                    {
                        if (occupied.TryGetValue(row.Patient.Id, out var order) && order.Treatment.PatientId == row.Patient.Id)
                            End(order, TreatmentResult.Interrupted, "선택한 장기를 사용할 수 없어 중단");
                        ClearRequestedCare(row, "선택한 장기를 사용할 수 없어 중단"); break;
                    }
            }
            foreach (var row in children.Values)
                if (row.SupplyTrip != null && !row.SupplyTrip.HasUsableSupply(workforce, row.Helper)) ReleaseCareJourney(row);
            for (int i = wardDeliveries.Count - 1; i >= 0; i--)
            {
                var route = wardDeliveries[i];
                for (int j = route.Stops.Count - 1; j >= 0; j--)
                {
                    var stop = route.Stops[j];
                    int needed = 1;
                    for (int k = 0; k < j; k++) if (route.Stops[k].Item == stop.Item) needed++;
                    if (!route.Worker.HasCarriedCareUnits(stop.Item, needed)) route.RemoveAt(j);
                }
                if (route.Stops.Count == 0) FinishDelivery(route, i);
            }
        }

        // Restore all ownership first, so two saved jobs cannot reuse a reservation while migrating.
        private void ReconcileRestoredDevelopment(int version)
        {
            const ResidentAutonomy caregiver = ResidentAutonomy.Move | ResidentAutonomy.Work;
            bool MustRelease(string id, ResidentAutonomy required)
            {
                if (!actors.TryFind(id, out var actor)) throw new ArgumentException("Missing medical participant: " + id);
                if ((actor.Autonomy & required) == required) return false;
                if (version >= 50) throw new ArgumentException("Medical role is unavailable at this age: " + id);
                return true;
            }
            for (int i = orders.Count - 1; i >= 0; i--)
                if (MustRelease(orders[i].Treatment.ClinicianId, ResidentAutonomy.Work)) End(orders[i], TreatmentResult.Interrupted);
            foreach (var row in patients)
                if ((row.SelfWalking && MustRelease(row.Patient.Id, ResidentAutonomy.Move)) ||
                    (row.Helper != null && MustRelease(row.Helper, caregiver))) DropJourney(row);
            for (int i = wardDeliveries.Count - 1; i >= 0; i--)
            {
                var route = wardDeliveries[i];
                if (!MustRelease(route.Carrier.Id, caregiver)) continue;
                while (route.Stops.Count != 0) route.RemoveAt(route.Stops.Count - 1);
                FinishDelivery(route, i);
            }
        }

        internal void Restore(MedicalCheckpoint checkpoint, int version)
        {
            if (checkpoint?.orders == null || checkpoint.randomState == 0 || occupied.Count != 0)
                throw new ArgumentException("Invalid medical checkpoint.");
            tissueBank?.Restore(checkpoint.tissues);
            RestoreRescues(checkpoint.rescues);
            SyncChildren();
            RestoreChildCare(checkpoint.childcare);
            RestoreWardDeliveries(checkpoint.wardDeliveries, version);
            foreach (var row in checkpoint.orders)
            {
                if (row == null) throw new ArgumentException("Missing medical order.");
                if (byPatient.TryGetValue(row.patient, out var request) && request.RequestedProcedure != null &&
                    !MatchesRequest(request, row.procedure, row.slot, row.stage))
                    throw new ArgumentException("Saved treatment disagrees with the patient's request.");
                if (request != null && SelectedTissue(request, row.stage) is string chosen && chosen != row.tissue)
                    throw new ArgumentException("Saved treatment differs from the selected organ.");
                MedicalTissueExchange tissue = null;
                if (rules == null || !rules.TryGetValue(row.procedure ?? "", out var definition) || row.stage < 0 || row.stage >= definition.StageCount)
                    throw new ArgumentException("Invalid saved medical stage.");
                var step = definition.GetStage(row.stage);
                if ((step.IndividualInput != null || step.IndividualOutput != null) &&
                    !tissueBank.TryResume(step, row.patient, row.slot, row.clinician, row.tissue, out tissue, carryingFactor(row.clinician)))
                    throw new ArgumentException("Invalid saved surgical tissue exchange.");
                if (!Start(row.procedure,row.clinician,row.patient,row.slot,row.supply,row,out string reason, tissue: tissue))
                    throw new ArgumentException("Invalid saved medical order: " + reason);
            }
            RestoreTissueReturns(checkpoint.tissueReturns, checkpoint.tissues);
            ReconcileRestoredDevelopment(version);
            randomState = checkpoint.randomState;
        }
    }
}
