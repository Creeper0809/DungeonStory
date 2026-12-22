using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using System;

namespace DungeonStory.World.Residents
{
    public delegate bool AttemptConception(string first, string second, ref uint random);
    public delegate Func<double?> BindResidentPerformance(string actorId, string formulaId);

    public interface IResidentCare
    {
        bool CanReceiveTreatment(string id);
        long DependentRevision { get; }
        int DependentCount { get; }
        string DependentAt(int index);
        bool CanGuard(string child, string candidate);
        bool IsDangerous(CellCoord cell);
        bool IsRestPlaceSafe(string service);
        bool IsClear(CellCoord cell);
        bool InterruptForFamilyEvacuation(string id);
        bool TryBookAssistedRest(string child, Func<ServiceLocation, long?> routeCost,
            out string activity, out ServiceLocation place, out string supply);
        bool TryReadAssistedRestPlace(string service, out ServiceLocation place);
        bool RestoreAssistedRest(string id, string activity, string service, string supply, bool arrived);
        bool EndRestAtService(string id, string service);
        bool TryAttendRest(string child, string activity, string service, ref string supply, double seconds, ref double elapsed, out bool finished, bool restoring = false);
        void EndAttendedRest(string child);
        bool TryAssessBedsideIntake(string patient, string item, Func<string, string, bool> matches, out double urgency);
        bool TryCompleteBedsideIntake(string patient, string item, Func<string, string, bool> matches);
    }

    // The world keeps the simulation handle. UI and gameplay callers only receive Residents.
    public sealed class ResidentSimulation : IResidentCare
    {
        public void BindActivityCustoms(IResidentActivityCustoms value) => Residents.BindActivityCustoms(value);
        public ResidentSystem Residents { get; }
        public void BindSurveyWork(IResidentSurveyWork work) => Residents.SurveyWork = work ?? throw new ArgumentNullException(nameof(work));
        public void BindSleepingPlaceRelease(Action<string, string, string> release) =>
            Residents.SleepingPlaceReleased = release ?? throw new ArgumentNullException(nameof(release));

        public ResidentSimulation(IResidentWork work, IResidentServices services, Grid grid, EnvironmentQuery fields, BindActorExposure bindExposure,
            IResidentStationWork stationWork = null, IResidentDining dining = null, Func<string, CellCoord?> locateCharacter = null,
            Func<string, double> nutritionEfficiency = null, BindResidentPerformance performance = null, Func<CellCoord, CellCoord, bool> shareBedroom = null, AttemptConception conceive = null,
            Func<string, CharacterSex> readSex = null, Func<string, double?> readAge = null, Func<string, bool> awakeForWitness = null, Func<CellCoord, CellCoord, bool> inSameRoom = null,
            IResidentEquipment equipmentWork = null, Func<int> readDayHour = null, Action<string, string, int> ingestedItem = null, INaturalIntake naturalIntake = null,
            Func<string, BodyMedicationPolicy, bool> canTakeMedication = null, IResidentSwimming swimming = null, IResidentPrimitiveCare primitiveCare = null, IResidentFoodPickup foodPickup = null, IResidentBreakdownWorld breakdownWorld = null,
            Func<string, PregnancySnapshot?> readPregnancy = null, Func<string, string, bool> compatibleParent = null)
        {
            Residents = new ResidentSystem(work, services, grid, fields, bindExposure, stationWork, dining, nutritionEfficiency, performance);
            Residents.LocateCharacter = locateCharacter;
            Residents.ShareBedroom = shareBedroom;
            Residents.Conceive = conceive;
            Residents.ReadPregnancy = readPregnancy;
            Residents.CompatibleParent = compatibleParent;
            Residents.ReadSex = readSex;
            Residents.ReadAge = readAge;
            Residents.AwakeForWitness = awakeForWitness;
            Residents.InSameRoom = inSameRoom;
            Residents.EquipmentWork = equipmentWork;
            Residents.ReadDayHour = readDayHour;
            Residents.IngestedItem = ingestedItem;
            Residents.CanTakeMedication = canTakeMedication;
            Residents.NaturalIntake = naturalIntake;
            Residents.Swimming = swimming;
            Residents.PrimitiveCare = primitiveCare;
            Residents.FoodPickup = foodPickup;
            Residents.BreakdownWorld = breakdownWorld;
        }

