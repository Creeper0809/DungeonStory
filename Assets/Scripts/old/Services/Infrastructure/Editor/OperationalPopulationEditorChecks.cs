using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using DungeonStory.Foundation;
using DungeonStory.Foundation.Facts;
using DungeonStory.Operation;
using Newtonsoft.Json;
using UnityEngine;
using Unity.Profiling;
using VContainer;

internal static class OperationalPopulationEditorChecks
{
    internal static Action RouteBufferProbe { get; private set; }
    internal const string BusyApproachMarkerName = "Audit.SafeReliefOccupied.Query";
    internal const string HaulWakeFullMarkerName = "Audit.HaulWake.FullPreview";
    internal const string HaulWakePriorityMarkerName = "Audit.HaulWake.PriorityDestination";
    private static readonly ProfilerMarker BusyApproachMarker = new(BusyApproachMarkerName);
    internal const string EffectConditionsBeforeName = "Audit.EffectConditions.Before";
    internal const string EffectConditionsAfterName = "Audit.EffectConditions.After";
    private static readonly ProfilerMarker EffectConditionsBefore = new(EffectConditionsBeforeName);
    private static readonly ProfilerMarker EffectConditionsAfter = new(EffectConditionsAfterName);
    internal static readonly string[] RouteBufferMarkerNames = {
        "Audit.SafeReliefRoute.Rejected.Before", "Audit.SafeReliefRoute.Rejected.After",
        "Audit.SafeReliefRoute.Accepted.Before", "Audit.SafeReliefRoute.Accepted.After"
    };
    internal static readonly string[] RouteSpeedMarkerNames = {
        "Audit.SafeReliefSpeed.Fresh", "Audit.SafeReliefSpeed.Shared"
    };
    private static long routeBufferConsumed;

