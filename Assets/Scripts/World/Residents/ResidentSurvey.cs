using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public interface IResidentSurveyWork
    {
        bool HasAvailableWork(string resident);
        bool TryBegin(string resident, CellCoord origin, Predicate<CellCoord> canReach, out CellCoord destination);
        bool TryReadDestination(string resident, out CellCoord destination);
        bool TryContinue(string resident, CellCoord origin, Predicate<CellCoord> canReach, out CellCoord destination);
        Predicate<CellCoord> TraversalAllowed { get; }
        void Release(string resident);
    }

    internal sealed class ResidentSurveyExecutor : ResidentExecutor
    {
        internal static readonly ResidentSurveyExecutor Instance = new();
        internal override ResidentScheduleSlot ScheduleCategory => ResidentScheduleSlot.Work;
        internal override ResidentAutonomy RequiredAutonomy => ResidentAutonomy.Work;
        internal override bool IsAvailable(ResidentSystem system, ResidentAgent actor) =>
            system.SurveyWork?.HasAvailableWork(actor.Id) == true;

        private static bool CanReach(ResidentSystem system, ResidentAgent actor, CellCoord cell) =>
            !system.IsDangerous(cell) && system.Workers.TryPlanActivityPositionAvoiding(actor.Id,
                cell, system.SurveyWork.TraversalAllowed, out _, TraversalAccessScope.Survey);

        internal override bool Start(ResidentSystem system, ResidentAgent actor)
        {
            if (!actor.Worker.CanMoveForActivity || !IsAvailable(system, actor) ||
                !system.SurveyWork.TryBegin(actor.Id, actor.Worker.Cell, cell => CanReach(system, actor, cell), out _)) return false;
            actor.Phase = "지하 조사";
            return true;
        }

        internal override bool Step(ResidentSystem system, ResidentAgent actor, double elapsed)
        {
            if (!system.SurveyWork.TryReadDestination(actor.Id, out var destination) || system.IsDangerous(destination)) return false;
            var result = system.Workers.TryMoveForActivityAvoiding(actor.Id, destination, elapsed,
                system.SurveyWork.TraversalAllowed, accessScope: TraversalAccessScope.Survey);
            if (result == MovementResult.Moving) return true;
            if (result != MovementResult.Arrived) return false;
            return system.SurveyWork.TryContinue(actor.Id, actor.Worker.Cell, cell => CanReach(system, actor, cell), out _);
        }

        internal override void Stop(ResidentSystem system, ResidentAgent actor)
        {
            system.SurveyWork?.Release(actor.Id);
            system.Workers.StopActivityMovement(actor.Id);
        }
        // Exploration stores the request. A new utility decision reacquires it after loading.
    }

    public sealed partial class ResidentSystem
    {
        internal IResidentSurveyWork SurveyWork { get; set; }
        public bool CanObserveSurroundings(string id) => id != null && agents.TryGetValue(id, out var actor) &&
            !actor.ReceivingAssistedRest &&
            !(actor.UsingFacility && actor.Activity?.Executor is IResidentFacilityUse rest && rest.Request.IsSleep) &&
            actor.PrimitiveCare is not { Arrived: true, Kind: ResidentPrimitiveCareKind.GroundRest };
    }
}
