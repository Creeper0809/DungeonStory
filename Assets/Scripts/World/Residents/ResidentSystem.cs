using DungeonStory.World.Relationships;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public readonly struct ResidentSnapshot
    {
        public string ActivityId { get; }
        public long ActivitySerial { get; }
        public string ActivityLabel { get; }
        public string Action { get; }
        public string TargetId { get; }
        public bool UsingFacility { get; }
        public bool GroundRest { get; }
        public bool RestaurantMeal { get; }
        public bool EatingStockedMeal { get; }
        public double StockedMealProgress { get; }
        public double FacilityUseSeconds { get; }
        public double FacilityUseDuration { get; }
        public double FacilityUseProgress { get; }
        public double Mood { get; }
        public double UncomfortableRestPenalty { get; }
        public double SharedRestMoodBonus { get; }
        public int MoodEffectCount { get; }
        public string MoodCause { get; }
        public string FixationCause { get; }
        public ResidentBreakdownKind BreakdownKind { get; }
        public string BreakdownId { get; }
        public string BreakdownLabel { get; }
        public int BreakdownPhase { get; }
        public double BreakdownElapsed { get; }
        public bool BreakdownCompleted { get; }
        public bool IncapacitatedByBreakdown { get; }
        public string SelfCareStatus { get; }
        public string PartnerId { get; }
        public int Meals { get; }
        public int PlaySessions { get; }
        public ResidentPlayRole PlayRole { get; }
        public int WorkOrders { get; }
        public bool Evacuating { get; }
        public int Evacuations { get; }
        public CellCoord? EvacuationDestination { get; }
        internal ResidentSnapshot(ResidentAgent actor)
        {
            ActivityId = actor.Activity?.Id;
            ActivitySerial = actor.ActivitySerial;
            ActivityLabel = actor.Worker.Paused ? null : actor.Activity?.Label;
            UsingFacility = actor.UsingFacility;
            GroundRest = actor.PrimitiveCare is { Arrived: true, Kind: ResidentPrimitiveCareKind.GroundRest };
            RestaurantMeal = actor.RestaurantMeal;
            EatingStockedMeal = actor.Activity?.Executor is ResidentConsumeExecutor serving && serving.IsEating(actor);
            StockedMealProgress = actor.Activity?.Executor is ResidentConsumeExecutor consumption ? consumption.EatingProgress(actor) : 0;
            FacilityUseSeconds = UsingFacility ? actor.Elapsed : 0;
            FacilityUseDuration = UsingFacility && actor.Activity?.Executor is IResidentFacilityUse durationUse
                ? durationUse.Duration * (actor.Mood.Episode is { } durationEpisode && actor.Activity == durationEpisode.Definition.Recovery ? durationEpisode.Definition.UseMultiplier : 1) : 0;
            FacilityUseProgress = UsingFacility && actor.Activity?.Executor is IResidentFacilityUse visit
                ? FacilityUseSeconds / (visit.Duration * (actor.Mood.Episode is { } useEpisode && actor.Activity == useEpisode.Definition.Recovery ? useEpisode.Definition.UseMultiplier : 1)) : 0;
            SharedRestMoodBonus = actor.Mood.SharedRestBonus;
            UncomfortableRestPenalty = actor.Mood.UncomfortableRestPenalty;
            Mood = actor.Mood.Value; MoodEffectCount = actor.Mood.EffectCount;
            MoodCause = actor.Mood.StrongestCause; FixationCause = actor.Mood.Fixation?.Label;
            var episode = actor.Mood.Episode;
            BreakdownKind = episode?.Kind ?? ResidentBreakdownKind.None;
            BreakdownId = episode?.Definition.Id; BreakdownLabel = episode?.Definition.Label;
            BreakdownPhase = episode?.Phase ?? 0; BreakdownElapsed = episode?.Elapsed ?? 0;
            BreakdownCompleted = episode?.Completed == true; IncapacitatedByBreakdown = episode?.Immobile == true;
            SelfCareStatus = actor.Worker.Paused ? null : actor.CareStatus;
            Evacuating = actor.Escape != null; Evacuations = actor.Evacuations;
            EvacuationDestination = actor.Escape?.Destination;
            Action = actor.Worker.Paused ? "Paused" : actor.Phase;
            TargetId = actor.Target; PartnerId = actor.Partner?.Id;
            Meals = actor.Meals; PlaySessions = actor.PlaySessions; WorkOrders = actor.WorkOrders;
            PlayRole = actor.Play?.RoleOf(actor) ?? ResidentPlayRole.None;
        }
    }

    public delegate Action<double> BindActorExposure(string id, Func<string, int> resolve, Func<int, double> read);

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(AdvanceActors), nameof(DetectEmergencies), nameof(Choose), nameof(AdvanceEmergencyResponses), nameof(TriggeredResponse), nameof(TryBookService), nameof(Publish),
        nameof(TryMatchWaiting), nameof(ObserveRest), nameof(RefreshSleepingPlaces), nameof(BeginConversation),
        nameof(CreditPlay), nameof(TryFlirtAfterPlay), nameof(TrySwitchCare), nameof(EndRest),
        nameof(CourtshipFacts), nameof(TryClaimByPriority))]
    public sealed partial class ResidentSystem
    {
#if DUNGEONSTORY_GRID_RENDERED_QA
        private static readonly Unity.Profiling.ProfilerMarker AdvanceProfile = new("Residents.AdvanceActors");
        private static readonly Unity.Profiling.ProfilerMarker NeedsProfile = new("ResidentSystem.Needs");
        private static readonly Unity.Profiling.ProfilerMarker MoodProfile = new("ResidentSystem.Mood");
        private static readonly Unity.Profiling.ProfilerMarker BreakdownProfile = new("ResidentSystem.Breakdown");
        private static readonly Unity.Profiling.ProfilerMarker ActivityStepProfile = new("ResidentSystem.ActivityStep");
        private static readonly Unity.Profiling.ProfilerMarker ChooseProfile = new("Residents.Choose");
        private static readonly Unity.Profiling.ProfilerMarker StartProfile = new("Residents.Executor.Start");
#endif
        internal IResidentEquipment EquipmentWork { get; set; }
        private readonly List<string> executableRoleActions = new(3);
        private readonly IReadOnlyList<string> offeredRoleActions;
        private Dictionary<string, int> roleActionGroups;
        private int[] activityGroups, groupCandidates;
        private const int DecisionSearchNodeBudget = 256;
        private readonly Grid grid;
        private readonly EnvironmentQuery fields;
        private readonly BindActorExposure bindExposure;
        internal IResidentWork Workers { get; }
        internal IResidentServices Services { get; }
        internal INaturalIntake NaturalIntake { get; set; }
        internal IResidentPrimitiveCare PrimitiveCare { get; set; }
        internal IResidentFoodPickup FoodPickup { get; set; }
        internal IResidentBreakdownWorld BreakdownWorld { get; set; }
        internal IResidentSwimming Swimming { get; set; }
        internal bool PlayTemperature(string channel, CellCoord cell, float minimum, float maximum) =>
            fields.TryGetValue(channel, cell, out float value) && value >= minimum && value <= maximum;
        internal IResidentStationWork StationWork { get; }
        private readonly IReadOnlyList<(string kind, StationDutyOptions options)> stationDuties;
        private readonly ResidentWorkCatalog workCatalog;
        private readonly ResidentWorkPolicy defaultWorkPolicy;
        public IReadOnlyList<ResidentWorkDefinition> WorkDefinitions => workCatalog.Definitions;
        internal IResidentDining Dining { get; }
        internal readonly Func<string, double> NutritionEfficiency;
        internal Action<string, string, int> IngestedItem { get; set; }
        public event Action<string, string, int> MealConsumed;
        internal void NotifyMealConsumed(string actor, string item, int units) => MealConsumed?.Invoke(actor, item, units);
        internal Func<string, BodyMedicationPolicy, bool> CanTakeMedication { get; set; }
        private readonly BindResidentPerformance performance;
        private readonly Func<string, ResidentTraitLiveContext> readLiveContext;
        private readonly ReadResidentDiningRoutes mealRouteCost;
        private readonly List<string> mealRouteFacilities = new();
        private readonly Func<Predicate<string>, bool> mealCookAvailable;
        private ResidentAgent mealQueryActor;
        private bool mealQueryHoldsCargo;
        private TraversalAccessScope mealQueryAccess;
        private ResidentRoutine routine;
        private readonly Dictionary<string, ResidentAgent> agents = new Dictionary<string, ResidentAgent>(StringComparer.Ordinal);
        private readonly Dictionary<string, ResidentAgent> capturedResidents = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ResidentAgent> expedition = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ResidentAgent> dormant = new Dictionary<string, ResidentAgent>(StringComparer.Ordinal);
        private readonly Dictionary<string, CharacterProfile> profiles = new(StringComparer.Ordinal);
        internal Func<string, CharacterSex> ReadSex { private get; set; }
        internal Func<string, CellCoord?> LocateCharacter { private get; set; }
        private readonly List<ResidentAgent> order = new List<ResidentAgent>();
        private readonly RelationshipLedger relationships = new();
        private double[] decisionScores;
        private bool[] preferredSurvival, preferredSchedule;
        private double[] careMargins;
        private double[] distressSamples;
        private double clock, clockRoundingError;
        private readonly Random generation = new();
        private uint breakdownRandom;
        private ResidentAgent CreateAgent(IRoutineWorker worker)
        {
            if (!profiles.TryGetValue(worker.Id, out var profile))
                {
                profiles.Add(worker.Id, profile = new CharacterProfile(routine, CharacterAllegiance.Ally));
                profile.Hygiene.Advance(journalTime, routine?.Hygiene);
            }
            var needs = GetCharacterNeeds(worker.Id, profile);
            var exposure = bindExposure(worker.Id, id => routine.TryFindNeed(id, out int index) ? index : -1, needs.DeficitFraction);
            return new ResidentAgent(worker, routine, needs, exposure, profile.Journal, profile.Impressions, defaultWorkPolicy);
        }
        private int cursor;
        private bool advancing;
        private int decisionsLeft, decisionVisits;
        private long decisionNodes;
        private bool decisionAvailable;
        internal bool HasPendingDecisions => decisionVisits > 0 && decisionsLeft > 0 &&
            decisionNodes < DecisionSearchNodeBudget && order.Count > 0;
        // Layout queries are shared by residents. Availability is checked live before each booking.
        private readonly Dictionary<string, (List<ServiceLocation> ordered, Dictionary<string, ServiceLocation> byId)> locationsByTag = new(StringComparer.Ordinal);
        private long layout = -1;
        private readonly List<ServiceCandidate> candidates = new List<ServiceCandidate>();
        private readonly List<string> serviceRouteCandidates = new List<string>();
        private readonly List<string> stationRouteCandidates = new();
        private readonly List<long?> stationRouteCosts = new();

        internal ResidentSystem(IResidentWork workers, IResidentServices services, Grid grid, EnvironmentQuery fields,
            BindActorExposure bindExposure, IResidentStationWork stationWork, IResidentDining dining, Func<string, double> nutritionEfficiency,
            BindResidentPerformance performance)
        {
            readLiveContext = BuildLiveContext;
            offeredRoleActions = executableRoleActions.AsReadOnly();
            Workers = workers;
            NutritionEfficiency = nutritionEfficiency;
            this.performance = performance;
            mealRouteCost = MealRouteCost;
            mealCookAvailable = MealCookAvailable;
            StationWork = stationWork;
            var duties = stationWork?.Duties ?? Array.Empty<(string, StationDutyOptions)>();
            var registeredDuties = new (string kind, StationDutyOptions options)[duties.Count];
            for (int i = 0; i < registeredDuties.Length; i++) registeredDuties[i] = duties[i];
            stationDuties = Array.AsReadOnly(registeredDuties);
            workCatalog = new ResidentWorkCatalog(stationDuties);
            defaultWorkPolicy = new ResidentWorkPolicy(workCatalog);
            Dining = dining;
            Services = services;
            this.grid = grid;
            this.fields = fields;
            this.bindExposure = bindExposure;
            breakdownRandom = (uint)generation.Next(1, int.MaxValue);
            familyRandom = (uint)generation.Next(1, int.MaxValue);
            affairRandom = familyRandom ^ 0x9e3779b9u;
            clearRefuge = IsClear;
            ConversationSpeakerIds = speakers.AsReadOnly();
            EnrolledResidents = new SnapshotList<ResidentAgent, string>(order, resident => resident.Id);
        }
        public bool IsFreeTime => routine != null && clock >= routine.WorkSeconds;

        internal void Configure(ResidentRoutine definition)
        {
            if (routine != null || definition == null) throw new InvalidOperationException("Resident routine already configured or missing.");
            routine = definition;
            decisionScores = new double[routine.Activities.Length];
            // Action keys are immutable definition data. Compile them once; decisions reuse slots.
            roleActionGroups = new Dictionary<string, int>(routine.Activities.Length, StringComparer.Ordinal);
            activityGroups = new int[routine.Activities.Length];
            for (int i = 0; i < activityGroups.Length; i++)
            {
                string key = routine.Activities[i].Executor.DecisionActionKey;
                if (key == CharacterActionKeys.Duty) { activityGroups[i] = -1; continue; }
                if (!roleActionGroups.TryGetValue(key, out int group))
                { group = roleActionGroups.Count; roleActionGroups.Add(key, group); }
                activityGroups[i] = group;
            }
            groupCandidates = new int[roleActionGroups.Count];
            executableRoleActions.Capacity = Math.Max(executableRoleActions.Capacity, routine.Activities.Length + 1);
            preferredSurvival = new bool[decisionScores.Length];
            preferredSchedule = new bool[decisionScores.Length];
            careMargins = new double[routine.CareActivities.Length];
            distressSamples = new double[routine.Distress.Length];
#if DUNGEONSTORY_GRID_RENDERED_QA
            facilityUses = new long[routine.Needs.Length];
            facilitySeconds = new double[routine.Needs.Length];
#endif
        }
        internal void CopyDefinitionTo(ResidentSystem destination)
        {
            if (routine != null) destination.Configure(routine);
            destination.aptitudePool = aptitudePool;
        }

        //////////////////////////////
        // 주민 명령과 조회
        //////////////////////////////
        public IReadOnlyList<string> EnrolledResidents { get; }
        public bool IsMealItem(string item, Func<string, string, bool> matches) => routine?.IsMealItem(item, matches) == true;

        public void CopySleepLocations(List<ServiceLocation> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            output.Clear();
            if (routine == null) return;
            foreach (var activity in routine.Activities)
                if (activity.Executor is IResidentFacilityUse use && use.SleepingPlaceTag is {} tag)
                    foreach (var location in GetServiceLocations(tag).ordered)
                    {
                        bool present = false;
                        foreach (var prior in output) if (prior.Id == location.Id) { present = true; break; }
                        if (!present) output.Add(location);
                    }
        }
        public long WorkSettingsRevision { get; private set; }

        public int WorkPriority(string residentId, string workId) =>
            residentId != null && agents.TryGetValue(residentId, out var actor) &&
            (actor.Worker.Autonomy & ResidentAutonomy.Work) != 0 ? actor.WorkPolicy.Priority(workId) : 0;

        public bool TrySetWorkPriority(string residentId, string workId, int priority)
        {
            if (advancing || residentId == null || !agents.TryGetValue(residentId, out var actor) ||
                (actor.Worker.Autonomy & ResidentAutonomy.Work) == 0 ||
                !actor.WorkPolicy.TryWith(workId, priority, out var next)) return false;
            if (actor.WorkPolicy == next) return true;
            actor.WorkPolicy = next;
            // Disabling the current duty releases its provider claim immediately,
            // including non-resumable work and cargo already held in the resident's bag.
            if (priority == 0 && actor.Activity == ResidentStationDuty.Activity && actor.StationKind == workId)
                EndActivity(actor);
            actor.ReconsiderWork = true;
            WorkSettingsRevision++;
            actor.Retry = 0;
            return true;
        }

        private bool HasNoLocalDuty(ResidentAgent actor) =>
            actor.Activity == null && !actor.Responding && !actor.ReceivingAssistedRest &&
            actor.Partner == null && actor.ComfortingResident == null && !resting.ContainsKey(actor.Id) && !Services.HoldsSeat(actor.Id) &&
            (StationWork == null || !StationWork.TryGetCommittedWorkKind(actor.Id, out _) &&
                !StationWork.TryGetAssignedStation(actor.Id, out _));

        internal bool CanLeaveForExpedition(string id) => !advancing && id != null && DirectedWork?.HasOrder(id)!=true &&
            agents.TryGetValue(id, out var actor) && HasNoLocalDuty(actor) && actor.Mood.AcceptsRoutineCommands();

        internal void AdvanceExpeditionNeeds(string id, double seconds, bool working)
        {
            if (!(seconds >= 0) || !double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (!expedition.TryGetValue(id, out var actor)) throw new InvalidOperationException("No expedition resident: " + id);
            actor.AdvanceNeeds(seconds, working);
        }

        internal bool IsCapturedResidentAway(string id)=>id!=null && capturedResidents.ContainsKey(id);
        internal bool CanSendCapturedResident(string id) => !advancing && id!=null && agents.ContainsKey(id);
        internal bool SetCapturedResidentAway(string id,bool restoring)
        {
            if(!CanSendCapturedResident(id))return false;
            var actor=agents[id];
            if(!restoring){ReleaseBreakdownOwnership(actor);EndActivity(actor);}
            agents.Remove(id);order.Remove(actor);capturedResidents.Add(id,actor);
            UpdateCareDependency(null,id);if(cursor>=order.Count)cursor=0;
            WorkSettingsRevision++;return true;
        }
        internal bool SetExpeditionAway(string id, bool away, bool restoring)
        {
            if (advancing || id == null) return false;
            if (away)
            {
                if (!agents.TryGetValue(id, out var actor) || !HasNoLocalDuty(actor) ||
                    !restoring && DirectedWork?.HasOrder(id)==true ||
                    !restoring && !actor.Mood.AcceptsRoutineCommands()) return false;
                agents.Remove(id);
                order.Remove(actor);
                expedition.Add(id, actor);
                UpdateCareDependency(null, id);
                if (cursor >= order.Count) cursor = 0;
            }
            else
            {
                if (!expedition.Remove(id, out var actor)) return false;
                agents.Add(id, actor);
                order.Add(actor);
                actor.Retry = actor.CareRetry = 0;
                UpdateCareDependency(actor);
            }
            WorkSettingsRevision++;
            return true;
        }

        public bool TryEnroll(string id, int? generationSeed = null, string background = null) =>
            !advancing && (background == null || aptitudePool?.HasBackground(background) == true) &&
            Enroll(id, false, generationSeed, background: background);

        public StartingResidentRules StartingRules() => new(routine, aptitudePool);
        public IReadOnlyList<ResidentTraitDefinition> TraitCatalog => routine?.Traits ?? Array.Empty<ResidentTraitDefinition>();
        public IReadOnlyList<ResidentTraitDefinition> GetTraits(string id) =>
            id != null && profiles.TryGetValue(id, out var profile) ? profile.Traits.Owned : Array.Empty<ResidentTraitDefinition>();
        public bool TryReadAllegiance(string id, out CharacterAllegiance allegiance)
        {
            allegiance = default;
            if (id == null || !profiles.TryGetValue(id, out var profile)) return false;
            allegiance = profile.Allegiance;
            return true;
        }
        public bool TryGainTrait(string id, string traitId) => ChangeTrait(id, traitId, true);
        public bool TryLoseTrait(string id, string traitId) => ChangeTrait(id, traitId, false);

        public double ReadExperienceIntensity(string id) =>
            id != null && profiles.TryGetValue(id, out var profile) && profile.Journal != null
                ? profile.Journal.ReadExperienceIntensity(journalTime) : 0;

        public double ReadPersonalityAxis(string id, string axisId)
        {
            if (id == null || string.IsNullOrWhiteSpace(axisId) || !profiles.TryGetValue(id, out var profile) ||
                profile.Traits.Owned.Count == 0) return 0;
            var live = profile.Traits.HasLivePersonality ? BuildLiveContext(id) : default;
            return profile.Traits.ReadPersonalityAxis(axisId, in live);
        }

        public bool CopyPersonalityAxes(string id, IDictionary<string, double> target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            target.Clear();
            if (id == null || !profiles.TryGetValue(id, out var profile)) return false;
            if (profile.Traits.Owned.Count == 0) return true;
            var live = profile.Traits.HasLivePersonality ? BuildLiveContext(id) : default;
            profile.Traits.CopyPersonalityAxes(target, in live);
            return true;
        }

        internal ResidentTraitLiveContext BuildLiveContext(string id)
        {
            int dayHour = ReadDayHour?.Invoke() ?? -1;
            CellCoord? cell = id != null && agents.TryGetValue(id, out var actor)
                ? actor.Worker.Cell
                : (id != null ? LocateCharacter?.Invoke(id) : null);
            return new ResidentTraitLiveContext(dayHour, cell, fields, ShareBedroom);
        }

        private ResidentAptitudePool aptitudePool;

        public void ConfigureAptitudes(ResidentAptitudeSettings settings,
            IReadOnlyDictionary<string, string[]> backgrounds, IReadOnlyDictionary<Content.WorkProficiencySO, string> skills)
        {
            if (settings == null || backgrounds == null || skills == null) throw new ArgumentNullException();
            if (!settings.Configured) return;
            if (routine == null || profiles.Count != 0 || aptitudePool != null)
                throw new InvalidOperationException("Configure resident aptitudes once, before enrollment.");
            aptitudePool = settings.Compile(routine, backgrounds, skills);
        }

        private void AssignAptitudes(string id, CharacterProfile profile, int? seed, AptitudeOrigin origin)
        {
            if (aptitudePool != null && profile.Aptitudes.Count == 0)
                profile.Aptitudes = aptitudePool.Select(id, seed, origin, profile.StartingBackground,
                    axis => ReadPersonalityAxis(id, axis));
        }

        public IReadOnlyList<ResidentAptitude> ReadAptitudes(string id) =>
            id != null && profiles.TryGetValue(id, out var profile) ? profile.Aptitudes : Array.Empty<ResidentAptitude>();

        internal double AptitudeSpeed(string id, Runtime.WorkSkillMix skills)
        {
            if (aptitudePool == null || skills.Primary == null || !profiles.TryGetValue(id, out var profile)) return 1;
            double weight = profile.AptitudeWeight(skills);
            return weight > 0 ? 1 + weight * (aptitudePool.Bonuses.SpeedMultiplier - 1) : 1;
        }

        internal double CreditAptitude(string id, Runtime.WorkSkillMix skills, double units)
        {
            if (aptitudePool == null || !agents.TryGetValue(id, out var actor)) return 1;
            var profile = profiles[id];
            double weight = profile.AptitudeWeight(skills);
            if (weight <= 0) return 1;
            actor.Mood.CreditAptitude(units, aptitudePool.Bonuses, weight);
            return 1 + weight * (aptitudePool.Bonuses.ExperienceMultiplier - 1);
        }

        internal double PerformanceMultiplier(string id, string formulaId)
        {
            if (id == null || formulaId == null || !profiles.TryGetValue(id, out var profile) ||
                profile.Traits.Owned.Count == 0) return 1;
            if (!profile.Traits.HasLivePerformance) return profile.Traits.PerformanceScale(formulaId);
            var live = BuildLiveContext(id);
            return profile.Traits.PerformanceScale(formulaId, in live);
        }

        internal long TraitRevision(string id) =>
            id != null && profiles.TryGetValue(id, out var profile) ? profile.Traits.Revision : 0;

        internal bool HasLivePerformanceTraits(string id) =>
            id != null && profiles.TryGetValue(id, out var profile) && profile.Traits.HasLivePerformance;

        public bool CanChangeTraits(string id) =>
            !advancing && id != null && profiles.ContainsKey(id) && !dormant.ContainsKey(id) && routine != null &&
            (agents.ContainsKey(id) || LocateCharacter?.Invoke(id) != null);

        private bool ChangeTrait(string id, string traitId, bool gain)
        {
            var trait = routine?.FindTrait(traitId);
            if (trait == null || !CanChangeTraits(id)) return false;
            var profile = profiles[id];
            agents.TryGetValue(id, out var actor);
            CellCoord? cell = actor?.Worker.Cell ?? LocateCharacter?.Invoke(id);
            if (!cell.HasValue || !profile.Traits.Change(trait, gain, profile.Allegiance)) return false;
            Publish(routine.Journal?.TraitChanged, id, trait.Label + (gain ? " 획득" : " 해제"), cell.Value, actor,
                personal: actor == null ? profile.Journal : null);
            return true;
        }
        internal bool CanTakeEscort(string id) =>
            CanReceiveTreatment(id) && (!agents.TryGetValue(id, out var actor) ||
                actor.CanAct(ResidentWorkExecutor.Instance) && actor.Mood.AcceptsRoutineCommands() && (StationWork == null ||
                    !StationWork.TryGetCommittedWorkKind(id, out var kind) || actor.WorkPolicy.Priority(kind) == 0));

        internal bool CanReceiveTreatment(string id) =>
            id != null && !expedition.ContainsKey(id) && !Services.HoldsSeat(id) && (!agents.TryGetValue(id, out var actor) ||
                actor.Activity == null && !actor.Responding && !actor.ReceivingAssistedRest && !IsDangerous(actor.Worker.Cell));

        internal bool ControlsServiceAccess(string id) => id != null && (agents.ContainsKey(id) || expedition.ContainsKey(id));
        internal bool TrySelectBedsideServing(string patient, string item, Func<string, string, bool> matches,
            out ResidentAgent actor, out IResidentServing serving, out double urgency)
        {
            actor = null;
            serving = null;
            urgency = 0;
            if (patient == null || string.IsNullOrEmpty(item) || matches == null || !agents.TryGetValue(patient, out actor))
                return false;

            var state = new ResidentDecisionContext(actor.Needs, FreeTimeFor(actor), Workers.HasWork || StationWork?.HasStationWork == true);
            bool selected = TrySelectServingCandidate(patient, item, matches, actor.Needs, in state, true, out serving, out _, out urgency);
            if (!selected) urgency = 0;
            return selected;
        }
        private bool Enroll(string id, bool restoring, int? generationSeed = null, AptitudeOrigin origin = AptitudeOrigin.Settlement,
            string background = null)
        {
            if (routine == null || !Workers.TryObserveForRoutine(id, out var worker) || agents.ContainsKey(id) || expedition.ContainsKey(id) ||
                !restoring && Services.HoldsSeat(id)) return false;
            bool newProfile = !profiles.ContainsKey(id);
            if (!dormant.TryGetValue(id, out var agent)) agent = CreateAgent(worker);
            bool MayBuildHere() => AllowsScheduled(agent, ResidentWorkExecutor.Instance) && agent.CanAct(ResidentWorkExecutor.Instance) && agent.WorkPolicy.IsHighestAllowed(ResidentWorkKinds.Construction) &&
                agent.ComfortingResident == null && agent.Mood.AcceptsRoutineCommands() && (StationWork == null ||
                !StationWork.TryGetCommittedWorkKind(id, out var kind) || agent.WorkPolicy.Priority(kind) == 0);
            Action applyStartingTraits = null;
            if ((!restoring && newProfile && !agent.Traits.TryPrepareSettlement(generationSeed.HasValue ? new Random(generationSeed.Value) : generation, out applyStartingTraits)) ||
                !Workers.ClaimForRoutine(id, restoring, () => agent.ComfortingResident == null && agent.Mood.AcceptsRoutineCommands(), MayBuildHere))
            {
                if (newProfile) profiles.Remove(id);
                return false;
            }
            applyStartingTraits?.Invoke();
            if (newProfile && !restoring)
            {
                profiles[id].StartingBackground = background;
                AssignAptitudes(id, profiles[id], generationSeed, origin);
            }
            dormant.Remove(id);
            agents.Add(id, agent); order.Add(agent);
            UpdateCareDependency(agent);
            WorkSettingsRevision++;
            return true;
        }

        public bool TryUnenroll(string id)
        {
            if (advancing || id == null || !agents.TryGetValue(id, out var actor) ||
                actor.ReceivingAssistedRest || !actor.Mood.AcceptsRoutineCommands() || DirectedWork?.HasOrder(id)==true) return false;
            ReleaseBreakdownOwnership(actor);
            EndActivity(actor);
            Workers.ReleaseFromRoutine(id);
            agents.Remove(id); order.Remove(actor);
            UpdateCareDependency(null, id);
            WorkSettingsRevision++;
            actor.Retry = 0;
            dormant.Add(id, actor);
            if (cursor >= order.Count) cursor = 0;
            return true;
        }
        public bool TryRead(string id, out ResidentSnapshot resident)
        {
            resident = default;
            if (id == null || !agents.TryGetValue(id, out var actor)) return false;
            resident = new ResidentSnapshot(actor);
            return true;
        }
        // Fulfillment in the need profile's own units. UI percentages use TryReadSatisfaction.
        public bool TryReadNeed(string residentId, string needId, out double value)
        {
            value = 0;
            if (residentId == null || !profiles.TryGetValue(residentId, out var profile) ||
                profile.Needs == null || !routine.TryFindNeed(needId, out int index)) return false;
            value = profile.Needs.Read(index);
            return true;
        }

        public bool TryReadSatisfaction(string residentId, string needId, out double satisfaction)
        {
            satisfaction = 0;
            if (residentId == null || !profiles.TryGetValue(residentId, out var profile) ||
                profile.Needs == null || !routine.TryFindNeed(needId, out int index)) return false;
            satisfaction = profile.Needs.SatisfactionFraction(index);
            return true;
        }

        public int NeedCount => routine == null ? 0 : routine.Needs.Length;
        public string GetNeedId(int index) => routine.Needs[index].Id;

        public long RelationshipRevision => relationships.Revision;
        public AffinityCause LastAffinityChange(string observer, string other) => relationships.LastChange(observer, other);
        public int AffinityBetween(string first, string second) => relationships.AffinityBetween(first, second);
        public bool TryReadPartnership(string resident, out string partner, out PartnershipStage stage) =>
            relationships.TryReadPartnership(resident, out partner, out stage);
        public bool TryReadHousehold(string residentId, out string householdId) =>
            relationships.Households.TryReadHousehold(residentId, out householdId);
        public IReadOnlyList<string> GetHouseholdMembers(string householdId) => relationships.Households.GetMembers(householdId);
        public bool HasHousehold(string householdId) => GetHouseholdMembers(householdId).Count > 0;
        private bool IsAlliedResident(string id) =>
            id != null && profiles.TryGetValue(id, out var profile) && profile.Allegiance == CharacterAllegiance.Ally;

        internal void CreditPlay(ResidentAgent a, ResidentAgent b, int gain)
        {
            var first = CourtshipFacts(a);
            var second = CourtshipFacts(b);
            var interest = routine.Romance.Interest(first, second, relationships.AreImmediateFamily(a.Id, b.Id));
            bool mutual = interest.First && interest.Second;
            var milestone = relationships.CompleteSharedActivity(a.Id, b.Id, gain, routine.PartnershipRules, mutual);
            a.PlaySessions++; b.PlaySessions++;
            Publish(routine.Journal?.PairedPlay, a.Id, b.Id, a.Worker.Cell, a, b);
            TryFlirtAfterPlay(a, b, first, second, interest);
            if (milestone != RelationshipMilestone.None)
                Publish(routine.PartnershipMilestone(milestone), a.Id, b.Id, a.Worker.Cell, a, b);
#if DUNGEONSTORY_GRID_RENDERED_QA
            sharedGames++;
#endif
        }
        internal void CreditHospitality(string patron, string staff)
        {
            if (staff != null && profiles.ContainsKey(staff) && profiles.ContainsKey(patron) && staff != patron)
                relationships.CreditHospitality(patron, staff);
        }

        //////////////////////////////
        // 시뮬레이션
        //////////////////////////////
        internal void Advance(double seconds, bool deferDecisions = false)
        {
            if (routine == null) return;
            if (advancing) throw new InvalidOperationException("Resident simulation cannot reenter the same world.");
            if (HasPendingDecisions) ContinueDecisions(int.MaxValue);
            lastJournalStep = seconds;
            journalTime += seconds;
            bool wasFree = IsFreeTime;
            scheduleHour = ReadDayHour?.Invoke() ?? -1;
            if (scheduleHour < -1 || scheduleHour > 23) throw new InvalidOperationException("Invalid calendar hour.");
            // Keep fixed-step additions on the same schedule boundaries as a batch of idle steps.
            double cycle = routine.WorkSeconds + routine.FreeSeconds;
            double increment = (seconds >= cycle ? seconds % cycle : seconds) - clockRoundingError;
            double next = clock + increment;
            clockRoundingError = next >= cycle ? 0 : (next - clock) - increment;
            clock = next >= cycle ? next - cycle : next;
            if (order.Count == 0) return;
            advancing = true;
            try { AdvanceActors(seconds, wasFree, deferDecisions); }
            finally { advancing = false; }
        }
        private void AdvanceActors(double seconds, bool wasFree, bool deferDecisions)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var profile = AdvanceProfile.Auto();
            long begin = Stopwatch.GetTimestamp(), other = scoreTicks + targetTicks;
#endif
            bool available = Workers.HasWork || StationWork?.HasStationWork == true;
            AdvanceEmergencyResponses(seconds);
            TraceMilestone();
            foreach (var actor in order)
            {
#if DUNGEONSTORY_GRID_RENDERED_QA
                using (NeedsProfile.Auto())
#endif
                {
                    actor.AdvanceNeeds(seconds);
                    ApplySchedule(actor);
                    if (actor.DistantStationSearchStarted.HasValue &&
                        (actor.Activity != null || !actor.Worker.AwaitsDispatch || !AllowsScheduled(actor, ResidentWorkExecutor.Instance)))
                        actor.DistantStationSearchStarted = null;
                }
                var needs = new ResidentDecisionContext(actor.Needs, FreeTimeFor(actor), available);
                var previous = actor.Mood.Fixation;
#if DUNGEONSTORY_GRID_RENDERED_QA
                using (MoodProfile.Auto())
#endif
                    actor.Mood.Advance(in needs, seconds, ref breakdownRandom, distressSamples);
                var fixation = actor.Mood.Fixation;
                if (previous != fixation)
                {
                    Publish(fixation != null ? routine.Journal?.DistressStarted : routine.Journal?.DistressRecovered,
                        actor.Id, (fixation ?? previous).Label, actor.Worker.Cell, actor);
#if DUNGEONSTORY_GRID_RENDERED_QA
                    if (fixation == null) recoveredBreakdowns++; else startedBreakdowns++;
#endif
                    actor.Retry = 0;
                }
                if (fixation != null && fixation.Episodes.Length == 0 && !actor.Responding && !actor.Worker.Paused && actor.Activity?.SurvivalCare != true &&
                    (actor.Activity != null && actor.Activity != fixation.Recovery || actor.Worker.HasAssignedWork))
                {
                    EndActivity(actor);
                    Workers.InterruptForRoutine(actor.Id);
                    actor.Retry = 0;
                }
                actor.CareRetry = Math.Max(0, actor.CareRetry - seconds);
                actor.Retry = scheduleHour < 0 && wasFree != IsFreeTime ? 0 : Math.Max(0, actor.Retry - seconds);
                if (actor.ComfortingResident != null && (fixation != null || actor.Responding || actor.Worker.Paused))
                    ReleaseComfortHelper(actor);
                if (fixation?.Episodes.Length > 0 && !actor.Responding && !actor.Worker.Paused && !actor.ReceivingAssistedRest)
                {
                    if (actor.Activity?.Executor is ResidentPlayExecutor episodePlay && actor.Play == null)
                        TryMatchWaiting(actor, episodePlay);
#if DUNGEONSTORY_GRID_RENDERED_QA
                    using (BreakdownProfile.Auto())
#endif
                        AdvanceBreakdown(actor, seconds);
                    continue;
                }
                if (actor.ComfortingResident != null) continue;
                if (actor.Activity == null || actor.Responding) continue;
#if DUNGEONSTORY_GRID_RENDERED_QA
                bool wasUsingFacility = actor.UsingFacility;
#endif
#if DUNGEONSTORY_GRID_RENDERED_QA
                using (ActivityStepProfile.Auto())
#endif
                {
                    if (actor.Worker.Paused || !actor.CanAct(actor.Activity.Executor) ||
                        !actor.Activity.Executor.Step(this, actor, seconds)) EndActivity(actor);
#if DUNGEONSTORY_GRID_RENDERED_QA
                    else if (!wasUsingFacility && actor.UsingFacility)
                        TraceChoice(actor, "use-start", actor.Activity.Id, actor.Target);
#endif
                }
            }
            // Active work and needs advance on the simulation clock. Only new choices may
            // continue between rendered frames, with the same rotating visit/node budget.
            decisionsLeft = Math.Max(1, (order.Count + 9) / 10);
            decisionVisits = order.Count;
            decisionNodes = 0;
            decisionAvailable = available;
            if (!deferDecisions) RunDecisionSlice(int.MaxValue);
#if DUNGEONSTORY_GRID_RENDERED_QA
            executionTicks += Math.Max(0, Stopwatch.GetTimestamp() - begin - (scoreTicks + targetTicks - other));
#endif
        }

        internal bool ContinueDecisions(int maximumVisits)
        {
            if (maximumVisits < 1) throw new ArgumentOutOfRangeException(nameof(maximumVisits));
            if (advancing) throw new InvalidOperationException("Resident simulation cannot reenter the same world.");
            if (!HasPendingDecisions) return false;
            advancing = true;
#if DUNGEONSTORY_GRID_RENDERED_QA
            long begin = Stopwatch.GetTimestamp(), other = scoreTicks + targetTicks;
#endif
            try { RunDecisionSlice(maximumVisits); }
            finally
            {
                advancing = false;
#if DUNGEONSTORY_GRID_RENDERED_QA
                executionTicks += Math.Max(0, Stopwatch.GetTimestamp() - begin - (scoreTicks + targetTicks - other));
#endif
            }
            return HasPendingDecisions;
        }

        private void RunDecisionSlice(int maximumVisits)
        {
            while (maximumVisits-- > 0 && HasPendingDecisions)
            {
                decisionVisits--;
                long nodesBefore = Workers.ExpandedNodes;
                try
                {
                    var actor = order[cursor++];
                    if (cursor >= order.Count) cursor = 0;
                    if (actor.Worker.Paused || actor.Responding || actor.ReceivingAssistedRest ||
                        actor.Worker.Autonomy == ResidentAutonomy.None)
                    {if(DirectedWork?.HasOrder(actor.Id)==true)DirectedWork.Advance(actor.Id);continue;}
                    TryShortenFacilityTrip(actor);
                    var fixation = actor.Mood.Fixation;
                    ResidentActivity rejected = null;
                    if (actor.CareRetry <= 0)
                    {
                        var context = new ResidentDecisionContext(actor.Needs, FreeTimeFor(actor), decisionAvailable);
                        actor.CareStatus = null;
                        bool tookOver = false;
                        var activities = routine.CareActivities;
                        int urgent = -1;
                        for (int i = 0; i < activities.Length; i++)
                        {
                            bool episodeOwnsCare = fixation?.Episodes.Length > 0 &&
                                (activities[i] == fixation.Recovery || actor.Mood.Episode?.Definition.Recovery == activities[i] || actor.Mood.Episode?.Definition.Aftercare == activities[i]);
                            careMargins[i] = !episodeOwnsCare && actor.CanAct(activities[i].Executor) && (fixation == null || activities[i].SurvivalCare || activities[i] == fixation.Recovery) && (DirectedWork?.IsDrafted(actor.Id)!=true || activities[i].SurvivalCare)
                                ? activities[i].UrgencyMargin(in context) : double.NegativeInfinity;
                            // Start a real care trip while still in the authored priority band if
                            // waiting until the end of the walk would already be an emergency.
                            if (careMargins[i] < 0 && double.IsFinite(careMargins[i]) && actor.Worker.FieldReturnSeconds > 0 &&
                                (activities[i].Executor is ResidentFacilityUseExecutor { SleepingPlaceTag: not null } ||
                                 activities[i].Executor is ResidentConsumeExecutor && !actor.Worker.PackedForWork) &&
                                activities[i].PrefersCare(in context))
                            {
                                var arrival = new ResidentDecisionContext(actor.Needs, context.FreeTime, decisionAvailable, actor.Worker.FieldReturnSeconds);
                                if (activities[i].NeedsCare(in arrival)) careMargins[i] = 0;
                            }
                            if (careMargins[i] >= 0 && Outranks(i, urgent, in context)) urgent = i;
                        }
                        for (; urgent >= 0; urgent = NextUrgentCare(in context))
                        {
                            var care = activities[urgent];
                            double margin = careMargins[urgent];
                            careMargins[urgent] = double.NegativeInfinity;
                            if (fixation == null && actor.Worker.IsDeliveringCargo && care.MayFinishDelivery(margin))
                                continue;
                            TraceChoice(actor, "urgent", care.Id, actor.Target);
                            bool changingVisit = actor.Activity?.Executor.SupportsCareTakeover == true ||
                                actor.Mood.Episode?.HoldingSeat == true && Services.HoldsSeat(actor.Id);
                            if (changingVisit)
                            {
                                if (actor.Activity == care)
                                {
                                    actor.CareStatus = "긴급 자가관리 중";
                                    continue;
                                }
                                if (!care.SurvivalCare || actor.Activity?.SurvivalCare == true && actor.Activity.NeedsCare(in context) &&
                                    !actor.Activity.Executor.IsWaitingForService(actor) &&
                                    !care.CanPreemptSurvivalCare(actor.Activity, in context)) continue;
                            }
                            if (!CanYieldToCare(actor, care))
                            {
                                if (actor.Worker.HasCargo) actor.CareStatus = "배달을 마친 뒤 자가관리";
                                break;
                            }
                            if (rejected == null) decisionsLeft--;
                            bool started = changingVisit ? TrySwitchCare(actor, care) :
                                care.Executor.TryTakeOver(this, actor, care);
                            if (started)
                            {
                                tookOver = true;
                                break;
                            }
                            rejected = care;
                            actor.CareRetry = 1;
                        }
                        if (tookOver) continue;
                    }
                    // A fixation retains ordinary command control, while urgent survival care
                    // can still run through the same reservation/takeover path above.
                    if (actor.ComfortingResident != null) continue;
                    if (fixation?.Episodes.Length > 0)
                    {
                        if(actor.Mood.Episode==null && actor.Retry<=0 && actor.Activity?.SurvivalCare!=true)
                        {
                            if(rejected==null)decisionsLeft--;
                            TryStartBreakdownEpisode(actor);
                        }
                        continue;
                    }
                    if (fixation != null)
                    {
                        if (actor.Activity != null || actor.Retry > 0 || !actor.CanAct(fixation.Recovery.Executor)) continue;
                        decisionsLeft--;
                        if (fixation.Recovery.Executor.Start(this, actor)) actor.Activity = fixation.Recovery;
                        else { actor.Phase = fixation.WaitingPhase; actor.Retry = 1; }
                        continue;
                    }
                    if (actor.Activity == ResidentStationDuty.Activity && TryPrepareStationHands(actor))
                    {
                        if (rejected == null) decisionsLeft--;
                        continue;
                    }
                    if (DirectedWork?.HasOrder(actor.Id) == true)
                    {
                        DirectedWork.Advance(actor.Id);
                        if (DirectedWork.BlocksRoutine(actor.Id))
                        {
                            if(!DirectedWork.IsDrafted(actor.Id) && actor.Worker.HasCargo && actor.Worker.AwaitsDispatch)
                                Workers.TryAssignAvailableWork(actor.Id,FieldWork.Hauling);
                            if(rejected==null) decisionsLeft--;
                            continue;
                        }
                    }
                    // By the next visit to this resident the other residents have had a decision turn.
                    if (actor.ReconsiderWork && actor.Activity == ResidentStationDuty.Activity &&
                        !actor.Worker.HasCargo && actor.Worker.CanYieldForCare &&
                        StationWork is IResidentResumableStationWork resumable && resumable.TryCaptureWork(actor.Id, out _) &&
                        Workers.InterruptForRoutine(actor.Id))
                    {
                        EndActivity(actor);
                        actor.Retry = 0;
                        actor.ReconsiderWork = false;
                    }
                    if (actor.Activity?.Executor is ResidentPlayExecutor play && actor.Play == null &&
                        TryMatchWaiting(actor, play))
                    {
                        if (rejected == null) decisionsLeft--;
                        continue;
                    }
                    if (actor.Activity != null || actor.Retry > 0 || !actor.Worker.AwaitsDispatch) continue;
                    if (actor.Worker.HasCargo)
                    {
                        if (TryBeginWork(actor, committedOnly: true))
                        {
                            if (rejected == null) decisionsLeft--;
                            continue;
                        }
                        if (actor.Worker.PackedForWork &&
                            AllowsScheduled(actor, ResidentWorkExecutor.Instance) && actor.CanAct(ResidentWorkExecutor.Instance) &&
                            TryAssignPackedFieldWork(actor))
                        {
                            actor.Target = actor.Worker.WorkTarget;
                            actor.Phase = "Working";
                            actor.WorkOrders++;
                            RecordWork();
                            decisionsLeft--;
                            continue;
                        }
                        // An accepted delivery owns the cargo until the worker delivers or returns it.
                        if (!Workers.TryAssignAvailableWork(actor.Id, FieldWork.Hauling)) actor.Retry = 1;
                        else actor.Phase = "Delivering cargo";
                    }
                    else { actor.Phase = "Idle"; Choose(actor, decisionAvailable, rejected); }
                    if (rejected == null) decisionsLeft--;
                }
                finally { decisionNodes += Math.Max(0, Workers.ExpandedNodes - nodesBefore); }
            }
        }

        private bool Outranks(int candidate, int current, in ResidentDecisionContext context)
        {
            if (current < 0) return true;
            var activities = routine.CareActivities;
            var next = activities[candidate];
            var previous = activities[current];
            if (next.Executor.DecisionActionKey == CharacterActionKeys.Rest &&
                previous.Executor.DecisionActionKey == CharacterActionKeys.Rest)
                return next.RanksAbove(next.PrefersCare(in context), next.Score(in context), previous,
                    previous.PrefersCare(in context), previous.Score(in context));
            if (activities[candidate].SurvivalCare != activities[current].SurvivalCare)
                return activities[candidate].SurvivalCare;
            return careMargins[candidate] > careMargins[current];
        }

        private int NextUrgentCare(in ResidentDecisionContext context)
        {
            int best = -1;
            for (int i = 0; i < careMargins.Length; i++)
                if (careMargins[i] >= 0 && Outranks(i, best, in context)) best = i;
            return best;
        }

        private void TryShortenFacilityTrip(ResidentAgent actor)
        {
            if (actor.RestaurantMeal)
            {
                TryShortenMealPickup(actor);
                return;
            }
            if (actor.UsingFacility || actor.Mood.Fixation != null || actor.Target == null ||
                actor.Activity?.Executor is not ResidentFacilityUseExecutor use || use.Request.IsSleep ||
                !Services.HoldsSeat(actor.Id) || actor.LastServiceAvailability == Services.AvailabilityRevision) return;
            actor.LastServiceAvailability = Services.AvailabilityRevision;
            if (!Workers.TryPlanActivityFacility(actor.Id, actor.Target, out long currentCost,
                acceptHeldCargo: actor.Worker.HasCargo && actor.Activity.SurvivalCare, accessScope: CareAccess(actor)) || currentCost <= 0) return;
            string previous = actor.Target;
            var care = actor.Activity;
            Services.TrySwitchVisit(actor.Id, () => TryBookService(actor, use.Request, care,
                excludedFacility: previous, maximumRouteCost: currentCost));
            actor.LastServiceAvailability = Services.AvailabilityRevision;
        }

        private void TryShortenMealPickup(ResidentAgent actor)
        {
            if (actor.UsingFacility || actor.Mood.Fixation != null || Dining == null ||
                actor.LastServiceAvailability == Services.AvailabilityRevision ||
                !Services.HoldsSeat(actor.Id) || !Dining.TryReadPickup(actor.Id, out _)) return;
            actor.LastServiceAvailability = Services.AvailabilityRevision;
            if (mealQueryActor != null) throw new InvalidOperationException("Resident dining query cannot reenter the same world.");
            mealQueryActor = actor;
            mealQueryHoldsCargo = actor.Worker.HasCargo && actor.Activity?.SurvivalCare == true;
            mealQueryAccess = CareAccess(actor);
            try
            {
                Services.TrySwitchVisit(actor.Id, () =>
                {
                    if (!Dining.TryShortenPickup(actor.Id, actor.Worker.Cell, mealRouteCost, out var table, out var item)) return false;
                    Workers.StopActivityMovement(actor.Id);
                    actor.Target = table;
                    actor.Item = item;
                    actor.AwaitingMealService = false;
                    return true;
                });
            }
            finally
            {
                mealQueryActor = null;
                mealQueryHoldsCargo = false;
                mealQueryAccess = TraversalAccessScope.GeneralWork;
                actor.LastServiceAvailability = Services.AvailabilityRevision;
            }
        }

        private bool TrySwitchCare(ResidentAgent actor, ResidentActivity care)
        {
            var episode = actor.Mood.Episode;
            bool held = episode?.HoldingSeat == true;
            bool started;
            if (actor.PickupMeal)
                started = FoodPickup.TrySwitchPickup(actor.Id, () =>
                {
                    // The pickup owner retains the old claim. Stop must not cancel the
                    // new claim installed by replacement care under the same actor ID.
                    actor.PickupMeal = false;
                    bool replaced = false;
                    try { replaced = care.Executor.TryTakeOver(this, actor, care); return replaced; }
                    finally { if (!replaced) actor.PickupMeal = true; }
                });
            else started = Services.HoldsSeat(actor.Id)
                ? Services.TrySwitchVisit(actor.Id, () => care.Executor.TryTakeOver(this, actor, care))
                : care.Executor.TryTakeOver(this, actor, care);
            if (started && held) { episode.HoldingSeat = false; episode.Elapsed = 0; }
            return started;
        }

        private static bool CanYieldToCare(ResidentAgent actor, ResidentActivity care) =>
            actor.Worker.CanYieldForCare || care.SurvivalCare && actor.Worker.CanYieldForSurvivalCare;

        internal bool TryBeginReservedCare(ResidentAgent actor, ResidentActivity care)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            bool leavingWorkOrLeisure = actor.Activity != null || !actor.Worker.AwaitsDispatch;
#endif
            if (actor.Responding || !actor.CanAct(care.Executor) || !CanYieldToCare(actor, care) ||
                !Workers.InterruptForRoutine(actor.Id)) return false;
            ReleaseComfortHelper(actor);
            EndActivity(actor);
            actor.UsingFacility = false;
            actor.Activity = care;
            actor.CareStatus = "긴급 자가관리 중";
#if DUNGEONSTORY_GRID_RENDERED_QA
            selfCareStarts++;
            if (leavingWorkOrLeisure) selfCareInterruptions++;
            actor.CountSelfCareOutcome = true;
#endif
            return true;
        }

        internal void InterruptUnavailableFacility(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            foreach (var actor in order)
            {
                if (actor.Target != id || actor.Activity == null) continue;
                EndActivity(actor);
                Workers.InterruptForRoutine(actor.Id);
                actor.Retry = 0;
            }
        }

        private void EndActivity(ResidentAgent actor)
        {
            string careFailure = actor.PrimitiveCare?.CompletionFailed == true ? actor.CareStatus : null;
            TraceChoice(actor, actor.UsingFacility ? "end-use" : "end-action", actor.Activity?.Id, actor.Target);
            actor.Activity?.Executor.Stop(this, actor);
#if DUNGEONSTORY_GRID_RENDERED_QA
            actor.CountSelfCareOutcome = false;
#endif
            if (actor.Responding)
            {
                actor.Responding = false;
                if (--activeEmergencies == 0) Workers.ClearEvacuationRoutes();
            }
            actor.CareStatus = careFailure;
            actor.Activity = null; actor.Target = null; actor.Item = null; actor.Phase = careFailure ?? "Idle";
            actor.Elapsed = 0;
        }
        private void Choose(ResidentAgent actor, bool available, ResidentActivity rejected)
        {
            if (TryAfterToiletWash(actor)) return;
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var profile = ChooseProfile.Auto();
            decisions++;
#endif
            var state = new ResidentDecisionContext(actor.Needs, FreeTimeFor(actor), available);
            var role = RoleTree(CharacterRoleKind.Resident);
            bool stationConsidered = false;
            // A failed reservation changes availability, but never the inputs to this utility evaluation.
            for (int pass = 0; pass <= decisionScores.Length; pass++)
            {
#if DUNGEONSTORY_GRID_RENDERED_QA
                long scoring = Stopwatch.GetTimestamp();
#endif
                int best = -1;
                Array.Fill(groupCandidates, -1);
                executableRoleActions.Clear();
                executableRoleActions.Add(CharacterActionKeys.Duty);
                double high = 0;
                for (int i = 0; i < decisionScores.Length; i++)
                {
                    if (pass == 0)
                    {
                        var activity = routine.Activities[i];
                        bool eligible = activity != rejected && actor.CanAct(activity.Executor) && activity.Executor.IsAvailable(this, actor);
                        bool care = eligible && activity.PrefersCare(in state);
                        eligible &= care || AllowsScheduled(actor, activity.Executor);
                        preferredSchedule[i] = eligible && PrefersScheduled(actor, activity);
                        decisionScores[i] = eligible ? activity.Score(in state) : 0;
                        if (preferredSchedule[i]) decisionScores[i] = Math.Max(.001, decisionScores[i]);
                        preferredSurvival[i] = eligible && care;
                    }
                    double score = decisionScores[i];
                    bool survival = preferredSurvival[i];
                    if (!survival && score <= 0) continue;
                    var candidate = routine.Activities[i];
                    int group = activityGroups[i];
                    if (group >= 0)
                    {
                        int previous = groupCandidates[group];
                        // Preserve the order in which eligible groups first occur on this pass.
                        if (previous < 0) executableRoleActions.Add(candidate.Executor.DecisionActionKey);
                        if (previous < 0 ||
                            RanksForSchedule(i, previous))
                            groupCandidates[group] = i;
                    }
                    if (best < 0 || RanksForSchedule(i, best))
                    { high = score; best = i; }
                }
                // Duty retains the settlement's ordinary utility/work evaluation. Other keys
                // offer the leading eligible activity from their own executor group.
                string selected = role.Select(offeredRoleActions);
                if (selected == null) break;
                if (selected != CharacterActionKeys.Duty)
                {
                    if (!roleActionGroups.TryGetValue(selected, out int group) || (best = groupCandidates[group]) < 0) break;
                }
                if (best >= 0) high = decisionScores[best];
#if DUNGEONSTORY_GRID_RENDERED_QA
                scoreTicks += Stopwatch.GetTimestamp() - scoring;
#endif
                if (pass == 0) TraceScores(actor, best);
                if (selected == CharacterActionKeys.Duty && !stationConsidered && (best < 0 ||
                    !preferredSurvival[best] && !preferredSchedule[best] && routine.Activities[best].Executor.YieldsToCommittedWork))
                {
                    stationConsidered = true;
                    if (TryBeginWork(actor, committedOnly: true))
                    {
                        TraceChoice(actor, "started", actor.Activity.Id, actor.Target);
                        return;
                    }
                }
                if (best < 0) break;
                if (routine.Activities[best].Executor is ResidentConsumeExecutor eating && eating.VisitingPickupCountsAsMeal &&
                    TryPrepareHands(actor, actor.Worker.Cell)) return;
                decisionScores[best] = 0;
                preferredSurvival[best] = false;
                preferredSchedule[best] = false;
                actor.Activity = routine.Activities[best]; actor.Elapsed = 0;
#if DUNGEONSTORY_GRID_RENDERED_QA
                long selecting = Stopwatch.GetTimestamp();
#endif
                bool started;
#if DUNGEONSTORY_GRID_RENDERED_QA
                using (StartProfile.Auto())
#endif
                { started = actor.Activity.Executor.Start(this, actor); }
#if DUNGEONSTORY_GRID_RENDERED_QA
                long elapsed = Stopwatch.GetTimestamp() - selecting;
                targetTicks += elapsed;
                StartCalls++;
                if (elapsed > slowestStartTicks)
                {
                    slowestStartTicks = elapsed;
                    slowestStartActivity = routine.Activities[best].Id;
                }
                if (!started) failedStarts++;
#endif
                TraceChoice(actor, started ? "start" : "start-failed", routine.Activities[best].Id, actor.Target, high);
                if (started) return;
                actor.Activity = null;
            }
            actor.Retry = 1;
        }

        internal bool TryBeginWork(ResidentAgent actor, bool committedOnly = false)
        {
            if (!actor.CanAct(ResidentWorkExecutor.Instance) || !actor.Worker.AwaitsDispatch) return false;
            bool hasCargo = actor.Worker.HasCargo;
            if (!hasCargo && !AllowsScheduled(actor, ResidentWorkExecutor.Instance)) return false;
            bool claimed = committedOnly || hasCargo
                ? StationWork != null && StationWork.TryGetCommittedWorkKind(actor.Id, out string kind) &&
                    (!hasCargo || AcceptsHeldStationCargo(actor.Id, kind)) &&
                    actor.WorkPolicy.Priority(kind) != 0 && TryGetStationOptions(kind, out var options) && TryStation(actor, kind, options)
                : TryClaimByPriority(actor);
            if (!claimed) return false;
            actor.WorkOrders++;
            RecordWork();
            return true;
        }

        private bool TryClaimByPriority(ResidentAgent actor)
        {
            actor.ReconsiderWork = false;
            bool offers = StationWork?.HasStationWork == true;
            for (int priority = 1; priority <= ResidentWorkPolicy.Levels; priority++)
            {
                for (int i = 0; i < stationDuties.Count; i++)
                {
                    var duty = stationDuties[i];
                    if (actor.WorkPolicy.Priority(duty.kind) == priority && TryResumeStation(actor, duty.kind, null, duty.options))
                        return true;
                }
                var field = actor.WorkPolicy.FieldsAt(priority);
                if (field != FieldWork.None && TryAssignFieldWork(actor, field))
                {
                    actor.Target = actor.Worker.WorkTarget;
                    actor.Phase = "Working";
                    return true;
                }
                if (!offers) continue;
                for (int i = 0; i < stationDuties.Count; i++)
                {
                    var duty = stationDuties[i];
                    if (actor.WorkPolicy.Priority(duty.kind) == priority && TryStation(actor, duty.kind, duty.options))
                        return true;
                }
            }
            return false;
        }

        internal bool TryGetStationOptions(string kind, out StationDutyOptions options)
        {
            for (int i = 0; i < stationDuties.Count; i++)
                if (stationDuties[i].kind == kind) { options = stationDuties[i].options; return true; }
            options = default;
            return false;
        }

        internal bool AcceptsHeldStationCargo(string resident, string kind) =>
            StationWork is IResidentStationCargo cargo && cargo.AcceptsHeldCargo(resident, kind);

        private bool PreferNearbyStations(ResidentAgent actor, string kind) =>
            routine.MaximumStationTravelSeconds > 0 &&
            kind is ResidentWorkKinds.Cultivation or ResidentWorkKinds.Production or ResidentWorkKinds.Cooking or ResidentWorkKinds.Checkout &&
            !actor.Worker.HasCargo && !StationWork.TryGetCommittedWorkKind(actor.Id, out _);

        private bool TryAssignPackedFieldWork(ResidentAgent actor)
        {
            for (int priority = 1; priority <= ResidentWorkPolicy.Levels; priority++)
            {
                var allowed = actor.WorkPolicy.FieldsAt(priority) & FieldWork.HarvestOrders;
                if (allowed != FieldWork.None && TryAssignFieldWork(actor, allowed)) return true;
            }
            return false;
        }

        private bool TryAssignFieldWork(ResidentAgent actor, FieldWork field)
        {
            if ((field & FieldWork.Hauling) == 0 || routine.MaximumStationTravelSeconds <= 0)
                return Workers.TryAssignAvailableWork(actor.Id, field);
            if (Workers.TryAssignAvailableWork(actor.Id, field, WorkSearchCostLimit(actor))) return true;
            actor.DistantStationSearchStarted ??= journalTime;
            return false;
        }

        private long WorkSearchCostLimit(ResidentAgent actor)
        {
            double budget = routine.MaximumStationTravelSeconds;
            double elapsed = journalTime - (actor.DistantStationSearchStarted ?? journalTime);
            return elapsed >= budget ? long.MaxValue : ResidentServiceRequest.TravelLimit(budget + elapsed);
        }

        private bool WithinStationSearch(ResidentAgent actor, long routeCost)
        {
            // Give local workers first refusal without taking a reservation. Expand the
            // range as idle time accrues, then allow any reachable job after one budget.
            if (routeCost < WorkSearchCostLimit(actor)) return true;
            actor.DistantStationSearchStarted ??= journalTime;
            return false;
        }

        private bool TryStation(ResidentAgent actor, string kind, StationDutyOptions options)
        {
            bool preferNearby = PreferNearbyStations(actor, kind);
            if (StationWork is IResidentStationCandidates source &&
                source.TryReadCandidateStations(actor.Id, kind, stationRouteCandidates))
            {
                bool cargo = AcceptsHeldStationCargo(actor.Id, kind);
                bool beyondRange = false;
                bool CanClaim(string station)
                {
                    if (!Workers.TryPlanActivityFacility(actor.Id, station, out long cost,
                        requireSameRoom: options.SameRoom, acceptHeldCargo: cargo)) return false;
                    beyondRange = preferNearby && !WithinStationSearch(actor, cost);
                    return !beyondRange;
                }
                if (options.SameRoom)
                    Workers.ReadActivityFacilityCosts(actor.Id, stationRouteCandidates, stationRouteCosts,
                        requireSameRoom: true, acceptHeldCargo: cargo);
                while (stationRouteCandidates.Count > 0)
                {
                    int selected = -1;
                    if (options.SameRoom)
                    {
                        long best = long.MaxValue;
                        for (int i = 0; i < stationRouteCosts.Count; i++)
                            if (stationRouteCosts[i] is long cost && cost < best) { best = cost; selected = i; }
                    }
                    else Workers.TrySelectActivityFacility(actor.Id, stationRouteCandidates, out selected, cargo);
                    if (selected < 0) return false;
                    if (source.TryClaimSpecifiedStation(actor.Id, kind, stationRouteCandidates[selected], CanClaim))
                        return StartClaimedStation(actor, kind, options);
                    if (beyondRange) return false; // Even the nearest candidate is outside the search.
                    stationRouteCandidates.RemoveAt(selected);
                    if (options.SameRoom) stationRouteCosts.RemoveAt(selected);
                }
                return false;
            }
            if (!StationWork.TryClaimStation(actor.Id, kind,
                    station => Workers.TryPlanActivityFacility(actor.Id, station, out long cost, requireSameRoom: options.SameRoom,
                        acceptHeldCargo: AcceptsHeldStationCargo(actor.Id, kind)) && (!preferNearby || WithinStationSearch(actor, cost)))) return false;
            return StartClaimedStation(actor, kind, options);
        }

        private bool TryResumeStation(ResidentAgent actor, string kind, string station, StationDutyOptions options)
        {
            if (!actor.WorkResumption.TryResume(StationWork, actor.Id, kind, station,
                target => Workers.TryPlanActivityFacility(actor.Id, target, out long cost, requireSameRoom: options.SameRoom,
                    acceptHeldCargo: AcceptsHeldStationCargo(actor.Id, kind)) &&
                    (!PreferNearbyStations(actor, kind) || WithinStationSearch(actor, cost)))) return false;
            return StartClaimedStation(actor, kind, options);
        }

        private bool StartClaimedStation(ResidentAgent actor, string kind, StationDutyOptions options)
        {
            actor.StationKind = kind;
            actor.StationOptions = options;
            actor.Activity = ResidentStationDuty.Activity;
            if (!ResidentStationDuty.Activity.Executor.Start(this, actor))
            {
                StationWork.ReleaseStationClaim(actor.Id);
                actor.StationKind = null;
                return false;
            }
            return true;
        }

        private readonly struct ServiceCandidate : IComparable<ServiceCandidate>
        {
            internal readonly ServiceLocation Table;
            internal readonly string Item;
            internal readonly long Distance;
            internal ServiceCandidate(ServiceLocation table, string item, CellCoord origin)
            {
                Table = table; Item = item;
                Distance = Math.Abs((long)table.Cell.X - origin.X) + Math.Abs((long)table.Cell.Y - origin.Y);
            }
            public int CompareTo(ServiceCandidate other)
            {
                int c = Distance.CompareTo(other.Distance);
                return c != 0 ? c : string.CompareOrdinal(Table.Id, other.Table.Id);
            }
        }

        internal bool IsSurvivalCare(string activity)=>routine.FindActivity(activity,out _)?.SurvivalCare==true;

        internal MovementResult ApproachService(ResidentAgent actor, double seconds, bool sameRoom=false)
        {
            if (actor.RestaurantMeal && Dining.TryReadPickup(actor.Id, out var pickup))
                return Workers.TryApproachFacilityForActivity(actor.Id, pickup, seconds,
                    actor.Mood.Fixation != null || actor.Activity?.SurvivalCare == true, false, CareAccess(actor));
            if (actor.RestaurantMeal)
                return Dining.TryReadSeat(actor.Id, out var diningSeat)
                    ? MoveForCare(actor, diningSeat, seconds) : MovementResult.Unreachable;
            if (Services.TryReadSeatPosition(actor.Target, actor.Id, out var seat, out _))
                return MoveForCare(actor, seat, seconds);
            if (CleanCarePath(actor) != null) return MovementResult.Unreachable;
            return Workers.TryApproachFacilityForActivity(actor.Id,actor.Target,seconds,actor.Mood.Fixation!=null || actor.Activity?.SurvivalCare==true,sameRoom,CareAccess(actor));
        }

        internal bool TryBeginNaturalIntake(ResidentAgent actor, string item, int units, ResidentActivity care)
        {
            if (NaturalIntake == null || (care == null ? !actor.Worker.CanApproachActivity(actor.Mood.Fixation != null || actor.Activity?.SurvivalCare == true) : !CanYieldToCare(actor, care)) ||
                !Workers.TryFindActivityPosition(actor.Id, cell => !IsDangerous(cell) && NaturalIntake.CanDrinkAt(cell, item, units), out var bank, CareAccess(actor, care))) return false;
            if (care != null && !TryBeginReservedCare(actor, care)) return false;
            actor.NaturalIntakeTarget = bank;
            actor.Item = item;
            actor.Target = null;
            actor.RestaurantMeal = false;
            actor.CareStatus = null;
            actor.Phase = "Going to water bank";
            return true;
        }

        internal bool TryBookService(ResidentAgent actor, ResidentServiceRequest request, ResidentActivity care = null,
            CellCoord? boundaryOrigin = null, int maximumDistance = 0, bool requireSameRoom = false,
            string excludedFacility = null, long maximumRouteCost = long.MaxValue)
        {
            var accessScope = CareAccess(actor, care);
            if (care?.Executor is ResidentFacilityUseExecutor use)
                maximumRouteCost = Math.Min(maximumRouteCost, use.RouteCostLimit);
            bool holdingOrder = actor.Mood.Fixation != null || actor.Worker.HasCargo && care?.SurvivalCare==true;
            if (care == null ? !actor.Worker.CanApproachActivity(holdingOrder) : !CanYieldToCare(actor, care))
            {
                TraceChoice(actor, "worker-unavailable", care?.Id ?? actor.Activity?.Id);
                return false;
            }
            var locations = GetServiceLocations(request.FacilityTag).ordered;
            candidates.Clear();
            var origin = actor.Worker.Cell;
            string preferredBed = null;
            if (request.IsSleep && assignedBeds.Count != 0)
            {
                RefreshSleepingPlaces();
                assignedBeds.TryGetValue(actor.Id, out preferredBed);
            }
            foreach (var table in locations)
                if (table.Id != excludedFacility && (!boundaryOrigin.HasValue || (Math.Abs((long)table.Cell.X - boundaryOrigin.Value.X) + Math.Abs((long)table.Cell.Y - boundaryOrigin.Value.Y) <= maximumDistance &&
                    (!requireSameRoom || InSameRoom?.Invoke(boundaryOrigin.Value, table.Cell) == true))) &&
                    EpisodeAllowsService(actor, table) && (!request.IsSleep || CanUseSleepingPlace(actor.Id, table.Id)) &&
                    IsServicePlaceSafe(table) && Services.TryOffer(table.Id, request, out var item) &&
                    (!boundaryOrigin.HasValue || Workers.TryPlanNearbyActivityFacility(actor.Id, table.Id, maximumDistance, out _, holdingOrder, accessScope)))
                    candidates.Add(new ServiceCandidate(table, item, origin));
            // Straight-line ordering only seeds the cost bound. The selected destination
            // uses the actual route, including stairs, doors and the worker's movement rules.
            candidates.Sort();
            serviceRouteCandidates.Clear();
            foreach (var candidate in candidates) serviceRouteCandidates.Add(candidate.Table.Id);
            bool hadOffer = candidates.Count > 0;
            while (candidates.Count > 0)
            {
                int selected = preferredBed == null ? -1 : serviceRouteCandidates.IndexOf(preferredBed);
                bool byShortestRoute = selected < 0;
                preferredBed = null;
                if (selected < 0 && !Workers.TrySelectActivityFacility(actor.Id, serviceRouteCandidates, out selected, holdingOrder, accessScope)) break;
                var candidate = candidates[selected];
                candidates.RemoveAt(selected);
                serviceRouteCandidates.RemoveAt(selected);
                if (!EpisodeAllowsService(actor, candidate.Table)) continue;
                if (!IsServicePlaceSafe(candidate.Table)) { TraceChoice(actor,"unsafe-service",care?.Id ?? actor.Activity?.Id,candidate.Table.Id); continue; }
                if (care != null || maximumRouteCost != long.MaxValue)
                {
                    // Check the budget before redirecting the worker or reserving a seat.
                    if (!Workers.TryPlanActivityFacility(actor.Id, candidate.Table.Id, out var candidateCost, acceptHeldCargo: holdingOrder, accessScope: accessScope))
                    { TraceChoice(actor,"unreachable-service",care?.Id ?? actor.Activity?.Id,candidate.Table.Id); continue; }
                    if (candidateCost >= maximumRouteCost)
                    {
                        TraceChoice(actor,"service-too-far",care?.Id ?? actor.Activity?.Id,candidate.Table.Id);
                        if (byShortestRoute) break;
                        continue;
                    }
                }
                if (care != null)
                {
                    if (!Services.TryBook(candidate.Table.Id,actor.Id,request,candidate.Item)) { TraceChoice(actor,"unbookable-service",care.Id,candidate.Table.Id); continue; }
                    if(!HasCleanReservedServiceRoute(actor,candidate.Table.Id,accessScope))
                    {Services.EndVisit(candidate.Table.Id,actor.Id,false);continue;}
                    TraceChoice(actor, "reserved", care.Id, candidate.Table.Id);
                    if (!TryBeginReservedCare(actor, care))
                    {
                        Services.EndVisit(candidate.Table.Id, actor.Id, false);
                        TraceChoice(actor, "released-takeover-failed", care.Id, candidate.Table.Id);
                        return false;
                    }
                }
                else
                {
                    if (!Workers.TryBeginActivityFacility(actor.Id,candidate.Table.Id,out _,holdingOrder,accessScope)) { TraceChoice(actor,"unreachable-service",actor.Activity?.Id,candidate.Table.Id); continue; }
                    if (!Services.TryBook(candidate.Table.Id, actor.Id, request, candidate.Item))
                    {
                        TraceChoice(actor,"unbookable-service",actor.Activity?.Id,candidate.Table.Id);
                        Workers.StopActivityMovement(actor.Id);
                        continue;
                    }
                    if(!HasCleanReservedServiceRoute(actor,candidate.Table.Id,accessScope))
                    {Services.EndVisit(candidate.Table.Id,actor.Id,false);Workers.StopActivityMovement(actor.Id);continue;}
                    actor.CareStatus = null;
                    TraceChoice(actor, "reserved", actor.Activity?.Id, candidate.Table.Id);
                }
                actor.Target = candidate.Table.Id; actor.Item = candidate.Item; actor.Phase = request.FacilityTag == null ? "Going to table" : "Going to facility";
                return true;
            }
            TraceChoice(actor, !hadOffer ? "no-offer" : "no-bookable-route", care?.Id ?? actor.Activity?.Id);
            if (care != null)
            {
                actor.CareStatus = !hadOffer
                    ? (request.FacilityTag == null ? "섭취할 물품과 빈 좌석이 필요합니다." : "사용할 수 있는 시설이 없습니다.")
                    : "시설 접근 또는 자리·물품 예약이 필요합니다.";
            }
            return false;
        }

        private bool HasCleanReservedServiceRoute(ResidentAgent actor,string service,TraversalAccessScope accessScope)
        {
            var allowed=CleanCarePath(actor);
            if(allowed==null)return true;
            return Services.TryReadSeatPosition(service,actor.Id,out var seat,out _) &&
                Workers.TryPlanActivityPositionAvoiding(actor.Id,seat,allowed,out _,accessScope);
        }

        internal bool TryBookDirectConsumption(ResidentAgent actor, ResidentServiceRequest request, ResidentActivity care, bool countsAsMeal)
        {
            bool holdingCargo = actor.Mood.Fixation != null || care?.SurvivalCare == true;
            if (FoodPickup == null || (care == null ? !actor.Worker.CanApproachActivity(holdingCargo) : !CanYieldToCare(actor, care)) ||
                !FoodPickup.TryReserve(actor.Id, request, out var ground, out var food)) return false;
            if (care != null && !TryBeginReservedCare(actor, care)) { FoodPickup.Cancel(actor.Id); return false; }
            actor.PickupMeal = true; actor.NaturalIntakeTarget = ground; actor.Item = food; actor.Target = FoodPickup.FacilityFor(actor.Id);
            actor.RestaurantMeal = false; actor.Elapsed = 0; actor.Phase = countsAsMeal ? "Going to food pickup" : "Going to drink pickup";
            return true;
        }

        internal bool TryOrderMeal(ResidentAgent actor, string itemFilter, ResidentActivity care, long travelLimit)
        {
            bool holdingCargo = actor.Mood.Fixation != null || actor.Worker.HasCargo && care?.SurvivalCare==true;
            if (Dining == null || (care == null ? !actor.Worker.CanApproachActivity(holdingCargo) : !CanYieldToCare(actor, care)))
                return false;

            if (mealQueryActor != null) throw new InvalidOperationException("Resident dining query cannot reenter the same world.");
            string table, item;
            mealQueryActor = actor;
            mealQueryHoldsCargo = holdingCargo;
            mealQueryAccess = CareAccess(actor, care);
            try
            {
                if (!Dining.TryOrder(actor.Id, actor.Worker.Cell, itemFilter, mealRouteCost, mealCookAvailable, travelLimit, out table, out item))
                    return false;
            }
            finally
            {
                mealQueryActor = null;
                mealQueryHoldsCargo = false;
                mealQueryAccess = TraversalAccessScope.GeneralWork;
            }
            if (care != null && !TryBeginReservedCare(actor, care))
            {
                Dining.CancelMeal(actor.Id);
                return false;
            }
            if (care == null) actor.CareStatus = null;
            actor.RestaurantMeal = true;
            actor.AwaitingMealService = false;
            actor.Target = table;
            actor.Item = item;
            actor.Phase = "Going to restaurant table";
            return true;
        }

        private ResidentAgent MealQueryActor => mealQueryActor ??
            throw new InvalidOperationException("Resident dining callbacks are only valid during the order query.");

        private void MealRouteCost(IReadOnlyList<ServiceLocation> locations, List<long?> costs)
        {
            var actor = MealQueryActor;
            mealRouteFacilities.Clear();
            for (int i = 0; i < locations.Count; i++) mealRouteFacilities.Add(locations[i].Id);
            Workers.ReadActivityFacilityCosts(actor.Id, mealRouteFacilities, costs,
                requireSameRoom: false, acceptHeldCargo: mealQueryHoldsCargo, accessScope: mealQueryAccess);
            for (int i = 0; i < locations.Count; i++)
                if (IsDangerous(locations[i].Cell)) costs[i] = null;
        }

        private bool MealCookAvailable(Predicate<string> canStaffKitchen)
        {
            var actor = MealQueryActor;
            foreach (var other in order)
                if (other != actor && !other.RestaurantMeal && !other.Worker.Paused && other.CanAct(ResidentWorkExecutor.Instance) &&
                    other.WorkPolicy.Priority(ResidentWorkKinds.Cooking) != 0 && canStaffKitchen(other.Id)) return true;
            return false;
        }

        [Conditional("DUNGEONSTORY_GRID_RENDERED_QA")]
        internal void RecordFacilityUse(int slot, double seconds, bool completed)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            if (slot < 0) return;
            facilitySeconds[slot] += seconds;
            if (completed) facilityUses[slot]++;
