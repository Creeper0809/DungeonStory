using System;

namespace DungeonStory.World.Residents
{
    internal sealed class ResidentFacilityUseExecutor : ResidentCareExecutor, IResidentFacilityUse
    {
        private readonly ResidentServiceRequest request;
        private readonly PrimitiveCarePolicy primitive;
        private readonly int needSlot;
        private readonly string reliefPerformance;
        private readonly double duration, reliefPerSecond;
        internal HygieneUse Hygiene { get; }
        internal long RouteCostLimit { get; }
        internal override bool CanSelectForNeedCare => Hygiene != HygieneUse.Hands;
        private readonly HygieneContact? contact;
        internal override bool IsAvailable(ResidentSystem system, ResidentAgent actor) => Hygiene switch
        {
            HygieneUse.Hands => false,
            HygieneUse.Body => actor.Needs.Hygiene.Enabled && (int)actor.Needs.Hygiene.Body >= (int)BodyCleanliness.Dusty,
            _ => true
        };
        public double Duration => duration;
        public ResidentServiceRequest Request => request;
        public string SleepingPlaceTag => request.IsSleep ? request.FacilityTag : null;
        internal override ResidentScheduleSlot ScheduleCategory => request.IsSleep ? ResidentScheduleSlot.Sleep : ResidentScheduleSlot.Anything;
        internal override bool WantsScheduledActivity(ResidentAgent actor) => needSlot >= 0 ? actor.Needs.DeficitFraction(needSlot) >= .05 : IsAvailable(null, actor);
        internal override string DecisionActionKey => request.IsSleep ? CharacterActionKeys.Rest : CharacterActionKeys.Duty;
        internal override ResidentAutonomy RequiredAutonomy => request.IsSleep
            ? ResidentAutonomy.Move | ResidentAutonomy.Sleep : ResidentAutonomy.Move;
        internal ResidentFacilityUseExecutor(ResidentServiceRequest request, int needSlot, double duration, double relief, string reliefPerformance, PrimitiveCarePolicy primitive = null,
            HygieneUse hygiene = HygieneUse.None, HygieneContact? contact = null, float maximumTravelSeconds = 0)
        {
            Hygiene = hygiene; this.contact = contact;
            RouteCostLimit = ResidentServiceRequest.TravelLimit(maximumTravelSeconds);
            this.request = request;
            this.primitive = primitive;
            this.needSlot = needSlot;
            this.reliefPerformance = reliefPerformance;
            this.duration = duration;
            reliefPerSecond = relief / duration;
        }

        internal override bool Start(ResidentSystem system, ResidentAgent actor) =>
            actor.Needs.PerformanceFactor(reliefPerformance, 0) > 0 && (system.TryBookService(actor, request, maximumRouteCost: RouteCostLimit) || primitive?.TryStart(system, actor, null, system.IsEpisodeCare(actor, this) || actor.Mood.Fixation?.Recovery.Executor == this) == true);
        internal override bool TryTakeOver(ResidentSystem system, ResidentAgent actor, ResidentActivity activity) =>
            actor.Needs.PerformanceFactor(reliefPerformance, 0) > 0 && (system.TryBookService(actor, request, activity) || primitive?.TryStart(system, actor, activity, system.IsEpisodeCare(actor, this) || actor.Mood.Fixation?.Recovery.Executor == this) == true);

        internal override bool Step(ResidentSystem system, ResidentAgent actor, double seconds)
        {
            if (actor.PrimitiveCare != null) return primitive != null && primitive.Step(system, actor, seconds, actor.Needs.PerformanceFactor(reliefPerformance, 0));
            if (!system.IsServicePlaceSafe(actor.Target, request.FacilityTag)) return false;
            var move = system.ApproachService(actor,seconds);
            if (move == MovementResult.Moving) return true;
            if (move != MovementResult.Arrived) return false;
            double factor = actor.Needs.PerformanceFactor(reliefPerformance, 0);
            if (factor <= 0) return false;
            if (!actor.UsingFacility)
            {
                if (actor.ActivitySerial == long.MaxValue) throw new InvalidOperationException("Activity occurrence serial exhausted.");
                if (!system.Services.TryBeginUse(actor.Target, actor.Id)) return false;
                actor.Item = null;
                actor.ActivitySerial++;
                actor.UsingFacility = true;
                actor.Phase = "Using facility";
                return true; // The approach may have consumed this step.
            }
            if (system.ActivityCustoms != null && system.ActivityCustoms.Advance(ResidentActivityKind.FacilityUse,
                actor.Id, actor.Activity.Id, actor.Target, null, actor.Worker.Cell, seconds, out var customLabel))
            { actor.Phase = customLabel; return true; }
            double useDuration = duration * system.BreakdownUseMultiplier(actor);
            if (actor.Elapsed + seconds + 1e-9 >= useDuration && !system.Services.TryCompleteUse(actor.Target, actor.Id))
            { actor.Phase = "Waiting for discharge space"; return true; }
            double used;
            bool completed;
            if (system.Services.DefersUseRecovery(actor.Target))
            {
                // Elapsed is durable work, while recovery and physical output commit together.
                used = Math.Min(seconds, Math.Max(0, useDuration - actor.Elapsed));
                actor.Elapsed += used;
                completed = HasCompleted(actor.Elapsed, useDuration);
                if (completed) ApplyRecovery(actor.Needs, useDuration, factor);
                system.RecordFacilityUse(needSlot, used, completed);
            }
            else used = ApplyUse(system, actor, seconds, factor, ref actor.Elapsed, out completed, useDuration);
            if (request.IsSleep) system.ObserveRest(actor, used, completed);
            if (completed)
            {
                system.CompleteHygiene(actor, Hygiene);
                if (contact.HasValue) system.ReportHygieneContact(actor.Id, contact.Value, actor.Worker.Cell);
                system.RecordFacilityVisit(actor);
                system.ActivityCustoms?.Complete(actor.Id, actor.Worker.Cell);
                system.NotifyActivityCompleted(actor, ResidentActivityKind.FacilityUse);
            }
            return !completed;
        }