        public bool TryWelcomeNewborn(string child, string parent, string otherParent) =>
            Residents.TryWelcomeNewborn(child, parent, otherParent);

        public void Configure(ResidentRoutine routine) => Residents.Configure(routine);
        public void CopyDefinitionTo(ResidentSimulation candidate) => Residents.CopyDefinitionTo(candidate.Residents);
        public void DetectEmergencies() => Residents.DetectEmergencies();
        public void Advance(double seconds, bool deferDecisions = false) => Residents.Advance(seconds, deferDecisions);
        public bool HasPendingDecisions => Residents.HasPendingDecisions;
        // Visits, rather than successful choices, bound the work even when every actor is busy.
        public bool ContinueDecisions(int maximumVisits) => Residents.ContinueDecisions(maximumVisits);
        public void FinishLegacyAutonomyRestore() => Residents.FinishLegacyAutonomyRestore();
        public void OnAutonomyChanged(string id) => Residents.RefreshDevelopment(id);
        public void OnPregnancyLost(string id, string pregnancyId, string other) => Residents.OnPregnancyLost(id, pregnancyId, other);
        public void InterruptUnavailableFacility(string id) => Residents.InterruptUnavailableFacility(id);
        bool IResidentCare.CanReceiveTreatment(string id) => Residents.CanReceiveTreatment(id);
        long IResidentCare.DependentRevision => Residents.DependentRevision;
        int IResidentCare.DependentCount => Residents.DependentCount;
        string IResidentCare.DependentAt(int index) => Residents.DependentAt(index);
        bool IResidentCare.CanGuard(string child, string candidate) => Residents.CanGuard(child, candidate);
        bool IResidentCare.IsRestPlaceSafe(string service) => Residents.IsRestPlaceSafe(service);
        bool IResidentCare.IsDangerous(CellCoord cell) => Residents.IsDangerous(cell);
        bool IResidentCare.IsClear(CellCoord cell) => Residents.IsClear(cell);
        bool IResidentCare.InterruptForFamilyEvacuation(string id) => Residents.InterruptForFamilyEvacuation(id);
        bool IResidentCare.TryBookAssistedRest(string child, Func<ServiceLocation, long?> routeCost,
            out string activity, out ServiceLocation place, out string supply) =>
            Residents.TryBookAssistedRest(child, routeCost, out activity, out place, out supply);
        bool IResidentCare.TryReadAssistedRestPlace(string service, out ServiceLocation place) => Residents.TryReadVisitingRestLocation(service, out place);
        bool IResidentCare.RestoreAssistedRest(string id, string activity, string service, string supply, bool arrived) =>
            Residents.RestoreRestPlace(id, activity, service, supply, arrived);
        bool IResidentCare.EndRestAtService(string id, string service) => Residents.EndVisitingRest(id, service);
        bool IResidentCare.TryAttendRest(string child, string activity, string service, ref string supply, double seconds, ref double elapsed, out bool finished, bool restoring) =>
            Residents.TryAttendRest(child, activity, service, ref supply, seconds, ref elapsed, out finished, restoring);
        void IResidentCare.EndAttendedRest(string child) => Residents.EndAttendedRest(child);
        bool IResidentCare.TryAssessBedsideIntake(string patient, string item, Func<string, string, bool> matches, out double urgency) =>
            Residents.TrySelectBedsideServing(patient, item, matches, out _, out _, out urgency);
        bool IResidentCare.TryCompleteBedsideIntake(string patient, string item, Func<string, string, bool> matches)
        {
            if (!Residents.TrySelectBedsideServing(patient, item, matches, out var actor, out var serving, out _)) return false;
            serving.ApplyServing(Residents, actor, item, item);
            return true;
        }
        public void RecordExpeditionOutcome(string id, string detail, (string site, CellCoord cell)? field) => Residents.RecordExpeditionOutcome(id, detail, field);
        public void AdvanceExpeditionNeeds(string id, double seconds, bool working) => Residents.AdvanceExpeditionNeeds(id, seconds, working);
        public void ConfigureDirectedWork(DungeonStory.World.CharacterOrders.ICharacterOrderExecution orders)
        {
            if(Residents.DirectedWork!=null)throw new System.InvalidOperationException("Directed work is already configured.");
            Residents.DirectedWork=orders ?? throw new System.ArgumentNullException(nameof(orders));
        }
        public void ConfigureTacticalWork(IResidentTacticalWork work)
        {if(Residents.TacticalWork!=null)throw new System.InvalidOperationException("Tactical work is already connected.");Residents.TacticalWork=work??throw new System.ArgumentNullException(nameof(work));}
        public bool CanDraftResident(string id,out string reason)=>Residents.CanDraftResident(id,out reason);
        public bool PrepareDraftResident(string id,out string reason)=>Residents.PrepareDraftResident(id,out reason);
        public void EndDraftResident(string id)=>Residents.EndDraftResident(id);
        public bool CanTakeDirectedWork(string id,bool starting,out string reason) => Residents.CanTakeDirectedWork(id,starting,out reason);
        public bool PrepareDirectedWork(string id,out string reason) => Residents.PrepareDirectedWork(id,out reason);
        public bool CanResumeDirectedWork(string id) => Residents.CanResumeDirectedWork(id);
        public bool TryCaptureStationWork(string id, string kind, string station, out string identity) => Residents.TryCaptureStationWork(id, kind, station, out identity);
        public bool HasResumableStationWork(string id, string kind, string station, string identity) => Residents.HasResumableStationWork(id, kind, station, identity);
        public bool BeginResumedStation(string id, string kind, string station, string identity, out string reason) => Residents.BeginResumedStation(id, kind, station, identity, out reason);
        public void EndDirectedWork(string id) => Residents.EndDirectedWork(id);
        public bool CanBeginDirectedStation(string id,string kind,string station,out string reason) => Residents.CanBeginDirectedStation(id,kind,station,out reason);
        public bool BeginDirectedStation(string id,string kind,string station,out string reason) => Residents.BeginDirectedStation(id,kind,station,out reason);
        public bool BeginDirectedEquipment(string id,out string reason) => Residents.BeginDirectedEquipment(id,out reason);
        public bool IsExecutingEquipmentWork(string id)=>Residents.IsExecutingEquipmentWork(id);
        public void RecordDirectedOrder(string id,string detail) => Residents.RecordStationUse(id,detail);
        public bool CanLeaveForExpedition(string id) => Residents.CanLeaveForExpedition(id);
        public bool IsCapturedResidentAway(string id)=>Residents.IsCapturedResidentAway(id);
        public bool CanSendCapturedResident(string id)=>Residents.CanSendCapturedResident(id);
        public bool SetCapturedResidentAway(string id,bool restoring=false)=>Residents.SetCapturedResidentAway(id,restoring);
        public bool SetExpeditionAway(string id, bool away) => Residents.SetExpeditionAway(id, away, false);
        public bool RestoreExpeditionAway(string id) => Residents.SetExpeditionAway(id, true, true);

