using System;

namespace DungeonStory.World.Residents
{
    // The shared tree contains only rules. Each enrolled resident owns its own EvacuationState.
    internal sealed class EvacuationTree : ResidentExecutor
    {
        private enum Status { Failure, Running, Success }
        private delegate Status Node(ResidentSystem system, ResidentAgent actor, double seconds);

        private static Node Sequence(params Node[] children) => (system, actor, seconds) =>
        {
            foreach (var child in children)
            {
                var status = child(system, actor, seconds);
                if (status != Status.Success) return status;
            }
            return Status.Success;
        };
        private static Node Selector(params Node[] children) => (system, actor, seconds) =>
        {
            foreach (var child in children)
            {
                var status = child(system, actor, seconds);
                if (status != Status.Failure) return status;
            }
            return Status.Failure;
        };

        private readonly bool waitForOriginClear;
        private readonly Node root;

        internal EvacuationTree(bool waitForOriginClear = true)
        {
            this.waitForOriginClear = waitForOriginClear;
            root = Selector(Sequence(AtRefuge, WaitForAllClear),
                Sequence(FindSafeDestination, MoveToRefuge));
        }

        internal override bool Start(ResidentSystem system, ResidentAgent actor)
        {
            if (!system.Workers.InterruptForRoutine(actor.Id)) return false;
            system.BeginEscape(actor, actor.Worker.Cell, false);
            return true;
        }
        internal override bool Step(ResidentSystem system, ResidentAgent actor, double seconds)
        {
            // A failed search keeps the resident in emergency control until a route or clearance exists.
            if (root(system, actor, seconds) != Status.Success) return true;
            system.Recovered(actor);
            return false;
        }
        internal override void Stop(ResidentSystem system, ResidentAgent actor) => system.ReleaseEscape(actor);
        internal override void Capture(ResidentAgent actor, SavedResident row)
        {
            row.activityId = actor.Activity.Id;
            row.evacuationOrigin = actor.Escape.SavedOrigin;
            row.sheltering = actor.Escape.Sheltering;
        }
        internal override bool Resume(ResidentSystem system, ResidentAgent actor, SavedResident row) => system.RestoreEscape(actor, row);

        private static Status AtRefuge(ResidentSystem system, ResidentAgent actor, double seconds)
        {
            var state = actor.Escape;
            bool safe = state.Sheltering ? !system.IsDangerous(actor.Worker.Cell) : system.IsClear(actor.Worker.Cell);
            state.Sheltering = safe;
            return safe ? Status.Success : Status.Failure;
        }
        private Status WaitForAllClear(ResidentSystem system, ResidentAgent actor, double seconds)
        {
            var state = actor.Escape;
            if (state.Destination.HasValue) system.Workers.StopActivityMovement(actor.Id);
            state.Destination = null;
            state.Retry = 0;
            actor.Phase = "Sheltering";
            return system.IsClear(actor.Worker.Cell) && (!waitForOriginClear || system.IsClear(state.Origin)) ? Status.Success : Status.Running;
        }
        private static Status FindSafeDestination(ResidentSystem system, ResidentAgent actor, double seconds)
        {
            var state = actor.Escape;
            if (state.Destination.HasValue)
            {
                if (system.IsClear(state.Destination.Value)) return Status.Success;
                system.Workers.StopActivityMovement(actor.Id);
                state.Destination = null;
                actor.Phase = "Finding refuge";
            }
            state.Retry = Math.Max(0, state.Retry - seconds);
            if (state.Retry > 1e-9) return Status.Running;
            if (!system.FindRefuge(actor, out var cell, out bool deferred))
            {
                if (deferred) return Status.Running;
                actor.Phase = "No reachable refuge";
                state.Retry = .5;
                return Status.Failure;
            }
            state.Destination = cell;
            actor.Phase = "Evacuating";
            return Status.Success;
        }
        private static Status MoveToRefuge(ResidentSystem system, ResidentAgent actor, double seconds)
        {
            var state = actor.Escape;
#if DUNGEONSTORY_GRID_RENDERED_QA
            var before = actor.Worker.Cell;
#endif
            var movement = system.Workers.MoveForEvacuation(actor.Id, state.Destination.Value, seconds);
#if DUNGEONSTORY_GRID_RENDERED_QA
            if (actor.Worker.Cell != before || actor.Worker.TravelFraction > 0) system.RecordEscapeMotion(state);
#endif
            if (movement == MovementResult.Moving || movement == MovementResult.Arrived)
                return Status.Running; // Recheck refuge and incident at the next world step.
            system.Workers.StopActivityMovement(actor.Id);
            state.Destination = null;
            actor.Phase = "Finding refuge";
            return Status.Failure;
        }
    }
}
