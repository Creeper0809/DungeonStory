using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public interface ICaptiveMealSupply
    {
        bool TryReserve(string captive, string prison, CellCoord cell, out ICaptiveMeal meal);
        bool TryRestore(string captive, string prison, CellCoord cell, string item, string activity, out ICaptiveMeal meal);
    }

    // A reservation retains its stock until successful intake or release. Failed completion must not consume it.
    public interface ICaptiveMeal
    {
        string ItemId { get; }
        string ActivityId { get; }
        double DurationSeconds { get; }
        bool IsValid { get; }
        bool TryComplete();
        bool Release();
    }

    public readonly struct CaptiveMealCompletion
    {
        public string CharacterId { get; }
        public string PrisonId { get; }
        public CellCoord Cell { get; }
        public long Serial { get; }
        public string ItemId { get; }
        public string ActivityId { get; }

        internal CaptiveMealCompletion(string characterId, string prisonId, CellCoord cell, long serial, string itemId, string activityId)
        { CharacterId = characterId; PrisonId = prisonId; Cell = cell; Serial = serial; ItemId = itemId; ActivityId = activityId; }
    }

    public interface IPrisonTerms
    {
        int Places { get; }
        int InterviewsForConsent { get; }
        double InterviewInterval { get; }
        double SurrenderHealth { get; }
        string FormId { get; }
        string WorkPerformance { get; }
        string SecondaryWorkSkill { get; }
        string CarryPerformance { get; }
        string Product { get; }
    }

    public interface IPrisonPlace
    {
        string Id { get; }
        bool IsOperational { get; }
        IPrisonTerms Terms { get; }
        bool ContainsWorkCell(CellCoord cell);
        PathResult FindApproach(CellCoord cell, NavigationService navigation, TraversalPolicy policy);
        int AdvancePrisonWork(double seconds, ref double fraction, out double workedSeconds);
    }

    public interface ICustodyGuard
    {
        string Id { get; }
        CellCoord Cell { get; }
        double Walking { get; }
        TraversalPolicy Policy { get; }
        MovementResult MoveTo(CellCoord cell, ref double seconds);
        bool FollowStep(TraversalStep step, float fraction, bool complete);
        void ClearSharedStep();
        void Release();
    }

    public interface ICustodyAccess
    {
        bool TryGet(string prisonId, out IPrisonPlace prison);
        bool TryReserveEscort(string id, CellCoord pickup, out ICustodyGuard guard, Predicate<TraversalPolicy> canDeliver);
        bool TryReserveAvailableEscort(CellCoord pickup, out ICustodyGuard guard, Predicate<string> available, Predicate<TraversalPolicy> canDeliver);
        // A valid legacy assignment can return no guard when the worker is too young to escort.
        bool TryRestoreEscort(string id, CellCoord? joinedAt, bool allowObsoleteAssignment, out ICustodyGuard guard);
    }

    // The player can manage an escort. The world retains custody of admission, conversion and save transactions.
    public sealed class Captivity
    {
        private readonly CustodySimulation simulation;
        internal Captivity(CustodySimulation simulation) => this.simulation = simulation;
        public IReadOnlyList<CaptiveView> Prisoners => simulation.Prisoners;
        public long PoseRevision => simulation.PoseRevision;
        public long OccupancyRevision => simulation.OccupancyRevision;
        public int Occupied(string prisonId) => simulation.Occupied(prisonId);
        public bool HasVacancy(string prisonId) => simulation.HasVacancy(prisonId);
        public bool TryRead(string id, out CaptiveView view) => simulation.TryRead(id, out view);
        public bool TryAssignEscort(string id, string resident, out string reason) => simulation.TryAssignEscort(id, resident, out reason);
        public bool TryReleaseEscort(string id, string resident, out string reason) => simulation.TryReleaseEscort(id, resident, out reason);
        public bool TryResumeEscortDispatch(string id, out string reason) => simulation.TryResumeEscortDispatch(id, out reason);
    }
}