        public bool CanTakeEscort(string resident) => Residents.CanTakeEscort(resident);
        public bool ControlsServiceAccess(string id) => Residents.ControlsServiceAccess(id);
        public void RecordInformationOutcome(string resident, string detail) => Residents.RecordStationUse(resident, "정보 수집 · " + detail);
        public void RecordEquipmentOutcome(string resident, string detail, CellCoord cell) => Residents.RecordEquipmentOutcome(resident, detail, cell);
        public void RecordResearchCompletion(string resident, string label) => Residents.RecordStationUse(resident, "연구 완료 · " + label);
        public void RecordStationCompletion(string resident, string detail) => Residents.RecordStationUse(resident, detail);
        public void RecordKitchenUse(string cook, string item)
        { Residents.RecordStationUse(cook, "주방 / " + item); }
        public void RecordProduction(string resident, string facility, string item, int units)
        {
            Residents.RecordStationUse(resident, facility + " / " + item, units);
            Residents.ReportHygieneItemContact(resident,item,HygieneItemUse.ProcessingOutput,units);
        }
        public void RecordWasteDisposal(string resident, string facility, string item, int units)
        {
            Residents.RecordStationUse(resident, "폐기물 처리 · " + facility + " / " + item, units);
        }
        public bool ReportHygieneItemContact(string actor,string item,HygieneItemUse use,int units,CellCoord? cell = null) =>
            Residents.ReportHygieneItemContact(actor,item,use,units,cell);
        public void RecordHandlingContact(string actor, string item, int units, bool disposal, CellCoord cell)
        {
            if (disposal) Residents.ReportHygieneWasteContact(actor, units);
            else Residents.ReportHygieneItemContact(actor, item, HygieneItemUse.Handling, units, cell);
        }
        public bool ReportHygieneContact(string actor, HygieneContact contact, CellCoord cell) => Residents.ReportHygieneContact(actor, contact, cell);
        public bool TryPrepareTreatmentHands(string actor) => Residents.TryPrepareTreatmentHands(actor);
        public void RecordTreatmentHygiene(string clinician, string patient) => Residents.ApplyHygieneRisk(clinician, HygieneRisk.Treatment, patient);
        public bool TryReadCookingExposure(string actor, out string pathogen, out double dose) => Residents.TryReadCookingExposure(actor, out pathogen, out dose);
        public void RecordSale(string cashier, string customer, int amount) => Residents.RecordSale(cashier, customer, amount);
        public void RecordShipmentDelivery(string residentId, string shipment, string item, int units) =>
            Residents.RecordShipmentDelivery(residentId, shipment, item, units);
        public void RecordReplenishment(string residentId, string destinationId, string item, int units)
        {
            Residents.RecordReplenishment(residentId, destinationId, item, units);
        }
        public void RecordHarvest(string residentId, string item, int units, CellCoord cell)
        {
            Residents.RecordHarvest(residentId, item, units, cell);
            Residents.ReportHygieneItemContact(residentId,item,HygieneItemUse.Harvest,units,cell);
        }
        public ResidentCheckpoint Capture() => Residents.Capture();
        public void Restore(ResidentCheckpoint checkpoint, int version) => Residents.Restore(checkpoint, version);
        public string SelectRoleAction(CharacterRoleKind role, System.Collections.Generic.IReadOnlyList<string> available) =>
            Residents.RoleTree(role).Select(available);
        public bool ExecuteRoleAction(CharacterRoleKind role, System.Collections.Generic.IReadOnlyList<CharacterActionOffer> offers) =>
            Residents.RoleTree(role).TryExecute(offers);
        public bool TryOfferVisitingRest(string id, Func<ServiceLocation,long?> routeCost, out string activity, out ServiceLocation place) =>
            Residents.TryOfferVisitingRest(id, routeCost, out activity, out place);
        public bool TryBookVisitingRest(string id, string activity, ServiceLocation place, out string supply) =>
            Residents.TryBookVisitingRest(id, activity, place, out supply);
        public bool ConsumeRestSupply(string id, string service) => Residents.ConsumeRestSupply(id, service);
        public bool TryReadVisitingRestLocation(string service, out ServiceLocation place) => Residents.TryReadVisitingRestLocation(service, out place);
        public bool IsRestPlaceSafe(string service) => Residents.IsRestPlaceSafe(service);
        public bool HoldsVisitingRest(string id, string service) => Residents.HoldsVisitingRest(id, service);
        public bool RestoreVisitingRest(string id, string activity, string service, string supply, bool arrived) =>
            Residents.RestoreVisitingRest(id, activity, service, supply, arrived);
        public bool EndVisitingRest(string id, string service) => Residents.EndVisitingRest(id, service);
        public void AdvanceVisitingNeeds(string id, double elapsed, bool working) => Residents.AdvanceVisitingNeeds(id, elapsed, working);
        public bool SupportsServing(string item, Func<string,string,bool> matches, string activityId = null) => Residents.SupportsServing(item, matches, activityId);
        public int FieldServingCount(string id, string item, double secondsAway, Func<string, string, bool> matches) =>
            Residents.FieldServingCount(id, item, secondsAway, matches);
        public bool TryConsumeFieldServing(string id, string item, Func<string, string, bool> matches, Func<bool> consume, out double seconds) =>
            Residents.TryConsumeFieldServing(id, item, matches, consume, out seconds);
        public bool TrySelectServing(string id, string item, Func<string,string,bool> matches, bool urgent, out string activityId) =>
            Residents.TrySelectServing(id, item, matches, urgent, out activityId);
        public bool ConsumeSelectedServing(string id, string item, string activityId, Func<string,string,bool> matches,
            string site = null, CellCoord? cell = null) => Residents.ConsumeSelectedServing(id, item, activityId, matches, site, cell);