    private static object VerifyActorCollectionBatch(IReadOnlyList<CharacterActor> actors)
    {
        var input = actors.Concat(actors.Reverse()).Concat(new CharacterActor[] { null }).ToArray();
        var expected = Before(input);
        var actual = CharacterActorCollection.DistinctByGameObject(input);
        Require(expected.SequenceEqual(actual), "Actual resident identity/order changed.");
        var owned = actual.ToArray();
        input[0] = null;
        Require(owned.SequenceEqual(actual), "Actor collection retained its input buffer.");
        Require(CharacterActorCollection.DistinctByGameObject(null).Count == 0
            && CharacterActorCollection.DistinctByGameObject(Array.Empty<CharacterActor>()).Count == 0,
            "Empty actor collection changed.");
        var first = new GameObject("qa-actor-collection-first");
        var second = new GameObject("qa-actor-collection-second");
        first.SetActive(false);
        second.SetActive(false);
        try
        {
            var derived = first.AddComponent<Customer>();
            var exact = first.AddComponent<CharacterActor>();
            var other = second.AddComponent<CharacterActor>();
            foreach (var sequence in new[] {
                new CharacterActor[] { derived, other, exact, derived, null, exact },
                new CharacterActor[] { exact, other, derived, exact },
                new CharacterActor[] { derived, other, derived } })
                Require(Before(sequence).SequenceEqual(CharacterActorCollection.DistinctByGameObject(sequence)),
                    "Base-component preference or first-object order changed.");
        }
        finally { UnityEngine.Object.DestroyImmediate(first); UnityEngine.Object.DestroyImmediate(second); }
        var pairs = new List<object>();
        for (int warmup = 0; warmup < 3; warmup++) { Sample(false); Sample(true); }
        for (int pair = 0; pair < 6; pair++)
        {
            double oldMs, currentMs;
            if ((pair & 1) == 0) { oldMs = Sample(false); currentMs = Sample(true); }
            else { currentMs = Sample(true); oldMs = Sample(false); }
            pairs.Add(new { oldMs, currentMs, calls = 64 });
        }
        return new { passed = true, residents = actors.Count, controlledSequences = 3,
            detachedResult = true, pairs, allocationMeasured = false,
            scope = "Same resident inputs, original grouping versus single-pass selection; six alternating batches; no whole-FPS claim." };
        double Sample(bool current)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int call = 0; call < 64; call++)
                routeBufferConsumed += (current ? CharacterActorCollection.DistinctByGameObject(input) : Before(input)).Count;
            return (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000d / System.Diagnostics.Stopwatch.Frequency;
        }
        static IReadOnlyList<CharacterActor> Before(IEnumerable<CharacterActor> source) => source
            .Where(actor => actor != null).GroupBy(actor => actor.gameObject)
            .Select(group => group.FirstOrDefault(actor => actor.GetType() == typeof(CharacterActor)) ?? group.First())
            .ToArray();
    }

    private static object VerifyWorldMembershipBatch(IObjectResolver services)
    {
        var world = services.Resolve<ICharacterConsumablesWorldPort>();
        var membership = world as ICharacterConsumablesWorldMembershipQuery
            ?? throw new InvalidOperationException("Actual consumables world does not expose fresh membership.");
        var characters = new HashSet<CharacterId> { new("character:qa:stale-membership") };
        var facilities = new HashSet<BuildingInstanceId> { new("building:qa:stale-membership") };
        membership.CopyMembershipTo(characters, facilities);
        Require(characters.SetEquals(world.CharacterIds.Where(id => id.IsValid))
            && facilities.SetEquals(world.FacilityIds.Where(id => id.IsValid)),
            "Bulk membership changed actual actor/facility membership or retained caller scratch IDs.");
        var pairs = new List<object>();
        long observedCount = 0;
        for (int warmup = 0; warmup < 3; warmup++) { Sample(false); Sample(true); }
        for (int pair = 0; pair < 6; pair++)
        {
            double oldMs, bulkMs;
            if ((pair & 1) == 0) { oldMs = Sample(false); bulkMs = Sample(true); }
            else { bulkMs = Sample(true); oldMs = Sample(false); }
            pairs.Add(new { oldMs, bulkMs, calls = 16 });
        }
        return new { passed = true, characters = characters.Count, facilities = facilities.Count,
            callerScratchCleared = true, observedCount, pairs, allocationMeasured = false,
            scope = "Fresh current-world membership versus original sorted-ID/HashSet reads, six alternating batches in the same paused world; no cross-call cache or whole-FPS assertion." };
        double Sample(bool bulk)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int repeat = 0; repeat < 16; repeat++)
            {
                if (bulk)
                {
                    membership.CopyMembershipTo(characters, facilities);
                    observedCount += characters.Count + facilities.Count;
                }
                else
                {
                    var oldCharacters = world.CharacterIds.Where(id => id.IsValid).ToHashSet();
                    var oldFacilities = world.FacilityIds.Where(id => id.IsValid).ToHashSet();
                    observedCount += oldCharacters.Count + oldFacilities.Count;
                }
            }
            return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency;
        }
    }

    internal static void VerifyAcquiredTraitSaveValidation(IObjectResolver services, string output)
    {
        using var pause = services.Resolve<IGameSpeedController>().AcquirePause();
        Require(services.Resolve<IGridSystemProvider>().TryGetGrid(out Grid grid), "Character save check requires the actual grid.");
        string result = AcquiredTraitEffectValidationDebugScenarios.VerifyWorldSaveValidationForBatch(
            services.Resolve<ICharacterWorldSaveService>(), grid);
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "acquired-trait-save-validation.txt"), result);
        Debug.Log(result);
    }

    internal static IEnumerator Run(IObjectResolver services, string output,
        Func<string, double, IEnumerator> capture, Func<string, IEnumerator> captureRaw)
    {
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPOSURE_VALUES_REGRESSION") == "1")
            System.IO.File.WriteAllText(System.IO.Path.Combine(output, "research-effect-sources.json"),
                JsonConvert.SerializeObject(new { researchCompletionCases = ExposureReadContinuationVerifier.VerifyResearchSourcePreparation(services),
                    scope = "Completed research effect selection/filter/order and runtime-state replacement; existing reference comparison." }, Formatting.Indented));
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DISEASE_TERMINAL_CHECK") == "1")
            Debug.Log(DiseaseAnatomyBurdenProjectionDebugScenarios.VerifyTerminalActorForBatch());
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_ACTIVE_READ_CHECK") == "1")
        {
            Require(CharacterProgressionDebugScenarios.RunAcquiredTraitMilestoneLifecycleScenario(),
                "Active trait read3/8/20 lifecycle regression failed.");
            Debug.Log("ACTIVE_TRAIT_GROWTH_PASS; milestones=3/8/20; values/order/snapshot-isolation=true");
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PHYSICS_CALLBACK_POLICY_CHECK") == "1")
            CharacterPhysicsCallbackPolicyDebugScenarios.VerifyForBatch();
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_ROUTE_LOOKUP_CHECK") == "1")
        {
            FacilityOutputExactRouteDebugScenarios.VerifyPendingLookupForBatch();
            Debug.Log(PreparedOutputHaulPlannerGateDebugScenarios.VerifyRouteSelectionForBatch());
            Debug.Log(HaulPlanConstructionSafetyDebugScenarios.VerifySelectionForBatch());
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STAFF_COMMAND_ROLLBACK_CHECK") == "1")
        {
            StaffDiscontentDebugScenarios.RunBatch();
            Require(StaffRebellionResponseDebugScenarios.RunAll(true), "Staff response regression failed.");
            Debug.Log("STAFF_COMMAND_ROLLBACK_PASS; newAndExistingRecord=true; unrelatedStaffAndPsychosocial=true; departureLifecycle=true; responseMood=true; saveAndPendingDelivery=true");
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_NEGATIVE_SCAN_CHECK") == "1")
        {
            Require(CharacterProgressionDebugScenarios.RunAcquiredTraitAutomaticProducerResumeScenario(),
                "Trait automatic producer and persisted selection recovery failed.");
            CharacterProgressionDebugScenarios.VerifyStaleTraitEvidenceForBatch();
            Debug.Log("TRAIT_NEGATIVE_SCAN_PASS; automaticProducerSavedSelection=true; nativeEvidenceInvalidationAndCallback=true");
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_AMBITION_TRANSITION_CHECK") == "1")
        {
            CharacterAmbitionTransitionOutcomeDebugScenarios.RunOrThrow();
            Debug.Log("AMBITION_TRANSITION_PASS; activationDeadlineRollbackRecovery=true; unrelatedResidentPreserved=true; detachedPending=true");
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_COHORT_CHECK") == "1")
        {
            SurvivalMealMissedObserverDebugScenarios.RunPopulationForBatch();
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_COHORT_ONLY") == "1") yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EVIDENCE_DEPENDENCY_CHECK") == "1")
        {
            GameplayOutcomeLedgerDebugScenarios.VerifyEvidenceReadStampDependenciesForBatch();
            CharacterProgressionDebugScenarios.VerifyStaleTraitEvidenceForBatch();
            Debug.Log("EVIDENCE_DEPENDENCY_MEMO_PASS; nativeUnrelatedReuse/relatedInvalidation/unversioned/ownerRestoreCalendarCallback=true");
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_PREPARED_BUDGET_CHECK") == "1")
        {
            GameplayOutcomeLedgerDebugScenarios.VerifyTraitPreparedBudgetForBatch();
            Debug.Log("TRAIT_PREPARED_BUDGET_PASS; mixedLocalExact/overlap/compacted/frozenJson/tamper/restore=true");
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_PREPARED_CONTEXT_CHECK") == "1")
            CharacterProgressionDebugScenarios.RunFrozenTraitModuleEvidenceBatch();
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_OBSERVATION_QUEUE_CHECK") == "1")
        {
            Debug.Log(CharacterProgressionDebugScenarios.VerifyTraitObservationFairnessForBatch());
            Debug.Log(CharacterProgressionDebugScenarios.VerifyTraitDispatchOrderForBatch());
            Debug.Log(CharacterProgressionDebugScenarios.VerifyQueuedTraitDispatchEvidenceForBatch());
            CharacterProgressionDebugScenarios.VerifyStaleTraitEvidenceForBatch();
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EVIDENCE_HASH_STREAM_CHECK") == "1")
            GameplayOutcomeLedgerDebugScenarios.VerifyEvidenceBindingHashForBatch();
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_EVIDENCE_REVISION_CHECK") == "1")
        {
            CharacterProgressionDebugScenarios.VerifyStaleTraitEvidenceForBatch();
            Debug.Log("TRAIT_EVIDENCE_REVISION_PASS; append20NativeRechecks=0; externalQueryRechecks=20; ownerRestoreCalendarPinCallback=true");
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ENVIRONMENT_VISUAL_CHECK") == "1")
            Wim004LightAdaptationRuntimeDebugScenarios.RunVisualRiskForBatch(services, output);
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REST_NO_CHANGE_CHECK") == "1")
            MigratedProducerCharacterSurvivalEntryE2EDebugScenarios.RunRestRecoveryForBatch();
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONTENT_POPULATION_EVIDENCE_CHECK") == "1")
            V20ContentResolutionRecoveryDebugScenarios.VerifyPopulationApplicationEvidenceForBatch();
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FESTIVAL_ANNOUNCEMENT_CHECK") == "1")
            VerifyFestivalAnnouncementPrefilter(services.Resolve<IGameCalendar>());
        Action scopedQueryProbe = null;
        bool measureReadValidation = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROUTE_READ_VALIDATION_CHECK") == "1";
        if (measureReadValidation || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROUTE_QUERY_CHECK") == "1")
        {
            Require(measureReadValidation || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_APPROACH_CHECK") == "1",
                "Scoped query capture requires the existing operational raw-probe marker.");
            ProductionPreparedOutputRoutingAuthorityDebugScenarios.RunAll();
            ProductionPreparedOutputExactRouteLifecycleDebugScenarios.RunAll();
            scopedQueryProbe = ProductionPreparedOutputRoutingAuthorityDebugScenarios.VerifyScopedOperationQueries(measureReadValidation);
        }
        BranchedProductionNetworkDebugScenarios.RunR28ForAutomation();
        ExactWarehouseHaulAdmissionJoinDebugScenarios.RunAdmissionServiceForBatch();
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WAREHOUSE_DEPOSIT_CHECK") == "1")
            HaulPlanConstructionSafetyDebugScenarios.RunWarehouseDepositStockFreshnessForBatch(output);
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_SURVIVAL_RESERVE_CHECK") == "1")
            HaulPlanConstructionSafetyDebugScenarios.RunSurvivalTransitReserveForBatch();
        V27CharacterPerformanceDebugScenarios.RunNegativeMoodDurationCapacityAudit();
        CharacterAiPriorityCornerCaseDebugScenarios.RunWorkSelectionForBatch();
        CharacterConsumablesInputOwnerDebugScenarios.RunAll();
        Debug.Log("CHARACTER_CONSUMABLES_INPUT_OWNER_PASS");
        Wim004LightAdaptationRuntimeDebugScenarios.RunRouteProjectionForBatch(services);
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EFFECT_VALUE_CHECK") == "1")
            Debug.Log("EFFECT_VALUE_PROJECTION=PASS; "
                + GameplayEffectEmptyProjectionVerifier.Verify(measureBenchmarks: false)
                    .ToString(Formatting.None));
        RouteBufferProbe = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EFFECT_CONDITIONS_CHECK") == "1"
            ? VerifyEffectConditionConstruction() : null;
        Action releaseBusyProbe = null;
        bool operationalCompleted = false;
        bool presentationChecked = false;
        IEnumerator CaptureOperational(string id, double seconds)
        {
            // Work is selected by AI during the scenario warmup, after setup.
            if (!presentationChecked && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONSUMER_READ_BATCH_CHECK") == "1")
            {
                string presentation = SingleSpritePresentationPlayModeVerifier.VerifyScreenLodForBatch(services);
                System.IO.File.WriteAllText(System.IO.Path.Combine(output, "consumer-read-presentation-regression.txt"), presentation);
                Debug.Log("CONSUMER_READ_PRESENTATION_BATCH_PASS; facility/activation/nameplate/screen-LOD");
                presentationChecked = true;
            }
            return capture(id, seconds);
        }
        try
        {
        yield return OperationalPopulationPerformanceScenario.Run(services, output, CaptureOperational, captureRaw,
            (grid, actors) => {
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONSUMER_READ_BATCH_CHECK") == "1")
                {
                    Require(FacilityEvolutionActivationProjectionDebugScenarios.RunAll(), "Facility activation regression failed.");
                    ProductionEconomyDebugScenarios.RunFacilityLookupBoundariesForBatch();
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WAREHOUSE_GROUPED_READ_CHECK") == "1")
                {
                    var report = ConsumableSnapshotOptimizationVerifier.VerifyWarehouseCategoryProjection(
                        (SurvivalFoodRuntime)services.Resolve<ISurvivalFoodQuery>(),
                        services.Resolve<ICharacterAiWorldRegistry>(), groupWarehouses: true);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "warehouse-grouped-read-regression.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("WAREHOUSE_GROUPED_READ_REGRESSION_PASS; actual survival aggregation and quantity/custody/failure boundaries");
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MOVEMENT_SHARED_READ_BATCH_CHECK") == "1")
                {
                    var report = new {
                        sharedRead = MovementCapacityReuseVerifier.VerifySynchronousReadSharing(services, actors),
                        movement = MovementCapacityReuseVerifier.Verify(services, actors),
                        work = MovementCapacityReuseVerifier.VerifyWork(services, actors),
                        anatomyCost = CapacityMaterializationVerifier.VerifyAnatomyReductionCost(services, actors)
                    };
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "movement-shared-read-batch-regression.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("MOVEMENT_SHARED_READ_BATCH_REGRESSION_PASS; movement/work/synchronous-read/anatomy-cost");
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ANATOMY_COLLECTION_BATCH_CHECK") == "1")
                {
                    CapacityMaterializationVerifier.CreateAnatomyScalarProbe(services, actors, out var scalarReport);
                    var report = new {
                        actors = VerifyActorCollectionBatch(actors),
                        anatomy = System.IO.File.ReadAllText(System.IO.Path.Combine(output, "anatomy-projection-preflight.txt")),
                        normalization = CharacterAnatomyNormalizationVerifier.Verify(),
                        scalar = scalarReport,
                        persistence = SurvivalDebugScenarios.RunPersistentActorCaptureClosureFocused()
                    };
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "anatomy-collection-batch-regression.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("ANATOMY_COLLECTION_BATCH_REGRESSION_PASS; collection/full14/scalar/normalization/restore");
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_QUERY_BATCH_CHECK") == "1")
                {
                    var report = new {
                        pathSearch = GridPathCacheAccountingVerifier.VerifySearchAllocationChanges(),
                        doors = GridPathCacheAccountingVerifier.VerifyDoorPolicyQueries(services.Resolve<IBuildingWorldQuery>()),
                        memberships = VerifyWorldMembershipBatch(services),
                        persistence = SurvivalDebugScenarios.RunPersistentActorCaptureClosureFocused(),
                        fluid = JsonConvert.DeserializeObject(FluidFacilityInputOwnerDebugContract.VerifyOwnerScopedManualQuery())
                    };
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "world-query-batch-regression.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("WORLD_QUERY_BATCH_REGRESSION_PASS; grid/doors/membership/staged-restore/fluid");
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PROJECTION_BATCH_CHECK") == "1")
                {
                    var scope = UnityEngine.Object.FindAnyObjectByType<DungeonRuntimeLifetimeScope>();
                    var report = new {
                        effectSources = SourceArrayOwnershipVerifier.VerifyIncrementalValues(actors,
                            services.Resolve<CharacterDerivedStatsSnapshotProjector>()),
                        anatomyNormalization = CharacterAnatomyNormalizationVerifier.Verify(),
                        numericCapacities = MovementCapacityReuseVerifier.VerifyNumericCapacityRead(services, actors),
                        apparel = ApparelPolicyItemReadVerifier.VerifyActual(scope, actors)
                    };
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "projection-batch-regression.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("PROJECTION_BATCH_REGRESSION_PASS; source/numeric/anatomy/apparel");
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONSUMABLE_READ_REGRESSION") == "1")
                {
                    string report = ConsumableSnapshotOptimizationVerifier.VerifySurvivalReads(
                        (SurvivalFoodRuntime)services.Resolve<ISurvivalFoodQuery>(),
                        services.Resolve<IWorldItemStackRuntime>(), services.Resolve<IItemDefinitionCatalog>(),
                        services.Resolve<IWildlifeSpeciesCatalogProvider>());
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "survival-food-read-batch.txt"), report);
                    Debug.Log(report);
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SINGLE_CAPACITY_REGRESSION") == "1")
                {
                    PerformanceReadBatchDebugScenarios.VerifyForBatch();
                    var report = PerformanceValueQueryOptimizationVerifier.VerifySingleValues(services, actors);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "single-capacity-comparison.json"),
                        report.ToString(Formatting.Indented));
                    Debug.Log("SINGLE_CAPACITY_REGRESSION=PASS");
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_TRAVEL_RESERVATION_CHECK") == "1")
                {
                    var report = VerifyWaterTravelReservations(services, grid, actors);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "water-travel-reservation.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("WATER_TRAVEL_RESERVATION=PASS");
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_AUTHORITY_OWNER_CACHE_CHECK") == "1")
                {
                    var report = FacilityBufferMassAdmissionDebugScenarios.VerifyOwnerAuthorityReuseForBatch(
                        services.Resolve<IFacilityBufferDestinationClaimAuthorityQuery>(),
                        services.Resolve<IFacilityBufferMassCapacityAuthorityQuery>());
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "owner-authority-reuse.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("OWNER_AUTHORITY_REUSE=PASS");
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONTENT_REQUIREMENT_SELECTION_CHECK") == "1")
                    VerifyContentRequirementSelection(services, actors);
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_WAKE_CHECK") == "1")
                    RouteBufferProbe += CreateHaulWakeProbe(services, grid, actors);
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_MOOD_CHECK") == "1")
                    RouteBufferProbe += CharacterMoodPersistenceDebugScenarios.VerifyMealMoodRead(services, actors[0]);
                bool checkImmediateMeal = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_IMMEDIATE_CHECK") == "1";
                if (checkImmediateMeal || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_BUFFER_CHECK") == "1")
                    RouteBufferProbe += CharacterConsumablesEffectPublicationDebugScenarios.VerifyMealBufferAvailability(
                        services.Resolve<ICharacterConsumablesInventoryPort>(), services.Resolve<IBuildingWorldQuery>()
                            .Buildings.Where(building => building?.BuildingData?.id == 1003).ToArray(), checkImmediateMeal);
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FIELD_MEAL_AVAILABILITY_CHECK") == "1")
                    RouteBufferProbe += CharacterConsumablesEffectPublicationDebugScenarios
                        .VerifyFieldMealAvailability(services.Resolve<ICharacterConsumablesInventoryPort>());
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAZARD_REFRESH_CHECK") == "1")
                    VerifyHazardRefresh(services, actors[0]);
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ADULT_TRAVERSAL_CHECK") == "1")
                    VerifyAdultTraversalCost(services, actors[0], output);
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DESTINATION_READ_CHECK") == "1")
                {
                    var planner = (WorldItemHaulPlanningService)services.Resolve<IWorldItemHaulPlanningService>();
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "destination-read.json"),
                        JsonConvert.SerializeObject(planner.VerifyDestinationReadForEditorTest(), Formatting.Indented));
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_LEASE_CHECK") == "1")
                {
                    VerifyRejectedWaterConsumption(services, actors);
                    VerifyWaterProgressLease(services, actors, output);
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_APPROACH_CHECK") == "1")
                {
                    VerifySafeReliefRouteBuffers(services, actors[0], output);
                    VerifyBusyWaterApproaches(services, actors);
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CROSS_FLOOR_WATER_CHECK") == "1")
                    VerifyBusyWaterApproaches(services, actors, verifyCrossFloor: true);
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_BUSY_CHECK") == "1")
                {
                    VerifyBusyWaterApproaches(services, actors);
                    var busy = VerifyBusyWaterApproaches(services, actors, measureBusyOnly: true);
                    RouteBufferProbe += busy.Probe;
                    releaseBusyProbe = busy.Release;
                }
                if (scopedQueryProbe != null) RouteBufferProbe += scopedQueryProbe;
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_CULTURE_CHECK") == "1")
                    RouteBufferProbe += MealCultureQueryVerifier.Verify(services, actors[0], output);
            });
        operationalCompleted = true;
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ACQUIRED_TRAIT_SAVE_CHECK") == "1")
            VerifyAcquiredTraitSaveValidation(services, output);
        }
        finally
        {
            RouteBufferProbe = null;
            releaseBusyProbe?.Invoke();
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_INPUT_OWNER_ORDER_CHECK") == "1")
            {
                try
                {
                    var report = CharacterConsumablesInputOwnerDebugScenarios.VerifyOrderingForBatch(
                        services.Resolve<ICharacterConsumablesInputOwnerDescriptorSource>());
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "input-owner-ordering.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("INPUT_OWNER_ORDERING=PASS");
                }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_STACK_READ_CHECK") == "1")
            {
                try
                {
                    var report = CharacterConsumablesEffectPublicationDebugScenarios.VerifyMealStackProjection(
                        services.Resolve<ICharacterConsumablesInventoryPort>());
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "meal-stack-projection.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("MEAL_STACK_PROJECTION=PASS");
                }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_SUPPLY_REQUEST_CHECK") == "1")
            {
                try
                {
                    var report = new { supply = WimWetVenueWaterDebugContract.VerifySupplyRequest(),
                        reservation = WimWetVenueWaterDebugContract.VerifyVisitSupplyReservation(services) };
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "water-supply-request.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("WATER_SUPPLY_REQUEST=PASS");
                }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_APPROACH_CHECK") == "1")
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var planner = (CharacterSafeDrinkPlanner)typeof(CharacterDeprivationRuntime)
                    .GetField("safeDrinkPlanner", flags).GetValue(services.Resolve<ICharacterDeprivationQuery>());
                var owners = (Dictionary<Vector2Int, string>)typeof(CharacterSafeDrinkPlanner)
                    .GetField("approachOwners", flags).GetValue(planner);
                var byActor = (Dictionary<string, Vector2Int>)typeof(CharacterSafeDrinkPlanner)
                    .GetField("approachByActor", flags).GetValue(planner);
                var report = new { approachOwners = owners.Count, actorApproaches = byActor.Count,
                    planner.ApproachReleaseVersion,
                    orphanOwners = owners.Where(pair => !byActor.TryGetValue(pair.Value, out var position)
                        || position != pair.Key).Select(pair => new { position = pair.Key, actor = pair.Value }).ToArray(),
                    orphanActors = byActor.Where(pair => !owners.TryGetValue(pair.Value, out var owner)
                        || owner != pair.Key).Select(pair => new { actor = pair.Key, position = pair.Value }).ToArray(),
                    scope = "One final read of the production planner maps; does not diagnose actor liveness or mutate leases." };
                System.IO.File.WriteAllText(System.IO.Path.Combine(output, "water-approach-ownership.json"),
                    JsonConvert.SerializeObject(report, Formatting.Indented));
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_DELIVERY_FAIRNESS_CHECK") == "1")
            {
                try
                {
                    var report = CharacterConsumablesEffectPublicationDebugScenarios.VerifyMealDeliveryProbeFairness();
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "meal-delivery-fairness.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_QUANTIZED_GLOBAL_SIGNALS_CHECK") == "1")
            {
                try
                {
                    var report = CharacterAiNaturalnessDebugScenarios.VerifyQuantizedGlobalSignalsOnWorld(services);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "quantized-global-signals.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAPACITY_TARGET_BATCH_CHECK") == "1")
            {
                try
                {
                    var actors = services.Resolve<ICharacterAiWorldRegistry>().Characters.ToArray();
                    var report = MovementCapacityReuseVerifier.VerifyNumericTargetBatch(services, actors);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "capacity-target-batch.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                    Debug.Log("CAPACITY_TARGET_BATCH=PASS");
                }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MOVEMENT_CAPACITY_SHARED_CHECK") == "1")
            {
                try
                {
                    var actors = services.Resolve<ICharacterAiWorldRegistry>().Characters.ToArray();
                    var numeric = MovementCapacityReuseVerifier.VerifyNumericCapacityRead(services, actors);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "movement-numeric-capacities.json"),
                        JsonConvert.SerializeObject(numeric, Formatting.Indented));
                    var report = MovementCapacityReuseVerifier.VerifyFacadeCapacityReuse(services, actors);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "movement-facade-capacities.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STOCK_CATEGORY_QUERY_CHECK") == "1")
            {
                try { VerifyStockCategoryProjection(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_AUTO_SUBSTANCE_QUERY_CHECK") == "1")
            {
                try
                {
                    var actorIds = services.Resolve<ICharacterAiWorldRegistry>().Characters
                        .Where(actor => actor != null).Take(8).Select(CharacterPersistentIdentity.Require).ToArray();
                    var report = CharacterConsumablesEffectPublicationDebugScenarios.VerifyAutomaticSubstanceAvailability(
                        services.Resolve<ICharacterConsumablesInventoryPort>(), actorIds);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(output, "automatic-substance-query.json"),
                        JsonConvert.SerializeObject(report, Formatting.Indented));
                }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EVIDENCE_SALIENCE_CHECK") == "1")
            {
                try { GameplayModuleOwnerEligibilityDebugScenarios.RunSkillEvidenceSalienceBoundariesForBatch(
                    System.IO.Path.Combine(output, "evidence-salience-boundaries")); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WAREHOUSE_ROUTE_REUSE_CHECK") == "1")
            {
                try { VerifyWarehouseRouteReuse(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRODUCTION_WAITING_LOOKUP_CHECK") == "1")
            {
                try { VerifyProductionWaitingLookup(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRODUCTION_FACILITY_LOOKUP_CHECK") == "1")
            {
                try { VerifyProductionFacilityLookup(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROUTINE_COMPLETION_CHECK") == "1")
            {
                try { CharacterAiNaturalnessDebugScenarios.RunRoutineNeedRecoveryFromCommandLine(); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_DESCRIPTOR_READ_CHECK") == "1")
            {
                try { CharacterProgressionDebugScenarios.RunDescriptorReuseForBatch(output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROOM_ACTIVATION_READ_CHECK") == "1")
            {
                try { VerifyRoomActivationRead(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EQUIPMENT_EVOLUTION_READ_CHECK") == "1")
            {
                try { VerifyEquipmentEvolutionRead(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EVOLUTION_NARRATIVE_READ_CHECK") == "1")
            {
                try { VerifyEvolutionNarrativeRead(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CURSOR_ID_READ_CHECK") == "1")
            {
                try { VerifyCursorIdRead(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_FACILITY_QUERY_CHECK") == "1")
            {
                try { VerifyMealFacilityQuery(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_ACTIVE_READ_CHECK") == "1")
            {
                try { VerifyActiveTraitRead(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_IMMEDIATE_CARE_CHECK") == "1")
            {
                try { VerifyImmediateCareReadiness(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FORCED_WAKE_CHECK") == "1")
            {
                try { VerifyForcedHaulWake(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKFORCE_PENDING_WAKE_CHECK") == "1")
            {
                try { VerifyWorkforcePendingWake(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    Debug.LogException(exception);
                }
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_ROUTE_LOOKUP_MEASURE") == "1")
            {
                try { MeasurePendingRouteLookup(services, output); }
                catch (Exception exception)
                {
                    if (operationalCompleted) throw;
                    // The operational iterator already paused and failed. Keep
                    // that primary failure if this read-only diagnostic also fails.
                    Debug.LogException(exception);
                }
            }
        }
    }

    private sealed class CaptureOnlyRouteQuery : IFacilityOutputExactRouteOutboxQuery
    {
        private readonly IFacilityOutputExactRouteOutboxQuery owner;
        internal CaptureOnlyRouteQuery(IFacilityOutputExactRouteOutboxQuery owner) => this.owner = owner;
        public IReadOnlyList<FacilityOutputExactRoutePendingSnapshot> CapturePendingRoutes() =>
            owner.CapturePendingRoutes();
    }

    private static void VerifyEquipmentEvolutionRead(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused,
            "Equipment evolution comparison requires the measured world to be paused.");
        var equipment = services.Resolve<ICombatEquipmentRuntime>();
        var controlled = new[] {
            new CombatEquipmentInstance { instanceId = "equipment:qa:narrative", evolution = new() {
                narrativeRequests = new() {
                    new() { requestKey = "qa:equipment:pending-b", evidenceIds = new() { "fact:b", "fact:a" } },
                    new() { requestKey = "qa:equipment:complete", completed = true },
                    new() { requestKey = "qa:equipment:pending-a", evidenceIds = new() { "fact:c" } },
                    new() { requestKey = "qa:equipment:cancel", cancelled = true } } } },
            new CombatEquipmentInstance { instanceId = "equipment:qa:pending", evolution = new() {
                presentationRequests = new() { new() { presentationId = "qa:present:pending",
                    state = EquipmentEvolutionPresentationState.PresentationPending, evidenceIds = new() { "fact:p" } } } } },
            new CombatEquipmentInstance { instanceId = "equipment:qa:module", evolution = new() {
                presentationRequests = new() { new() { presentationId = "qa:present:module",
                    state = EquipmentEvolutionPresentationState.ModuleSelectionPending } } } },
            new CombatEquipmentInstance { instanceId = "equipment:qa:terminal", evolution = new() {
                presentationRequests = new() {
                    new() { presentationId = "qa:present:ready", state = EquipmentEvolutionPresentationState.Ready },
                    new() { presentationId = "qa:present:retry", state = EquipmentEvolutionPresentationState.AwaitingNarrativeRetry } } } }
        };
        bool PendingPresentation(CombatEquipmentInstance instance) => instance?.evolution?.presentationRequests?
            .Any(request => request != null && (request.state is EquipmentEvolutionPresentationState.PresentationPending
                or EquipmentEvolutionPresentationState.ModuleSelectionPending)) == true;
        (string[] Keys, List<EvolutionNarrativeRequestSnapshot> Pending, CombatEquipmentInstance[] Candidates) Read(bool narrow, bool fixture)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var pending = new List<EvolutionNarrativeRequestSnapshot>();
            IEnumerable<CombatEquipmentInstance> Full() => fixture
                ? controlled.Select(value => value.Clone()).ToArray() : equipment.Instances;
            IEnumerable<CombatEquipmentInstance> candidates;
            if (narrow)
            {
                if (fixture) CombatEquipmentEvolutionRequestRead.Collect(controlled, keys, pending);
                else equipment.CollectEvolutionNarrativeRequests(keys, pending);
                candidates = fixture ? CombatEquipmentEvolutionRequestRead.CapturePendingPresentations(controlled)
                    : equipment.CapturePendingEvolutionPresentationInstances();
            }
            else
            {
                foreach (var instance in Full())
                {
                    foreach (var request in instance?.evolution?.narrativeRequests ?? Enumerable.Empty<EvolutionNarrativeRequestSnapshot>())
                    {
                        if (request == null || string.IsNullOrWhiteSpace(request.requestKey)) continue;
                        keys.Add(request.requestKey);
                        if (!request.completed && !request.cancelled) pending.Add(request.Clone());
                    }
                    foreach (var request in instance?.evolution?.presentationRequests ?? Enumerable.Empty<EquipmentEvolutionPresentationRequest>())
                        if (request != null && !string.IsNullOrWhiteSpace(request.presentationId)) keys.Add(request.presentationId);
                }
                candidates = Full().Where(value => value?.evolution != null)
                    .OrderBy(value => value.instanceId, StringComparer.Ordinal).Where(PendingPresentation);
            }
            return (keys.OrderBy(value => value, StringComparer.Ordinal).ToArray(), pending,
                candidates.OrderBy(value => value.instanceId, StringComparer.Ordinal).ToArray());
        }
        string Snapshot(bool narrow, bool fixture)
        {
            var value = Read(narrow, fixture);
            return JsonConvert.SerializeObject(new { value.Keys, value.Pending, value.Candidates });
        }
        string controlledExpected = Snapshot(false, true);
        var control = Read(true, true);
        Require(control.Keys.Length == 8 && control.Pending.Count == 2 && control.Candidates.Length == 2
                && controlledExpected == Snapshot(true, true),
            "Equipment request keys/pending values/presentation states or order changed.");
        control.Pending[0].evidenceIds.Clear();
        control.Candidates[0].evolution.presentationRequests[0].presentationId = "external-mutation";
        Require(controlledExpected == Snapshot(true, true), "Equipment request read aliases its owner data.");
        string expected = Snapshot(false, false);
        Require(expected == Snapshot(true, false), "Actual equipment request read differs.");
        bool allocationMeasured = ThreadAllocationCounter.IsSupported;
        long calibration = ThreadAllocationCounter.CalibrationDelta;
        long consumed = 0;
        (double Ms, long Bytes) Measure(bool narrow)
        {
            long before = ThreadAllocationCounter.Read();
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            var value = Read(narrow, false); consumed += value.Keys.Length + value.Pending.Count + value.Candidates.Length;
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            return (ms, ThreadAllocationCounter.ReadDelta(before));
        }
        Measure(false); Measure(true);
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            (double Ms, long Bytes) full, narrow;
            if ((pair & 1) == 0) { full = Measure(false); narrow = Measure(true); }
            else { narrow = Measure(true); full = Measure(false); }
            pairs.Add(new { fullMs = full.Ms, narrowMs = narrow.Ms, fullBytes = full.Bytes, narrowBytes = narrow.Bytes });
        }
        Require(expected == Snapshot(true, false), "Equipment read comparison changed results.");
        var final = Read(true, false);
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "equipment-evolution-read.json"),
            JsonConvert.SerializeObject(new { passed = true, controlledKeys = 8, controlledPending = 2,
                controlledPresentationCandidates = 2, controlledSnapshotIsolation = true,
                actualEquipment = equipment.Instances.Count, actualKeys = final.Keys.Length,
                actualPending = final.Pending.Count, actualCandidates = final.Candidates.Length,
                implementation = equipment.GetType().FullName, allocationMeasured, calibration, pairs, consumed,
                scope = "Paused actual equipment; old2 full snapshots vs owner request collection + pending-presentation snapshots. Parent/dispatch/retry logic unchanged and excluded from timing." }, Formatting.Indented));
        Debug.Log("EQUIPMENT_EVOLUTION_READ_PASS; keys/pending/presentation-states/order/isolation=true; actual-owner=true; pairedSamples=8");
    }

    private delegate bool SharedWarehouseRouteCost(Grid grid, Vector2Int origin, BuildableObject warehouse,
        ref GridPathSearchResult[] paths, out int cost);
    private delegate bool WarehouseDeliveryCell(Grid grid, BuildableObject warehouse, out Vector2Int cell);

    private static void VerifyWarehouseRouteReuse(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused, "Warehouse route comparison requires a paused world.");
        Require(services.Resolve<IGridSystemProvider>().TryGetGrid(out Grid grid), "Warehouse route grid missing.");
        VerifyMinimumMoveCostBoundaries();
        typeof(ProductionPreparedOutputDeliveryCoordinatorDebugScenarios)
            .GetMethod("VerifyWarehouseReachabilityUsesActualPath", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
        var warehouses = services.Resolve<IWarehouseWorldQuery>().Warehouses
            .Where(value => value?.Inventory != null && value.HasWarehouseInventory && value.Inventory.HasMassCapacityAuthority)
            .OfType<BuildableObject>().Where(value => !value.isDestroy).ToArray();
        var origins = services.Resolve<IProductionAssemblyBridge>().Facilities
            .Where(facility => facility != null && !facility.IsDestroyed).Select(facility => facility.Position).Distinct().Take(2).ToArray();
        Require(warehouses.Length > 1 && origins.Length > 0, "Actual warehouse selection inputs missing.");
        var type = typeof(ProductionPreparedOutputDeliveryCoordinator);
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var shared = (SharedWarehouseRouteCost)type.GetMethod("TryGetWarehouseRouteCost", flags, null,
            new[] { typeof(Grid), typeof(Vector2Int), typeof(BuildableObject), typeof(GridPathSearchResult[]).MakeByRefType(), typeof(int).MakeByRefType() }, null)
            .CreateDelegate(typeof(SharedWarehouseRouteCost));
        var delivery = (WarehouseDeliveryCell)type.GetMethod("TryResolveWarehouseDeliveryCell", flags)
            .CreateDelegate(typeof(WarehouseDeliveryCell));
        int[] Scalar(Vector2Int origin)
        {
            var targets = new Vector2Int[warehouses.Length];
            for (int i = 0; i < targets.Length; i++)
                targets[i] = delivery(grid, warehouses[i], out var cell) ? cell : new Vector2Int(-1, -1);
            return grid.GetMinimumMoveCosts(new[] { origin, origin + Vector2Int.left, origin + Vector2Int.right }, targets);
        }
        int reachableQueries = 0;
        foreach (var origin in origins)
        {
            GridPathSearchResult[] paths = null;
            var costs = Scalar(origin);
            for (int i = 0; i < warehouses.Length; i++)
            {
                bool before = shared(grid, origin, warehouses[i], ref paths, out int beforeCost);
                Require(before == (costs[i] != int.MaxValue) && beforeCost == costs[i],
                    "Scalar warehouse search changed reachability or minimum cost.");
                if (before) reachableQueries++;
            }
        }
        Require(reachableQueries > 0, "No actual reachable warehouse query was compared.");
        long counterDelta = CalibrateAllocationCounter();
        bool counterSupported = counterDelta >= 4096;
        long consumed = 0;
        (double Ms, long AllocatedBytes) Measure(bool scalar)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var origin in origins)
            {
                if (scalar)
                {
                    foreach (int cost in Scalar(origin)) consumed += cost == int.MaxValue ? -1 : cost;
                }
                else
                {
                    GridPathSearchResult[] paths = null;
                    foreach (var warehouse in warehouses)
                        consumed += shared(grid, origin, warehouse, ref paths, out int cost) ? cost : -1;
                }
            }
            double elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            return (elapsed, GC.GetAllocatedBytesForCurrentThread() - allocated);
        }
        Measure(false); Measure(true);
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            (double Ms, long AllocatedBytes) sharedResult, scalarResult;
            if ((pair & 1) == 0) { sharedResult = Measure(false); scalarResult = Measure(true); }
            else { scalarResult = Measure(true); sharedResult = Measure(false); }
            pairs.Add(new { sharedMs = sharedResult.Ms, scalarMs = scalarResult.Ms,
                sharedAllocatedBytes = counterSupported ? (long?)sharedResult.AllocatedBytes : null,
                scalarAllocatedBytes = counterSupported ? (long?)scalarResult.AllocatedBytes : null });
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "warehouse-route-reuse.json"),
            JsonConvert.SerializeObject(new { passed = true, mode = "multi-source-scalar-vs-shared-full",
                grid.width, grid.height, actualWarehouses = warehouses.Length, origins,
                reachableQueries, queryCount = warehouses.Length * origins.Length, pairs, consumed,
                pathConstructionIncluded = true, deliveryCellResolutionIncluded = true,
                calibrationPayloadBytes = 4096, counterDelta, allocationMeasured = counterSupported,
                scope = "Paused actual route cost query. Includes delivery-cell resolution, input/result construction and current-thread managed allocations. No admission, delivery, full Tick, native memory or rendered FPS claim." }, Formatting.Indented));
        Debug.Log("WAREHOUSE_ROUTE_REUSE=PASS; scalar multi-source; blocked/terrain/directed stairs/fresh query; actual minimum costs and managed allocations");
    }

    private static long CalibrateAllocationCounter()
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var payload = new byte[4096];
        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(payload);
        return delta;
    }

    private static void VerifyStockCategoryProjection(IObjectResolver services, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        int fallbackCases = ConsumableSnapshotOptimizationVerifier.VerifyStockCategoryFallback();
        var items = services.Resolve<IWorldItemStackRuntime>();
        var catalog = services.Resolve<IDungeonItemCatalogProvider>();
        Require(catalog is IDungeonItemStockCategoryQuery, "Live catalog lacks the category-only query.");
        var query = (WorldItemQueryService)typeof(WorldItemStackRuntime)
            .GetField("itemQueryService", flags).GetValue(items);
        var repository = (WorldItemRepository)typeof(WorldItemQueryService)
            .GetField("repository", flags).GetValue(query);
        var eligible = (Func<WorldItemStackRecord, bool>)typeof(WorldItemQueryService)
            .GetMethod("IsConsumableStock", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate(typeof(Func<WorldItemStackRecord, bool>));
        int definitions = 0;
        foreach (DungeonItemDefinition item in catalog.All)
        {
            Require(catalog.GetDefinition(item.ItemId).StockCategory == catalog.GetStockCategory(item.ItemId),
                "Authored category differs for " + item.ItemId);
            Require(catalog.TryGetStockCategory(item.ItemId, out var category)
                && category == catalog.GetDefinition(item.ItemId).StockCategory,
                "Authored Try category differs for " + item.ItemId);
            definitions++;
        }
        string missing = "item:qa:missing-stock-category";
        string oldFailure = Failure(() => catalog.GetDefinition(missing).StockCategory);
        string newFailure = Failure(() => catalog.GetStockCategory(missing));
        Require(oldFailure != null && oldFailure == newFailure, "Missing definition failure changed.");
        foreach (string id in new[] { missing, "", "   ", null })
            Require(catalog.TryGetDefinition(id, out var definition) == catalog.TryGetStockCategory(id, out var category)
                && category == (definition == null ? default : definition.StockCategory),
                "Try category missing/empty identity handling changed.");
        int nearestComparisons = 0;
        foreach (StockCategory category in Enum.GetValues(typeof(StockCategory)))
            foreach (bool preferStored in new[] { false, true })
                foreach (var origin in new[] { Vector2Int.zero, new Vector2Int(23, 17) })
                {
                    var expectedNearest = repository.Records.Where(record => eligible(record)
                            && catalog.GetDefinition(record.itemId).StockCategory == category)
                        .OrderBy(record => preferStored && record.state == WorldItemStackState.Stored ? 0 : 1)
                        .ThenBy(record => Math.Abs(record.position.x - origin.x) + Math.Abs(record.position.y - origin.y))
                        .FirstOrDefault();
                    bool found = items.TryFindNearestAvailableStock(origin, category, preferStored, out var nearest);
                    Require(found == (expectedNearest != null)
                        && (!found || nearest.StackId == expectedNearest.stackId),
                        "Nearest stock selection/tie order changed.");
                    nearestComparisons++;
                }
        object warehouse = ConsumableSnapshotOptimizationVerifier.VerifyWarehouseCategoryProjection(
            (SurvivalFoodRuntime)services.Resolve<ISurvivalFoodQuery>(), services.Resolve<ICharacterAiWorldRegistry>());
        var before = new List<WorldItemStockCandidate>();
        var after = new List<WorldItemStockCandidate>();
        var categories = new List<object>();
        foreach (StockCategory category in Enum.GetValues(typeof(StockCategory)))
        {
            Reference(category, before);
            items.CopyAvailableStockCandidates(category, after);
            Require(before.SequenceEqual(after), "Stock candidate values/order changed for " + category);
            categories.Add(new { category = category.ToString(), count = after.Count });
        }
        Reference(StockCategory.Water, before);
        WorldItemStockCandidate[] expected = before.ToArray();
        for (int warmup = 0; warmup < 8; warmup++)
        {
            Reference(StockCategory.Water, before);
            items.CopyAvailableStockCandidates(StockCategory.Water, after);
        }
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double oldMs, newMs;
            if ((pair & 1) == 0) { oldMs = Time(false); newMs = Time(true); }
            else { newMs = Time(true); oldMs = Time(false); }
            pairs.Add(new { pair, beforeMs = oldMs, afterMs = newMs });
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "stock-category-query.json"),
            JsonConvert.SerializeObject(new { passed = true, fallbackCases, authoredDefinitions = definitions, nearestComparisons, warehouse,
                missingDefinitionFailurePreserved = true, categories, rawRecords = repository.Records.Count,
                waterCandidates = expected.Length, queriesPerVariant = 30, pairs, allocationMeasured = false,
                scope = "Same paused-world stock query including raw eligibility and candidate construction; original loop binds the unchanged eligibility helper once. No full-frame claim." }, Formatting.Indented));

        void Reference(StockCategory category, List<WorldItemStockCandidate> destination)
        {
            destination.Clear();
            foreach (WorldItemStackRecord candidate in repository.Records)
            {
                if (!eligible(candidate) || catalog.GetDefinition(candidate.itemId).StockCategory != category) continue;
                destination.Add(new WorldItemStockCandidate(candidate.stackId, candidate.position,
                    candidate.state, candidate.quantity));
            }
        }
        double Time(bool narrow)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int repeat = 0; repeat < 30; repeat++)
                if (narrow) items.CopyAvailableStockCandidates(StockCategory.Water, after);
                else Reference(StockCategory.Water, before);
            watch.Stop();
            Require(expected.SequenceEqual(narrow ? after : before), "Measured water candidates changed.");
            return watch.Elapsed.TotalMilliseconds;
        }
        string Failure(Func<StockCategory> read)
        {
            try { read(); return null; }
            catch (Exception exception) { return exception.GetType().FullName + ":" + exception.Message; }
        }
    }

    internal static void RunMinimumMoveCostBoundariesForBatch()
    {
        VerifyMinimumMoveCostBoundaries();
        long counterDelta = CalibrateAllocationCounter();
        Debug.Log("MINIMUM_MOVE_COST_BOUNDARIES=" +
            JsonConvert.SerializeObject(new { passed = true, calibrationPayloadBytes = 4096, counterDelta,
                allocationMeasured = counterDelta >= 4096,
                scope = "Controlled blocked/terrain/directed-stair/fresh scalar query boundaries and current-thread allocation-counter calibration only." }, Formatting.Indented));
    }

    private static void VerifyMinimumMoveCostBoundaries()
    {
        var grid = new Grid(8, 2);
        for (int y = 0; y < grid.height; y++)
            for (int x = 0; x < grid.width; x++)
                grid.SetAreaType(new Vector2Int(x, y), GridCellAreaType.ExteriorPath);
        grid.SetAreaType(new Vector2Int(4, 0), GridCellAreaType.BlockedExterior);
        grid.SetTerrainType(new Vector2Int(3, 0), GridCellTerrainType.ShallowWater);
        grid.GetGridCell(new Vector2Int(2, 0)).SetTraversalLinks(new[] {
            new GridTraversalLink(new Vector2Int(2, 1), null, GridMoveType.Stair) });
        var sources = new[] { new Vector2Int(1, 0), new Vector2Int(2, 0), new Vector2Int(2, 0),
            new Vector2Int(6, 0), new Vector2Int(-1, 0), new Vector2Int(4, 0) };
        var targets = new List<Vector2Int>();
        for (int y = 0; y < grid.height; y++)
            for (int x = 0; x < grid.width; x++) targets.Add(new Vector2Int(x, y));
        targets.Add(new Vector2Int(-1, -1));
        var expected = Enumerable.Repeat(int.MaxValue, targets.Count).ToArray();
        foreach (var source in sources.Where(source => grid.IsValidGridPos(source) && grid.IsWalkable(source)).Distinct())
        {
            var full = grid.SearchPath(source);
            for (int i = 0; i < expected.Length; i++) expected[i] = Math.Min(expected[i], full.GetMoveCostTo(targets[i]));
        }
        Require(expected.SequenceEqual(grid.GetMinimumMoveCosts(sources, targets)),
            "Scalar costs differ from full searches across terrain, stairs or blocked targets.");
        Require(grid.GetMinimumMoveCosts(Array.Empty<Vector2Int>(), targets).All(cost => cost == int.MaxValue),
            "Empty source query produced a reachable cost.");
        Require(grid.GetMinimumMoveCosts(new[] { new Vector2Int(4, 0), new Vector2Int(-1, 0) }, targets)
            .All(cost => cost == int.MaxValue), "Blocked/invalid pickup stands became reachable.");
        Require(grid.GetMinimumMoveCosts(new[] { new Vector2Int(2, 1) }, new[] { new Vector2Int(2, 0) })[0] == int.MaxValue,
            "Scalar costs crossed a one-way stair in reverse.");
        Require(grid.GetMinimumMoveCosts(new[] { new Vector2Int(2, 0) }, new[] { new Vector2Int(3, 0) })[0]
            > DefaultGridTraversalCostPolicy.DryWalkCost, "Scalar query lost terrain cost.");
        var left = new[] { new Vector2Int(1, 0) }; var right = new[] { new Vector2Int(6, 0) };
        Require(grid.GetMinimumMoveCosts(left, right)[0] == int.MaxValue, "Blocked component was reachable.");
        grid.SetAreaType(new Vector2Int(4, 0), GridCellAreaType.ExteriorPath);
        Require(grid.GetMinimumMoveCosts(left, right)[0] != int.MaxValue, "Fresh scalar query retained the old barrier.");
    }

    private static void VerifyProductionWaitingLookup(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused, "Waiting lookup comparison requires a paused world.");
        var dependencies = services.Resolve<IProductionDependencyCatalog>();
        var catalog = services.Resolve<IResourceEconomyContentCatalog>();
        var queries = new List<(IReadOnlyList<ProductionConsumerLink> Links, string[] ConsumerIds)>();
        foreach (var bill in services.Resolve<ProductionAggregateStateStore>().Bills)
            if (bill != null && catalog.TryGetRecipe(bill.recipeId, out var recipe))
                foreach (var item in recipe.Outputs.Where(item => item != null))
                    queries.Add((dependencies.GetConsumers(item.ItemId), bill.routePolicies.Select(policy => policy.consumerId).ToArray()));
        Require(queries.Count > 0 && queries.Sum(query => query.ConsumerIds.Length) > 0, "Actual waiting queries missing.");
        var index = (Func<IReadOnlyList<ProductionConsumerLink>, Dictionary<string, ProductionConsumerLink>>)
            typeof(ProductionDistributionRuntime).GetMethod("IndexConsumerLinks", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(Func<IReadOnlyList<ProductionConsumerLink>, Dictionary<string, ProductionConsumerLink>>));
        var linear = (Func<IReadOnlyList<ProductionConsumerLink>, string, ProductionConsumerLink>)
            typeof(ProductionDistributionRuntime).GetMethod("FindLink", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(Func<IReadOnlyList<ProductionConsumerLink>, string, ProductionConsumerLink>));
        foreach (var query in queries)
        {
            var byId = index(query.Links);
            foreach (string id in query.ConsumerIds)
            {
                var found = id == null ? linear(query.Links, null) : byId.TryGetValue(id, out var value) ? value : null;
                Require(ReferenceEquals(linear(query.Links, id), found), "Waiting consumer lookup changed its selected link.");
            }
        }
        long consumed = 0;
        double Measure(bool indexed)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var query in queries)
            {
                var byId = indexed ? index(query.Links) : null;
                foreach (string id in query.ConsumerIds)
                {
                    var found = !indexed || id == null ? linear(query.Links, id)
                        : byId.TryGetValue(id, out var value) ? value : null;
                    consumed += found?.consumerId?.Length ?? 0;
                }
            }
            return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency;
        }
        Measure(false); Measure(true);
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double linearMs, indexedMs;
            if ((pair & 1) == 0) { linearMs = Measure(false); indexedMs = Measure(true); }
            else { indexedMs = Measure(true); linearMs = Measure(false); }
            pairs.Add(new { linearMs, indexedMs });
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "production-waiting-lookup.json"),
            JsonConvert.SerializeObject(new { passed = true, actualOutputs = queries.Count,
                linkCount = queries.Sum(query => query.Links.Count), lookupCount = queries.Sum(query => query.ConsumerIds.Length),
                pairs, consumed, indexConstructionIncluded = true, allocationMeasured = false,
                scope = "Paused actual output/policy link lookup only. No demand calls, waiting mutation, full Tick or rendered FPS claim." }, Formatting.Indented));
        Debug.Log("PRODUCTION_WAITING_LOOKUP=PASS; actual output/policy references; index construction included");
    }

    private static void VerifyProductionFacilityLookup(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused, "Production lookup comparison requires a paused world.");
        ProductionEconomyDebugScenarios.RunFacilityLookupBoundariesForBatch();
        var bridge = services.Resolve<IProductionAssemblyBridge>();
        var actual = bridge.Facilities.Where(facility => facility != null && !facility.IsDestroyed).ToArray();
        Require(actual.Length > 0, "Actual production facilities missing.");
        var ids = actual.Select(facility => facility.InstanceId).ToArray();
        ProductionFacilityHandle Full(BuildingInstanceId id) => bridge.Facilities.FirstOrDefault(facility =>
            facility != null && !facility.IsDestroyed && facility.InstanceId.Equals(id));
        object Value(ProductionFacilityHandle facility) => facility == null ? null : new {
            facility.InstanceId, facility.Position, facility.IsDestroyed, facility.StockSensorInstallationItemId,
            facility.AllowsOverflowDump, facility.OverflowOffset, facility.DefinitionId, facility.WorkstationTag,
            facility.OutputBufferCycleCapacity, facility.AutomaticQualityScoreCeiling, facility.DisplayName,
            facility.ProcessFluidProfile, facility.WorkstationLaneProfile };
        foreach (var id in ids.Concat(new[] { (BuildingInstanceId)"building:qa:missing-production-lookup" }))
        {
            var before = Full(id); var after = bridge.FindFacility(id);
            Require(JsonConvert.SerializeObject(Value(before)) == JsonConvert.SerializeObject(Value(after))
                && ReferenceEquals(before?.RuntimeObject, after?.RuntimeObject),
                "Actual single facility values/reference differ: " + id.Value);
        }
        long consumed = 0;
        double Measure(bool single)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var id in ids)
            {
                var value = single ? bridge.FindFacility(id) : Full(id);
                Require(value != null, "Measured live production facility missing."); consumed += value.InstanceId.Value.Length;
            }
            return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency;
        }
        Measure(false); Measure(true);
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double fullMs, singleMs;
            if ((pair & 1) == 0) { fullMs = Measure(false); singleMs = Measure(true); }
            else { singleMs = Measure(true); fullMs = Measure(false); }
            pairs.Add(new { fullMs, singleMs });
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "production-facility-lookup.json"),
            JsonConvert.SerializeObject(new { passed = true, actualProductionFacilities = ids.Length,
                actualBuildings = services.Resolve<IBuildingWorldQuery>().Buildings.Count,
                boundaryChecks = "nonproduction/missing/invalid selected authority; existing enumeration/retarget", pairs,
                consumed, allocationMeasured = false,
                scope = "Paused live facility queries: each old query builds all production handles, each new query captures matching live target only. Excludes whole distribution/bill Tick and routing." }, Formatting.Indented));
        Debug.Log($"PRODUCTION_FACILITY_LOOKUP=PASS; actual={ids.Length}; values/reference/capacity profiles/boundaries equal");
    }

    private static void VerifyRoomActivationRead(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused,
            "Room activation comparison requires a paused world.");
        var room = new EvolutionRoomConditionSnapshot(new[] { "Workshop" }, 80f, 70f, 60f, 90f);
        GameObject host = new("Unconditional Room Activation QA");
        try
        {
            var component = host.AddComponent<FacilityEvolutionStateComponent>();
            var state = new FacilityEvolutionState { evolutionNodes = new() {
                new() { nodeId = "always", activationRule = null },
                new() { nodeId = "historical", historical = true, activationRule = new() {
                    kind = EvolutionModuleActivationKind.RoomConditional, minimumCleanliness = 99f } } } };
            component.ReplaceInstanceEvolution(state);
            var expected = component.InstanceEvolution; expected.RebuildRoomActivation(room, 3, 7);
            Require(component.TryRefreshPreparedRoomActivationWithoutSnapshot(3, 7)
                && JsonConvert.SerializeObject(expected) == JsonConvert.SerializeObject(component.InstanceEvolution),
                "Always/history activation values or versions differ without a room.");
            state.evolutionNodes.Add(new() { nodeId = "conditional", activationRule = new() {
                kind = EvolutionModuleActivationKind.RoomConditional,
                requiredRoomTags = new() { "Workshop" }, minimumCleanliness = 50f } });
            component.ReplaceInstanceEvolution(state);
            string before = JsonConvert.SerializeObject(component.InstanceEvolution);
            Require(!component.TryRefreshPreparedRoomActivationWithoutSnapshot(4, 8)
                && before == JsonConvert.SerializeObject(component.InstanceEvolution),
                "Conditional rejection changed activation or committed versions.");
            Require(component.TryRefreshPreparedRoomActivation(room, 4, 8)
                && component.InstanceEvolution.activeNodeIds.Contains("conditional"),
                "A matching real room rule did not activate.");
            var badRoom = new EvolutionRoomConditionSnapshot(Array.Empty<string>(), 0f, 0f, 0f, 0f);
            Require(component.TryRefreshPreparedRoomActivation(badRoom, 5, 9)
                && component.InstanceEvolution.dormantNodeIds.Contains("conditional"),
                "A nonmatching room rule did not become dormant.");
            state.evolutionNodes.Clear(); state.mastery = state.RequiredMastery;
            component.ReplaceInstanceEvolution(state);
            before = JsonConvert.SerializeObject(component.InstanceEvolution);
            Require(!component.TryRefreshPreparedRoomActivationWithoutSnapshot(6, 10)
                && before == JsonConvert.SerializeObject(component.InstanceEvolution),
                "Unprepared narrative/candidate state bypassed preparation or changed versions.");
            Require(FacilityEvolutionActivationProjectionDebugScenarios.RunAll(),
                "Existing activation projection checks failed.");
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }

        var runtime = services.Resolve<IFacilityEvolutionRuntime>() as FacilityInstanceEvolutionRuntime;
        Require(runtime != null, "Actual facility evolution runtime missing.");
        var buildRoom = (Func<BuildableObject, EvolutionRoomConditionSnapshot>)
            typeof(FacilityInstanceEvolutionRuntime).GetMethod("BuildRoomSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Func<BuildableObject, EvolutionRoomConditionSnapshot>), runtime);
        var entries = new List<(BuildableObject Building, FacilityEvolutionStateComponent Component, FacilityEvolutionState State)>();
        foreach (var building in services.Resolve<IBuildingWorldQuery>().Buildings)
        {
            if (building == null || building.isDestroy) continue;
            var component = building.GetComponent<FacilityEvolutionStateComponent>();
            if (component != null && component.IsEvolutionPreparationComplete)
                entries.Add((building, component, component.InstanceEvolution));
        }
        int Read(bool narrow)
        {
            int skipped = 0;
            foreach (var entry in entries)
            {
                int gridVersion = entry.State.roomStructureVersion, facilityVersion = entry.State.facilityStateVersion;
                if (narrow && entry.Component.TryRefreshPreparedRoomActivationWithoutSnapshot(gridVersion, facilityVersion))
                { skipped++; continue; }
                Require(entry.Component.TryRefreshPreparedRoomActivation(buildRoom(entry.Building), gridVersion, facilityVersion),
                    "Prepared activation branch became unprepared while paused.");
            }
            return skipped;
        }
        string Snapshot() => JsonConvert.SerializeObject(entries.Select(entry => entry.Component.InstanceEvolution).ToArray());
        long consumed = 0;
        double Measure(bool narrow)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp(); consumed += Read(narrow);
            return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency;
        }
        try
        {
            Require(entries.Count > 0, "No prepared town facilities to compare.");
            Read(false); string expected = Snapshot(); int skipped = Read(true);
            Require(expected == Snapshot(), "Actual prepared activation state differs.");
            Measure(false); Measure(true);
            var pairs = new List<object>();
            for (int pair = 0; pair < 8; pair++)
            {
                double fullMs, narrowMs;
                if ((pair & 1) == 0) { fullMs = Measure(false); narrowMs = Measure(true); }
                else { narrowMs = Measure(true); fullMs = Measure(false); }
                pairs.Add(new { fullMs, narrowMs });
            }
            Require(expected == Snapshot(), "Measured activation scan changed results.");
            System.IO.File.WriteAllText(System.IO.Path.Combine(output, "room-activation-read.json"),
                JsonConvert.SerializeObject(new { passed = true, actualPreparedComponents = entries.Count,
                    roomQueriesSkipped = skipped, pairs, consumed, allocationMeasured = false,
                    scope = "Paused prepared-branch CPU with existing room cache; no forced room invalidation or whole Tick/FPS claim. Original states restored." }, Formatting.Indented));
            Debug.Log($"ROOM_ACTIVATION_READ=PASS; prepared={entries.Count}; roomQueriesSkipped={skipped}");
        }
        finally
        {
            foreach (var entry in entries) entry.Component.ReplaceInstanceEvolution(entry.State);
        }
    }

    private static void VerifyEvolutionNarrativeRead(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused,
            "Evolution request comparison requires the measured world to be paused.");
        void Collect(FacilityEvolutionStateComponent component, bool narrow,
            HashSet<string> keys, List<EvolutionNarrativeRequestSnapshot> pending)
        {
            if (narrow) { component.CollectNarrativeRequests(keys, pending); return; }
            foreach (var request in component.InstanceEvolution.narrativeRequests)
            {
                if (request == null || string.IsNullOrWhiteSpace(request.requestKey)) continue;
                keys.Add(request.requestKey);
                if (!request.completed && !request.cancelled) pending.Add(request.Clone());
            }
        }
        GameObject host = new("Evolution Narrative Read QA");
        try
        {
            var component = host.AddComponent<FacilityEvolutionStateComponent>();
            component.ReplaceInstanceEvolution(new FacilityEvolutionState { narrativeRequests = new() {
                new() { requestKey = "qa:evolution:pending-b", evidenceIds = new() { "fact:b", "fact:a" } },
                new() { requestKey = "qa:evolution:completed", completed = true },
                new() { requestKey = "qa:evolution:pending-a", evidenceIds = new() { "fact:c" } },
                new() { requestKey = "qa:evolution:cancelled", cancelled = true } } });
            var oldKeys = new HashSet<string>(StringComparer.Ordinal);
            var newKeys = new HashSet<string>(StringComparer.Ordinal);
            var oldPending = new List<EvolutionNarrativeRequestSnapshot>();
            var newPending = new List<EvolutionNarrativeRequestSnapshot>();
            Collect(component, false, oldKeys, oldPending); Collect(component, true, newKeys, newPending);
            string expected = JsonConvert.SerializeObject(oldPending);
            Require(oldKeys.Count == 4 && oldPending.Count == 2 && oldKeys.SetEquals(newKeys)
                    && expected == JsonConvert.SerializeObject(newPending),
                "Pending/completed/cancelled keys or request values/order changed.");
            newPending[0].evidenceIds.Clear();
            newKeys.Clear(); newPending.Clear(); Collect(component, true, newKeys, newPending);
            Require(expected == JsonConvert.SerializeObject(newPending),
                "Evolution request result aliases the owner payload.");
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }

        var world = services.Resolve<IBuildingWorldQuery>();
        (string[] Keys, List<EvolutionNarrativeRequestSnapshot> Pending, int Components) Read(bool narrow)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var pending = new List<EvolutionNarrativeRequestSnapshot>();
            int components = 0;
            foreach (var building in world.Buildings)
            {
                if (building == null || building.isDestroy) continue;
                var component = building.GetComponent<FacilityEvolutionStateComponent>();
                if (component == null) continue;
                component.InitializeIfNeeded(building);
                Collect(component, narrow, keys, pending); components++;
            }
            return (keys.OrderBy(value => value, StringComparer.Ordinal).ToArray(), pending, components);
        }
        string Snapshot(bool narrow)
        {
            var value = Read(narrow);
            return JsonConvert.SerializeObject(new { value.Keys, value.Pending, value.Components });
        }
        string actualExpected = Snapshot(false);
        Require(actualExpected == Snapshot(true), "Actual town evolution request scan differs.");
        long consumed = 0;
        double Measure(bool narrow)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            var value = Read(narrow); consumed += value.Keys.Length + value.Pending.Count;
            return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d
                / System.Diagnostics.Stopwatch.Frequency;
        }
        Measure(false); Measure(true);
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double fullMs, narrowMs;
            if ((pair & 1) == 0) { fullMs = Measure(false); narrowMs = Measure(true); }
            else { narrowMs = Measure(true); fullMs = Measure(false); }
            pairs.Add(new { fullMs, narrowMs });
        }
        Require(actualExpected == Snapshot(true), "Measured scan changed the request results.");
        var final = Read(true);
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "evolution-narrative-read.json"),
            JsonConvert.SerializeObject(new { passed = true, controlledKeys = 4, controlledPending = 2,
                controlledSnapshotIsolation = true, actualBuildings = world.Buildings.Count,
                actualComponents = final.Components, actualKeys = final.Keys.Length,
                actualPending = final.Pending.Count, pairs, consumed, allocationMeasured = false,
                scope = "Paused actual building scan incl GetComponent/InitializeIfNeeded. Old full-state plus pending clone vs narrow owner collection. Equipment branch excluded; CPU comparison only." }, Formatting.Indented));
        Debug.Log("EVOLUTION_NARRATIVE_READ_PASS; completed/cancelled-keys=true; pending-values/order/isolation=true; actual-town=true; pairedSamples=8");
    }

    private static void VerifyCursorIdRead(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused,
            "Cursor comparison requires the measured world to be paused.");
        var ledger = services.Resolve<GameplayOutcomeLedger>();
        var filter = new OutcomeFilter(default, default, null, int.MinValue, int.MaxValue, false);
        var first = OutcomeCursor.FirstPage(200);
        var subject = services.Resolve<ICharacterWorldQuery>().Characters
            .Where(actor => actor != null && !actor.IsDead)
            .Select(actor => new GameplayEntityId(new GameplayEntityKindId("character"), actor.Identity.PersistentId))
            .First(id => ledger.GetForEntity(id, first, filter).Items.Count > 0);
        string Snapshot(GameplayOutcomeQueryPage page) => JsonConvert.SerializeObject(new {
            page.Items, page.NextCursor.BeforeSequenceExclusive, page.NextCursor.Kind,
            page.NextCursor.StableId, page.NextCursor.HasTieBreak, page.NextCursor.Limit });
        var head = ledger.ReferenceGetForEntity(subject, first, filter).Items[0];
        var cursors = new[] { OutcomeCursor.FirstPage(1), OutcomeCursor.FirstPage(5),
            new OutcomeCursor(head.SortSequence, 5),
            new OutcomeCursor(head.SortSequence, 1, head.StableId, true, 5),
            new OutcomeCursor(head.SortSequence, 2, head.StableId, true, 5),
            new OutcomeCursor(head.SortSequence, 1, string.Empty, true, 5),
            new OutcomeCursor(head.SortSequence, 1, head.StableId + "~", true, 5) };
        foreach (var cursor in cursors)
            Require(Snapshot(ledger.ReferenceGetForEntity(subject, cursor, filter))
                    == Snapshot(ledger.GetForEntity(subject, cursor, filter)),
                "Exact entity cursor values/order/next cursor changed.");
        var operation = new GameplayOperationId(head.Exact.operationId);
        Require(Snapshot(ledger.ReferenceGetForOperation(operation)) == Snapshot(ledger.GetForOperation(operation)),
            "Operation query changed after deferred ID formatting.");
        var absent = new GameplayEntityId(new GameplayEntityKindId("character"), "character:perf:cursor-absent");
        Require(ledger.GetForEntity(absent, first, filter).Items.Count == 0,
            "Absent subject returned an exact row.");
        Func<GameplayOutcomeQueryPage> before = () => ledger.ReferenceGetForEntity(subject, first, filter);
        Func<GameplayOutcomeQueryPage> after = () => ledger.GetForEntity(subject, first, filter);
        string expected = Snapshot(before());
        long consumed = 0;
        double Measure(Func<GameplayOutcomeQueryPage> read)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            consumed += read().Items.Count;
            return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d
                / System.Diagnostics.Stopwatch.Frequency;
        }
        Measure(before); Measure(after);
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double fullMs, deferredMs;
            if ((pair & 1) == 0) { fullMs = Measure(before); deferredMs = Measure(after); }
            else { deferredMs = Measure(after); fullMs = Measure(before); }
            pairs.Add(new { fullMs, deferredMs });
        }
        Require(expected == Snapshot(after()), "Cursor query comparison changed the returned values.");
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "cursor-id-read.json"),
            JsonConvert.SerializeObject(new { passed = true, entityCursorCases = cursors.Length,
                operationQuery = true, absentSubject = true, exactRows = after().Items.Count,
                ledgerDiagnostics = ledger.GetDiagnostics(), pairs, consumed, allocationMeasured = false,
                scope = "Paused actual ledger; existing Editor reference vs current exact-only entity page. Includes page creation. CPU comparison only; no full-frame improvement claim." }, Formatting.Indented));
        Debug.Log("CURSOR_ID_READ_PASS; entityCursorCases=7; operation/absent=true; values/order/next-cursor=true; pairedSamples=8");
    }

    private static void VerifyMealFacilityQuery(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused,
            "Meal facility comparison requires the measured world to be paused.");
        var world = services.Resolve<ICharacterConsumablesWorldPort>();
        Func<CharacterConsumablesFacilitySnapshot[]> before = () => world.FacilityIds
            .OrderBy(id => id.Value, StringComparer.Ordinal)
            .Select(id => id.IsValid && world.TryGetFacility(id, out var facility) ? facility : default)
            .Where(facility => facility.MealFacility).ToArray();
        Func<CharacterConsumablesFacilitySnapshot[]> after = () => world.EnumerateMealFacilitiesById().ToArray();
        var expected = before();
        var actual = after();
        Require(expected.Length > 0, "Existing town meal lookup returned no facilities.");
        Require(expected.SequenceEqual(actual),
            $"Meal facility values/order differ: existing={expected.Length}; bulk={actual.Length}.");
        long consumed = 0;
        double Measure(Func<CharacterConsumablesFacilitySnapshot[]> read)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            consumed += read().Length;
            return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d
                / System.Diagnostics.Stopwatch.Frequency;
        }
        Measure(before); Measure(after);
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double fullMs, bulkMs;
            if ((pair & 1) == 0) { fullMs = Measure(before); bulkMs = Measure(after); }
            else { bulkMs = Measure(after); fullMs = Measure(before); }
            pairs.Add(new { fullMs, bulkMs });
        }
        Require(expected.SequenceEqual(after()), "Meal facility comparison changed the results.");
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "meal-facility-query.json"),
            JsonConvert.SerializeObject(new { passed = true, actualBuildings = world.FacilityIds.Count,
                mealFacilities = expected.Length, pairs, consumed, allocationMeasured = false,
                scope = "Paused actual town; old ID-by-ID lookup vs one-pass meal query, including enumeration/sorting. CPU comparison only; no whole-frame gain claim." }, Formatting.Indented));
        Debug.Log("MEAL_FACILITY_QUERY_PASS; actualTown=true; values/order=true; pairedSamples=8");
    }

    private static void VerifyActiveTraitRead(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused,
            "Active trait read comparison requires the measured world to be paused.");
        var progression = services.Resolve<ICharacterWorldQuery>().Characters
            .Where(actor => actor != null && !actor.IsDead && actor.Progression != null)
            .Select(actor => actor.Progression)
            .FirstOrDefault(value => value.HasSingleAcquiredTraitPendingRequest());
        Require(progression != null, "Active trait read comparison has no actual pending owner.");
        var whole = progression.CaptureAcquiredTraitState();
        string expected = JsonConvert.SerializeObject(whole.CaptureActiveInstances());
        Require(JsonConvert.SerializeObject(progression.CaptureActiveAcquiredTraits()) == expected,
            "Active-only read differs from whole-state active projection.");
        int revision = progression.AcquiredTraitReadRevision;
        long consumed = 0;
        Func<IReadOnlyList<CharacterAcquiredTraitInstanceState>> before =
            () => progression.CaptureAcquiredTraitState().CaptureActiveInstances();
        Func<IReadOnlyList<CharacterAcquiredTraitInstanceState>> after = progression.CaptureActiveAcquiredTraits;
        double Measure(Func<IReadOnlyList<CharacterAcquiredTraitInstanceState>> read)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int call = 0; call < 4; call++) consumed += read().Count;
            return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d
                / System.Diagnostics.Stopwatch.Frequency / 4;
        }
        for (int warm = 0; warm < 2; warm++) { Measure(before); Measure(after); }
        var pairs = new List<object>();
        for (int pair = 0; pair < 12; pair++)
        {
            double fullMs, activeMs;
            if ((pair & 1) == 0) { fullMs = Measure(before); activeMs = Measure(after); }
            else { activeMs = Measure(after); fullMs = Measure(before); }
            pairs.Add(new { fullMs, activeMs });
        }
        Require(progression.AcquiredTraitReadRevision == revision
                && JsonConvert.SerializeObject(progression.CaptureActiveAcquiredTraits()) == expected,
            "Read comparison changed the owner revision or active values.");
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "active-trait-read.json"),
            JsonConvert.SerializeObject(new { passed = true,
                pendingRequests = whole.pendingRequests.Count,
                pendingEvidenceBindings = whole.pendingRequests.Sum(value => value?.evidenceBindings?.Count ?? 0),
                activeInstances = whole.ActiveCount, iterations = 12, callsPerSample = 4,
                pairs, consumed, allocationMeasured = false,
                scope = "Paused actual owner with a pending request; existing full-capture projection vs active-only owner query. Wall-clock per-query CPU comparison; no allocation or whole-frame gain claim." }, Formatting.Indented));
        Debug.Log("ACTIVE_TRAIT_READ_PASS; actualPendingOwner=true; values/revision-preserved=true; pairedSamples=12");
    }

    private static void VerifyImmediateCareReadiness(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused,
            "Immediate care readiness check requires the measured world to be paused.");
        var water = services.Resolve<IWaterFixtureUseQuery>();
        var fixtures = services.Resolve<IBuildingWorldQuery>().Buildings
            .OfType<Facility>().Where(value => value.BuildingData.id is 1057 or 1059).ToArray();
        Require(fixtures.Length == 32, "Immediate care check requires the actual32 sanitation fixtures.");
        var results = new List<object>();
        int unreadyWet = 0, readyWet = 0, dry = 0;
        foreach (Facility fixture in fixtures)
        {
            var ability = fixture.BuildingData.GetAbility<BuildingWaterFixtureAbility>();
            Require(ability != null, "Sanitation fixture lacks authored water requirements.");
            bool wetReady = water.CanBeginWetUse(fixture, out _);
            bool immediate = FacilityCandidateScorer.HasImmediateUseResources(fixture);
            Require(immediate == (ability.allowsDryFallback || wetReady),
                "Immediate survival supply differs from the actual water authority/authored dry use.");
            if (ability.allowsDryFallback) dry++;
            else if (wetReady) readyWet++;
            else unreadyWet++;
            results.Add(new { facilityId = fixture.RequirePersistentInstanceId().Value,
                wetReady, ability.allowsDryFallback, immediate });
        }
        Require(unreadyWet > 0 && dry > 0,
            "Immediate care check did not encounter unready wet fixtures and dry toilets.");
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "immediate-care-readiness.json"),
            JsonConvert.SerializeObject(new { passed = true, actualFixtures = fixtures.Length,
                unreadyWet, readyWet, dry, results,
                scope = "Paused real fixtures and water authority; no stock, actor, lease or service command injection. Ordinary planning and live service are observed separately." }, Formatting.Indented));
        Debug.Log($"IMMEDIATE_CARE_READINESS_PASS; fixtures={fixtures.Length}; unreadyWet={unreadyWet}; readyWet={readyWet}; dry={dry}");
    }

    internal static void VerifyForcedHaulWake(IObjectResolver services, string output)
    {
        Require(services.Resolve<IGameSpeedController>().IsPaused,
            "Forced wake checks must run after the measured world is paused.");
        var actors = services.Resolve<ICharacterWorldQuery>().Characters
            .Where(actor => actor != null && actor.CanRunAi && actor.Brain != null
                && !actor.Brain.HasRunningAction && !actor.Brain.IsExternallyDrivenActionActive
                && CharacterWorkRoleUtility.TryGetWork(actor, out var work)
                && !work.IsOffDuty && !work.isWorking
                && !work.HasPrioritySuppressTarget && work.PriorityWorkTarget == null
                && !work.HasEmergencyResponseWorkGateForDiagnostics
                && actor.GetComponent<AbilityHaul>()?.HasBoundDeliveryIntent != true).Take(6).ToArray();
        Require(actors.Length == 6, "Forced wake check requires six actual idle on-duty actors.");
        var conditions = new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST,
            CharacterCondition.SLEEP, CharacterCondition.EXCRETION, CharacterCondition.HYGIENE };
        var saved = actors.Select(actor => new {
            Actor = actor, Work = actor.GetComponent<AbilityWork>(),
            HaulPriority = actor.GetComponent<AbilityWork>().WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul),
            Needs = conditions.Select(condition => actor.stats[condition]).ToArray()
        }).ToArray();
        var results = new List<object>();
        try
        {
            foreach (var value in saved)
                value.Work.SetWorkPriority(BuiltInWorkTypeIds.Haul, WorkPriorityLevel.Priority1);
            Check("forced-pending-cap-and-exclusions", pending: true, forced: true,
                allUrgent: false, new[] { 2, 3, 4 }, zeroPreviews: true, rankedRetry: false);
            Check("forced-preserves-prepared-routine-care", pending: true, forced: true,
                allUrgent: false, new[] { 3, 4, 5 }, zeroPreviews: true, rankedRetry: false,
                routineRecovery: true);
            Check("ordinary-ranked", pending: true, forced: false,
                allUrgent: false, new[] { 2 }, zeroPreviews: false, rankedRetry: false);
            Check("forced-without-priority", pending: false, forced: true,
                allUrgent: false, new[] { 2 }, zeroPreviews: false, rankedRetry: false);
            Check("empty-fanout-ranked-retry", pending: true, forced: true,
                allUrgent: true, new[] { 1 }, zeroPreviews: false, rankedRetry: true);
        }
        finally
        {
            foreach (var value in saved)
            {
                value.Work.SetWorkPriority(BuiltInWorkTypeIds.Haul, value.HaulPriority);
                for (int i = 0; i < conditions.Length; i++)
                    value.Actor.ChangesStat(conditions[i], value.Needs[i] - value.Actor.stats[conditions[i]]);
            }
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "forced-haul-wake.json"),
            JsonConvert.SerializeObject(new { passed = true, actualActors = actors.Length, results,
                scope = "Paused real actors with a controlled planning port. Actual cargo/path/300-resident operation is measured separately." }, Formatting.Indented));
        Debug.Log("FORCED_HAUL_WAKE_PASS; actualActors=6; cases=5; protected/urgent/routine-care/cap3/ranked-retry=true");

        void Check(string name, bool pending, bool forced, bool allUrgent,
            int[] expected, bool zeroPreviews, bool rankedRetry, bool routineRecovery = false)
        {
            for (int index = 0; index < actors.Length; index++)
                foreach (CharacterCondition condition in conditions)
                {
                    // Thirst has no facility-role admission gate. Isolate the
                    // empty-fanout ranked retry from prepared meal protection.
                    float target = (allUrgent && condition == CharacterCondition.THIRST)
                        || (!allUrgent && index == 1 && condition == CharacterCondition.HUNGER)
                            ? 0f : 100f;
                    actors[index].ChangesStat(condition, target - actors[index].stats[condition]);
                }
            if (allUrgent)
                Require(actors.All(actor => !AIHaul.ShouldDeferForRoutineRecovery(actor)),
                    "Empty-fanout input must not be waiting for prepared routine care.");
            if (routineRecovery)
            {
                CharacterActor recovering = actors[2];
                var response = recovering.Stats.GetNeedResponse(CharacterCondition.SLEEP);
                Require(response.routineStart > response.emergencyStart,
                    "Routine rest check requires distinct authored thresholds.");
                float target = (response.routineStart + response.emergencyStart) * 0.5f;
                recovering.ChangesStat(CharacterCondition.SLEEP, target - recovering.stats[CharacterCondition.SLEEP]);
                Require(saved[2].Work.TryGetRoutineNeedForAdmission(out var need)
                        && need == CharacterCondition.SLEEP
                        && !CharacterNeedAiThresholds.IsEmergency(recovering, need)
                        && FacilityCandidateScorer.HasImmediateCandidate(recovering,
                            recovering.Brain.GetPathSearch(recovering), FacilityRole.Rest)
                        && AIHaul.ShouldDeferForRoutineRecovery(recovering),
                    "Routine rest input lacks a real prepared recovery candidate.");
            }
            long[] before = actors.Select(actor => actor.Brain.RuntimeImmediateReplanCount).ToArray();
            var planning = new ForcedWakePlanningProbe(pending);
            var workforce = new DungeonWorkforceReplanService(new ForcedWakeWorldProbe(actors), null, planning);
            workforce.RequestOneHaulerToReplan(clearFailures: false, forceInterrupt: true,
                protectedCharacterId: CharacterPersistentIdentity.Require(actors[0]),
                forcePriorityWakeFanout: forced);
            int[] woken = actors.Select((actor, index) => (actor, index))
                .Where(value => value.actor.Brain.RuntimeImmediateReplanCount > before[value.index])
                .Select(value => value.index).ToArray();
            Require(woken.SequenceEqual(expected), name + ": wrong workers received the wake; actual="
                + string.Join(",", woken) + "; expected=" + string.Join(",", expected)
                + "; detail=" + workforce.LastHaulReplanDetail);
            Require((planning.Previews == 0) == zeroPreviews, name + ": unexpected preview use.");
            Require(workforce.LastHaulReplanDetail.Contains(":previewDeferralRetry=true") == rankedRetry,
                name + ": unexpected ranked retry.");
            results.Add(new { name, woken, planning.Previews, detail = workforce.LastHaulReplanDetail });
        }
    }

    private sealed class ForcedWakeWorldProbe : ICharacterWorldQuery
    {
        public ForcedWakeWorldProbe(CharacterActor[] actors) { Characters = actors; }
        public int CharacterVersion => 0;
        public IReadOnlyList<CharacterActor> Characters { get; }
    }

    private sealed class ForcedWakePlanningProbe : IWorldItemHaulPlanningService
    {
        public ForcedWakePlanningProbe(bool pending) { HasPendingPriorityWork = pending; }
        public bool HasPendingPriorityWork { get; }
        public int Previews { get; private set; }
        public bool TryPreviewPriorityDestination(CharacterActor actor, out string destinationId)
        { Previews++; destinationId = "qa:forced-wake"; return true; }
        public bool HasAvailablePlan(CharacterActor actor) => throw new NotSupportedException();
        public bool TryPreviewBestPlan(CharacterActor actor, out WorldItemHaulPlan plan, out string failureReason) => throw new NotSupportedException();
        public bool TryReserveBestPlan(CharacterActor actor, out WorldItemHaulPlan plan, out string failureReason) => throw new NotSupportedException();
        public bool TryReserveBestJob(CharacterActor actor, out WorldItemHaulJob job, out string failureReason) => throw new NotSupportedException();
        public bool TryPreviewActiveEmergencySupportPlan(CharacterActor actor, out WorldItemHaulPlan plan, out string failureReason) => throw new NotSupportedException();
        public bool TryReserveActiveEmergencySupportPlan(CharacterActor actor, out WorldItemHaulPlan plan, out string failureReason) => throw new NotSupportedException();
    }

    private static void VerifyWorkforcePendingWake(IObjectResolver services, string output)
    {
        var pending = services.Resolve<ICharacterWorldQuery>().Characters
            .Where(actor => actor != null && actor.CanRunAi && actor.Brain != null
                && actor.Brain.IsActionScoringPending && actor.Brain.bestAction == null
                && !actor.Brain.isExecuted && !actor.Brain.IsExternallyDrivenActionActive
                && CharacterWorkRoleUtility.TryGetWork(actor, out var work) && !work.isWorking)
            .Take(8).Select(actor => new { actor.Brain,
                resetCount = actor.Brain.CandidatePendingResetCountForDiagnostics,
                detail = actor.Brain.CandidatePendingDetailForDiagnostics }).ToArray();
        Require(pending.Length > 0, "Actual cohort has no idle pending scorer for workforce wake check.");
        services.Resolve<IWorkforceReplanService>().RequestIdleWorkersToReplan(clearFailures: true);
        foreach (var value in pending)
            Require(value.Brain.IsActionScoringPending
                && value.Brain.CandidatePendingResetCountForDiagnostics == value.resetCount
                && value.Brain.CandidatePendingDetailForDiagnostics == value.detail,
                "Ambient workforce wake discarded an actual pending scoring continuation.");
        var direct = pending[0];
        direct.Brain.RequestImmediateReplan(clearFailures: true);
        Require(!direct.Brain.IsActionScoringPending
            && direct.Brain.CandidatePendingResetCountForDiagnostics > direct.resetCount,
            "Explicit replan no longer invalidates a pending scoring continuation.");
        using var writer = new System.IO.StreamWriter(new System.IO.FileStream(
            System.IO.Path.Combine(output, "workforce-pending-wake.json"), System.IO.FileMode.CreateNew));
        writer.Write(JsonConvert.SerializeObject(new { passed = true, actualActors = pending.Length,
            ambientProgressPreserved = true, explicitReplanInvalidates = true,
            scope = "Actual paused operational cohort after measured phases; not a whole AI/defense validation." }));
        Debug.Log($"WORKFORCE_PENDING_WAKE_PASS; actualActors={pending.Length}; ambientProgressPreserved=true; explicitReplanInvalidates=true");
    }

    private static void MeasurePendingRouteLookup(IObjectResolver services, string output)
    {
        var owner = services.Resolve<IFacilityOutputExactRouteOutboxQuery>();
        var current = owner.CapturePendingRoutes();
        string[] ids = current.Select(value => value.Receipt.RouteOperationId).Take(8).ToArray();
        var samples = new List<object>();
        IFacilityOutputExactRouteOutboxQuery before = new CaptureOnlyRouteQuery(owner);
        long consumed = 0;
        foreach (string id in ids)
        {
            Require(owner.TryGetPendingRoute(id, out var direct, out _)
                && before.TryGetPendingRoute(id, out var captured, out _)
                && JsonConvert.SerializeObject(direct) == JsonConvert.SerializeObject(captured),
                "Actual current-outbox lookup changed a route value.");
        }
        long Read(IFacilityOutputExactRouteOutboxQuery query)
        {
            long total = 0;
            foreach (string id in ids)
            {
                if (!query.TryGetPendingRoute(id, out var value, out var failure))
                    throw new InvalidOperationException("Paused actual-outbox query failed: " + failure.Reason);
                total += value.Receipt.TotalQuantity;
            }
            return total;
        }
        void Measure(string variant, IFacilityOutputExactRouteOutboxQuery query, int pair)
        {
            long bytes = ThreadAllocationCounter.Read();
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            consumed += Read(query);
            double milliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started)
                * 1000d / System.Diagnostics.Stopwatch.Frequency;
            bytes = ThreadAllocationCounter.ReadDelta(bytes);
            samples.Add(new { pair, variant, queries = ids.Length, milliseconds, allocatedBytes = bytes });
        }
        if (ids.Length > 0)
        {
            for (int i = 0; i < 4; i++) { consumed += Read(before); consumed += Read(owner); }
            for (int pair = 0; pair < 12; pair++)
            {
                if ((pair & 1) == 0) { Measure("capture-before", before, pair); Measure("owner-after", owner, pair); }
                else { Measure("owner-after", owner, pair); Measure("capture-before", before, pair); }
            }
        }
        var report = new { measured = ids.Length > 0, pendingRoutes = current.Count,
            queriesPerSample = ids.Length, pairs = ids.Length > 0 ? 12 : 0, consumed, samples,
            allocationMeasured = ThreadAllocationCounter.IsSupported,
            allocationCalibrationDelta = ThreadAllocationCounter.CalibrationDelta,
            scope = "Same paused actual world after all frame measurements. Capture-only default query reproduces the former full-outbox capture/selection. Warmed, alternating pair order. Includes query-loop assertions; not rendered FPS or a whole-frame speedup." };
        using var writer = new System.IO.StreamWriter(new System.IO.FileStream(
            System.IO.Path.Combine(output, "haul-route-query-comparison.json"), System.IO.FileMode.CreateNew));
        writer.Write(JsonConvert.SerializeObject(report, Formatting.Indented));
        Debug.Log($"HAUL_ROUTE_QUERY_COMPARISON; measured={report.measured}; routes={current.Count}; queriesPerSample={ids.Length}; pairs={report.pairs}; consumed={consumed}");
    }

    private static Action CreateHaulWakeProbe(IObjectResolver services, Grid grid, CharacterActor[] actors)
    {
        var planning = services.Resolve<IWorldItemHaulPlanningService>();
        var broker = services.Resolve<IGridPathSearchBroker>();
        var fullMarker = new ProfilerMarker(HaulWakeFullMarkerName);
        var priorityMarker = new ProfilerMarker(HaulWakePriorityMarkerName);
        bool reverse = false;
        return () => {
            CharacterActor selected = null;
            for (int i = 0; i < Math.Min(actors.Length, 8); i++)
            {
                CharacterActor actor = actors[i];
                if (actor == null || !actor.CanRunAi
                    || !broker.TryGetSearch(grid, actor.GetNowXY(), out _, GridPathSearchPriority.Normal,
                        GridTraversalContext.ForCharacter(CharacterPersistentIdentity.Require(actor))))
                    continue;
                selected ??= actor;
                if (planning.TryPreviewPriorityDestination(actor, out _))
                {
                    selected = actor;
                    break;
                }
            }
            if (selected == null) return;

            (bool Found, string Destination) full;
            (bool Found, string Destination) priority;
            if (reverse)
            {
                priority = Measure(priorityMarker, priorityOnly: true);
                full = Measure(fullMarker, priorityOnly: false);
            }
            else
            {
                full = Measure(fullMarker, priorityOnly: false);
                priority = Measure(priorityMarker, priorityOnly: true);
            }
            Require(full == priority, "Priority wake destination differs from the full preview.");
            Debug.Log($"HAUL_WAKE_PREVIEW_PASS; sameActor=true; readOnly=true; found={full.Found}; destination={full.Destination}");
            reverse = !reverse;

            (bool, string) Measure(ProfilerMarker marker, bool priorityOnly)
            {
                using var sample = marker.Auto();
                bool found = false;
                string destination = string.Empty;
                for (int i = 0; i < 5; i++)
                {
                    if (priorityOnly)
                        found = planning.TryPreviewPriorityDestination(selected, out destination);
                    else
                    {
                        found = planning.TryPreviewBestPlan(selected, out var plan, out _) && plan.IsPriority;
                        destination = found ? plan.PrimaryDestinationId : string.Empty;
                    }
                }
                return (found, destination ?? string.Empty);
            }
        };
    }

    private static Action VerifyEffectConditionConstruction()
    {
        static HashSet<string> PreviousConditions(IEnumerable<string> input) => new(
            (input ?? Array.Empty<string>()).Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim()), StringComparer.Ordinal);

        var mutable = new List<string> { " state:sated ", null, "", " \t", "state:sated", "State:sated", "temperature:comfortable" };
        IEnumerable<string>[] inputs = { null, Array.Empty<string>(), mutable, mutable.ToArray(), mutable.AsEnumerable().Skip(1) };
        foreach (var input in inputs)
            Require(PreviousConditions(input).SequenceEqual(new GameplayEffectContext(input).ActiveConditionIds),
                "Condition construction changed order, normalization, or ordinal uniqueness.");

        var original = new GameplayEffectContext(mutable);
        var extended = original.WithConditions(new[] { "state:sated", " temperature:cold " });
        mutable.Clear();
        Require(original.ActiveConditionIds.Count == 3 && extended.ActiveConditionIds.Count == 4
            && extended.ActiveConditionIds.Contains("temperature:cold")
            && !original.ActiveConditionIds.Contains("temperature:cold"),
            "Effect condition contexts must own their inputs and keep extension independent.");

        var typical = new List<string> { "state:sated", "state:emergency-stocked", "temperature:comfortable" };
        for (int warmup = 0; warmup < 20; warmup++)
        {
            GC.KeepAlive(PreviousConditions(typical));
            GC.KeepAlive(new GameplayEffectContext(typical));
        }
        Debug.Log("EFFECT_CONDITIONS_PASS; constructorInputs=5; independentExtension=1");
        bool afterFirst = false;
        return () => {
            if (afterFirst) MeasureAfter();
            MeasureBefore();
            if (!afterFirst) MeasureAfter();
            afterFirst = !afterFirst;
        };

        void MeasureBefore()
        {
            using var sample = EffectConditionsBefore.Auto();
            for (int index = 0; index < 300; index++) GC.KeepAlive(PreviousConditions(typical));
        }

        void MeasureAfter()
        {
            using var sample = EffectConditionsAfter.Auto();
            for (int index = 0; index < 300; index++) GC.KeepAlive(new GameplayEffectContext(typical));
        }
    }

    private sealed class HazardRefreshEnvironment : IChildSafetyEnvironmentalQuery
    {
        public int Version { get; set; }
        public float AirQuality { get; set; } = 100f;

        public bool TryGetCell(Vector2Int position, out EnvironmentalCellSnapshot snapshot)
        {
            snapshot = new EnvironmentalCellSnapshot(position, 20f, AirQuality, 100f);
            return true;
        }
    }

    private sealed class HazardRefreshFilth : IChildSafetyFilthQuery
    {
        public int StateVersion { get; set; }
        public IReadOnlyList<WorldFilthSnapshot> Entries { get; set; } = Array.Empty<WorldFilthSnapshot>();
        public int Reads { get; private set; }

        public IReadOnlyList<WorldFilthSnapshot> GetAt(Vector2Int position)
        {
            Reads++;
            return Entries;
        }
    }

    private static void VerifyHazardRefresh(IObjectResolver services, CharacterActor actor)
    {
        var environment = new HazardRefreshEnvironment();
        var filth = new HazardRefreshFilth();
        var hazards = new WorldHazardZoneRuntime(environment,
            services.Resolve<ICharacterLifeQuery>(),
            services.Resolve<ICharacterSpeciesEnvironmentCatalog>(), filth);
        var characterId = new CharacterId(actor.Identity.PersistentId);
        Vector2Int cell = actor.GetNowXY();
        int initialVersion = hazards.Version;
        Require(hazards.GetHazard(characterId, cell).Flags == WorldHazardFlags.None,
            "The clear cell should have no hazard flags.");

        filth.Entries = new[] { new WorldFilthSnapshot("qa:contamination", WorldFilthType.Blood,
            6f, cell, string.Empty, 0f, false) };
        filth.StateVersion++;
        int contaminatedVersion = hazards.Version;
        Require(contaminatedVersion != initialVersion && filth.Reads == 2,
            "New contamination must invalidate the observed route hazard.");

        environment.AirQuality = 10f;
        environment.Version++;
        int toxicVersion = hazards.Version;
        Require(toxicVersion != contaminatedVersion && filth.Reads == 2,
            "Air-only changes must update hazard version without rereading filth.");
        environment.AirQuality = 11f;
        environment.Version++;
        Require(hazards.Version == toxicVersion && filth.Reads == 2,
            "Air changes within the same hazard band must preserve version and contamination.");

        filth.Entries = Array.Empty<WorldFilthSnapshot>();
        filth.StateVersion++;
        Require(hazards.Version != toxicVersion && filth.Reads == 3,
            "Cleaning must invalidate the contamination flag even while the cell remains toxic.");
        WorldHazardSnapshot current = hazards.GetHazard(characterId, cell);
        Require(current.Flags == WorldHazardFlags.ToxicAir
            && current.Level == WorldHazardLevel.Forbidden && filth.Reads == 4,
            "Direct reads must reflect current hazards and still read live filth.");
        Debug.Log("HAZARD_REFRESH_PASS; air-only filth reads=0; contamination add and cleanup each read once");
    }

    private sealed class TraversalLifeQuery : ICharacterLifeQuery
    {
        internal CharacterLifeRecord Record;
        public int Version { get; set; } = 1;
        public IReadOnlyCollection<CharacterLifeRecord> Records => Record == null
            ? Array.Empty<CharacterLifeRecord>() : new[] { Record };
        public bool TryGet(CharacterId id, out CharacterLifeRecord record)
        { record = Record; return record != null && record.CharacterId.Equals(id); }
    }

    private static void VerifyAdultTraversalCost(IObjectResolver services, CharacterActor actor, string output)
    {
        Require(services.Resolve<IGridSystemProvider>().TryGetGrid(out Grid grid), "Traversal-cost grid missing.");
        var id = new CharacterId(actor.Identity.PersistentId);
        Require(services.Resolve<ICharacterLifeQuery>().TryGet(id, out var adult)
            && adult.LifeStage >= CharacterLifeStage.Adult, "Adult traversal fixture missing.");
        var history = services.Resolve<ICharacterLifeDefinitionCatalog>().RequireLifeHistory(adult.PhenotypeSpeciesId);
        var child = new CharacterLifeRecord(id, adult.PhenotypeSpeciesId, 0, 0, 1, history);
        Require(child.LifeStage < CharacterLifeStage.Adult, "Minor traversal fixture is not a minor.");
        var life = new TraversalLifeQuery();
        var environment = new HazardRefreshEnvironment();
        var filth = new HazardRefreshFilth();
        var hazards = new WorldHazardZoneRuntime(environment, life,
            services.Resolve<ICharacterSpeciesEnvironmentCatalog>(), filth);
        var safety = new ChildSafetyPolicyRuntime(life, services.Resolve<ICharacterWorldQuery>());
        var terrain = DefaultGridTraversalCostPolicy.Instance;
        var policy = new ChildSafetyGridTraversalCostPolicy(terrain, hazards, safety, life);
        var cell = actor.GetNowXY();
        var step = new GridTraversalStepData(cell, cell, null, GridMoveType.Walk);
        var context = GridTraversalContext.ForCharacter(id, movementIntent: GridMovementIntent.SafeChore);
        var results = new List<object>();
        Check("adult-clear", adult, 100f, grid, context);
        Check("adult-toxic", adult, 10f, grid, context);
        Check("minor-clear", child, 100f, grid, context);
        Check("minor-toxic", child, 10f, grid, context);
        Check("missing-life", null, 100f, grid, context);
        Check("blocked-terrain", adult, 10f, null, context);
        Check("non-character", null, 10f, grid, default);
        life.Record = adult;
        life.Version++;
        environment.AirQuality = 100f;
        environment.Version++;
        hazards.GetHazard(id, cell);
        int globalBefore = policy.Version, adultVersion = policy.GetVersion(context);
        environment.AirQuality = 10f;
        environment.Version++;
        Require(policy.Version != globalBefore && policy.GetVersion(context) == adultVersion,
            "A child-only hazard change must not invalidate an adult path.");
        life.Record = child;
        life.Version++;
        int minorVersion = policy.GetVersion(context);
        Require(minorVersion != adultVersion, "Age reclassification must invalidate an adult path.");
        environment.AirQuality = 100f;
        environment.Version++;
        Require(policy.GetVersion(context) != minorVersion, "A minor path must still track hazard changes.");
        life.Record = adult;
        life.Version++;
        Require(policy.GetVersion(context) != adultVersion, "Life-owner changes must invalidate the adult version.");
        V19ChildSafetyDebugScenarios.RunAll();
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "adult-traversal-cost.json"),
            JsonConvert.SerializeObject(new { passed = true, results, contextualVersionChecks = 4,
                scope = "Controlled cost-policy equivalence with real terrain/safety rules; hazard read counts measure removed work, not FPS." }, Formatting.Indented));

        void Check(string name, CharacterLifeRecord record, float airQuality, Grid inputGrid, GridTraversalContext inputContext)
        {
            life.Record = record;
            environment.AirQuality = airQuality;
            int reads = filth.Reads;
            int before = terrain.GetTraversalCost(inputGrid, step, inputContext);
            if (before != int.MaxValue && inputContext.SubjectKind == GridTraversalSubjectKind.Character)
            {
                var from = hazards.GetHazard(id, step.From);
                var to = hazards.GetHazard(id, step.To);
                if (!safety.CanTraverse(inputContext, from, to, out _)) before = int.MaxValue;
            }
            int oldHazardReads = filth.Reads - reads;
            reads = filth.Reads;
            int after = policy.GetTraversalCost(inputGrid, step, inputContext);
            int newHazardReads = filth.Reads - reads;
            Require(before == after, name + ": traversal cost changed.");
            Require(!name.StartsWith("adult-", StringComparison.Ordinal) || newHazardReads == 0,
                name + ": adult route still projects irrelevant hazards.");
            results.Add(new { scenario = name, before, after, oldHazardReads, newHazardReads });
        }
    }

    private delegate bool BuildDirectRoute(Grid grid, CharacterActor actor, Vector2Int origin,
        Vector2Int destination, out IReadOnlyList<GridMoveStep> route);
    private delegate bool AssessRoute(CharacterActor actor, Vector2Int destination, IReadOnlyList<GridMoveStep> route, ref float? movementSpeed);
    private delegate CharacterSafeReliefApproachSearchStatus PrepareRoute(Grid grid, CharacterActor actor,
        Vector2Int destination, bool allowPathSearch, ref float? movementSpeed, out Vector2Int approach, out Queue<GridMoveStep> path);

    private sealed class RouteAssessment : IEnvironmentWorkPolicy
    {
        internal bool Allow;
        internal int Count;
        internal float Seconds;
        internal Vector2Int First, Last;
        public WorkEnvironmentAssessment AssessStart(CharacterActor actor, Vector2Int destination,
            IReadOnlyList<GridMoveStep> route, float seconds, EnvironmentalWorkKind kind, bool forced)
        {
            Count = route.Count; First = route[0].From; Last = route[Count - 1].To; Seconds = seconds;
            return new WorkEnvironmentAssessment(Allow, false, 0f, 1f, DomainFailure.None);
        }
        public WorkEnvironmentAssessment Assess(CharacterActor a, Vector2Int p, float s, EnvironmentalWorkKind k, bool f) => throw new NotSupportedException();
        public WorkEnvironmentAssessment PrepareActiveWork(CharacterActor a, Vector2Int p, IReadOnlyList<GridMoveStep> r, float s, EnvironmentalWorkKind k, bool f) => throw new NotSupportedException();
        public WorkEnvironmentAssessment RecheckActive(CharacterActor a, Vector2Int p, float s, EnvironmentalWorkKind k, bool f) => throw new NotSupportedException();
        public bool TryFindEvacuationCell(CharacterActor a, Grid g, out Vector2Int p, out bool safe, out DomainFailure failure) => throw new NotSupportedException();
    }

    private static void VerifySafeReliefRouteBuffers(IObjectResolver services, CharacterActor actor, string output)
    {
        Require(services.Resolve<IGridSystemProvider>().TryGetGrid(out Grid grid), "Route-buffer grid missing.");
        var policy = new RouteAssessment();
        var planner = new CharacterSafeDrinkPlanner(services.Resolve<IGridSystemProvider>(),
            services.Resolve<IWorldItemStackRuntime>(), services.Resolve<IWorldWaterQuery>(),
            services.Resolve<IItemQuantityReservationService>(), services.Resolve<IDoorAccessQuery>(),
            policy, new CharacterDeprivationDiagnostics());
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var build = (BuildDirectRoute)typeof(CharacterSafeDrinkPlanner).GetMethod("TryBuildDirectHorizontalSafeReliefPath", flags)
            .CreateDelegate(typeof(BuildDirectRoute), planner);
        var assess = (AssessRoute)typeof(CharacterSafeDrinkPlanner).GetMethod("IsEnvironmentallySafeApproach", flags)
            .CreateDelegate(typeof(AssessRoute), planner);
        var prepare = (PrepareRoute)typeof(CharacterSafeDrinkPlanner).GetMethod("TryPrepareSafeReliefApproach", flags)
            .CreateDelegate(typeof(PrepareRoute), planner);
        Vector2Int origin = actor.GetNowXY(), destination = origin + Vector2Int.right * 32;
        (bool allowed, Queue<GridMoveStep> path) Before()
        {
            Require(build(grid, actor, origin, destination, out var route), "Route-buffer straight fixture is blocked.");
            // Original materialization: queue first, detached array for assessment.
            var queue = new Queue<GridMoveStep>(route);
            float? movementSpeed = null;
            return (assess(actor, destination, queue.ToArray(), ref movementSpeed), queue);
        }
        (bool allowed, Queue<GridMoveStep> path) After()
        {
            float? movementSpeed = null;
            var status = prepare(grid, actor, destination, false, ref movementSpeed, out var approach, out var path);
            Require(approach == destination, "Route-buffer approach changed.");
            return (status == CharacterSafeReliefApproachSearchStatus.Reachable, path);
        }
        foreach (bool allow in new[] { false, true })
        {
            policy.Allow = allow;
            var before = Before(); var after = After();
            Require(before.allowed == after.allowed && after.allowed == allow
                && policy.Count == 32 && policy.First == origin && policy.Last == destination,
                "Route-buffer assessment result or route changed.");
            if (allow)
                Require(before.path.SequenceEqual(after.path), "Accepted route steps changed.");
        }
        policy.Allow = true;
        var retained = After().path; var heldSteps = retained.ToArray();
        Require(build(grid, actor, origin, origin + Vector2Int.right * 8, out var shorter) && shorter.Count == 8
            && retained.SequenceEqual(heldSteps), "Scratch reuse changed a published route queue.");
        policy.Allow = false;
        Require(!After().allowed && retained.SequenceEqual(heldSteps), "Rejected route changed a published queue.");
        (bool allowed, Queue<GridMoveStep> path) AfterRecipe()
        {
            Require(build(grid, actor, origin, destination, out var route), "Native route-buffer fixture is blocked.");
            float? movementSpeed = null;
            bool allowed = assess(actor, destination, route, ref movementSpeed);
            return (allowed, allowed ? new Queue<GridMoveStep>(route) : null);
        }
        planner.Reset();
        Require(shorter.Count == 0 && retained.SequenceEqual(heldSteps),
            "Reset retained scratch occupants or changed a published queue.");
        int scopeCases = 0;
        int[] distances = { 8, 16, 32 };
        foreach (bool allow in new[] { false, true })
        {
            policy.Allow = allow;
            float? sharedSpeed = null;
            foreach (int distance in distances)
            {
                Vector2Int target = origin + Vector2Int.right * distance;
                float? freshSpeed = null;
                var expected = prepare(grid, actor, target, false, ref freshSpeed, out _, out var oldPath);
                float expectedSeconds = policy.Seconds;
                var actual = prepare(grid, actor, target, false, ref sharedSpeed, out _, out var newPath);
                Require(expected == actual && policy.Seconds == expectedSeconds
                    && (actual != CharacterSafeReliefApproachSearchStatus.Reachable || oldPath.SequenceEqual(newPath)),
                    "Query-scoped movement speed changed route or projected duration.");
                scopeCases++;
            }
        }
        var speedMarkers = RouteSpeedMarkerNames.Select(name => new ProfilerMarker(name)).ToArray();
        void SampleSpeed(ProfilerMarker marker, bool share)
        {
            using (marker.Auto())
                for (int query = 0; query < 10; query++)
                {
                    float? movementSpeed = null;
                    foreach (int distance in distances)
                    {
                        if (!share) movementSpeed = null;
                        Vector2Int target = origin + Vector2Int.right * distance;
                        Require(build(grid, actor, origin, target, out var route), "Movement-speed fixture is blocked.");
                        routeBufferConsumed += assess(actor, target, route, ref movementSpeed) ? route.Count : 0;
                    }
                }
        }
        var markers = RouteBufferMarkerNames.Select(name => new ProfilerMarker(name)).ToArray();
        void Sample(ProfilerMarker marker, Func<(bool allowed, Queue<GridMoveStep> path)> query)
        {
            using (marker.Auto())
                for (int index = 0; index < 20; index++) routeBufferConsumed += query().path?.Count ?? 0;
        }
        Func<(bool allowed, Queue<GridMoveStep> path)> beforeRecipe = Before, afterRecipe = AfterRecipe;
        RouteBufferProbe = () => {
            policy.Allow = false;
            Sample(markers[0], beforeRecipe); Sample(markers[1], afterRecipe);
            policy.Allow = true;
            Sample(markers[2], beforeRecipe); Sample(markers[3], afterRecipe);
            policy.Allow = false;
            SampleSpeed(speedMarkers[0], false); SampleSpeed(speedMarkers[1], true);
        };
        long counterBefore = GC.GetAllocatedBytesForCurrentThread();
        var calibration = new byte[4096];
        long counterDelta = GC.GetAllocatedBytesForCurrentThread() - counterBefore;
        GC.KeepAlive(calibration);
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "safe-relief-route-buffers.json"),
            JsonConvert.SerializeObject(new { scope = "Controlled actual geometry and actor; original queue+array vs scratch-list materialization recipes share the current geometry/assessment core. CPU/FPS improvement is not claimed.",
                checks = "accepted/rejected assessment; exact route steps; published queue detached across shorter/rejected scratch reuse",
                knownCounterPayload = 4096, counterDelta, threadCounterSupported = counterDelta >= 4096,
                allocationAcceptance = "Native RawFrameDataView metadata and calibration required; unsupported thread counter is not measured zero.",
                nativeQueriesPerMarker = 20, nativeMarkers = RouteBufferMarkerNames,
                scopeCases, resetReleasesScratch = true, movementSpeedNativeMarkers = RouteSpeedMarkerNames,
                movementSpeedQueries = 10, candidatesPerQuery = 3 }, Formatting.Indented));
        Debug.Log("SAFE_RELIEF_ROUTE_BUFFERS=PASS; accepted/rejected results; published route retained; allocation verdict requires native raw metadata");
        Debug.Log("SAFE_RELIEF_SPEED_SCOPE=PASS; six route/duration results; fresh query locals; scratch reset releases references; native allocation pending");
    }

    private sealed class ReservationClock : IGameClock
    {
        public float Time { get; set; }
        public float DeltaTime { get; set; }
        public int FrameCount => 0;
        public bool IsPaused => false;
    }

    private static void VerifyWaterProgressLease(IObjectResolver services, CharacterActor[] actors, string output)
    {
        var clock = new ReservationClock();
        var grid = services.Resolve<IGridSystemProvider>();
        using var items = PhysicalItemDebugScenarios.CreateRuntimeForCrossDomainFixture(grid,
            out _, out _, out var reservations, out var transfers, clock);
        var planner = new CharacterSafeDrinkPlanner(grid, items, services.Resolve<IWorldWaterQuery>(),
            reservations, services.Resolve<IDoorAccessQuery>(), services.Resolve<IEnvironmentWorkPolicy>(),
            new CharacterDeprivationDiagnostics());
        string first = actors[0].Identity.PersistentId, second = actors[1].Identity.PersistentId;
        Vector2Int source = actors[0].GetNowXY() + Vector2Int.right * 8;
        try
        {
            Require(items.SpawnItemAt("resource:clean-water", 10, source,
                WorldItemStackState.Loose, string.Empty, out int spawned) && spawned == 10,
                "Progress water setup failed.");
            Require(planner.TryCreatePlan(actors[0], first, out var moving, out _), "Progress water plan failed.");
            foreach (float time in new[] { 14f, 28f, 42f, 56f })
            {
                clock.Time = time;
                Require(planner.RenewItemReservation(first, moving,
                    time + ItemQuantityReservationService.DefaultLeaseSeconds, out var failure),
                    "Live progress renewal failed: " + failure.Code);
            }
            Require(planner.TryCreatePlan(actors[1], second, out var idle, out _), "Idle comparison water plan failed.");
            Require(!planner.RenewItemReservation(second, moving, 71d, out _),
                "Another actor renewed a foreign plan.");
            clock.Time = 65f;
            Require(transfers.TryConsumeReservedQuantity(moving.ItemReservation.LeaseId, 1, out _)
                && items.GetStacksAt(source, true).Single().Quantity == 9,
                "A moving water claim did not consume exactly one unit after its original deadline.");
            planner.CompleteItemReservation(first, moving.ItemReservation.LeaseId);
            planner.ReleaseForActor(first);
            clock.Time = 72f;
            Require(!planner.RenewItemReservation(second, idle,
                    clock.Time + ItemQuantityReservationService.DefaultLeaseSeconds, out var expired)
                && expired.Code == FailureCode.ItemReservationLeaseExpired
                && !reservations.Revalidate(idle.ItemReservation.LeaseId, out _, out _),
                "Idle water claim was revived past the unchanged lease window.");
            Require(planner.TryCreatePlan(actors[0], first, out var replacement, out _)
                && !planner.RenewItemReservation(first, moving, 87d, out _)
                && reservations.Revalidate(replacement.ItemReservation.LeaseId, out _, out _),
                "A stale water plan renewed or invalidated its replacement.");
            System.IO.File.WriteAllText(System.IO.Path.Combine(output, "safe-drink-progress-lease.json"),
                JsonConvert.SerializeObject(new { progressAt = new[] { 14, 28, 42, 56 }, consumedAt = 65,
                    remainingWater = 9, idleExpiredAt = 72, foreignOwnerRejected = true, stalePlanRejected = true,
                    scope = "Controlled physical planner/lease runtime and clock; callback wiring separately exercised by natural movement. No full-world restore or rendered FPS claim." }, Formatting.Indented));
            Debug.Log("SAFE_DRINK_PROGRESS_LEASE=PASS; progress keeps original claim beyond15/45 seconds; consumes1; idle expires; foreign/stale plans rejected");
        }
        finally
        {
            planner.ReleaseForActor(first); planner.ReleaseForActor(second);
        }
    }

    private static void VerifyRejectedWaterConsumption(IObjectResolver services, CharacterActor[] actors)
    {
        var clock = new ReservationClock();
        using var items = PhysicalItemDebugScenarios.CreateRuntimeForCrossDomainFixture(
            services.Resolve<IGridSystemProvider>(), out _, out _, out var reservations,
            out var transfers, clock);
        CharacterActor first = actors[0], second = actors[1];
        var secondStats = second.Stats.CaptureMoodDeliveryTransactionState();
        float firstThirst = first.Stats.GetConditionValue(CharacterCondition.THIRST);
        Vector2Int position = first.GetNowXY();
        Require(items.SpawnItemAt("resource:clean-water", 10, position,
            WorldItemStackState.Loose, string.Empty, out int spawned) && spawned == 10,
            "Water rejection fixture stock setup failed.");
        var stack = items.GetStacksAt(position, includeStored: true).Single();
        ItemQuantityLease Reserve(CharacterActor actor, long epoch)
        {
            string id = actor.Identity.PersistentId;
            Require(reservations.TryReserve(CharacterSafeDrinkPlanner.ItemReservationOwnerId(id, epoch),
                id, ItemReservationPurpose.PersonalConsumption, "safe-drink:" + id,
                new ItemQuantityReservationRequest(new ItemStackId(stack.StackId), 1, stack.ReservationSignature),
                out var lease, out var failure), "Water rejection reserve failed: " + failure.Code);
            return lease;
        }
        CharacterSafeDrinkPlan Plan(ItemQuantityLease lease) => new(
            CharacterSafeDrinkTargetKind.ItemStack, position, position, null, stack.StackId,
            itemReservation: new WorldItemReservedStackQuantity(stack.StackId, stack.ItemId, 1,
                position, WorldItemHaulDestinationKind.Warehouse, string.Empty,
                lease.leaseId, lease.ownerOperationId));
        var expired = Reserve(first, 9001);
        clock.Time = 14f;
        var live = Reserve(second, 9002);
        clock.Time = 16f;
        var outbox = new CharacterWaterPublicationOutbox(services.Resolve<IUiClock>(),
            services.Resolve<CharacterDeprivationStateStore>(), services.Resolve<IDomainFactPublisher>(),
            services.Resolve<IDomainFactRecoveryPublisher>(), services.Resolve<IGameEventBus>());
        var consumer = new CharacterWaterConsumptionCoordinator(items, transfers,
            services.Resolve<IWorldWaterQuery>(), services.Resolve<ICharacterNeedBalanceRuntime>(),
            services.Resolve<IGameCalendar>(), outbox);
        try
        {
            Require(!consumer.TryConsumeReservedItem(first, Plan(expired)),
                "An expired water lease was consumed.");
            bool otherRetained = reservations.Revalidate(live.leaseId, out var retained, out var rejected);
            Require(otherRetained && retained.remainingQuantity == 1,
                "Rejected water consumption invalidated another actor's live lease: " + rejected.Code);
            Require(items.GetStacksAt(position, true).Single().Quantity == 10
                && first.Stats.GetConditionValue(CharacterCondition.THIRST) == firstThirst,
                "Rejected water consumption changed physical stock or thirst.");
            Require(consumer.TryConsumeReservedItem(second, Plan(live))
                && items.GetStacksAt(position, true).Single().Quantity == 9
                && !reservations.Revalidate(live.leaseId, out _, out _),
                "The other actor's valid water lease could not consume exactly one unit.");
            Debug.Log("WATER_REJECTED_CONSUMPTION=PASS; expired lease rejected; other lease retained; stock and thirst unchanged on rejection; valid consume exactly1");
        }
        finally
        {
            second.Stats.RestoreMoodDeliveryTransactionState(secondStats);
            reservations.Release(expired.leaseId, ItemReservationReleaseReason.Cancelled);
            reservations.Release(live.leaseId, ItemReservationReleaseReason.Cancelled);
        }
    }

    private static object VerifyWaterTravelReservations(IObjectResolver services, Grid grid, CharacterActor[] actors)
    {
        Require(actors.Length >= 5, "Water travel fixture needs five actual actors.");
        var items = PhysicalItemDebugScenarios.CreateRuntimeForCrossDomainFixture(
            services.Resolve<IGridSystemProvider>(), out _, out _,
            out ItemQuantityReservationService reservations, out _);
        var planner = new CharacterSafeDrinkPlanner(services.Resolve<IGridSystemProvider>(), items,
            services.Resolve<IWorldWaterQuery>(), reservations, services.Resolve<IDoorAccessQuery>(),
            services.Resolve<IEnvironmentWorkPolicy>(), new CharacterDeprivationDiagnostics());
        var people = actors.Take(5).ToArray();
        var ids = people.Select(actor => actor.Identity.PersistentId).ToArray();
        var starts = people.Select(actor => actor.transform.position).ToArray();
        var brokers = people.Select(actor => actor.PathSearchBroker as GridPathSearchBroker).ToArray();
        Require(brokers.All(broker => broker != null), "Water travel fixture requires actual path brokers.");
        var deterministic = brokers.Select(broker => broker.DeterministicSearchForDiagnostics).ToArray();
        Vector2Int source = new(people.Max(actor => actor.GetNowXY().x) + 8, 0);
        var plans = new CharacterSafeDrinkPlan[5];
        try
        {
            foreach (var broker in brokers) broker.ConfigureDeterministicSearchForDiagnostics(true);
            Require(grid.IsWalkable(source) && grid.IsWalkable(source + Vector2Int.left)
                && grid.IsWalkable(source + Vector2Int.right), "Water travel fixture approach cells missing.");
            Require(items.SpawnItemAt("resource:clean-water", 100, source,
                WorldItemStackState.Loose, string.Empty, out int spawned) && spawned == 100,
                "Water travel stock setup failed.");
            for (int index = 0; index < 4; index++)
            {
                Require(planner.TryCreateTravelPlan(people[index], ids[index], out plans[index], out var pending)
                    && pending == CharacterSafeDrinkPendingKind.None && plans[index].TargetPosition == source,
                    "Distant water travel failed: " + pending);
                Require(!planner.OwnsApproach(ids[index], plans[index].ApproachPosition),
                    "A distant traveller monopolized a drinking cell.");
                Require(planner.TryReserveArrivalApproach(people[index], ids[index], plans[index], out var distant)
                        == CharacterSafeReliefApproachSearchStatus.TravelRequired
                    && distant.ItemReservation.LeaseId == plans[index].ItemReservation.LeaseId
                    && !planner.OwnsApproach(ids[index], distant.ApproachPosition),
                    "Distant arrival acquired a cell or replaced its water lease.");
            }
            people[4].transform.position = grid.GetWorldPos(source + Vector2Int.left);
            CharacterSafeDrinkPlan nearby = default;
            Require(planner.TryCreateTravelPlan(people[4], ids[4], out plans[4], out _)
                && planner.TryReserveArrivalApproach(people[4], ids[4], plans[4], out nearby)
                    == CharacterSafeReliefApproachSearchStatus.Reachable
                && planner.OwnsApproach(ids[4], nearby.ApproachPosition),
                "Nearby actor was blocked by distant item reservations.");
            plans[4] = nearby;
            for (int index = 0; index < 2; index++)
            {
                people[index].transform.position = grid.GetWorldPos(source + Vector2Int.right * index);
                Require(planner.TryReserveArrivalApproach(people[index], ids[index], plans[index], out var arrival)
                        == CharacterSafeReliefApproachSearchStatus.Reachable
                    && (arrival.Path?.Count ?? 0) <= 1
                    && arrival.ItemReservation.LeaseId == plans[index].ItemReservation.LeaseId,
                    "Near arrival did not retain its water lease/final-step limit.");
                plans[index] = arrival;
            }
            Require(planner.TryReserveArrivalApproach(people[2], ids[2], plans[2], out _)
                    == CharacterSafeReliefApproachSearchStatus.TemporarilyOccupied
                && reservations.Revalidate(plans[2].ItemReservation.LeaseId, out _, out _),
                "Occupied approach lost the waiting actor's item or was double-owned.");
            planner.ReleaseForActor(ids[0]);
            Require(!reservations.Revalidate(plans[0].ItemReservation.LeaseId, out _, out _)
                && planner.OwnsApproach(ids[1], plans[1].ApproachPosition)
                && planner.OwnsApproach(ids[4], plans[4].ApproachPosition),
                "Cancellation retained its lease or released another approach.");
            Require(planner.TryReserveArrivalApproach(people[2], ids[2], plans[2], out var farther)
                    == CharacterSafeReliefApproachSearchStatus.TravelRequired
                && !planner.OwnsApproach(ids[2], farther.ApproachPosition),
                "Release let a distant actor reacquire the cell before arrival.");
            people[2].transform.position = grid.GetWorldPos(source);
            Require(planner.TryReserveArrivalApproach(people[2], ids[2], plans[2], out var acquired)
                    == CharacterSafeReliefApproachSearchStatus.Reachable
                && planner.OwnsApproach(ids[2], acquired.ApproachPosition),
                "Released approach could not be acquired locally.");
            plans[2] = acquired;
            planner.Release(ids[3], acquired.ApproachPosition);
            Require(planner.OwnsApproach(ids[2], acquired.ApproachPosition)
                && reservations.Revalidate(acquired.ItemReservation.LeaseId, out _, out _),
                "Another actor's cancellation released the current consumer.");
            Require(planner.TryReserveArrivalApproach(people[3], ids[3], plans[3], out _)
                    == CharacterSafeReliefApproachSearchStatus.Invalid
                && planner.OwnsApproach(ids[2], acquired.ApproachPosition),
                "A cancelled water lease acquired an arrival cell.");
            Require(items.GetStacksAt(source, true).Sum(stack => stack.Quantity) == 100,
                "Travel/arrival commands consumed physical water.");
            foreach (string id in ids) planner.ReleaseForActor(id);
            Require(items.GetStacksAt(source, true).Sum(stack => stack.AvailableQuantity) == 100,
                "Cancellation left water quantity reserved.");
            people[0].transform.position = grid.GetWorldPos(source);
            Require(planner.TryCreateTravelPlan(people[0], ids[0], out var targetAllowed, out _),
                "Excluded-target arrival setup failed.");
            var targetExcluded = new CharacterSafeDrinkPlan(targetAllowed.Kind, targetAllowed.TargetPosition,
                targetAllowed.ApproachPosition, targetAllowed.Path, targetAllowed.TargetId,
                targetAllowed.Facility, targetAllowed.ItemReservation, includeTarget: false);
            Require(planner.TryReserveArrivalApproach(people[0], ids[0], targetExcluded, out var adjacent)
                    == CharacterSafeReliefApproachSearchStatus.Reachable
                && !adjacent.IncludeTarget && adjacent.ApproachPosition != source,
                "Arrival discarded the target-cell exclusion used by stored stock and deep water.");
            planner.ReleaseForActor(ids[0]);
            Require(items.GetStacksAt(source, true).Sum(stack => stack.AvailableQuantity) == 100,
                "Excluded-target arrival changed physical water or retained a lease.");
            return new { passed = true, distantTravellers = 4, sourceQuantity = 100,
                nearbyAdmission = true, finalPathStepsAtMost = 1, originalItemLeaseRetained = true,
                occupiedExclusive = true, cancellationAndForeignOwner = true, targetCellExclusion = true,
                scope = "Actual planner/grid/actors and isolated physical stock while paused; positions and broker settings restored. Natural runner movement/consume measured separately; no whole-world restore claim." };
        }
        finally
        {
            foreach (string id in ids) planner.ReleaseForActor(id);
            for (int index = 0; index < people.Length; index++)
            {
                people[index].transform.position = starts[index];
                brokers[index].ConfigureDeterministicSearchForDiagnostics(deterministic[index]);
            }
            items.Dispose();
        }
    }

    private static (Action Probe, Action Release) VerifyBusyWaterApproaches(IObjectResolver services, CharacterActor[] actors, bool measureBusyOnly = false, bool verifyCrossFloor = false)
    {
        var gridProvider = services.Resolve<IGridSystemProvider>();
        var items = PhysicalItemDebugScenarios.CreateRuntimeForCrossDomainFixture(
            gridProvider, out _, out _, out ItemQuantityReservationService reservations, out var transfers);
        var diagnostics = new CharacterDeprivationDiagnostics();
        var planner = new CharacterSafeDrinkPlanner(gridProvider, items,
            services.Resolve<IWorldWaterQuery>(), reservations,
            services.Resolve<IDoorAccessQuery>(), services.Resolve<IEnvironmentWorkPolicy>(), diagnostics);
        Require(actors.Length >= 8, "Water approach fixture requires eight actual actors.");
        CharacterActor[] participants = actors.Take(8).ToArray();
        string[] ids = participants.Select(actor => actor.Identity.PersistentId).ToArray();
        Vector2Int near = new(participants.Take(5).Max(actor => actor.GetNowXY().x) + 8, 0);
        Vector2Int far = near + Vector2Int.right * 20;
        bool retained = false;
        void Release()
        {
            foreach (string id in ids) planner.ReleaseForActor(id);
            items.Dispose();
        }
        try
        {
            Require(items.SpawnItemAt("resource:clean-water", 100, near,
                WorldItemStackState.Loose, string.Empty, out int nearSpawned) && nearSpawned == 100,
                "Busy-water near stock setup failed.");
            Vector2Int firstOwnedApproach = default;
            for (int index = 0; index < 3; index++)
            {
                Require(planner.TryCreatePlan(participants[index], ids[index], out var plan, out CharacterSafeDrinkPendingKind pending)
                    && pending == CharacterSafeDrinkPendingKind.None && plan.TargetPosition == near,
                    "Busy-water initial approach plan failed: " + diagnostics.LastSafeReliefPlanFailureDetail);
                if (index == 0) firstOwnedApproach = plan.ApproachPosition;
            }
            Require(!planner.TryCreatePlan(participants[3], ids[3], out _, out CharacterSafeDrinkPendingKind allBusy)
                && allBusy == CharacterSafeDrinkPendingKind.ApproachOccupied && !planner.HasReservation(ids[3]),
                "All occupied approaches must retain pending without stealing a claim.");
            if (measureBusyOnly)
            {
                void Query()
                {
                    Require(!planner.TryCreatePlan(participants[3], ids[3], out _, out CharacterSafeDrinkPendingKind blocked)
                        && blocked == CharacterSafeDrinkPendingKind.ApproachOccupied && !planner.HasReservation(ids[3]),
                        "Measured occupied query changed result or acquired an unavailable approach.");
                    routeBufferConsumed += (int)blocked;
                }
                retained = true;
                return (() => {
                    for (int warm = 0; warm < 10; warm++) Query();
                    using (BusyApproachMarker.Auto()) for (int repeat = 0; repeat < 20; repeat++) Query();
                }, Release);
            }
            Require(gridProvider.TryGetGrid(out Grid ownedGrid)
                && planner.TryFindReservableWaterStack(ownedGrid, participants[0], ids[0],
                    out _, out Vector2Int ownedApproach, out _, out CharacterSafeDrinkPendingKind ownedPending,
                    countSafeReliefPlan: false)
                && ownedPending == CharacterSafeDrinkPendingKind.None && ownedApproach == firstOwnedApproach
                && ids.Take(3).All(planner.HasReservation),
                "An owned approach query changed its selected position or another actor's claim.");
            Debug.Log("SAFE_DRINK_OWNED_APPROACH=PASS; owned position and other claims retained");
            var clock = new ReservationClock();
            var state = new CharacterDeprivationStateStore(new DungeonRuntimeAggregateRootStore());
            var outbox = new CharacterWaterPublicationOutbox(services.Resolve<IUiClock>(), state,
                services.Resolve<IDomainFactPublisher>(), services.Resolve<IDomainFactRecoveryPublisher>(),
                services.Resolve<IGameEventBus>());
            var runner = new CharacterSafeReliefRunner(items, transfers, services.Resolve<IWorldWaterQuery>(),
                clock, services.Resolve<ICharacterNeedBalanceRuntime>(), state, planner,
                new CharacterEmergencyMovement(gridProvider, state), diagnostics, services.Resolve<IGameCalendar>(), outbox);
            var waitActor = participants[3];
            var oldAction = waitActor.Brain.bestAction;
            var actionSet = ScriptableObject.CreateInstance<AIDrink>();
            var actorId = new CharacterId(ids[3]);
            try
            {
                waitActor.Brain.SetSelectedActionForDebug(new AIAction(actionSet, AIActionPlan.None));
                int failures = diagnostics.SafeReliefPlanFailures;
                Require(runner.TryStart(waitActor, emergency: false, out _)
                    && runner.IsRunning(actorId) && !runner.IsActive(actorId)
                    && state.Ensure(actorId).nextSafeReliefAttemptAt == CharacterSafeDrinkPlanner.GetRetryDelay(ids[3])
                    && diagnostics.SafeReliefPlanFailures == failures,
                    "Occupied routine water approach must acquire the authored retry, not active per-frame planning or a failure.");
                int attempts = diagnostics.SafeReliefPlanSearchPending;
                Require(runner.TryStart(waitActor, emergency: false, out _)
                    && diagnostics.SafeReliefPlanSearchPending == attempts
                    && ids.Take(3).All(planner.HasReservation),
                    "An owned retry replanned before its timer or stole another actor's approach.");
                Debug.Log("SAFE_RELIEF_AVAILABILITY_RETRY=PASS; occupied kind; authored timer owns wait; no active planning; repeated request skips planning; other claims retained");
                runner.Reset();
                Require(waitActor.Brain.TryBeginExternallyDrivenAction("survival:safe-relief",
                    CharacterActionIntentKind.EmergencyNeed, "QA hydration planning", "waiting", string.Empty,
                    out var intent), "Emergency availability retry fixture could not own its intent.");
                var continuation = (IEnumerator)typeof(CharacterSafeReliefRunner)
                    .GetMethod("ContinueEmergencyPlanning", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(runner, new object[] { waitActor, actorId, intent });
                try
                {
                    int before = diagnostics.SafeReliefPlanSearchPending;
                    Require(continuation.MoveNext() && continuation.MoveNext()
                        && diagnostics.SafeReliefPlanSearchPending == before + 1,
                        "Emergency occupied fixture did not enter pending planning.");
                    int observed = diagnostics.SafeReliefPlanSearchPending;
                    float delay = CharacterSafeDrinkPlanner.GetRetryDelay(ids[3]);
                    clock.DeltaTime = delay / 4f;
                    for (int frame = 0; frame < 3; frame++)
                    {
                        clock.Time += clock.DeltaTime;
                        Require(continuation.MoveNext(), "Emergency intent retired during its availability wait.");
                    }
                    clock.DeltaTime = 0f;
                    Require(continuation.MoveNext() && continuation.MoveNext()
                        && diagnostics.SafeReliefPlanSearchPending == observed,
                        "Emergency availability was requeried before its timer or during pause.");
                    clock.DeltaTime = delay / 2f; clock.Time += clock.DeltaTime;
                    Require(continuation.MoveNext() && diagnostics.SafeReliefPlanSearchPending == observed + 1
                        && ids.Take(3).All(planner.HasReservation)
                        && items.GetStacksAt(near, true).Sum(stack => stack.Quantity) == 100,
                        "Emergency availability did not retry after game time or changed another owner/stock.");
                    observed = diagnostics.SafeReliefPlanSearchPending;
                    waitActor.Brain.EndExternallyDrivenAction(intent, clearFailures: false);
                    clock.DeltaTime = delay + 1f; clock.Time += clock.DeltaTime;
                    Require(!continuation.MoveNext() && diagnostics.SafeReliefPlanSearchPending == observed
                        && ids.Take(3).All(planner.HasReservation),
                        "Cancelled emergency intent queried again at its retry deadline or stole another claim.");
                    Debug.Log("SAFE_RELIEF_EMERGENCY_AVAILABILITY_RETRY=PASS; occupied requery cadence; pause; retry; cancellation at deadline; other claims and physical stock retained");
                }
                finally
                {
                    (continuation as IDisposable)?.Dispose();
                    if (waitActor.Brain.IsExternalIntentCurrent(intent))
                        waitActor.Brain.EndExternallyDrivenAction(intent, clearFailures: false);
                    clock.DeltaTime = 0f;
                }
            }
            finally
            {
                runner.ReleaseActor(actorId);
                runner.Reset();
                waitActor.Brain.SetSelectedActionForDebug(oldAction);
                UnityEngine.Object.DestroyImmediate(actionSet);
            }
            if (verifyCrossFloor)
            {
                Require(gridProvider.TryGetGrid(out Grid crossFloorGrid), "Cross-floor water grid missing.");
                Vector2Int upper = Enumerable.Range(1, crossFloorGrid.width - 2)
                    .Select(x => new Vector2Int(x, 1))
                    .Where(position => crossFloorGrid.IsWalkable(position))
                    .OrderBy(position => Mathf.Abs(position.x - near.x)).First();
                Require(items.SpawnItemAt("resource:clean-water", 100, upper,
                    WorldItemStackState.Loose, string.Empty, out int upperSpawned) && upperSpawned == 100,
                    "Cross-floor water stock setup failed.");
                var broker = participants[3].PathSearchBroker as GridPathSearchBroker;
                Require(broker != null, "Cross-floor water requires the real path broker.");
                bool deterministicBefore = broker.DeterministicSearchForDiagnostics;
                try
                {
                    // Setup is paused; only this controlled check uses an unbounded exact search.
                    broker.ConfigureDeterministicSearchForDiagnostics(true);
                    Require(planner.TryCreatePlan(participants[3], ids[3], out var upperPlan,
                        out CharacterSafeDrinkPendingKind upperPending)
                        && upperPending == CharacterSafeDrinkPendingKind.None && upperPlan.TargetPosition == upper
                        && upperPlan.Path != null && upperPlan.Path.Any(step => step.From.y != step.To.y)
                        && ids.Take(3).All(planner.HasReservation),
                        "Occupied local water blocked real stairs to available upper water: "
                            + diagnostics.LastSafeReliefPlanFailureDetail);
                    Require(items.GetStacksAt(near, true).Sum(stack => stack.Quantity) == 100
                        && items.GetStacksAt(upper, true).Sum(stack => stack.Quantity) == 100,
                        "Cross-floor planning consumed or lost physical water.");
                    Debug.Log($"SAFE_DRINK_CROSS_FLOOR=PASS; localClaims=3; target={upper}; "
                        + $"steps={upperPlan.Path.Count}; verticalSteps={upperPlan.Path.Count(step => step.From.y != step.To.y)}; stockUnchanged=true");
                }
                finally
                {
                    planner.ReleaseForActor(ids[3]);
                    broker.ConfigureDeterministicSearchForDiagnostics(deterministicBefore);
                }
            }
            Require(items.SpawnItemAt("resource:clean-water", 100, far,
                WorldItemStackState.Loose, string.Empty, out int farSpawned) && farSpawned == 100,
                "Busy-water alternate stock setup failed.");
            Require(planner.TryCreatePlan(participants[3], ids[3], out var alternative, out CharacterSafeDrinkPendingKind alternatePending)
                && alternatePending == CharacterSafeDrinkPendingKind.None && alternative.TargetPosition == far
                && ids.Take(3).All(planner.HasReservation),
                "A busy nearest water point blocked a reachable alternative or lost an existing claim.");
            planner.ReleaseForActor(ids[0]);
            Require(planner.TryCreatePlan(participants[4], ids[4], out var released, out CharacterSafeDrinkPendingKind releasedPending)
                && releasedPending == CharacterSafeDrinkPendingKind.None && released.TargetPosition == near
                && planner.HasReservation(ids[3]),
                "A released near approach was not reused or an alternate owner's claim was stolen.");
            Debug.Log("SAFE_DRINK_BUSY_APPROACH=PASS; all-busy pending; alternative stock; released near reused; claims retained");
            int beforeAdditionalClaims = planner.ApproachReleaseVersion;
            for (int index = 5; index < 7; index++)
            {
                bool foundFar = planner.TryCreatePlan(participants[index], ids[index], out var farPlan,
                    out CharacterSafeDrinkPendingKind farPending);
                if (!foundFar && farPending == CharacterSafeDrinkPendingKind.ApproachOccupied) break;
                Require(foundFar && farPending == CharacterSafeDrinkPendingKind.None
                    && farPlan.TargetPosition == far, "Release-wake fixture did not fill the other far approaches.");
            }
            Require(planner.ApproachReleaseVersion == beforeAdditionalClaims,
                "Taking an approach signalled that another approach was released.");
            var earlyActor = participants[7]; var earlyId = new CharacterId(ids[7]);
            var earlyOldAction = earlyActor.Brain.bestAction;
            Require(earlyActor.Brain.TryBeginExternallyDrivenAction("survival:safe-relief",
                CharacterActionIntentKind.EmergencyNeed, "QA hydration release wake", "waiting", string.Empty,
                out var earlyIntent), "Release-wake fixture could not own its intent.");
            var earlyContinuation = (IEnumerator)typeof(CharacterSafeReliefRunner)
                .GetMethod("ContinueEmergencyPlanning", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(runner, new object[] { earlyActor, earlyId, earlyIntent });
            try
            {
                clock.DeltaTime = 0f;
                int pendingBefore = diagnostics.SafeReliefPlanSearchPending;
                Require(earlyContinuation.MoveNext() && earlyContinuation.MoveNext()
                    && diagnostics.SafeReliefPlanSearchPending == pendingBefore + 1,
                    "Release-wake fixture did not wait on all available approaches.");
                int pendingNow = diagnostics.SafeReliefPlanSearchPending;
                Require(earlyContinuation.MoveNext() && diagnostics.SafeReliefPlanSearchPending == pendingNow,
                    "Unchanged approach ownership woke an availability wait.");
                int releaseBefore = planner.ApproachReleaseVersion;
                planner.ReleaseForActor(ids[1]);
                Require(planner.ApproachReleaseVersion == releaseBefore + 1,
                    "A real approach release did not signal its waiting consumers.");
                planner.ReleaseForActor(ids[1]);
                Require(planner.ApproachReleaseVersion == releaseBefore + 1,
                    "A repeated absent release signalled a second availability change.");
                int starts = diagnostics.SafeReliefActionsStarted;
                Require(earlyContinuation.MoveNext()
                    && (diagnostics.SafeReliefActionsStarted == starts + 1
                        || diagnostics.SafeReliefPlanSearchPending == pendingNow + 1)
                    && planner.HasReservation(ids[2]) && planner.HasReservation(ids[4])
                    && items.GetStacksAt(near, true).Sum(stack => stack.Quantity) == 100
                    && items.GetStacksAt(far, true).Sum(stack => stack.Quantity) == 100,
                    "Approach release did not wake the next continuation before its timer, or changed other claims/stock.");
                Debug.Log("SAFE_RELIEF_APPROACH_RELEASE_WAKE=PASS; reserve does not wake; real release wakes next continuation with zero elapsed time; repeated release ignored; other claims and physical stock retained");
            }
            finally
            {
                (earlyContinuation as IDisposable)?.Dispose();
                if (earlyActor.Brain.IsExternalIntentCurrent(earlyIntent))
                    earlyActor.Brain.EndExternallyDrivenAction(earlyIntent, clearFailures: false);
                runner.ReleaseActor(earlyId); runner.Reset();
                earlyActor.Brain.SetSelectedActionForDebug(earlyOldAction);
            }
            return default;
        }
        finally
        {
            if (!retained) Release();
        }
    }


    private static void VerifyContentRequirementSelection(IObjectResolver services, CharacterActor[] actors)
    {
        var evaluator = services.Resolve<IContentRequirementEvaluator>();
        var snapshot = new RunMilestoneEvaluationSnapshot { AbsoluteDay = 1 };
        snapshot.WorldFlags.Add("flag:qa:requirement-ready");
        var worldOnly = new V20ContentRequirementSet { requiredFlags = new() { "flag:qa:requirement-ready" } };
        Require(evaluator.TryEvaluate(worldOnly, snapshot, null, out _), "World-only requirement did not pass.");
        worldOnly.requiredFlags.Add("flag:qa:requirement-missing");
        Require(!evaluator.TryEvaluate(worldOnly, snapshot, null, out _), "Missing world flag was ignored.");
        Require(!evaluator.TryEvaluate(new V20ContentRequirementSet(), null, null, out _), "Missing world snapshot was accepted.");
        var facility = new V20ContentRequirementSet { facilities = new() {
            new V20FacilityRequirement { capabilityId = "qa-unsupported-capability", mustBeOperational = true, minimumCount = 1 } } };
        Require(!evaluator.TryEvaluate(facility, snapshot, null, out _), "Unsupported facility requirement was ignored.");

        CharacterId id = CharacterPersistentIdentity.Require(actors[0]);
        Require(services.Resolve<ICharacterLifeQuery>().TryGet(id, out var life), "Native requirement fixture has no life record.");
        var criterion = new V20CharacterRequirement {
            minimumLifeStage = life.LifeStage, maximumLifeStage = life.LifeStage, minimumHealth = 0
        };
        var character = new V20ContentRequirementSet { characters = new() { criterion } };
        string[] selected = { id.Value };
        Require(evaluator.TryEvaluate(character, snapshot, selected, out _), "Native stage/health requirement did not pass.");
        Require(!evaluator.TryEvaluate(character, snapshot, new[] { "character:qa:missing-required" }, out _),
            "Missing selected resident was substituted.");
        criterion.minimumHealth = Mathf.CeilToInt(actors[0].CurrentHealth) + 1;
        Require(!evaluator.TryEvaluate(character, snapshot, selected, out _), "Health boundary was ignored.");
        criterion.minimumHealth = 0;
        criterion.requiredTraitId = "trait:qa:missing-required";
        Require(!evaluator.TryEvaluate(character, snapshot, selected, out _), "Missing required trait was accepted.");
        criterion.requiredTraitId = string.Empty;
        criterion.excludedTraitId = "trait:qa:missing-required";
        Require(evaluator.TryEvaluate(character, snapshot, selected, out _), "Absent excluded trait rejected the resident.");
        criterion.excludedTraitId = string.Empty;
        character.characters.Add(criterion);
        Require(!evaluator.TryEvaluate(character, snapshot, selected, out _), "One resident filled two character requirement slots.");
        Debug.Log("CONTENT_REQUIREMENT_SELECTION_PASS; nativePopulation=300; world/facility/stage/health/identity/trait/uniqueSlot=preserved");
    }

    private static void VerifyFestivalAnnouncementPrefilter(IGameCalendar calendar)
    {
        Require(calendar.Day == 1 && calendar.Year == 1, "Announcement fixture requires the initial date.");
        var due = ScriptableObject.CreateInstance<FestivalDefinitionSO>();
        var later = ScriptableObject.CreateInstance<FestivalDefinitionSO>();
        try
        {
            due.festivalId = "festival:qa-announcement-due";
            due.displayName = "QA announcement due";
            due.dayOfSeason = 1;
            later.festivalId = "festival:qa-announcement-later";
            later.displayName = "QA announcement later";
            later.dayOfSeason = 30;
            var probe = new FestivalAnnouncementProbe(due, later);
            var events = new GameEventBus();
            int alerts = 0;
            using var observed = events.Subscribe<EventAlertRequestedEvent>(_ => alerts++);
            using var adapter = new FestivalVenueAlertApplicationAdapter(probe, probe, calendar, events);
            adapter.Start();
            Require(probe.Previews == 1 && alerts == 1 && probe.LastFestivalId == due.StableId,
                "Only the due festival should build and publish its preview.");
            events.Publish(new OperatingDayStartedEvent(2));
            Require(probe.Previews == 1 && alerts == 1,
                "A day without announcements built an expensive venue preview or published an alert.");
            probe.OccurrenceExists = true;
            events.Publish(new OperatingDayStartedEvent(1));
            Require(probe.Previews == 1 && alerts == 1,
                "An existing occurrence rebuilt a venue preview or published a duplicate alert.");
            Debug.Log("FESTIVAL_ANNOUNCEMENT_PREFILTER_PASS; duePreviewAndAlert=1; otherDayPreview=0; existingOccurrencePreview=0");
        }
        finally { UnityEngine.Object.DestroyImmediate(due); UnityEngine.Object.DestroyImmediate(later); }
    }

    private sealed class FestivalAnnouncementProbe : IFestivalDefinitionCatalog, IFestivalExecutionQuery
    {
        internal FestivalAnnouncementProbe(params FestivalDefinitionSO[] definitions) => All = definitions;
        public IReadOnlyList<FestivalDefinitionSO> All { get; }
        public IReadOnlyList<FestivalExecutionOccurrenceSaveData> Occurrences => Array.Empty<FestivalExecutionOccurrenceSaveData>();
        public bool OccurrenceExists { get; set; }
        public int Previews { get; private set; }
        public string LastFestivalId { get; private set; }
        public FestivalDefinitionSO Require(string id) => All.Single(value => value.StableId == id);
        public bool HasOccurrence(string id) => OccurrenceExists;
        public FestivalExecutionPreview BuildPreview(string id, int year)
        {
            Previews++;
            LastFestivalId = id;
            return new FestivalExecutionPreview { OccurrenceId = FestivalExecutionRules.OccurrenceId(id, year),
                AnnouncementAbsoluteDay = FestivalExecutionRules.AnnouncementAbsoluteDay(Require(id), year) };
        }
    }

    private static void Require(bool condition, string failure)
    { if (!condition) throw new InvalidOperationException(failure); }
}
