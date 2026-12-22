using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        private readonly List<string> careDependents = new();
        internal long DependentRevision { get; private set; }
        internal int DependentCount => careDependents.Count;
        internal string DependentAt(int index) => careDependents[index];

        private void UpdateCareDependency(ResidentAgent actor, string id = null)
        {
            id ??= actor.Id;
            const ResidentAutonomy independent = ResidentAutonomy.Move | ResidentAutonomy.Eat | ResidentAutonomy.Sleep;
            bool needsCare = actor != null && (actor.Worker.Autonomy & independent) != independent;
            if (needsCare)
            {
                if (careDependents.Contains(id)) return;
                careDependents.Add(id);
            }
            else if (!careDependents.Remove(id)) return;
            DependentRevision++;
        }

        internal void RefreshDevelopment(string id)
        {
            if (!agents.TryGetValue(id, out var actor)) return;
            UpdateCareDependency(actor);
            actor.Retry = actor.CareRetry = 0;
            WorkSettingsRevision++;
        }

        internal bool CanGuard(string child, string candidate)
        {
            if (string.IsNullOrEmpty(candidate) || candidate == child || !agents.TryGetValue(candidate, out var guardian) ||
                (guardian.Worker.Autonomy & (ResidentAutonomy.Move | ResidentAutonomy.Work)) != (ResidentAutonomy.Move | ResidentAutonomy.Work)) return false;
            return TryReadParents(child, out var parent, out var other) && (candidate == parent ||
                candidate == other && TryReadParentageBelief(child, candidate, out var belief) && belief == PregnancyBelief.ParentageKnown) ||
                ShareHousehold(child, candidate);
        }

        internal bool InterruptForFamilyEvacuation(string id)
        {
            if (!agents.TryGetValue(id, out var actor) || actor.Worker.Paused) return false;
            if (actor.ReceivingAssistedRest) EndAttendedRest(id);
            if (actor.Activity != null) EndActivity(actor);
            return Workers.InterruptForRoutine(id);
        }

        internal bool TryBookAssistedRest(string child, Func<ServiceLocation, long?> routeCost,
            out string activity, out ServiceLocation place, out string supply)
        {
            activity = supply = null;
            place = default;
            if (!agents.TryGetValue(child, out var actor) || actor.Worker.Paused || actor.Responding || IsDangerous(actor.Worker.Cell)) return false;
            var state = new ResidentDecisionContext(actor.Needs, FreeTimeFor(actor), Workers.HasWork);
            double highest = -1;
            ResidentServiceRequest selected = default;
            foreach (var care in routine.CareActivities)
            {
                if (care.Executor is not IResidentFacilityUse rest || !rest.CanVisitRest(actor.Needs) ||
                    !care.TryAssessAssistedCare(in state, out double score) ||
                    score < highest || score == highest && string.CompareOrdinal(care.Id, activity) >= 0) continue;
                var request = rest.Request;
                ServiceLocation offered = default;
                if (request.ItemTag != null && !TryFindRestPlace(child, request, routeCost, out offered)) continue;
                highest = score;
                activity = care.Id;
                place = offered;
                selected = request;
            }
            return activity != null && (place.Id == null || TryBookRestPlace(child, selected, place, out supply));
        }

        internal bool TryAttendRest(string child, string activityId, string service, ref string supply, double seconds, ref double elapsed, out bool finished, bool restoring = false)
        {
            finished = false;
            if (restoring && seconds != 0) return false;
            if (!agents.TryGetValue(child, out var actor) || actor.Worker.Paused || actor.Responding || !restoring && IsDangerous(actor.Worker.Cell) ||
                (actor.Worker.Autonomy & (ResidentAutonomy.Move | ResidentAutonomy.Sleep)) == (ResidentAutonomy.Move | ResidentAutonomy.Sleep) ||
                !(routine.FindActivity(activityId, out _)?.Executor is IResidentFacilityUse rest) || !rest.CanVisitRest(actor.Needs) ||
                (service != null && (!restoring && !IsRestPlaceSafe(service) || !HoldsVisitingRest(child, service))) ||
                (rest.Request.ItemTag != null && service == null)) return false;
            if (!actor.ReceivingAssistedRest)
            {
                if (actor.Worker.HasAssignedWork) return false;
                if (supply != null && !ConsumeRestSupply(child, service)) return false;
                supply = null;
                if (actor.Activity != null) EndActivity(actor);
                actor.ReceivingAssistedRest = true;
            }
            actor.Phase = "보호자와 수면";
            return rest.TryAssistRest(this, actor, seconds, ref elapsed, out finished);
        }

        internal void EndAttendedRest(string child)
        {
            if (!agents.TryGetValue(child, out var actor) || !actor.ReceivingAssistedRest) return;
            actor.ReceivingAssistedRest = false;
            actor.Phase = "Idle";
            actor.Retry = 0;
        }
    }
}
