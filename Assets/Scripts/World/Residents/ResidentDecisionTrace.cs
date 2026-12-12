namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        // QA-only partial methods vanish from shipping builds, including argument evaluation.
        partial void TraceScores(ResidentAgent actor, int best);
        partial void TraceMilestone();
        partial void TraceChoice(ResidentAgent actor, string kind, string activity, string target = null, double score = double.NaN);

#if DUNGEONSTORY_GRID_RENDERED_QA || UNITY_EDITOR
        public readonly struct DecisionTrace
        {
            // Tracked values are NaN unless the observer named a need or activity to follow.
            public readonly double Seconds, TrackedNeedSatisfaction, Score, TrackedActivityScore;
            public readonly string Actor, Kind, Activity, Target, Phase;
            public readonly bool HoldingWork, Carrying, Yieldable;
            internal DecisionTrace(double time, ResidentAgent actor, string kind, string activity, string target,
                double satisfaction, double score, double trackedScore)
            {
                Seconds = time; Actor = actor.Id; Kind = kind; Activity = activity; Target = target;
                TrackedNeedSatisfaction = satisfaction; Score = score; TrackedActivityScore = trackedScore; Phase = actor.Phase;
                HoldingWork = actor.Worker.HasAssignedWork; Carrying = actor.Worker.HasCargo;
                Yieldable = actor.Worker.CanYieldForCare;
            }
        }

        private System.Action<DecisionTrace> decisionTrace;
        private int traceNeed = -1, traceAction = -1;
        private double traceOrigin, traceReferenceSeconds, traceStopSeconds;
        private bool referenceObserved;

        // The observer owns the scenario: which need/activity to follow and when to sample or stop.
        public void ObserveDecisionsForQa(System.Action<DecisionTrace> observe, string trackedNeed = null, string trackedActivity = null,
            double referenceSeconds = double.PositiveInfinity, double stopSeconds = double.PositiveInfinity)
        {
            if (observe == null || decisionTrace != null) throw new System.ArgumentException("Expected one decision observer.");
            if (double.IsNaN(referenceSeconds) || double.IsNaN(stopSeconds) || stopSeconds < referenceSeconds)
                throw new System.ArgumentException("Invalid decision trace window.");
            traceNeed = -1;
            if (trackedNeed != null && !routine.TryFindNeed(trackedNeed, out traceNeed))
                throw new System.InvalidOperationException("Missing tracked need: " + trackedNeed);
            traceAction = -1;
            if (trackedActivity != null)
            {
                for (int i = 0; i < routine.Activities.Length; i++)
                    if (routine.Activities[i].Id == trackedActivity) traceAction = i;
                if (traceAction < 0) throw new System.InvalidOperationException("Missing tracked activity: " + trackedActivity);
            }
            traceReferenceSeconds = referenceSeconds;
            traceStopSeconds = stopSeconds;
            referenceObserved = false;
            decisionTrace = observe;
            traceOrigin = journalTime;
            foreach (var actor in order) TraceChoice(actor, "enrolled", actor.Activity?.Id);
        }

        partial void TraceScores(ResidentAgent actor, int best)
        {
            if (decisionTrace == null) return;
            Emit(actor, "decision", best < 0 ? null : routine.Activities[best].Id, null,
                best < 0 ? 0 : decisionScores[best], traceAction < 0 ? double.NaN : decisionScores[traceAction]);
        }

        partial void TraceChoice(ResidentAgent actor, string kind, string activity, string target, double score)
        {
            if (decisionTrace != null) Emit(actor, kind, activity, target, score, double.NaN);
        }

        partial void TraceMilestone()
        {
            if (decisionTrace == null) return;
            double elapsed = journalTime - traceOrigin;
            if (!referenceObserved && elapsed >= traceReferenceSeconds - 1e-7)
            {
                foreach (var actor in order) TraceChoice(actor, "reference", actor.Activity?.Id, actor.Target);
                referenceObserved = true;
            }
            if (elapsed > traceStopSeconds) decisionTrace = null;
        }

        private void Emit(ResidentAgent actor, string kind, string activity, string target, double score, double trackedScore)
        {
            decisionTrace(new DecisionTrace(journalTime - traceOrigin, actor, kind, activity, target,
                traceNeed < 0 ? double.NaN : actor.Needs.SatisfactionFraction(traceNeed), score, trackedScore));
        }
#endif
    }
}