#endif
        }
#if DUNGEONSTORY_GRID_RENDERED_QA
        private long[] facilityUses;
        private double[] facilitySeconds;
        public double FacilityUseSecondsForQa(string needId) =>
            routine != null && routine.TryFindNeed(needId, out int slot) ? facilitySeconds[slot] : 0;
        public long CompletedFacilityUsesForQa(string needId) =>
            routine != null && routine.TryFindNeed(needId, out int slot) ? facilityUses[slot] : 0;
#endif

        [Conditional("DUNGEONSTORY_GRID_RENDERED_QA")]
        internal void RecordWork() {
#if DUNGEONSTORY_GRID_RENDERED_QA
            workOrders++;
#endif
        }
        [Conditional("DUNGEONSTORY_GRID_RENDERED_QA")]
        internal void RecordMeal(ResidentAgent actor) {
#if DUNGEONSTORY_GRID_RENDERED_QA
            meals++;
            if(actor.Target!=null && actor.Item!=null)
            {
                var key=(actor.Target,actor.Item);
                mealSourcesForQa.TryGetValue(key,out long count);
                mealSourcesForQa[key]=count+1;
            }
            if (actor.CountSelfCareOutcome) selfCareMeals++;
#endif
        }
#if DUNGEONSTORY_GRID_RENDERED_QA
        private readonly Dictionary<(string Source,string Item),long> mealSourcesForQa=new();
        public long ReadMealsAtSourceForQa(string source,string item) => mealSourcesForQa.TryGetValue((source,item),out var count)?count:0;
        public long StartCalls { get; private set; }
        private long slowestStartTicks;
        private string slowestStartActivity;
        public (string Activity, long Ticks) TakeSlowestStartForQa()
        {
            var sample = (slowestStartActivity, slowestStartTicks);
            slowestStartActivity = null;
            slowestStartTicks = 0;
            return sample;
        }

        private long startedBreakdowns, recoveredBreakdowns;
        public (long Started, long Recovered) BreakdownMetrics => (startedBreakdowns, recoveredBreakdowns);
        private long selfCareStarts, selfCareInterruptions, selfCareMeals;
        public (long Starts, long Interruptions, long Meals) SelfCareMetrics =>
            (selfCareStarts, selfCareInterruptions, selfCareMeals);
        private long decisions, workOrders, meals, sharedGames, failedStarts, scoreTicks, targetTicks, executionTicks;
        public (long Decisions, long WorkOrders, long MealsCompleted, long SharedPlaySessions, long FailedStarts,
            long ScoreTicks, long TargetPathTicks, long ExecutionTicks) Metrics =>
            (decisions, workOrders, meals, sharedGames, failedStarts, scoreTicks, targetTicks, executionTicks);
#endif
    }
}
