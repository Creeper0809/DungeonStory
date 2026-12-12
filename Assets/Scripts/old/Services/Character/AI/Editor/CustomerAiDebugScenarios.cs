using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class CustomerAiDebugScenarios
{
    public static string VerifyDiscardedSpawnDiagnosis()
    {
        var root = new GameObject("spawn-diagnosis-fixture");
        root.SetActive(false);
        var data = ScriptableObject.CreateInstance<CharacterSO>();
        var species = ScriptableObject.CreateInstance<CharacterSpeciesSO>();
        var pool = new UnityEngine.Pool.ObjectPool<GameObject>(
            () => throw new InvalidOperationException("qa:unexpected-spawn-pool-get"));
        try
        {
            species.ownerSelectionPolicy = SpeciesOwnerSelectionPolicy.Selectable;
            species.homeFactionId = string.Empty;
            data.id = 9237;
            data.characterType = CharacterType.Customer;
            data.species = species;
            var actor = root.AddComponent<CharacterActor>();
            var manager = root.AddComponent<OwnerRunManager>();
            var spawner = root.AddComponent<CharacterSpawner>();
            var regular = root.AddComponent<RegularCustomerRuntime>();
            void Set(object target, string field, object value) =>
                (target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("Missing fixture field:" + field)).SetValue(target, value);
            Set(manager, "currentOwnerActor", actor);
            Set(spawner, "ownerRunManagerProvider", new SpawnDiagnosisOwnerProvider(manager));
            Set(spawner, "regularCustomers", regular);
            Set(spawner, "gridSystemProvider", new SpawnDiagnosisMissingGrid());
            var population = new SpawnDiagnosisPopulation();
            Set(spawner, "characterPopulationService", population);
            spawner.characterPool = pool;
            spawner.characters = new[] { data };
            var cases = new List<object>();
            foreach (var input in new[] {
                (Rows: new[] { new WorldCharacterProfile { persistentId = "character:spawn-diagnosis:other", characterDataId = data.id + 1 } },
                    Expected: CharacterSpawnRejection.PopulationProfileNotCreated),
                (Rows: new[] { new WorldCharacterProfile { persistentId = "character:spawn-diagnosis:preparing", characterDataId = data.id } },
                    Expected: CharacterSpawnRejection.PopulationProfilePreparing),
                (Rows: new[] { new WorldCharacterProfile { persistentId = "character:spawn-diagnosis:visiting", characterDataId = data.id, isVisiting = true } },
                    Expected: CharacterSpawnRejection.PopulationProfileAlreadyVisiting),
                (Rows: new[] { new WorldCharacterProfile { persistentId = "character:spawn-diagnosis:unavailable", characterDataId = data.id, isAlive = false } },
                    Expected: CharacterSpawnRejection.PopulationProfileUnavailable) })
            {
                population.Rows = input.Rows;
                population.AcquireCalls = population.ProfileReads = 0;
                population.FailProfiles = true;
                if (spawner.TrySpawnCharacter(data.id) || population.AcquireCalls != 1 || population.ProfileReads != 0)
                    throw new InvalidOperationException("Bool spawn changed acquisition/result or read unused profiles.");
                population.FailProfiles = false;
                population.AcquireCalls = population.ProfileReads = 0;
                if (spawner.TrySpawnCharacter(data.id, out var rejection) || rejection != input.Expected
                    || population.AcquireCalls != 1 || population.ProfileReads != 1)
                    throw new InvalidOperationException("Detailed spawn rejection changed:" + input.Expected);
                cases.Add(new { expected = input.Expected.ToString(), boolProfileReads = 0,
                    detailedProfileReads = population.ProfileReads, acquiredOnce = true });
            }
            population.FailAcquire = true;
            int propagatedAcquireFailures = 0;
            for (int detailed = 0; detailed < 2; detailed++)
            {
                try
                {
                    if (detailed == 0) spawner.TrySpawnCharacter(data.id);
                    else spawner.TrySpawnCharacter(data.id, out _);
                }
                catch (InvalidOperationException exception) when (exception.Message == "qa:spawn-acquire-failed")
                { propagatedAcquireFailures++; }
            }
            if (propagatedAcquireFailures != 2) throw new InvalidOperationException("Spawn acquisition failure hidden.");
            population.FailAcquire = false;
            population.Returned = new WorldCharacterProfile { persistentId = "character:spawn-diagnosis:visitor" };
            population.ProfileReads = population.CancelCalls = 0;
            if (spawner.TrySpawnCharacter(data.id) || population.CancelCalls != 1 || population.ProfileReads != 0)
                throw new InvalidOperationException("Bool spawn entry failure did not cancel acquisition once.");
            population.CancelCalls = 0;
            if (spawner.TrySpawnCharacter(data.id, out var entryFailure)
                || entryFailure != CharacterSpawnRejection.EntryUnavailable || population.CancelCalls != 1)
                throw new InvalidOperationException("Detailed spawn entry failure changed.");
            return Newtonsoft.Json.JsonConvert.SerializeObject(new { passed = true, cases,
                acquisitionFailuresPropagated = propagatedAcquireFailures,
                entryFailureCancellationPreserved = true,
                scope = "Public bool and detailed spawn APIs with controlled rejected acquisition/entry; actual successful spawn path unchanged." },
                Newtonsoft.Json.Formatting.Indented);
        }
        finally
        {
            pool.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(data);
            Object.DestroyImmediate(species);
        }
    }

    private sealed class SpawnDiagnosisOwnerProvider : IOwnerRunManagerProvider
    {
        private readonly OwnerRunManager manager;
        internal SpawnDiagnosisOwnerProvider(OwnerRunManager manager) { this.manager = manager; }
        public bool TryGetManager(out OwnerRunManager value) { value = manager; return true; }
    }

    private sealed class SpawnDiagnosisMissingGrid : IGridSystemProvider
    {
        public GridSystemManager Manager => null;
        public Grid Grid => null;
        public bool TryGetManager(out GridSystemManager manager) { manager = null; return false; }
        public bool TryGetGrid(out Grid grid) { grid = null; return false; }
    }

    private sealed class SpawnDiagnosisPopulation : ICharacterPopulationService
    {
        internal WorldCharacterProfile[] Rows = Array.Empty<WorldCharacterProfile>();
        internal WorldCharacterProfile Returned;
        internal int ProfileReads, AcquireCalls, CancelCalls;
        internal bool FailProfiles, FailAcquire;
        public IReadOnlyList<WorldCharacterProfile> Profiles
        {
            get
            {
                ProfileReads++;
                if (FailProfiles) throw new InvalidOperationException("qa:unexpected-spawn-profile-read");
                return Rows.Select(value => value?.Clone()).ToArray();
            }
        }
        public WorldCharacterProfile AcquireVisitor(CharacterSO data, IEnumerable<string> unavailableProfileIds = null)
        {
            AcquireCalls++;
            if (FailAcquire) throw new InvalidOperationException("qa:spawn-acquire-failed");
            return Returned;
        }
        public bool TryCancelVisitorAcquisition(string id, out string failure) { CancelCalls++; failure = string.Empty; return true; }
        public bool TryCreateRecruitCandidate(out WorldCharacterProfile profile, out CharacterSO data) => throw new NotSupportedException();
        public void BindActor(WorldCharacterProfile profile, CharacterActor actor) => throw new NotSupportedException();
        public void RefreshProfile(CharacterActor actor) => throw new NotSupportedException();
        public void ReleaseVisitor(CharacterActor actor) => throw new NotSupportedException();
        public void PromoteToStaff(CharacterActor actor) => throw new NotSupportedException();
        public void PromoteToMinion(CharacterActor actor) => throw new NotSupportedException();
        public CharacterSettlementStanding SetSettlementStanding(CharacterActor actor, CharacterSettlementStanding standing) => throw new NotSupportedException();
        public void RestoreSettlementStanding(CharacterActor actor, CharacterSettlementStanding standing) => throw new NotSupportedException();
        public CharacterSettlementStandingTransaction BeginSettlementStandingTransition(CharacterActor actor, CharacterSettlementStanding standing) => throw new NotSupportedException();
        public void RollbackSettlementStandingTransition(CharacterSettlementStandingTransaction transaction) => throw new NotSupportedException();
        public void CompleteSettlementStandingTransition(CharacterSettlementStandingTransaction transaction) => throw new NotSupportedException();
        public bool TryGetProfile(CharacterActor actor, out WorldCharacterProfile profile) => throw new NotSupportedException();
        public bool TryRebindRestoredProfile(CharacterActor actor) => throw new NotSupportedException();
        public List<WorldCharacterProfile> CaptureProfiles() => throw new NotSupportedException();
        public CharacterPopulationRestoreCandidate BuildRestoreCandidate(IEnumerable<WorldCharacterProfile> profiles) => throw new NotSupportedException();
        public CharacterPopulationRestoreTransaction ApplyRestoreCandidate(CharacterPopulationRestoreCandidate candidate) => throw new NotSupportedException();
        public void RollbackRestore(CharacterPopulationRestoreTransaction transaction) => throw new NotSupportedException();
        public void CompleteRestore(CharacterPopulationRestoreTransaction transaction) => throw new NotSupportedException();
        public void RestoreProfiles(IEnumerable<WorldCharacterProfile> profiles) => throw new NotSupportedException();
    }


    public static void VerifyPrimitiveTravelDeadlineForBatch()
    {
        UnityEngine.Localization.Settings.LocalizationSettings.InitializationOperation.WaitForCompletion();
        var previous = UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale;
        try
        {
            UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale =
                UnityEngine.Localization.Settings.LocalizationSettings.AvailableLocales.Locales
                    .Single(locale => locale.Identifier.Code == "ko");
            var cases = new Newtonsoft.Json.Linq.JArray();
            foreach (int farX in new[] { 16, 30 }) cases.Add(VerifyPrimitiveTravelDeadline(farX));
            var mealCases = new Newtonsoft.Json.Linq.JArray();
            foreach (int farX in new[] { 16, 30 }) mealCases.Add(VerifyStartedMealDeadline(farX));
            var queuedMeals = new Newtonsoft.Json.Linq.JArray();
            foreach (int queued in new[] { 1, 3 })
            {
                queuedMeals.Add(VerifyQueuedMealSupplyDeadline(queued));
                queuedMeals.Add(VerifyQueuedMealSupplyDeadline(queued, approaching: true));
            }
            object preparedServings = CharacterConsumablesEffectPublicationDebugScenarios.VerifyPreparedMealServingCounts();
            var neededMeal = VerifyNeededMealContinuation();
            var runningMeals = new Newtonsoft.Json.Linq.JArray {
                VerifyRunningFieldMealContinuity(false, false),
                VerifyRunningFieldMealContinuity(true, false),
                VerifyRunningFieldMealContinuity(false, true),
                VerifyRunningFieldMealContinuity(false, false, readyAfterSource: true),
                VerifyRunningFieldMealContinuity(false, false, readyAfterSource: true, sourceRemoved: true) };
            var runningWashes = new Newtonsoft.Json.Linq.JArray {
                VerifyRunningBucketWashContinuity(false, false, false),
                VerifyRunningBucketWashContinuity(true, false, false),
                VerifyRunningBucketWashContinuity(false, true, false),
                VerifyRunningBucketWashContinuity(false, false, true) };
            var queueReview = VerifyRunningMealQueueReview();
            var movementReview = VerifyRunningMealQueueReview(movement: true);
            var routineWetCare = EmergencyWetVisitVerifier.VerifyRoutinePrimitiveReadiness();
            bool occupiedPolicy = VerifyRoutinePrimitiveReliefWaitsForOccupiedFacility();
            var result = new Newtonsoft.Json.Linq.JObject
            {
                ["passed"] = occupiedPolicy && cases.All(row => (bool)row["passed"])
                    && mealCases.All(row => (bool)row["passed"])
                    && queuedMeals.All(row => (bool)row["passed"]) && (bool)neededMeal["passed"]
                    && runningMeals.All(row => (bool)row["passed"])
                    && runningWashes.All(row => (bool)row["passed"]) && (bool)queueReview["passed"] && (bool)movementReview["passed"] && (bool)routineWetCare["passed"],
                ["cases"] = cases, ["mealCases"] = mealCases, ["queuedMeals"] = queuedMeals,
                ["neededMeal"] = neededMeal, ["runningMeals"] = runningMeals, ["runningWashes"] = runningWashes, ["queueReview"] = queueReview, ["movementReview"] = movementReview,
                ["routineWetCare"] = routineWetCare,
                ["existingOccupiedPolicy"] = occupiedPolicy, ["preparedServings"] = Newtonsoft.Json.Linq.JObject.FromObject(preparedServings),
                ["scope"] = "Authored toilet/meal and Orc at two distances; public forecast/Brain/visits; controlled meal availability, no food transaction or population/speed override."
            };
            Debug.Log("PRIMITIVE_FACILITY_DEADLINE_RESULT=" + result.ToString(Newtonsoft.Json.Formatting.None));
            if (!(bool)result["passed"])
                throw new InvalidOperationException("Emergency facility travel or continuation deadline regression failed.");
        }
        finally { UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale = previous; }
    }

    private static Newtonsoft.Json.Linq.JObject VerifyStartedMealDeadline(int farX)
    {
        using CustomerAiScenarioWorld world = new();
        BuildableObject near = world.Place("D04_배식카운터", new Vector2Int(4, 0));
        BuildableObject far = world.Place("D04_배식카운터", new Vector2Int(farX, 0));
        IMealConsumptionRuntime meals = DispatchProxy.Create<IMealConsumptionRuntime, MealAvailabilityProbe>();
        ((MealAvailabilityProbe)(object)meals).Available = true;
        var mealField = typeof(Facility).GetField("mealConsumptionRuntime", BindingFlags.Instance | BindingFlags.NonPublic);
        mealField.SetValue(near, meals);
        mealField.SetValue(far, meals);
        CharacterActor actor = world.CreateCustomer("Orc", new Vector2Int(2, 0), 90f, 90f, 90f, 90f);
        var bridge = actor.GetComponent<CharacterActorRuntimeBridge>();
        var original = bridge.DeprivationRuntime;
        ICharacterDeprivationRuntime deprivation =
            DispatchProxy.Create<ICharacterDeprivationRuntime, MealAvailabilityProbe>();
        var availability = (MealAvailabilityProbe)(object)deprivation;
        availability.Inner = NoCharacterDeprivationBoundary.Instance;
        availability.Available = true;
        var deprivationProperty = typeof(CharacterActorRuntimeBridge).GetProperty(nameof(CharacterActorRuntimeBridge.DeprivationRuntime));
        deprivationProperty.SetValue(bridge, deprivation);
        var actionSet = ScriptableObject.CreateInstance<AIEat>();
        var primitive = ScriptableObject.CreateInstance<AIPrimitiveFieldMeal>();
        AIAction running = new(actionSet, AIActionPlan.None);
        var previousActions = actor.Brain.availableActions;
        try
        {
            RefreshSearch();
            if (!FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(actor, actor.Brain.GetPathSearch(actor),
                    FacilityRole.Meal, out float nearEta))
                throw new InvalidOperationException("Meal deadline fixture has no finite nearby service ETA.");
            near.SetDamaged(true);
            RefreshSearch();
            if (!FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(actor, actor.Brain.GetPathSearch(actor),
                    FacilityRole.Meal, out float farEta))
                throw new InvalidOperationException("Meal deadline fixture has no finite distant service ETA.");
            var response = actor.Stats.GetNeedResponse(CharacterCondition.HUNGER);
            float nearLoss = actor.Stats.GetExpectedTimedNeedLoss(CharacterCondition.HUNGER, nearEta);
            float farLoss = actor.Stats.GetExpectedTimedNeedLoss(CharacterCondition.HUNGER, farEta);
            float need = Mathf.Min(response.emergencyStart, 0.5f + (nearLoss + farLoss) * 0.5f);
            actor.stats[CharacterCondition.HUNGER] = need;
            float nearProjected = need - nearLoss, farProjected = need - farLoss;
            if (!(nearProjected > 0.5f && farProjected <= 0.5f) || !primitive.CanStart(actor))
                throw new InvalidOperationException("Meal fixture did not establish an eligible emergency alternative.");
            if (!running.SetResolvedDestinationWithFailure(actor, far, out var failure) || !running.HasReservation)
                throw new InvalidOperationException("Meal fixture could not reserve the real visit path: " + failure);
            actor.Brain.SetSelectedActionForDebug(running);
            actor.Brain.SetDecisionPendingForDebug(false);
            actor.Brain.NotifyActionStarted();
            bool unsafeContinues = actor.Brain.CanContinueCurrentAction(out _);
            bool unsafeStarts = actionSet.CanStart(actor);
            bool requestsReplan = actor.Brain.ShouldStopCurrentActionForReplan(out string stopReason);
            actor.stats[CharacterCondition.HUNGER] = (response.routineStart + response.emergencyStart) * 0.5f;
            bool routineContinues = actor.Brain.CanContinueCurrentAction(out _);
            actor.stats[CharacterCondition.HUNGER] = response.emergencyStart;
            near.SetDamaged(false);
            RefreshSearch();
            bool safeEmergency = !primitive.CanStart(actor);
            bool safeEmergencyContinues = actor.Brain.CanContinueCurrentAction(out _);
            actor.stats[CharacterCondition.HUNGER] = need;
            bool otherFacilityMeetsDeadline = !primitive.CanStart(actor);
            bool unsafeDespiteOtherFacilityContinues = actor.Brain.CanContinueCurrentAction(out _);
            bool replanForOtherFacility = actor.Brain.ShouldStopCurrentActionForReplan(out _);
            availability.Available = false;
            bool unsafeWithoutFieldMealContinues = actor.Brain.CanContinueCurrentAction(out _);
            availability.Available = true;
            near.SetDamaged(true);
            actor.stats[CharacterCondition.HUNGER] = need;
            RefreshSearch();
            availability.Available = false;
            bool missingAlternativeContinues = !primitive.CanStart(actor)
                && actor.Brain.CanContinueCurrentAction(out _);
            availability.Available = true;
            if (!far.TryBeginUse(actor.BuildingVisitor, out string admissionFailure))
                throw new InvalidOperationException("Meal fixture could not admit its user: " + admissionFailure);
            bool admitted = far.IsActiveUser(actor.BuildingCharacterId);
            bool admittedContinues = actor.Brain.CanContinueCurrentAction(out _);
            far.EndUse(actor.BuildingVisitor);
            bool stopped = actor.Brain.StopCurrentActionForReplan(
                string.IsNullOrEmpty(stopReason) ? "meal-deadline-fixture-cleanup" : stopReason);
            bool released = !running.HasReservation && far.ActiveVisitReservationCount == 0
                && !far.IsActiveUser(actor.BuildingCharacterId) && actor.Brain.bestAction == null;
            actor.Brain.availableActions = new[] {
                new AIAction { actionset = actionSet }, new AIAction { actionset = primitive }
            };
            RefreshSearch();
            bool selectedFieldMeal = actor.Brain.DecideAction()
                && actor.Brain.bestAction?.actionset == primitive;
            return new Newtonsoft.Json.Linq.JObject {
                ["passed"] = !unsafeContinues && selectedFieldMeal && requestsReplan && routineContinues && safeEmergency
                    && safeEmergencyContinues && missingAlternativeContinues && admitted && admittedContinues
                    && stopped && released && otherFacilityMeetsDeadline && !unsafeDespiteOtherFacilityContinues
                    && replanForOtherFacility && !unsafeWithoutFieldMealContinues,
                ["farX"] = farX, ["nearEta"] = nearEta, ["farEta"] = farEta,
                ["need"] = need, ["nearProjected"] = nearProjected, ["farProjected"] = farProjected,
                ["unsafeContinues"] = unsafeContinues, ["unsafeStarts"] = unsafeStarts,
                ["selectedFieldMeal"] = selectedFieldMeal, ["requestsReplan"] = requestsReplan,
                ["routineContinues"] = routineContinues, ["safeEmergency"] = safeEmergency,
                ["safeEmergencyContinues"] = safeEmergencyContinues,
                ["otherFacilityMeetsDeadline"] = otherFacilityMeetsDeadline,
                ["unsafeDespiteOtherFacilityContinues"] = unsafeDespiteOtherFacilityContinues,
                ["replanForOtherFacility"] = replanForOtherFacility,
                ["unsafeWithoutFieldMealContinues"] = unsafeWithoutFieldMealContinues,
                ["missingAlternativeContinues"] = missingAlternativeContinues,
                ["admitted"] = admitted, ["admittedContinues"] = admittedContinues,
                ["stopped"] = stopped, ["released"] = released,
                ["scope"] = "Authored meal fixture and Orc, real ETA/need forecast/Brain/reservations; controlled meal availability queries, no food transaction claim."
            };
        }
        finally
        {
            far.EndUse(actor.BuildingVisitor);
            actor.Brain.StopCurrentActionForReplan("meal-deadline-fixture-cleanup");
            actor.Brain.availableActions = previousActions;
            running.ReleaseReservation(actor);
            deprivationProperty.SetValue(bridge, original);
            Object.DestroyImmediate(actionSet);
            Object.DestroyImmediate(primitive);
        }

        void RefreshSearch()
        {
            FacilityCandidateCache.Clear();
            actor.Brain.ClearPathSearchCache();
            if (actor.Brain.GetPathSearch(actor) == null)
                throw new InvalidOperationException("Meal deadline fixture has no published path search.");
        }
    }

    private static Newtonsoft.Json.Linq.JObject VerifyRunningMealQueueReview(bool movement = false)
    {
        using CustomerAiScenarioWorld world = new();
        BuildableObject facility = world.Place("D04_배식카운터", new Vector2Int(4, 0));
        CharacterActor actor = world.CreateCustomer("Orc", new Vector2Int(movement ? 2 : 4, 0), 90f, 90f, 90f, 90f);
        CharacterActor occupant = world.CreateCustomer("Orc", new Vector2Int(4, 0), 90f, 90f, 90f, 90f);
        actor.gameObject.AddComponent<AbilityWork>();
        actor.characterType = CharacterType.NPC;
        actor.Identity.SetCharacterType(CharacterType.NPC);
        using var clock = new RunningPrimitiveProbe(world.Grid, actor.GetNowXY());
        var scheduling = new QueueReviewSchedulingProbe();
        CharacterAiEditorTestDependencies.Inject(actor.gameObject, scheduling: scheduling, gameClock: clock, pathSearchBroker: null, frameWorkBudget: null);
        actor.RefreshAbilityCache();
        actor.stats[CharacterCondition.HUNGER] = actor.Stats.GetNeedResponse(CharacterCondition.HUNGER).routineStart - 1f;
        IMealConsumptionRuntime meals = DispatchProxy.Create<IMealConsumptionRuntime, MealAvailabilityProbe>();
        var supply = (MealAvailabilityProbe)(object)meals;
        supply.Available = true;
        typeof(Facility).GetField("mealConsumptionRuntime", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(facility, meals);
        var actionSet = ScriptableObject.CreateInstance<AIEat>();
        AIAction running = new(actionSet, AIActionPlan.None);
        IEnumerator wait = null;
        try
        {
            if (!facility.TryBeginUse(occupant.BuildingVisitor, out string admission))
                throw new InvalidOperationException("Queue review fixture occupant failed: " + admission);
            if (!running.SetResolvedDestinationWithFailure(actor, facility, out var failure))
                throw new InvalidOperationException("Queue review fixture reservation failed: " + failure);
            actor.Brain.SetSelectedActionForDebug(running);
            actor.Brain.SetDecisionPendingForDebug(false);
            actor.Brain.NotifyActionStarted();
            actor.Brain.GetPathSearch(actor);
            FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(actor,
                actor.Brain.GetPathSearch(actor), FacilityRole.Meal, out _);
            int before = scheduling.Requests;
            if (movement) actor.Brain.NotifyMovementStarted(10);
            else wait = facility.WaitForVisitAdmission(actor.BuildingVisitor, running, "QA meal", 60f);
            int movementStep = 0;
            bool Step()
            {
                if (!movement) return wait.MoveNext();
                actor.Brain.NotifyMovementProgress(++movementStep, 10);
                return ReferenceEquals(actor.Brain.bestAction, running) && !actor.Brain.isBestActionEnd;
            }
            bool executionPresent = Step();
            bool preparedWaitPreserved = actor.Brain.CanContinueCurrentAction(out _)
                && scheduling.Requests == before;
            supply.PreparedServings = 0;
            supply.PendingDeliveryAvailable = true;
            supply.BeginUseAllowed = false;
            clock.Time = 2f;
            bool stillWaitingBeforeReview = Step();
            bool cannotContinue = !actor.Brain.CanContinueCurrentAction(out _);
            bool reviewRequested = scheduling.Requests > before;
            int afterFirstReview = scheduling.Requests;
            Step();
            bool sameTimeRequestBounded = scheduling.Requests == afterFirstReview;
            // Check the owner decision sink independently of the wake producer,
            // after the notification returns. This also verifies the pre-correction sink.
            actor.Brain.RunDecisionTreeDirect();
            bool? queueEnded = movement ? null : !wait.MoveNext();
            bool released = !facility.HasVisitReservation(actor.BuildingVisitor);
            bool oldActionReplaced = !ReferenceEquals(actor.Brain.bestAction, running) || actor.Brain.isBestActionEnd;
            return new Newtonsoft.Json.Linq.JObject {
                ["passed"] = executionPresent && preparedWaitPreserved && stillWaitingBeforeReview
                    && cannotContinue && reviewRequested && sameTimeRequestBounded
                    && (movement || queueEnded == true) && released && oldActionReplaced,
                ["mode"] = movement ? "movement-notification" : "queue-coroutine",
                ["enteredQueue"] = movement ? null : (bool?)executionPresent, ["preparedWaitPreserved"] = preparedWaitPreserved,
                ["cannotContinue"] = cannotContinue, ["reviewRequested"] = reviewRequested,
                ["sameTimeRequestBounded"] = sameTimeRequestBounded, ["queueEnded"] = queueEnded,
                ["released"] = released, ["oldActionReplaced"] = oldActionReplaced,
                ["scope"] = movement
                    ? "Real movement progress notification/Brain/owner decision and reservation retirement; controlled scheduler request and meal ports. No movement motor, scheduler cadence or food transaction claim."
                    : "Real admission queue/heartbeat, Brain and requested decision pipeline; controlled scheduler request and meal availability ports. No actual scheduler cadence or food transaction claim." };
        }
        finally
        {
            (wait as IDisposable)?.Dispose();
            actor.Brain.StopCurrentActionForReplan("queue-review-cleanup");
            facility.ReleaseVisitReservation(actor.BuildingVisitor);
            facility.EndUse(occupant.BuildingVisitor);
            Object.DestroyImmediate(actionSet);
        }
    }

    private sealed class QueueReviewSchedulingProbe : ICharacterAiSchedulingService
    {
        internal int Requests;
        public bool IsSchedulerAvailable => true;
        public bool IsDrivingAi => false;
        public void Register(CharacterActor actor) { }
        public void Unregister(CharacterActor actor) { }
        public void RequestImmediateDecision(CharacterActor actor) => Requests++;
        public bool TryConsumePathSearchBudget() => true;
        public bool ShouldShowCharacterFeedback(CharacterActor actor) => false;
        public bool ShouldCollectDetailedDiagnostics(CharacterActor actor) => true;
        public int GetMovementFrameStride(CharacterActor actor) => 1;
        public double GetDecisionWorkSliceMilliseconds(CharacterActor actor) => double.PositiveInfinity;
        public void ResetPathSearchBudgetForDebug() { }
    }

    private static Newtonsoft.Json.Linq.JObject VerifyRunningFieldMealContinuity(
        bool readyBeforeStart, bool interrupt, bool readyAfterSource = false, bool sourceRemoved = false)
    {
        using CustomerAiScenarioWorld world = new();
        BuildableObject meal = world.Place("D04_배식카운터", new Vector2Int(4, 0));
        CharacterActor actor = world.CreateCustomer("Orc", new Vector2Int(2, 0), 90f, 90f, 90f, 90f);
        actor.gameObject.AddComponent<AbilityWork>();
        actor.characterType = CharacterType.NPC;
        actor.Identity.SetCharacterType(CharacterType.NPC);
        CharacterAiEditorTestDependencies.Inject(actor.gameObject);
        actor.RefreshAbilityCache();
        actor.stats[CharacterCondition.HUNGER] = 10f;
        IMealConsumptionRuntime authored = DispatchProxy.Create<IMealConsumptionRuntime, MealAvailabilityProbe>();
        var availability = (MealAvailabilityProbe)(object)authored;
        availability.Available = readyBeforeStart;
        typeof(Facility).GetField("mealConsumptionRuntime", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(meal, authored);
        using var probe = new RunningPrimitiveProbe(world.Grid, actor.GetNowXY());
        var stacks = PhysicalItemDebugScenarios.CreateRuntimeForCrossDomainFixture(
            probe, out _, out _, out ItemQuantityReservationService reservations,
            out IReservedItemTransferService transfers, probe);
        if (!stacks.SpawnItemAt("food:preserved-ration", 1, probe.Position,
                WorldItemStackState.Loose, "", out int spawned) || spawned != 1)
            throw new InvalidOperationException("Running meal fixture could not create its physical source.");
        probe.StackId = new ItemStackId(stacks.GetStacksAt(probe.Position, true).Single().StackId);
        if (readyAfterSource) probe.SourceSelected = () => {
            probe.SourceSelected = null;
            availability.Available = true;
            if (sourceRemoved && !stacks.DeleteStack(probe.StackId.Value))
                throw new InvalidOperationException("Meal fixture could not remove the actual selected source.");
        };
        var state = new CharacterDeprivationStateStore(new DungeonRuntimeAggregateRootStore());
        var events = new GameEventBus();
        int completed = 0, afterApproachYields = 0;
        using var subscription = events.Subscribe<CharacterPrimitiveSurvivalCompletedEvent>(_ => completed++);
        using var yields = events.Subscribe<PrimitiveSurvivalChangedEvent>(observed => {
            if (observed.Transition == PrimitiveSurvivalTransition.YieldedToFacility
                && observed.Phase == "after-approach") afterApproachYields++;
        });
        var primitiveWorld = new CharacterBreakdownWorld(new UnityUiClock(), probe, stacks,
            DispatchProxy.Create<IWorldFilthQuery, MealAvailabilityProbe>(),
            DispatchProxy.Create<IWorldWaterQuery, MealAvailabilityProbe>(),
            new RoomLayoutCache(), CharacterAiEditorTestDependencies.WorldRegistry);
        var runner = new CharacterPrimitiveSurvivalRunner(primitiveWorld,
            new CharacterEmergencyMovement(probe, state), state, probe, events,
            new CharacterPrimitiveSurvivalDependencies(probe, reservations, transfers,
                EditorFixedGameCalendar.Instance, new DungeonStory.Foundation.Facts.DomainFactDispatcher(), probe));
        actor.Brain.GetPathSearch(actor);
        FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(actor,
            actor.Brain.GetPathSearch(actor), FacilityRole.Meal, out _);
        bool eligibleAtStart = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
            actor, FacilityRole.Meal, CharacterCondition.HUNGER);
        bool started = runner.TryStart(actor, CharacterPrimitiveSurvivalActionKind.FieldMeal, out _);
        probe.Pump();
        int commandsBeforeChange = probe.ConsumeCommands;
        availability.Available = true;
        CharacterActionIntentLease replacement = default;
        if (interrupt && !actor.Brain.TryBeginExternallyDrivenAction("qa:interrupt-running-meal",
                CharacterActionIntentKind.ProtectedAction, "QA interrupt", "QA", "QA", out replacement))
            throw new InvalidOperationException("Running meal fixture could not interrupt the old lease.");
        bool premature = false;
        for (int second = 1; second <= 5; second++)
        {
            probe.Time = second;
            probe.Pump();
            if (second < PrimitiveSurvivalBalanceAuthority.FieldMealSeconds && probe.ConsumeCommands > 0)
                premature = true;
        }
        bool replacementPreserved = !interrupt || actor.Brain.IsExternalIntentCurrent(replacement);
        if (interrupt) actor.Brain.EndExternallyDrivenAction(replacement, clearFailures: true);
        int expected = readyBeforeStart || interrupt || sourceRemoved ? 0 : 1;
        return new Newtonsoft.Json.Linq.JObject {
            ["passed"] = started && eligibleAtStart == !readyBeforeStart && commandsBeforeChange == 0
                && !premature && probe.ConsumeCommands == expected && completed == expected
                && !runner.IsRunning(actor.BuildingCharacterId) && replacementPreserved,
            ["readyBeforeStart"] = readyBeforeStart, ["readyAfterSource"] = readyAfterSource,
            ["interrupted"] = interrupt, ["sourceRemoved"] = sourceRemoved,
            ["afterApproachYields"] = afterApproachYields,
            ["eligibleAtStart"] = eligibleAtStart, ["commandsBeforeChange"] = commandsBeforeChange,
            ["controlledConsumeCommands"] = probe.ConsumeCommands, ["completedEvents"] = completed,
            ["premature"] = premature, ["replacementPreserved"] = replacementPreserved,
            ["scope"] = "Real TryStart/coroutine/lease/time/source snapshot; readiness can change at source selection before arrival check. Controlled meal authority/consumption, source already at actor cell. No movement motor, nutrition or food transaction claim." };
    }

    private static Newtonsoft.Json.Linq.JObject VerifyRunningBucketWashContinuity(
        bool readyBeforeStart, bool interrupt, bool waterRemoved)
    {
        using CustomerAiScenarioWorld world = new();
        var wash = (Facility)world.Place("H03_세면대", new Vector2Int(4, 0));
        CharacterActor actor = world.CreateCustomer("Orc", new Vector2Int(2, 0), 90f, 90f, 90f, 90f);
        actor.gameObject.AddComponent<AbilityWork>();
        actor.characterType = CharacterType.NPC;
        actor.Identity.SetCharacterType(CharacterType.NPC);
        CharacterAiEditorTestDependencies.Inject(actor.gameObject);
        actor.RefreshAbilityCache();
        actor.stats[CharacterCondition.HYGIENE] = 10f;
        float initialHygiene = actor.stats[CharacterCondition.HYGIENE];
        var readiness = new EmergencyWetVisitVerifier.ControlledReadiness();
        if (readyBeforeStart) readiness.Ready.Add(wash);
        typeof(Facility).GetField("waterFixtureUseRuntime", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(wash, readiness);
        using var probe = new RunningPrimitiveProbe(world.Grid, actor.GetNowXY());
        var stacks = PhysicalItemDebugScenarios.CreateRuntimeForCrossDomainFixture(
            probe, out _, out _, out ItemQuantityReservationService reservations,
            out IReservedItemTransferService transfers, probe);
        if (!stacks.SpawnItemAt("resource:clean-water", 1, probe.Position,
                WorldItemStackState.Loose, "", out int spawned) || spawned != 1)
            throw new InvalidOperationException("Running wash fixture could not create its actual water source.");
        string stackId = stacks.GetStacksAt(probe.Position, true).Single().StackId;
        var aggregateRoots = new DungeonRuntimeAggregateRootStore();
        var outcomes = new MigratedProducerOutcomeEditorFixture("qa:running-wash-continuity", aggregateRoots);
        using var primitiveFacts = outcomes.CreatePrimitiveSurvivalFacts();
        var state = new CharacterDeprivationStateStore(aggregateRoots);
        var events = new GameEventBus();
        int completed = 0;
        using var subscription = events.Subscribe<CharacterPrimitiveSurvivalCompletedEvent>(_ => completed++);
        var primitiveWorld = new CharacterBreakdownWorld(new UnityUiClock(), probe, stacks,
            DispatchProxy.Create<IWorldFilthQuery, MealAvailabilityProbe>(),
            DispatchProxy.Create<IWorldWaterQuery, MealAvailabilityProbe>(),
            new RoomLayoutCache(), CharacterAiEditorTestDependencies.WorldRegistry);
        var runner = new CharacterPrimitiveSurvivalRunner(primitiveWorld,
            new CharacterEmergencyMovement(probe, state), state, probe, events,
            new CharacterPrimitiveSurvivalDependencies(probe, reservations, transfers,
                EditorFixedGameCalendar.Instance, primitiveFacts, probe));
        actor.Brain.GetPathSearch(actor);
        FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(actor,
            actor.Brain.GetPathSearch(actor), FacilityRole.Hygiene, out _);
        bool eligibleAtStart = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
            actor, FacilityRole.Hygiene, CharacterCondition.HYGIENE);
        bool started = runner.TryStart(actor, CharacterPrimitiveSurvivalActionKind.BucketWash, out _);
        probe.Pump();
        if (waterRemoved && !stacks.DeleteStack(stackId))
            throw new InvalidOperationException("Running wash fixture could not remove actual wash water.");
        readiness.Ready.Add(wash);
        CharacterActionIntentLease replacement = default;
        if (interrupt && !actor.Brain.TryBeginExternallyDrivenAction("qa:interrupt-running-wash",
                CharacterActionIntentKind.ProtectedAction, "QA interrupt", "QA", "QA", out replacement))
            throw new InvalidOperationException("Running wash fixture could not interrupt the old lease.");
        bool premature = false;
        for (int second = 1; second <= PrimitiveSurvivalBalanceAuthority.BucketWashSeconds + 1; second++)
        {
            probe.Time = second;
            probe.Pump();
            if (second < PrimitiveSurvivalBalanceAuthority.BucketWashSeconds
                && (completed > 0 || actor.stats[CharacterCondition.HYGIENE] > initialHygiene)) premature = true;
        }
        bool replacementPreserved = !interrupt || actor.Brain.IsExternalIntentCurrent(replacement);
        if (interrupt) actor.Brain.EndExternallyDrivenAction(replacement, clearFailures: true);
        bool expectedCompletion = !readyBeforeStart && !interrupt && !waterRemoved;
        int waterRemaining = stacks.GetAllStacks().Where(s => s.ItemId == "resource:clean-water").Sum(s => s.Quantity);
        bool recoveryApplied = actor.stats[CharacterCondition.HYGIENE] > initialHygiene;
        return new Newtonsoft.Json.Linq.JObject {
            ["passed"] = started && eligibleAtStart == !readyBeforeStart && !premature && replacementPreserved
                && completed == (expectedCompletion ? 1 : 0) && recoveryApplied == expectedCompletion
                && waterRemaining == (expectedCompletion || waterRemoved ? 0 : 1)
                && !runner.IsRunning(actor.BuildingCharacterId),
            ["readyBeforeStart"] = readyBeforeStart, ["interrupted"] = interrupt, ["waterRemoved"] = waterRemoved,
            ["eligibleAtStart"] = eligibleAtStart, ["completedEvents"] = completed,
            ["recoveryApplied"] = recoveryApplied, ["waterRemaining"] = waterRemaining,
            ["premature"] = premature, ["replacementPreserved"] = replacementPreserved,
            ["scope"] = "Real TryStart/coroutine/lease, physical water runtime/reservation/transfer, need recovery and existing durable completion observer. Controlled authored-facility readiness and clock; water already at actor cell. No movement motor, natural AI, population or FPS claim." };
    }

    private sealed class RunningPrimitiveProbe : IGameClock, IGridSystemProvider,
        ICharacterPrimitiveSurvivalCoroutineScheduler, IFieldMealConsumptionCommand,
        IPrimitiveFieldMealConsumptionCommand, IDisposable
    {
        private readonly Stack<IEnumerator> routines = new();
        internal RunningPrimitiveProbe(Grid grid, Vector2Int position) { Grid = grid; Position = position; }
        public float Time { get; set; }
        public float DeltaTime => 0f;
        public int FrameCount => (int)Time;
        public bool IsPaused => false;
        public Grid Grid { get; }
        public GridSystemManager Manager => null;
        public bool TryGetManager(out GridSystemManager manager) { manager = null; return false; }
        public bool TryGetGrid(out Grid grid) { grid = Grid; return true; }
        internal Vector2Int Position { get; }
        internal ItemStackId StackId;
        internal int ConsumeCommands;
        internal Action SourceSelected;
        public void Start(CharacterActor owner, IEnumerator routine) => routines.Push(routine);
        internal void Pump()
        {
            for (int steps = 0; routines.Count > 0; steps++)
            {
                if (steps >= 100) throw new InvalidOperationException("Running meal coroutine did not yield.");
                IEnumerator current = routines.Peek();
                if (!current.MoveNext()) { routines.Pop(); (current as IDisposable)?.Dispose(); continue; }
                if (current.Current is IEnumerator nested) { routines.Push(nested); continue; }
                return;
            }
        }
        public bool TryFindFieldMeal(CharacterActor actor, out ItemStackId stackId,
            out Vector2Int position, out CharacterConsumablesFailure failure)
        {
            stackId = StackId; position = Position; failure = CharacterConsumablesFailure.None;
            SourceSelected?.Invoke();
            return true;
        }
        public bool TryConsumeFieldMeal(CharacterActor actor, ItemStackId stackId, out MealConsumptionResult result) =>
            TryConsumePrimitiveFieldMeal(actor, stackId, out result);
        public bool TryConsumePrimitiveFieldMeal(CharacterActor actor, ItemStackId stackId, out MealConsumptionResult result)
        {
            ItemDefinitionSO definition = AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(
                "Assets/Resources/SO/Economy/Items/food_preserved_ration.asset")
                ?? throw new InvalidOperationException("Running meal fixture has no authored ration definition.");
            ConsumeCommands++;
            result = MealConsumptionResult.Consumed(definition, stackId, false, false);
            return true;
        }
        public void Dispose()
        { while (routines.Count > 0) (routines.Pop() as IDisposable)?.Dispose(); }
    }

    private static Newtonsoft.Json.Linq.JObject VerifyNeededMealContinuation()
    {
        using CustomerAiScenarioWorld world = new();
        BuildableObject facility = world.Place("D04_배식카운터", new Vector2Int(4, 0));
        CharacterActor actor = world.CreateCustomer("Orc", new Vector2Int(2, 0), 90f, 90f, 90f, 90f);
        actor.gameObject.AddComponent<AbilityWork>();
        actor.characterType = CharacterType.NPC;
        actor.Identity.SetCharacterType(CharacterType.NPC);
        CharacterAiEditorTestDependencies.Inject(actor.gameObject);
        actor.RefreshAbilityCache();
        actor.stats[CharacterCondition.HUNGER] = actor.Stats.GetNeedResponse(CharacterCondition.HUNGER).routineStart - 1f;
        AbilityWork work = actor.GetAbility<AbilityWork>();
        IMealConsumptionRuntime meals = DispatchProxy.Create<IMealConsumptionRuntime, MealAvailabilityProbe>();
        var supply = (MealAvailabilityProbe)(object)meals;
        supply.Available = true;
        typeof(Facility).GetField("mealConsumptionRuntime", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(facility, meals);
        var actionSet = ScriptableObject.CreateInstance<AIEat>();
        AIAction running = new(actionSet, AIActionPlan.None);
        try
        {
            if (!running.SetResolvedDestinationWithFailure(actor, facility, out var failure))
                throw new InvalidOperationException("Needed meal fixture reservation failed: " + failure);
            actor.Brain.SetSelectedActionForDebug(running);
            actor.Brain.SetDecisionPendingForDebug(false);
            actor.Brain.NotifyActionStarted();
            bool unlatched = !work.RequiresRoutineNeedRecovery(CharacterCondition.HUNGER);
            supply.Available = false;
            supply.BeginUseAllowed = false;
            bool hungryContinuesWithoutFood = actor.Brain.CanContinueCurrentAction(out _);
            supply.BeginUseAllowed = true; // Existing owner allowance for benign retirement.
            actor.stats[CharacterCondition.HUNGER] = 100f;
            bool benignContinues = actor.Brain.CanContinueCurrentAction(out _);
            supply.Available = true;
            actor.stats[CharacterCondition.HUNGER] = actor.Stats.GetNeedResponse(CharacterCondition.HUNGER).routineStart - 1f;
            if (!facility.TryBeginUse(actor.BuildingVisitor, out string admission))
                throw new InvalidOperationException("Needed meal fixture admission failed: " + admission);
            supply.Available = false;
            supply.BeginUseAllowed = false;
            bool activeUseContinues = actor.Brain.CanContinueCurrentAction(out _);
            facility.EndUse(actor.BuildingVisitor);
            actor.Brain.StopCurrentActionForReplan("needed-meal-fixture-cleanup");
            bool released = !running.HasReservation && facility.ActiveVisitReservationCount == 0;
            return new Newtonsoft.Json.Linq.JObject {
                ["passed"] = unlatched && !hungryContinuesWithoutFood && benignContinues && activeUseContinues && released,
                ["unlatched"] = unlatched, ["hungryContinuesWithoutFood"] = hungryContinuesWithoutFood,
                ["benignContinues"] = benignContinues, ["activeUseContinues"] = activeUseContinues,
                ["released"] = released,
                ["scope"] = "Real NPC/Brain/visit reservation and active user; controlled existing CanBeginMealUse allowance. No food transaction claim."
            };
        }
        finally
        {
            facility.EndUse(actor.BuildingVisitor);
            actor.Brain.StopCurrentActionForReplan("needed-meal-fixture-cleanup");
            running.ReleaseReservation(actor);
            Object.DestroyImmediate(actionSet);
        }
    }

    private static Newtonsoft.Json.Linq.JObject VerifyQueuedMealSupplyDeadline(int queuedPeople, bool approaching = false)
    {
        using CustomerAiScenarioWorld world = new();
        BuildableObject meal = world.Place("D04_배식카운터", new Vector2Int(4, 0));
        IMealConsumptionRuntime meals = DispatchProxy.Create<IMealConsumptionRuntime, MealAvailabilityProbe>();
        var supply = (MealAvailabilityProbe)(object)meals;
        supply.Available = true;
        supply.PreparedServings = queuedPeople;
        typeof(Facility).GetField("mealConsumptionRuntime", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(meal, meals);
        var visitors = new List<CharacterActor>();
        for (int i = 0; i <= queuedPeople; i++)
        {
            CharacterActor visitor = world.CreateCustomer("Orc", new Vector2Int(2, 0), 90f, 90f, 90f, 90f);
            visitor.gameObject.AddComponent<AbilityWork>();
            visitor.characterType = CharacterType.NPC;
            visitor.Identity.SetCharacterType(CharacterType.NPC);
            visitor.RefreshAbilityCache();
            visitor.stats[CharacterCondition.HUNGER] = visitor.Stats.GetNeedResponse(CharacterCondition.HUNGER).emergencyStart;
            visitors.Add(visitor);
            if ((i < queuedPeople || !approaching)
                && !meal.TryReserveVisit(visitor.BuildingVisitor, out string failure, approaching: approaching))
                throw new InvalidOperationException("Queued meal fixture could not reserve its real visitor: " + failure);
        }
        CharacterActor actor = visitors[queuedPeople];
        try
        {
            FacilityCandidateCache.Clear();
            GridPathSearchResult search = actor.Brain.GetPathSearch(actor)
                ?? throw new InvalidOperationException("Queued meal fixture has no published search.");
            bool insufficientEta = FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(
                actor, search, FacilityRole.Meal, out _);
            bool insufficientAllowsSelfCare = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Meal, CharacterCondition.HUNGER);
            CharacterActor head = visitors[0];
            bool headHasMealEta = FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(
                head, head.Brain.GetPathSearch(head), FacilityRole.Meal, out _);
            supply.PreparedServings++;
            bool sufficientEta = FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(
                actor, search, FacilityRole.Meal, out float eta);
            bool sufficientAllowsSelfCare = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Meal, CharacterCondition.HUNGER);
            actor.stats[CharacterCondition.HUNGER] = actor.Stats.GetNeedResponse(CharacterCondition.HUNGER).resumeTarget - 1f;
            if (CharacterNeedAiThresholds.IsEmergencyOrImminentPhysicalHarm(actor, CharacterCondition.HUNGER))
                throw new InvalidOperationException("Partial recovery fixture must be outside emergency urgency.");
            bool partialRecoverySufficientAllowsSelfCare = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Meal, CharacterCondition.HUNGER);
            supply.PreparedServings--;
            bool partialRecoveryInsufficientAllowsSelfCare = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Meal, CharacterCondition.HUNGER);
            supply.PreparedServings = 0;
            supply.PendingDeliveryAvailable = true;
            bool pendingDiscoveryPreserved = ((Facility)meal).HasMealAvailableFor(actor, out var pending)
                && pending.Code == CharacterConsumablesFailureCode.DeliveryPending;
            bool partialRecoveryPendingAllowsSelfCare = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Meal, CharacterCondition.HUNGER);
            return new Newtonsoft.Json.Linq.JObject {
                ["passed"] = meal.ArrivedVisitReservationCount == (approaching ? 0 : queuedPeople + 1)
                    && meal.ActiveVisitReservationCount == (approaching ? queuedPeople : queuedPeople + 1)
                    && meal.GetVisitQueuePosition(actor.BuildingVisitor) == (approaching ? 0 : queuedPeople + 1)
                    && !insufficientEta && insufficientAllowsSelfCare && headHasMealEta
                    && sufficientEta && !sufficientAllowsSelfCare
                    && !partialRecoverySufficientAllowsSelfCare && partialRecoveryInsufficientAllowsSelfCare
                    && pendingDiscoveryPreserved && partialRecoveryPendingAllowsSelfCare,
                ["queuedPeople"] = queuedPeople, ["approaching"] = approaching, ["insufficientEta"] = insufficientEta,
                ["insufficientAllowsSelfCare"] = insufficientAllowsSelfCare,
                ["headHasMealEta"] = headHasMealEta, ["sufficientEta"] = sufficientEta,
                ["sufficientAllowsSelfCare"] = sufficientAllowsSelfCare, ["sufficientEtaSeconds"] = eta,
                ["partialRecoverySufficientAllowsSelfCare"] = partialRecoverySufficientAllowsSelfCare,
                ["partialRecoveryInsufficientAllowsSelfCare"] = partialRecoveryInsufficientAllowsSelfCare,
                ["pendingDiscoveryPreserved"] = pendingDiscoveryPreserved,
                ["partialRecoveryPendingAllowsSelfCare"] = partialRecoveryPendingAllowsSelfCare,
                ["scope"] = "Real authored counter, visitors, queue positions and public ETA/fallback policy; controlled prepared servings, no food transaction or delivery completion claim."
            };
        }
        finally
        {
            foreach (CharacterActor visitor in visitors) meal.ReleaseVisitReservation(visitor.BuildingVisitor);
        }
    }

    public class MealAvailabilityProbe : DispatchProxy
    {
        public object Inner;
        public bool Available;
        public int PreparedServings = int.MaxValue;
        public bool PendingDeliveryAvailable;
        public bool? BeginUseAllowed;
        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == nameof(ICharacterDeprivationQuery.NeedsPrimitiveMeal))
            {
                args[1] = Available ? "controlled-field-meal-available" : "controlled-field-meal-unavailable";
                return Available;
            }
            if (method.Name == nameof(IMealConsumptionRuntime.CanBeginMealUse) && BeginUseAllowed.HasValue)
            {
                args[2] = BeginUseAllowed.Value ? CharacterConsumablesFailure.None
                    : new CharacterConsumablesFailure(CharacterConsumablesFailureCode.DeliveryPending);
                return BeginUseAllowed.Value;
            }
            if (method.Name == nameof(IMealConsumptionQuery.HasMealAvailable)
                || method.Name == nameof(IMealConsumptionRuntime.CanBeginMealUse))
            {
                int required = method.Name == nameof(IMealConsumptionQuery.HasMealAvailable)
                    && args.Length > 4 ? (int)args[4] : 1;
                bool available = Available && PreparedServings >= required;
                bool pending = Available && !available && required == 1 && PendingDeliveryAvailable
                    && method.Name == nameof(IMealConsumptionQuery.HasMealAvailable) && (bool)args[3];
                args[2] = available ? CharacterConsumablesFailure.None
                    : new CharacterConsumablesFailure(pending ? CharacterConsumablesFailureCode.DeliveryPending
                        : CharacterConsumablesFailureCode.InvalidCommand);
                return available || pending;
            }
            if (Inner == null) throw new InvalidOperationException("Unexpected meal fixture command: " + method.Name);
            return method.Invoke(Inner, args);
        }
    }

    private static Newtonsoft.Json.Linq.JObject VerifyPrimitiveTravelDeadline(int farX)
    {
        using CustomerAiScenarioWorld world = new();
        BuildableObject near = world.Place("H01_변기", new Vector2Int(4, 0));
        BuildableObject far = world.Place("H01_변기", new Vector2Int(farX, 0));
        CharacterActor actor = world.CreateCustomer("Orc", new Vector2Int(2, 0), 90f, 90f, 90f, 90f);
        GridPathSearchResult RefreshSearch()
        {
            FacilityCandidateCache.Clear();
            actor.Brain.ClearPathSearchCache();
            return actor.Brain.GetPathSearch(actor)
                ?? throw new InvalidOperationException("Deadline fixture has no published path search.");
        }
        var search = RefreshSearch();
        if (!FacilityCandidateScorer.HasImmediateCandidate(actor, search, FacilityRole.Toilet)
            || !FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(actor, search, FacilityRole.Toilet, out float nearEta))
            throw new InvalidOperationException("Deadline fixture has no valid near toilet.");
        near.SetDamaged(true);
        search = RefreshSearch();
        bool farImmediate = FacilityCandidateScorer.HasImmediateCandidate(actor, search, FacilityRole.Toilet);
        if (!farImmediate
            || !FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(actor, search, FacilityRole.Toilet, out float farEta))
            throw new InvalidOperationException("Deadline fixture has no valid far toilet.");
        float nearLoss = actor.Stats.GetExpectedTimedNeedLoss(CharacterCondition.EXCRETION, nearEta);
        float farLoss = actor.Stats.GetExpectedTimedNeedLoss(CharacterCondition.EXCRETION, farEta);
        float need = Mathf.Min(actor.Stats.GetNeedResponse(CharacterCondition.EXCRETION).emergencyStart,
            0.5f + (nearLoss + farLoss) * 0.5f);
        actor.stats[CharacterCondition.EXCRETION] = need;
        float nearProjected = need - actor.Stats.GetExpectedTimedNeedLoss(CharacterCondition.EXCRETION, nearEta);
        float farProjected = need - actor.Stats.GetExpectedTimedNeedLoss(CharacterCondition.EXCRETION, farEta);
        if (!(nearProjected > 0.5f && farProjected <= 0.5f)
            || !CharacterNeedAiThresholds.IsEmergency(actor, CharacterCondition.EXCRETION))
            throw new InvalidOperationException("Authored near/far fixture does not bracket the existing critical floor.");
        bool farFallback = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, FacilityRole.Toilet,
            CharacterCondition.EXCRETION, out bool farPending);
        var response = actor.Stats.GetNeedResponse(CharacterCondition.EXCRETION);
        var continuation = VerifyStartedFacilityDeadline(actor, far, need);
        actor.stats[CharacterCondition.EXCRETION] = (response.routineStart + response.emergencyStart) * 0.5f;
        bool routineFallback = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, FacilityRole.Toilet,
            CharacterCondition.EXCRETION, out bool routinePending);
        actor.stats[CharacterCondition.EXCRETION] = need;
        near.SetDamaged(false);
        RefreshSearch();
        bool nearFallback = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, FacilityRole.Toilet,
            CharacterCondition.EXCRETION, out bool nearPending);
        near.SetDamaged(true);
        far.SetDamaged(true);
        RefreshSearch();
        bool unavailableFallback = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, FacilityRole.Toilet,
            CharacterCondition.EXCRETION, out bool unavailablePending);
        return new Newtonsoft.Json.Linq.JObject
        {
            ["passed"] = (bool)continuation["passed"] && farFallback && !routineFallback && !nearFallback && unavailableFallback
                && !farPending && !routinePending && !nearPending && !unavailablePending,
            ["farX"] = farX, ["nearEta"] = nearEta, ["farEta"] = farEta,
            ["need"] = need, ["nearProjected"] = nearProjected, ["farProjected"] = farProjected,
            ["farImmediate"] = farImmediate, ["farFallback"] = farFallback,
            ["routineFallback"] = routineFallback, ["nearFallback"] = nearFallback,
            ["unavailableFallback"] = unavailableFallback, ["continuation"] = continuation
        };
    }

    private static Newtonsoft.Json.Linq.JObject VerifyStartedFacilityDeadline(
        CharacterActor actor, BuildableObject facility, float urgentNeed)
    {
        var actionSet = ScriptableObject.CreateInstance<AIFacilityRoleAction>();
        actionSet.Role = FacilityRole.Toilet;
        AIAction running = new(actionSet, AIActionPlan.None);
        try
        {
            if (!running.SetResolvedDestinationWithFailure(actor, facility, out AIActionFailure failure)
                || !running.HasReservation)
                throw new InvalidOperationException("Started deadline fixture could not reserve its real path: " + failure);
            actor.Brain.SetSelectedActionForDebug(running);
            actor.Brain.SetDecisionPendingForDebug(false);
            actor.Brain.NotifyActionStarted();
            bool unsafeContinues = actor.Brain.CanContinueCurrentAction(out _);
            bool unsafeRequestsReplan = actor.Brain.ShouldStopCurrentActionForReplan(out string stopReason);
            var response = actor.Stats.GetNeedResponse(CharacterCondition.EXCRETION);
            actor.stats[CharacterCondition.EXCRETION] = (response.routineStart + response.emergencyStart) * 0.5f;
            bool routineContinues = actor.Brain.CanContinueCurrentAction(out _);
            actor.stats[CharacterCondition.EXCRETION] = response.emergencyStart;
            bool safeEmergency = !AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Toilet, CharacterCondition.EXCRETION);
            bool safeEmergencyContinues = actor.Brain.CanContinueCurrentAction(out _);
            actor.stats[CharacterCondition.EXCRETION] = urgentNeed;
            if (!facility.TryBeginUse(actor.BuildingVisitor, out string admissionFailure))
                throw new InvalidOperationException("Started deadline fixture could not admit actual user: " + admissionFailure);
            bool admitted = facility.IsActiveUser(actor.BuildingCharacterId);
            bool admittedContinues = actor.Brain.CanContinueCurrentAction(out _);
            facility.EndUse(actor.BuildingVisitor);
            bool stopped = actor.Brain.StopCurrentActionForReplan(stopReason);
            bool released = !running.HasReservation && facility.ActiveVisitReservationCount == 0
                && !facility.IsActiveUser(actor.BuildingCharacterId) && actor.Brain.bestAction == null;
            return new Newtonsoft.Json.Linq.JObject
            {
                ["passed"] = !unsafeContinues && unsafeRequestsReplan && routineContinues
                    && safeEmergency && safeEmergencyContinues && admitted && admittedContinues && stopped && released,
                ["unsafeContinues"] = unsafeContinues, ["unsafeRequestsReplan"] = unsafeRequestsReplan,
                ["routineContinues"] = routineContinues, ["safeEmergency"] = safeEmergency,
                ["safeEmergencyContinues"] = safeEmergencyContinues, ["admitted"] = admitted,
                ["admittedContinues"] = admittedContinues, ["stopped"] = stopped, ["released"] = released
            };
        }
        finally
        {
            facility.EndUse(actor.BuildingVisitor);
            actor.Brain.StopCurrentActionForReplan("deadline-fixture-cleanup");
            running.ReleaseReservation(actor);
            actor.stats[CharacterCondition.EXCRETION] = urgentNeed;
            Object.DestroyImmediate(actionSet);
        }
    }

    [MenuItem("DungeonStory/Debug/AI/Run P1 Customer AI Scenarios")]
    public static void RunFromMenu()
    {
        bool success = RunAll(true);
        if (!success)
        {
            Debug.LogError("P1 customer AI scenarios failed.");
        }
    }

    public static bool RunAll(bool logSuccess)
    {
        List<string> errors = new List<string>();
        RunScenario("Action score compensation", VerifyActionScoreCompensation, errors);
        RunScenario("Toilet and hygiene facility recovers needs", VerifyToiletAndHygieneFacilityRecovery, errors);
        RunScenario(
            "Routine primitive relief waits for occupied authored facility",
            VerifyRoutinePrimitiveReliefWaitsForOccupiedFacility,
            errors);
        RunScenario("목적지 없는 행동은 no action 처리", VerifyUnavailableDestinationActionsReportNoAction, errors);
        RunScenario("갈 수 없는 고점 행동 대신 대체 행동 선택", VerifyUnavailableHighScoreNeedSelectsReachableAction, errors);

        RunScenario("역할별 후보 필터링", VerifyRoleCandidateFiltering, errors);
        RunScenario(
            "Customer identity overrides shared AbilityWork",
            VerifyCustomerIdentityOwnsWorkRole,
            errors);
        RunScenario("욕구 점수가 행동 우선순위를 결정", VerifyNeedScoresDriveActionPriority, errors);
        RunScenario("종족 선호가 거리보다 우선 가능", VerifySpeciesPreferenceCanBeatDistance, errors);
        RunScenario("뱀파이어는 마나/연구 선호", VerifyVampireSelectsManaOrResearch, errors);
        RunScenario("이용 불가 시설 제외", VerifyUnavailableFacilitiesAreExcluded, errors);
        RunScenario("무인 상점 셀프 계산과 직원 위험 감소", VerifyUnstaffedShopAllowsSelfServiceCheckout, errors);
        RunScenario("Replaced shop transaction cannot commit money or on-buy effects", VerifyReplacedShopTransactionCannotCommit, errors);
        RunScenario("Concurrent shop buyers cannot oversell one stock unit", VerifyConcurrentShopBuyersCannotOversellSingleStock, errors);
        RunScenario("Authored unique retail equipment commits one exact external sink", VerifyAuthoredUniqueRetailEquipmentCommitsExactSink, errors);
        RunScenario("Retail source activation and restock ownership survive current save exactly once", VerifyRetailActivationAndRestockOwnershipRoundTrip, errors);
        RunScenario("Checkout patience stages scale by personality and queue", VerifyCheckoutPatienceStages, errors);
        RunScenario("Abandoned checkout preserves another shopping attempt", VerifyAbandonedCheckoutPreservesVisit, errors);
        RunScenario("Abandoned checkout creates personal facility memory", VerifyCheckoutComplaintCreatesFacilityMemory, errors);
        RunScenario("Staffed checkout coroutine reaches abandonment and releases queue", VerifyCheckoutWaitCoroutineAbandons, errors);
        RunScenario("Completed visit exits without optional look around", VerifyCompletedVisitExitsImmediately, errors);
        RunScenario("돈 부족 상점만 있으면 방문 종료", VerifyUnaffordableShopEndsVisitCycle, errors);
        RunScenario("방문자 필수 AI 행동 자동 보강", VerifyVisitorActionsAreCompletedFromPartialPrefab, errors);
        RunScenario("신규성/혼잡도 점수 반영", VerifyNoveltyAndCrowdScores, errors);

        if (errors.Count > 0)
        {
            foreach (string error in errors)
            {
                Debug.LogError(error);
            }

            return false;
        }

        if (logSuccess)
        {
            Debug.Log("P1 customer AI scenarios passed.");
        }

        return true;
    }

    [MenuItem("DungeonStory/Debug/AI/Dump P1 Customer AI Diagnostics")]
    public static void DumpDiagnosticsFromMenu()
    {
        Debug.Log(DumpDiagnostics());
    }

    public static string DumpDiagnostics()
    {
        const string reportPath = "Temp/customer-ai-diagnostic-report.tsv";
        System.Text.StringBuilder report = new System.Text.StringBuilder();
        report.AppendLine("section\tkey\tvalue");

        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject lowFood = world.Place("D04_배식카운터", new Vector2Int(4, 0));
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(10, 0));
        BuildableObject rest = world.Place("R01_간이침대", new Vector2Int(16, 0));
        BuildableObject toilet = world.Place("H01_변기", new Vector2Int(22, 0));
        BuildableObject washroom = world.Place("H03_세면대", new Vector2Int(28, 0));
        BuildableObject lab = world.Place("Q01_연구책상", new Vector2Int(34, 0));
        world.StaffShop(lowFood);
        world.StaffShop(general);

        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 10f, 20f, 10f, 20f);
        CharacterActor actor = CharacterActor.From(customer);
        GridPathSearchResult searchResult = world.Grid.SearchPath(Vector2Int.zero);
        RoomLayoutCache roomCache = new RoomLayoutCache();
        RoomLayout layout = roomCache.GetLayout(world.Grid);
        RoomFacilityPolicyService policy = new RoomFacilityPolicyService(roomCache);

        report.AppendLine($"grid\tversion\t{world.Grid.version}");
        report.AppendLine($"grid\treachableBuildings\t{searchResult.GetAllReachableBuilding().Count}");
        report.AppendLine($"rooms\tcount\t{layout.Rooms.Count}");
        int roomIndex = 0;
        foreach (RoomInstance room in layout.Rooms)
        {
            string cells = string.Join(",", room.Cells.Select((cell) => $"{cell.x}:{cell.y}"));
            string furniture = string.Join(",", room.Furniture.Select(Name));
            report.AppendLine(
                $"room\t{roomIndex++}\tusable={room.IsUsable}; self={room.IsSelfContained}; cells={room.Cells.Count}; open={room.OpenBoundaryCount}; solid={room.SolidBoundaryCount}; doors={room.Doors.Count}; walls={room.Walls.Count}; roles={room.FacilityRoles}; furniture={furniture}; cellList={cells}");
        }

        AppendFacility(report, actor, searchResult, policy, roomCache, lowFood, FacilityRole.Meal, "lowFood");
        AppendFacility(report, actor, searchResult, policy, roomCache, general, FacilityRole.Purchase, "general");
        AppendFacility(report, actor, searchResult, policy, roomCache, rest, FacilityRole.Rest, "rest");
        AppendFacility(report, actor, searchResult, policy, roomCache, toilet, FacilityRole.Toilet, "toilet");
        AppendFacility(report, actor, searchResult, policy, roomCache, washroom, FacilityRole.Hygiene, "washroom");
        AppendFacility(report, actor, searchResult, policy, roomCache, lab, FacilityRole.Research, "lab");

        AppendCandidates(report, actor, searchResult, FacilityRole.Meal, "Meal");
        AppendCandidates(report, actor, searchResult, CharacterVisitPolicy.CustomerInterestRoles, "Interest");
        AppendCandidates(report, actor, searchResult, FacilityRole.Rest, "Rest");
        AppendCandidates(report, actor, searchResult, FacilityRole.Toilet, "Toilet");
        AppendCandidates(report, actor, searchResult, FacilityRole.Hygiene, "Hygiene");

        if (general is Shop shop)
        {
            AbilityShopping shopping = customer.GetAbility<AbilityShopping>();
            List<Stock> stocks = shop.GetStock();
            bool canBuy = shopping.CanBuyFrom(shop, out string buyReason);
            bool canServe = shop.CanServeCustomer(
                actor.BuildingVisitor,
                out string serveReason);
            report.AppendLine(
                $"shop\tgeneral\tactive={shop.ActiveStockCategory}; current={shop.CurrentStock}; stocks={stocks.Count}; canBuy={canBuy}; buyReason={buyReason}; canServe={canServe}; serveReason={serveReason}; prices={string.Join(",", stocks.Select((stock) => $"{stock.id}:{stock.cost}"))}");
        }

        System.IO.File.WriteAllText(reportPath, report.ToString());
        return reportPath;
    }

    [MenuItem("DungeonStory/Debug/AI/Dump P1 Customer AI Decision Diagnostics")]
    public static void DumpDecisionDiagnosticsFromMenu()
    {
        Debug.Log(DumpDecisionDiagnostics());
    }

    public static string DumpDecisionDiagnostics()
    {
        const string reportPath = "Temp/customer-ai-decision-diagnostic-report.tsv";
        System.Text.StringBuilder report = new System.Text.StringBuilder();
        report.AppendLine("section\tkey\tvalue");

        AppendUnavailableDestinationDecision(report);
        AppendUnavailableHighScoreDecision(report);
        AppendNeedScoreDecision(report);

        System.IO.File.WriteAllText(reportPath, report.ToString());
        return reportPath;
    }

    private static void RunScenario(string name, Func<bool> scenario, List<string> errors)
    {
        try
        {
            if (scenario()) return;
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
        }

        errors.Add(name);
    }

    private static bool VerifyRoleCandidateFiltering()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject lowFood = world.Place("D04_배식카운터", new Vector2Int(3, 0));
        BuildableObject meat = world.Place("D02_고기그릴", new Vector2Int(8, 0));
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(13, 0));
        BuildableObject weapon = world.Place("S02_잡화진열선반", new Vector2Int(18, 0));
        BuildableObject storageOnly = world.Place("S07_무기보관함", new Vector2Int(20, 0));
        BuildableObject rest = world.Place("R01_간이침대", new Vector2Int(23, 0));
        BuildableObject toilet = world.Place("H01_변기", new Vector2Int(28, 0));
        BuildableObject washroom = world.Place("H03_세면대", new Vector2Int(32, 0));
        BuildableObject lab = world.Place("Q01_연구책상", new Vector2Int(36, 0));
        world.PlaceRoomDoorsFor(toilet);
        world.PlaceRoomDoorsFor(washroom);
        world.StaffShop(lowFood);
        world.StaffShop(meat);
        world.StaffShop(general);
        world.StaffShop(weapon);
        CharacterActor slime = world.CreateCustomer("Slime", Vector2Int.zero, 20f, 70f, 20f, 70f);
        GridPathSearchResult searchResult = world.Grid.SearchPath(Vector2Int.zero);

        List<BuildableObject> mealCandidates = FacilityCandidateScorer.GetCandidates(CharacterActor.From(slime), searchResult, FacilityRole.Meal);
        List<BuildableObject> interestCandidates = FacilityCandidateScorer.GetCandidates(CharacterActor.From(slime), searchResult, CharacterVisitPolicy.CustomerInterestRoles);
        List<BuildableObject> restCandidates = FacilityCandidateScorer.GetCandidates(CharacterActor.From(slime), searchResult, FacilityRole.Rest);
        List<BuildableObject> toiletCandidates = FacilityCandidateScorer.GetCandidates(CharacterActor.From(slime), searchResult, FacilityRole.Toilet);
        List<BuildableObject> hygieneCandidates = FacilityCandidateScorer.GetCandidates(CharacterActor.From(slime), searchResult, FacilityRole.Hygiene);

        return mealCandidates.Contains(lowFood)
            && mealCandidates.Contains(meat)
            && !mealCandidates.Contains(general)
            && !mealCandidates.Contains(rest)
            && interestCandidates.Contains(general)
            && interestCandidates.Contains(weapon)
            && !interestCandidates.Contains(storageOnly)
            && interestCandidates.Contains(toilet)
            && interestCandidates.Contains(washroom)
            && interestCandidates.Contains(lab)
            && !interestCandidates.Contains(lowFood)
            && restCandidates.SequenceEqual(new[] { rest })
            && toiletCandidates.SequenceEqual(new[] { toilet })
            && hygieneCandidates.SequenceEqual(new[] { washroom });
    }

    private static bool VerifyActionScoreCompensation()
    {
        AIWait actionSet = ScriptableObject.CreateInstance<AIWait>();
        FixedScoreConsideration highA = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        FixedScoreConsideration highB = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        FixedScoreConsideration overMax = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        FixedScoreConsideration half = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        FixedScoreConsideration midA = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        FixedScoreConsideration midB = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        FixedScoreConsideration midC = ScriptableObject.CreateInstance<FixedScoreConsideration>();

        try
        {
            highA.FixedScore = 0.9f;
            highB.FixedScore = 0.9f;
            SetConsiderations(actionSet, highA, highB);
            float highScore = new AIAction { actionset = actionSet }.CalculateScore((CharacterActor)null);
            bool highScoreUsesWeightedScore =
                NearlyEqual(highScore, ExpectedWeightedScore(0.9f, 0.9f))
                && highScore < 0.99f;

            overMax.FixedScore = 2f;
            half.FixedScore = 0.5f;
            SetConsiderations(actionSet, overMax, half);
            float clampedScore = new AIAction { actionset = actionSet }.CalculateScore((CharacterActor)null);
            bool clampsConsiderationScores =
                NearlyEqual(clampedScore, ExpectedWeightedScore(1f, 0.5f));

            midA.FixedScore = 0.5f;
            midB.FixedScore = 0.5f;
            midC.FixedScore = 0.5f;
            SetConsiderations(actionSet, midA, midB, midC);
            float threeScore = new AIAction { actionset = actionSet }.CalculateScore((CharacterActor)null);
            bool countDoesNotInflateScore =
                NearlyEqual(threeScore, ExpectedWeightedScore(0.5f, 0.5f, 0.5f));

            return highScoreUsesWeightedScore
                && clampsConsiderationScores
                && countDoesNotInflateScore;
        }
        finally
        {
            Object.DestroyImmediate(actionSet);
            Object.DestroyImmediate(highA);
            Object.DestroyImmediate(highB);
            Object.DestroyImmediate(overMax);
            Object.DestroyImmediate(half);
            Object.DestroyImmediate(midA);
            Object.DestroyImmediate(midB);
            Object.DestroyImmediate(midC);
        }
    }

    private static bool VerifyNeedScoresDriveActionPriority()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject lowFood = world.Place("D04_배식카운터", new Vector2Int(4, 0));
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(10, 0));
        world.Place("R01_간이침대", new Vector2Int(16, 0));
        BuildableObject toilet = world.Place("H01_변기", new Vector2Int(22, 0));
        BuildableObject washroom = world.Place("H03_세면대", new Vector2Int(28, 0));
        world.PlaceRoomDoorsFor(toilet);
        world.PlaceRoomDoorsFor(washroom);
        world.StaffShop(lowFood);
        world.StaffShop(general);
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 10f, 90f, 90f, 90f);
        CharacterActor customerActor = CharacterActor.From(customer);

        ConsiderationFacilityNeed mealNeed = CreateNeed(FacilityRole.Meal);
        ConsiderationFacilityNeed interestNeed = CreateNeed(CharacterVisitPolicy.CustomerInterestRoles);
        ConsiderationFacilityNeed restNeed = CreateNeed(FacilityRole.Rest);
        ConsiderationFacilityNeed toiletNeed = CreateNeed(FacilityRole.Toilet);
        ConsiderationFacilityNeed hygieneNeed = CreateNeed(FacilityRole.Hygiene);

        bool hungryPrefersMeal = mealNeed.ScoreConsideration(customerActor) > interestNeed.ScoreConsideration(customerActor)
            && mealNeed.ScoreConsideration(customerActor) > restNeed.ScoreConsideration(customerActor);

        SetStats(customer, 90f, 90f, 10f, 20f);
        bool boredPrefersInterest = interestNeed.ScoreConsideration(customerActor) > mealNeed.ScoreConsideration(customerActor)
            && interestNeed.ScoreConsideration(customerActor) > restNeed.ScoreConsideration(customerActor);

        SetStats(customer, 90f, 10f, 90f, 20f);
        bool tiredPrefersRest = restNeed.ScoreConsideration(customerActor) > mealNeed.ScoreConsideration(customerActor)
            && restNeed.ScoreConsideration(customerActor) > interestNeed.ScoreConsideration(customerActor);

        SetStats(customer, 90f, 90f, 90f, 90f, 5f, 90f);
        bool toiletNeedWins = toiletNeed.ScoreConsideration(customerActor) > mealNeed.ScoreConsideration(customerActor)
            && toiletNeed.ScoreConsideration(customerActor) > hygieneNeed.ScoreConsideration(customerActor);

        SetStats(customer, 90f, 90f, 90f, 90f, 90f, 5f);
        bool hygieneNeedWins = hygieneNeed.ScoreConsideration(customerActor) > mealNeed.ScoreConsideration(customerActor)
            && hygieneNeed.ScoreConsideration(customerActor) > toiletNeed.ScoreConsideration(customerActor);

        Object.DestroyImmediate(mealNeed);
        Object.DestroyImmediate(interestNeed);
        Object.DestroyImmediate(restNeed);
        Object.DestroyImmediate(toiletNeed);
        Object.DestroyImmediate(hygieneNeed);
        return hungryPrefersMeal
            && boredPrefersInterest
            && tiredPrefersRest
            && toiletNeedWins
            && hygieneNeedWins;
    }

    private static bool VerifySpeciesPreferenceCanBeatDistance()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        // Controlled affinity profiles test the scorer, not a promise that every
        // authored retail fixture has the removed P1 weapon-shop preferences.
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(3, 0),
            configureFixture: data => SetFixtureAffinity(data, "Slime", "Orc"));
        BuildableObject weapon = world.Place("S02_잡화진열선반", new Vector2Int(18, 0),
            configureFixture: data => SetFixtureAffinity(data, "Orc", "Slime"));
        world.StaffShop(general);
        world.StaffShop(weapon);
        GridPathSearchResult searchResult = world.Grid.SearchPath(Vector2Int.zero);

        CharacterActor orc = world.CreateCustomer("Orc", Vector2Int.zero, 90f, 90f, 10f, 30f);
        BuildableObject orcBest = SelectBest(orc, searchResult, CharacterVisitPolicy.CustomerInterestRoles);

        CharacterActor slime = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 30f);
        BuildableObject slimeBest = SelectBest(slime, searchResult, CharacterVisitPolicy.CustomerInterestRoles);

        bool valid = orcBest == weapon && slimeBest == general;
        if (!valid)
        {
            Debug.LogError(
                "Species-vs-distance selection detail: "
                + $"orcIdentity={orc.Identity?.SpeciesTag}; orcBest={Name(orcBest)}; "
                + $"orcGeneral={Score(orc, general, searchResult):0.###}; "
                + $"orcWeapon={Score(orc, weapon, searchResult):0.###}; "
                + $"slimeIdentity={slime.Identity?.SpeciesTag}; slimeBest={Name(slimeBest)}; "
                + $"slimeGeneral={Score(slime, general, searchResult):0.###}; "
                + $"slimeWeapon={Score(slime, weapon, searchResult):0.###}");
        }

        return valid;
    }

    private static bool VerifyToiletAndHygieneFacilityRecovery()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject restRoom = world.Place("R01_간이침대", new Vector2Int(4, 0));
        BuildableObject toilet = world.Place("H01_변기", new Vector2Int(8, 0));
        BuildableObject washroom = world.Place("H03_세면대", new Vector2Int(12, 0));
        Facility restFacility = restRoom as Facility;
        Facility toiletFacility = toilet as Facility;
        Facility washroomFacility = washroom as Facility;
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 90f, 90f);
        SetStats(customer, 90f, 90f, 90f, 90f, 5f, 10f);

        toiletFacility?.ApplyConfiguredUseRecovery(customer.BuildingVisitor);
        washroomFacility?.ApplyConfiguredUseRecovery(customer.BuildingVisitor);

        return restFacility != null
            && toiletFacility != null
            && washroomFacility != null
            && restFacility.SupportsFacilityRole(FacilityRole.Rest)
            && !restFacility.SupportsFacilityRole(FacilityRole.Toilet)
            && !restFacility.SupportsFacilityRole(FacilityRole.Hygiene)
            && toiletFacility.SupportsFacilityRole(FacilityRole.Toilet)
            && !toiletFacility.SupportsFacilityRole(FacilityRole.Hygiene)
            && washroomFacility.SupportsFacilityRole(FacilityRole.Hygiene)
            && !washroomFacility.SupportsFacilityRole(FacilityRole.Toilet)
            && customer.stats[CharacterCondition.EXCRETION] > 5f
            && customer.stats[CharacterCondition.HYGIENE] > 10f;
    }

    private static bool VerifyCustomerIdentityOwnsWorkRole()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        CharacterActor customer = world.CreateCustomer(
            "Slime",
            Vector2Int.zero,
            90f,
            90f,
            90f,
            90f);
        customer.gameObject.AddComponent<AbilityWork>();
        customer.RefreshAbilityCache();

        bool customerIsWorker = CharacterWorkRoleUtility.TryGetWork(
            customer,
            out _);

        customer.characterType = CharacterType.NPC;
        customer.Identity.SetCharacterType(CharacterType.NPC);
        customer.RefreshAbilityCache();
        bool promotedNpcIsWorker = CharacterWorkRoleUtility.TryGetWork(
            customer,
            out AbilityWork promotedWork);

        return !customerIsWorker
            && promotedNpcIsWorker
            && promotedWork != null;
    }

    private static bool VerifyRoutinePrimitiveReliefWaitsForOccupiedFacility()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject toilet = world.Place(
            "H01_변기",
            new Vector2Int(8, 0));
        List<CharacterActor> occupants = new List<CharacterActor>();
        int capacity = Mathf.Max(1, toilet.EffectiveCapacity);
        for (int index = 0; index < capacity; index++)
        {
            CharacterActor occupant = world.CreateCustomer(
                "Slime",
                new Vector2Int(index, 0),
                90f,
                90f,
                90f,
                90f);
            occupant.Identity.SetPersistentId(
                $"character:qa:occupied-toilet:{index}");
            occupants.Add(occupant);
        }
        CharacterActor waiting = world.CreateCustomer(
            "Orc",
            new Vector2Int(capacity + 1, 0),
            90f,
            90f,
            90f,
            90f);
        waiting.Identity.SetPersistentId(
            "character:qa:occupied-toilet:waiting");
        PrimitiveFallbackProbe primitive =
            ScriptableObject.CreateInstance<PrimitiveFallbackProbe>();
        try
        {
            foreach (CharacterActor occupant in occupants)
            {
                if (!toilet.TryBeginUse(
                        occupant.BuildingVisitor,
                        out string reserveFailure))
                {
                    Debug.LogError(
                        "Could not fill authored toilet for primitive fallback regression: "
                        + reserveFailure);
                    return false;
                }
            }

            bool occupiedIndexPending = waiting.Brain.RequireFacilityCandidateCache().HasPendingIndexBuild;
            if (!FacilityCandidateScorer.HasReachableQueueableCandidate(
                    waiting, waiting.Brain.GetPathSearch(waiting), FacilityRole.Toilet))
                throw new InvalidOperationException("Occupied-infrastructure fixture has no published reachable toilet.");
            Debug.Log("OCCUPIED_PRIMITIVE_FIXTURE_INDEX_PENDING_BEFORE=" + occupiedIndexPending);
            waiting.stats[CharacterCondition.EXCRETION] = 50f;
            bool routineUsesPrimitive = primitive.CanUse(
                waiting,
                FacilityRole.Toilet,
                CharacterCondition.EXCRETION);
            bool waitingReserved = toilet.TryReserveVisit(
                waiting.BuildingVisitor,
                out string waitingReserveReason);
            int waitingQueuePosition = toilet.GetVisitQueuePosition(
                waiting.BuildingVisitor);
            bool blockedUntilCapacity = !toilet.CanVisit(
                waiting.BuildingVisitor,
                out string waitingAdmissionReason);
            waiting.stats[CharacterCondition.EXCRETION] = 15f;
            bool shortEmergencyWaits = !primitive.CanUse(
                waiting,
                FacilityRole.Toilet,
                CharacterCondition.EXCRETION);
            waiting.stats[CharacterCondition.EXCRETION] = 0.1f;
            bool criticalEmergencyUsesPrimitive = primitive.CanUse(
                waiting,
                FacilityRole.Toilet,
                CharacterCondition.EXCRETION);
            waiting.stats[CharacterCondition.EXCRETION] = 24f;
            bool softEmergencyWaits = !primitive.CanUse(
                waiting,
                FacilityRole.Toilet,
                CharacterCondition.EXCRETION);
            toilet.EndUse(occupants[0].BuildingVisitor);
            bool admittedAfterRelease = toilet.CanVisit(
                waiting.BuildingVisitor,
                out string admittedReason);
            bool stalePrimitiveRejected = !primitive.RevalidateBeforeCommit(
                waiting,
                null,
                out AIActionFailure staleFailure)
                && staleFailure.Kind == AIActionFailureKind.CannotStart;
            waiting.transform.position = world.Grid.GetWorldPos(toilet.centerPos);
            waiting.Brain.ClearPathSearchCache();
            GridPathSearchResult search = waiting.Brain.GetPathSearch(waiting);
            bool actorOnFacilityFootprintIsReachable =
                FacilityCandidateScorer.HasReachableQueueableCandidate(
                    waiting,
                    search,
                    FacilityRole.Toilet);
            bool passed = !routineUsesPrimitive
                && waitingReserved
                && waitingQueuePosition == 1
                && blockedUntilCapacity
                && shortEmergencyWaits
                && criticalEmergencyUsesPrimitive
                && softEmergencyWaits
                && admittedAfterRelease
                && stalePrimitiveRejected
                && actorOnFacilityFootprintIsReachable;
            if (!passed)
            {
                Debug.LogError(
                    "Primitive relief did not distinguish occupied infrastructure "
                    + "from missing infrastructure: "
                    + $"routine={routineUsesPrimitive}; "
                    + $"waitingReserved={waitingReserved}:{waitingReserveReason}; "
                    + $"queuePosition={waitingQueuePosition}; "
                    + $"blockedUntilCapacity={blockedUntilCapacity}:{waitingAdmissionReason}; "
                    + $"shortEmergencyWaits={shortEmergencyWaits}; "
                    + $"criticalEmergency={criticalEmergencyUsesPrimitive}; "
                    + $"softEmergencyWaits={softEmergencyWaits}; "
                    + $"admittedAfterRelease={admittedAfterRelease}:{admittedReason}; "
                    + $"stalePrimitiveRejected={stalePrimitiveRejected}; "
                    + $"onFootprintReachable={actorOnFacilityFootprintIsReachable}; "
                    + $"staleFailure={staleFailure}; "
                    + $"need={waiting.stats[CharacterCondition.EXCRETION]}; "
                    + $"response={waiting.Stats.GetNeedResponse(CharacterCondition.EXCRETION).routineStart}/"
                    + $"{waiting.Stats.GetNeedResponse(CharacterCondition.EXCRETION).emergencyStart}; "
                    + $"isEmergency={CharacterNeedAiThresholds.IsEmergency(waiting, CharacterCondition.EXCRETION)}; "
                    + $"searchNull={search == null}; "
                    + $"searchDeferred={waiting.Brain.IsPathSearchDeferred}; "
                    + $"searchContains={search?.ContainsVisitableOccupant(toilet)}; "
                    + $"queueableReachable={FacilityCandidateScorer.HasReachableQueueableCandidate(waiting, search, FacilityRole.Toilet)}; "
                    + $"immediateReachable={FacilityCandidateScorer.HasCandidate(waiting, search, FacilityRole.Toilet)}; "
                    + $"capacity={toilet.EffectiveCapacity}; "
                    + $"users={toilet.CurrentUserCount}; "
                    + $"reservations={toilet.ActiveVisitReservationCount}; "
                    + $"canVisit={toilet.CanVisit(waiting.BuildingVisitor, out string visitReason)}; "
                    + $"visitReason={visitReason}; "
                    + $"canQueue={toilet.CanQueueVisit(waiting.BuildingVisitor, out string queueReason)}; "
                    + $"queueReason={queueReason}");
            }

            return passed;
        }
        finally
        {
            toilet.ReleaseVisitReservation(waiting.BuildingVisitor);
            foreach (CharacterActor occupant in occupants)
            {
                toilet.EndUse(occupant.BuildingVisitor);
            }
            Object.DestroyImmediate(primitive);
        }
    }

    private sealed class PrimitiveFallbackProbe : AIPrimitiveSurvivalAction
    {
        public override bool CanStart(CharacterActor actor) =>
            AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor,
                FacilityRole.Toilet,
                CharacterCondition.EXCRETION);

        public bool CanUse(
            CharacterActor actor,
            FacilityRole role,
            CharacterCondition condition) =>
            AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor,
                role,
                condition);
    }

    private static bool VerifyVampireSelectsManaOrResearch()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(3, 0),
            configureFixture: data => SetFixtureAffinity(data, null, "Vampire"));
        BuildableObject lab = world.Place("Q01_연구책상", new Vector2Int(16, 0),
            configureFixture: data => SetFixtureAffinity(data, "Vampire", null));
        BuildableObject mana = world.Place("M02_마력저장조", new Vector2Int(24, 0),
            configureFixture: data => SetFixtureAffinity(data, "Vampire", null));
        world.StaffShop(general);
        GridPathSearchResult searchResult = world.Grid.SearchPath(Vector2Int.zero);

        CharacterActor vampire = world.CreateCustomer("Vampire", Vector2Int.zero, 90f, 90f, 10f, 10f);
        BuildableObject best = SelectBest(vampire, searchResult, CharacterVisitPolicy.CustomerInterestRoles);

        bool valid = best != general && (best == lab || best == mana);
        if (!valid)
        {
            Debug.LogError(
                "Vampire interest selection detail: "
                + $"identity={vampire.Identity?.SpeciesTag}; best={Name(best)}; "
                + $"general={Score(vampire, general, searchResult):0.###}; "
                + $"research={Score(vampire, lab, searchResult):0.###}; "
                + $"mana={Score(vampire, mana, searchResult):0.###}");
        }

        return valid;
    }

    private static bool VerifyUnavailableFacilitiesAreExcluded()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject lowFood = world.Place("S01_판매카운터", new Vector2Int(4, 0));
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(10, 0));
        BuildableObject rest = world.Place("R01_간이침대", new Vector2Int(16, 0));
        world.StaffShop(general);
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 10f, 20f, 10f, 20f);
        GridPathSearchResult searchResult = world.Grid.SearchPath(Vector2Int.zero);

        ClearShopStock(lowFood);
        rest.SetDamaged(true);
        SetHoldingMoney(customer, 0);

        List<BuildableObject> mealCandidates = FacilityCandidateScorer.GetCandidates(CharacterActor.From(customer), searchResult, FacilityRole.Meal);
        List<BuildableObject> restCandidates = FacilityCandidateScorer.GetCandidates(CharacterActor.From(customer), searchResult, FacilityRole.Rest);
        List<BuildableObject> interestCandidates = FacilityCandidateScorer.GetCandidates(CharacterActor.From(customer), searchResult, CharacterVisitPolicy.CustomerInterestRoles);

        string stockReason = string.Empty;
        string damageReason = string.Empty;
        string moneyReason = string.Empty;
        bool stockRejected = !mealCandidates.Contains(lowFood)
            && !lowFood.CanVisit(CharacterActor.From(customer), out stockReason)
            && stockReason == "재고 없음";
        bool damageRejected = !restCandidates.Contains(rest)
            && !rest.CanVisit(CharacterActor.From(customer), out damageReason)
            && damageReason == "시설 파손";
        bool moneyRejected = !interestCandidates.Contains(general)
            && customer.GetAbility<AbilityShopping>().CanBuyFrom((Shop)general, out moneyReason) == false
            && moneyReason == "소지금 부족";

        bool valid = stockRejected && damageRejected && moneyRejected;
        if (!valid)
        {
            Debug.LogError(
                "Unavailable facility exclusion detail: "
                + $"stockRejected={stockRejected}, stockReason={stockReason}, "
                + $"stock={((Shop)lowFood).CurrentStock}, "
                + $"damageRejected={damageRejected}, damageReason={damageReason}, "
                + $"moneyRejected={moneyRejected}, moneyReason={moneyReason}, "
                + $"mealCandidates={string.Join(",", mealCandidates.Select(Name))}, "
                + $"restCandidates={string.Join(",", restCandidates.Select(Name))}, "
                + $"interestCandidates={string.Join(",", interestCandidates.Select(Name))}");
        }

        return valid;
    }

    private static bool VerifySelfServiceCheckoutWithoutWorker()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(4, 0));
        Shop shop = general as Shop;
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 20f);
        CharacterActor calmCustomer = world.CreateCustomer("Slime", new Vector2Int(1, 0), 90f, 90f, 90f, 90f);
        AbilityShopping shopping = customer.GetAbility<AbilityShopping>();
        GridPathSearchResult searchResult = world.Grid.SearchPath(Vector2Int.zero);

        int stockBefore = shop != null ? shop.CurrentStock : -1;
        string workerReason = string.Empty;
        bool waitsWithoutWorker = shop != null
            && !shop.HasServingWorker
            && !shop.CanServeCustomer(customer.BuildingVisitor, out workerReason)
            && workerReason == "직원 없음";
        string shoppingReason = string.Empty;
        bool excludedWithoutWorker = !shopping.CanBuyFrom(shop, out shoppingReason)
            && shoppingReason == "직원 없음"
            && !FacilityCandidateScorer
                .GetCandidates(CharacterActor.From(customer), searchResult, CharacterVisitPolicy.CustomerInterestRoles)
                .Contains(general);
        bool noSelfCheckout = shop != null && shop.CurrentStock == stockBefore;

        world.StaffShop(general);
        bool availableWithWorker = shop != null
            && shop.HasServingWorker
            && shopping.CanBuyFrom(shop, out _)
            && FacilityCandidateScorer
                .GetCandidates(CharacterActor.From(customer), searchResult, CharacterVisitPolicy.CustomerInterestRoles)
                .Contains(general);

        bool valid = waitsWithoutWorker
            && excludedWithoutWorker
            && noSelfCheckout
            && availableWithWorker;
        if (!valid)
        {
            Debug.LogError(
                $"Required-worker shop diagnostic: waits={waitsWithoutWorker}, "
                + $"workerReason={workerReason}, excluded={excludedWithoutWorker}, "
                + $"shoppingReason={shoppingReason}, noCheckout={noSelfCheckout}, "
                + $"availableWithWorker={availableWithWorker}, "
                + $"hasWorker={shop?.HasServingWorker.ToString() ?? "null"}");
        }
        return valid;
    }

    private static bool VerifyUnstaffedShopAllowsSelfServiceCheckout()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        // S01 is authored as staffed. Exercise the supported self-service
        // capability using an isolated clone, never by editing the real asset.
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(4, 0),
            configureFixture: data => data.AbilityModules.Remove<BuildingStaffedServiceAbility>());
        Shop shop = general as Shop;
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 20f);
        CharacterActor calmCustomer = world.CreateCustomer("Slime", new Vector2Int(1, 0), 90f, 90f, 90f, 90f);
        AbilityShopping shopping = customer.GetAbility<AbilityShopping>();
        GridPathSearchResult searchResult = world.Grid.SearchPath(Vector2Int.zero);

        List<Stock> selfServiceStocks = shop != null ? shop.GetStock() : null;
        int selfServiceCost = selfServiceStocks != null && selfServiceStocks.Count > 0
            ? selfServiceStocks[0].cost
            : -1;
        float unstaffedCrimeChance = shop != null
            ? shop.GetCheckoutCrimeChance(customer.BuildingVisitor, 1, selfServiceCost)
            : 0f;
        float calmCrimeChance = shop != null
            ? shop.GetCheckoutCrimeChance(calmCustomer.BuildingVisitor, 1, selfServiceCost)
            : 0f;
        string workerReason = string.Empty;
        bool availableWithoutWorker = shop != null
            && !shop.HasServingWorker
            && shop.CanServeCustomer(customer.BuildingVisitor, out workerReason)
            && string.IsNullOrEmpty(workerReason);
        bool candidateWithoutWorker = shopping.CanBuyFrom(shop, out _)
            && FacilityCandidateScorer
                .GetCandidates(CharacterActor.From(customer), searchResult, CharacterVisitPolicy.CustomerInterestRoles)
                .Contains(general);

        world.StaffShop(general);
        List<Stock> staffedStocks = shop != null ? shop.GetStock() : null;
        int staffedCost = staffedStocks != null && staffedStocks.Count > 0
            ? staffedStocks[0].cost
            : -1;
        float staffedCrimeChance = shop != null
            ? shop.GetCheckoutCrimeChance(customer.BuildingVisitor, 1, staffedCost)
            : 0f;
        bool availableWithWorker = shop != null
            && shop.HasServingWorker
            && shopping.CanBuyFrom(shop, out _)
            && FacilityCandidateScorer
                .GetCandidates(CharacterActor.From(customer), searchResult, CharacterVisitPolicy.CustomerInterestRoles)
                .Contains(general);
        bool authoredPriceStaysStable = selfServiceCost > 0 && staffedCost == selfServiceCost;
        bool workerReducesCrime = unstaffedCrimeChance > staffedCrimeChance;
        bool customerContextRaisesCrime = unstaffedCrimeChance > calmCrimeChance;

        bool valid = availableWithoutWorker
            && candidateWithoutWorker
            && availableWithWorker
            && authoredPriceStaysStable
            && workerReducesCrime
            && customerContextRaisesCrime;
        if (!valid)
        {
            Debug.LogError(
                $"Self-service shop diagnostic: unstaffed={availableWithoutWorker}, "
                + $"candidate={candidateWithoutWorker}, staffed={availableWithWorker}, "
                + $"cost={selfServiceCost}->{staffedCost}, priceStable={authoredPriceStaysStable}, "
                + $"crime={unstaffedCrimeChance:0.###}->{staffedCrimeChance:0.###}, "
                + $"calmCrime={calmCrimeChance:0.###}, workerReduces={workerReducesCrime}, "
                + $"contextRaises={customerContextRaisesCrime}, reason={workerReason}");
        }
        return valid;
    }

    private static bool VerifyReplacedShopTransactionCannotCommit()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        Shop shop = world.Place("S01_판매카운터", new Vector2Int(4, 0)) as Shop;
        CharacterActor customer = world.CreateCustomer(
            "Slime",
            Vector2Int.zero,
            90f,
            90f,
            10f,
            20f);
        AbilityShopping shopping = customer.GetAbility<AbilityShopping>();
        if (shop == null || shopping == null)
        {
            return false;
        }

        RemainStock stock = new RemainStock(
            id: int.MinValue + 157,
            itemName: "QA delayed purchase",
            cost: 25,
            stock: 1,
            onbuy: Array.Empty<OnBuyItemSO>());

        SetHoldingMoney(customer, 500);
        AIActionSet firstSet = Resources.Load<AIActionSet>("SO/AI/Action/Shopping");
        AIActionSet replacementSet = Resources.Load<AIActionSet>("SO/AI/Action/LookAround");
        AIAction first = new AIAction(firstSet, AIActionPlan.AtDestination(shop));
        AIAction replacement = new AIAction(replacementSet, AIActionPlan.WithoutDestination);
        customer.ai.SetSelectedActionForDebug(first);
        customer.ai.SetDecisionPendingForDebug(false);
        int moneyBefore = GetHoldingMoney(customer);

        BuildingRetailPurchaseCommitResult commitResult = new BuildingRetailPurchaseCommitResult();
        IEnumerator purchase = shopping.BuyItem(stock, 25, first, shop, commitResult);
        bool reachedDelay = purchase.MoveNext();
        customer.ai.SetSelectedActionForDebug(replacement);
        bool continuedAfterReplacement = purchase.MoveNext();
        int moneyAfter = GetHoldingMoney(customer);

        bool passed = reachedDelay
            && !continuedAfterReplacement
            && moneyAfter == moneyBefore
            && commitResult.IsResolved
            && !commitResult.Committed
            && commitResult.FailureCode == "shopping-action-no-longer-authoritative"
            && ReferenceEquals(customer.ai.bestAction, replacement);
        if (!passed)
        {
            Debug.LogError(
                "Replaced shop transaction detail: "
                + $"delay={reachedDelay}; continued={continuedAfterReplacement}; "
                + $"money={moneyBefore}->{moneyAfter}; "
                + $"replacement={ReferenceEquals(customer.ai.bestAction, replacement)}.");
        }
        return passed;
    }

    private static bool VerifyConcurrentShopBuyersCannotOversellSingleStock()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        Shop shop = world.Place("S01_판매카운터", new Vector2Int(4, 0)) as Shop;
        CharacterActor firstCustomer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 20f);
        CharacterActor secondCustomer = world.CreateCustomer("Slime", new Vector2Int(0, 1), 90f, 90f, 10f, 20f);
        AbilityShopping firstShopping = firstCustomer?.GetAbility<AbilityShopping>();
        AbilityShopping secondShopping = secondCustomer?.GetAbility<AbilityShopping>();
        if (shop == null || firstShopping == null || secondShopping == null)
        {
            return false;
        }

        ShopStockStateSnapshot authoredSnapshot = shop.CreateStockSnapshot();
        RetailStockLotSnapshot exactSource = authoredSnapshot.lots
            .FirstOrDefault(lot => lot != null
                && lot.quantity > 0
                && string.IsNullOrEmpty(lot.itemInstanceId));
        if (exactSource == null)
        {
            return false;
        }
        exactSource = exactSource.Clone();
        exactSource.quantity = 1;
        shop.ApplyStockSnapshot(new ShopStockStateSnapshot
        {
            schemaVersion = ShopStockStateSnapshot.CurrentSchemaVersion,
            activatedAuthoredSaleItemIds = new List<int>(
                authoredSnapshot.activatedAuthoredSaleItemIds),
            lots = new List<RetailStockLotSnapshot> { exactSource }
        });
        RetailProductSnapshot product = shop.ProductSnapshots.Single(snapshot =>
            snapshot.Id == exactSource.saleItemId);
        RemainStock stock = new RemainStock(
            id: product.Id,
            itemName: product.Name,
            cost: 25,
            stock: 1,
            onbuy: Array.Empty<OnBuyItemSO>());
        SetHoldingMoney(firstCustomer, 500);
        SetHoldingMoney(secondCustomer, 500);

        AIActionSet shoppingSet = Resources.Load<AIActionSet>("SO/AI/Action/Shopping");
        AIAction firstAction = new AIAction(shoppingSet, AIActionPlan.AtDestination(shop));
        AIAction secondAction = new AIAction(shoppingSet, AIActionPlan.AtDestination(shop));
        firstCustomer.ai.SetSelectedActionForDebug(firstAction);
        firstCustomer.ai.SetDecisionPendingForDebug(false);
        secondCustomer.ai.SetSelectedActionForDebug(secondAction);
        secondCustomer.ai.SetDecisionPendingForDebug(false);

        int firstMoneyBefore = GetHoldingMoney(firstCustomer);
        int secondMoneyBefore = GetHoldingMoney(secondCustomer);
        BuildingRetailPurchaseCommitResult firstResult = new BuildingRetailPurchaseCommitResult();
        BuildingRetailPurchaseCommitResult secondResult = new BuildingRetailPurchaseCommitResult();
        IEnumerator firstPurchase = firstShopping.BuyItem(stock, 25, firstAction, shop, firstResult);
        IEnumerator secondPurchase = secondShopping.BuyItem(stock, 25, secondAction, shop, secondResult);

        bool firstReachedCommitDelay = firstPurchase.MoveNext();
        bool secondReachedCommitDelay = secondPurchase.MoveNext();
        bool firstContinued = firstPurchase.MoveNext();
        bool secondContinued = secondPurchase.MoveNext();

        int firstMoneyAfter = GetHoldingMoney(firstCustomer);
        int secondMoneyAfter = GetHoldingMoney(secondCustomer);
        int committedCount = (firstResult.Committed ? 1 : 0) + (secondResult.Committed ? 1 : 0);
        int totalMoneySpent = (firstMoneyBefore - firstMoneyAfter) + (secondMoneyBefore - secondMoneyAfter);
        bool passed = firstReachedCommitDelay
            && secondReachedCommitDelay
            && !firstContinued
            && !secondContinued
            && firstResult.IsResolved
            && secondResult.IsResolved
            && committedCount == 1
            && shop.GetStockCount() == 0
            && totalMoneySpent == 25
            && firstResult.CommittedLot != null
            && firstResult.CommittedLot.quantity == 1
            && firstResult.CommittedLot.unitMassGrams > 0L
            && string.Equals(
                firstResult.CommittedLot.sourceOperationId,
                exactSource.sourceOperationId,
                StringComparison.Ordinal)
            && secondResult.FailureCode == "retail-lot-unavailable-before-outcome-reservation";
        if (!passed)
        {
            Debug.LogError(
                "Concurrent shop purchase detail: "
                + $"delays={firstReachedCommitDelay}/{secondReachedCommitDelay}; "
                + $"continued={firstContinued}/{secondContinued}; "
                + $"resolved={firstResult.IsResolved}/{secondResult.IsResolved}; "
                + $"committed={firstResult.Committed}/{secondResult.Committed}; "
                + $"failures={firstResult.FailureCode}/{secondResult.FailureCode}; "
                + $"stock={shop.GetStockCount()}; spent={totalMoneySpent}; "
                + $"receipt={firstResult.CommittedLot?.sourceOperationId ?? "<null>"}.");
        }

        return passed;
    }

    private static bool VerifyRetailActivationAndRestockOwnershipRoundTrip()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        Shop shop = world.Place("S01_판매카운터", new Vector2Int(4, 0)) as Shop;
        if (shop == null)
        {
            return false;
        }

        ShopStockStateSnapshot authored = shop.CreateStockSnapshot();
        if (authored.activatedAuthoredSaleItemIds.Count == 0)
        {
            return false;
        }

        string operationId =
            $"restock:fixture-actor:{shop.RequirePersistentInstanceId().Value}:2:00000001";
        if (!shop.TryBeginRestockOperation(operationId))
        {
            return false;
        }
        ShopStockStateSnapshot emptyButActivated = new ShopStockStateSnapshot
        {
            schemaVersion = ShopStockStateSnapshot.CurrentSchemaVersion,
            activatedAuthoredSaleItemIds = new List<int>(
                authored.activatedAuthoredSaleItemIds),
            activeRestockOperationIds = new List<string> { operationId },
            lots = new List<RetailStockLotSnapshot>()
        };
        shop.EndRestockOperation(operationId);
        shop.ApplyStockSnapshot(emptyButActivated);
        bool noSourceReplay = shop.CurrentStock == 0
            && shop.ActiveRestockOperationCount == 1;

        ShopStockStateSnapshot beforeTamper = shop.CreateStockSnapshot();
        ShopStockStateSnapshot tampered = new ShopStockStateSnapshot
        {
            schemaVersion = ShopStockStateSnapshot.CurrentSchemaVersion,
            activatedAuthoredSaleItemIds = new List<int>(
                beforeTamper.activatedAuthoredSaleItemIds)
            {
                beforeTamper.activatedAuthoredSaleItemIds[0]
            },
            activeRestockOperationIds = new List<string>(
                beforeTamper.activeRestockOperationIds),
            lots = beforeTamper.lots.Select(lot => lot.Clone()).ToList()
        };
        bool rejected = false;
        try
        {
            shop.ApplyStockSnapshot(tampered);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        ShopStockStateSnapshot afterTamper = shop.CreateStockSnapshot();
        bool atomic = afterTamper.activatedAuthoredSaleItemIds.SequenceEqual(
                beforeTamper.activatedAuthoredSaleItemIds)
            && afterTamper.activeRestockOperationIds.SequenceEqual(
                beforeTamper.activeRestockOperationIds)
            && afterTamper.lots.Count == beforeTamper.lots.Count;
        shop.EndRestockOperation(operationId);
        return noSourceReplay && rejected && atomic;
    }

    // Authored equipment is not guaranteed in the default opening stock. This
    // fixture creates and binds a real unique lot from the authored catalog,
    // then checks its exact physical sink, money and typed outcome.
    private static bool VerifyAuthoredUniqueRetailEquipmentCommitsExactSink() =>
        RetailPurchaseRecoveryB0T04DebugScenarios.VerifyAuthoredUniquePurchase();

    private static bool VerifyCheckoutPatienceStages()
    {
        CustomerCheckoutPatienceProfile impatient = CustomerCheckoutPatienceRules.Create(0.5f, 1f, 1);
        CustomerCheckoutPatienceProfile average = CustomerCheckoutPatienceRules.Create(1f, 1f, 1);
        CustomerCheckoutPatienceProfile patient = CustomerCheckoutPatienceRules.Create(1.8f, 1f, 1);
        CustomerCheckoutPatienceProfile crowded = CustomerCheckoutPatienceRules.Create(1f, 1f, 4);

        return impatient.AbandonSeconds < average.AbandonSeconds
            && average.AbandonSeconds < patient.AbandonSeconds
            && crowded.AbandonSeconds < average.AbandonSeconds
            && CustomerCheckoutPatienceRules.GetStage(average, average.RestlessSeconds - 0.01f)
                == CustomerCheckoutWaitStage.Waiting
            && CustomerCheckoutPatienceRules.GetStage(average, average.RestlessSeconds)
                == CustomerCheckoutWaitStage.Restless
            && CustomerCheckoutPatienceRules.GetStage(average, average.RequestServiceSeconds)
                == CustomerCheckoutWaitStage.RequestingService
            && CustomerCheckoutPatienceRules.GetStage(average, average.AbandonSeconds)
                == CustomerCheckoutWaitStage.Abandoned
            && impatient.AbandonMoodPenalty < patient.AbandonMoodPenalty
            && impatient.AbandonSentiment < patient.AbandonSentiment;
    }

    private static bool VerifyAbandonedCheckoutPreservesVisit()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject shop = world.Place("S01_판매카운터", new Vector2Int(4, 0));
        BuildableObject alternative = world.Place("S01_판매카운터", new Vector2Int(12, 0));
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 20f);
        AbilityShopping shopping = customer.GetAbility<AbilityShopping>();
        // This row proves visit ownership, not purchasing-power balance. Keep
        // the customer able to afford every authored alternative after a
        // whole-game market recalibration.
        shopping.RestorePersistentState(2, 0, 100_000);

        shopping.BeginVisitInteraction(shop);
        shopping.SetVisitOutcome(shop, ShoppingVisitOutcome.Abandoned);
        shopping.RegisterAvoidedVisit(shop);

        return shopping.LastVisitOutcome == ShoppingVisitOutcome.Abandoned
            && shopping.HasVisited(shop)
            && !shopping.HasVisited(alternative)
            && shopping.visitCount == 2
            && shopping.IsThereVisitableBuilding()
            && shopping.FindShop() == alternative;
    }

    private static bool VerifyCheckoutComplaintCreatesFacilityMemory()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject shop = world.Place("S01_판매카운터", new Vector2Int(4, 0));
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 20f);
        CharacterSocialMemory memory = customer.SocialMemory;
        float before = memory != null ? memory.GetFacilitySentiment(shop) : 0f;

        memory?.RememberFacilityExperience(
            shop,
            -0.75f,
            "계산이 너무 늦어 구매를 포기했다.",
            600f);

        float after = memory != null ? memory.GetFacilitySentiment(shop) : 0f;
        return memory != null
            && after < before
            && memory.RecentRumors.Any(rumor => rumor != null
                && rumor.type == SocialRumorType.Complaint
                && rumor.targetType == SocialRumorTargetType.Facility
                && rumor.targetFacilityId == shop.id);
    }

    private static bool VerifyCheckoutWaitCoroutineAbandons()
    {
        FixedDeltaGameClock clock = new(0.2f);
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        Shop shop = world.Place(
            "S01_판매카운터",
            new Vector2Int(4, 0),
            requireStaffedService: true,
            gameClock: clock) as Shop;
        CharacterActor customer = world.CreateCustomer(
            "Slime", Vector2Int.zero, 90f, 90f, 10f, 70f, gameClock: clock);
        AbilityShopping shopping = customer.GetAbility<AbilityShopping>();
        if (shop == null || shopping == null || shop.HasServingWorker
            || !Mathf.Approximately(shop.CustomerGameDeltaTime, clock.DeltaTime))
        {
            return false;
        }

        customer.Identity.Data.aiPersonality.patience = 0.25f;
        shopping.BeginVisitInteraction(shop);
        float moodBefore = customer.Mood.Value;
        ShopUseExecutionState state = shop.BeginShopExecution(customer.BuildingVisitor, null);
        state.Go(ShopUseExecutionPhase.Waiting);

        PropertyInfo interactionProperty = typeof(Shop).GetProperty(
            "CustomerInteraction",
            BindingFlags.Instance | BindingFlags.NonPublic);
        object interaction = interactionProperty?.GetValue(shop);
        MethodInfo waitMethod = interaction?.GetType().GetMethod(
            "WaitForSavedAttendant",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (interaction == null || waitMethod == null)
        {
            Debug.LogError(
                "Checkout wait fixture could not resolve the authoritative "
                + $"interaction service: interaction={interaction != null}, "
                + $"method={waitMethod != null}.");
            return false;
        }

        IEnumerator routine = waitMethod.Invoke(
            interaction,
            new object[] { customer.BuildingVisitor, null, state }) as IEnumerator;
        int steps = 0;
        while (routine != null && routine.MoveNext() && steps++ < 200)
        {
        }

        bool valid = routine != null
            && steps < 200
            && state.checkoutAbandoned
            && state.patience != null
            && state.patienceElapsedSeconds >= state.patience.abandonSeconds
            && 199f * clock.DeltaTime >= state.patience.abandonSeconds
            && shopping.LastVisitOutcome == ShoppingVisitOutcome.Abandoned
            && shop.WaitingCheckoutCount == 0
            && customer.Mood.Value < moodBefore
            && customer.SocialMemory.GetFacilitySentiment(shop) < 0f;
        if (!valid)
        {
            Debug.LogError(
                "Checkout abandonment coroutine detail: "
                + $"routine={routine != null}, steps={steps}, "
                + $"elapsed={state.patienceElapsedSeconds:0.###}/"
                + $"{state.patience?.abandonSeconds:0.###}, "
                + $"clock={shop.CustomerGameDeltaTime:0.###}, "
                + $"abandoned={state.checkoutAbandoned}, outcome={shopping.LastVisitOutcome}, "
                + $"waiting={shop.WaitingCheckoutCount}, "
                + $"mood={moodBefore:0.###}->{customer.Mood.Value:0.###}, "
                + $"sentiment={customer.SocialMemory.GetFacilitySentiment(shop):0.###}.");
        }

        return valid;
    }

    private static bool VerifyUnaffordableShopEndsVisitCycle()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(4, 0));
        world.StaffShop(general);
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 20f);
        AbilityShopping shopping = customer.GetAbility<AbilityShopping>();
        AILookAround lookAround = ScriptableObject.CreateInstance<AILookAround>();
        SetHoldingMoney(customer, 0);

        try
        {
            return general.CanVisit(CharacterActor.From(customer), out _)
                && !shopping.CanBuyFrom((Shop)general, out _)
                && !shopping.IsThereVisitableBuilding()
                && shopping.ShouldEndVisitCycle()
                && shopping.CanLookAround()
                && lookAround.CanStartWithContext(CharacterActor.From(customer), world.Grid.SearchPath(Vector2Int.zero), out _);
        }
        finally
        {
            Object.DestroyImmediate(lookAround);
        }
    }

    private static bool VerifyCompletedVisitExitsImmediately()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 20f);
        AbilityShopping shopping = customer.GetAbility<AbilityShopping>();
        AIExitDungeon exit = ScriptableObject.CreateInstance<AIExitDungeon>();
        shopping.RestorePersistentState(0, 0, 0);

        try
        {
            string actorId = customer.Identity.PersistentId;
            CharacterAiEditorTestDependencies.SetExitAdmissionCaptive(actorId, true);
            bool captivityBlocksExit = !customer.GetAbility<AbilityMove>().CanStartExitDungeon(out _)
                && !exit.CanStart(customer);
            CharacterAiEditorTestDependencies.SetExitAdmissionCaptive(actorId, false);
            return captivityBlocksExit && shopping.ShouldEndVisitCycle()
                && !shopping.CanLookAround()
                && shopping.ShouldExitDungeon()
                && exit.CanStart(CharacterActor.From(customer));
        }
        finally
        {
            CharacterAiEditorTestDependencies.SetExitAdmissionCaptive(customer.Identity.PersistentId, false);
            Object.DestroyImmediate(exit);
        }
    }

    private static bool VerifyVisitorActionsAreCompletedFromPartialPrefab()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 20f);
        customer.ai.availableActions = new[]
        {
            new AIAction { actionset = Resources.Load<AIActionSet>("SO/AI/Action/Eat") },
            new AIAction { actionset = Resources.Load<AIActionSet>("SO/AI/Action/Shopping") },
            new AIAction { actionset = Resources.Load<AIActionSet>("SO/AI/Action/Rest") },
        };

        customer.ai.Initializtion(customer.data);
        Type[] actionTypes = customer.ai.availableActions
            .Where((action) => action != null && action.actionset != null)
            .Select((action) => action.actionset.GetType())
            .ToArray();
        bool hasToiletAction = customer.ai.availableActions.Any((action) =>
            action != null
            && action.actionset is AIFacilityRoleAction roleAction
            && roleAction.Role == FacilityRole.Toilet);
        bool hasHygieneAction = customer.ai.availableActions.Any((action) =>
            action != null
            && action.actionset is AIFacilityRoleAction roleAction
            && roleAction.Role == FacilityRole.Hygiene);

        return actionTypes.Contains(typeof(AIEat))
            && actionTypes.Contains(typeof(AIRest))
            && actionTypes.Contains(typeof(AIShopping))
            && hasToiletAction
            && hasHygieneAction
            && actionTypes.Contains(typeof(AILookAround))
            && actionTypes.Contains(typeof(AIExitDungeon));
    }

    private static bool VerifyUnavailableDestinationActionsReportNoAction()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 5f, 5f, 5f, 5f);
        List<ScriptableObject> owned = new List<ScriptableObject>();

        try
        {
            AIEat eat = CreateScoredAction<AIEat>(owned, 1f);
            AIRest rest = CreateScoredAction<AIRest>(owned, 0.9f);
            AIShopping shopping = CreateScoredAction<AIShopping>(owned, 0.8f);
            customer.ai.availableActions = new[]
            {
                new AIAction { actionset = eat },
                new AIAction { actionset = rest },
                new AIAction { actionset = shopping }
            };

            GridPathSearchResult searchResult = customer.ai.GetPathSearch(CharacterActor.From(customer));
            bool eatUnavailable = !eat.CanStartWithContext(CharacterActor.From(customer), searchResult, out _);
            bool restUnavailable = !rest.CanStartWithContext(CharacterActor.From(customer), searchResult, out _);
            bool shoppingUnavailable = !shopping.CanStartWithContext(CharacterActor.From(customer), searchResult, out _);
            bool decided = customer.ai.DecideAction();

            return eatUnavailable
                && restUnavailable
                && shoppingUnavailable
                && decided
                && customer.ai.bestAction != null
                && customer.ai.bestAction.actionset is AILookAround
                && customer.ai.bestAction.planKind == AIActionPlanKind.NoDestination;
        }
        finally
        {
            DestroyScriptableObjects(owned);
        }
    }

    private static bool VerifyUnavailableHighScoreNeedSelectsReachableAction()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject restRoom = world.Place("R01_간이침대", new Vector2Int(6, 0));
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 5f, 5f, 90f, 90f);
        List<ScriptableObject> owned = new List<ScriptableObject>();

        try
        {
            AIEat eat = CreateScoredAction<AIEat>(owned, 1f);
            AIRest rest = CreateScoredAction<AIRest>(owned, 0.6f);
            AIWait wait = CreateScoredAction<AIWait>(owned, 0.1f);
            customer.ai.availableActions = new[]
            {
                new AIAction { actionset = eat },
                new AIAction { actionset = rest },
                new AIAction { actionset = wait }
            };

            bool decided = customer.ai.DecideAction();
            return decided
                && customer.ai.bestAction != null
                && customer.ai.bestAction.actionset == rest
                && customer.ai.bestAction.destination == restRoom
                && customer.ai.bestAction.planKind == AIActionPlanKind.MovePath;
        }
        finally
        {
            DestroyScriptableObjects(owned);
        }
    }

    private static bool VerifyNoveltyAndCrowdScores()
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(4, 0));
        BuildableObject rest = world.Place("R01_간이침대", new Vector2Int(10, 0));
        world.StaffShop(general);
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 90f, 90f, 10f, 10f);
        GridPathSearchResult searchResult = world.Grid.SearchPath(Vector2Int.zero);
        FacilityScoringContext scoringContext = CreateIsolatedFacilityScoringContext();

        float freshScore = FacilityCandidateScorer.ScoreCandidate(
            CharacterActor.From(customer),
            general,
            CharacterVisitPolicy.CustomerInterestRoles,
            searchResult,
            scoringContext);
        customer.GetAbility<AbilityShopping>().RegisterVisit(general);
        float revisitedScore = FacilityCandidateScorer.ScoreCandidate(
            CharacterActor.From(customer),
            general,
            CharacterVisitPolicy.CustomerInterestRoles,
            searchResult,
            scoringContext);

        float emptyRestScore = FacilityCandidateScorer.ScoreCandidate(
            CharacterActor.From(customer),
            rest,
            FacilityRole.Rest,
            searchResult,
            scoringContext);
        rest.TryBeginUse(CharacterActor.From(customer), out _);
        rest.TryBeginUse(CharacterActor.From(customer), out _);
        float crowdedRestScore = FacilityCandidateScorer.ScoreCandidate(
            CharacterActor.From(customer),
            rest,
            FacilityRole.Rest,
            searchResult,
            scoringContext);

        bool valid = revisitedScore < freshScore && crowdedRestScore < emptyRestScore;
        if (!valid)
        {
            Debug.LogError(
                "Novelty/crowd score detail: "
                + $"fresh={freshScore:0.###}; revisited={revisitedScore:0.###}; "
                + $"emptyRest={emptyRestScore:0.###}; crowdedRest={crowdedRestScore:0.###}");
        }

        return valid;
    }

    private static BuildableObject SelectBest(
        CharacterActor character,
        GridPathSearchResult searchResult,
        FacilityRole role)
    {
        List<BuildableObject> candidates = FacilityCandidateScorer.GetCandidates(CharacterActor.From(character), searchResult, role);
        return FacilityCandidateScorer.SelectBest(
            CharacterActor.From(character),
            candidates,
            role,
            searchResult,
            CreateIsolatedFacilityScoringContext());
    }

    private static ConsiderationFacilityNeed CreateNeed(FacilityRole role)
    {
        ConsiderationFacilityNeed need = ScriptableObject.CreateInstance<ConsiderationFacilityNeed>();
        need.Role = role;
        return need;
    }

    private static float Score(
        CharacterActor character,
        BuildableObject building,
        GridPathSearchResult searchResult)
    {
        return FacilityCandidateScorer.ScoreCandidate(
            CharacterActor.From(character),
            building,
            CharacterVisitPolicy.CustomerInterestRoles,
            searchResult,
            CreateIsolatedFacilityScoringContext());
    }

    private static FacilityScoringContext CreateIsolatedFacilityScoringContext()
    {
        return FacilityScoringContext.WithoutReputationBiasForIsolatedTest(
            new RoomFacilityPolicyService(new RoomLayoutCache()));
    }

    private static void SetStats(CharacterActor character, float hunger, float sleep, float fun, float mood)
    {
        SetStats(character, hunger, sleep, fun, mood, 100f, 100f);
    }

    private static void SetStats(
        CharacterActor character,
        float hunger,
        float sleep,
        float fun,
        float mood,
        float excretion,
        float hygiene)
    {
        character.stats[CharacterCondition.HUNGER] = hunger;
        character.stats[CharacterCondition.SLEEP] = sleep;
        character.stats[CharacterCondition.FUN] = fun;
        character.stats[CharacterCondition.MOOD] = mood;
        character.stats[CharacterCondition.EXCRETION] = excretion;
        character.stats[CharacterCondition.HYGIENE] = hygiene;
    }

    private static void SetHoldingMoney(CharacterActor character, int money)
    {
        AbilityShopping shopping = character.GetAbility<AbilityShopping>();
        FieldInfo field = typeof(AbilityShopping).GetField("holdingMoney", BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(shopping, money);
    }

    private static int GetHoldingMoney(CharacterActor character)
    {
        AbilityShopping shopping = character.GetAbility<AbilityShopping>();
        FieldInfo field = typeof(AbilityShopping).GetField(
            "holdingMoney",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return field != null ? (int)field.GetValue(shopping) : int.MinValue;
    }

    private static void ClearShopStock(BuildableObject building)
    {
        if (building is not Shop shop)
        {
            throw new InvalidOperationException(
                "The customer AI stock fixture requires a Shop.");
        }

        shop.DebugClearStock();
        FacilityCandidateCache.MarkDynamicStateDirty();
    }

    private static void SetConsiderations(AIActionSet actionSet, params Consideration[] considerations)
    {
        FieldInfo field = typeof(AIActionSet).GetField(
            "<considerations>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(actionSet, considerations);
    }

    private static T CreateScoredAction<T>(List<ScriptableObject> owned, float score)
        where T : AIActionSet
    {
        T action = ScriptableObject.CreateInstance<T>();
        FixedScoreConsideration consideration = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        consideration.FixedScore = score;
        SetConsiderations(action, consideration);
        owned.Add(action);
        owned.Add(consideration);
        return action;
    }

    private static void DestroyScriptableObjects(List<ScriptableObject> objects)
    {
        foreach (ScriptableObject obj in objects)
        {
            if (obj != null)
            {
                Object.DestroyImmediate(obj);
            }
        }
    }

    private static float ExpectedWeightedScore(params float[] scores)
    {
        if (scores == null || scores.Length == 0)
        {
            return 1f;
        }

        float totalScore = 0f;
        foreach (float score in scores)
        {
            float clampedScore = Mathf.Clamp01(score);
            if (clampedScore <= 0f)
            {
                return 0f;
            }

            totalScore += clampedScore;
        }

        return Mathf.Clamp01(totalScore / scores.Length);
    }

    private static bool NearlyEqual(float a, float b)
    {
        return Mathf.Abs(a - b) <= 0.0001f;
    }

    private static void AppendUnavailableDestinationDecision(System.Text.StringBuilder report)
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 5f, 5f, 5f, 5f);
        List<ScriptableObject> owned = new List<ScriptableObject>();

        try
        {
            AIEat eat = CreateScoredAction<AIEat>(owned, 1f);
            AIRest rest = CreateScoredAction<AIRest>(owned, 0.9f);
            AIShopping shopping = CreateScoredAction<AIShopping>(owned, 0.8f);
            customer.ai.availableActions = new[]
            {
                new AIAction { actionset = eat },
                new AIAction { actionset = rest },
                new AIAction { actionset = shopping }
            };

            CharacterActor actor = CharacterActor.From(customer);
            GridPathSearchResult search = customer.ai.GetPathSearch(actor) ?? world.Grid.SearchPath(Vector2Int.zero);
            report.AppendLine(
                $"decision\tunavailable_pre\tcanRun={customer.CanRunAi}; visit={customer.GetAbility<AbilityShopping>().visitCount}; lookAround={AILookAround.CanUseVisitLookAround(actor)}; eatStart={eat.CanStartWithContext(actor, search, out string eatReason)}:{eatReason}; restStart={rest.CanStartWithContext(actor, search, out string restReason)}:{restReason}; shoppingStart={shopping.CanStartWithContext(actor, search, out string shoppingReason)}:{shoppingReason}");
            bool decided = customer.ai.DecideAction();
            AppendBrainDecision(report, "unavailable_post", customer, decided);
        }
        finally
        {
            DestroyScriptableObjects(owned);
        }
    }

    private static void AppendUnavailableHighScoreDecision(System.Text.StringBuilder report)
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject restRoom = world.Place("R01_간이침대", new Vector2Int(6, 0));
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 5f, 5f, 90f, 90f);
        List<ScriptableObject> owned = new List<ScriptableObject>();

        try
        {
            AIEat eat = CreateScoredAction<AIEat>(owned, 1f);
            AIRest rest = CreateScoredAction<AIRest>(owned, 0.6f);
            AIWait wait = CreateScoredAction<AIWait>(owned, 0.1f);
            customer.ai.availableActions = new[]
            {
                new AIAction { actionset = eat },
                new AIAction { actionset = rest },
                new AIAction { actionset = wait }
            };

            CharacterActor actor = CharacterActor.From(customer);
            GridPathSearchResult search = customer.ai.GetPathSearch(actor) ?? world.Grid.SearchPath(Vector2Int.zero);
            report.AppendLine(
                $"decision\thighscore_pre\trestCandidate={FacilityCandidateScorer.IsCandidate(actor, restRoom, FacilityRole.Rest, out string restCandidateReason)}:{restCandidateReason}; restReachable={search.ContainsVisitableOccupant(restRoom)}; restCanVisit={restRoom.CanVisit(actor, out string restVisitReason)}:{restVisitReason}; eatStart={eat.CanStartWithContext(actor, search, out string eatReason)}:{eatReason}; restStart={rest.CanStartWithContext(actor, search, out string restReason)}:{restReason}; waitStart={wait.CanStartWithContext(actor, search, out string waitReason)}:{waitReason}");
            bool decided = customer.ai.DecideAction();
            AppendBrainDecision(report, "highscore_post", customer, decided);
        }
        finally
        {
            DestroyScriptableObjects(owned);
        }
    }

    private static void AppendNeedScoreDecision(System.Text.StringBuilder report)
    {
        using CustomerAiScenarioWorld world = new CustomerAiScenarioWorld();
        BuildableObject lowFood = world.Place("D04_배식카운터", new Vector2Int(4, 0));
        BuildableObject general = world.Place("S01_판매카운터", new Vector2Int(10, 0));
        world.Place("R01_간이침대", new Vector2Int(16, 0));
        BuildableObject toilet = world.Place("H01_변기", new Vector2Int(22, 0));
        BuildableObject washroom = world.Place("H03_세면대", new Vector2Int(28, 0));
        world.PlaceRoomDoorsFor(toilet);
        world.PlaceRoomDoorsFor(washroom);
        world.StaffShop(lowFood);
        world.StaffShop(general);
        CharacterActor customer = world.CreateCustomer("Slime", Vector2Int.zero, 10f, 90f, 90f, 90f);
        CharacterActor actor = CharacterActor.From(customer);

        ConsiderationFacilityNeed mealNeed = CreateNeed(FacilityRole.Meal);
        ConsiderationFacilityNeed interestNeed = CreateNeed(CharacterVisitPolicy.CustomerInterestRoles);
        ConsiderationFacilityNeed restNeed = CreateNeed(FacilityRole.Rest);
        ConsiderationFacilityNeed toiletNeed = CreateNeed(FacilityRole.Toilet);
        ConsiderationFacilityNeed hygieneNeed = CreateNeed(FacilityRole.Hygiene);

        try
        {
            AppendNeedScores(report, "hungry", customer, actor, mealNeed, interestNeed, restNeed, toiletNeed, hygieneNeed);
            SetStats(customer, 90f, 90f, 10f, 20f);
            AppendNeedScores(report, "bored", customer, actor, mealNeed, interestNeed, restNeed, toiletNeed, hygieneNeed);
            SetStats(customer, 90f, 10f, 90f, 20f);
            AppendNeedScores(report, "tired", customer, actor, mealNeed, interestNeed, restNeed, toiletNeed, hygieneNeed);
            SetStats(customer, 90f, 90f, 90f, 90f, 5f, 90f);
            AppendNeedScores(report, "toilet", customer, actor, mealNeed, interestNeed, restNeed, toiletNeed, hygieneNeed);
            SetStats(customer, 90f, 90f, 90f, 90f, 90f, 5f);
            AppendNeedScores(report, "hygiene", customer, actor, mealNeed, interestNeed, restNeed, toiletNeed, hygieneNeed);
        }
        finally
        {
            Object.DestroyImmediate(mealNeed);
            Object.DestroyImmediate(interestNeed);
            Object.DestroyImmediate(restNeed);
            Object.DestroyImmediate(toiletNeed);
            Object.DestroyImmediate(hygieneNeed);
        }
    }

    private static void AppendNeedScores(
        System.Text.StringBuilder report,
        string key,
        CharacterActor customer,
        CharacterActor actor,
        ConsiderationFacilityNeed mealNeed,
        ConsiderationFacilityNeed interestNeed,
        ConsiderationFacilityNeed restNeed,
        ConsiderationFacilityNeed toiletNeed,
        ConsiderationFacilityNeed hygieneNeed)
    {
        report.AppendLine(
            $"need\t{key}\tH={customer.stats[CharacterCondition.HUNGER]}; S={customer.stats[CharacterCondition.SLEEP]}; F={customer.stats[CharacterCondition.FUN]}; M={customer.stats[CharacterCondition.MOOD]}; E={customer.stats[CharacterCondition.EXCRETION]}; Y={customer.stats[CharacterCondition.HYGIENE]}; meal={mealNeed.ScoreConsideration(actor):0.###}; interest={interestNeed.ScoreConsideration(actor):0.###}; rest={restNeed.ScoreConsideration(actor):0.###}; toilet={toiletNeed.ScoreConsideration(actor):0.###}; hygiene={hygieneNeed.ScoreConsideration(actor):0.###}");
    }

    private static void AppendBrainDecision(
        System.Text.StringBuilder report,
        string key,
        CharacterActor customer,
        bool decided)
    {
        AIAction best = customer.ai.bestAction;
        string bestAction = best?.actionset != null ? best.actionset.GetType().Name : "null";
        string destination = Name(best?.destination);
        string candidates = string.Join(
            ",",
            customer.ai.LastCandidateScores.Select((candidate) =>
                $"{candidate.ActionLabel}:{candidate.Score:0.###}:{candidate.Failure.Kind}:{Name(candidate.Destination)}"));
        report.AppendLine(
            $"decision\t{key}\tdecided={decided}; best={bestAction}; plan={best?.planKind}; destination={destination}; failure={customer.ai.LastActionFailure.Kind}; candidates={candidates}; summary={customer.ai.GetDebugSummary(8).Replace('\n', ' ')}");
    }

    private static void AppendFacility(
        System.Text.StringBuilder report,
        CharacterActor actor,
        GridPathSearchResult searchResult,
        IRoomFacilityPolicy policy,
        IRoomLayoutCache roomCache,
        BuildableObject building,
        FacilityRole role,
        string label)
    {
        bool roleAvailable = policy.IsFacilityRoleAvailable(building, role, out string roomReason);
        string visitReason = string.Empty;
        bool canVisit = building != null && building.CanVisit(actor, out visitReason);
        bool candidate = FacilityCandidateScorer.IsCandidate(actor, building, role, out string candidateReason);
        bool reachable = searchResult != null && searchResult.ContainsVisitableOccupant(building);
        bool hasRoom = roomCache.TryGetRoom(building, out RoomInstance room);
        string roomText = hasRoom
            ? $"roomId={room.Id}; usable={room.IsUsable}; self={room.IsSelfContained}; roles={room.FacilityRoles}"
            : "room=none";
        report.AppendLine(
            $"facility\t{label}\tname={Name(building)}; pos={building?.centerPos}; size={building?.BuildingData?.width}x{building?.BuildingData?.height}; roles={building?.Facility?.roles}; requiresRoom={building?.BuildingData.RequiresRoomRole()}; roleAvailable={roleAvailable}; roomReason={roomReason}; canVisit={canVisit}; visitReason={visitReason}; reachable={reachable}; candidate={candidate}; candidateReason={candidateReason}; {roomText}");
    }

    private static void AppendCandidates(
        System.Text.StringBuilder report,
        CharacterActor actor,
        GridPathSearchResult searchResult,
        FacilityRole role,
        string label)
    {
        List<BuildableObject> candidates = FacilityCandidateScorer.GetCandidates(actor, searchResult, role);
        report.AppendLine(
            $"candidates\t{label}\t{string.Join(",", candidates.Select(Name))}");
    }

    private static string Name(BuildableObject building)
    {
        if (building == null)
        {
            return "null";
        }

        return building.BuildingData != null && !string.IsNullOrWhiteSpace(building.BuildingData.objectName)
            ? building.BuildingData.objectName
            : building.name;
    }

    private sealed class FixedScoreConsideration : Consideration
    {
        public float FixedScore { get; set; }

        public override float ScoreConsideration(CharacterActor actor)
        {
            return FixedScore;
        }
    }

    private sealed class FixedDeltaGameClock : IGameClock
    {
        public FixedDeltaGameClock(float deltaTime)
        {
            DeltaTime = deltaTime;
        }

        public float DeltaTime { get; }
        public float Time => 0f;
        public int FrameCount => 0;
        public bool IsPaused => false;
    }

    private static void SetFixtureAffinity(BuildingSO data, string preferred, string disliked)
    {
        data.AbilityModules.Remove<BuildingSpeciesAffinityAbility>();
        data.AbilityModules.Add(new BuildingSpeciesAffinityAbility
        {
            preferredTags = preferred == null ? Array.Empty<string>() : new[] { preferred },
            dislikedTags = disliked == null ? Array.Empty<string>() : new[] { disliked }
        });
    }

    internal sealed class CustomerAiScenarioWorld : IDisposable
    {
        private static readonly FieldInfo GridSystemInstanceField =
            typeof(GridSystemManager).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly FieldInfo GridField =
            typeof(GridSystemManager).GetField("<grid>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo CharacterAwakeMethod =
            typeof(CharacterActor).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo CharacterAiSchedulerInstanceField =
            typeof(CharacterAiScheduler).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly FieldInfo ShopWorkerField =
            typeof(Shop).GetField("worker", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly GridSystemManager previousGridSystem;
        private readonly CharacterAiScheduler previousScheduler;
        private readonly List<GameObject> objects = new List<GameObject>();
        private readonly List<ScriptableObject> scriptableObjects = new List<ScriptableObject>();
        private readonly GameObject gridSystemObject;

        public CustomerAiScenarioWorld()
        {
            previousGridSystem = GridSystemInstanceField?.GetValue(null) as GridSystemManager;
            previousScheduler = CharacterAiSchedulerInstanceField?.GetValue(null) as CharacterAiScheduler;
            CharacterAiSchedulerInstanceField?.SetValue(null, null);
            RoomRegistry.Clear();
            FacilityCandidateCache.Clear();
            Grid = new Grid(40, 1);
            for (int x = 0; x < Grid.width; x++)
            {
                Grid.RegisterOccupant(
                    new TestHallwayOccupant(),
                    GridLayer.Hallway,
                    new List<Vector2Int> { new Vector2Int(x, 0) },
                    false);
            }

            gridSystemObject = new GameObject("Customer AI Scenario GridSystemManager");
            objects.Add(gridSystemObject);
            GridSystemInstanceField?.SetValue(null, null);
            GridSystemManager manager = gridSystemObject.AddComponent<GridSystemManager>();
            GridField?.SetValue(manager, Grid);
            GridSystemInstanceField?.SetValue(null, manager);
            PlaceRuntimeBoundary("Door", new Vector2Int(1, 0), BuildingCategory.Movement);
            PlaceRuntimeBoundary("Wall", new Vector2Int(Grid.width - 2, 0), BuildingCategory.Wall);
        }

        public Grid Grid { get; }

        public BuildableObject Place(
            string assetName,
            Vector2Int position,
            bool requireStaffedService = false,
            IGameClock gameClock = null,
            Action<BuildingSO> configureFixture = null)
        {
            BuildingSO buildingData = AssetDatabase.LoadAssetAtPath<BuildingSO>(
                $"Assets/Resources/SO/Building/Modular/{assetName}.asset");
            if (buildingData == null)
            {
                throw new InvalidOperationException($"{assetName} asset not found.");
            }

            if (configureFixture != null || (requireStaffedService && !buildingData.RequiresStaffedService()))
            {
                buildingData = Object.Instantiate(buildingData);
                buildingData.name = $"{assetName} Controlled Customer AI Test";
                scriptableObjects.Add(buildingData);
                configureFixture?.Invoke(buildingData);
                if (requireStaffedService && !buildingData.RequiresStaffedService())
                    buildingData.AbilityModules.Add(new BuildingStaffedServiceAbility());
            }

            GridBuildingFactory factory = new GridBuildingFactory();
            BuildableObject building = factory.Create(Grid, buildingData, position);
            if (building == null)
            {
                throw new InvalidOperationException($"{assetName} could not be created.");
            }

            objects.Add(building.gameObject);
            CharacterAiEditorTestDependencies.Inject(building, gameClock);
            building.SetGrid(Grid);
            building.Initialization(buildingData, position);
            bool registered = Grid.RegisterOccupant(
                building,
                buildingData.Placement.Layer,
                buildingData.GetGridPosList(position),
                buildingData.Placement.IsMovement);
            if (!registered)
            {
                throw new InvalidOperationException($"{assetName} could not be registered.");
            }

            if (building is Shop shop)
            {
                CharacterAiEditorTestDependencies.InjectShop(shop);
            }

            if (building.BuildingData.RequiresRoomRole())
            {
                PlaceRoomDoorsFor(building);
            }

            return building;
        }

        public void PlaceRoomDoorsFor(BuildableObject building)
        {
            // The scenario world is already one formal room spanning the row.
            // Extra doors beside each fixture would split that test interior.
        }

        private BuildableObject PlaceRuntimeDoor(Vector2Int position)
        {
            return PlaceRuntimeBoundary("Door", position, BuildingCategory.Movement);
        }

        private BuildableObject PlaceRuntimeBoundary(
            string objectName,
            Vector2Int position,
            BuildingCategory category)
        {
            if (!Grid.IsValidGridPos(position))
            {
                throw new InvalidOperationException($"Room boundary position {position} is outside the grid.");
            }

            GridCell cell = Grid.GetGridCell(position);
            BuildableObject existing = cell.GetBuildingInlayer(GridLayer.Building);
            if (existing != null)
            {
                return existing;
            }

            BuildingSO buildingData = ScriptableObject.CreateInstance<BuildingSO>();
            scriptableObjects.Add(buildingData);
            buildingData.id = category == BuildingCategory.Wall ? 902 : 901;
            buildingData.objectName = objectName;
            buildingData.width = 1;
            buildingData.height = 1;
            buildingData.layer = GridLayer.Building;
            buildingData.category = category;
            buildingData.runtimeArchetype = category == BuildingCategory.Movement
                ? BuildingRuntimeArchetypeKind.Door
                : BuildingRuntimeArchetypeKind.Generic;
            buildingData.unlocked = true;
            buildingData.Facility = new FacilityData();

            GameObject obj = new GameObject($"Room Boundary {objectName}");
            objects.Add(obj);
            BuildableObject boundary = obj.AddComponent<BuildableObject>();
            CharacterAiEditorTestDependencies.Inject(boundary);
            boundary.SetGrid(Grid);
            boundary.Initialization(buildingData, position);
            bool registered = Grid.RegisterOccupant(
                boundary,
                GridLayer.Building,
                buildingData.GetGridPosList(position),
                category == BuildingCategory.Movement);
            if (!registered)
            {
                throw new InvalidOperationException($"Room boundary at {position} could not be registered.");
            }

            return boundary;
        }

        public CharacterActor CreateCustomer(
            string speciesTag,
            Vector2Int position,
            float hunger,
            float sleep,
            float fun,
            float mood,
            IGameClock gameClock = null,
            string persistentId = null,
            bool includeCarryInventory = false)
        {
            GameObject obj = new GameObject($"Customer AI Test {speciesTag}");
            objects.Add(obj);
            obj.AddComponent<SpriteRenderer>();
            obj.AddComponent<AbilityMove>();
            obj.AddComponent<AbilityShopping>();
            AIBrain brain = obj.AddComponent<AIBrain>();
            brain.availableActions = AiDebugScenarioActionFactory.CreateCustomerActions();
            CharacterActor character = obj.AddComponent<CharacterActor>();
            if (includeCarryInventory) obj.AddComponent<CharacterCarryInventory>();
            if (persistentId != null) obj.GetComponent<CharacterIdentity>().SetPersistentId(persistentId);
            if (gameClock == null) CharacterAiEditorTestDependencies.Inject(obj);
            else CharacterAiEditorTestDependencies.Inject(obj, scheduling: null,
                gameClock: gameClock, pathSearchBroker: null, frameWorkBudget: null);
            CharacterAwakeMethod?.Invoke(character, null);

            CharacterSO data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
                CharacterType.Customer,
                speciesTag,
                speciesTag);
            scriptableObjects.Add(data);
            SetPrivateField(data, "frequencyVisitMin", 3);
            SetPrivateField(data, "frequencyVisitMax", 3);
            SetPrivateField(data, "minHoldingMoney", 500);
            SetPrivateField(data, "maxHoldingMoney", 600);
            data.characterType = CharacterType.Customer;
            data.characterName = speciesTag;
            data.speciesTag = speciesTag;

            obj.transform.position = Grid.GetWorldPos(position);
            character.Initialization(data);
            character.SetLifecycleState(CharacterLifecycleState.Active);
            SetStats(character, hunger, sleep, fun, mood);
            return character;
        }

        public CharacterActor StaffShop(BuildableObject building,
            IGameClock gameClock = null, string persistentId = null, bool includeCarryInventory = false)
        {
            if (building is not Shop shop)
            {
                return null;
            }

            CharacterActor worker = CreateStaff($"Worker {building.name}", building.centerPos,
                gameClock, persistentId, includeCarryInventory);
            ShopWorkerField?.SetValue(shop, worker.BuildingVisitor);
            FacilityCandidateCache.MarkDynamicStateDirty();
            return worker;
        }

        private CharacterActor CreateStaff(string name, Vector2Int position,
            IGameClock gameClock = null, string persistentId = null, bool includeCarryInventory = false)
        {
            GameObject obj = new GameObject($"Customer AI Test {name}");
            objects.Add(obj);
            obj.AddComponent<SpriteRenderer>();
            obj.AddComponent<AbilityMove>();
            obj.AddComponent<AbilityShopping>();
            obj.AddComponent<AbilityWork>();
            CharacterActor character = obj.AddComponent<CharacterActor>();
            if (includeCarryInventory) obj.AddComponent<CharacterCarryInventory>();
            if (persistentId != null) obj.GetComponent<CharacterIdentity>().SetPersistentId(persistentId);
            if (gameClock == null) CharacterAiEditorTestDependencies.Inject(obj);
            else CharacterAiEditorTestDependencies.Inject(obj, scheduling: null,
                gameClock: gameClock, pathSearchBroker: null, frameWorkBudget: null);
            CharacterAwakeMethod?.Invoke(character, null);

            CharacterSO data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
                CharacterType.NPC,
                name,
                "Slime");
            scriptableObjects.Add(data);
            data.characterType = CharacterType.NPC;
            data.characterName = name;
            data.speciesTag = "Slime";

            obj.transform.position = Grid.GetWorldPos(position);
            character.Initialization(data);
            character.SetLifecycleState(CharacterLifecycleState.Active);
            return character;
        }

        public void Dispose()
        {
            GridSystemInstanceField?.SetValue(null, previousGridSystem);
            CharacterAiSchedulerInstanceField?.SetValue(null, previousScheduler);
            RoomRegistry.Clear();
            FacilityCandidateCache.Clear();
            foreach (GameObject obj in objects.Where((obj) => obj != null))
            {
                if (Application.isPlaying)
                {
                    obj.SetActive(false);
                    Object.Destroy(obj);
                }
                else
                {
                    Object.DestroyImmediate(obj);
                }
            }

            foreach (ScriptableObject obj in scriptableObjects.Where((obj) => obj != null))
            {
                if (Application.isPlaying)
                {
                    Object.Destroy(obj);
                }
                else
                {
                    Object.DestroyImmediate(obj);
                }
            }
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            field?.SetValue(target, value);
        }
    }

    private sealed class TestHallwayOccupant : IGridOccupant
    {
        public int GridId => 0;
        public bool IsGridDestroyed => false;
        public bool IsGridVisitable => false;
        public bool IsGridMovement => true;
    }
}
