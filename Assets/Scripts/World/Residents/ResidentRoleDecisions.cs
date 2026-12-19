using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        private ResidentNeeds GetCharacterNeeds(string id, CharacterProfile profile) =>
            profile.Needs ??= new ResidentNeeds(routine, profile.Traits, id, performance, readLiveContext,
                () => profile.Hygiene.Read(journalTime, routine?.Hygiene));

        internal CharacterRoleTree RoleTree(CharacterRoleKind role) =>
            routine == null ? CharacterRoleTree.WithoutNeeds(role) : routine.RoleTree(role);

        internal void AdvanceVisitingNeeds(string id, double elapsed, bool working)
        {
            if (!(elapsed >= 0) || !double.IsFinite(elapsed)) throw new ArgumentOutOfRangeException(nameof(elapsed));
            if (!profiles.TryGetValue(id, out var profile) || agents.ContainsKey(id))
                throw new InvalidOperationException("No visiting character: " + id);
            profile.Impressions.Advance(elapsed);
            if (routine == null) return;
            var needs = GetCharacterNeeds(id, profile);
            needs.Advance(elapsed, working);
            needs.AdvanceVisitorExposure(elapsed, bindExposure);
        }

        internal bool SupportsServing(string item, Func<string,string,bool> matches, string activityId = null)
        {
            if (routine == null || item == null || matches == null) return false;
            foreach (var activity in routine.Activities)
                if ((activityId == null || activity.Id == activityId) &&
                    activity.Executor is IResidentServing serving && serving.AcceptsItem(item, matches)) return true;
            return false;
        }

        internal bool TrySelectServing(string id, string item, Func<string,string,bool> matches, bool urgent, out string activityId)
        {
            activityId = null;
            if (routine == null || item == null || matches == null || !profiles.TryGetValue(id, out var profile) ||
                (agents.ContainsKey(id) && !expedition.ContainsKey(id))) return false;
            var needs = GetCharacterNeeds(id, profile);
            var state = new ResidentDecisionContext(needs, IsFreeTime, false);
            return TrySelectServingCandidate(id, item, matches, needs, in state, urgent, out _, out activityId, out _);
        }

        private bool TrySelectServingCandidate(string id, string item, Func<string,string,bool> matches,
            ResidentNeeds needs, in ResidentDecisionContext state, bool urgent, out IResidentServing serving,
            out string activityId, out double urgency)
        {
            serving = null;
            activityId = null;
            urgency = double.NegativeInfinity;
            foreach (var activity in routine.Activities)
            {
                if (activity.Executor is not IResidentServing candidate || !candidate.AcceptsItem(item, matches) ||
                    !candidate.CanApplyServing(this, id, needs)) continue;
                double score = 1 - candidate.Satisfaction(needs);
                if (urgent && (candidate.Satisfaction(needs) >= 1 || !activity.HasCareSignal ||
                    !activity.TryAssessAssistedCare(in state, out score))) continue;
                if (serving == null || score > urgency || score == urgency && string.CompareOrdinal(activity.Id, activityId) < 0)
                { serving = candidate; activityId = activity.Id; urgency = score; }
            }
            return serving != null;
        }

        private bool CanConsumeServing(string id, string item, string activityId, Func<string,string,bool> matches)
        {
            if (routine == null || item == null || activityId == null || matches == null ||
                !profiles.TryGetValue(id, out var profile) || (agents.ContainsKey(id) && !expedition.ContainsKey(id))) return false;
            return routine.FindActivity(activityId, out _)?.Executor is IResidentServing serving &&
                serving.AcceptsItem(item, matches) && serving.CanApplyServing(this, id, GetCharacterNeeds(id, profile));
        }

        internal bool ConsumeSelectedServing(string id, string item, string activityId, Func<string,string,bool> matches,
            string site = null, CellCoord? location = null)
        {
            if ((site != null) != location.HasValue) throw new ArgumentException("Supply both the dining site and cell.");
            if (!CanConsumeServing(id, item, activityId, matches)) return false;
            var serving = (IResidentServing)routine.FindActivity(activityId, out _).Executor;
            serving.ApplyServing(this, id, GetCharacterNeeds(id, profiles[id]), item);
            var cell = location ?? LocateCharacter?.Invoke(id);
            Publish(serving.ServingEvent, id, item, cell ?? default, personal: profiles[id].Journal, site: site, localWitnesses: cell.HasValue && !expedition.ContainsKey(id));
            return true;
        }

        internal bool TryReadMealSatisfaction(string id, out double satisfaction)
        {
            satisfaction = 0;
            if (routine == null || !profiles.TryGetValue(id, out var profile)) return false;
            if (!routine.TryFindNeed(routine.MealSatisfactionNeed, out int slot)) return false;
            satisfaction = GetCharacterNeeds(id, profile).SatisfactionFraction(slot);
            return true;
        }

        private bool TryReadFieldResident(string id, out ResidentAgent actor)
        {
            actor = null;
            return routine != null && id != null && !expedition.ContainsKey(id) && !capturedResidents.ContainsKey(id) &&
                agents.TryGetValue(id, out actor) && !actor.Worker.Paused &&
                actor.CanAct(ResidentWorkExecutor.Instance) && actor.Mood.AcceptsRoutineCommands();
        }

        internal int FieldServingCount(string id, string item, double secondsAway, Func<string, string, bool> matches)
        {
            if (string.IsNullOrWhiteSpace(item) || matches == null || !(secondsAway > 0) || !double.IsFinite(secondsAway) ||
                !TryReadFieldResident(id, out var actor)) return 0;
            long total = 0;
            for (int slot = 0; slot < routine.Needs.Length; slot++)
            {
                int count = 0;
                foreach (var activity in routine.Activities)
                    if (activity.Executor is ResidentConsumeExecutor serving && serving.FieldNeedSlot == slot &&
                        actor.CanAct(serving) && serving.AcceptsItem(item, matches))
                        count = Math.Max(count, serving.FieldServingCount(this, actor, secondsAway));
                // One consumption applies one purpose. Distinct needs require separate units;
                // alternate activities for the same need must not be counted twice.
                total += count;
            }
            return total <= int.MaxValue ? (int)total : 0;
        }

        internal bool TryConsumeFieldServing(string id, string item, Func<string, string, bool> matches,
            Func<bool> consume, out double seconds)
        {
            seconds = 0;
            if (string.IsNullOrWhiteSpace(item) || matches == null || consume == null || !TryReadFieldResident(id, out var actor) ||
                actor.Responding || actor.Escape != null || actor.UsingFacility || actor.ReceivingAssistedRest || actor.RestaurantMeal || actor.PickupMeal ||
                actor.NaturalIntakeTarget.HasValue || Services.HoldsSeat(id) ||
                actor.Activity != null && actor.Activity.Executor != ResidentWorkExecutor.Instance) return false;
            var state = new ResidentDecisionContext(actor.Needs, IsFreeTime, false);
            ResidentConsumeExecutor selected = null;
            string selectedId = null;
            double best = double.NegativeInfinity;
            foreach (var activity in routine.Activities)
            {
                if (activity.Executor is not ResidentConsumeExecutor serving || !actor.CanAct(serving) ||
                    !serving.AcceptsItem(item, matches) || !serving.CanServeInField(this, actor) ||
                    serving.Satisfaction(actor.Needs) > .5 || !activity.HasCareSignal ||
                    !activity.TryAssessAssistedCare(in state, out double urgency)) continue;
                if (selected != null && (urgency < best || urgency == best && string.CompareOrdinal(activity.Id, selectedId) >= 0)) continue;
                selected = serving; selectedId = activity.Id; best = urgency;
            }
            if (selected == null || !consume()) return false;
            selected.ApplyServing(this, actor, item, selected.FieldServingDetail);
            seconds = selected.FieldServingSeconds;
            return true;
        }

        internal string VisitingRest(string id, Func<ServiceLocation, long?> routeCost, out ServiceLocation place, bool force = false)
        {
            place = default;
            if (routine == null || !profiles.TryGetValue(id, out var profile) || (profile.Allegiance == CharacterAllegiance.Ally && !expedition.ContainsKey(id))) return null;
            var needs = GetCharacterNeeds(id, profile);
            var state = new ResidentDecisionContext(needs, IsFreeTime, false);
            ResidentActivity best = null;
            bool preferred = false;
            double bestScore = 0;
            foreach (var activity in routine.Activities)
            {
                if (activity.Executor is not IResidentFacilityUse rest || !rest.CanVisitRest(needs) || !activity.HasCareSignal) continue;
                bool survival = activity.PrefersCare(in state);
                if (!force && !survival && !activity.NeedsCare(in state)) continue;
                double score = activity.Score(in state);
                if (!activity.RanksAbove(survival, score, best, preferred, bestScore)) continue;
                if (routeCost == null)
                {
                    // The fort supplies a post and bed coordinate, with no local consumable stock.
                    if (rest.Request.ItemTag != null) continue;
                }
                else
                {
                    if (!TryFindRestPlace(id, rest.Request, routeCost, out var offered)) continue;
                    place = offered;
                }
                best = activity;
                preferred = survival;
                bestScore = score;
            }
            return best?.Id;
        }

        internal bool TryBookVisitingRest(string id, string activity, ServiceLocation place, out string supply)
        {
            supply = null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(activity) || string.IsNullOrWhiteSpace(place.Id) ||
                routine?.FindActivity(activity, out _)?.Executor is not IResidentFacilityUse rest ||
                !profiles.TryGetValue(id, out var profile) || profile.Allegiance == CharacterAllegiance.Ally ||
                !rest.CanVisitRest(GetCharacterNeeds(id, profile))) return false;
            RefreshSleepingPlaces();
            if (!sleepLocations.TryGetValue(place.Id, out var current) || current.Cell != place.Cell ||
                !CanUseSleepingPlace(id, place.Id) || !IsServicePlaceSafe(current)) return false;
            return TryBookRestPlace(id, rest.Request, place, out supply);
        }

        private bool TryBookRestPlace(string id, ResidentServiceRequest request, ServiceLocation place, out string supply) =>
            Services.TryOffer(place.Id, request, out supply) && Services.TryBook(place.Id, id, request, supply);

        internal bool TryOfferVisitingRest(string id, Func<ServiceLocation,long?> routeCost, out string activity, out ServiceLocation place)
        {
            place = default;
            activity = routeCost == null ? null : VisitingRest(id, routeCost, out place);
            return activity != null;
        }

        private bool TryFindRestPlace(string id, ResidentServiceRequest request, Func<ServiceLocation, long?> routeCost, out ServiceLocation place)
        {
            place = default;
            RefreshSleepingPlaces();
            long bestCost = long.MaxValue;
            foreach (var bed in sleepLocations.Values)
            {
                if (!CanUseSleepingPlace(id, bed.Id) || !IsServicePlaceSafe(bed) || !Services.TryOffer(bed.Id, request, out _)) continue;
                var cost = routeCost(bed);
                if (!cost.HasValue || cost.Value > bestCost ||
                    cost.Value == bestCost && place.Id != null && string.CompareOrdinal(bed.Id, place.Id) >= 0) continue;
                bestCost = cost.Value;
                place = bed;
            }
            return place.Id != null;
        }

        internal bool IsServicePlaceSafe(ServiceLocation place) => !IsDangerous(place.Cell);

        internal bool IsServicePlaceSafe(string service, string facilityTag)
        {
            if (service == null) return false;
            return GetServiceLocations(facilityTag).byId.TryGetValue(service, out var place) && IsServicePlaceSafe(place);
        }

        private (System.Collections.Generic.List<ServiceLocation> ordered, System.Collections.Generic.Dictionary<string, ServiceLocation> byId) GetServiceLocations(string facilityTag)
        {
            if (layout != Services.LayoutRevision)
            {
                locationsByTag.Clear();
                layout = Services.LayoutRevision;
            }
            string group = facilityTag ?? string.Empty;
            if (!locationsByTag.TryGetValue(group, out var locations))
            {
                locations = (new System.Collections.Generic.List<ServiceLocation>(), new System.Collections.Generic.Dictionary<string, ServiceLocation>(StringComparer.Ordinal));
                Services.ReadLocations(facilityTag, locations.ordered);
                locations.ordered.Sort((left, right) => left.Cell.X.CompareTo(right.Cell.X));
                foreach (var place in locations.ordered) locations.byId.TryAdd(place.Id, place);
                locationsByTag.Add(group, locations);
            }
            return locations;
        }

        internal bool IsRestPlaceSafe(string service) =>
            TryReadVisitingRestLocation(service, out var place) && IsServicePlaceSafe(place);

        internal bool TryReadVisitingRestLocation(string service, out ServiceLocation place)
        {
            RefreshSleepingPlaces();
            place = default;
            return service != null && sleepLocations.TryGetValue(service, out place);
        }

        internal bool HoldsVisitingRest(string id, string service)
        {
            RefreshSleepingPlaces();
            if (service == null || !sleepLocations.TryGetValue(service, out var bed)) return false;
            for (int slot = 0; slot < bed.Capacity; slot++)
                if (Services.SeatHolder(service, slot) == id) return true;
            return false;
        }

        internal bool RestoreVisitingRest(string id, string activity, string service, string supply, bool arrived)
        {
            if (!profiles.TryGetValue(id, out var profile) || (profile.Allegiance == CharacterAllegiance.Ally && !expedition.ContainsKey(id))) return false;
            return RestoreRestPlace(id, activity, service, supply, arrived);
        }

        internal bool RestoreRestPlace(string id, string activity, string service, string supply, bool arrived)
        {
            if (string.IsNullOrWhiteSpace(activity) || string.IsNullOrWhiteSpace(service) ||
                routine?.FindActivity(activity, out _)?.Executor is not IResidentFacilityUse rest || !rest.Request.IsSleep) return false;
            if (arrived && supply != null) return false;
            var request = rest.Request;
            if (arrived && request.ItemTag != null) request = new ResidentServiceRequest(request.FacilityTag, null, true);
            return Services.TryBook(service, id, request, supply, restoring: true, resumingUse: arrived);
        }

        internal bool ConsumeRestSupply(string id, string service) => Services.TryBeginUse(service, id);

        internal bool EndVisitingRest(string id, string service) => Services.EndVisit(service, id, false);

        internal bool CanResumePortableRest(string activity, double elapsed, bool completed)
        {
            if (routine?.FindActivity(activity, out _)?.Executor is not IResidentFacilityUse rest ||
                !rest.Request.IsSleep || !double.IsFinite(elapsed) || elapsed < 0 || elapsed > rest.Duration + 1e-9) return false;
            return completed == (rest.Duration - elapsed <= 1e-9);
        }

        internal bool AdvanceVisitingRest(string id, string activityId, double seconds, ref double elapsed, out bool completed)
        {
            completed = false;
            if (routine == null || !profiles.TryGetValue(id, out var profile) || (profile.Allegiance == CharacterAllegiance.Ally && !expedition.ContainsKey(id))) return false;
            var activity = routine.FindActivity(activityId, out _);
            return activity?.Executor is IResidentFacilityUse rest && rest.AdvanceVisitRest(GetCharacterNeeds(id, profile), seconds, ref elapsed, out completed);
        }

    }
}
