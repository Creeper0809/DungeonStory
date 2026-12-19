using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public enum MovementResult { Moving, Arrived, Unreachable, Interrupted }

    // Observes the enrolled worker throughout the routine, including changes made by other systems.
    public interface IRoutineWorker
    {
        string Id { get; }
        ResidentAutonomy Autonomy { get; }
        void LearnProficiency(string skill, double xp, double ceiling);
        CellCoord Cell { get; }
        float TravelFraction { get; }
        string WorkTarget { get; }
        bool HasCargo { get; }
        bool PackedForWork => false;
        double FieldReturnSeconds => 0;
        bool Paused { get; }
        bool AwaitsDispatch { get; }
        bool HasAssignedWork { get; }
        bool IsDeliveringCargo => false;
        bool CanResumeWork { get; }
        bool CanResumeLocalActivity(bool acceptHeldCargo);
        bool CanMoveForActivity { get; }
        bool CanYieldForCare { get; }
        bool CanYieldForSurvivalCare { get; }
        bool CanApproachActivity(bool holdingCargo);
        bool CanTraverse(TraversalStep step);
        bool TryGetStepDuration(TraversalStep step, out double duration);
        void PauseForItemHandling();
    }

    public interface IResidentManualControl
    {
        bool TryPrepareControl(string actor,out string reason);
        MovementResult MoveControlled(string actor,CellCoord destination,double seconds);
        bool CanStandForControl(string actor,CellCoord cell);
        bool TryFindControlPosition(string actor,Predicate<CellCoord> matches,out CellCoord cell);
    }

    public interface IResidentSwimming
    {
        bool CanSwimAt(string actor, CellCoord cell);
        bool CanPlayAt(string actor, CellCoord cell, IReadOnlyList<string> allowedLiquids);
        bool TryFindPlayWater(string actor, CellCoord origin, int radius, IReadOnlyList<string> allowedLiquids, out CellCoord water, out CellCoord exit);
    }

    public enum ResidentPrimitiveCareKind { GroundRest, OutdoorDefecation, RoughWash }

    // World owns physical resources and pollution. Completion must spend/deposit once,
    // and invoke apply only when the physical operation can commit.
    public interface IResidentPrimitiveCare
    {
        bool CanUseAt(CellCoord cell, ResidentPrimitiveCareKind kind, string resource, int units);
        bool TryCompleteAt(CellCoord cell, ResidentPrimitiveCareKind kind, string resource, int units, Func<bool> apply);
    }

    public interface IResidentFoodPickup
    {
        // Null identifies a direct ground position; facilities use their existing interaction approach.
        string FacilityFor(string actor) => null;
        bool TryReserve(string actor, ResidentServiceRequest request, out CellCoord cell, out string item);
        // Retain the current physical claim until replacement care has committed.
        bool TrySwitchPickup(string actor, Func<bool> tryStartReplacement);
        bool TryConsume(string actor, Func<string, int, bool> apply);
        void Cancel(string actor);
    }

    // Visitors supply their own actual navigation cost without requiring a workforce registration.
    public interface IRoutedResidentFoodPickup
    {
        bool MatchesItem(string item, string filter);
        bool TryReserve(string actor, ResidentServiceRequest request, System.Func<CellCoord, long?> routeCost,
            out CellCoord destination, out string item);
    }

    public interface INaturalIntake
    {
        // Nonnegative pollution mass per liquid unit at the actual selected source.
        double ContaminationAt(CellCoord bank, string item, int units) => 0;
        bool CanDrinkAt(CellCoord bank, string item, int units);
        bool TryDrinkAt(CellCoord bank, string item, int units, Func<bool> consume);
    }

    public interface IResidentWork
    {
        bool ContainsWorker(string id);
        bool HasWork { get; }
        long ExpandedNodes { get; }
        bool TryObserveForRoutine(string id, out IRoutineWorker view);
        bool ClaimForRoutine(string id, bool restoring, Func<bool> acceptsCommands, Func<bool> mayBuildAfterDelivery);
        bool ReleaseFromRoutine(string id);
        bool InterruptForRoutine(string id);
        bool TryAssignAvailableWork(string id, FieldWork allowed);
        // The exclusive route bound applies to new restock and loose stock claims. Already
        // collected cargo, construction and shipments retain their own contracts.
        bool TryAssignAvailableWork(string id, FieldWork allowed, long haulCostLimit) =>
            TryAssignAvailableWork(id, allowed);
        void ClearEvacuationRoutes();
        bool TryPlanEvacuation(string id, Predicate<CellCoord> isSafe, bool allowSearch, out CellCoord destination, out bool deferred);
        MovementResult MoveForEvacuation(string id, CellCoord destination, double seconds);
        bool TryFindActivityPosition(string actor, Predicate<CellCoord> matches, out CellCoord cell, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork);
        bool TryFindActivityPositionAvoiding(string actor, Predicate<CellCoord> matches, Predicate<CellCoord> allowed, out CellCoord cell, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        { cell=default; return false; }
        bool TryPlanActivityPositionAvoiding(string actor, CellCoord destination, Predicate<CellCoord> allowed, out long cost, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork);
        MovementResult TryMoveForActivityAvoiding(string id, CellCoord destination, double seconds, Predicate<CellCoord> allowed, bool acceptHeldCargo=false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) => MovementResult.Unreachable;
        MovementResult TryMoveForActivity(string id, CellCoord destination, double seconds, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork);
        bool TryPlanActivityFacility(string workerId, string facilityId, out long cost, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork);
        bool TryPlanNearbyActivityFacility(string workerId, string facilityId, int maximumCells, out long cost, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        { cost = 0; return false; }
        void ReadActivityFacilityCosts(string workerId, IReadOnlyList<string> facilities, IList<long?> costs, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork);
        bool TrySelectActivityFacility(string workerId, IReadOnlyList<string> facilities, out int selected, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork);
        bool TryBeginActivityFacility(string workerId, string facilityId, out long cost, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork);
        MovementResult TryApproachFacilityForActivity(string id, string facilityId, double seconds, bool acceptHeldCargo = false, bool requireSameRoom = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork);
        MovementResult ApproachStationInRoom(string id, string facilityId, double seconds);
        void StopActivityMovement(string id);
    }
}