        private double ApplyUse(ResidentSystem system, ResidentAgent actor, double seconds, double factor, ref double elapsed, out bool completed, double useDuration = 0)
        {
            double used = AdvanceUse(actor.Needs, seconds, factor, ref elapsed, out completed, useDuration);
            system.RecordFacilityUse(needSlot, used, completed);
            return used;
        }

        private double AdvanceUse(ResidentNeeds needs, double seconds, double factor, ref double elapsed, out bool completed, double useDuration = 0)
        {
            if (useDuration == 0) useDuration = duration;
            double used = Math.Min(seconds, Math.Max(0, useDuration - elapsed));
            ApplyRecovery(needs, used, factor);
            elapsed += used;
            completed = HasCompleted(elapsed, useDuration);
            return used;
        }

        private bool HasCompleted(double elapsed, double useDuration = 0) => (useDuration == 0 ? duration : useDuration) - elapsed <= 1e-9;

        private void ApplyRecovery(ResidentNeeds needs, double used, double factor)
        { if (needSlot >= 0) needs.Relieve(needSlot, used * reliefPerSecond * factor); }
        public bool CanVisitRest(ResidentNeeds needs) => request.IsSleep && needs.PerformanceFactor(reliefPerformance, 0) > 0;
        public bool AdvanceVisitRest(ResidentNeeds needs, double seconds, ref double elapsed, out bool completed)
        {
            completed = false;
            if (!CanVisitRest(needs) || !double.IsFinite(seconds) || seconds < 0 || !double.IsFinite(elapsed) || elapsed < 0 || elapsed >= duration) return false;
            AdvanceUse(needs, seconds, needs.PerformanceFactor(reliefPerformance, 0), ref elapsed, out completed);
            return true;
        }

        public bool TryAssistRest(ResidentSystem system, ResidentAgent actor, double seconds, ref double elapsed, out bool completed)
        {
            completed = false;
            double factor = actor.Needs.PerformanceFactor(reliefPerformance, 0);
            if (!request.IsSleep || factor <= 0 || !double.IsFinite(seconds) || seconds < 0 || !double.IsFinite(elapsed) || elapsed < 0 || elapsed >= duration) return false;
            ApplyUse(system, actor, seconds, factor, ref elapsed, out completed);
            return true;
        }

        internal override void Stop(ResidentSystem system, ResidentAgent actor)
        {
            system.ActivityCustoms?.Cancel(actor.Id);
            if (actor.PrimitiveCare != null) { primitive.Stop(system, actor); return; }
            if (request.IsSleep) system.EndRest(actor.Id, HasCompleted(actor.Elapsed, duration * system.BreakdownUseMultiplier(actor)));
            system.Services.EndVisit(actor.Target, actor.Id, false);
            system.Workers.StopActivityMovement(actor.Id);
            actor.UsingFacility = false;
        }

        internal override bool CanCapture(ResidentSystem system, ResidentAgent actor) => actor.PrimitiveCare == null;

        internal override void Capture(ResidentAgent actor, SavedResident row)
        {
            row.activityId = actor.Activity.Id;
            row.service = actor.Target;
            row.supply = actor.Item;
            row.usingFacility = actor.UsingFacility;
            row.usedSeconds = actor.Elapsed;
        }

        internal override bool Resume(ResidentSystem system, ResidentAgent actor, SavedResident row)
        {
            // After arrival the supply has already been spent; only the seat and remaining use time survive.
            var booking = row.usingFacility ? new ResidentServiceRequest(request.FacilityTag, null, request.IsSleep) : request;
            // JsonUtility serializes an absent string as an empty string.
            string supply = string.IsNullOrEmpty(row.supply) ? null : row.supply;
            double useDuration = duration * (actor.Mood.Episode?.Definition.Recovery.Executor == this ? actor.Mood.Episode.Definition.UseMultiplier : 1);
            if (row.HasMeal || !(row.usedSeconds >= 0 && row.usedSeconds < useDuration) ||
                (!row.usingFacility && row.usedSeconds != 0) ||
                !actor.Worker.CanResumeLocalActivity(system.IsEpisodeCare(actor, this) || actor.Mood.Fixation?.Recovery.Executor == this || system.IsSurvivalCare(row.activityId)) ||
                !(request.IsSleep ? system.RestoreRestPlace(actor.Id, row.activityId, row.service, supply, row.usingFacility) :
                    system.Services.TryBook(row.service, actor.Id, booking, supply, true, row.usingFacility)))
                throw new ArgumentException("Invalid facility visit or reservation for " + actor.Id);
            actor.Target = row.service;
            actor.Item = supply;
            actor.Elapsed = row.usedSeconds;
            actor.UsingFacility = row.usingFacility;
            actor.Phase = row.usingFacility ? "Using facility" : "Going to facility";
            return true;
        }
    }
}
