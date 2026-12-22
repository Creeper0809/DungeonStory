using System;
using System.Collections.Generic;
using DungeonStory.World.Relationships;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public sealed class ResidentRoutine
    {
        internal HygieneDefinition Hygiene { get; }
        public bool IsMealItem(string item, Func<string, string, bool> matches)
        {
            if (matches == null) throw new ArgumentNullException(nameof(matches));
            if (string.IsNullOrEmpty(item)) return false;
            foreach (var activity in activities)
                if (activity.Executor is ResidentConsumeExecutor consume && consume.VisitingPickupCountsAsMeal && consume.AcceptsItem(item, matches)) return true;
            return false;
        }
        internal readonly string Id;
        internal ResidentJournalRules Journal { get; }
        internal PartnershipRules PartnershipRules { get; }
        private readonly (JournalKind dating, JournalKind marriage, JournalKind household) milestones;
        internal JournalKind PartnershipMilestone(RelationshipMilestone stage) => stage switch
        {
            RelationshipMilestone.None => null,
            RelationshipMilestone.Dating => milestones.dating,
            RelationshipMilestone.Married => milestones.marriage,
            RelationshipMilestone.HouseholdFormed => milestones.household,
            _ => throw new ArgumentOutOfRangeException(nameof(stage))
        };
        internal IReadOnlyList<ResidentTraitDefinition> Traits { get; }
        internal readonly StartingTraitGroup[] StartingTraits;
        private readonly Dictionary<string, int> taskSlots;
        internal int TaskCount => taskSlots.Count;
        internal int FindTaskSlot(string id) => id != null && taskSlots.TryGetValue(id, out int slot) ? slot : -1;
        private readonly Dictionary<string, ResidentTraitDefinition> traitsById = new(StringComparer.Ordinal);
        internal ResidentTraitDefinition FindTrait(string id) => id != null && traitsById.TryGetValue(id, out var trait) ? trait : null;
        private readonly DistressRule[] distressRules;
        internal ReadOnlySpan<DistressRule> Distress => distressRules;
        internal CourtshipRules Romance { get; }
        internal JournalKind RomanticIncidentEvent { get; }
        internal JournalKind SharedRestEvent { get; }
        internal readonly double BaseMood;
        internal readonly IReadOnlyDictionary<string, (string axis, double influence, double minimum)> BedsidePreferences;
        internal readonly double SharedRestMoodGain, SharedRestDuration, MinimumSharedRest;
        internal readonly PregnancyLossEffects PregnancyLoss;
        internal readonly string NegativeMoodDuration;
        private readonly double riskMoodCeiling, maxBreakdownChance;

        internal double BreakdownChance(double mood) =>
            mood >= riskMoodCeiling ? 0 : maxBreakdownChance * (1 - mood / riskMoodCeiling);
        internal readonly double WorkSeconds, FreeSeconds;
        internal readonly double MaximumStationTravelSeconds;
        internal readonly ResidentDaySchedule DefaultSchedule;
        internal readonly string MealSatisfactionNeed;
        private readonly CharacterRoleTree[] roleTrees;
        internal CharacterRoleTree RoleTree(CharacterRoleKind role) => roleTrees[(int)role];
        private readonly ResidentNeedRange[] needRanges;
        internal ReadOnlySpan<ResidentNeedRange> Needs => needRanges;
        private readonly Dictionary<string, int> needSlots = new Dictionary<string, int>(StringComparer.Ordinal);
        internal bool TryFindNeed(string id, out int slot) { slot = -1; return id != null && needSlots.TryGetValue(id, out slot); }
        private readonly ResidentActivity[] activities, careActivities;
        private readonly ResidentEmergencyRule[] emergencies;
        internal ReadOnlySpan<ResidentActivity> Activities => activities;
        internal ReadOnlySpan<ResidentActivity> CareActivities => careActivities;
        internal ReadOnlySpan<ResidentEmergencyRule> Emergencies => emergencies;

        internal int FindDistress(string id)
        {
            for (int i = 0; i < distressRules.Length; i++)
                if (distressRules[i].Id == id) return i;
            return -1;
        }

        internal ResidentActivity FindActivity(string id, out bool emergency)
        {
            foreach (var rule in emergencies)
                if (rule.Response.Id == id) { emergency = true; return rule.Response; }
            emergency = false;
            foreach (var activity in activities)
                if (activity.Id == id) return activity;
            return null;
        }

        internal ResidentRoutine(string id, double workSeconds, double freeSeconds, ResidentNeedRange[] needs, IReadOnlyList<ResidentActivity> activities, ResidentEmergencyRule[] emergencies,
            DistressRule[] distress, double baseMood, double riskMoodCeiling, double maxBreakdownChance, ResidentJournalRules journal,
            ResidentTraitDefinition[] traits, Dictionary<string, int> taskSlots, string negativeMoodDuration,
            PartnershipRules partnershipRules, (JournalKind dating, JournalKind marriage, JournalKind household) milestones,
            double sharedRestMoodGain, double sharedRestDuration, double minimumSharedRest, JournalKind sharedRestEvent, JournalKind romanticIncidentEvent, CourtshipRules romance, StartingTraitGroup[] startingTraits, CharacterRoleTree[] roleTrees, string mealSatisfactionNeed,
            PregnancyLossEffects pregnancyLoss, ResidentScheduleSlot[] defaultSchedule = null, HygieneDefinition hygiene = null, double maximumStationTravelSeconds = 0,
            IReadOnlyDictionary<string, (string axis, double influence, double minimum)> bedsidePreferences = null)
        {
            BedsidePreferences = bedsidePreferences;
            Hygiene = hygiene;
            if (!double.IsFinite(maximumStationTravelSeconds) || maximumStationTravelSeconds < 0)
                throw new ArgumentException("Invalid station search range: " + id);
            MaximumStationTravelSeconds = maximumStationTravelSeconds;
            if (string.IsNullOrWhiteSpace(id) || !(workSeconds >= 0 && freeSeconds >= 0 && workSeconds + freeSeconds > 0) ||
                !double.IsFinite(workSeconds + freeSeconds) || needs == null || activities == null || activities.Count == 0)
                throw new ArgumentException("Invalid resident routine: " + id);
            if (!(baseMood >= 0 && baseMood <= 1 && riskMoodCeiling >= 0 && riskMoodCeiling <= 1 && maxBreakdownChance >= 0 && maxBreakdownChance <= 1))
                throw new ArgumentException("Invalid resident mood thresholds: " + id);
            distressRules = (DistressRule[])distress.Clone(); BaseMood = baseMood;
            NegativeMoodDuration = negativeMoodDuration;
            this.riskMoodCeiling = riskMoodCeiling;
            this.maxBreakdownChance = maxBreakdownChance;
            DefaultSchedule = defaultSchedule == null ? ResidentDaySchedule.Default : new ResidentDaySchedule(defaultSchedule);
            Id = id; WorkSeconds = workSeconds; FreeSeconds = freeSeconds; Journal = journal;
            if (!(sharedRestMoodGain >= 0 && sharedRestMoodGain <= 1 && sharedRestDuration > 0 && minimumSharedRest > 0) ||
                !double.IsFinite(sharedRestDuration) || !double.IsFinite(minimumSharedRest))
                throw new ArgumentException("Invalid shared rest settings.");
            this.roleTrees = roleTrees;
            MealSatisfactionNeed = mealSatisfactionNeed;
            StartingTraits = startingTraits;
            SharedRestEvent = sharedRestEvent;
            RomanticIncidentEvent = romanticIncidentEvent;
            Romance = romance;
            SharedRestMoodGain = sharedRestMoodGain;
            SharedRestDuration = sharedRestDuration;
            MinimumSharedRest = minimumSharedRest;
            PregnancyLoss = pregnancyLoss;
            PartnershipRules = partnershipRules;
            this.milestones = milestones;
            this.taskSlots = new Dictionary<string, int>(taskSlots, StringComparer.Ordinal);
            needRanges = (ResidentNeedRange[])needs.Clone();
            var definitions = traits == null ? Array.Empty<ResidentTraitDefinition>() : (ResidentTraitDefinition[])traits.Clone();
            foreach (var definition in definitions)
            {
                if (definition == null || !traitsById.TryAdd(definition.Id, definition))
                    throw new ArgumentException("Missing or duplicate resident trait in " + id);
            }
            Traits = new SnapshotList<ResidentTraitDefinition, ResidentTraitDefinition>(definitions, trait => trait);
            for (int i = 0; i < needRanges.Length; i++)
                if (!needSlots.TryAdd(needRanges[i].Id, i)) throw new ArgumentException("Duplicate need ID: " + needRanges[i].Id);
            this.emergencies = (ResidentEmergencyRule[])emergencies.Clone();
            this.activities = new ResidentActivity[activities.Count];
            var care = new List<ResidentActivity>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < activities.Count; i++)
            {
                var activity = activities[i];
                if (activity == null || !keys.Add(activity.Id)) throw new ArgumentException("Missing or duplicate activity on " + id);
                this.activities[i] = activity;
                if (activity.HasCareSignal && activity.Executor.CanSelectForNeedCare) care.Add(activity);
            }
            careActivities = care.ToArray();
        }
    }

    internal sealed class ResidentActivity
    {
        internal readonly string Id;
        internal readonly string Label;
        internal readonly ResidentExecutor Executor;
        private readonly double bias, urgentAt;
        private readonly ResidentConsideration urgentSignal;
        internal readonly bool SurvivalCare;
        private readonly double survivalPriorityAt;
        internal bool PrefersCare(in ResidentDecisionContext state) => SurvivalCare && urgentSignal.Evaluate(in state) >= survivalPriorityAt;
        internal bool HasCareSignal => urgentSignal != null;
        internal double UrgencyMargin(in ResidentDecisionContext state) =>
            urgentSignal == null ? double.NegativeInfinity : urgentSignal.Evaluate(in state) - urgentAt;
        internal bool TryAssessAssistedCare(in ResidentDecisionContext state, out double urgency)
        {
            urgency = urgentSignal.Evaluate(in state);
            return urgency >= (SurvivalCare ? survivalPriorityAt : urgentAt);
        }
        internal bool NeedsCare(in ResidentDecisionContext state) => UrgencyMargin(in state) >= 0;
        // A delivery already in hand can use the same authored care band as
        // a visit in progress. A full emergency always interrupts the trip.
        internal bool MayFinishDelivery(double margin) =>
            SurvivalCare && margin < Math.Min(1 - urgentAt, urgentAt - survivalPriorityAt);

        internal bool CanPreemptSurvivalCare(ResidentActivity current, in ResidentDecisionContext state)
        {
            if (!SurvivalCare || urgentSignal == null || current?.urgentSignal == null) return false;
            // The authored ordinary/urgent band also supplies hysteresis between care visits.
            // Equal emergencies retain their reservation instead of switching every decision.
            double next = urgentSignal.Evaluate(in state), previous = current.urgentSignal.Evaluate(in state);
            return next >= urgentAt && next > previous + (urgentAt - survivalPriorityAt);
        }
        private readonly ResidentConsideration[] factors;

        internal ResidentActivity(string id, ResidentExecutor executor, double bias, ResidentConsideration[] factors,
            ResidentConsideration urgentSignal = null, double urgentAt = 0, bool survivalCare = false, double survivalPriorityAt = .5, string label = null)
        {
            if (string.IsNullOrWhiteSpace(id) || executor == null || !double.IsFinite(bias) ||
                factors == null || Array.Exists(factors, factor => factor == null))
                throw new ArgumentException("Invalid resident activity: " + id);
            if (urgentSignal != null && (!executor.SupportsCareTakeover || !double.IsFinite(urgentAt)))
                throw new ArgumentException("Urgent self-care needs a reservable action and finite threshold: " + id);
            Id = id; Label = label; Executor = executor; this.bias = bias;
            if (survivalCare && (urgentSignal == null || !(survivalPriorityAt >= 0 && survivalPriorityAt <= urgentAt))) throw new ArgumentException("Survival care requires a reservable activity with an urgency signal: " + id);
            this.survivalPriorityAt = survivalPriorityAt;
            SurvivalCare = survivalCare;
            this.urgentSignal = urgentSignal; this.urgentAt = urgentAt;
            this.factors = (ResidentConsideration[])factors.Clone();
        }
        internal bool RanksAbove(bool survival, double score, ResidentActivity previous, bool previousSurvival, double previousScore)
        {
            if (previous == null) return true;
            if (survival != previousSurvival) return survival;
            if (score != previousScore) return score > previousScore;
            return Executor.DecisionActionKey == CharacterActionKeys.Rest && previous.Executor.DecisionActionKey == CharacterActionKeys.Rest &&
                string.CompareOrdinal(Id, previous.Id) < 0;
        }

        internal double Score(in ResidentDecisionContext state)
        {
            double score = bias;
            foreach (var factor in factors) score += factor.Evaluate(in state);
            return score;
        }
    }

    internal interface IResidentServing
    {
        JournalKind ServingEvent { get; }
        bool AcceptsItem(string item, Func<string, string, bool> matches);
        bool CanApplyServing(ResidentSystem system, string id, ResidentNeeds needs);
        double Satisfaction(ResidentNeeds needs);
        void ApplyServing(ResidentSystem system, ResidentAgent actor, string item, string journalDetail, int units = 1);
        void ApplyServing(ResidentSystem system, string id, ResidentNeeds needs, string item, int units = 1);
    }

    internal interface IResidentFacilityUse
    {
        double Duration { get; }
        ResidentServiceRequest Request { get; }
        string SleepingPlaceTag { get; }
        bool CanVisitRest(ResidentNeeds needs);
        bool AdvanceVisitRest(ResidentNeeds needs, double seconds, ref double elapsed, out bool completed);
        bool TryAssistRest(ResidentSystem system, ResidentAgent actor, double seconds, ref double elapsed, out bool completed);
    }

    internal abstract class ResidentExecutor
    {
        internal virtual ResidentScheduleSlot ScheduleCategory => ResidentScheduleSlot.Anything;
        internal virtual bool WantsScheduledActivity(ResidentAgent actor) => true;
        internal virtual bool IsAvailable(ResidentSystem system, ResidentAgent actor) => true;
        internal virtual bool YieldsToCommittedWork => true;
        // Explicit preparation can retain care-yield privileges without becoming an independent need-care goal.
        internal virtual bool CanSelectForNeedCare => true;
        internal virtual bool SupportsCareTakeover => false;
        internal virtual bool IsWaitingForService(ResidentAgent actor) => false;
        internal virtual bool TryTakeOver(ResidentSystem system, ResidentAgent actor, ResidentActivity activity) => false;
        internal virtual bool CanCapture(ResidentSystem system, ResidentAgent actor) => true;
        internal virtual string DecisionActionKey => CharacterActionKeys.Duty;
        internal virtual ResidentAutonomy RequiredAutonomy => ResidentAutonomy.Move;
        internal abstract bool Start(ResidentSystem system, ResidentAgent actor);
        internal abstract bool Step(ResidentSystem system, ResidentAgent actor, double elapsed);
        internal virtual void Stop(ResidentSystem system, ResidentAgent actor) { }
        // Activities with no durable claim start from a fresh decision after loading.
        internal virtual void Capture(ResidentAgent actor, SavedResident row) { }
        internal virtual bool Resume(ResidentSystem system, ResidentAgent actor, SavedResident row) =>
            throw new ArgumentException("This resident activity cannot resume from a checkpoint: " + row.activityId);
    }

    internal abstract class ResidentCareExecutor : ResidentExecutor
    {
        // Reserve a reachable service before yielding the current activity.
        internal override bool SupportsCareTakeover => true;
        internal abstract override bool TryTakeOver(ResidentSystem system, ResidentAgent actor, ResidentActivity activity);
    }

    internal sealed class ResidentAgent
    {
        internal ResidentDaySchedule Schedule;
        internal ResidentScheduleSlot LastSchedule;
        internal ResidentWorkPolicy WorkPolicy;
        internal string StationKind;
        internal readonly ResidentWorkResumption WorkResumption = new();
        internal bool ReconsiderWork;
        internal StationDutyOptions StationOptions;
        internal readonly string Id;
        internal readonly IRoutineWorker Worker;
        private readonly Action<double> advanceExposure;
        internal readonly ResidentMood Mood;
        internal ResidentActivity Activity;
        internal bool Responding, UsingFacility, ReceivingAssistedRest;
        internal bool CanAct(ResidentExecutor executor)
        {
            var required = executor.RequiredAutonomy;
            return !ReceivingAssistedRest && Mood.Episode?.Immobile != true && (Worker.Autonomy & required) == required;
        }
        internal ResidentAgent Partner;
        internal string ComfortingResident;
        internal ResidentPlaySession Play;
        internal WaterPlaySession WaterPlay;
        internal PrimitiveCareSession PrimitiveCare;
        internal bool PickupMeal;
        internal long LastPlayOfferChecked;
        internal long LastServiceAvailability = -1;
        internal readonly ResidentJournal Journal;
        internal EvacuationState Escape;
        internal int Evacuations;
        internal string Target, Item, Phase = "Idle";
        internal bool RestaurantMeal;
        // Set from the dining owner's progress, not from the display phase text.
        internal bool AwaitingMealService;
        internal CellCoord? NaturalIntakeTarget;
        internal readonly ResidentNeeds Needs;
        internal ResidentTraits Traits => Needs.Traits;
        internal void AdvanceNeeds(double seconds)
        {
            AdvanceNeeds(seconds, !Worker.Paused && Worker.HasAssignedWork);
        }
        internal void AdvanceNeeds(double seconds, bool working)
        {
            Needs.Advance(seconds, working);
            Mood.AdvanceEffects(seconds);
            advanceExposure?.Invoke(seconds);
        }
        internal double Elapsed, Retry, CareRetry;
        // A pending search owns no inventory or station. Reevaluate from the current cell after load.
        internal double? DistantStationSearchStarted;
        internal long ActivitySerial;
        internal string CareStatus;
        internal double HandPreparationRetry;
        internal long HandPreparationLayout = -1;
#if DUNGEONSTORY_GRID_RENDERED_QA
        internal bool CountSelfCareOutcome;
#endif
        internal int Meals, PlaySessions, WorkOrders;
        internal ResidentAgent(IRoutineWorker worker, ResidentRoutine routine, ResidentNeeds needs, Action<double> advanceExposure, ResidentJournal journal, MoodImpressions impressions, ResidentWorkPolicy workPolicy)
        {
            WorkPolicy = workPolicy;
            Schedule = routine.DefaultSchedule;
            Worker = worker; Id = worker.Id; Needs = needs; Mood = new ResidentMood(routine, needs, impressions);
            Journal = journal;
            this.advanceExposure = advanceExposure;
        }
    }

    internal sealed class ResidentWorkExecutor : ResidentExecutor
    {
        internal override ResidentAutonomy RequiredAutonomy => ResidentAutonomy.Work;
        internal override ResidentScheduleSlot ScheduleCategory => ResidentScheduleSlot.Work;
        internal static readonly ResidentWorkExecutor Instance = new ResidentWorkExecutor();
        private ResidentWorkExecutor() { }
        internal override void Capture(ResidentAgent actor, SavedResident row) => row.activityId = actor.Activity.Id;
        internal override bool Resume(ResidentSystem system, ResidentAgent actor, SavedResident row)
        {
            if (row.HasMeal) throw new ArgumentException("A saved work order includes a meal: " + actor.Id);
            if (!actor.Worker.CanResumeWork) return false;
            return Step(system, actor, 0);
        }
        internal override bool Start(ResidentSystem system, ResidentAgent actor)
        {
            return system.TryBeginWork(actor);
        }
        internal override bool Step(ResidentSystem system, ResidentAgent actor, double elapsed)
        {
            actor.Target = actor.Worker.WorkTarget;
            actor.Phase = "Working";
            return !actor.Worker.AwaitsDispatch;
        }
    }

    internal abstract class ResidentConsumptionPurpose
    {
        internal virtual bool CountsAsMeal => false;
        internal virtual bool CanStart(ResidentSystem system, ResidentAgent actor) => true;
        internal abstract double Satisfaction(ResidentNeeds needs);
        internal abstract bool CanApply(ResidentSystem system, string id, ResidentNeeds needs);
        internal abstract void Apply(ResidentSystem system, string id, ResidentNeeds needs);
    }

    internal sealed class NeedConsumptionPurpose : ResidentConsumptionPurpose
    {
        private readonly int slot;
        private readonly double relief;
        private readonly bool meal, nutrition;
        internal int Slot => slot;
        internal NeedConsumptionPurpose(int slot, double relief, bool meal, bool nutrition)
        { this.slot = slot; this.relief = relief; this.meal = meal; this.nutrition = nutrition; }
        internal override bool CountsAsMeal => meal;
        internal override double Satisfaction(ResidentNeeds needs) => needs.SatisfactionFraction(slot);
        internal override bool CanApply(ResidentSystem system, string id, ResidentNeeds needs) =>
            needs.Traits.Relief(slot) > 0 && (!nutrition || (system.NutritionEfficiency?.Invoke(id) ?? 1) > 0);
        private double ServingRelief(ResidentSystem system, string id) =>
            relief * (nutrition ? system.NutritionEfficiency?.Invoke(id) ?? 1 : 1);
        internal int FieldServingCount(ResidentSystem system, ResidentAgent actor, double secondsAway) =>
            actor.Needs.FieldServingCount(slot, ServingRelief(system, actor.Id), secondsAway);
        internal bool CanRelieveInField(ResidentSystem system, ResidentAgent actor) =>
            actor.Needs.ReliefFraction(slot, ServingRelief(system, actor.Id)) > 0;
        internal override void Apply(ResidentSystem system, string id, ResidentNeeds needs) =>
            needs.Relieve(slot, ServingRelief(system, id));
    }

    internal sealed class MedicationConsumptionPurpose : ResidentConsumptionPurpose
    {
        private readonly BodyMedicationPolicy policy;
        internal MedicationConsumptionPurpose(BodyMedicationPolicy policy) => this.policy = policy;
        internal override double Satisfaction(ResidentNeeds needs) => 0;
        internal override bool CanStart(ResidentSystem system, ResidentAgent actor) => CanApply(system, actor.Id, actor.Needs);
        internal override bool CanApply(ResidentSystem system, string id, ResidentNeeds needs) =>
            (system.CanTakeMedication ?? throw new InvalidOperationException("Automatic medication has no health policy reader."))(id, policy);
        // The one physical ingestion callback applies the medication in Actors; there is no resident health state to update.
        internal override void Apply(ResidentSystem system, string id, ResidentNeeds needs) { }
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Start), nameof(TryStart), nameof(Step))]
    internal sealed class ResidentConsumeExecutor : ResidentCareExecutor, IResidentServing
    {
        internal override bool IsWaitingForService(ResidentAgent actor) =>
            actor.RestaurantMeal && actor.AwaitingMealService;
        internal override ResidentAutonomy RequiredAutonomy => ResidentAutonomy.Move | ResidentAutonomy.Eat;
        private readonly ResidentServiceRequest request;
        private readonly string naturalItem;
        private readonly int naturalUnits;
        private readonly double naturalBelow, naturalPollutionExposureScale;
        private readonly ResidentConsumptionPurpose purpose;
        private bool countsAsMeal => purpose.CountsAsMeal;
        private readonly double eatingSeconds;
        private readonly bool allowGroundFood;
        private readonly bool preferDirectPickup;
        private readonly double groundFoodBelow;
        private readonly long diningLimit;
        private readonly MoodEffectDefinition groundFoodDiscomfort;
        internal bool IsEating(ResidentAgent actor) => countsAsMeal && !actor.RestaurantMeal && actor.Target != null && actor.Elapsed > 0;
        internal double EatingProgress(ResidentAgent actor) => eatingSeconds > 0 ? Math.Min(1, actor.Elapsed / eatingSeconds) : 0;
        internal override string DecisionActionKey => countsAsMeal ? CharacterActionKeys.Eat : CharacterActionKeys.Duty;
        public JournalKind ServingEvent => completedEvent;
        public double Satisfaction(ResidentNeeds needs) => purpose.Satisfaction(needs);
        private readonly JournalKind completedEvent;
        internal ResidentConsumeExecutor(string filter, double relief, int needSlot, bool countsAsMeal, bool providesNutrition, JournalKind completedEvent, string naturalItem = null, int naturalUnits = 1, double naturalBelow = .2, double eatingSeconds = 0, bool allowGroundFood = false, double groundFoodBelow = .2, MoodEffectDefinition groundFoodDiscomfort = null, double naturalPollutionExposureScale = 4, bool preferDirectPickup = false, float maximumDiningSeconds = 0)
        {
            if (string.IsNullOrWhiteSpace(filter) || !(relief > 0 && relief <= 1)) throw new ArgumentException("Invalid resident meal.");
            if (naturalItem != null && (string.IsNullOrWhiteSpace(naturalItem) || naturalUnits <= 0 || !double.IsFinite(naturalBelow) || naturalBelow < 0 || naturalBelow > 1))
                throw new ArgumentException("Invalid natural intake configuration.");
            if (!double.IsFinite(naturalPollutionExposureScale) || naturalPollutionExposureScale < 0) throw new ArgumentException("Invalid natural pollution exposure scale.");
            this.naturalPollutionExposureScale = naturalPollutionExposureScale;
            this.naturalItem = naturalItem; this.naturalUnits = naturalUnits; this.naturalBelow = naturalBelow;
            if (!double.IsFinite(eatingSeconds) || eatingSeconds < 0) throw new ArgumentException("Invalid eating duration.");
            this.eatingSeconds = eatingSeconds;
            diningLimit = ResidentServiceRequest.TravelLimit(maximumDiningSeconds);
            this.allowGroundFood = allowGroundFood; this.groundFoodBelow = groundFoodBelow; this.groundFoodDiscomfort = groundFoodDiscomfort;
            purpose = new NeedConsumptionPurpose(needSlot, relief, countsAsMeal, providesNutrition);
            this.preferDirectPickup = preferDirectPickup;
            this.completedEvent = completedEvent;
            request = new ResidentServiceRequest(null, filter);
        }
        internal ResidentConsumeExecutor(BodyMedicationPolicy policy, string itemTag, string serviceTag, JournalKind completedEvent)
        {
            if (policy == null || string.IsNullOrWhiteSpace(itemTag) || string.IsNullOrWhiteSpace(serviceTag))
                throw new ArgumentException("Automatic medication requires a policy and dispensing service.");
            purpose = new MedicationConsumptionPurpose(policy);
            request = new ResidentServiceRequest(serviceTag, itemTag, requiredItem: policy.Item);
            this.completedEvent = completedEvent;
        }
        internal bool TryOfferVisitingPickup(ResidentSystem system, string id, ResidentNeeds needs,
            in ResidentDecisionContext state, ResidentActivity activity, out ResidentServiceRequest pickup, out double score)
        {
            pickup = default; score = 0;
            if (!allowGroundFood || Satisfaction(needs) > groundFoodBelow || Satisfaction(needs) >= 1 ||
                !CanApplyServing(system, id, needs) || !activity.HasCareSignal ||
                !activity.TryAssessAssistedCare(in state, out score)) return false;
            pickup = naturalItem == null ? request : new ResidentServiceRequest(request.FacilityTag,
                request.ItemTag, requiredItem: request.RequiredItem, excludedItem: naturalItem);
            return true;
        }
        internal double VisitingPickupSeconds => eatingSeconds;
        internal bool VisitingPickupCountsAsMeal => countsAsMeal;
        internal void ApplyVisitingPickupDiscomfort(ResidentSystem system, string id)
        {
            if (groundFoodDiscomfort != null)
                system.TryApplyMoodEffect(id, "primitive:ground-food", groundFoodDiscomfort, out _);
        }
        internal override bool IsAvailable(ResidentSystem system, ResidentAgent actor) => purpose.CanStart(system, actor);
        internal override bool Start(ResidentSystem system, ResidentAgent actor) => TryStart(system, actor, null);
        public bool AcceptsItem(string item, Func<string, string, bool> matches) => request.AllowsItem(item) && matches(item, request.ItemTag);
        public bool CanApplyServing(ResidentSystem system, string id, ResidentNeeds needs) =>
            purpose.CanApply(system, id, needs);

        internal int FieldServingCount(ResidentSystem system, ResidentAgent actor, double secondsAway) =>
            purpose is NeedConsumptionPurpose need && need.CanApply(system, actor.Id, actor.Needs)
                ? need.FieldServingCount(system, actor, secondsAway) : 0;
        internal bool CanServeInField(ResidentSystem system, ResidentAgent actor) =>
            purpose is NeedConsumptionPurpose need && need.CanApply(system, actor.Id, actor.Needs) &&
            need.CanRelieveInField(system, actor);
        internal int FieldNeedSlot => purpose is NeedConsumptionPurpose need ? need.Slot : -1;
        internal double FieldServingSeconds => eatingSeconds;
        internal string FieldServingDetail => countsAsMeal ? "휴대식" : "휴대 식수";

        internal override bool TryTakeOver(ResidentSystem system, ResidentAgent actor, ResidentActivity activity) =>
            countsAsMeal && system.TryPrepareHands(actor, actor.Worker.Cell) || TryStart(system, actor, activity);

        private bool TryStart(ResidentSystem system, ResidentAgent actor, ResidentActivity care)
        {
            if (!purpose.CanStart(system, actor)) return false;
            var episode = actor.Mood.Episode;
            bool episodeRecovery = episode != null && episode.Definition.Recovery.Executor == this;
            if (episodeRecovery && episode.PrefersNaturalWater)
            {
                string water = episode.Definition.Water ?? naturalItem;
                if (water != null && system.TryBeginEpisodeNaturalIntake(actor, water, naturalUnits > 0 ? naturalUnits : 1, care)) return true;
                if (episode.Kind == ResidentBreakdownKind.WaterSourceAttachment || episode.Kind == ResidentBreakdownKind.WaterSearchPanic)
                    return false;
            }
            var safeRequest = naturalItem == null ? request : new ResidentServiceRequest(null, request.ItemTag, excludedItem: naturalItem);
            if (preferDirectPickup && CanApplyServing(system, actor.Id, actor.Needs) && system.TryBookDirectConsumption(actor, safeRequest, care, countsAsMeal)) return true;
            if (system.TryBookService(actor, safeRequest, care) || countsAsMeal && system.TryOrderMeal(actor, request.ItemTag, care, diningLimit)) return true;
            if (allowGroundFood && (Satisfaction(actor.Needs) <= groundFoodBelow || actor.Mood.Fixation?.Recovery.Executor == this) && CanApplyServing(system, actor.Id, actor.Needs) &&
                !preferDirectPickup && system.TryBookDirectConsumption(actor, safeRequest, care, countsAsMeal)) return true;
            if (naturalItem == null || !episodeRecovery && Satisfaction(actor.Needs) > naturalBelow || !CanApplyServing(system, actor.Id, actor.Needs)) return false;
            var rawRequest = new ResidentServiceRequest(null, request.ItemTag, requiredItem: naturalItem);
            return system.TryBookService(actor, rawRequest, care) ||
                allowGroundFood && system.TryBookDirectConsumption(actor, rawRequest, care, countsAsMeal) ||
                system.TryBeginNaturalIntake(actor, naturalItem, naturalUnits, care);
        }
        internal override bool CanCapture(ResidentSystem system, ResidentAgent actor) => !actor.PickupMeal;
        internal override void Capture(ResidentAgent actor, SavedResident row)
        {
            row.activityId = actor.Activity.Id;
            row.table = actor.Target;
            row.food = actor.Item;
            row.restaurantMeal = actor.RestaurantMeal;
            row.mealSeconds = actor.Elapsed;
            if (actor.NaturalIntakeTarget is { } bank)
            { row.naturalIntake = true; row.naturalBankX = bank.X; row.naturalBankY = bank.Y; }
        }
        internal override bool Resume(ResidentSystem system, ResidentAgent actor, SavedResident row)
        {
            bool canResume = actor.Worker.CanResumeLocalActivity(actor.Mood.Fixation?.Recovery.Executor == this || system.IsSurvivalCare(row.activityId));
            if (!double.IsFinite(row.mealSeconds) || row.mealSeconds < 0 || row.mealSeconds > eatingSeconds ||
                row.mealSeconds != 0 && (row.restaurantMeal || row.naturalIntake || !countsAsMeal))
                throw new ArgumentException("Invalid saved consumption progress for " + actor.Id);
            if (row.naturalIntake)
            {
                string expectedWater = actor.Mood.Episode?.PrefersNaturalWater == true ? actor.Mood.Episode.Definition.Water ?? naturalItem : naturalItem;
                int waterUnits = naturalUnits > 0 ? naturalUnits : 1;
                if (expectedWater == null || row.food != expectedWater || row.restaurantMeal || !string.IsNullOrEmpty(row.table))
                    throw new ArgumentException("Invalid natural intake intent for " + actor.Id);
                var bank = new CellCoord(row.naturalBankX, row.naturalBankY);
                if (!canResume || system.NaturalIntake?.CanDrinkAt(bank, expectedWater, waterUnits) != true) return false;
                actor.NaturalIntakeTarget = bank; actor.Item = expectedWater; actor.Phase = "Going to water bank";
                return true;
            }
            if (!canResume || (row.restaurantMeal
                ? !countsAsMeal || system.Dining?.ExpectRestoredMeal(actor.Id, row.table, row.food, request.ItemTag) != true
                : !system.Services.TryBook(row.table, actor.Id, request, row.food, true)))
                throw new ArgumentException("Invalid meal, seat ownership, or food reservation for " + actor.Id);
            actor.Target = row.table;
            actor.Item = row.food;
            actor.RestaurantMeal = row.restaurantMeal;
            actor.Elapsed = row.mealSeconds;
            actor.Phase = row.restaurantMeal ? "Going to restaurant table" : "Going to table";
            return true;
        }
        internal override bool Step(ResidentSystem system, ResidentAgent actor, double elapsed)
        {
            if (Satisfaction(actor.Needs) >= 1 || !CanApplyServing(system, actor.Id, actor.Needs)) return false;
            if (actor.PickupMeal && actor.NaturalIntakeTarget is { } ground)
            {
                bool holdingCargo = actor.Mood.Fixation != null || actor.Activity?.SurvivalCare == true;
                var move = actor.Target != null
                    ? system.Workers.TryApproachFacilityForActivity(actor.Id, actor.Target, elapsed, holdingCargo)
                    : system.MoveForCare(actor, ground, elapsed);
                if (move == MovementResult.Moving) return true;
                if (move != MovementResult.Arrived) return false;
                actor.Elapsed += elapsed; actor.Phase = countsAsMeal ? "Eating simple meal" : "Drinking";
                if (actor.Elapsed < eatingSeconds) return true;
                system.FoodPickup?.TryConsume(actor.Id, (item, units) =>
                {
                    if (item != actor.Item || units <= 0 || !CanApplyServing(system, actor.Id, actor.Needs)) return false;
                    ApplyServing(system, actor, item, countsAsMeal ? "간이 식사" : "비축 음료", units);
                    if (groundFoodDiscomfort != null) system.TryApplyMoodEffect(actor.Id, "primitive:ground-food", groundFoodDiscomfort, out _);
                    return true;
                });
                return false;
            }
            if (actor.NaturalIntakeTarget is { } bank)
            {
                string water = actor.Item;
                int units = naturalUnits > 0 ? naturalUnits : 1;
                var movement = system.MoveForCare(actor, bank, elapsed);
                if (movement == MovementResult.Moving) return true;
                if (movement != MovementResult.Arrived || system.NaturalIntake == null) return false;
                double contamination = system.NaturalIntake.ContaminationAt(bank, water, units);
                if (!double.IsFinite(contamination) || contamination < 0) throw new InvalidOperationException("Invalid natural water contamination.");
                // Sample before withdrawal changes the source. Only committed drinking exposes the actor.
                int extraExposure = (int)Math.Min(int.MaxValue, Math.Ceiling(contamination * naturalPollutionExposureScale * units));
                system.NaturalIntake.TryDrinkAt(bank, water, units, () =>
                {
                    ApplyServing(system, actor, water, "자연수 음용", units);
                    if (extraExposure > 0) system.IngestedItem?.Invoke(actor.Id, water, extraExposure);
                    return true;
                });
                return false;
            }
            var result = system.ApproachService(actor,elapsed,actor.RestaurantMeal);
            if (result == MovementResult.Arrived && system.ActivityCustoms != null &&
                system.ActivityCustoms.Advance(ResidentActivityKind.Consumption, actor.Id, actor.Activity.Id, actor.Target, actor.Item, actor.Worker.Cell, elapsed, out var customLabel))
            {
                actor.Phase = customLabel;
                return true;
            }
            if (actor.RestaurantMeal)
            {
                if (result != MovementResult.Arrived && result != MovementResult.Moving) return false;
                bool carried = system.Dining.IsCarryingMeal(actor.Id);
                var progress = system.Dining.AdvanceMeal(actor.Id, actor.Worker.Cell, result == MovementResult.Arrived, elapsed);
                if (progress != DiningProgress.Cancelled && carried != system.Dining.IsCarryingMeal(actor.Id))
                    actor.Worker.PauseForItemHandling();
                actor.AwaitingMealService = progress == DiningProgress.Waiting;
                switch (progress)
                {
                    case DiningProgress.Moving: actor.Phase = "Going to restaurant table"; return true;
                    case DiningProgress.Waiting: actor.Phase = "Waiting for meal"; return true;
                    case DiningProgress.Eating: actor.Phase = "Eating at restaurant"; return true;
                    case DiningProgress.Cancelled: return false;
                    case DiningProgress.Completed: actor.RestaurantMeal = false; break;
                    default: throw new InvalidOperationException("Invalid restaurant meal progress.");
                }
            }
            else if (result == MovementResult.Moving) return true;
            else
            {
                if (result != MovementResult.Arrived || !CanApplyServing(system, actor.Id, actor.Needs)) return false;
                if (countsAsMeal && eatingSeconds > 0)
                {
                    actor.Elapsed = Math.Min(eatingSeconds, actor.Elapsed + elapsed);
                    actor.Phase = "Eating";
                    if (actor.Elapsed < eatingSeconds) return true;
                }
                if (!system.Services.EndVisit(actor.Target, actor.Id, true)) return false;
            }

            ApplyServing(system, actor, actor.Item, actor.Target);
            system.ActivityCustoms?.Complete(actor.Id, actor.Worker.Cell);
            actor.Target = null;
            return false;
        }
        public void ApplyServing(ResidentSystem system, ResidentAgent actor, string item, string journalDetail, int units = 1)
        {
            ApplyServing(system, actor.Id, actor.Needs, item, units);
            system.RecordConsumption(actor, completedEvent, journalDetail);
            if (countsAsMeal)
            {
                actor.Meals++;
                system.RecordMeal(actor);
            }
        }
        public void ApplyServing(ResidentSystem system, string id, ResidentNeeds needs, string item, int units = 1)
        {
            if (countsAsMeal) system.ApplyHygieneRisk(id, HygieneRisk.Eating, id);
            system.IngestedItem?.Invoke(id, item, units);
            purpose.Apply(system, id, needs);
            if (countsAsMeal) system.NotifyMealConsumed(id, item, units);
        }
        internal override void Stop(ResidentSystem system, ResidentAgent actor)
        {
            if (actor.PickupMeal) { system.FoodPickup?.Cancel(actor.Id); actor.PickupMeal = false; }
            system.ActivityCustoms?.Cancel(actor.Id);
            if (actor.RestaurantMeal)
            {
                system.Dining.CancelMeal(actor.Id);
                actor.RestaurantMeal = false;
            }
            else if (!actor.NaturalIntakeTarget.HasValue && actor.Target != null) system.Services.EndVisit(actor.Target, actor.Id, false);
            actor.NaturalIntakeTarget = null;
            system.Workers.StopActivityMovement(actor.Id);
        }
    }
}
