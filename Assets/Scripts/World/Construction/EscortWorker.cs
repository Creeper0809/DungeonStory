using System;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    // Custody and medical orders reserve the worker before driving movement.
    public sealed class EscortWorker : DungeonStory.World.Runtime.ICustodyGuard
    {
        private readonly ConstructionWorker worker;
        private readonly WorldActor actor;
        private readonly IActorTravelWorld world;
        public string Id => actor.Id;
        public CellCoord Cell => actor.Cell;
        internal bool Medical { get; }
        internal CellCoord? NextCell => worker.Navigation.NextCell;
        internal float Fraction => worker.Navigation.Fraction;
        internal float Lift => worker.Navigation.Lift;
        public double Walking => worker.Escort == this ? worker.Navigation.Walking : 0;
        public TraversalPolicy Policy => worker.Navigation.Policy.WithCellAccess(TraversalAccessScope.Emergency);
        internal CellCoord? SharedNextCell { get; private set; }
        internal float SharedFraction { get; private set; }
        internal float SharedLift { get; private set; }
        private TraversalStep? sharedStep;
        internal void CopyMovementPath(System.Collections.Generic.List<TraversalStep> destination)
        {
            if (sharedStep.HasValue) destination.Add(sharedStep.Value);
            else worker.Navigation.CopyMovementPath(destination);
        }

        internal EscortWorker(ConstructionWorker worker, WorldActor actor, IActorTravelWorld world, bool medical)
        {
            this.worker = worker;
            this.actor = actor;
            this.world = world;
            Medical = medical;
        }

        public MovementResult MoveTo(CellCoord cell, ref double seconds) => MoveTo(cell, ref seconds, null);

        internal MovementResult MoveTo(CellCoord destination, ref double seconds, WorldActor passenger)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (worker.Escort != this) return MovementResult.Interrupted;
            if (Walking <= 0) return MovementResult.Unreachable;
            ClearSharedStep();
            if (passenger != null && (passenger.Cell != Cell || passenger.IsVisiting))
                return MovementResult.Interrupted;
            return worker.Navigation.MoveForActivity(world, destination, ref seconds, passenger, externalDuty:true);
        }

        internal bool TryGetStepDuration(TraversalStep step, out double duration)
        {
            duration = 0;
            return Walking > 0 && step.From == Cell &&
                world.Navigation.TryGetStepDuration(step, Policy, out duration);
        }

        public bool FollowStep(TraversalStep step, float fraction, bool complete)
        {
            if (!TryGetStepDuration(step, out _) || !float.IsFinite(fraction) || fraction < 0 || fraction > 1)
                return false;
            worker.Navigation.TransferToExternalMovement();
            if (complete)
            {
                actor.CompleteStep(step);
                ClearSharedStep();
            }
            else
            {
                SharedNextCell = step.To;
                sharedStep = step;
                SharedFraction = (float)step.PositionFraction(fraction);
                SharedLift = (float)step.PositionLift(fraction);
            }
            return true;
        }

        public void ClearSharedStep()
        {
            SharedNextCell = null;
            sharedStep = null;
            SharedFraction = 0;
            SharedLift = 0;
        }

        public void Release() => worker.Duty.ReleaseEscort(this);
    }
}
