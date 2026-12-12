using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public readonly struct ResidentStationWorkToken : IEquatable<ResidentStationWorkToken>
    {
        public readonly string Kind, Station, Work;
        public ResidentStationWorkToken(string kind, string station, string work)
        {
            if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(station) || string.IsNullOrWhiteSpace(work))
                throw new ArgumentException("Incomplete station work identity.");
            Kind = kind; Station = station; Work = work;
        }
        public bool Equals(ResidentStationWorkToken other) => Kind == other.Kind && Station == other.Station && Work == other.Work;
        public override bool Equals(object other) => other is ResidentStationWorkToken token && Equals(token);
        public override int GetHashCode() => HashCode.Combine(Kind, Station, Work);
    }

    // Only identity crosses the boundary. Progress, resources and safe handoff remain with the provider.
    public interface IResidentResumableStationWork
    {
        bool TryCaptureWork(string resident, out ResidentStationWorkToken token);
        bool HasWork(string resident, in ResidentStationWorkToken token);
        bool TryResumeWork(string resident, in ResidentStationWorkToken token, Func<string, bool> canReach);
    }

    // The resident asks for its assignment and reports presence. The service session never drives the resident.
    public interface IResidentTargetedStationWork
    {
        bool CanClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach);
        bool TryClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach);
    }

    // Providers expose available work addresses; Residents chooses by the existing
    // movement costs. Querying never claims inputs or a worker. False means this
    // provider owns a different selection policy; true with no rows means no work.
    public interface IResidentStationCandidates : IResidentTargetedStationWork
    {
        bool TryReadCandidateStations(string resident, string kind, List<string> stations);
    }

    public interface IResidentStationWork
    {
        IReadOnlyList<(string kind, StationDutyOptions options)> Duties { get; }
        bool HasStationWork { get; }
        bool TryGetCommittedWorkKind(string residentId, out string workId);
        bool TryClaimStation(string residentId, string workId, Func<string, bool> canReach);
        void ReleaseStationClaim(string residentId);
        bool TryGetAssignedStation(string residentId, out string facilityId);
        void ReportPresence(string residentId, string facilityId, CellCoord? stand);
        void ReportUnreachable(string residentId, string facilityId);
    }

    public interface IResidentStationCargo
    {
        bool AcceptsHeldCargo(string resident, string kind);
    }

    public readonly struct StationDutyOptions
    {
        internal readonly bool SameRoom, RequiresCommitment;
        internal readonly string Phase;
        internal readonly string DisplayName;
        internal readonly int DefaultPriority;
        internal readonly Func<string, string, string> PreparationDuty;

        public StationDutyOptions(bool sameRoom, bool requiresCommitment, string phase)
            : this(sameRoom, requiresCommitment, phase, null, 3) { }

        public StationDutyOptions(bool sameRoom, bool requiresCommitment, string phase, string displayName, int defaultPriority = 3,
            Func<string, string, string> preparationDuty = null)
        {
            if (string.IsNullOrWhiteSpace(phase)) throw new ArgumentException("Missing station duty phase.", nameof(phase));
            if (displayName != null && string.IsNullOrWhiteSpace(displayName) || defaultPriority < 0 || defaultPriority > ResidentWorkKinds.MaximumPriority)
                throw new ArgumentException("Invalid station duty work settings.");
            SameRoom = sameRoom;
            RequiresCommitment = requiresCommitment;
            Phase = phase;
            DisplayName = displayName;
            DefaultPriority = defaultPriority;
            PreparationDuty = preparationDuty;
        }
    }

    internal sealed class ResidentStationDuty : ResidentExecutor
    {
        internal override ResidentScheduleSlot ScheduleCategory => ResidentScheduleSlot.Work;
        internal override ResidentAutonomy RequiredAutonomy => ResidentAutonomy.Work;
        internal static readonly ResidentActivity Activity = new("station-duty", new ResidentStationDuty(), 0,
            Array.Empty<ResidentConsideration>());
        internal override bool CanCapture(ResidentSystem system, ResidentAgent actor) => StillAssigned(system, actor);
        private static bool StillAssigned(ResidentSystem system, ResidentAgent actor) =>
            actor.StationKind == null || !actor.StationOptions.RequiresCommitment ||
            system.StationWork.TryGetCommittedWorkKind(actor.Id, out var kind) && kind == actor.StationKind;
        internal override void Capture(ResidentAgent actor, SavedResident row)
        {
            row.activityId = Activity.Id;
            row.stationWorkKind = actor.StationKind;
        }

        internal override bool Resume(ResidentSystem system, ResidentAgent actor, SavedResident row)
        {
            if (row.HasMeal || row.HasVisit || !system.TryGetStationOptions(row.stationWorkKind, out var options))
                throw new ArgumentException("Invalid saved station duty.");
            if (options.RequiresCommitment &&
                (!actor.Worker.CanResumeLocalActivity(system.AcceptsHeldStationCargo(actor.Id, row.stationWorkKind)) ||
                 actor.WorkPolicy.Priority(row.stationWorkKind) == 0 && !row.reconsiderWork))
                throw new ArgumentException("Saved station worker has conflicting work: " + actor.Id);
            actor.StationKind = row.stationWorkKind;
            actor.StationOptions = options;
            return true; // Shop orders and their station reservations restore after residents.
        }

        internal override bool Start(ResidentSystem system, ResidentAgent actor)
        {
            if (system.StationWork == null || !system.StationWork.TryGetAssignedStation(actor.Id, out var target)) return false;
            actor.WorkResumption.Observe(system.StationWork, actor.Id);
            var movement = Approach(system, actor, target, 0);
            if (movement == MovementResult.Unreachable) system.StationWork.ReportUnreachable(actor.Id, target);
            if (movement != MovementResult.Moving && movement != MovementResult.Arrived) return false;
            actor.Target = target;
            actor.Phase = "Walking to station";
            if (movement == MovementResult.Arrived && actor.StationOptions.RequiresCommitment)
            {
                system.StationWork.ReportPresence(actor.Id, target, actor.Worker.Cell);
                actor.Phase = actor.StationOptions.Phase;
            }
            return true;
        }
        internal override bool Step(ResidentSystem system, ResidentAgent actor, double elapsed)
        {
            if (!StillAssigned(system, actor) || !system.StationWork.TryGetAssignedStation(actor.Id, out var station)) return false;
            actor.WorkResumption.Observe(system.StationWork, actor.Id);
            if (station != actor.Target)
            {
                if (actor.Target != null) system.StationWork.ReportPresence(actor.Id, actor.Target, null);
                actor.Target = station;
            }
            var movement = Approach(system, actor, station, elapsed);
            if (movement == MovementResult.Unreachable) system.StationWork.ReportUnreachable(actor.Id, station);
            bool ready = movement == MovementResult.Arrived;
            system.StationWork.ReportPresence(actor.Id, station, ready ? actor.Worker.Cell : (CellCoord?)null);
            actor.Phase = ready ? actor.StationOptions.Phase : "Walking to station";
            return ready || movement == MovementResult.Moving;
        }
        private static MovementResult Approach(ResidentSystem system, ResidentAgent actor, string target, double elapsed) =>
            system.Workers.TryApproachFacilityForActivity(actor.Id, target, elapsed,
                acceptHeldCargo: system.AcceptsHeldStationCargo(actor.Id, actor.StationKind),
                requireSameRoom: actor.StationOptions.SameRoom);
        internal override void Stop(ResidentSystem system, ResidentAgent actor)
        {
            actor.WorkResumption.Observe(system.StationWork, actor.Id);
            actor.WorkResumption.Suspend(system.StationWork, actor.Id);
            if (StillAssigned(system, actor))
            {
                if (actor.Target != null) system.StationWork.ReportPresence(actor.Id, actor.Target, null);
                system.StationWork.ReleaseStationClaim(actor.Id);
            }
            actor.StationKind = null;
            system.Workers.StopActivityMovement(actor.Id);
        }
    }
}