        public bool TryBeginVisitingIntake(string id, Func<CellCoord, long?> routeCost, out IVisitingIntakeSession session) =>
            Residents.TryBeginVisitingIntake(id, routeCost, out session);

        public string VisitingRest(string id, bool force = false) => Residents.VisitingRest(id, null, out _, force);
        public bool CanResumePortableRest(string activity, double elapsed, bool completed) => Residents.CanResumePortableRest(activity, elapsed, completed);
        public bool AdvanceVisitingRest(string id, string activityId, double seconds, ref double elapsed, out bool completed) =>
            Residents.AdvanceVisitingRest(id, activityId, seconds, ref elapsed, out completed);
        public bool TryReadMealSatisfaction(string id, out double value) => Residents.TryReadMealSatisfaction(id, out value);

        public void RegisterVisitor(string id, CharacterAllegiance side) => Residents.RegisterVisitor(id, side);
        public bool BindSavedVisit(string id, CharacterAllegiance side) => Residents.ResumeVisit(id, side);
        public bool AllVisitsBound => Residents.AllVisitsBound;
        public bool EndVisit(string id) => Residents.EndVisit(id);
        public bool NeedsGuestProfile(string id) => !Residents.CanForgetOrdinaryGuest(id);
        public bool TryForgetOrdinaryGuest(string id) => Residents.TryForgetOrdinaryGuest(id);
        public void CreditHospitality(string patron, string staff) => Residents.CreditHospitality(patron, staff);
        public void RecordAdmissionOutcome(string id, string detail, CellCoord cell) =>
            Residents.RecordAdmissionOutcome(id, detail, cell);
        public void RecordHealthOutcome(string id, string detail, CellCoord cell) =>
            Residents.RecordHealthOutcome(id, detail, cell);
        public void RecordCharacterExperience(string id, string detail, CellCoord cell) =>
            Residents.RecordCharacterExperience(id, detail, cell);
        public double WorkRate(string id, string taskId) => Residents.WorkRate(id, taskId);
        public double PerformanceMultiplier(string id, string formulaId) => Residents.PerformanceMultiplier(id, formulaId);
        public double AptitudeSpeed(string id, Runtime.WorkSkillMix skills) => Residents.AptitudeSpeed(id, skills);
        public double CreditAptitude(string id, Runtime.WorkSkillMix skills, double units) => Residents.CreditAptitude(id, skills, units);
        public long TraitRevision(string id) => Residents.TraitRevision(id);
        public bool HasLivePerformanceTraits(string id) => Residents.HasLivePerformanceTraits(id);
        public bool TryPrepareRecruitment(string id, CellCoord cell, out Action enroll, out string reason) =>
            Residents.TryPrepareRecruitment(id, cell, out enroll, out reason);
        public void RecordVisitingPlunder(string id, string warehouse, CellCoord cell, int units) =>
            Residents.RecordVisitingPlunder(id, warehouse, cell, units);
        public void CancelRestoredResidentMeal(string id) => Residents.CancelRestoredResidentMeal(id);
    }
}
