using System;
using System.Collections.Generic;
using DungeonStory.World.Hauling;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public enum MedicalTravelRole { Caregiver, CaregiverWithCargo, Patient }

    public interface IMedicalSupply : IHaulSource<PickupReservation>
    {
        string Id { get; }
        WorkArea Area { get; }
        InventorySnapshot Inventory { get; }
        int Available(string item);
    }

    internal sealed partial class ConstructionSupply : IMedicalSupply
    {
        WorkArea IMedicalSupply.Area => Area;
        int IMedicalSupply.Available(string item) => Available(item);
    }

    public interface IMedicalWorker : IHaulWalk
    {
        string Id { get; }
        CellCoord Cell { get; }
        TraversalPolicy Policy { get; }
        bool CanDispatchForCare { get; }
        bool CanAttendBedside { get; }
        bool CanReceiveBedsideCare { get; }
        int FreeCarryUnits(string item);
        bool CanAttendWithFieldMaterial(string item, int count = 1);
        bool CanResumeClinicalWork(string heldMaterial, int count = 1);
        bool HasCarriedCareUnits(string item, int minimum);
        bool HasRetainedMedicalCargo(string item, int count);
        bool TryResumeMedicalCargo(string item, int count, out EscortWorker traveler);
        bool CanServeFromCareBag(EscortWorker escort, string item);
        bool CollectFieldMaterial(EscortWorker escort, string item, PickupReservation pickup);
        bool CollectAdditionalCareMaterial(EscortWorker escort, string item, PickupReservation pickup);
        bool ReserveFieldMaterial(string item, int count, out PickupReservation reservation);
        void PauseForItemHandling();
        void HoldForMedicine(bool held);
        void ReturnRemainingCargo();
    }

    internal sealed partial class ConstructionWorker : IMedicalWorker
    {
        TraversalPolicy IMedicalWorker.Policy => Navigation.Policy.WithCellAccess(TraversalAccessScope.Emergency);
        int IHaulWalk.WalkCost => Navigation.Policy.WalkCost;
        bool IHaulWalk.TryStepCost(CellCoord from, CellCoord to, out long cost) =>
            new HaulWalk(this).TryStepCost(from, to, out cost);
        bool IMedicalWorker.CanDispatchForCare => (!ExternalDispatch || RoutineControlled) && Duty.CanReserveEscort(false);
        bool IMedicalWorker.CanAttendBedside => Duty.CanAttendBedside;
        bool IMedicalWorker.CanReceiveBedsideCare => Duty.CanReceiveBedsideCare;
        int IMedicalWorker.FreeCarryUnits(string item) => FreeCarryUnits(item);
        bool IMedicalWorker.CanResumeClinicalWork(string heldMaterial, int count) => Duty.CanResumeClinicalWork(heldMaterial, count);
        bool IMedicalWorker.CanAttendWithFieldMaterial(string item, int count) => CanAttendWithFieldMaterial(item, count);
        bool IMedicalWorker.HasCarriedCareUnits(string item, int minimum) => HasCarriedCareUnits(item, minimum);
        bool IMedicalWorker.HasRetainedMedicalCargo(string item, int count) => HasRetainedMedicalCargo(item, count);
        bool IMedicalWorker.TryResumeMedicalCargo(string item, int count, out EscortWorker traveler) => TryResumeMedicalCargo(item, count, out traveler);
        bool IMedicalWorker.CanServeFromCareBag(EscortWorker escort, string item) => CanServeFromCareBag(escort, item);
        bool IMedicalWorker.CollectFieldMaterial(EscortWorker escort, string item, PickupReservation pickup) =>
            CollectFieldMaterial(escort, item, pickup);
        bool IMedicalWorker.CollectAdditionalCareMaterial(EscortWorker escort, string item, PickupReservation pickup) =>
            CollectAdditionalCareMaterial(escort, item, pickup);
        bool IMedicalWorker.ReserveFieldMaterial(string item, int count, out PickupReservation reservation) =>
            ReserveFieldMaterial(item, count, out reservation);
        void IMedicalWorker.HoldForMedicine(bool held) => Duty.HoldForMedicine(held);
        void IMedicalWorker.ReturnRemainingCargo() => ResetJob();
    }

    public sealed class MedicalWorkforce
    {
        private readonly ConstructionSystem system;
        private ConstructionWorkforce Crew => system.Workforce;
        internal MedicalWorkforce(ConstructionSystem system) => this.system = system;
        public NavigationService Navigation => system.Travel.Navigation;
        public bool ContainsCell(CellCoord cell) => system.Travel.Contains(cell);
        public IReadOnlyList<IMedicalWorker> Workers => Crew.Workers;
        public IReadOnlyList<IMedicalSupply> Supplies => system.Supplies;

        public bool ContainsWorker(string id) => Crew.ContainsWorker(id);
        public bool TryGet(string id, out IMedicalWorker worker)
        {
            bool found = Crew.TryGet(id, out var member);
            worker = member;
            return found;
        }
        public bool TryGetSupply(string id, out IMedicalSupply supply)
        {
            bool found = system.TryGetSupply(id, out var stock);
            supply = stock;
            return found;
        }

        public bool TryReserveMedicalTravel(string id, CellCoord destination, out EscortWorker traveler, bool patientTravel = false) =>
            Crew.TryReserveMedicalTravel(id, destination, out traveler, patientTravel);
        public bool TryResumeCollectedMedicalTravel(string id, string item, int count, out EscortWorker traveler)
        {
            traveler = null;
            return TryGet(id, out var worker) && worker.TryResumeMedicalCargo(item, count, out traveler);
        }
        public bool TryRestoreMedicalTravel(string id, out EscortWorker traveler, MedicalTravelRole role = MedicalTravelRole.Caregiver) =>
            Crew.TryRestoreMedicalTravel(id, out traveler, role);
        public bool TryReserveRescue(string rescuer, string patient, Predicate<TraversalPolicy> selectBed, out ResidentRescueCarry carry) =>
            Crew.TryReserveRescue(rescuer, patient, selectBed, out carry);
        public bool TryCarryToRefuge(string guardian, string dependent, Predicate<CellCoord> isClear,
            Func<string, bool> interruptRoutine, out CellCoord destination, out ResidentRescueCarry carry) =>
            Crew.TryCarryToRefuge(guardian, dependent, isClear, interruptRoutine, out destination, out carry);

        public bool TryRestoreRescue(string rescuer, string patient, bool carrying, out ResidentRescueCarry carry, bool allowHeldCargo = false) =>
            Crew.TryRestoreRescue(rescuer, patient, carrying, out carry, allowHeldCargo);
        public bool TryHoldMedicalRest(string patient, bool restoring = false) => Crew.TryHoldMedicalRest(patient, restoring);
        public void ReleaseMedicalRest(string patient) => Crew.ReleaseMedicalRest(patient);
    }
}
