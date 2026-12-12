#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Internal;
using VContainer.Unity;
using Debug = UnityEngine.Debug;

// Explicit QA entry only. Measures the current production scene on the isolated
// headless desktop; never reports rendered FPS or edits a player save/scene.
[InitializeOnLoad]
public static class PerformanceAuditBatch
{
    private const string Key = "DungeonStory.PerformanceAudit.";
    private static readonly Stack<IEnumerator> Work = new();
    private static readonly ProfilerMarker QueryCalibrationMarker = new(ProfilerCategory.Scripts, GameplayQueryCostCollector.CalibrationName);
    private static readonly List<string> Errors = new();
    private static readonly List<IDisposable> Resources = new();
    private static int lastFrame = -1;
    private static bool finishing;
    private static bool allocationRecorderCalibrated;
    private static bool ProfileOnly => SessionState.GetBool(Key + "profileOnly", false);
    private static IObjectResolver gameplay;
    private static Action filteredItemProbe;
    private static Action worldSignalProbe;
    private static Action treatmentSelectionProbe;
    private static Action apparelPolicyProbe;
    private static Action physicsCallbackProbe;
    private static Action skillRequestProbe;
    private static Action skillPendingProbe;
    private static Action massValueProbe;
    private static string Output => Path.GetDirectoryName(DungeonPersistencePaths.Root);
    public static void RunFluidOwnerQueryForBatch()
    {
        try
        {
            Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
                "Fluid owner query verification requires isolated batch persistence.");
            Write("fluid-owner-query.json", FluidFacilityInputOwnerDebugContract.VerifyOwnerScopedManualQuery());
            Debug.Log("FLUID_OWNER_QUERY=PASS");
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }
    public static void RunSpawnDiagnosisForBatch()
    {
        try
        {
            Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
                "Spawn diagnosis verification requires isolated batch persistence.");
            Write("spawn-diagnosis-query.json", CustomerAiDebugScenarios.VerifyDiscardedSpawnDiagnosis());
            Debug.Log("SPAWN_DIAGNOSIS_QUERY=PASS");
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }
    public static void RunFactionRelationshipForBatch()
    {
        try
        {
            Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
                "Faction relationship verification requires isolated batch persistence.");
            Write("faction-relationship-values.json", V20CampaignDebugScenarios.VerifyFactionRelationshipValues());
            Debug.Log("FACTION_RELATIONSHIP_VALUES=PASS");
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }
    public static void RunRoomWeatherForBatch()
    {
        try
        {
            Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
                "Room weather verification requires isolated batch persistence.");
            Write("room-weather-query.json", RoomEnvironmentDebugScenarios.VerifyWeatherValueQueries());
            Debug.Log("ROOM_WEATHER_QUERY=PASS");
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }
    public static void RunThermalContextForBatch()
    {
        try
        {
            Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
                "Thermal context verification requires isolated batch persistence.");
            Write("thermal-context-batch.json", ThermalReadProjectionOptimizationVerifier.VerifyConditionalContextBatch().ToString());
            Debug.Log("THERMAL_CONTEXT_BATCH=PASS");
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }
    public static void RunMinimumMoveCostBoundariesForBatch()
    {
        try
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Minimum-cost boundaries require batch mode.");
            OperationalPopulationEditorChecks.RunMinimumMoveCostBoundariesForBatch();
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorApplication.Exit(1);
        }
    }
    private static readonly string[] EngineMarkers = {
        "Main Thread", "PlayerLoop", "EditorLoop", "FixedUpdate.Physics2DFixedUpdate",
        "Physics2D.Simulate", "Physics2D.ProcessContacts", "Physics.Simulate",
        "GC.Collect", "GC.Incremental", "WaitForTargetFPS", "Semaphore.WaitForSignal",
        "JobHandle.Complete", "Gfx.WaitForPresentOnGfxThread", "Camera.Render"
    };
    private static readonly string[] Markers = {
        "GameCalendar.MidnightState", "GameCalendar.DayEnded", "GameCalendar.DayStarted", "GameCalendar.ClockState",
        "Life.AdvanceDaily", "Life.CelebrationDaily", "Life.GriefDaily",
        "WorldItems.PhysicalCapture", "WorldItems.PhysicalCapture.Validate",
        "Main Thread", "GC Allocated In Frame", "GC.Collect",
        "GameCalendarRuntime.Tick", "DungeonAutosaveService.Tick",
        "StaffDiscontent.Daily", "StaffDiscontent.ProcessStaff", "StaffDiscontent.ProcessState",
        "StaffDiscontent.BeforeState", "StaffDiscontent.Recovery",
        "StaffDiscontent.Publish.Stage", "StaffDiscontent.Publish.Commit", "StaffDiscontent.Notification",
        "StaffDiscontent.Notification.Find", "StaffDiscontent.Notification.Activity", "StaffDiscontent.Notification.Alert",
        "StaffDiscontent.AutoSuppress", "CharacterActivity.Log", "CharacterActivity.Progression",
        "ActivityLog.ImmediateTemplate", "ActivityLog.NarrativeRequest",
        "ActivityLog.Observer.Social", "ActivityLog.Observer.Dialogue", "ActivityLog.Observer.Feedback", "ActivityLog.MoodApplication",
        "SocialRumor.Event.Prompt", "SocialRumor.Prompt.Facilities", "SocialRumor.Prompt.Context", "SocialRumor.Submit",
        "SocialRumor.Spread", "SocialRumor.Hear", "Survival.WitnessMood",
        "CharacterNarrative.Record.Ledger", "CharacterNarrative.Record.DraftUnlocks",
        "CharacterNarrative.Record.Passives", "CharacterNarrative.Record.Changed",
        "StaffDiscontent.Rollback.Capture", "StaffDiscontent.Rollback.Records", "StaffDiscontent.Rollback.Psychosocial",
        "Narrative.Daily", "Narrative.Daily.World", "Narrative.Daily.Lookup", "Narrative.Daily.Background",
        "Narrative.Daily.ActiveAmbition", "Narrative.Daily.SelectAmbition", "Narrative.Ambition.Transition",
        "Survival.Daily", "Content.Daily", "Content.Owners.Capture", "Content.Owners.Fingerprint",
        "Content.Character.MoodCapture", "Content.Character.ProgressionCapture", "Content.Character.SocialCapture",
        "CharacterAiScheduler.ProcessAiBudget", "CharacterStatMaintenanceRuntime.Tick",
        "CharacterStats.EnsureDefaults", "CharacterStats.Mood.ValueUpdate", "CharacterStats.Mood.SnapshotUpdate",
        "Environment.Field.Tick", "Environment.CharacterExposure.Tick", "RoomLayoutCache.Rebuild",
        "RoomEnvironment.Query.Evaluate", "CaptivityRuntime.Tick", "CircusRuntime.Tick",
        "ExteriorActivityRuntime.Tick", "CharacterSkillGenerationService.Tick", "WorkOrderRuntime.Tick",
        "CharacterBodyHealthRuntime.Tick", "CharacterMedicalRuntime.Tick", "EquipmentMaintenancePolicyRuntime.Tick",
        "DefenseEngagementRuntime.Tick", "OffenseReturnArrivalRuntime.Tick", "CharacterDeprivationRuntime.Tick",
        "WorldWaterRuntime.Tick", "WildlifeCaptureRuntime.Tick", "WildlifeEcosystemRuntime.Tick",
        "WildlifeRuntime.Tick", "AnimalHusbandryRuntime.Tick", "FirstRunObjectiveRuntime.Tick",
        "AcquiredTrait.Tick", "AcquiredTrait.Evaluate", "AcquiredTrait.StaleOwner", "AcquiredTrait.StaleEvidence",
        "AcquiredTrait.Evaluate.EvidenceQuery", "AcquiredTrait.Evaluate.PublicMaterial",
        "AcquiredTrait.Evaluate.Submit", "AcquiredTrait.CreatePending",
        "AcquiredTrait.Formula.PrepareSelection", "AcquiredTrait.Formula.Freeze", "AcquiredTrait.Pending.LocalFacts",
        "AcquiredTrait.Formula.NegativeEvidence",
        "AcquiredTrait.Formula.PreparePending", "AcquiredTrait.Formula.BuildEvidence", "AcquiredTrait.Formula.PacketHash",
        "AcquiredTrait.CommitState", "AcquiredTrait.StaleEvidence.Copy", "AcquiredTrait.StaleEvidence.Validate", "AcquiredTrait.StaleEvidence.Resolve",
        "AcquiredTrait.CommitState.Capture", "AcquiredTrait.CommitState.Validate", "AcquiredTrait.CommitState.Clone", "AcquiredTrait.CommitState.Notify",
        "AcquiredTrait.Pending.PublicContext.Prepared",
        "AcquiredTrait.Pending.PublicContext.PreparedCapture",
        "AcquiredTrait.StaleEvidence.Dependencies",
        "NarrativeEvidence.MatchParticipants",
        "NarrativeEvidence.MatchMetrics", "NarrativeEvidence.MatchFacts", "NarrativeEvidence.MatchProvenance", "NarrativeEvidence.MatchSets",
        "NarrativeEvidence.Resolve.Validate", "NarrativeEvidence.Resolve.ReadExact", "NarrativeEvidence.Resolve.ReadCompacted",
        "NarrativeEvidence.Resolve.Build", "NarrativeEvidence.Resolve.Compare", "NarrativeEvidence.ProjectExact", "NarrativeEvidence.BuildSourceExact",
        "NarrativeEvidence.HashBinding", "NarrativeEvidence.HashBinding.Validate", "NarrativeEvidence.HashBinding.Digest",
        "AcquiredTrait.Definition.ModuleDescriptor", "AcquiredTrait.Definition.DrawbackDescriptor",
        "AcquiredTrait.Validate.Settings", "AcquiredTrait.Validate.ModuleDefinitions", "AcquiredTrait.Validate.Experience",
        "AcquiredTrait.Validate.Instances", "AcquiredTrait.Validate.Coexistence", "AcquiredTrait.Validate.PublicContext",
        "AcquiredTrait.CaptureState", "AcquiredTrait.Validate.Structural", "AcquiredTrait.Validate.Pending",
        "AcquiredTrait.Structural.Pending", "AcquiredTrait.Pending.PublicContext", "AcquiredTrait.Pending.EvidenceBindings",
        "Work.Events.Control", "CharacterSkills.CreateDraft", "CharacterSkills.RequestDraft", "CharacterSkills.Request.BuildPublic",
        "Save.ReadPayload", "Save.ReadSourceMiss", "Save.ReadTokenReplay", "Save.ReadSnapshotCopy",
        "Save.IncidentResponse.ReadPayload"
    };
    private static readonly string[] CountedMarkers = {
        "GameCalendar.MidnightState", "GameCalendar.DayEnded", "GameCalendar.DayStarted", "GameCalendar.ClockState",
        "Life.AdvanceDaily", "Life.CelebrationDaily", "Life.GriefDaily",
        "WorldItems.PhysicalCapture", "WorldItems.PhysicalCapture.Validate",
        "AcquiredTrait.CommitState", "AcquiredTrait.Formula.PreparePending", "NarrativeEvidence.HashBinding",
        "AcquiredTrait.Pending.PublicContext.Prepared", "AcquiredTrait.Evaluate", "Narrative.Ambition.Transition",
        "StaffDiscontent.ProcessStaff", "StaffDiscontent.Rollback.Capture",
        "StaffDiscontent.Notification.Activity", "ActivityLog.ImmediateTemplate", "ActivityLog.NarrativeRequest",
        "SocialRumor.Event.Prompt", "SocialRumor.Submit"
    };

    static PerformanceAuditBatch()
    {
        EditorApplication.update += Pump;
        Application.logMessageReceived += Observe;
        EditorApplication.playModeStateChanged += StateChanged;
    }

    public static void CompileForBatch()
    {
        Require(Application.isBatchMode && !EditorApplication.isPlayingOrWillChangePlaymode,
            "Performance compile check requires EditMode batch execution.");
        Debug.Log("PERFORMANCE_SOURCE_COMPILE_PASS");
    }

    public static void VerifyProficiencyForBatch()
    {
        CompileForBatch();
        Debug.Log(CharacterProficiencyDebugHarness.VerifyAwardMath());
        Debug.Log(MigratedProducerCharacterSurvivalEntryE2EDebugScenarios.VerifyProficiencyObserverFocused());
        Debug.Log("PROFICIENCY_PREPARED_COMMIT_PASS");
    }

    public static void VerifyFormulaCoreForBatch()
    {
        CompileForBatch();
        NarrativeFormulaCoreDebugScenarios.RunAll();
        Debug.Log("FORMULA_CORE_BATCH_PASS");
    }

    public static void VerifyWorkerQualificationForBatch()
    {
        CompileForBatch();
        Debug.Log(HeritableTraitQueryOptimizationVerifier.VerifyWorkerQualification());
        V23CraftingDebugScenarios.ValidateWorkerPolicyTraitReferencesForR13();
        Debug.Log("WORKER_QUALIFICATION_BATCH_PASS");
    }

    public static void VerifyWorkerPolicyForBatch()
    {
        CompileForBatch();
        Debug.Log(V23CraftingDebugScenarios.VerifyWorkerPolicyCopyCost());
        Debug.Log("WORKER_POLICY_BATCH_PASS");
    }

    public static void VerifySubstanceLookupForBatch()
    {
        CompileForBatch();
        Debug.Log(CharacterSubstanceLookupDebugScenarios.Verify());
        Debug.Log(SurvivalDebugScenarios.RunSubstanceEffectsForArchitectureBatch());
        Debug.Log("SUBSTANCE_LOOKUP_BATCH_PASS");
    }

    public static void VerifyIdentityCheckpointForBatch()
    {
        CompileForBatch();
        Debug.Log(WorkCompletionIdentityCausalProductionEntryDebugScenarios.VerifyIdentityStoreCheckpoint());
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_IDENTITY_CONSUMERS") == "1")
        {
            WorkCompletionIdentityCausalProductionEntryDebugScenarios.RunWorkIdentityObservationBatch();
            SocialLifeProductionEntryExecutionDebugScenarios.RunObserverFocusedForBatchMode();
        }
        Debug.Log("IDENTITY_CHECKPOINT_BATCH_PASS");
    }

    public static void RequestForBatch() => Request(false);
    public static void RequestSimulationForBatch() => Request(true);
    public static void RequestAttributionForBatch() => Request(true, true);
    public static void RequestOptimizedAttributionForBatch() => Request(true, true, true);
    public static void RequestMeasuredOptimizationForBatch() => Request(true, true, true, true);
    public static void RequestExposureAttributionForBatch() => Request(true, true, true, false, true);

    private static void Request(bool deferModel, bool attributionOnly = false,
        bool verifyOptimizations = false, bool captureDistributions = false, bool exposureAttribution = false)
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
            "Performance audit requires isolated batch persistence.");
        Require(!EditorApplication.isPlayingOrWillChangePlaymode && !SceneManager.GetActiveScene().isDirty,
            "Preserve any running or unsaved Editor state.");
        Require(!File.Exists(Path.Combine(Output, "audit-result.txt")), "Audit output is create-only.");
        string nativeProfile = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATIVE_PROFILE_INPUT");
        if (!string.IsNullOrWhiteSpace(nativeProfile))
        {
            AnalyzeNativeCpuProfile(nativeProfile);
            EditorApplication.Exit(0);
            return;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ANATOMY_COLLECTION_BATCH_CHECK") == "1")
        {
            // Fail a pure numeric regression before preparing a live city.
            Write("anatomy-projection-preflight.txt", CharacterAnatomyProjectionVerifier.Verify(measureBenchmarks: false));
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SURVIVAL_STOCK_READ_CHECK") == "1")
        {
            Write("survival-stock-regression.txt", SurvivalDebugScenarios.RunFacilityFuelAndStockReadsFocused()
                + "\n" + SurvivalDebugScenarios.RunTreatmentBridgeForServiceOwnerVerification());
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_CHOICE_READ_CHECK") == "1")
            Write("meal-choice-physical.txt", SurvivalDebugScenarios.RunMealV7PendingOutboxFocused());
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXACT_STACK_READ_CHECK") == "1"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") == "1")
        {
            Write("exact-stack-functional.txt", SurvivalDebugScenarios.RunMealV7PendingOutboxFocused()
                + "\n" + SurvivalDebugScenarios.RunSubstanceV8PendingOutboxFocused()
                + "\n" + SurvivalDebugScenarios.RunTreatmentBridgeForServiceOwnerVerification());
            ApparelWorkOrderOutcomeDebugScenarios.RunAll();
            Write("exact-stack-apparel.txt", "PASS; four production terminals, cancellation, repair material and outbox recovery");
        }
        bool profileOnly = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PROFILE_ONLY") == "1";
        SessionState.SetString(Key + "source", profileOnly ? string.Empty
            : V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest());
        SessionState.SetString(Key + "started", EditorApplication.timeSinceStartup.ToString("R", CultureInfo.InvariantCulture));
        SessionState.SetBool(Key + "pending", true);
        SessionState.SetBool(Key + "done", false);
        SessionState.SetBool(Key + "failed", false);
        Require(!profileOnly || deferModel && attributionOnly && !verifyOptimizations
            && !exposureAttribution && !NumericGameplayProjectionVerifier.IsFocused,
            "Profile-only capture requires the unfocused deferred-model attribution entry.");
        SessionState.SetBool(Key + "profileOnly", profileOnly);
        bool includePopulation300 = profileOnly
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_POPULATION_300") == "1";
        SessionState.SetBool(Key + "population300", includePopulation300);
        captureDistributions |= profileOnly;
        if (profileOnly) Write("profile-only-scope.txt",
            "comparisonProbes=false\nwholeWorldSaveRestore=false\nheadless=true\nnativeInference=false\nspeed=1\nbaselineSeconds=20\npopulation100Seconds=25\npopulation300Seconds="
            + (includePopulation300 ? "60" : "0") + "\n");
        SessionState.SetBool(Key + "deferModel", deferModel);
        SessionState.SetBool(Key + "attributionOnly", attributionOnly);
        SessionState.SetBool(Key + "verifyOptimizations", verifyOptimizations);
        SessionState.SetBool(Key + "captureDistributions", captureDistributions);
        SessionState.SetBool(Key + "exposureAttribution", exposureAttribution);
        SessionState.SetBool(Key + "profilerEnabled", ProfilerDriver.enabled);
        Write("profiler-session-before.txt", "enabled=" + ProfilerDriver.enabled
            + "\ndeepProfiling=" + ProfilerDriver.deepProfiling
            + "\nallocationCallstacks=" + Profiler.enableAllocationCallstacks
            + "\ntransportBufferBytes=" + Profiler.maxUsedMemory);
        // This is a fresh owned batch Editor. Keep raw history out of warmup,
        // distributions and save measurements, then retain only the JSON evidence.
        ProfilerDriver.enabled = false;
        ProfilerDriver.ClearAllFrames();
        if (deferModel)
            Environment.SetEnvironmentVariable("DUNGEONSTORY_LIVE_NARRATIVE_CAPTURE", "1");
        EditorSceneManager.OpenScene("Assets/Scenes/GameplayScene.unity", OpenSceneMode.Single);
        EditorApplication.EnterPlaymode();
    }

    private static void Observe(string text, string stack, LogType type)
    {
        if (!SessionState.GetBool(Key + "pending", false)) return;
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
        {
            SessionState.SetBool(Key + "failed", true);
            if (Errors.Count < 100) Errors.Add(text + "\n" + stack);
        }
    }

    private static void Pump()
    {
        if (!SessionState.GetBool(Key + "pending", false) || finishing) return;
        try
        {
            // Three 180-game-second reference windows also need setup,
            // warmup and diagnostic time; ordinary audits retain their budget.
            double auditWindowSeconds = Environment.GetEnvironmentVariable(
                "DUNGEONSTORY_AUDIT_OPERATIONAL_ONE_X_AGE_REFERENCE") == "1" ? 720d : 480d;
            Require(EditorApplication.timeSinceStartup - double.Parse(SessionState.GetString(Key + "started", "0"),
                CultureInfo.InvariantCulture) < auditWindowSeconds,
                $"Performance audit exceeded its {auditWindowSeconds} second window.");
            if (!EditorApplication.isPlaying || lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            if (Work.Count == 0) Work.Push(Run());
            // Flatten nested enumerators without spending extra simulation frames
            // on orchestration. A null yield always advances one real Play frame.
            while (Work.Count != 0)
            {
                IEnumerator current = Work.Peek();
                if (current.MoveNext())
                {
                    if (current.Current is IEnumerator nested) { Work.Push(nested); continue; }
                    Require(current.Current == null, "Unsupported audit yield instruction.");
                    return;
                }
                (Work.Pop() as IDisposable)?.Dispose();
            }
            Finish(false);
        }
        catch (Exception error)
        {
            Errors.Add(error.ToString());
            Debug.LogException(error);
            Finish(true);
        }
    }

    private static IEnumerator Run()
    {
        double readyDeadline = EditorApplication.timeSinceStartup + 30;
        DungeonRuntimeLifetimeScope scope;
        while ((scope = UnityEngine.Object.FindFirstObjectByType<DungeonRuntimeLifetimeScope>())?.Container == null)
        {
            Require(EditorApplication.timeSinceStartup < readyDeadline, "Gameplay container did not become ready.");
            yield return null;
        }
        gameplay = scope.Container;
        var tickables = gameplay.Resolve<ContainerLocal<IReadOnlyList<ITickable>>>().Value;
        Write("registered-tickables.txt", string.Join("\n", tickables.Select((value, index) => index + "\t" + value.GetType().FullName)));
        Write("scene-components.tsv", "type\tcount\n" + string.Join("\n", UnityEngine.Object
            .FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(value => value != null).GroupBy(value => value.GetType().FullName)
            .OrderBy(group => group.Key, StringComparer.Ordinal).Select(group => group.Key + "\t" + group.Count())));
        if (SessionState.GetBool(Key + "deferModel", false))
        {
            var queue = gameplay.Resolve<ILocalLlmRuntimeProvider>().GetRequiredRuntime() as LocalLlmRequestQueue;
            Require(queue != null && queue.RunningCount == 0 && !queue.IsBundledModelStarting
                && !queue.IsBundledModelRunning && !queue.HasConfiguredEndpoint, "Model isolation was not honored.");
            queue.ConfigureIsolatedRequestCapture(_ => throw new InvalidOperationException("No model dispatch is allowed in CPU-isolation measurements."));
            queue.ConfigureIsolatedAutomaticDispatch(false);
            Write("model-isolation.txt", "nativeInference=false\nqueuedRequestsRetained=true\nresponsesInjected=false\nnotEndToEndGameplay=true\n");
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORK_ROUTINE_ADMISSION_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                string result = WorkPriorityDebugScenarios.VerifyRoutineNeedAdmissionForBatch();
                Write("routine-work-admission.txt", result);
                Debug.Log(result);
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANONICAL_CITY_RESUME_WORLD")))
                yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORK_AVAILABILITY_READ_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                string retirement = WorkPriorityDebugScenarios.VerifyRetirementEligibilityReadsForBatch();
                ProductionEconomyDebugScenarios.RunAvailabilityReadsForBatch();
                Write("work-availability-read-regression.txt", retirement
                    + "\nPRODUCTION_AVAILABILITY_READ_PASS; undelivered/wrong item/delivered/default detail/begin/partial work");
                Debug.Log("WORK_AVAILABILITY_READ_BATCH_PASS");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FACILITY_READ_BATCH_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                ProductionEconomyDebugScenarios.RunFacilityReadsForBatch();
                string room = FacilityEvolutionActivationProjectionDebugScenarios.VerifyRoomReadsForBatch();
                Require(FacilityEvolutionActivationProjectionDebugScenarios.RunAll(), "Facility activation projection regression failed.");
                CharacterRecordVisibilityDebugScenarios.VerifyScopeTeardownForBatch();
                Write("character-log-scope-teardown.txt", "CHARACTER_LOG_SCOPE_TEARDOWN_PASS; original activity retained; retired presentation unused; same log rebound; pending visibility/save boundary");
                Write("facility-read-batch-regression.txt", "FACILITY_READ_BATCH_PASS\n" + room);
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORK_APPAREL_READ_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                CharacterAiPriorityCornerCaseDebugScenarios.RunDisabledWorkReadForBatch();
                Write("work-apparel-read.json", ApparelPolicyItemReadVerifier.VerifyIndividualReads(scope,
                    gameplay.Resolve<ICharacterAiWorldRegistry>().Characters.Take(4).ToArray()).ToString());
                Debug.Log("WORK_APPAREL_READ_BATCH_PASS");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ECOLOGY_FIRE_READ_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("ecology-fire-read.json", HarnessSingleSnapshotVerifier.VerifyEcologyAndFireReads(
                    gameplay.Resolve<IWorldItemStackRuntime>()).ToString());
                Debug.Log("ECOLOGY_FIRE_READ_BATCH_PASS");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DELIVERY_SELECTION_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("delivery-selection.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                    BranchedProductionNetworkDebugScenarios.VerifyDeliverySelectionForBatch(), Newtonsoft.Json.Formatting.Indented));
                Debug.Log("DELIVERY_SELECTION_BATCH_PASS");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_POLICY_IDENTITY_READ_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("policy-identity-read.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                    BranchedProductionNetworkDebugScenarios.VerifyPolicyIdentityReadsForBatch(
                        gameplay.Resolve<IReadOnlyList<IProductionConsumerDemandProvider>>()), Newtonsoft.Json.Formatting.Indented));
                Debug.Log("POLICY_IDENTITY_READ_BATCH_PASS");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OUTPUT_ELIGIBILITY_READ_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("output-eligibility-read.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                    ProductionPreparedOutputComponentCodecDebugScenarios.VerifyEligibilityReadForBatch(
                        gameplay.Resolve<IResourceEconomyContentCatalog>()), Newtonsoft.Json.Formatting.Indented));
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_CHOICE_READ_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("meal-choice-read.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                CharacterConsumablesEffectPublicationDebugScenarios.VerifyMealChoiceReads(),
                Newtonsoft.Json.Formatting.Indented)); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_COMMITTED_TRAIT_EFFECT_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("committed-trait-effects.json", EmptyAcquiredProjectionVerifier.VerifyCommittedProjection().ToString()); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXACT_STACK_READ_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("exact-stack-read.json", HarnessSingleSnapshotVerifier.VerifyExactSnapshots(
                gameplay.Resolve<IWorldItemStackRuntime>()).ToString()); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROUTING_HAUL_READ_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("routing-work-preflight.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                    ProductionPreparedOutputRoutingAuthorityDebugScenarios.VerifyRoutingWorkPreflight(), Newtonsoft.Json.Formatting.Indented));
                string haul = HaulPlanConstructionSafetyDebugScenarios.VerifySelectionForBatch();
                HaulPlanConstructionSafetyDebugScenarios.RunR31AvailabilityCacheContracts();
                Write("routing-haul-regression.txt", haul + "\nR31 availability/cache/mass failure retry passed");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRESENTATION_REFRESH_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Require(WorldCharacterNameplateDebugScenarios.RunAll(logSuccess: true), "Nameplate refresh regression failed.");
                Write("presentation-refresh.txt", "NAMEPLATE_REFRESH_PASS");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FLUID_OWNER_QUERY_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("fluid-owner-query.json", FluidFacilityInputOwnerDebugContract.VerifyOwnerScopedManualQuery()); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SPARSE_FACILITY_READ_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("single-authority-read.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                    FacilityBufferMassAdmissionDebugScenarios.VerifySingleAuthorityReadsForBatch(), Newtonsoft.Json.Formatting.Indented));
                Write("empty-room-read.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                    FacilityEvolutionActivationProjectionDebugScenarios.VerifyEmptyRoomReadsForBatch(), Newtonsoft.Json.Formatting.Indented));
                Write("fluid-owner-single-read.json", FluidFacilityInputOwnerDebugContract.VerifyOwnerScopedManualQuery());
                Debug.Log("SPARSE_FACILITY_READ_BATCH_PASS");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRODUCTION_ROUTE_LOOKUP_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                string result = BranchedProductionNetworkDebugScenarios.VerifyRouteEvaluationLookupForBatch()
                    + "\n" + BranchedProductionNetworkDebugScenarios.VerifyRouteQueriesForBatch();
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEMAND_COLLECTION_CHECK") == "1")
                    result += "\n" + BranchedProductionNetworkDebugScenarios.VerifyDemandCollectionForBatch();
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONSUMER_READ_BATCH_CHECK") == "1")
                    Require(WorldCharacterNameplateDebugScenarios.RunAll(logSuccess: true), "Nameplate regression failed.");
                Write("production-route-lookup.txt", result);
                Debug.Log(result);
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CPU_BATCH_CHECK") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                CharacterAiPriorityCornerCaseDebugScenarios.RunWorkSelectionForBatch();
                CharacterAiPriorityCornerCaseDebugScenarios.VerifyWorkScanRebuildForBatch();
                string work = CharacterAiPriorityCornerCaseDebugScenarios.RunWorkScanProgressForBatch();
                string lookup = WorkAmountDebugScenarios.VerifyWorkTypeLookupForBatch();
                string haul = HaulPlanConstructionSafetyDebugScenarios.VerifySelectionForBatch();
                HaulPlanConstructionSafetyDebugScenarios.RunR31AvailabilityCacheContracts();
                Write("cpu-batch-regression.txt", "CPU_BATCH_REGRESSION_PASS\n" + work + "\n" + lookup + "\n" + haul
                    + "\ncarry restore/mass failure retry=true");
                Debug.Log("CPU_BATCH_REGRESSION_PASS");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") != "1") yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_DISABLE_ONLY") == "1")
        {
            var evidence = new List<string>();
            RestoredCarrySubsetReleaseDebugScenarios.RunAll();
            evidence.Add("RESTORED_CARRY_EXISTING_BOUNDARIES=PASS");
            yield return RestoredCarrySubsetReleaseDebugScenarios.VerifyLifecycleRecoveryFaultRows(evidence);
            RestoredCarrySubsetReleaseDebugScenarios.VerifyCarriedDecayDeathForPlayMode();
            evidence.Add("EXISTING_DEAD_FRESHNESS_RECOVERY=PASS");
            yield return HaulPlanConstructionSafetyDebugScenarios.VerifyProtectedCargoDisableRecoveryForBatch(evidence);
            Write("haul-disable-evidence.txt", string.Join("\n", evidence));
            Debug.Log("PROTECTED_HAUL_DISABLE_CHECK=PASS; " + string.Join("; ", evidence));
            yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD") == "1")
        {
            string operationalParty = StartPartyPreparationPlayModeVerifier.RunFastCommitForDebug();
            Write("party-bootstrap.txt", operationalParty);
            Require(operationalParty.StartsWith("committed=True;", StringComparison.Ordinal),
                "Controlled party preparation failed: " + operationalParty);
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANONICAL_CITY") == "1")
            {
                for (int frame = 0; frame < 10; frame++) yield return null;
                Require(StartPartyPreparationPlayModeVerifier.TryReconcileTierZeroForDirectGameplayFixture(
                    scope, out string operationalSetup), operationalSetup);
            }
            yield return OperationalPopulationEditorChecks.Run(gameplay, Output, CaptureOperational, CaptureOperationalRaw);
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROUTING_HAUL_READ_CHECK") == "1")
            {
                using var pause = gameplay.Resolve<IGameSpeedController>().AcquirePause();
                var planner = gameplay.Resolve<IWorldItemHaulPlanningService>() as WorldItemHaulPlanningService;
                Require(planner != null, "Actual warehouse planner missing.");
                Write("warehouse-delivery-read.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                    planner.VerifyWarehouseDeliveryReadForEditorTest(), Newtonsoft.Json.Formatting.Indented));
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRESENTATION_REFRESH_CHECK") == "1")
                Write("character-screen-lod.txt", SingleSpritePresentationPlayModeVerifier.VerifyScreenLodForBatch(gameplay));
            Write("errors.txt", string.Join("\n\n", Errors));
            yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STOCK_REGRESSION") == "1")
            Write("stock-scoped-validation.txt", PhysicalStockQuantityOptimizationVerifier.Verify(
            gameplay.Resolve<IDungeonItemCatalogProvider>(), gameplay.Resolve<IPhysicalItemMassQuery>()));
        CalibrateAllocationRecorder();
        string party = StartPartyPreparationPlayModeVerifier.RunFastCommitForDebug();
        Write("party-bootstrap.txt", party);
        Require(party.StartsWith("committed=True;", StringComparison.Ordinal), "Controlled party preparation failed: " + party);
        string canonicalResume = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANONICAL_CITY_RESUME_WORLD");
        if (ProfileOnly && !string.IsNullOrWhiteSpace(canonicalResume))
        {
            string sourcePath = Path.GetFullPath(canonicalResume);
            string qaRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../Artifacts/QA")) + Path.DirectorySeparatorChar;
            Require(sourcePath.StartsWith(qaRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(sourcePath),
                "Canonical resume requires an existing isolated QA snapshot.");
            var saves = gameplay.Resolve<IDungeonGameSaveService>();
            Require(saves.TryRestore(saves.FromJson(File.ReadAllText(sourcePath)), out var restored),
                "Canonical resident-world cold restore failed: " + string.Join(" | ", restored.Errors));
            yield return null;
            yield return null;
            var actors = gameplay.Resolve<ICharacterAiWorldRegistry>().Characters.Where(value => value != null
                && !value.IsDead && value.TryGetAbility(out AbilityWork _)).ToArray();
            int distinct = actors.Select(value => value.Identity.PersistentId).Distinct(StringComparer.Ordinal).Count();
            int expectedResidents = OperationalPopulationPerformanceScenario.ConfiguredResidentCount;
            Require(actors.Length == expectedResidents && distinct == expectedResidents,
                "Canonical restore lost, duplicated or mismatched the configured residents.");
            Require(gameplay.Resolve<IDungeonSpaceExpansionQuery>().TryCaptureLayout(out var layout, out string reason)
                && layout.ColumnCount == 87, "Canonical resident-world restored layout is invalid: " + reason);
            var recaptured = saves.Capture();
            var characterSection = recaptured.sections.Single(value => value.sectionId == CharacterWorldSaveSection.Id);
            var invalidPosition = DungeonSaveJson.Deserialize<DungeonCharacterWorldSaveData>(characterSection.payloadJson);
            invalidPosition.actors[0].gridX = -1;
            var characterSaves = gameplay.Resolve<ICharacterWorldSaveService>();
            characterSaves.ValidateRestorePayloadShape(invalidPosition);
            Require(gameplay.Resolve<IGridSystemProvider>().TryGetGrid(out var restoredGrid), "Restored grid is missing.");
            bool invalidPositionRejected = false;
            try { characterSaves.ValidateRestorePayload(restoredGrid, invalidPosition); }
            catch (InvalidOperationException error) when (error.Message.Contains("not walkable")) { invalidPositionRejected = true; }
            Require(invalidPositionRejected, "Full spatial validation accepted an out-of-grid active resident.");
            invalidPosition.actors[0].role = (CharacterRole)int.MaxValue;
            bool invalidShapeRejected = false;
            try { characterSaves.ValidateRestorePayloadShape(invalidPosition); }
            catch (InvalidOperationException error) when (error.Message.Contains("unknown enum")) { invalidShapeRejected = true; }
            Require(invalidShapeRejected, "Grid-independent preflight accepted an invalid character role.");
            Write("canonical-" + expectedResidents + "-restore.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
                passed = true, actors = actors.Length, uniqueActors = distinct, layout.ColumnCount,
                recapturedSections = recaptured.sections.Count(), invalidPositionRejected, invalidShapeRejected,
                source = Path.GetFileName(sourcePath),
                scope = "Fresh process: configured resident-world restore and re-capture through all aggregate validators. Deferred-model fixture; active operation, native model/growth and rendered FPS remain separate."
            }, Newtonsoft.Json.Formatting.Indented));
            Debug.Log($"CANONICAL_RESTORE=PASS; residents{actors.Length}/unique{distinct}; layout{layout.ColumnCount}; recapture preflight");
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ACQUIRED_TRAIT_SAVE_CHECK") == "1")
                OperationalPopulationEditorChecks.VerifyAcquiredTraitSaveValidation(gameplay, Output);
            try
            {
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANONICAL_CITY_RESUME_FUEL_TRACE") == "1")
                {
                    string requestedScale = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANONICAL_CITY_RESUME_FUEL_TRACE_SPEED");
                    int scale = string.IsNullOrWhiteSpace(requestedScale) ? 1
                        : int.Parse(requestedScale, CultureInfo.InvariantCulture);
                    yield return OperationalPopulationPerformanceScenario.TraceRestoredFuelCommissioning(
                        gameplay, Output, CaptureOperational, scale,
                        offscreenForVerification: Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_SCREEN_LOD_CHECK") == "1");
                }
            }
            finally
            {
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_SCREEN_LOD_CHECK") == "1")
                {
                    try
                    {
                        string result = SingleSpritePresentationPlayModeVerifier.VerifyScreenLodForBatch(gameplay);
                        Write("character-screen-lod.txt", result);
                        Debug.Log(result);
                    }
                    catch (Exception error)
                    {
                        Write("character-screen-lod-error.txt", error.ToString());
                        Debug.LogException(error);
                    }
                }
            }
            yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANONICAL_CITY") == "1")
        {
            for (int frame = 0; frame < 10; frame++) yield return null;
            Require(StartPartyPreparationPlayModeVerifier.TryReconcileTierZeroForDirectGameplayFixture(scope, out string setup), setup);
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW") == "1")
            {
                yield return OperationalWaterServiceFlowVerifier.Run(gameplay, Output);
                yield break;
            }
            Action<Grid, CharacterActor[]> verifyOperationalSetup = null;
            bool checkVictimSelection = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_VICTIM_SELECTION_CHECK") == "1";
            bool checkQueueProgress = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_QUEUE_PROGRESS_CHECK") == "1";
            bool checkFloorCandidates = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_FLOOR_CANDIDATES_CHECK") == "1";
            bool checkEmergencyWetVisit = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_EMERGENCY_WET_VISIT_CHECK") == "1";
            bool checkEmptyLoadMovement = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_EMPTY_LOAD_CHECK") == "1";
            bool checkProgressionCapture = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_PROGRESSION_CAPTURE_CHECK") == "1";
            bool checkSaveHash = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SAVE_HASH_CHECK") == "1";
            bool checkWorkScan = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORK_SCAN_CHECK") == "1";
            bool checkSingleCapacity = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SINGLE_CAPACITY_REGRESSION") == "1";
            bool checkExposureValues = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPOSURE_VALUES_REGRESSION") == "1";
            bool checkOffsetBatch = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OFFSET_BATCH") == "1";
            if (checkVictimSelection || checkQueueProgress || checkFloorCandidates || checkEmergencyWetVisit || checkEmptyLoadMovement || checkProgressionCapture || checkSaveHash || checkWorkScan || checkOffsetBatch || checkSingleCapacity || checkExposureValues)
                verifyOperationalSetup = (grid, actors) => {
                    if (checkSingleCapacity) {
                        var result = PerformanceValueQueryOptimizationVerifier.VerifySingleValues(gameplay, actors);
                        Write("single-capacity-comparison.json", result.ToString());
                        Debug.Log("SINGLE_CAPACITY_REGRESSION=" + result);
                    }
                    if (checkExposureValues) {
                        string result = ExposureReadContinuationVerifier.VerifyValueOnlyExposure(gameplay, actors);
                        Write("exposure-numeric-values.txt", result);
                        Debug.Log(result);
                    }
                    if (checkOffsetBatch) {
                        _ = ExposureReadContinuationVerifier.CreateOffsetBatchProbe(gameplay, actors, out string offsetValues);
                        Write("offset-context-actual.txt", offsetValues);
                        Debug.Log(offsetValues);
                    }
                    if (checkWorkScan) {
                        string result = CharacterAiPriorityCornerCaseDebugScenarios.RunWorkScanProgressForBatch();
                        Write("work-scan-progress.txt", result);
                        Debug.Log(result);
                    }
                    if (checkVictimSelection) {
                        var result = LivingVictimSelectionVerifier.VerifyActual(grid, actors);
                        Write("living-victim-selection.json", result.ToString());
                        Require((bool)result["passed"], "Living-victim selection did not reduce measured query time.");
                        Debug.Log("LIVING_VICTIM_SELECTION=PASS; exact priorities; actual300 paired queries");
                    }
                    if (checkQueueProgress) {
                        Write("facility-queue-progress.json", FacilityQueueProgressVerifier.VerifyActual(gameplay).ToString());
                        Debug.Log("FACILITY_QUEUE_PROGRESS=PASS; initial complaint retained; rank changes neutral");
                    }
                    if (checkFloorCandidates) {
                        var result = FacilityFloorCandidateVerifier.VerifyActual(gameplay, grid);
                        Write("facility-floor-candidates.json", result.ToString());
                        Require((bool)result["passed"], "Floor-specific nearest facility candidates do not match actual-floor distance minima.");
                        Debug.Log("FACILITY_FLOOR_CANDIDATES=PASS; actual three-floor role queries");
                    }
                    if (checkEmergencyWetVisit) {
                        Write("emergency-wet-visit.json", EmergencyWetVisitVerifier.VerifyActual(gameplay, grid, actors).ToString());
                        Debug.Log("EMERGENCY_WET_VISIT=PASS; pending supply requested; emergency travel replans; admitted care protected");
                    }
                    if (checkEmptyLoadMovement) {
                        Write("empty-load-movement.json", EmptyLoadMovementVerifier.VerifyActual(gameplay, actors).ToString());
                        Debug.Log("EMPTY_LOAD_MOVEMENT=PASS; actual300 speed values and warm queries; loaded/zero-capacity boundaries");
                    }
                    if (checkProgressionCapture) {
                        Write("progression-capture-copy.json", ProgressionCaptureCopyVerifier.VerifyActual(gameplay, grid, actors).ToString());
                        Debug.Log("PROGRESSION_CAPTURE_COPY=PASS; original saved values; detached DTO and independent snapshots");
                    }
                    if (checkSaveHash) {
                        Write("save-hash-buffer.json", SaveHashBufferVerifier.VerifyActual().ToString());
                        Debug.Log("SAVE_HASH_BUFFER=PASS; stored104section manifest identical; UTF8/integrity boundaries");
                    }
                };
            bool traceSave = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DAY_TRANSITION_TRACE") == "1"
                || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SAVE_SECTION_TRACE") == "1";
            var saveTrace = traceSave
                ? new System.Collections.Concurrent.ConcurrentQueue<(long ticks, int thread, string phase)>() : null;
            if (traceSave) {
                Require(DungeonSaveEditorTrace.Observer == null, "Another save diagnostic observer is active.");
                DungeonSaveEditorTrace.Observer = phase => saveTrace.Enqueue((System.Diagnostics.Stopwatch.GetTimestamp(),
                    System.Threading.Thread.CurrentThread.ManagedThreadId, phase));
            }
            try {
                yield return OperationalPopulationPerformanceScenario.Run(gameplay, Output, CaptureOperational, CaptureOperationalRaw,
                    verifyOperationalSetup);
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ACQUIRED_TRAIT_SAVE_CHECK") == "1")
                    OperationalPopulationEditorChecks.VerifyAcquiredTraitSaveValidation(gameplay, Output);
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FORCED_WAKE_CHECK") == "1")
                    OperationalPopulationEditorChecks.VerifyForcedHaulWake(gameplay, Output);
            }
            finally {
                if (traceSave) {
                    DungeonSaveEditorTrace.Observer = null;
                    Write("save-capture-trace.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
                        frequency = System.Diagnostics.Stopwatch.Frequency,
                        points = saveTrace.ToArray().Select(point => new { point.ticks, point.thread, point.phase })
                    }, Newtonsoft.Json.Formatting.Indented));
                }
            }
            Write("errors.txt", string.Join("\n\n", Errors));
            yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANONICAL_CITY_SETUP_ONLY") == "1")
        {
            for (int frame = 0; frame < 10; frame++) yield return null;
            Require(StartPartyPreparationPlayModeVerifier.TryReconcileTierZeroForDirectGameplayFixture(scope, out string setup), setup);
            var speed = gameplay.Resolve<IGameSpeedController>();
            bool wasPaused = speed.IsPaused;
            speed.SetPaused(true);
            var city = new CanonicalOperationalCityLayout(gameplay);
            object layoutDescription = null;
            try {
                yield return city.Prepare();
                layoutDescription = city.Describe();
                var slots = gameplay.Resolve<IDungeonGameSaveSlotService>();
                int buildingCount = gameplay.Resolve<IBuildingWorldQuery>().Buildings.Count(value => value != null);
                slots.Save("canonical-layout");
                Require(slots.HasSave("canonical-layout"), "Canonical city was not durably saved.");
                Require(slots.TryLoad("canonical-layout", out var restored),
                    "Canonical city restore failed: " + string.Join(" | ", restored.Errors));
                Require(gameplay.Resolve<IDungeonSpaceExpansionQuery>().TryCaptureLayout(out var restoredLayout, out string reason)
                    && restoredLayout.ColumnCount == 87, "Restored canonical layout is invalid: " + reason);
                int restoredBuildings = gameplay.Resolve<IBuildingWorldQuery>().Buildings.Count(value => value != null);
                Require(restoredBuildings == buildingCount, "Canonical city restore lost or duplicated buildings.");
                Write("canonical-city-save.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
                    passed = true, buildingCount, restoredBuildings, restoredLayout.ColumnCount,
                    scope = "Actual slot write/load through all aggregate validators; three starting-party actors. Population300 and active operating-world restore remain separate."
                }, Newtonsoft.Json.Formatting.Indented));
            }
            finally {
                Write("canonical-city-layout.json", Newtonsoft.Json.JsonConvert.SerializeObject(layoutDescription ?? city.Describe(), Newtonsoft.Json.Formatting.Indented));
                speed.SetPaused(wasPaused);
            }
            Debug.Log("CANONICAL_CITY_LAYOUT=PASS; valid research87x3; authored buildings/rooms/rest128");
            yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LODGING_USE_ONLY") == "1")
        {
            for (int frame = 0; frame < 10; frame++) yield return null;
            yield return LodgingCapacityPlayModeCheck.Run(scope, Output);
            yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAPACITY_NUMERIC_ONLY") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                var actors = gameplay.Resolve<ICharacterAiWorldRegistry>().Characters;
                var capacityProbe = CapacityMaterializationVerifier.CreateCapacityNumericProbe(gameplay, actors, out var report);
                var hereditaryProbe = HeritableTraitQueryOptimizationVerifier.CreateEmptyMultiplierProbe(
                    gameplay.Resolve<ICharacterNarrativeQuery>(), gameplay.Resolve<IGameContentCatalog>(),
                    gameplay.Resolve<IHeritableTraitEffectQuery>(), actors.Where(actor => actor != null).Take(2)
                        .Select(actor => new CharacterId(actor.Identity.PersistentId)).ToArray(), out string hereditaryReport);
                worldSignalProbe = () => { capacityProbe(); hereditaryProbe(); };
                Write("capacity-numeric-regression.json", report.ToString());
                Write("hereditary-empty-regression.json", hereditaryReport);
                yield return CaptureRaw("capacity-numeric");
            }
            finally { worldSignalProbe = null; }
            yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ANATOMY_SCALAR_ONLY") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                worldSignalProbe = CapacityMaterializationVerifier.CreateAnatomyScalarProbe(gameplay,
                    gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out var report);
                Write("anatomy-scalar-regression.json", report.ToString());
                yield return CaptureRaw("anatomy-scalar");
            }
            finally { worldSignalProbe = null; }
            yield break;
        }
        bool skillPending = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SKILL_PENDING") == "1";
        if (skillPending)
        {
            yield return CaptureSkillPendingRegistration();
            if (!SessionState.GetBool(Key + "population300", false))
            {
                VerifySkillPendingRegression();
                yield break;
            }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SKILL_REQUEST_REUSE") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Require(CharacterProgressionDebugScenarios.RunModuleSelectionBatchScenario(),
                    "Existing skill module-selection batch scenario failed.");
                var drafts = new List<CharacterSkillDraft>();
                Require(CharacterProgressionDebugScenarios.VerifyFrozenSkillRequestContext(draft => drafts.Add(draft.Clone())),
                    "Existing frozen skill request scenario failed.");
                var settings = EditorCharacterSkillSettingsFactory.CreateTransientDefaults();
                try
                {
                    foreach (var draft in drafts)
                        Write("skill-packet-" + draft.kind + ".txt", CharacterSkillPromptBuilder.BuildModuleSelectionBatchPacket(draft, settings));
                    skillRequestProbe = () => {
                        foreach (var draft in drafts) CharacterSkillPromptBuilder.BuildModuleSelectionBatchPacket(draft, settings);
                    };
                    yield return CaptureRaw("skill-request");
                }
                finally { skillRequestProbe = null; UnityEngine.Object.DestroyImmediate(settings); }
                Write("skill-request-regression.txt", "PASS_SKILL_REQUEST; frozen_json_and_changed_live_facts; tampered_context_rejected_without_state_change; existing_batch_contract; controlled_transport_not_native_inference");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (!SessionState.GetBool(Key + "population300", false)) yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORK_CONTEXT_COST_ONLY") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("work-context-cost.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                MovementCapacityReuseVerifier.VerifyWorkContextCost(gameplay,
                    gameplay.Resolve<ICharacterAiWorldRegistry>().Characters.ToArray()), Newtonsoft.Json.Formatting.Indented)); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NUMERIC_TARGET_COST_ONLY") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("numeric-target-cost.json", Newtonsoft.Json.JsonConvert.SerializeObject(
                MovementCapacityReuseVerifier.VerifyNumericTargetCost(gameplay,
                    gameplay.Resolve<ICharacterAiWorldRegistry>().Characters.ToArray()), Newtonsoft.Json.Formatting.Indented)); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            yield break;
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_APPAREL_POLICY_SELECTION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("apparel-selection-early.json", ApparelPolicyItemReadVerifier.VerifySelection(scope).ToString()); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_APPAREL_POLICY_SELECTION_ONLY") == "1") yield break;
        }
        if (ProfileOnly)
        {
            var authoredLanes = gameplay.Resolve<IBuildingWorldQuery>().Buildings
                .Where(ProductionFacilityDefinitionIdentity.IsProductionWorkstation)
                .Select(value => value.BuildingData.GetProductionWorkstationAbility());
            Write("production-lane-authoring.tsv", "policy\tmanual\tautomatic\tcount\n" + string.Join("\n", authoredLanes
                .GroupBy(value => new { value.lanePolicy, value.ManualWorkLaneCount, value.AutomaticWorkLaneCount })
                .Select(group => (int)group.Key.lanePolicy + "\t" + group.Key.ManualWorkLaneCount + "\t" + group.Key.AutomaticWorkLaneCount + "\t" + group.Count())));
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_REGRESSION") == "1")
            Write("haul-carry-reuse.txt", VerifyHaulCarryReadReuse());
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SEARCH_REGRESSION") == "1")
            Write("search-allocation-regression.json", GridPathCacheAccountingVerifier.VerifySearchAllocationChanges().ToString());
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EVOLUTION_WORK_REGRESSION") == "1")
            Write("evolution-work-query-regression.txt", FacilityEvolutionDebugScenarios.VerifyPendingWorkQueriesForBatch(
                gameplay.Resolve<IBuildingWorldQuery>()));
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_LOCATION_REGRESSION") == "1")
            Write("route-selection-regression.txt", PreparedOutputHaulPlannerGateDebugScenarios.VerifyRouteSelectionForBatch());
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DOOR_QUERY_REGRESSION") == "1")
            Write("door-policy-query-regression.json", GridPathCacheAccountingVerifier.VerifyDoorPolicyQueries(
                gameplay.Resolve<IBuildingWorldQuery>()).ToString());
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        gameplay.Resolve<IGameSpeedController>().SetSpeed(1);
        gameplay.Resolve<IGameSpeedController>().SetPaused(false);
        if (InputOwnerQueryCostVerifier.IsFocused)
        {
            yield return null;
            yield return null;
            Write("input-owner.json", InputOwnerQueryCostVerifier.Verify(gameplay).ToString());
            yield return CaptureRaw("input-owner");
            Write("input-owner-counters.json", InputOwnerQueryCostVerifier.Counters().ToString());
            yield break;
        }
        if (FacilityPresentationIdleVerifier.IsFocused)
        {
            yield return null;
            yield return null;
            Write("facility-presentation.json", FacilityPresentationIdleVerifier.Verify(gameplay).ToString());
            yield return CaptureRaw("facility-presentation");
            Write("facility-presentation-counters.json", FacilityPresentationIdleVerifier.Counters().ToString());
            yield break;
        }
        if (DurableLifecycleQueryVerifier.IsFocused)
        {
            yield return null;
            yield return null;
            Write("durable-lifecycle.json", DurableLifecycleQueryVerifier.Verify(gameplay).ToString());
            yield return CaptureRaw("durable-lifecycle");
            Write("durable-lifecycle-counters.json", DurableLifecycleQueryVerifier.Counters().ToString());
            yield break;
        }
        if (ActivationReadinessVerifier.IsFocused)
        {
            try
            {
                yield return null;
                yield return null;
                Write("activation-readiness.json", ActivationReadinessVerifier.VerifyActual(gameplay).ToString());
                yield return CaptureRaw("activation-readiness");
                Write("activation-readiness-counters.json", ActivationReadinessVerifier.Counters().ToString());
            }
            finally { ActivationReadinessVerifier.Cleanup(); }
            yield break;
        }
        if (IncidentPendingQueryVerifier.IsListsFocused)
        {
            Write("selected-event-lists.json", IncidentPendingQueryVerifier.VerifyListsActual(gameplay).ToString());
            yield return CaptureRaw("selected-event-lists");
            yield break;
        }
        if (IncidentPendingQueryVerifier.IsFactionFocused)
        {
            Write("faction-advance-query.json", IncidentPendingQueryVerifier.VerifyFactionActual(gameplay).ToString());
            yield return CaptureRaw("faction-advance-query");
            yield break;
        }
        if (IncidentPendingQueryVerifier.IsLookupFocused)
        {
            Write("guest-event-lookup.json", IncidentPendingQueryVerifier.VerifyLookupActual(gameplay).ToString());
            yield return CaptureRaw("guest-event-lookup");
            yield break;
        }
        if (ManaLightningBuildingReadVerifier.IsFocused)
        {
            Write("mana-building-read.json", ManaLightningBuildingReadVerifier.VerifyActual(gameplay).ToString());
            yield return CaptureRaw("mana-building-read");
            yield break;
        }
        if (IncidentPendingQueryVerifier.IsFocused)
        {
            Write("incident-pending-query.json", IncidentPendingQueryVerifier.VerifyActual(gameplay).ToString());
            yield return CaptureRaw("incident-pending-query");
            yield break;
        }
        if (OffenseMemberCountVerifier.IsFocused)
        {
            Write("offense-member-count.json", OffenseMemberCountVerifier.VerifyActual(gameplay).ToString());
            yield return CaptureRaw("offense-member-count");
            yield break;
        }
        if (PerformanceCounterAvailabilityVerifier.IsFocused)
        {
            yield return PerformanceCounterAvailabilityVerifier.CapturePlay(gameplay,
                result => Write("counter-availability-play.json", result.ToString()));
            yield break;
        }
        if (GridScratchRetentionVerifier.IsFocused)
        {
            try
            {
                Write("grid-scratch-retention.json", GridScratchRetentionVerifier.Observe(gameplay).ToString());
                yield return CaptureRaw("grid-scratch");
                GridScratchRetentionVerifier.Cleanup();
                Write("grid-scratch-after-probe.json", GridScratchRetentionVerifier.Capture(gameplay, "after-probe-return").ToString());
            }
            finally { GridScratchRetentionVerifier.Cleanup(); }
            yield break;
        }
        if (LeaseTraitLookupVerifier.IsFocused)
        {
            try
            {
                Write("lease-lookup-actual.json", LeaseTraitLookupVerifier.VerifyActual(gameplay).ToString());
                yield return CaptureRaw("lease-lookup");
            }
            finally { LeaseTraitLookupVerifier.Cleanup(); }
            yield break;
        }
        if (StaffWorkPriorityReuseVerifier.IsFocused)
        {
            yield return StaffWorkPriorityReuseVerifier.VerifyActual(gameplay,
                result => Write("staff-row-reuse-actual.json", result.ToString()));
            yield return CaptureRaw("staff-rows");
            yield break;
        }
        if (NumericGameplayProjectionVerifier.IsFocused)
        {
            var numericActors = UnityEngine.Object.FindObjectsByType<CharacterActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                .Where(actor => actor.profile != null).ToArray();
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                if (VisitorBasicQueryVerifier.IsFocused)
                    Write("visitor-basic-controlled.json", VisitorBasicQueryVerifier.Controlled().ToString());
                Write("numeric-actual.json", NumericGameplayProjectionVerifier.Actual(gameplay, numericActors).ToString());
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (SessionState.GetBool(Key + "verifyOptimizations", false) && !NumericGameplayProjectionVerifier.IsFocused)
        {
            CharacterActor[] actors = UnityEngine.Object.FindObjectsByType<CharacterActor>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                .Where(actor => actor.profile != null).ToArray();
            Require(actors.Length >= 2, "Optimization UI verification requires two actual actors.");
            CharacterSummaryInfo[] summaries = UnityEngine.Object.FindObjectsByType<CharacterSummaryInfo>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            Require(summaries.Length == 1, "Expected exactly one injected character summary.");
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("memory-erasure-runtime.txt", MemoryErasureIdleRecoveryVerifier.VerifyRuntime(
                    actors[0], gameplay.Resolve<IWorldItemStackRuntime>(), gameplay.Resolve<IMemoryErasureSealTransactionService>(),
                    gameplay.Resolve<IItemQuantityReservationService>(), gameplay.Resolve<IGameClock>(),
                    gameplay.Resolve<MemoryErasurePublicationRuntime>(), gameplay.Resolve<IGameCalendar>()));
                Write("summary-ui-regression.txt", UiRefreshOptimizationVerification.VerifySummary(
                    summaries[0], actors[0], actors[1]));
                Write("detailed-stats-regression.txt", UiRefreshOptimizationVerification.VerifyDetailedStats(
                    gameplay.Resolve<ICharacterDetailedStatsRuntime>(), summaries[0], actors[0], actors[1]));
                Write("detailed-stats-benchmark.csv", MeasureDetailedStats(
                    gameplay.Resolve<ICharacterDetailedStatsRuntime>(), actors[0]));
                Write("actual-capacity-regression.json", CharacterCapacityBatchProjectionVerifier.Verify(
                    actors[0], gameplay.Resolve<IAnatomyHealthRuntime>(), gameplay.Resolve<IAnatomyProfileCatalog>(),
                    gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>(),
                    gameplay.Resolve<ICharacterPerformanceQuery>(),
                    gameplay.Resolve<IHeritableTraitEffectQuery>()).ToString());
                Write("capacity-contribution-reuse.txt", CharacterCapacityBatchProjectionVerifier.VerifyContributionSnapshotReuse(
                    actors[0], gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>(), gameplay.Resolve<ICharacterPerformanceQuery>()));
                Write("heritable-query-actual.txt", HeritableTraitQueryOptimizationVerifier.VerifyActual(
                    gameplay.Resolve<ICharacterNarrativeQuery>(), gameplay.Resolve<IGameContentCatalog>(),
                    gameplay.Resolve<IHeritableTraitEffectQuery>(),
                    actors.Take(2).Select(actor => new CharacterId(actor.Identity.PersistentId)).ToArray()));
                Write("revision-key-actual.txt", RevisionKeyBufferOptimizationVerifier.VerifyActual(
                    actors[0], gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>(),
                    gameplay.Resolve<ExtremeTraitRuntime>(), gameplay.Resolve<IGameClock>()));
                Write("revision-key-length-actual.json", RevisionKeyLengthPrefixVerifier.VerifyActual(
                    actors[0], gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>()).ToString());
                Write("revision-key-cache-outcome.json", RevisionKeyCacheOutcomeVerifier.VerifyActual(
                    actors[0], gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>()).ToString());
                Write("revision-key-cache-elision-actual.json", RevisionKeyCacheElisionVerifier.VerifyActual(
                    actors[0], gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>()).ToString());
                Write("single-evaluation-read-reuse.txt", CharacterCapacityBatchProjectionVerifier.VerifySingleEvaluationReadReuse(
                    actors[0], gameplay.Resolve<ICharacterPerformanceQuery>()));
                Write("skill-drawback-filtered-capture.txt", SkillDrawbackProjectionOptimizationVerifier.Verify());
                Write("query-cost-collector.txt", GameplayQueryCostCollector.VerifyControlled());
                AcquiredTraitEffectValidationDebugScenarios.VerifyForBatch();
                Write("acquired-effect-validation.txt", "ACQUIRED_EFFECT_VALIDATION=PASS\noriginal active/pending saved fixture; issue text/order, structural-first rejection and definition enumeration preserved");
                Write("public-context-hash.txt", PublicContextHashOptimizationVerifier.Verify());
                Write("public-fact-tuple-actual.json", PublicFactTupleOptimizationVerifier.Verify().ToString());
                Write("skill-draft-catalog-actual.json", SkillDraftCatalogValidationVerifier.VerifyActual(
                    actors[0], gameplay.Resolve<ICharacterSkillGenerationService>(), gameplay.Resolve<ICharacterSkillSystemSettingsProvider>()).ToString());
                Write("skill-policy-draft-actual.json", SkillPolicyDraftValidationVerifier.VerifyActual(
                    actors[0], gameplay.Resolve<ICharacterSkillGenerationService>(), gameplay.Resolve<ICharacterSkillSystemSettingsProvider>()).ToString());
                Write("grid-cache-controlled.json", GridPathCacheAccountingVerifier.Verify().ToString());
                Write("service-link-grid-check-actual.json", ServiceRoomLinkOptimizationVerifier.VerifyActual(
                    gameplay.Resolve<IBuildingWorldQuery>(), gameplay.Resolve<IRoomLayoutCache>(), gameplay.Resolve<IServiceRoomLinkRuntime>()).ToString());
                Write("apparel-policy-item-read-actual.json", ApparelPolicyItemReadVerifier.VerifyActual(scope, actors).ToString());
                Write("exposure-read-continuation-actual.json", ExposureReadContinuationVerifier.VerifyActual(gameplay, actors).ToString());
                Write("effect-cardinality-actual.json", EffectCardinalityOptimizationVerifier.VerifyActual(gameplay, actors).ToString());
                Write("pending-context-read-actual.json", PendingContextReadOptimizationVerifier.VerifyActual(gameplay, actors).ToString());
                Write("consumable-values-actual.json", ConsumableSnapshotOptimizationVerifier.VerifyActual(gameplay, actors).ToString());
                Write("research-archive-actual.json", ResearchArchiveOptimizationVerifier.VerifyActual(gameplay).ToString());
                Write("binding-order-read-actual.json", BindingOrderReadOptimizationVerifier.VerifyActual(actors, gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>()).ToString());
                Write("source-array-ownership-actual.json", SourceArrayOwnershipVerifier.VerifyActual(actors, gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>()).ToString());
                Write("acquired-context-lineage-actual.json", AcquiredContextLineageVerifier.VerifyActual(actors, gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>()).ToString());
                Write("acquired-formula-descriptor.txt", AcquiredFormulaDescriptorOptimizationVerifier.Verify());
                Write("performance-values-regression.json", PerformanceValueQueryOptimizationVerifier.Verify(gameplay, actors).ToString());
                Write("empty-effect-projection.json", GameplayEffectEmptyProjectionVerifier.Verify().ToString());
                Write("thermal-read-actual.json", ThermalReadProjectionOptimizationVerifier.VerifyActual(gameplay, actors).ToString());
                Write("work-move-values.json", WorkMoveValueQueryOptimizationVerifier.VerifyActual(gameplay, actors).ToString());
                Write("carry-values-actual.json", CarryValueQueryOptimizationVerifier.VerifyActual(actors).ToString());
                Write("definition-validation-reuse-actual.json", DefinitionValidationReuseVerifier.VerifyActual().ToString());
                Write("harness-single-snapshot-actual.json", HarnessSingleSnapshotVerifier.VerifyActual(actors).ToString());
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            string materialResult = null;
            yield return ProductionLinkMaterialLifetimeVerifier.VerifyControlled(
                gameplay.Resolve<ProductionPanelOrderContext>(), gameplay.Resolve<ProductionPanelFacilityContext>(),
                gameplay.Resolve<ProductionPanelEnvironmentContext>(), gameplay.Resolve<ProgressionSceneRuntimeReferences>(),
                result => materialResult = result);
            Require(materialResult != null, "Production link Material lifetime verification did not finish.");
            Write("production-link-material.txt", materialResult);
        }
        for (int i = 0; i < 180; ++i) yield return null;
        Snapshot("baseline-before");
        bool attributionOnly = SessionState.GetBool(Key + "attributionOnly", false);
        bool captureDistributions = SessionState.GetBool(Key + "captureDistributions", false);
        bool physicsProbeOnly = ProfileOnly
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PHYSICS_CALLBACK_PROBE") == "1";
        bool massValueOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_MASS_VALUE") == "1";
        bool haulEligibilityOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_ELIGIBILITY") == "1";
        bool worldValueOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_SIGNAL_VALUE") == "1";
        bool warehouseReadOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERVIEW_WAREHOUSES") == "1";
        bool exposureFocusedOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPOSURE_FOCUSED") == "1";
        bool medicalTicksOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEDICAL_READS") == "1";
        bool severeFramesOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SEVERE_FRAMES") == "1";
        bool skillPolicyOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SKILL_POLICY_REUSE") == "1";
        bool burdenValueOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BURDEN_VALUE") == "1";
        bool formulaCoreOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FORMULA_CORE") == "1";
        bool workerQualificationOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKER_QUALIFICATION") == "1";
        bool workerPolicyOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKER_POLICY") == "1";
        bool substanceLookupOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SUBSTANCE_LOOKUP") == "1";
        bool identityCheckpointOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_IDENTITY_CHECKPOINT") == "1";
        bool proficiencyOnly = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PROFICIENCY_LOCAL") == "1";
        bool markerOnly = ProfileOnly && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REQUIRED_MARKER"));
        bool focusedCohortOnly = physicsProbeOnly || massValueOnly || haulEligibilityOnly || worldValueOnly || warehouseReadOnly || exposureFocusedOnly || medicalTicksOnly || severeFramesOnly || skillPolicyOnly || proficiencyOnly || burdenValueOnly || formulaCoreOnly || workerQualificationOnly || workerPolicyOnly || substanceLookupOnly || identityCheckpointOnly || markerOnly || ProfileOnly
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLOW_FRAMES") == "1";
        if (!focusedCohortOnly)
        {
            if (!attributionOnly || captureDistributions) yield return Capture("baseline", 20);
            yield return CaptureRaw("baseline");
        }
        gameplay.Resolve<IGameSpeedController>().SetPaused(true);
        if (!ProfileOnly)
        {
            if (attributionOnly) yield return MeasureScheduledSaveAndRestore();
            else { MeasureSaves(); MeasureGridSearch(); }
            CaptureGridCache("after-save-restore");
        }
        gameplay.Resolve<IGameSpeedController>().SetPaused(false);
        foreach (int population in focusedCohortOnly ? new[] { 300 }
                 : attributionOnly && !SessionState.GetBool(Key + "population300", false)
                     ? new[] { 100 } : new[] { 100, 300 })
        {
            string id = "population-" + population;
            var options = GameplayPerformanceOptions.CreateEditor(id, population, 0, 256, 32, 4,
                180, 25, Path.Combine(Output, id + "-world.json"), Path.Combine(Output, id + ".png"),
                1, false, false, false, false, 0, 3);
            var worldReport = new GameplayPerformanceReport();
            GameplayPerformanceReportEvaluator.Initialize(worldReport, options);
            worldReport.measurementIncludesRendering = false;
            worldReport.measurementUsesNormalNewRun = false;
            var config = new GameplayPerformanceWorldConfigurator(options, worldReport);
            Resources.Add(config);
            yield return config.ConfigureMeasuredWorld();
            if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_LOCATION_REGRESSION") == "1")
            {
                gameplay.Resolve<IGameSpeedController>().SetPaused(true);
                try { Write(id + "-haul-location-regression.txt", VerifyHaulableLocationFilter()); }
                finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
            }
            for (int i = 0; i < (attributionOnly ? 60 : 180); ++i) yield return null;
            if (NumericGameplayProjectionVerifier.IsFocused)
                Write(id + "-numeric-actual.json", NumericGameplayProjectionVerifier.Actual(gameplay,
                    UnityEngine.Object.FindObjectsByType<CharacterActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                        .Where(actor => actor.profile != null).ToArray()).ToString());
            else if (SessionState.GetBool(Key + "verifyOptimizations", false))
                Write(id + "-acquired-context-lineage.json", AcquiredContextLineageVerifier.VerifyPopulation(
                    UnityEngine.Object.FindObjectsByType<CharacterActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                        .Where(actor => actor.profile != null).ToArray(), gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>()).ToString());
            if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_PENDING_OBSERVE") == "1")
            {
                var observed = UnityEngine.Object.FindObjectsByType<CharacterActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                    .Where(actor => actor.profile != null).ToArray();
                int empty = 0, single = 0, multiple = 0, instances = 0, pending = 0;
                foreach (var actor in observed)
                {
                    var state = actor.Progression.CaptureAcquiredTraitState();
                    int count = state.pendingRequests?.Count ?? 0;
                    if (count == 0) empty++; else if (count == 1) single++; else multiple++;
                    pending += count; instances += state.instances?.Count ?? 0;
                }
                Write(id + "-trait-read-shape.txt", $"actors={observed.Length}\nemptyPending={empty}\nsinglePending={single}\nmultiplePending={multiple}\npending={pending}\ninstances={instances}\n");
            }
            if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BODY_PHYSICAL_OBSERVE") == "1")
            {
                var bodies = gameplay.Resolve<ICharacterBodyHealthPersistence>().Capture().characters;
                var liveIds = new HashSet<string>(gameplay.Resolve<ICharacterWorldQuery>().Characters
                    .Where(actor => actor != null).Select(actor => actor.Identity.PersistentId), StringComparer.Ordinal);
                int unmatched = bodies.Count(body => !liveIds.Contains(body.characterId));
                int active = bodies.Count(body => body.currentHealth < body.maxHealth || body.bloodLoss > 0f
                    || body.burningRemainingSeconds > 0f || body.sedationRemainingSeconds > 0f
                    || (body.anatomyNodes?.Any(node => node != null && (node.currentHealth < node.maxHealth
                        || node.missing || node.bleedingPerSecond > 0f || node.infection > 0f || node.rejectionBurden > 0f)) ?? false));
                Write(id + "-body-read-shape.txt", $"characters={bodies.Count}\nanatomyNodes={bodies.Sum(body => body.anatomyNodes?.Count ?? 0)}\nliveActorIds={liveIds.Count}\nunmatchedSavedIds={unmatched}\nactiveHealthConditions={active}\ndowned={bodies.Count(body => body.downed)}\nactorBudgetMinimum=4\nsliceMilliseconds=0.04..0.6\n");
            }
            Snapshot(id + "-before");
            try
            {
                if (massValueOnly) massValueProbe = CreateMassValueProbe();
                if (haulEligibilityOnly) massValueProbe = CreateHaulEligibilityProbe();
                if (worldValueOnly) worldSignalProbe = CreateDangerValueProbe();
                if (medicalTicksOnly) worldSignalProbe = CreateMedicalReadProbe();
                if (warehouseReadOnly)
                {
                    worldSignalProbe = ConsumableSnapshotOptimizationVerifier.CreateWarehouseInputProbe(
                        (SurvivalFoodRuntime)gameplay.Resolve<ISurvivalFoodQuery>(),
                        gameplay.Resolve<ICharacterAiWorldRegistry>(), out string warehouseReport);
                    Write("warehouse-read-regression.txt", warehouseReport);
                }
                if (!focusedCohortOnly && (!attributionOnly || captureDistributions))
                {
                    bool observeBody = ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BODY_PHYSICAL_OBSERVE") == "1";
                    var body = observeBody ? gameplay.Resolve<ICharacterBodyHealthQuery>() as CharacterBodyHealthRuntime : null;
                    Require(!observeBody || body != null, "Actual body runtime unavailable for throughput measurement.");
                    long beforeUpdates = body?.ActorUpdatesForEditor ?? 0;
                    double beforeDelta = body?.ActorDeltaForEditor ?? 0d;
                    float beforeTime = gameplay.Resolve<IGameClock>().Time;
                    yield return Capture(id, population == 300 ? 60 : 25);
                    if (observeBody)
                        Write(id + "-body-throughput.txt", "actorUpdates=" + (body.ActorUpdatesForEditor - beforeUpdates)
                            + "\naccumulatedActorDelta=" + (body.ActorDeltaForEditor - beforeDelta).ToString("R", CultureInfo.InvariantCulture)
                            + "\nelapsedGameTime=" + (gameplay.Resolve<IGameClock>().Time - beforeTime).ToString("R", CultureInfo.InvariantCulture) + "\n");
                }
                if (exposureFocusedOnly || medicalTicksOnly || severeFramesOnly || skillPolicyOnly || proficiencyOnly || burdenValueOnly || formulaCoreOnly || workerQualificationOnly || workerPolicyOnly || substanceLookupOnly || identityCheckpointOnly || markerOnly)
                {
                    if (proficiencyOnly) worldSignalProbe = CreateProficiencyPreparationProbe();
                    if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_APPAREL_FILTER") == "1")
                    {
                        worldSignalProbe = ApparelPolicyItemReadVerifier.CreateCandidateFilterProbe(
                            gameplay.Resolve<CharacterApparelAggregate>(), out string apparelFilterReport);
                        Write("apparel-candidate-filter.txt", apparelFilterReport);
                    }
                    if (identityCheckpointOnly)
                    {
                        worldSignalProbe = WorkCompletionIdentityCausalProductionEntryDebugScenarios.CreateIdentityCheckpointProbe(
                            gameplay.Resolve<ICharacterWorldQuery>(), gameplay.Resolve<CharacterIdentityStateStore>(), out string identityReport);
                        Write("identity-checkpoint.txt", identityReport);
                    }
                    if (substanceLookupOnly)
                    {
                        var substanceActorIds = gameplay.Resolve<ICharacterWorldQuery>().Characters
                            .Where(actor => actor != null && actor.Identity != null).Take(300)
                            .Select(CharacterPersistentIdentity.Require).ToArray();
                        worldSignalProbe = CharacterSubstanceLookupDebugScenarios.CreateProbe(substanceActorIds,
                            gameplay.Resolve<ICharacterConsumablesPersistence>().Capture().substanceStates.Count, out string substanceReport);
                        Write("substance-lookup.txt", substanceReport);
                    }
                    if (workerPolicyOnly)
                    {
                        worldSignalProbe = V23CraftingDebugScenarios.CreateWorkerPolicyProbe(
                            gameplay.Resolve<ICharacterWorldQuery>(), gameplay.Resolve<IWorkerNarrativeQualificationQuery>(),
                            gameplay.Resolve<ICharacterNarrativeQuery>(), out string workerPolicyReport);
                        Write("worker-policy.txt", workerPolicyReport);
                    }
                    if (workerQualificationOnly)
                    {
                        worldSignalProbe = HeritableTraitQueryOptimizationVerifier.CreateWorkerQualificationProbe(
                            gameplay.Resolve<ICharacterNarrativeQuery>(), gameplay.Resolve<ICharacterWorldQuery>(), out string workerReport);
                        Write("worker-qualification.txt", workerReport);
                    }
                    if (formulaCoreOnly)
                    {
                        worldSignalProbe = SkillPolicyDraftValidationVerifier.CreateFormulaCoreProbe(
                            gameplay.Resolve<ICharacterAiWorldRegistry>().Characters,
                            gameplay.Resolve<ICharacterSkillGenerationService>(),
                            gameplay.Resolve<ICharacterSkillSystemSettingsProvider>().Settings,
                            Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FORMULA_INPUT"), out string formulaReport);
                        Write("formula-core-inputs.json", formulaReport);
                    }
                    if (burdenValueOnly)
                    {
                        worldSignalProbe = MovementCapacityReuseVerifier.CreateBurdenHaulProbe(gameplay,
                            gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out string burdenReport);
                        Write("burden-haul-value.txt", burdenReport);
                    }
                    if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SKILL_POLICY_REUSE") == "1")
                    {
                        worldSignalProbe = SkillPolicyDraftValidationVerifier.CreatePreparedPolicyProbe(
                            gameplay.Resolve<ICharacterAiWorldRegistry>().Characters,
                            gameplay.Resolve<ICharacterSkillGenerationService>(),
                            gameplay.Resolve<ICharacterSkillSystemSettingsProvider>().Settings, out string policyReport);
                        Write("skill-prepared-policy.txt", policyReport);
                    }
                    if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NUMERIC_CONTEXT") == "1")
                        Write("exposure-numeric-values.txt", ExposureReadContinuationVerifier.VerifyValueOnlyExposure(
                            gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters));
                    if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SOURCE_SORT") == "1")
                    {
                        worldSignalProbe = SourceArrayOwnershipVerifier.CreateSmallSortProbe(
                            gameplay.Resolve<ICharacterAiWorldRegistry>().Characters,
                            gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>(), out string sourceReport);
                        Write("source-sort-regression.json", sourceReport);
                    }
                    if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OFFSET_BATCH") == "1")
                    {
                        worldSignalProbe = ExposureReadContinuationVerifier.CreateOffsetBatchProbe(
                            gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out string offsetReport);
                        Write("offset-batch-regression.txt", offsetReport);
                    }
                    if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPOSURE_RATE_VALUES") == "1")
                        Write("exposure-rate-regression.json", ExposureReadContinuationVerifier.VerifyRatePruning(
                            gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters));
                    double warmStarted = EditorApplication.timeSinceStartup;
                    float gameStarted = gameplay.Resolve<IGameClock>().Time;
                    while (EditorApplication.timeSinceStartup - warmStarted < 5) yield return null;
                    Write(id + (markerOnly ? "-marker-warmup.txt" : severeFramesOnly ? "-severe-warmup.txt" : medicalTicksOnly ? "-medical-warmup.txt" : "-exposure-warmup.txt"), "unscaledSeconds=" + (EditorApplication.timeSinceStartup - warmStarted)
                        + ";gameSeconds=" + (gameplay.Resolve<IGameClock>().Time - gameStarted));
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PREPARED_TRAIT") == "1")
                {
                    worldSignalProbe = CharacterProgressionDebugScenarios.CreatePreparedTraitDispatchProbe(
                        out IDisposable traitProbeLifetime, out string traitProbeReport);
                    Resources.Add(traitProbeLifetime);
                    Write("prepared-trait-dispatch.txt", traitProbeReport);
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MOOD_FACTOR_IDS") == "1")
                {
                    worldSignalProbe = CharacterMoodPersistenceDebugScenarios.CreateFactorIdReadProbe(
                        gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out string moodIdsReport);
                    Write("effect-context-factor-ids.txt", moodIdsReport);
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EMPTY_EFFECT_SOURCES") == "1")
                {
                    worldSignalProbe = ExposureReadContinuationVerifier.CreateEmptySourceProbe(
                        gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out string emptySourceReport);
                    Write("empty-effect-sources.txt", emptySourceReport);
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_VALIDATED_DRAFT_POLICY") == "1")
                {
                    worldSignalProbe = SkillPolicyDraftValidationVerifier.CreateValidatedPolicyProbe(
                        gameplay.Resolve<ICharacterAiWorldRegistry>().Characters,
                        gameplay.Resolve<ICharacterSkillGenerationService>(),
                        gameplay.Resolve<ICharacterSkillSystemSettingsProvider>().Settings, out string draftPolicyReport);
                    Write(Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SHARED_DRAFT_EVIDENCE") == "1"
                        ? "draft-evidence-shared.txt" : "validated-draft-policy.txt", draftPolicyReport);
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PUBLIC_MATERIAL_LOCAL") == "1")
                {
                    bool requiredPriority = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PUBLIC_PRIORITY_ID_REUSE") == "1";
                    string publicMaterialReport;
                    worldSignalProbe = requiredPriority
                        ? NarrativeContextLifetimeDebugScenarios.CreateRequiredPriorityProbe(
                            gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out publicMaterialReport)
                        : NarrativeContextLifetimeDebugScenarios.CreatePublicMaterialProbe(
                            gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out publicMaterialReport);
                    Write(Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PUBLIC_PREPARATION_REUSE") == "1"
                        ? "public-preparation-reuse.txt" : requiredPriority ? "public-priority-id-reuse.txt" : "public-material-local.txt", publicMaterialReport);
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SHARED_PUBLIC_GROWTH") == "1")
                {
                    worldSignalProbe = NarrativeContextLifetimeDebugScenarios.CreateSharedGrowthProbe(
                        gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out string sharedGrowthReport);
                    Write("public-growth-shared.txt", sharedGrowthReport);
                }
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SHARED_SKILL_HEADER") == "1")
                {
                    worldSignalProbe = NarrativeContextLifetimeDebugScenarios.CreateSharedHeaderProbe(
                        gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out string sharedHeaderReport);
                    Write("skill-header-shared.txt", sharedHeaderReport);
                }
                if (physicsProbeOnly)
                    yield return CapturePhysicsCallbackComparison();
                else yield return CaptureRaw(id);
                if (medicalTicksOnly) yield return CaptureRaw("medical-" + id);
                if (exposureFocusedOnly || SessionState.GetBool(Key + "exposureAttribution", false)
                    || ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPOSURE_OBSERVE") == "1")
                    yield return CaptureRaw("exposure-" + id, waitForExposureStep: true);
            }
            finally
            {
                massValueProbe = null;
                worldSignalProbe = null;
                new GameplayPerformanceWorldSummaryCollector(options, worldReport).Capture(0, Errors.Count, Errors);
                Write(id + "-world.json", JsonUtility.ToJson(worldReport, true));
            }
            Require(worldReport.actualActorCount >= population, "Requested population was not active.");
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GRID_STORAGE") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("grid-storage-regression.json", GridPathCacheAccountingVerifier.PrepareStorageProbe().ToString());
                yield return CaptureRaw("grid-storage");
            }
            finally
            {
                GridPathCacheAccountingVerifier.ReleaseStorageProbe();
                gameplay.Resolve<IGameSpeedController>().SetPaused(false);
            }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STOCK_READ_REGRESSION") == "1")
        {
            int shops = 0;
            foreach (Shop shop in gameplay.Resolve<IBuildingWorldQuery>().Buildings.OfType<Shop>())
            {
                int expected = shop.ProductSnapshots.Sum(product => product.Quantity);
                Require(shop.CurrentStock == expected && shop.HasAvailableStock == (expected > 0),
                    "Shop quantity/availability differs from its product list.");
                shops++;
            }
            Require(shops > 0, "No actual shop was available for quantity comparison.");
            Write("stock-read-comparison.txt", $"PASS_STOCK_READ; actual_shops={shops}; oracle=public product quantities");
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPOSURE_VALUES_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("effect-source-preparation.txt", ExposureReadContinuationVerifier.VerifySourcePreparation(gameplay));
                Write("effect-source-skill-burdens.txt", SkillDrawbackProjectionOptimizationVerifier.Verify());
                Write("exposure-numeric-values.txt", ExposureReadContinuationVerifier.VerifyValueOnlyExposure(
                    gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters));
                Write("exposure-single-capacity-values.json", PerformanceValueQueryOptimizationVerifier.VerifySingleValues(
                    gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters).ToString());
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STAT_DEFAULTS_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("stat-default-traversal-regression.txt", CharacterMoodPersistenceDebugScenarios.VerifyMoodValueUpdateModes(
                    gameplay.Resolve<ICharacterWorldQuery>().Characters, gameplay.Resolve<IGameClock>()));
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MOOD_VALUE_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("mood-value-update-regression.txt", CharacterMoodPersistenceDebugScenarios.VerifyMoodValueUpdateModes(
                    gameplay.Resolve<ICharacterWorldQuery>().Characters, gameplay.Resolve<IGameClock>()));
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MOOD_SNAPSHOT_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("mood-snapshot-reuse-regression.txt", CharacterMoodPersistenceDebugScenarios.VerifyRecalculatedSnapshotReuse(
                    gameplay.Resolve<ICharacterWorldQuery>().Characters, gameplay.Resolve<IGameClock>()));
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SOURCE_SORT_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("source-sort-key-regression.json", SourceArrayOwnershipVerifier.VerifySourceSortKeyForBatch(
                    gameplay.Resolve<ICharacterWorldQuery>().Characters, gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>()).ToString());
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_INSTALLED_NODES_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                var definition = gameplay.Resolve<ICharacterWorldQuery>().Characters
                    .First(actor => actor != null && !actor.IsOwner && actor.Identity.Data != null).Identity.Data;
                Write("installed-node-read-regression.txt", CombatSystemDebugScenarios.VerifyInstalledPartNodeReadForBatch(definition));
                Write("installed-effect-ownership-regression.txt", SurgeryDebugScenarios.RunReplacementEffectProjectionFocused());
                var bodies = gameplay.Resolve<ICharacterBodyHealthPersistence>().Capture().characters;
                Write("installed-node-actual-shape.txt", $"characters={bodies.Count}; installed_nodes={bodies.Sum(body => body.anatomyNodes.Count(node => !string.IsNullOrWhiteSpace(node.installedPartId)))}");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TIMED_NEEDS_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("timed-need-forecast-regression.txt", SurvivalDebugScenarios.VerifyTimedNeedForecastForBatch(
                    gameplay.Resolve<ICharacterWorldQuery>().Characters,
                    gameplay.Resolve<ICharacterNeedBalanceRuntime>(), gameplay.Resolve<IDungeonDebugRuleQuery>()));
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BODY_OWNER_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                var definition = gameplay.Resolve<ICharacterWorldQuery>().Characters
                    .First(actor => actor != null && !actor.IsOwner && actor.Identity.Data != null).Identity.Data;
                Write("body-owner-regression.txt", CombatSystemDebugScenarios.VerifyBodyActorOwnershipForBatch(definition));
                var savedBodies = gameplay.Resolve<ICharacterBodyHealthPersistence>().Capture().characters;
                var liveIds = new HashSet<string>(gameplay.Resolve<ICharacterWorldQuery>().Characters
                    .Where(actor => actor != null).Select(actor => actor.Identity.PersistentId), StringComparer.Ordinal);
                Require(savedBodies.Count == liveIds.Count && savedBodies.All(body => liveIds.Contains(body.characterId)),
                    "Performance initialization left health rows without a live owner.");
                Write("body-owner-actual.txt", $"PASS_BODY_OWNER_ACTUAL; live_ids={liveIds.Count}; saved_body_rows={savedBodies.Count}; unmatched=0");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_OFFER_REUSE") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                CharacterProgressionDebugScenarios.VerifyAcquiredTraitNoOfferDiagnosticForBatch();
                Require(CharacterProgressionDebugScenarios.RunAcquiredTraitAutomaticProducerResumeScenario(),
                    "Acquired-trait frozen module-selection resume failed.");
                Write("trait-offer-reuse-regression.txt", "PASS_TRAIT_OFFER_REUSE; authored_positive_and_empty_domain_failures; frozen_selection_json_and_changed_live_facts; producer_resume; controlled_transport_not_native_inference");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORK_CAPACITY_REUSE") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("work-capacity-reuse-regression.json", MovementCapacityReuseVerifier.VerifyWork(gameplay,
                gameplay.Resolve<ICharacterWorldQuery>().Characters).ToString()); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORK_ENVIRONMENT_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("work-environment-reuse-regression.txt", WorkPriorityDebugScenarios.VerifyCandidateEnvironmentReuseForBatch()); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OWNER_SCOPED_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("owner-scoped-read-regression.txt", FacilityBufferMassAdmissionDebugScenarios.VerifyOwnerScopedAuthorityReadsForBatch(
                    gameplay.Resolve<IFacilityBufferDestinationClaimAuthorityQuery>(), gameplay.Resolve<IFacilityBufferMassCapacityAuthorityQuery>()));
                FluidFacilityInputOwnerDebugContract.Verify();
                DefenseFacilityInputOwnerDebugScenarios.RunAll();
                WildlifeCareInputOwnerDebugScenarios.RunAll();
                EquipmentEvolutionInputOwnerDebugScenarios.RunAll();
                EquipmentModuleInputOwnerDebugScenarios.Run();
                Write("owner-scoped-consumer-regression.txt", "PASS_OWNER_CONSUMERS; fluid_defense_wildlife_equipment_evolution_module; existing_controlled_fixtures=true");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_AUTO_SUBSTANCE_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("automatic-substance-read-regression.txt", SurvivalDebugScenarios.VerifyAutomaticUseReadsForBatch(gameplay)); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_VITALS_READ_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("vitals-read-regression.txt", Wim023VitalsNoHealDebugScenarios.VerifyNarrowReadForBatch(
                    gameplay.Resolve<ICharacterBodyHealthQuery>(), gameplay.Resolve<ICharacterWorldQuery>().Characters));
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BODY_PHYSICAL_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("body-physical-regression.txt", CharacterAnatomyProjectionVerifier.Verify(false));
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_PENDING_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("trait-pending-read-guard.txt", CharacterProgressionDebugScenarios.VerifyTraitPendingReadGuardForBatch());
                Write("trait-dispatch-order.txt", CharacterProgressionDebugScenarios.VerifyTraitDispatchOrderForBatch());
                CharacterProgressionDebugScenarios.VerifyStaleTraitEvidenceForBatch();
                Write("trait-stale-evidence.txt", "PASS_TRAIT_STALE_EVIDENCE; existing versioned/unversioned evidence, callback ordering, state/ledger replacement, owner invalidation and producer resume");
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HARNESS_READ_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("harness-read-controlled.json", HarnessSingleSnapshotVerifier.VerifyControlled().ToString());
                Write("harness-read-actual.json", HarnessSingleSnapshotVerifier.VerifyActual(
                    UnityEngine.Object.FindObjectsByType<CharacterActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                        .Where(actor => actor.profile != null).ToArray(), false).ToString());
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONSUMABLE_READ_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try { Write("consumable-read-reuse.json", ConsumableSnapshotOptimizationVerifier.VerifyActual(gameplay,
                UnityEngine.Object.FindObjectsByType<CharacterActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                    .Where(actor => actor.profile != null).ToArray(), false).ToString()); }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_APPAREL_MASS_REGRESSION") == "1"
            || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_MASS_VALUE") == "1"))
            Write("apparel-mass-signatures.txt", VerifyApparelMassSignatures());
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_MASS_VALUE") == "1")
            Write("haul-carry-value-regression.txt", VerifyHaulCarryReadReuse());
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WAREHOUSE_MASS_REGRESSION") == "1")
            Write("warehouse-definition-mass.txt", VerifyWarehouseDefinitionMass());
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_INPUT_READ_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("revision-key-regression.json", RevisionKeyBufferOptimizationVerifier.Verify());
                CharacterActor[] inputActors = gameplay.Resolve<ICharacterAiWorldRegistry>().Characters
                    .Where(actor => actor != null).Take(2).ToArray();
                Write("condition-key-actual.jsonl", string.Join("\n", inputActors.Select(actor =>
                    RevisionKeyBufferOptimizationVerifier.VerifyActual(actor,
                        gameplay.Resolve<CharacterDerivedStatsSnapshotProjector>(),
                        gameplay.Resolve<ExtremeTraitRuntime>(), gameplay.Resolve<IGameClock>()))));
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SINGLE_CAPACITY_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                CharacterActor[] actualActors = gameplay.Resolve<ICharacterAiWorldRegistry>().Characters
                    .Where(actor => actor != null).Take(2).ToArray();
                Write("single-capacity-comparison.json",
                    PerformanceValueQueryOptimizationVerifier.VerifySingleValues(gameplay, actualActors).ToString());
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ACQUIRED_READ_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("acquired-effect-owner-comparison.json", EmptyAcquiredProjectionVerifier.VerifyOwnerReadGuard(
                    gameplay, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters).ToString());
            }
            finally { gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FILTERED_ITEMS_REGRESSION") == "1")
        {
            Write("filtered-item-comparison.json", HarnessSingleSnapshotVerifier.VerifyFilteredSnapshots(
                gameplay.Resolve<IWorldItemStackRuntime>(), gameplay.Resolve<IApparelDefinitionCatalog>()).ToString());
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                filteredItemProbe = HarnessSingleSnapshotVerifier.CreateFilteredReadProbe(
                    gameplay.Resolve<IWorldItemStackRuntime>(), gameplay.Resolve<IApparelDefinitionCatalog>(), out var filteredProbeScope);
                Write("filtered-item-probe-scope.json", filteredProbeScope.ToString());
                yield return CaptureRaw("filtered-items");
            }
            finally
            {
                filteredItemProbe = null;
                gameplay.Resolve<IGameSpeedController>().SetPaused(false);
            }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_APPAREL_POLICY_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_APPAREL_POLICY_SELECTION") == "1")
                    Write("apparel-policy-regression.json", ApparelPolicyItemReadVerifier.VerifyActualReadOnly(
                        scope, gameplay.Resolve<ICharacterAiWorldRegistry>().Characters.Take(4).ToArray()).ToString());
                else
                    Write("apparel-policy-regression.json", ApparelPolicyItemReadVerifier.VerifyControlled().ToString());
                apparelPolicyProbe = ApparelPolicyItemReadVerifier.CreateRawProbe(
                    gameplay.Resolve<CharacterApparelAggregate>(), out var apparelProbeScope);
                Write("apparel-policy-probe-scope.json", apparelProbeScope.ToString());
                yield return CaptureRaw("apparel-policy");
            }
            finally
            {
                apparelPolicyProbe = null;
                gameplay.Resolve<IGameSpeedController>().SetPaused(false);
            }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_SIGNAL_VALUE") == "1")
            Write("world-signal-value-survival.txt", ConsumableSnapshotOptimizationVerifier.VerifySurvivalReads(
                (SurvivalFoodRuntime)gameplay.Resolve<ISurvivalFoodQuery>(),
                gameplay.Resolve<IWorldItemStackRuntime>(), gameplay.Resolve<IItemDefinitionCatalog>(),
                gameplay.Resolve<IWildlifeSpeciesCatalogProvider>()));
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERVIEW_WAREHOUSES") == "1")
            Write("warehouse-read-survival.txt", ConsumableSnapshotOptimizationVerifier.VerifySurvivalReads(
                (SurvivalFoodRuntime)gameplay.Resolve<ISurvivalFoodQuery>(),
                gameplay.Resolve<IWorldItemStackRuntime>(), gameplay.Resolve<IItemDefinitionCatalog>(),
                gameplay.Resolve<IWildlifeSpeciesCatalogProvider>()));
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_SIGNAL_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("world-signal-survival-values.txt", ConsumableSnapshotOptimizationVerifier.VerifySurvivalReads(
                    (SurvivalFoodRuntime)gameplay.Resolve<ISurvivalFoodQuery>(),
                    gameplay.Resolve<IWorldItemStackRuntime>(), gameplay.Resolve<IItemDefinitionCatalog>(),
                    gameplay.Resolve<IWildlifeSpeciesCatalogProvider>()));
                int compared = 0;
                foreach (var actor in gameplay.Resolve<ICharacterAiWorldRegistry>().Characters.Take(2))
                {
                    var full = actor.Stats.EvaluatePerformance(CharacterPerformanceFormulaIds.RiskDetection);
                    var value = actor.Stats.EvaluatePerformanceValue(CharacterPerformanceFormulaIds.RiskDetection);
                    Require(full.FormulaId == value.FormulaId && full.IsApplicable == value.IsApplicable
                        && BitConverter.SingleToInt32Bits(full.Value) == BitConverter.SingleToInt32Bits(value.Value)
                        && Newtonsoft.Json.JsonConvert.SerializeObject(full.Failure)
                            == Newtonsoft.Json.JsonConvert.SerializeObject(value.Failure),
                        "Wildlife risk-detection numeric result changed.");
                    compared++;
                }
                Require(compared == 2, "Risk-detection comparison requires two actual actors.");
                Write("world-signal-risk-values.txt", "PASS_RISK_DETECTION_VALUES; actual_actors=2; formula/applicability/value/failure=full query");
                worldSignalProbe = ConsumableSnapshotOptimizationVerifier.CreateSurvivalInputProbe(
                    (SurvivalFoodRuntime)gameplay.Resolve<ISurvivalFoodQuery>(), gameplay.Resolve<IWorldItemStackRuntime>());
                Write("world-signal-input-probe-scope.txt", "Cold item snapshot cache only; other services warmed. Before=original full item snapshot materialization. After=one value array plus two detailed perishable reads used by overview. Cache setup outside markers; no whole-overview or whole-game CPU claim.");
                yield return CaptureRaw("world-signal-inventory");
            }
            finally { worldSignalProbe = null; gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        if (ProfileOnly && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TREATMENT_SELECTION_REGRESSION") == "1")
        {
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            try
            {
                Write("toxicity-selection-regression.txt", SurvivalDebugScenarios.VerifyToxicitySelectionForBatch(gameplay));
                treatmentSelectionProbe = SurvivalDebugScenarios.CreateToxicitySelectionProbe(gameplay);
                Write("toxicity-selection-probe-scope.txt", "Same actual roster/status data, clock paused; old local LINQ selector vs production selector; alternating order; selection only, no treatment command.");
                yield return CaptureRaw("treatment-selection");
            }
            finally { treatmentSelectionProbe = null; gameplay.Resolve<IGameSpeedController>().SetPaused(false); }
        }
        Snapshot("end-before-gc");
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Snapshot("end-after-gc");
        if (skillPending) VerifySkillPendingRegression();
        Write("errors.txt", string.Join("\n\n", Errors));
    }

    private static Action CreateDangerValueProbe()
    {
        var actors = gameplay.Resolve<ICharacterAiWorldRegistry>().Characters
            .Where(actor => actor != null && actor.Stats != null).Take(4).ToArray();
        Require(actors.Length == 4, "Danger multiplier comparison requires four actual actors.");
        IEnumerable<string>[] conditions = { null, new[] { "state:sated" }, new[] { "state:injured" } };
        int compared = 0;
        foreach (var actor in actors)
        foreach (var condition in conditions)
        {
            float original = actor.Stats.GetDetailedStatMultiplier(GameplayEffectTargetIds.DangerDetection, condition);
            float numeric = actor.Stats.GetStatMultiplierValue(GameplayEffectTargetIds.DangerDetection, condition);
            Require(original == numeric && !float.IsNaN(original) && !float.IsInfinity(original),
                "Numeric danger-detection multiplier changed its value or conditions.");
            compared++;
        }
        Write("danger-value-regression.txt", "PASS_DANGER_VALUE; actualActors=" + actors.Length
            + "; comparisons=" + compared + "; default/sated/injured inputs; original public full query");
        Write("danger-value-inputs.json", Newtonsoft.Json.JsonConvert.SerializeObject(actors.Select(actor => new {
            actorId = actor.Identity.PersistentId, hunger = actor.Stats.GetConditionValue(CharacterCondition.HUNGER),
            actor.Stats.InjurySeverity
        }), Newtonsoft.Json.Formatting.Indented));
        var fullMarker = new ProfilerMarker("Audit.DangerValue.Full");
        var valueMarker = new ProfilerMarker("Audit.DangerValue.Numeric");
        return () => {
            double original = 0, numeric = 0;
            using (fullMarker.Auto())
                foreach (var actor in actors) original += actor.Stats.GetDetailedStatMultiplier(GameplayEffectTargetIds.DangerDetection);
            using (valueMarker.Auto())
                foreach (var actor in actors) numeric += actor.Stats.GetStatMultiplierValue(GameplayEffectTargetIds.DangerDetection);
            Require(original == numeric, "Paired current danger multipliers disagree.");
        };
    }

    private static Action CreateMedicalReadProbe()
    {
        var anatomy = gameplay.Resolve<IAnatomyHealthRuntime>();
        Require(anatomy is CharacterBodyHealthRuntime, "Actual scalar anatomy backend unavailable.");
        var world = gameplay.Resolve<ICharacterConsumablesWorldPort>();
        var actors = gameplay.Resolve<ICharacterAiWorldRegistry>().Characters
            .Where(actor => actor != null && !actor.IsDead && actor.characterType == CharacterType.NPC).ToArray();
        Require(actors.Length >= 2, "Medical reads require actual NPC actors.");
        float bleeding = SurgeryEmergencyCauseRules.AcuteBleedingMinimum;
        float infection = Mathf.Min(SurgeryEmergencyCauseRules.AcuteInfectionMinimum, SurgeryEmergencyCauseRules.CriticalInfectionMinimum);
        float health = SurgeryEmergencyCauseRules.CriticalHealthRatioMaximum;
        bool FullRisk(CharacterActor actor) => anatomy.GetAnatomySnapshot(actor).Nodes.Any(node => node != null && !node.missing
            && (node.bleedingPerSecond >= bleeding || node.infection >= infection || node.HealthRatio <= health));
        foreach (var actor in actors)
            Require(FullRisk(actor) == anatomy.MayHaveNodeHealthRisk(actor, bleeding, infection, health),
                "Scalar anatomy risk differs from its detached snapshot.");
        AnatomyNodeHealthState Node(float bleed = 0f, float infect = 0f, float hp = 100f, bool missing = false) =>
            new() { bleedingPerSecond = bleed, infection = infect, maxHealth = 100f, currentHealth = hp, missing = missing };
        var cases = new (AnatomyNodeHealthState[] Nodes, bool Risk)[] {
            (Array.Empty<AnatomyNodeHealthState>(), false), (new[] { Node() }, false),
            (new[] { Node(bleeding - 0.001f) }, false), (new[] { Node(bleeding) }, true),
            (new[] { Node(infect: infection - 0.001f) }, false), (new[] { Node(infect: infection) }, true),
            (new[] { Node(hp: health * 100f) }, true), (new[] { Node(hp: health * 100f + 0.01f) }, false),
            (new[] { Node(1f, 100f, 0f, true) }, false), (new[] { null, Node() }, false),
            (new[] { Node(), Node(infect: infection) }, true) };
        foreach (var entry in cases)
            Require(CharacterBodyHealthRuntime.HasPresentNodeHealthRisk(entry.Nodes, bleeding, infection, health) == entry.Risk,
                "Anatomy risk threshold or missing-node filtering changed.");
        var first = world.CharacterIds.OrderBy(id => id.Value, StringComparer.Ordinal)
            .Select(id => world.TryGetActor(id, out CharacterConsumablesActorSnapshot value) ? value : default).ToArray();
        var ordered = world.EnumerateActorsById().ToArray();
        Require(first.SequenceEqual(ordered), "Ordered meal enumeration changed actual actor fields or order.");
        var controlled = new[] { actors[1], actors[0], actors[1], null };
        var expectedIds = controlled.Where(actor => actor != null).Select(CharacterPersistentIdentity.Require)
            .Distinct().OrderBy(id => id.Value, StringComparer.Ordinal).ToArray();
        var entries = CharacterConsumablesWorldReferences.OrderActorsById(controlled).ToArray();
        Require(entries.Select(entry => entry.Id).SequenceEqual(expectedIds)
            && entries.All(entry => ReferenceEquals(entry.Actor, controlled.First(actor => actor != null
                && CharacterPersistentIdentity.Require(actor).Equals(entry.Id)))), "Meal actor ordering/dedup precedence changed.");
        Write("medical-read-regression.txt", $"PASS_MEDICAL_READS; actualNpcActors={actors.Length}; actualMealActors={ordered.Length}; riskBoundaries={cases.Length}; full/scalar risks=equal; meal actor fields/order=equal; controlled duplicates/null/order=equal; no owner command issued");
        var oldRisk = new ProfilerMarker("Audit.MedicalRead.FullSnapshot");
        var newRisk = new ProfilerMarker("Audit.MedicalRead.ScalarRisk");
        var oldActors = new ProfilerMarker("Audit.MealActors.LinearLookup");
        var newActors = new ProfilerMarker("Audit.MealActors.OrderedEnumeration");
        return () => {
            int beforeRisk = 0, afterRisk = 0;
            using (oldRisk.Auto()) foreach (var actor in actors) if (FullRisk(actor)) beforeRisk++;
            using (newRisk.Auto()) foreach (var actor in actors)
                if (anatomy.MayHaveNodeHealthRisk(actor, bleeding, infection, health)) afterRisk++;
            Require(beforeRisk == afterRisk, "Paired anatomy risk queries disagree.");
            long before = 0, after = 0;
            using (oldActors.Auto())
                foreach (var id in world.CharacterIds.OrderBy(id => id.Value, StringComparer.Ordinal))
                    if (world.TryGetActor(id, out var actor)) before += BitConverter.SingleToInt32Bits(actor.Hunger);
            using (newActors.Auto())
                foreach (var actor in world.EnumerateActorsById()) after += BitConverter.SingleToInt32Bits(actor.Hunger);
            Require(before == after, "Paired meal actor reads disagree.");
        };
    }

    private sealed class EnumerationOnlyComponents : IEnumerable<ItemInstanceComponentSaveData>
    {
        internal IEnumerable<ItemInstanceComponentSaveData> Source;
        internal EnumerationOnlyComponents(IEnumerable<ItemInstanceComponentSaveData> source) => Source = source;
        public IEnumerator<ItemInstanceComponentSaveData> GetEnumerator() =>
            (Source ?? Array.Empty<ItemInstanceComponentSaveData>()).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static int ReadHaulGuardCodes(IEnumerable<ItemInstanceComponentSaveData> components)
    {
        int result = FacilityOutputExactRouteCustodyCodec.HasAnyCustody(components) ? 1 : 0;
        if (FacilityOutputExactRouteCustodyCodec.IsRouteBlocked(components)) result |= 2;
        if (FacilityOutputExactRouteCustodyCodec.TryRead(components, out var metadata))
            result |= 4 | (((int)metadata.Phase + 1) << 3);
        return result;
    }

    private static bool DrainOpenBefore(Dictionary<string, ProductionInputDestinationCustodyDrainSaveData> drains, string id)
    {
        string destination = id ?? string.Empty;
        return destination.Length > 0 && drains.Values.Any(value => value != null
            && string.Equals(value.sourceDestinationId, destination, StringComparison.Ordinal));
    }

    private static Action CreateHaulEligibilityProbe()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var planner = gameplay.Resolve<IWorldItemHaulPlanningService>();
        var repository = (WorldItemRepository)typeof(WorldItemHaulPlanningService).GetField("repository", flags).GetValue(planner);
        var state = (WorldItemRepositoryState)typeof(WorldItemRepository).GetProperty("state", flags).GetValue(repository);
        var drains = state.PendingProductionInputDestinationDrains;
        var records = repository.Records.Where(record => record != null).ToArray();
        var sources = new IEnumerable<ItemInstanceComponentSaveData>[records.Length];
        var destinations = new string[records.Length];
        var wrappers = records.Select(record => new EnumerationOnlyComponents(record.components)).ToArray();
        int cases = VerifyHaulEligibilityReads();
        foreach (var record in records)
            Require(ReadHaulGuardCodes(record.components) == ReadHaulGuardCodes(new EnumerationOnlyComponents(record.components))
                && repository.IsProductionInputDestinationDrainOpen(record.destinationId) == DrainOpenBefore(drains, record.destinationId),
                "Actual custody or pending-drain read changed.");
        Write("haul-eligibility-regression.txt", $"PASS_HAUL_ELIGIBILITY; actualRecords={records.Length}; nonemptyComponents={records.Count(record => record.components?.Count > 0)}; pendingDrains={drains.Count}; controlledCases={cases}; list/enumeration/route phases/duplicate/malformed/publication fence/drain add-remove=equal");
        var before = new ProfilerMarker("Audit.HaulEligibility.Enumeration");
        var after = new ProfilerMarker("Audit.HaulEligibility.Indexed");
        return () => {
            for (int i = 0; i < records.Length; i++)
            {
                sources[i] = records[i].components;
                wrappers[i].Source = sources[i];
                destinations[i] = records[i].destinationId;
            }
            long original = 0, current = 0;
            using (before.Auto())
                for (int i = 0; i < records.Length; i++)
                    original += ReadHaulGuardCodes(wrappers[i]) + (DrainOpenBefore(drains, destinations[i]) ? 128 : 0);
            using (after.Auto())
                for (int i = 0; i < records.Length; i++)
                    current += ReadHaulGuardCodes(sources[i]) + (repository.IsProductionInputDestinationDrainOpen(destinations[i]) ? 128 : 0);
            Require(original == current, "Paired actual haul eligibility reads disagree.");
        };
    }

    private static int VerifyHaulEligibilityReads()
    {
        int cases = 0;
        void Check(IEnumerable<ItemInstanceComponentSaveData> components, bool any, bool valid, bool blocked)
        {
            Require(FacilityOutputExactRouteCustodyCodec.HasAnyCustody(components) == any
                && FacilityOutputExactRouteCustodyCodec.TryRead(components, out _) == valid
                && FacilityOutputExactRouteCustodyCodec.IsRouteBlocked(components) == blocked,
                "Custody classification changed.");
            Require(ReadHaulGuardCodes(components) == ReadHaulGuardCodes(new EnumerationOnlyComponents(components)),
                "List and general enumeration custody reads disagree.");
            cases++;
        }
        Check(null, false, false, false);
        Check(new List<ItemInstanceComponentSaveData>(), false, false, false);
        var ordinary = new ItemInstanceComponentSaveData { componentTypeId = "qa:ordinary" };
        Check(new[] { ordinary, null }, false, false, false);
        ItemInstanceComponentSaveData Custody(FacilityOutputExactRouteCustodyPhase phase)
        {
            bool routed = phase != FacilityOutputExactRouteCustodyPhase.OriginBuffered;
            return FacilityOutputExactRouteCustodyCodec.Create(new FacilityOutputExactRouteCustodyMetadata(
                phase, "qa:batch", "qa:outcome", "qa:planned", "qa:line", "qa:commit",
                0, 1, 1, 1, 1, 1, 1, "material:lumber", "", "qa:component", "qa:origin",
                routed ? "qa:target" : "", "qa:stack", "qa:stack", Vector2Int.zero, 0, 1, 1,
                routed ? "qa:route" : "", routed ? "qa:request" : "", routed ? "qa:receipt" : "",
                routed ? 0 : -1, routed ? new string('a', 64) : "", "", routed ? "qa:target" : ""));
        }
        var route = Custody(FacilityOutputExactRouteCustodyPhase.Routable);
        Check(new List<ItemInstanceComponentSaveData> { ordinary, route, null }, true, true, false);
        Check(new[] { route, route }, true, false, true);
        var malformed = Custody(FacilityOutputExactRouteCustodyPhase.Routable); malformed.schemaVersion++;
        Check(new[] { malformed }, true, false, true);
        Check(new[] { Custody(FacilityOutputExactRouteCustodyPhase.OriginBuffered) }, true, true, true);
        Check(new[] { Custody(FacilityOutputExactRouteCustodyPhase.PhysicalPending) }, true, true, true);
        Check(new[] { new ItemInstanceComponentSaveData {
            componentTypeId = PlannedOutputPublicationComponentCodec.PublicationComponentTypeId } }, false, false, true);
        var repository = new WorldItemRepository(new GuidPersistentIdGenerator(), new DungeonRuntimeAggregateRootStore());
        Require(!repository.IsProductionInputDestinationDrainOpen(null)
            && !repository.IsProductionInputDestinationDrainOpen("qa:source"), "Empty drain query changed.");
        repository.SetPendingProductionInputDestinationDrain(new ProductionInputDestinationCustodyDrainSaveData {
            stepOperationId = "qa:drain", sourceDestinationId = "qa:source" });
        Require(repository.IsProductionInputDestinationDrainOpen("qa:source")
            && !repository.IsProductionInputDestinationDrainOpen("qa:other")
            && !repository.IsProductionInputDestinationDrainOpen(" qa:source "), "Pending drain destination matching changed.");
        Require(repository.RemovePendingProductionInputDestinationDrain("qa:drain")
            && !repository.IsProductionInputDestinationDrainOpen("qa:source"), "Removed drain remained open.");
        return cases + 3;
    }

    private static Action CreateMassValueProbe()
    {
        var mass = gameplay.Resolve<IPhysicalItemMassQuery>();
        var apparel = gameplay.Resolve<IWorldItemStackRuntime>().GetAllStacks()
            .Where(stack => stack.Components.Any(component => component != null
                && component.componentTypeId == ItemInstanceComponentIds.Apparel)).ToArray();
        Require(apparel.Length > 0, "No actual apparel for paired mass reads.");
        Write("mass-value-inputs.json", Newtonsoft.Json.JsonConvert.SerializeObject(apparel.Select(stack => new {
            stack.StackId, stack.ItemId, stack.ItemInstanceId,
            componentSignature = ItemReservationSignature.Create(stack.ItemId, stack.Components)
        }), Newtonsoft.Json.Formatting.Indented));
        var subjectMarker = new ProfilerMarker("Audit.MassValue.Subject");
        var valueMarker = new ProfilerMarker("Audit.MassValue.Numeric");
        return () => {
            long original = 0, numeric = 0;
            using (subjectMarker.Auto())
                foreach (var stack in apparel)
                    original += mass.GetStackUnitMass((ItemDefinitionId)stack.ItemId,
                        PhysicalItemMassSubjectAdapter.Create(mass, (ItemDefinitionId)stack.ItemId,
                            stack.ItemInstanceId, stack.Components)).Value;
            using (valueMarker.Auto())
                foreach (var stack in apparel)
                    numeric += PhysicalItemMassSubjectAdapter.GetUnitMass(mass, (ItemDefinitionId)stack.ItemId,
                        stack.ItemInstanceId, stack.Components).Value;
            Require(original == numeric, "Paired actual apparel mass reads disagree.");
        };
    }

    private static string VerifyApparelMassSignatures()
    {
        var items = gameplay.Resolve<IWorldItemStackRuntime>();
        var mass = gameplay.Resolve<IPhysicalItemMassQuery>();
        var stacks = items.GetAllStacks();
        Write("item-canonical-strings.txt", VerifyItemCanonicalStrings(stacks));
        var apparel = stacks.Where(stack => stack.Components
            .Any(component => component != null && component.componentTypeId == ItemInstanceComponentIds.Apparel)).ToArray();
        Require(apparel.Length > 0, "No actual apparel for mass/signature comparison.");
        int comparisons = 0, rejected = 0;
        foreach (var stack in apparel)
        {
            var components = stack.Components.Select(component => component?.Clone()).ToList();
            void Compare()
            {
                var subject = PhysicalItemMassSubjectAdapter.Create(mass,
                    (ItemDefinitionId)stack.ItemId, stack.ItemInstanceId, components);
                Require(subject.ComponentFingerprint == ItemReservationSignature.Create(stack.ItemId, components),
                    "Captured apparel component changed reservation signature.");
                Require(mass.GetStackUnitMass((ItemDefinitionId)stack.ItemId, subject).Value
                    == mass.GetDefinitionUnitMass((ItemDefinitionId)stack.ItemId).Value,
                    "Apparel mass changed while reusing canonical text.");
                Require(PhysicalItemMassSubjectAdapter.GetUnitMass(mass, (ItemDefinitionId)stack.ItemId,
                    stack.ItemInstanceId, components).Value == mass.GetStackUnitMass((ItemDefinitionId)stack.ItemId, subject).Value,
                    "Numeric apparel mass differs from the full subject query.");
                comparisons++;
            }
            Compare();
            components.Add(new ItemInstanceComponentSaveData { componentTypeId = ItemInstanceComponentIds.Freshness,
                schemaVersion = 1, affectsStacking = true });
            Compare();
            components.Add(new ItemInstanceComponentSaveData { componentTypeId = "qa:apparel-extra",
                schemaVersion = 1, affectsStacking = true });
            Compare();
        }
        var first = apparel[0];
        void Reject(string instance, List<ItemInstanceComponentSaveData> components)
        {
            bool fullRejected = false, numericRejected = false;
            try { PhysicalItemMassSubjectAdapter.Create(mass, (ItemDefinitionId)first.ItemId, instance, components); }
            catch (InvalidOperationException) { fullRejected = true; }
            try { PhysicalItemMassSubjectAdapter.GetUnitMass(mass, (ItemDefinitionId)first.ItemId, instance, components); }
            catch (InvalidOperationException) { numericRejected = true; }
            Require(fullRejected && numericRejected, "Malformed apparel identity/state was accepted by a mass read.");
            rejected++;
        }
        var invalid = first.Components.Select(component => component.Clone()).ToList();
        Reject("", invalid);
        invalid.Add(invalid.First(component => component.componentTypeId == ItemInstanceComponentIds.Apparel).Clone());
        Reject(first.ItemInstanceId, invalid);
        invalid = first.Components.Select(component => component.Clone()).ToList();
        invalid.First(component => component.componentTypeId == ItemInstanceComponentIds.Apparel).schemaVersion++;
        Reject(first.ItemInstanceId, invalid);
        invalid = first.Components.Select(component => component.Clone()).ToList();
        invalid.First(component => component.componentTypeId == ItemInstanceComponentIds.Apparel).affectsStacking = false;
        Reject(first.ItemInstanceId, invalid);
        invalid = first.Components.Select(component => component.Clone()).ToList();
        invalid.Add(new ItemInstanceComponentSaveData { componentTypeId = ItemInstanceComponentIds.Equipment });
        Reject(first.ItemInstanceId, invalid);
        return $"PASS_APPAREL_MASS_SIGNATURE; actualApparel={apparel.Length}; signatureMassComparisons={comparisons}; malformedRejected={rejected}; freshness/extraComponents=preserved";
    }

    private static string VerifyItemCanonicalStrings(IReadOnlyList<WorldItemStackSnapshot> stacks)
    {
        string Original(ItemInstanceComponentSaveData component)
        {
            string fields = string.Join(",", (component.values ?? new List<ItemStateValueSaveData>())
                .Where(value => value != null).OrderBy(value => value.key, StringComparer.Ordinal)
                .Select(value => value.ToCanonicalString()));
            return $"{component.componentTypeId?.Trim()}@{Math.Max(1, component.schemaVersion)}[{fields}]";
        }
        int actual = 0, controlled = 0;
        foreach (var stack in stacks)
            foreach (var component in stack.Components)
                if (component != null)
                {
                    Require(string.Equals(Original(component), component.ToCanonicalString(), StringComparison.Ordinal),
                        "Actual canonical component text changed: " + stack.StackId);
                    actual++;
                }
        var fixtures = new[] {
            new ItemInstanceComponentSaveData { componentTypeId = null, values = null },
            new ItemInstanceComponentSaveData { componentTypeId = " empty ", schemaVersion = 0 },
            new ItemInstanceComponentSaveData { values = new() { null } },
            new ItemInstanceComponentSaveData { values = new() { null, null } },
            new ItemInstanceComponentSaveData { values = new() { new() { key = " text ", stringValue = " x,[]:@| " } } },
            new ItemInstanceComponentSaveData { componentTypeId = " mixed ", schemaVersion = int.MaxValue, values = new() {
                null, new() { key = " b ", stringValue = null },
                new() { key = "a", kind = ItemStateValueKind.Integer, integerValue = long.MinValue },
                new() { key = "a", kind = ItemStateValueKind.Integer, integerValue = long.MaxValue },
                new() { key = " a ", kind = ItemStateValueKind.Decimal, decimalValue = -0d },
                new() { key = "nan", kind = ItemStateValueKind.Decimal, decimalValue = double.NaN },
                new() { key = "positive", kind = ItemStateValueKind.Decimal, decimalValue = double.PositiveInfinity },
                new() { key = "negative", kind = ItemStateValueKind.Decimal, decimalValue = double.NegativeInfinity },
                new() { key = "small", kind = ItemStateValueKind.Decimal, decimalValue = double.Epsilon },
                new() { key = "large", kind = ItemStateValueKind.Decimal, decimalValue = double.MaxValue },
                new() { key = null, kind = ItemStateValueKind.Boolean, booleanValue = true },
                new() { key = "", kind = ItemStateValueKind.Boolean, booleanValue = false },
                new() { key = "unknown", kind = (ItemStateValueKind)(-7), stringValue = " raw " } } }
        };
        CultureInfo previous = CultureInfo.CurrentCulture;
        var custom = (CultureInfo)CultureInfo.InvariantCulture.Clone(); custom.NumberFormat.NegativeSign = "~";
        try
        {
            foreach (CultureInfo culture in new[] { previous, CultureInfo.InvariantCulture, custom })
            {
                CultureInfo.CurrentCulture = culture;
                foreach (var component in fixtures)
                {
                    Require(string.Equals(Original(component), component.ToCanonicalString(), StringComparison.Ordinal),
                        "Canonical field ordering/numeric/culture text changed.");
                    controlled++;
                }
            }
        }
        finally { CultureInfo.CurrentCulture = previous; }
        return $"PASS_ITEM_CANONICAL_STRINGS; actualComponents={actual}; controlled={controlled}; ordinalText=equal; null/single/multiple/rawKeyStableOrder/numeric/culture=preserved";
    }

    private static string VerifyWarehouseDefinitionMass()
    {
        var catalog = gameplay.Resolve<IDungeonItemCatalogProvider>();
        var mass = gameplay.Resolve<IPhysicalItemMassQuery>();
        var stock = (IWarehousePhysicalMassQueryPort)gameplay.Resolve<IStockQuery>();
        string Outcome(Func<long> read)
        {
            try { return "value:" + read().ToString(System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception error) when (error is ArgumentException or KeyNotFoundException
                or InvalidOperationException or OverflowException)
            { return error.GetType().FullName + ":" + error.Message; }
        }
        string[] ids = catalog.All.Select(value => value.ItemId)
            .Concat(new[] { " " + catalog.All[0].ItemId + " ", null, "", "qa:missing-warehouse-mass" }).ToArray();
        int featureComparisons = 0;
        foreach (ItemDefinitionSO definition in gameplay.Resolve<IItemDefinitionCatalog>().All)
        {
            var expectedEquipment = definition.Features?.OfType<EquipmentItemFeature>().FirstOrDefault();
            var expectedPackage = definition.Features?.OfType<PackagedLotItemFeature>().FirstOrDefault();
            Require(ReferenceEquals(expectedEquipment, definition.GetFeatureOrDefault<EquipmentItemFeature>())
                && definition.TryGetFeature<EquipmentItemFeature>(out var actualEquipment) == (expectedEquipment != null)
                && ReferenceEquals(actualEquipment, expectedEquipment), "Equipment feature first-match changed.");
            Require(ReferenceEquals(expectedPackage, definition.GetFeatureOrDefault<PackagedLotItemFeature>())
                && definition.TryGetFeature<PackagedLotItemFeature>(out var actualPackage) == (expectedPackage != null)
                && ReferenceEquals(actualPackage, expectedPackage), "Package feature first-match changed.");
            featureComparisons += 2;
        }
        int matchedFailures = 0;
        foreach (string id in ids)
        {
            string expected = Outcome(() =>
            {
                string itemId = id?.Trim() ?? string.Empty;
                if (!catalog.TryGetDefinition(itemId, out _))
                    throw new KeyNotFoundException($"Unknown physical item definition '{itemId}'.");
                return mass.GetDefinitionUnitMass((ItemDefinitionId)itemId).Value;
            });
            Require(expected == Outcome(() => stock.GetDefinitionUnitMassGrams(id)),
                "Warehouse canonical mass or lookup failure differs: " + id);
            if (!expected.StartsWith("value:", StringComparison.Ordinal)) matchedFailures++;
        }
        return $"PASS_WAREHOUSE_DEFINITION_MASS; comparisons={ids.Length}; matchedFailures={matchedFailures}; featureComparisons={featureComparisons}; gramValues/trimmed/empty/unknown/feature-first-match=equal";
    }

    private static string VerifyHaulableLocationFilter()
    {
        var planner = gameplay.Resolve<IWorldItemHaulPlanningService>() as WorldItemHaulPlanningService;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var type = typeof(WorldItemHaulPlanningService);
        var repository = (WorldItemRepository)type.GetField("repository", flags).GetValue(planner);
        var canHaul = type.GetMethod("CanHaul", flags);
        var getStacks = type.GetMethod("GetHaulableStacks", flags);
        bool CanHaul(WorldItemStackRecord record) => (bool)canHaul.Invoke(planner, new object[] { record, null });
        var expected = repository.Records.Where(CanHaul).ToArray();
        int version = repository.ItemStackVersion, count = repository.Records.Count;
        repository.HaulableCacheDirty = true;
        var actual = (IReadOnlyList<WorldItemStackRecord>)getStacks.Invoke(planner, null);
        Require(actual.Count == expected.Length && actual.Select((record, index) => ReferenceEquals(record, expected[index])).All(value => value),
            "Location prefilter changed candidate membership or order.");
        Require(ReferenceEquals(actual, getStacks.Invoke(planner, null)) && !repository.HaulableCacheDirty
            && repository.ItemStackVersion == version && repository.Records.Count == count,
            "Location prefilter changed cache reuse or physical authority.");
        int controlled = 0;
        void Check(WorldItemStackState state, bool destination, string source, bool expectedValue)
        {
            var record = new WorldItemStackRecord { stackId = "qa:location", itemId = "qa:item", quantity = 1,
                state = state, hasDestinationPosition = destination, destinationId = destination ? "qa:target" : "",
                sourceStorageDestinationId = source };
            Require(CanHaul(record) == expectedValue, "Haulable location classification changed.");
            controlled++;
        }
        Require(!CanHaul(null), "Null stack became haulable."); controlled++;
        Check(WorldItemStackState.Loose, false, "", true);
        Check(WorldItemStackState.Stored, false, "", false);
        Check(WorldItemStackState.Stored, true, "", false);
        Check(WorldItemStackState.Stored, true, "qa:source", true);
        Check(WorldItemStackState.FacilityBuffer, false, "", true);
        Check(WorldItemStackState.FacilityBuffer, true, "", false);
        Check(WorldItemStackState.Carried, false, "", false);
        Check(WorldItemStackState.ExpeditionPacked, false, "", false);
        Check(WorldItemStackState.FacilityOutputBuffer, false, "", false);
        Check(WorldItemStackState.InTransit, false, "", false);
        int stored = repository.Records.Count(record => record != null && record.state == WorldItemStackState.Stored);
        return $"PASS_HAULABLE_LOCATION_FILTER;records={count};candidates={actual.Count};stored={stored};controlled={controlled};order=equal;cache=reused;stock=unchanged";
    }

    private static string VerifyHaulCarryReadReuse()
    {
        var planner = gameplay.Resolve<IWorldItemHaulPlanningService>() as WorldItemHaulPlanningService;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        Require(planner != null, "Actual haul planner is missing.");
        var repository = (WorldItemRepository)typeof(WorldItemHaulPlanningService).GetField("repository", flags).GetValue(planner);
        var method = typeof(WorldItemHaulPlanningService).GetMethod("GetAcceptableQuantity", flags);
        Require(method != null && method.GetParameters().Length == 6, "Haul quantity binding changed.");
        var actor = UnityEngine.Object.FindObjectsByType<CharacterActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
            .First(value => value.profile != null && value.Stats != null);
        var inventory = CharacterCarryInventory.Ensure(actor);
        float maximum = inventory.GetMaxAllowedWeight(gameplay.Resolve<IItemHaulingSettingsProvider>());
        float current = inventory.GetCurrentWeight(gameplay.Resolve<IDungeonItemCatalogProvider>());
        var stacks = repository.Records.Where(value => value != null && value.quantity > 0).Take(4).ToArray();
        Require(stacks.Length > 0, "No actual physical stacks for haul quantity regression.");
        int version = repository.ItemStackVersion, count = repository.Records.Count, comparisons = 0;
        int[] quantities = stacks.Select(value => value.quantity).ToArray();
        foreach (var stack in stacks)
        foreach (int requested in new[] { 0, 1, int.MaxValue })
        foreach (float planned in new[] { 0f, maximum + 1f })
        {
            object[] original = { inventory, stack, requested, planned, 0f, null };
            object[] reused = { inventory, stack, requested, planned, 0f, (maximum, current) };
            int expected = (int)method.Invoke(planner, original);
            int actual = (int)method.Invoke(planner, reused);
            Require(expected == actual && (float)original[4] == (float)reused[4], "Reused carry input changed quantity or exact unit weight.");
            comparisons++;
        }
        Require(repository.ItemStackVersion == version && repository.Records.Count == count
            && stacks.Select((value, index) => value.quantity == quantities[index]).All(value => value), "Haul quantity read changed physical authority.");
        return "haulCarryComparisons=" + comparisons + "; zero/one/maximum requests; planned overweight; units=equal; stock=unchanged; captured inputs are query-local";
    }

    private static string MeasureDetailedStats(ICharacterDetailedStatsRuntime runtime, CharacterActor actor)
    {
        var tabs = (CharacterDetailedStatsTab[])Enum.GetValues(typeof(CharacterDetailedStatsTab));
        (double Milliseconds, long Rows) Measure(bool selected)
        {
            var watch = Stopwatch.StartNew();
            long rows = 0;
            for (int cycle = 0; cycle < 2; cycle++)
            foreach (CharacterDetailedStatsTab tab in tabs)
            {
                CharacterDetailedStatsSnapshot snapshot = selected
                    ? runtime.GetSnapshot(actor, tab) : runtime.GetSnapshot(actor);
                rows += snapshot.GetRows(tab).Count;
            }
            return (watch.Elapsed.TotalMilliseconds, rows);
        }
        _ = Measure(false); _ = Measure(true);
        var text = new System.Text.StringBuilder("sample,first,calls_per_method,full_ms,selected_ms,checksum_rows\n");
        for (int sample = 0; sample < 8; sample++)
        {
            (double Milliseconds, long Rows) full, selected;
            if ((sample & 1) == 0) { full = Measure(false); selected = Measure(true); }
            else { selected = Measure(true); full = Measure(false); }
            Require(full.Rows == selected.Rows, "Detailed stats benchmark checksum changed.");
            text.AppendLine(string.Join(",", sample, (sample & 1) == 0 ? "full" : "selected", tabs.Length * 2,
                full.Milliseconds.ToString("R", CultureInfo.InvariantCulture),
                selected.Milliseconds.ToString("R", CultureInfo.InvariantCulture), full.Rows));
        }
        return text.ToString();
    }

    private static IEnumerator MeasureScheduledSaveAndRestore()
    {
        var saves = gameplay.Resolve<IDungeonGameSaveSlotService>();
        using var writer = new StreamWriter(new FileStream(Path.Combine(Output, "scheduled-save-restore.csv"), FileMode.CreateNew));
        writer.WriteLine("operation,iteration,total_ms,capture_ms,longest_main_step_ms,steps,succeeded");
        for (int i = 0; i < 3; ++i)
        {
            var watch = Stopwatch.StartNew();
            var operation = saves.BeginSave(DungeonGameSaveSlotService.ManualSaveSlot, false);
            while (!operation.IsCompleted)
            {
                Require(watch.Elapsed.TotalSeconds < 40, "Scheduled save exceeded its measurement window.");
                saves.AdvanceSave();
                yield return null;
            }
            watch.Stop();
            writer.WriteLine(string.Join(",", "SaveScheduled", i, watch.Elapsed.TotalMilliseconds.ToString("R", CultureInfo.InvariantCulture),
                (operation.CaptureSeconds * 1000).ToString("R", CultureInfo.InvariantCulture),
                (operation.LongestMainThreadStepSeconds * 1000).ToString("R", CultureInfo.InvariantCulture), operation.MainThreadStepCount, operation.Succeeded));
            writer.Flush();
            Require(operation.Succeeded, "Scheduled save failed: " + operation.Error);
        }
        for (int i = 0; i < 3; ++i)
        {
            var watch = Stopwatch.StartNew();
            bool succeeded = saves.TryLoad(DungeonGameSaveSlotService.ManualSaveSlot, out var report);
            watch.Stop();
            writer.WriteLine(string.Join(",", "RestoreSync", i, watch.Elapsed.TotalMilliseconds.ToString("R", CultureInfo.InvariantCulture), -1, -1, 1, succeeded));
            writer.Flush();
            Require(succeeded, "Measured restore failed: " + report);
            yield return null;
        }
    }

    private static bool IsDetailedEngineMarker(string name) =>
        name.StartsWith("Assembly-CSharp.dll!", StringComparison.Ordinal)
        || name.StartsWith("Assembly-CSharp-Editor.dll!", StringComparison.Ordinal)
        || name.StartsWith("DungeonStory.", StringComparison.Ordinal) && name.Contains(".dll!")
        || name.StartsWith("Initialization.", StringComparison.Ordinal)
        || name.StartsWith("EarlyUpdate.", StringComparison.Ordinal)
        || name.StartsWith("FixedUpdate.", StringComparison.Ordinal)
        || name.StartsWith("PreUpdate.", StringComparison.Ordinal)
        || name.StartsWith("Update.", StringComparison.Ordinal)
        || name.StartsWith("PreLateUpdate.", StringComparison.Ordinal)
        || name.StartsWith("PostLateUpdate.", StringComparison.Ordinal)
        || name.StartsWith("TimeUpdate.", StringComparison.Ordinal)
        || name.StartsWith("ProductionDistribution.", StringComparison.Ordinal)
        || name.StartsWith("Consumables.AutoUse.", StringComparison.Ordinal)
        || name.StartsWith("Consumables.Tick.", StringComparison.Ordinal)
        || name.StartsWith("Consumables.MealPrime.", StringComparison.Ordinal)
        || name.StartsWith("Consumables.InputOwners.", StringComparison.Ordinal)
        || name.StartsWith("FacilityBuffer.Authority.", StringComparison.Ordinal)
        || name.StartsWith("Consumables.MealDelivery.", StringComparison.Ordinal)
        || name.StartsWith("SafeRelief.", StringComparison.Ordinal)
        || name.StartsWith("CharacterDeprivationRuntime.", StringComparison.Ordinal)
        || name.StartsWith("CharacterMovement.", StringComparison.Ordinal)
        || name.StartsWith("CharacterPerformance.Capacities.", StringComparison.Ordinal)
        || name.StartsWith("Environment.CharacterExposure.", StringComparison.Ordinal)
        || name.StartsWith("CharacterAi.WorldSignal.", StringComparison.Ordinal)
        || name.StartsWith("WorldItems.Haul", StringComparison.Ordinal)
        || name.StartsWith("WorldItems.StockCandidates.", StringComparison.Ordinal)
        || name.StartsWith("GridPath.", StringComparison.Ordinal);

    private sealed class TraitDiagnosticCounterLease : IDisposable
    {
        private readonly ICharacterAcquiredTraitManifestationDiagnostics source;
        private readonly string id;
        private readonly object gate = new();
        private readonly Dictionary<string, int> statuses = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> submitted = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> rejected = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> failureDetails = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> changedFields = new(StringComparer.Ordinal);
        private readonly List<object> changedFieldSamples = new();
        private int unretainedFailureDetailEvents;
        internal bool Completed;

        internal TraitDiagnosticCounterLease(ICharacterAcquiredTraitManifestationDiagnostics source, string id)
        {
            this.source = source;
            this.id = id;
            source.DiagnosticPublished += Observe;
            CharacterAcquiredTraitManifestationRuntime.EvidenceResolutionFailedForDiagnostics += ObserveFailedBinding;
        }

        private void ObserveFailedBinding(GameplayOutcomeEvidenceBindingSnapshot expected,
            GameplayOutcomeNarrativeEvidenceSource actual)
        {
            lock (gate)
            {
                var fields = new List<string>();
                void Changed(string field, bool different) { if (different) { Count(changedFields, field); fields.Add(field); } }
                if (string.IsNullOrEmpty(actual.SourceId)) Changed("source-unavailable", true);
                else
                {
                    Changed("sourceId", expected.publicFactId != actual.SourceId);
                    Changed("outcomeTypeId", expected.outcomeTypeId != actual.OutcomeTypeId);
                    Changed("subjectKindId", expected.subjectKindId != actual.SubjectId.Kind.Value);
                    Changed("subjectId", expected.subjectId != actual.SubjectId.Value);
                    Changed("sourceKind", GameplayOutcomeEvidenceBindingAuthority.EffectiveSourceKind(expected)
                        != (actual.IsCompacted ? "compacted" : "exact"));
                    Changed("anchorRevision", expected.anchorRevision != actual.AnchorRevision);
                    Changed("status", expected.status != (int)actual.Status);
                    Changed("subjectSalience", Math.Abs(expected.subjectSalience - actual.SubjectSalience) > 0.0001f);
                    Changed("influenceUseCount", expected.influenceUseCount != actual.InfluenceUseCount);
                    Changed("influenceRevision", expected.influenceRevision != actual.InfluenceRevision);
                    Changed("canonicalFactText", expected.canonicalFactText != actual.CanonicalFactText);
                    if (fields.Count == 0) Changed("typed-or-associated-values", true);
                }
                if (changedFieldSamples.Count < 8)
                    changedFieldSamples.Add(new { expected.subjectId, expected.publicFactId, expected.outcomeTypeId, fields,
                        expected = new { expected.anchorRevision, expected.status, expected.subjectSalience,
                            expected.influenceUseCount, expected.influenceRevision },
                        actual = new { actual.AnchorRevision, actual.Status, actual.SubjectSalience,
                            actual.InfluenceUseCount, actual.InfluenceRevision } });
            }
        }

        private static void Count(Dictionary<string, int> counts, string key) =>
            counts[key] = counts.TryGetValue(key, out int value) ? value + 1 : 1;

        private void Observe(CharacterAcquiredTraitManifestationDiagnostic value)
        {
            lock (gate)
            {
                Count(statuses, value.Status + "/" + value.IssueCode);
                if (value.Status == CharacterAcquiredTraitManifestationStatus.SubmissionSucceeded)
                    Count(submitted, value.TargetPersistentId);
                if (value.Status == CharacterAcquiredTraitManifestationStatus.SubmissionRejected)
                    Count(rejected, value.TargetPersistentId);
                if (value.IsFailure)
                {
                    if (failureDetails.Count < 32 || failureDetails.ContainsKey(value.Detail))
                        Count(failureDetails, value.Detail);
                    else unretainedFailureDetailEvents++;
                }
            }
        }

        public void Dispose()
        {
            source.DiagnosticPublished -= Observe;
            CharacterAcquiredTraitManifestationRuntime.EvidenceResolutionFailedForDiagnostics -= ObserveFailedBinding;
            lock (gate)
                Write(id + "-trait-diagnostics.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
                    completed = Completed, statuses, failureDetails, unretainedFailureDetailEvents,
                    changedFields, changedFieldSamples,
                    submittedActors = submitted.Count, submissionCount = submitted.Values.Sum(),
                    repeatedSubmissionCount = submitted.Values.Sum(value => Math.Max(0, value - 1)),
                    topRepeatedSubmissions = submitted.OrderByDescending(value => value.Value).Take(8).ToArray(),
                    rejectedActors = rejected.Count, rejectionCount = rejected.Values.Sum(),
                    topRepeatedRejections = rejected.OrderByDescending(value => value.Value).Take(8).ToArray(),
                    scope = "Actual diagnostic events within one timed phase; deferred-model Editor scenario. Failure detail groups bounded at32; always unsubscribes. No new gameplay hashes/state." },
                    Newtonsoft.Json.Formatting.Indented));
        }
    }

    private static IEnumerator Capture(string id, double seconds, Func<bool> stopAfterFrame = null)
    {
        using var traitCounters = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_DIAGNOSTICS") == "1"
            ? new TraitDiagnosticCounterLease(gameplay.Resolve<ICharacterAcquiredTraitManifestationDiagnostics>(), id) : null;
        bool tickProfile = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ENGINE_TICK_PROFILE") == "1";
        Require(!tickProfile || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ENGINE_PROFILE") == "1",
            "Native Tick attribution requires the engine recorder capture.");
        using var tickMarkers = tickProfile
            ? new TickMarkerLease(gameplay, includeComparisonProbes: false, emitCalibration: false) : null;
        if (tickMarkers != null)
            Write(id + "-tick-producers.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
                producerCount = tickMarkers.ProducerTypes.Length, producerTypes = tickMarkers.ProducerTypes,
                comparisonProbes = false, calibration = false, scope = "Original actual dispatcher order; lease restores owned entries." },
                Newtonsoft.Json.Formatting.Indented));
        const int capacity = 18000;
        var recorders = new ProfilerRecorder[Markers.Length];
        var engineHandles = new List<ProfilerRecorderHandle>();
        var engineNameSet = new HashSet<string>(StringComparer.Ordinal);
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ENGINE_PROFILE") == "1")
        {
            ProfilerRecorderHandle.GetAvailable(engineHandles);
            engineNameSet.UnionWith(EngineMarkers);
            bool detailedEngine = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ENGINE_DETAIL_PROFILE") == "1";
            if (detailedEngine || tickProfile)
                foreach (var handle in engineHandles)
                {
                    if (!handle.Valid) continue;
                    var description = ProfilerRecorderHandle.GetDescription(handle);
                    if (description.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds
                        && (detailedEngine && IsDetailedEngineMarker(description.Name)
                            || tickProfile && description.Name.StartsWith("Audit.Tick.", StringComparison.Ordinal)))
                        engineNameSet.Add(description.Name);
                }
        }
        string[] engineNames = engineNameSet.OrderBy(name => name, StringComparer.Ordinal).ToArray();
        var engineRecorders = new ProfilerRecorder[engineNames.Length];
        var engineSamples = new long[capacity * engineNames.Length];
        var engineCounts = new long[capacity * engineNames.Length];
        var engineValid = new bool[engineNames.Length];
        var engineUnits = Enumerable.Repeat("unavailable", engineNames.Length).ToArray();
        var engineCategories = Enumerable.Repeat("unavailable", engineNames.Length).ToArray();
        var samples = new long[capacity * Markers.Length];
        var callCounts = new long[capacity * CountedMarkers.Length];
        var countedIndices = CountedMarkers.Select(marker => Array.IndexOf(Markers, marker)).ToArray();
        var frame = new double[capacity];
        var managed = new long[capacity];
        var valid = new bool[Markers.Length];
        int count = 0;
        try
        {
            for (int i = 0; i < Markers.Length; ++i)
            {
                var category = i == 0 ? ProfilerCategory.Internal : i == 1 ? ProfilerCategory.Memory : ProfilerCategory.Scripts;
                var recorderOptions = ProfilerRecorderOptions.Default;
                if (Markers[i].StartsWith("Save.", StringComparison.Ordinal))
                    recorderOptions |= ProfilerRecorderOptions.CollectOnlyOnCurrentThread;
                recorders[i] = ProfilerRecorder.StartNew(category, Markers[i], 1, recorderOptions);
                valid[i] = recorders[i].Valid;
            }
            if (engineNames.Length > 0)
            {
                for (int index = 0; index < engineNames.Length; index++)
                    foreach (var handle in engineHandles)
                    {
                        if (!handle.Valid) continue;
                        var description = ProfilerRecorderHandle.GetDescription(handle);
                        if (!string.Equals(description.Name, engineNames[index], StringComparison.Ordinal)) continue;
                        engineUnits[index] = description.UnitType.ToString();
                        engineCategories[index] = description.Category.ToString();
                        if (description.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds)
                        {
                            engineRecorders[index] = new ProfilerRecorder(handle, 1,
                                ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately
                                    | ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
                            engineValid[index] = engineRecorders[index].Valid;
                        }
                        break;
                    }
            }
            // Profiler recorders first acquire a complete frame before sampling.
            yield return null;
            double started = Time.realtimeSinceStartupAsDouble;
            double gameStarted = Time.timeAsDouble;
            float requestedScale = Time.timeScale;
            while (Time.realtimeSinceStartupAsDouble - started < seconds && count < capacity)
            {
                yield return null;
                frame[count] = Time.unscaledDeltaTime * 1000d;
                managed[count] = Profiler.GetMonoUsedSizeLong();
                for (int i = 0; i < Markers.Length; ++i)
                    samples[count * Markers.Length + i] = valid[i] ? recorders[i].LastValue : -1;
                for (int i = 0; i < countedIndices.Length; ++i)
                {
                    int marker = countedIndices[i];
                    var recorder = recorders[marker];
                    callCounts[count * CountedMarkers.Length + i] = !valid[marker] ? -1
                        : recorder.Count == 0 ? 0 : recorder.GetSample(recorder.Count - 1).Count;
                }
                for (int index = 0; index < engineNames.Length; index++)
                {
                    var recorder = engineRecorders[index];
                    bool sampled = engineValid[index] && recorder.Count > 0;
                    engineSamples[count * engineNames.Length + index] = sampled ? recorder.LastValue : -1;
                    engineCounts[count * engineNames.Length + index] = sampled ? recorder.GetSample(recorder.Count - 1).Count : -1;
                }
                ++count;
                if (stopAfterFrame?.Invoke() == true) break;
            }
            double elapsedRealSeconds = Time.realtimeSinceStartupAsDouble - started;
            double elapsedGameSeconds = Time.timeAsDouble - gameStarted;
            using var writer = new StreamWriter(new FileStream(Path.Combine(Output, id + "-frames.csv"), FileMode.CreateNew));
            writer.WriteLine("frame,delta_ms,mono_used_bytes," + string.Join(",", Markers)
                + "," + string.Join(",", CountedMarkers.Select(marker => marker + ".calls"))
                + (engineNames.Length == 0 ? string.Empty : "," + string.Join(",", engineNames.SelectMany(name =>
                    new[] { "engine." + name, "engine." + name + ".calls" }).Select(name => "\"" + name.Replace("\"", "\"\"") + "\""))));
            for (int row = 0; row < count; ++row)
            {
                writer.Write(row.ToString(CultureInfo.InvariantCulture) + "," + frame[row].ToString("R", CultureInfo.InvariantCulture) + "," + managed[row]);
                for (int col = 0; col < Markers.Length; ++col)
                    writer.Write("," + samples[row * Markers.Length + col].ToString(CultureInfo.InvariantCulture));
                for (int col = 0; col < CountedMarkers.Length; ++col)
                    writer.Write("," + callCounts[row * CountedMarkers.Length + col].ToString(CultureInfo.InvariantCulture));
                for (int col = 0; col < engineNames.Length; col++)
                    writer.Write("," + engineSamples[row * engineNames.Length + col].ToString(CultureInfo.InvariantCulture)
                        + "," + engineCounts[row * engineNames.Length + col].ToString(CultureInfo.InvariantCulture));
                writer.WriteLine();
            }
            bool captureTransitionWarmup = id == ("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-3x")
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DAY_TRANSITION_TRACE") == "1"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_CAPTURE_TRANSITION_WARMUP") == "1";
            Write(id + "-metadata.txt", "unity=" + Application.unityVersion + "\nprocessor=" + SystemInfo.processorType
                + "\nos=" + SystemInfo.operatingSystem + "\ngraphics=" + SystemInfo.graphicsDeviceType
                + "\nrenderedFpsMeasured=false\neditorOverheadIncluded=true\nwarmupFrames="
                + (captureTransitionWarmup ? 0 : 180) + "\nsamples=" + count
                + "\nseconds=" + elapsedRealSeconds.ToString("R", CultureInfo.InvariantCulture)
                + "\nrequestedTimeScale=" + requestedScale.ToString("R", CultureInfo.InvariantCulture)
                + "\ngameSeconds=" + elapsedGameSeconds.ToString("R", CultureInfo.InvariantCulture)
                + "\nachievedTimeScale=" + (elapsedGameSeconds / elapsedRealSeconds).ToString("R", CultureInfo.InvariantCulture)
                + "\nmissingRecorderValue=-1\n" + string.Join("\n", Markers.Select((m, i) => m + ".valid=" + valid[i]))
                + "\nfixedDeltaTime=" + Time.fixedDeltaTime.ToString("R", CultureInfo.InvariantCulture)
                + "\nmaximumDeltaTime=" + Time.maximumDeltaTime.ToString("R", CultureInfo.InvariantCulture)
                + "\nengineRecorderCount=" + engineNames.Length
                + "\nengineSampleBufferBytes=" + ((long)capacity * engineNames.Length * sizeof(long) * 2)
                + "\nengineRecorderScope=main-thread;sum-all-samples-in-frame;nanoseconds;unavailable-or-unsampled=-1\n"
                + string.Join("\n", engineNames.Select((name, index) => "engine." + name + ".valid=" + engineValid[index]
                    + ";unit=" + engineUnits[index] + ";category=" + engineCategories[index])));
            Debug.Log("PERFORMANCE_AUDIT_CAPTURE=" + id + "; frames=" + count);
            Require(count >= 120, "Too few samples: " + id + "; count=" + count + "; raw samples preserved");
            if (traitCounters != null) traitCounters.Completed = true;
        }
        finally
        {
            for (int i = 0; i < recorders.Length; ++i) recorders[i].Dispose();
            for (int i = 0; i < engineRecorders.Length; ++i) engineRecorders[i].Dispose();
        }
    }

    private static void MeasureSaves()
    {
        var saves = gameplay.Resolve<IDungeonGameSaveSlotService>();
        saves.CompletePendingSave();
        using var writer = new StreamWriter(new FileStream(Path.Combine(Output, "save-timings.csv"), FileMode.CreateNew));
        writer.WriteLine("operation,iteration,milliseconds,thread_allocated_bytes,bytes_or_count");
        for (int i = 0; i < 6; ++i)
        {
            using var allocations = BeginAllocationRecord();
            var watch = Stopwatch.StartNew();
            string path = saves.Save(DungeonGameSaveSlotService.ManualSaveSlot, false);
            watch.Stop();
            long allocated = ReadAllocationBytes(allocations);
            writer.WriteLine("SaveSync," + i + "," + watch.Elapsed.TotalMilliseconds.ToString("R", CultureInfo.InvariantCulture) + "," + allocated + "," + new FileInfo(path).Length);
        }
        for (int i = 0; i < 11; ++i)
        {
            using var allocations = BeginAllocationRecord();
            var watch = Stopwatch.StartNew();
            int count = saves.GetSlots().Count;
            watch.Stop();
            long allocated = ReadAllocationBytes(allocations);
            writer.WriteLine("GetSlots," + i + "," + watch.Elapsed.TotalMilliseconds.ToString("R", CultureInfo.InvariantCulture) + "," + allocated + "," + count);
        }
    }

    private static void MeasureGridSearch()
    {
        using var writer = new StreamWriter(new FileStream(Path.Combine(Output, "grid-search-timings.csv"), FileMode.CreateNew));
        writer.WriteLine("size,iteration,milliseconds,thread_allocated_bytes,expanded_nodes");
        foreach (int size in new[] { 64, 256, 512, 1024 })
        {
            var grid = new Grid(size, size);
            for (int i = 0; i < 6; ++i)
            {
                using var allocations = BeginAllocationRecord();
                var watch = Stopwatch.StartNew();
                var result = grid.SearchPath(Vector2Int.zero);
                watch.Stop();
                long allocated = ReadAllocationBytes(allocations);
                int expanded = result.ExpandedNodeCount;
                GC.KeepAlive(result);
                writer.WriteLine(size + "," + i + "," + watch.Elapsed.TotalMilliseconds.ToString("R", CultureInfo.InvariantCulture) + "," + allocated + "," + expanded);
            }
        }
    }

    private static void CaptureGridCache(string id)
    {
        Write(id + "-grid-cache.json", GridPathCacheAccountingVerifier.Capture(
            gameplay.Resolve<IGridPathSearchBroker>(), gameplay.Resolve<IGridSystemProvider>().Grid, id).ToString());
    }

    private static void Snapshot(string id)
    {
        CaptureGridCache(id);
        using var process = Process.GetCurrentProcess();
        Write(id + "-memory.txt", "monoUsed=" + Profiler.GetMonoUsedSizeLong()
            + "\nmonoReserved=" + Profiler.GetMonoHeapSizeLong() + "\nunityAllocated=" + Profiler.GetTotalAllocatedMemoryLong()
            + "\nunityReserved=" + Profiler.GetTotalReservedMemoryLong() + "\nprivateBytes=" + (process.PrivateMemorySize64 > 0 ? process.PrivateMemorySize64 : -1)
            + "\nworkingSet=" + (process.WorkingSet64 > 0 ? process.WorkingSet64 : -1)
            + "\nprocessMemoryAuthority=external-windows-monitor\nmissingValue=-1");
        var objects = UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.Object>();
        Write(id + "-objects.tsv", "type\tcount\truntimeSizeSumBytes\n" + string.Join("\n", objects
            .Where(o => o != null).GroupBy(o => o.GetType().FullName)
            .Select(g => new { Type = g.Key, Count = g.Count(), Bytes = g.Sum(o => Profiler.GetRuntimeMemorySizeLong(o)) })
            .OrderByDescending(g => g.Bytes).Select(g => g.Type + "\t" + g.Count + "\t" + g.Bytes)));
    }

    private static void Finish(bool failed)
    {
        if (finishing) return;
        finishing = true;
        SessionState.SetBool(Key + "failed", failed || SessionState.GetBool(Key + "failed", false));
        while (Work.Count != 0) (Work.Pop() as IDisposable)?.Dispose();
        foreach (var resource in Resources) resource.Dispose();
        Resources.Clear();
        Write("audit-errors.txt", string.Join("\n\n", Errors));
        SessionState.SetBool(Key + "done", true);
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        else Complete();
    }

    private static void StateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(Key + "pending", false))
            EditorApplication.delayCall += Complete;
    }

    private static void AnalyzeNativeCpuProfile(string path)
    {
        string project = Path.GetDirectoryName(Application.dataPath);
        string root = Path.GetFullPath(Path.Combine(project, "Artifacts", "QA")) + Path.DirectorySeparatorChar;
        path = Path.GetFullPath(path);
        Require(path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetExtension(path), ".raw", StringComparison.OrdinalIgnoreCase)
            && File.Exists(path), "Native CPU profile must be an existing isolated QA raw file.");
        Require(new FileInfo(path).Length <= 512L * 1024 * 1024,
            "Native CPU profile exceeds the bounded analysis input.");
        ProfilerDriver.enabled = false;
        ProfilerDriver.ClearAllFrames();
        Require(ProfilerDriver.LoadProfile(path, false), "Could not load native CPU profile.");
        var totals = new Dictionary<string, (double Ms, double SelfMs, int Calls, float Max)>(StringComparer.Ordinal);
        var allocationPaths = new Dictionary<string, long>(StringComparer.Ordinal);
        var callbackPaths = new Dictionary<string, (double Ms, double SelfMs, int Calls)>(StringComparer.Ordinal);
        var samplePath = new List<string>();
        var frameTotals = new Dictionary<string, (double Ms, double SelfMs, int Calls)>(StringComparer.Ordinal);
        var frameTimes = new List<(int Index, double Ms, long AllocatedBytes)>();
        var slowFrames = new List<(int Index, double Ms, object SelfCosts, object InclusiveCosts)>();
        long frameAllocatedBytes = 0;
        int frames = 0;
        double frameMilliseconds = 0d;
        for (int frame = ProfilerDriver.firstFrameIndex; frame <= ProfilerDriver.lastFrameIndex; frame++)
        {
            using RawFrameDataView view = ProfilerDriver.GetRawFrameDataView(frame, 0);
            if (!view.valid) continue;
            frames++;
            frameMilliseconds += view.frameTimeMs;
            frameTotals.Clear();
            frameAllocatedBytes = 0;
            int sample = 0;
            while (sample < view.sampleCount) Collect(view, ref sample);
            frameTimes.Add((frame, view.frameTimeMs, frameAllocatedBytes));
            if (slowFrames.Count < 8 || view.frameTimeMs > slowFrames[slowFrames.Count - 1].Ms)
            {
                var selfCosts = frameTotals.OrderByDescending(pair => pair.Value.SelfMs).Take(16)
                    .Select(pair => new { name = pair.Key, selfMs = pair.Value.SelfMs,
                        inclusiveMs = pair.Value.Ms, calls = pair.Value.Calls }).ToArray();
                var inclusiveCosts = frameTotals.OrderByDescending(pair => pair.Value.Ms).Take(16)
                    .Select(pair => new { name = pair.Key, inclusiveMs = pair.Value.Ms,
                        selfMs = pair.Value.SelfMs, calls = pair.Value.Calls }).ToArray();
                slowFrames.Add((frame, view.frameTimeMs, selfCosts, inclusiveCosts));
                slowFrames.Sort((left, right) => right.Ms.CompareTo(left.Ms));
                if (slowFrames.Count > 8) slowFrames.RemoveAt(8);
            }
        }
        Require(frames > 0 && totals.Count > 0, "Native CPU profile has no loaded main-thread samples.");
        Write("native-cpu-profile.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
            source = path, bytes = new FileInfo(path).Length, frames,
            meanMainThreadFrameMs = frameMilliseconds / frames,
            frameTimes = frameTimes.Select(frame => new { frameIndex = frame.Index,
                milliseconds = frame.Ms, allocatedBytes = frame.AllocatedBytes }),
            slowFrames = slowFrames.Select(frame => new { frameIndex = frame.Index,
                milliseconds = frame.Ms, selfCosts = frame.SelfCosts, inclusiveCosts = frame.InclusiveCosts }),
            metrics = totals.OrderByDescending(pair => pair.Value.Ms).Take(128).Select(pair => new {
                name = pair.Key, inclusiveMsPerLoadedFrame = pair.Value.Ms / frames,
                selfMsPerLoadedFrame = pair.Value.SelfMs / frames,
                calls = pair.Value.Calls, maxSingleSampleMs = pair.Value.Max }),
            selfMetrics = totals.OrderByDescending(pair => pair.Value.SelfMs).Take(128).Select(pair => new {
                name = pair.Key, selfMsPerLoadedFrame = pair.Value.SelfMs / frames,
                inclusiveMsPerLoadedFrame = pair.Value.Ms / frames, calls = pair.Value.Calls }),
            allocationPaths = allocationPaths.OrderByDescending(pair => pair.Value).Take(64).Select(pair => new {
                path = pair.Key, bytes = pair.Value, bytesPerLoadedFrame = (double)pair.Value / frames }),
            callbackPaths = callbackPaths.OrderByDescending(pair => pair.Value.SelfMs).Select(pair => new {
                path = pair.Key, inclusiveMsPerLoadedFrame = pair.Value.Ms / frames,
                selfMsPerLoadedFrame = pair.Value.SelfMs / frames, calls = pair.Value.Calls }),
            scope = "Loaded Development Player CPU trace, thread0; inclusive categories overlap. Self excludes direct children; allocations use nearest six named parents. Slow frames retain the eight largest main-thread durations and aggregate repeated samples within each frame. UpdateFunction callbacks are grouped by full parent path, not by unmarked service. Not release FPS acceptance."
        }, Newtonsoft.Json.Formatting.Indented));
        ProfilerDriver.ClearAllFrames();
        Debug.Log("NATIVE_CPU_PROFILE_ANALYSIS_PASS frames=" + frames);

        float Collect(RawFrameDataView view, ref int index)
        {
            int current = index++;
            string name = view.GetSampleName(current);
            float ms = view.GetSampleTimeMs(current);
            int children = view.GetSampleChildrenCount(current);
            bool allocation = name == "GC.Alloc";
            if (allocation && view.GetSampleMetadataCount(current) > 0)
            {
                string key = string.Join(" > ", samplePath.Skip(Math.Max(0, samplePath.Count - 6)));
                allocationPaths.TryGetValue(key, out long bytes);
                long allocated = Math.Max(0L, view.GetSampleMetadataAsLong(current, 0));
                allocationPaths[key] = bytes + allocated;
                frameAllocatedBytes += allocated;
            }
            bool include = !allocation && !string.IsNullOrWhiteSpace(name)
                && name != "Main Thread" && name != "PlayerLoop";
            if (include) samplePath.Add(name);
            double childMs = 0d;
            for (int child = 0; child < children; child++) childMs += Collect(view, ref index);
            if (include) samplePath.RemoveAt(samplePath.Count - 1);
            if (!allocation && ms > 0f)
            {
                double selfMs = Math.Max(0d, ms - childMs);
                totals.TryGetValue(name, out var previous);
                totals[name] = (previous.Ms + ms, previous.SelfMs + selfMs,
                    previous.Calls + 1, Math.Max(previous.Max, ms));
                frameTotals.TryGetValue(name, out var framePrevious);
                frameTotals[name] = (framePrevious.Ms + ms, framePrevious.SelfMs + selfMs,
                    framePrevious.Calls + 1);
                if (name.IndexOf("UpdateFunction.Invoke", StringComparison.Ordinal) >= 0)
                {
                    string key = string.Join(" > ", samplePath) + " > " + name;
                    callbackPaths.TryGetValue(key, out var callback);
                    callbackPaths[key] = (callback.Ms + ms, callback.SelfMs + selfMs, callback.Calls + 1);
                }
            }
            return ms;
        }
    }

    private static void Complete()
    {
        bool passed = SessionState.GetBool(Key + "done", false) && !SessionState.GetBool(Key + "failed", true)
            && (ProfileOnly || V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest()
                == SessionState.GetString(Key + "source", ""));
        Write("audit-result.txt", "completed=" + passed + "\nsource=" + SessionState.GetString(Key + "source", "")
            + "\nsourceCheck=" + (ProfileOnly ? "not-requested-performance-diagnostic" : "sha256-before-after")
            + "\nheadless=true\nrenderedFpsMeasured=false\ncontrolledPopulation=true\nmodelDeferred=" + SessionState.GetBool(Key + "deferModel", false) + "\n");
        SessionState.SetBool(Key + "pending", false);
        ProfilerDriver.enabled = SessionState.GetBool(Key + "profilerEnabled", false);
        EditorApplication.Exit(passed ? 0 : 1);
    }

    private static void Write(string name, string text)
    {
        Directory.CreateDirectory(Output);
        using var writer = new StreamWriter(new FileStream(Path.Combine(Output, name), FileMode.CreateNew));
        writer.Write(text);
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private static ProfilerRecorder BeginAllocationRecord(bool calibrating = false) =>
        !allocationRecorderCalibrated && !calibrating ? default : ProfilerRecorder.StartNew(
            ProfilerCategory.Internal, "GC.Alloc", 262144,
            ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.StartImmediately);

    private static long ReadAllocationBytes(ProfilerRecorder recorder)
    {
        if (!allocationRecorderCalibrated || !recorder.Valid) return -1;
        recorder.Stop();
        if (recorder.Count >= recorder.Capacity) return -1;
        long bytes = 0;
        for (int i = 0; i < recorder.Count; ++i) bytes += recorder.GetSample(i).Value;
        return bytes;
    }

    private static void CalibrateAllocationRecorder()
    {
        using var recorder = BeginAllocationRecord(calibrating: true);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] allocation = new byte[131072];
        long threadDelta = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(allocation);
        recorder.Stop();
        long bytes = 0;
        if (recorder.Valid)
            for (int i = 0; i < recorder.Count; ++i) bytes += recorder.GetSample(i).Value;
        // GC.Alloc sample Value is elapsed marker time, not allocation metadata.
        // Only the RawFrameDataView metadata collector below measures its bytes.
        allocationRecorderCalibrated = false;
        Write("allocation-calibration.txt", "knownArrayPayloadBytes=131072\nthreadCounterDelta=" + threadDelta
            + "\nrecorderRawTimeValue=" + bytes + "\nrecorderSamples=" + recorder.Count
            + "\nrecorderUsable=" + allocationRecorderCalibrated
            + "\noperationAllocationSource=raw-profiler-metadata-only\noperationTimesIncludeRecorderOverhead=false\nmissingOrSaturatedValue=-1\n");
    }

    private static float ReadExposureAccumulator()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        object owner = gameplay.Resolve<ICharacterEnvironmentExposureCommand>();
        Require(owner is CharacterEnvironmentUnityAdapter, "Actual exposure owner is required.");
        object store = owner.GetType().GetField("stateStore", flags)?.GetValue(owner);
        Require(store != null, "Exposure state-store diagnostic binding changed.");
        object state = store.GetType().GetProperty("Current", flags)?.GetValue(store);
        Require(state != null, "Exposure aggregate diagnostic binding changed.");
        object value = state.GetType().GetProperty("Accumulator", flags)?.GetValue(state);
        Require(value is float, "Exposure accumulator diagnostic binding changed.");
        return (float)value;
    }

    private static IEnumerator CaptureSkillPendingRegistration()
    {
        var actor = gameplay.Resolve<ICharacterWorldQuery>().Characters
            .Where(a => a != null && a.Progression != null)
            .OrderBy(a => a.Identity.PersistentId, StringComparer.Ordinal)
            .FirstOrDefault(a => CharacterAiEditorTestDependencies.GetOwnedGrowthForFixture(a.Progression).drafts
                .Any(d => d != null && !d.isReady && !d.permanentlyChosen && !d.IsInvalidated()));
        Require(actor != null, "Controlled party has no pending skill draft for event measurement.");
        var progression = actor.Progression;
        var speed = gameplay.Resolve<IGameSpeedController>();
        bool paused = gameplay.Resolve<IGameClock>().IsPaused;
        var marker = new ProfilerMarker("Audit.Skill.PendingNarrative");
        int events = 0;
        void Record() => progression.RecordNarrative(CharacterNarrativeDomain.Work,
            "work:pending-registration-probe", "facility:pending-registration-probe",
            CharacterActivityOutcomes.Completed, day: 1, triggerPassives: false);
        speed.SetPaused(true);
        try
        {
            Record();
            var drafts = CharacterAiEditorTestDependencies.GetOwnedGrowthForFixture(progression).drafts
                .Where(d => d != null && !d.isReady && !d.permanentlyChosen && !d.IsInvalidated()).ToArray();
            string[] inputs = drafts.Select(JsonUtility.ToJson).ToArray();
            Write("skill-pending-inputs.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
                actorId = actor.Identity.PersistentId, level = progression.Level, pendingDrafts = drafts.Length,
                requestKeys = drafts.Select(d => d.requestKey).ToArray(), draftJson = inputs,
                scenario = "Existing party actor; repeated late Work evidence; passive effects disabled; model deferred."
            }, Newtonsoft.Json.Formatting.Indented));
            skillPendingProbe = () => { using (marker.Auto()) Record(); events++; };
            yield return CaptureRaw("skill-pending");
            bool unchanged = drafts.Select((draft, i) => JsonUtility.ToJson(draft) == inputs[i]).All(v => v);
            Write("skill-pending-result.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
                events, pendingDrafts = drafts.Length, frozenRequestsUnchanged = unchanged
            }, Newtonsoft.Json.Formatting.Indented));
            Require(unchanged, "Late event changed the existing frozen skill request; see skill-pending-result.json.");
        }
        finally { skillPendingProbe = null; speed.SetPaused(paused); }
    }

    private static void VerifySkillPendingRegression()
    {
        var speed = gameplay.Resolve<IGameSpeedController>();
        bool paused = gameplay.Resolve<IGameClock>().IsPaused;
        speed.SetPaused(true);
        try
        {
            Require(CharacterProgressionDebugScenarios.VerifyFrozenSkillRequestContext(), "Frozen skill request regression failed.");
            Require(CharacterProgressionDebugScenarios.RunGenerationTimeoutScenario(), "Skill timeout/retry regression failed.");
            Write("skill-pending-regression.txt", "PASS_SKILL_PENDING; frozen_json_and_later_events; restore_registers_queue; cancellation; invalid_context_rejects_unchanged; timeout_and_exhausted_retry; controlled_transport_not_native_inference");
        }
        finally { speed.SetPaused(paused); }
    }

    private static IEnumerator CapturePhysicsCallbackComparison()
    {
        var actors = gameplay.Resolve<ICharacterWorldQuery>().Characters.Where(a => a != null).ToArray();
        var colliders = actors.Select(a => a.GetComponent<Collider2D>()).Where(c => c != null && c.enabled).ToArray();
        var masks = colliders.Select(c => c.callbackLayers).ToArray();
        var bodies = colliders.Select(c => c.attachedRigidbody).Where(b => b != null).Distinct().ToArray();
        var awake = bodies.Select(b => b.IsAwake()).ToArray();
        var positions = new Vector2[bodies.Length];
        bool stationary = bodies.All(b => b.linearVelocity.sqrMagnitude == 0f && b.angularVelocity == 0f && b.gravityScale == 0f);
        Write("physics-callback-cohort.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
            actors = actors.Length, actorRootColliders = colliders.Length, bodies = bodies.Length,
            staticRootColliders = colliders.Count(c => c.attachedRigidbody == null),
            awakeBodies = awake.Count(value => value), stationary, fixedDeltaTime = Time.fixedDeltaTime,
            timeScale = Time.timeScale, maximumDeltaTime = Time.maximumDeltaTime,
            bodyTypes = bodies.GroupBy(b => b.bodyType).Select(g => new { type = g.Key.ToString(), count = g.Count() }),
            colliderLayers = colliders.GroupBy(c => c.gameObject.layer).Select(g => new { layer = g.Key, count = g.Count() }),
            originalCallbackMasks = masks.Select(mask => mask.value).Distinct().ToArray(),
            doorCollidersNotChanged = true, manualStepsPerStage = 4, source = "existing isolated300actor world",
            limitations = "Controlled awake stationary physics kernel; not permission to disable shipping BT callbacks or change collision layers."
        }, Newtonsoft.Json.Formatting.Indented));
        Require(actors.Length == 300 && colliders.Length == 300 && bodies.Length > 0 && stationary
            && colliders.All(c => c.isTrigger), "Physics callback comparison requires300stationary trigger actors with a simulated body cohort.");
        var clock = gameplay.Resolve<IGameClock>(); var speed = gameplay.Resolve<IGameSpeedController>();
        bool paused = clock.IsPaused; SimulationMode2D simulation = Physics2D.simulationMode;
        var timings = new List<double[]>();
        float maximumPositionDriftSquared = 0f;
        var original = new ProfilerMarker("Audit.PhysicsCallbacks.Original");
        var suppressed = new ProfilerMarker("Audit.PhysicsCallbacks.ActorSuppressed");
        var restored = new ProfilerMarker("Audit.PhysicsCallbacks.Restored");
        try
        {
            speed.SetPaused(true); Physics2D.simulationMode = SimulationMode2D.Script;
            physicsCallbackProbe = () => {
                Physics2D.SyncTransforms();
                for (int i = 0; i < bodies.Length; i++) positions[i] = bodies[i].position;
                timings.Add(new[] { Sample(original, false), Sample(suppressed, true), Sample(restored, false) });
            };
            yield return CaptureRaw("physics-callbacks");
        }
        finally
        {
            physicsCallbackProbe = null;
            for (int i = 0; i < colliders.Length; i++) if (colliders[i] != null) colliders[i].callbackLayers = masks[i];
            Physics2D.simulationMode = simulation;
            for (int i = 0; i < bodies.Length; i++) if (bodies[i] != null) { if (awake[i]) bodies[i].WakeUp(); else bodies[i].Sleep(); }
            speed.SetPaused(paused);
        }
        bool stable = maximumPositionDriftSquared <= 0.000001f;
        bool masksRestored = colliders.Select((c, i) => c.callbackLayers.value == masks[i].value).All(v => v);
        bool simulationRestored = Physics2D.simulationMode == simulation;
        bool pauseRestored = clock.IsPaused == paused;
        bool awakeRestored = bodies.Select((b, i) => b.IsAwake() == awake[i]).All(v => v);
        bool passed = stable && masksRestored && simulationRestored && pauseRestored && awakeRestored;
        Write("physics-callback-comparison.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
            status = passed ? "PASS_CONTROLLED_PHYSICS_CALLBACK_COMPARISON" : "FAIL_CONTROLLED_PHYSICS_CALLBACK_COMPARISON",
            fourStepMilliseconds = timings, maximumPositionDrift = Mathf.Sqrt(maximumPositionDriftSquared),
            actorPositionsStableWithinComparison = stable, callbackMasksRestored = masksRestored,
            simulationRestored, pauseRestored, awakeRestored,
            shippingChange = false, nativeInference = false
        }, Newtonsoft.Json.Formatting.Indented));
        Require(passed, "Physics callback probe changed comparison positions or did not restore its settings; see physics-callback-comparison.json.");
        double Sample(ProfilerMarker marker, bool disableActorCallbacks)
        {
            for (int i = 0; i < colliders.Length; i++) colliders[i].callbackLayers = disableActorCallbacks ? (LayerMask)0 : masks[i];
            foreach (var body in bodies) body.WakeUp();
            long started = Stopwatch.GetTimestamp();
            using (marker.Auto()) for (int step = 0; step < 4; step++)
                Require(Physics2D.Simulate(Time.fixedDeltaTime), "Manual physics step did not run.");
            double milliseconds = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
            for (int i = 0; i < bodies.Length; i++)
                maximumPositionDriftSquared = Mathf.Max(maximumPositionDriftSquared, (bodies[i].position - positions[i]).sqrMagnitude);
            return milliseconds;
        }
    }

    private static Action CreateProficiencyPreparationProbe()
    {
        var catalog = gameplay.Resolve<ICharacterNarrativeCatalog>();
        var source = CharacterNarrativeAggregateState.Restore(
            ((ICharacterNarrativePersistence)gameplay.Resolve<ICharacterNarrativeQuery>()).Capture(), catalog);
        Require(source.Characters.Count >= 300, "Proficiency comparison requires the actual300-actor narrative.");
        var id = source.Characters.Keys.OrderBy(value => value.Value, StringComparer.Ordinal).First();
        var field = BuiltInCharacterProficiencyIds.Fieldwork;
        var combat = BuiltInCharacterProficiencyIds.MeleeCombat;
        var profile = new ProficiencyWorkProfile(field, combat, 0.8f);
        long hour = source.Characters[id].Capture().skillExperience.Max(value => value.lastDecaySettlementAbsoluteHour) + 1;
        // Compare public commands with the existing record calculations on detached copies.
        for (int entry = 0; entry < 3; entry++)
        {
            var roots = new DungeonRuntimeAggregateRootStore();
            var runtime = new CharacterNarrativeRuntime(roots, catalog,
                content: gameplay.Resolve<IGameContentCatalog>());
            runtime.PublishRestore(runtime.PrepareRestore(source.Capture()));
            var expected = CharacterNarrativeAggregateState.Restore(source.Capture(), catalog);
            var record = expected.Characters[id];
            long expectedAward, actualAward;
            if (entry == 0)
            {
                expectedAward = record.AddApprovedWork(profile, 1f, 1f, ProficiencyWorkOutcome.Success, 1f, 1f, hour);
                actualAward = runtime.AddApprovedWork(id, profile, 1f, 1f, ProficiencyWorkOutcome.Success, 1f, 1f, hour);
            }
            else if (entry == 1)
            {
                expectedAward = record.AddDirectExperience(field, 0.001f, hour);
                actualAward = runtime.AddDirectExperience(id, field, 0.001f, hour);
            }
            else
            {
                expectedAward = record.AddCombatExperience(combat, 0.001f, false, "battle:actor-local-probe", hour);
                actualAward = runtime.AddCombatExperience(id, combat, 0.001f, false, "battle:actor-local-probe", hour);
            }
            string saved = JsonUtility.ToJson(runtime.Capture());
            Require(expectedAward == actualAward
                && JsonUtility.ToJson(expected.Capture()) == saved,
                "Actor-local award changed results or another actor's state: " + entry);
            Require(JsonUtility.ToJson(CharacterNarrativeAggregateState.Restore(runtime.Capture(), catalog).Capture()) == saved,
                "Actor-local award changed narrative save roundtrip.");
            int version = runtime.Version;
            bool rejected = false;
            try { runtime.AddDirectExperience(id, field, float.MaxValue, hour); }
            catch (OverflowException) { rejected = true; }
            Require(rejected && runtime.Version == version && JsonUtility.ToJson(runtime.Capture()) == saved,
                "Failed actor-local preparation changed authoritative state.");
            typeof(DungeonRuntimeAggregateRootStore).GetMethod("BeginRestoreStaging",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(roots, null);
            runtime.AddDirectExperience(id, field, 0.001f, hour);
            Require(JsonUtility.ToJson(roots.CreatePublishedSnapshot(() => new CharacterNarrativeAggregateState(),
                state => CharacterNarrativeAggregateState.Restore(state.Capture(), catalog)).Capture()) == saved,
                "Staged actor award changed published narrative state.");
            typeof(DungeonRuntimeAggregateRootStore).GetMethod("DiscardRestoreStaging",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(roots, null);
            Require(JsonUtility.ToJson(runtime.Capture()) == saved, "Discarded actor award leaked state.");
        }
        Write("proficiency-actor-local-regression.txt", "PASS_ACTOR_LOCAL_AWARDS; actualNarrativeActors=" + source.Characters.Count
            + "; commands=work(composite)/direct/combat; fullNarrativeSave=equal; roundtrip=equal; overflow=atomic; staging=published-unchanged/discarded");
        var before = new ProfilerMarker("Audit.Proficiency.WorldPreparation");
        var after = new ProfilerMarker("Audit.Proficiency.ActorPreparation");
        int remaining = 12;
        return () =>
        {
            // A short bounded preparation probe, without rerunning regressions each frame.
            if (remaining-- <= 0) return;
            CharacterNarrativeAggregateState world;
            CharacterNarrativeRecord actor;
            using (before.Auto()) world = CharacterNarrativeAggregateState.Restore(source.Capture(), catalog);
            using (after.Auto()) actor = CharacterNarrativeRecord.Restore(source.Characters[id].Capture(), catalog);
            Require(JsonUtility.ToJson(world.Characters[id].Capture()) == JsonUtility.ToJson(actor.Capture()),
                "Actor preparation changed the prepared record.");
        };
    }

    private static IEnumerator CaptureOperational(string id, double seconds)
    {
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_FUNCTION_ONLY") == "1")
        {
            bool useGameWindow = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_ONE_X_AGE_REFERENCE") == "1";
            var gameClock = gameplay.Resolve<IGameClock>();
            double startedAt = Time.realtimeSinceStartupAsDouble;
            double gameStartedAt = gameClock.Time;
            int frames = 0;
            while (useGameWindow ? gameClock.Time - gameStartedAt < seconds
                : Time.realtimeSinceStartupAsDouble - startedAt < seconds)
            {
                frames++;
                yield return null;
            }
            Write(id + "-functional-window.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
                requestedRealSeconds = useGameWindow ? (double?)null : seconds,
                requestedGameSeconds = useGameWindow ? seconds : (double?)null,
                observedRealSeconds = Time.realtimeSinceStartupAsDouble - startedAt,
                observedGameSeconds = gameClock.Time - gameStartedAt, frames,
                profiling = false,
                scope = "Actual simulation activity only; no ProfilerRecorder/raw capture and no performance or FPS verdict." }));
            yield break;
        }
        bool retentionTrace = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RETENTION_TRACE") == "1";
        bool recordLedger = retentionTrace || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_WAKE_CHECK") == "1";
        var ledger = recordLedger ? gameplay.Resolve<IGameplayOutcomeDiagnosticsQuery>() : null;
        if (ledger != null) Write(id + "-ledger-before.json", Newtonsoft.Json.JsonConvert.SerializeObject(ledger.GetDiagnostics()));
        long capacityBefore = ledger?.GetDiagnostics().CapacityDeferredCount ?? 0;
        bool capacityObserved = false;
        bool StopOnCapacityFailure()
        {
            if (ledger.GetDiagnostics().CapacityDeferredCount <= capacityBefore) return false;
            capacityObserved = true;
            Write(id + "-first-capacity.json", Newtonsoft.Json.JsonConvert.SerializeObject(CaptureRetentionDiagnostic()));
            return true;
        }
        IEnumerator capture = Capture(id, retentionTrace && id == ("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-4x") ? 90 : seconds,
            retentionTrace ? StopOnCapacityFailure : null);
        try
        {
            while (capture.MoveNext()) yield return capture.Current;
        }
        finally { (capture as IDisposable)?.Dispose(); }
        if (ledger != null) Write(id + "-ledger-after.json", Newtonsoft.Json.JsonConvert.SerializeObject(ledger.GetDiagnostics()));
        if (retentionTrace && !capacityObserved)
            Write(id + "-retention.json", Newtonsoft.Json.JsonConvert.SerializeObject(CaptureRetentionDiagnostic()));
    }

    private static object CaptureRetentionDiagnostic()
    {
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var ledger = gameplay.Resolve<GameplayOutcomeLedger>();
        var calendar = gameplay.Resolve<IGameCalendar>();
        var registry = gameplay.Resolve<IGameplayOutcomeRegistry>();
        object state = typeof(GameplayOutcomeLedger).GetField("state", fields).GetValue(ledger);
        Type stateType = state.GetType();
        object pool = stateType.GetProperty("Pool", fields).GetValue(state);
        var getPage = pool.GetType().GetMethod("Get", fields);
        var indices = (IReadOnlyList<int>)stateType.GetProperty("PublishedPageIndices", fields).GetValue(state);
        var rows = new List<(string Type, int Day, int Due, int Subjects, bool Protected)>(indices.Count);
        foreach (int index in indices)
        {
            if (index < 0) continue;
            object page = getPage.Invoke(pool, new object[] { index });
            Type type = page.GetType();
            string outcomeType = ((GameplayOutcomeTypeId)type.GetField("OutcomeTypeId", fields).GetValue(page)).Value;
            int day = (int)type.GetField("AbsoluteDay", fields).GetValue(page);
            int count = (int)type.GetField("SubjectCount", fields).GetValue(page);
            var subjects = (GameplayOutcomeSubjectLink[])type.GetProperty("Subjects", fields).GetValue(page);
            int due = int.MaxValue;
            bool protectedRecord = (int)type.GetField("AnchorCount", fields).GetValue(page) > 0;
            for (int i = 0; i < count; i++)
            {
                due = Math.Min(due, subjects[i].NextEvaluationDay);
                protectedRecord |= subjects[i].IsPinned;
            }
            rows.Add((outcomeType, day, due, count, protectedRecord));
        }
        return new {
            calendar.Day, calendar.Hour, calendar.AbsoluteHour,
            diagnostics = ledger.GetDiagnostics(),
            consolidation = gameplay.Resolve<IGameplayOutcomeConsolidationPumpDiagnostics>().GetConsolidationPumpDiagnostics(),
            types = rows.GroupBy(row => row.Type).OrderByDescending(group => group.Count()).Select(group => {
                Require(registry.TryGetDescriptor(new GameplayOutcomeTypeId(group.Key), out var descriptor), "Missing retained outcome descriptor.");
                return new { type = group.Key, count = group.Count(),
                    oldestDay = group.Min(row => row.Day), newestDay = group.Max(row => row.Day),
                    firstDueDay = group.Min(row => row.Due), dueRecords = group.Count(row => row.Due <= calendar.Day),
                    protectedRecords = group.Count(row => row.Protected), subjects = group.Sum(row => row.Subjects),
                    policy = descriptor.MemoryPolicy.GetType().Name,
                    supportsCompaction = descriptor.MemoryConsolidator is IOutcomeCompactionContract contract && contract.SupportsCompaction };
            }).ToArray(),
            scope = "Read-only owner reflection at an isolated phase boundary. No outcome snapshots or payload digests created."
        };
    }

    private static IEnumerator CaptureOperationalRaw(string id)
    {
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_FUNCTION_ONLY") == "1"
            || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_RECORDERS_ONLY") == "1") yield break;
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_CPU_TREE") == "1")
        {
            string selectedSpeed = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_CPU_TREE_SPEED")?.Trim();
            Require(string.IsNullOrEmpty(selectedSpeed) || selectedSpeed is "3" or "4",
                "Operational CPU-tree speed must be empty, 3 or 4.");
            if (!string.IsNullOrEmpty(selectedSpeed) && id != ("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-") + selectedSpeed + "x") yield break;
        }
        if ((id == ("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-3x") || id == ("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-4x"))
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_CPU_TREE") == "1")
        {
            string marker = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REQUIRED_MARKER")?.Trim();
            if (string.IsNullOrWhiteSpace(marker))
                marker = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_WAKE_PROFILE") == "1"
                    ? "Workforce.HaulWake.Request" : "PlayerLoop";
            yield return CaptureRaw(id + "-cpu-tree", operationalMarker: marker);
            yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RETENTION_TRACE") == "1") yield break;
        if ((id == ("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-3x") || id == ("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-4x"))
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_ALLOCATION_PEAK") == "1")
        {
            yield return CaptureRaw(id + "-allocation-peak", minimumMainThreadAllocationBytes: 40 * 1024 * 1024);
            yield break;
        }
        if (id == ("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-4x")
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_TAIL") == "1")
        {
            yield return CaptureRaw(id + "-ai-tail", operationalMarker: "CharacterAiScheduler.ProcessAiBudget",
                operationalMarkerMinimumMs: 50f);
            yield return CaptureRaw(id + "-deprivation-tail", operationalMarker: "CharacterDeprivationRuntime.Tick",
                operationalMarkerMinimumMs: 25f);
            yield break;
        }

        yield return CaptureRaw(id);
    }

    private static IEnumerator CaptureRaw(string id, bool waitForExposureStep = false,
        string operationalMarker = null, float operationalMarkerMinimumMs = 0f,
        long minimumMainThreadAllocationBytes = 0)
    {
        // Attribution is a separate short interval, so raw Profiler overhead does
        // not pollute the distribution captured above or grow through warmup.
        using var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
        bool warmApparelFilter = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_APPAREL_FILTER") == "1";
        bool warmPreparedTrait = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PREPARED_TRAIT") == "1";
        bool warmMoodIds = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MOOD_FACTOR_IDS") == "1";
        bool warmEmptySources = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EMPTY_EFFECT_SOURCES") == "1";
        bool warmValidatedPolicy = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_VALIDATED_DRAFT_POLICY") == "1";
        bool warmPublicMaterial = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PUBLIC_MATERIAL_LOCAL") == "1";
        bool warmSharedGrowth = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SHARED_PUBLIC_GROWTH") == "1";
        bool warmSharedHeader = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SHARED_SKILL_HEADER") == "1";
        string explicitMarker = operationalMarker ?? (ProfileOnly && id == "population-300" && !warmApparelFilter && !warmPreparedTrait && !warmMoodIds && !warmEmptySources && !warmValidatedPolicy && !warmPublicMaterial && !warmSharedGrowth && !warmSharedHeader
            ? Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REQUIRED_MARKER")?.Trim() : null);
        bool explicitMarkerSelection = !string.IsNullOrWhiteSpace(explicitMarker);
        bool allocationPeak = minimumMainThreadAllocationBytes > 0;
        float markerMinimumMs = operationalMarkerMinimumMs;
        string minimumText = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MARKER_MINIMUM_MS");
        if (operationalMarkerMinimumMs == 0f && explicitMarkerSelection && !string.IsNullOrWhiteSpace(minimumText))
            Require(float.TryParse(minimumText, NumberStyles.Float, CultureInfo.InvariantCulture, out markerMinimumMs)
                && !float.IsNaN(markerMinimumMs) && !float.IsInfinity(markerMinimumMs) && markerMinimumMs >= 0f,
                "Explicit marker minimum must be a finite nonnegative millisecond value.");
        bool severeFrames = !explicitMarkerSelection && ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SEVERE_FRAMES") == "1";
        int frameCount = severeFrames || explicitMarkerSelection || allocationPeak ? 1 : id == "baseline" ? 4 : 2;
        bool slowFrames = ProfileOnly && id == "population-300" && !waitForExposureStep
            && (severeFrames || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLOW_FRAMES") == "1");
        bool warmQuantity = ProfileOnly && id == "population-300"
            && (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_MASS_VALUE") == "1"
                || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_ELIGIBILITY") == "1");
        bool warmWorldSignal = ProfileOnly && id == "population-300"
            && (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_SIGNAL_VALUE") == "1"
                || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERVIEW_WAREHOUSES") == "1");
        bool warmMedical = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEDICAL_READS") == "1";
        bool warmBurdenValue = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BURDEN_VALUE") == "1";
        bool warmIdentityCheckpoint = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_IDENTITY_CHECKPOINT") == "1";
        bool warmSubstanceLookup = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SUBSTANCE_LOOKUP") == "1";
        bool warmWorkerPolicy = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKER_POLICY") == "1";
        bool warmWorkerQualification = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKER_QUALIFICATION") == "1";
        bool warmFormulaCore = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FORMULA_CORE") == "1";
        bool warmProficiency = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PROFICIENCY_LOCAL") == "1";
        bool warmSkillPolicy = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SKILL_POLICY_REUSE") == "1";
        bool warmOffsets = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OFFSET_BATCH") == "1";
        bool warmSourceSort = ProfileOnly && id == "population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SOURCE_SORT") == "1";
        bool medicalBurst = ProfileOnly && id == "medical-population-300"
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEDICAL_READS") == "1";
        float slowFrameMinimumMs = severeFrames ? 80f : 30f;
        const float maximumJitMs = 1f;
        bool routeBufferCapture = id.StartsWith(("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-"), StringComparison.Ordinal)
            && operationalMarker == null && !allocationPeak && OperationalPopulationEditorChecks.RouteBufferProbe != null;
        string operationalProbeMarker = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_BUSY_CHECK") == "1"
            ? OperationalPopulationEditorChecks.BusyApproachMarkerName
            : Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_WAKE_CHECK") == "1"
            ? OperationalPopulationEditorChecks.HaulWakePriorityMarkerName
            : Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_MOOD_CHECK") == "1"
            ? CharacterMoodPersistenceDebugScenarios.MealMoodAfterName
            : Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_IMMEDIATE_CHECK") == "1"
            ? CharacterConsumablesEffectPublicationDebugScenarios.MealImmediateMarkerName
            : Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_BUFFER_CHECK") == "1"
            ? CharacterConsumablesEffectPublicationDebugScenarios.MealBufferAvailableMarkerName
            : Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FIELD_MEAL_AVAILABILITY_CHECK") == "1"
            ? CharacterConsumablesEffectPublicationDebugScenarios.FieldMealAvailableMarkerName
            : Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EFFECT_CONDITIONS_CHECK") == "1"
            ? OperationalPopulationEditorChecks.EffectConditionsAfterName
            : Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MEAL_CULTURE_CHECK") == "1"
            ? MealCultureQueryVerifier.AfterName
            : Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROUTE_READ_VALIDATION_CHECK") == "1"
            ? ProductionPreparedOutputRoutingAuthorityDebugScenarios.ReadValidationMarkers[1]
            : OperationalPopulationEditorChecks.RouteBufferMarkerNames[3];
        string requiredMarker = routeBufferCapture ? operationalProbeMarker : warmSharedHeader ? NarrativeContextLifetimeDebugScenarios.SharedHeaderAfterName : warmSharedGrowth ? NarrativeContextLifetimeDebugScenarios.SharedGrowthAfterName : warmPublicMaterial ? NarrativeContextLifetimeDebugScenarios.PublicMaterialAfterName : warmValidatedPolicy ? SkillPolicyDraftValidationVerifier.ValidatedPolicyAfterName : warmEmptySources ? ExposureReadContinuationVerifier.EmptySourcesAfterName : warmMoodIds ? CharacterMoodPersistenceDebugScenarios.FactorIdsAfterName : warmPreparedTrait ? CharacterProgressionDebugScenarios.PreparedTraitAfterName : warmApparelFilter ? ApparelPolicyItemReadVerifier.FilterAfterName : explicitMarkerSelection ? explicitMarker : warmIdentityCheckpoint ? WorkCompletionIdentityCausalProductionEntryDebugScenarios.IdentityAfterName : warmSubstanceLookup ? CharacterSubstanceLookupDebugScenarios.SubstanceAfterName : warmWorkerPolicy ? V23CraftingDebugScenarios.PolicyAfterName : warmWorkerQualification ? HeritableTraitQueryOptimizationVerifier.WorkerAfterName : warmFormulaCore ? SkillPolicyDraftValidationVerifier.FormulaExactName : warmBurdenValue ? MovementCapacityReuseVerifier.BurdenAfterName : warmProficiency ? "Audit.Proficiency.ActorPreparation" : warmSourceSort ? "Audit.SourceSort.Small" : warmSkillPolicy ? SkillPolicyDraftValidationVerifier.ReuseAfterName : warmOffsets ? "Audit.OffsetBatch.SharedContext" : medicalBurst ? "Surgery.AutomaticScan" : warmMedical ? "Audit.MedicalRead.ScalarRisk" : warmWorldSignal ? "Survival.Overview.Build"
            : warmQuantity ? (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_ELIGIBILITY") == "1"
                ? "WorldItems.HaulPlanning.Eligibility" : "WorldItems.HaulPlanning.Quantity")
            : ProfileOnly && (id == "population-100" || id == "population-300")
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORK_TARGET_OBSERVE") == "1"
            ? "CharacterAi.WorkTarget.Environment.Estimate"
            : ProfileOnly && (id == "population-100" || id == "population-300")
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RUNTIME_WORK_CAPABILITY_OBSERVE") == "1"
            ? "RuntimeWorkCapability.Types"
            : ProfileOnly && (id == "population-100" || id == "population-300")
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_AUTO_SUBSTANCE_OBSERVE") == "1"
            ? "Consumables.AutoUse.Total"
            : id == "treatment-selection" ? SurvivalDebugScenarios.ToxicitySelectionAfterName
            : id == "world-signal-inventory" ? ConsumableSnapshotOptimizationVerifier.SurvivalAfterName
            : id == "grid-storage" ? "Audit.GridStorage.Sparse"
            : id == "filtered-items" ? HarnessSingleSnapshotVerifier.FilteredReadNames[0]
            : id == "apparel-policy" ? ApparelPolicyItemReadVerifier.AfterName
            : waitForExposureStep ? "Environment.CharacterExposure.Tick"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_SIGNAL_REGRESSION") == "1"
                ? "CharacterAi.DecisionContext.WorldSignal"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STAT_DEFAULTS_OBSERVE") == "1"
                ? "CharacterStats.EnsureDefaults"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MOOD_VALUE_OBSERVE") == "1"
                ? "CharacterStats.Mood.ValueUpdate"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MOOD_SNAPSHOT_REGRESSION") == "1"
                ? "CharacterStats.BuildEffectContext"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SOURCE_SORT_REGRESSION") == "1"
                ? "CharacterEffects.Sources.Sort"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_INSTALLED_NODES_REGRESSION") == "1"
                ? "CharacterEffects.Sources.SurgicalParts"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TIMED_NEEDS_OBSERVE") == "1"
                ? "CharacterNeeds.Forecast.Hunger"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BODY_PHYSICAL_OBSERVE") == "1"
                ? "CharacterBodyHealthRuntime.ActorTick"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TRAIT_PENDING_OBSERVE") == "1"
                ? "AcquiredTrait.Tick"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_APPAREL_MASS_REGRESSION") == "1"
                ? "PhysicalMass.Adapter.Apparel.ComponentFingerprint"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HARNESS_READ_REGRESSION") == "1"
                ? "WorldItems.SingleUnitSnapshot"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONSUMABLE_READ_REGRESSION") == "1"
                ? "WorldItems.Snapshot.ConsumableValues"
            : ProfileOnly && id == "population-100"
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HAUL_PHASES") == "1"
                ? Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WAREHOUSE_MASS_REGRESSION") == "1"
                    ? "WorldItems.HaulPlanning.Warehouse" : "WorldItems.HaulAvailability.Search"
                : null;
        bool collectAllMarkerPaths = warmSharedHeader || warmSharedGrowth || warmPublicMaterial || warmValidatedPolicy || warmEmptySources || warmMoodIds || warmPreparedTrait || warmApparelFilter || explicitMarkerSelection || warmIdentityCheckpoint || warmSubstanceLookup || warmWorkerPolicy || warmWorkerQualification || warmFormulaCore || warmBurdenValue || warmProficiency || warmSkillPolicy || warmSourceSort || warmOffsets || medicalBurst || warmMedical || waitForExposureStep || slowFrames || warmQuantity || warmWorldSignal || id == "physics-callbacks" || id == "skill-request" || id == "skill-pending" || id == "anatomy-scalar";
        if (id == "anatomy-scalar") requiredMarker = "Audit.AnatomyScalar.Source.After";
        if (id == "capacity-numeric") { requiredMarker = "Audit.CapacityContext.After"; collectAllMarkerPaths = true; }
        Action carryLoadProbe = null;
        if (id.StartsWith(("operational-" + OperationalPopulationPerformanceScenario.ConfiguredResidentCount + "-"), StringComparison.Ordinal)
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CARRY_LOAD_COMPARE") == "1")
        {
            carryLoadProbe = CapacityMaterializationVerifier.CreateAiCarryLoadProbe(
                gameplay.Resolve<ICharacterAiWorldRegistry>().Characters, out var carryReport);
            Write(id + "-carry-load-comparison.json", carryReport.ToString());
            requiredMarker = "Audit.AiCarryLoad.After";
            collectAllMarkerPaths = true;
        }
        bool waitForMarker = requiredMarker != null;
        bool waitForSelection = waitForMarker || slowFrames || allocationPeak;
        bool warmProfiler = explicitMarkerSelection || severeFrames || allocationPeak;
        collectAllMarkerPaths |= allocationPeak;
        var indices = new int[frameCount];
        var frames = new float[frameCount];
        var allocations = new long[frameCount];
        var clockFrames = new int[frameCount];
        var clockDeltas = new float[frameCount];
        var accumulators = new float[frameCount];
        bool includeComparisonProbes = !waitForExposureStep && !ProfileOnly;
        using var tickMarkers = new TickMarkerLease(gameplay, includeComparisonProbes,
            routeBufferCapture ? OperationalPopulationEditorChecks.RouteBufferProbe
                : carryLoadProbe != null ? carryLoadProbe
                : id == "treatment-selection" ? treatmentSelectionProbe
                : id == "world-signal-inventory" || id == "anatomy-scalar" || id == "capacity-numeric" ? worldSignalProbe
                : id == "grid-storage" ? (Action)GridPathCacheAccountingVerifier.SampleStorageProbe
                : id == "filtered-items" ? filteredItemProbe
                : id == "apparel-policy" ? apparelPolicyProbe
                : id == "skill-request" ? skillRequestProbe
                : id == "skill-pending" ? skillPendingProbe
                : warmSharedHeader || warmSharedGrowth || warmPublicMaterial || warmValidatedPolicy || warmEmptySources || warmMoodIds || warmPreparedTrait || warmApparelFilter || warmIdentityCheckpoint || warmSubstanceLookup || warmWorkerPolicy || warmWorkerQualification || warmFormulaCore || warmBurdenValue || warmProficiency || warmSkillPolicy || warmSourceSort || warmOffsets || warmMedical || warmWorldSignal ? worldSignalProbe
                : warmQuantity ? massValueProbe
                : id == "physics-callbacks" ? physicsCallbackProbe : null);
        bool playerOnlyRaw = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLAYER_ONLY_RAW") == "1";
        bool boundedHistory = playerOnlyRaw || operationalMarker != null || allocationPeak;
        bool captureEditor = (explicitMarkerSelection || slowFrames || waitForExposureStep) && !playerOnlyRaw;
        bool originalEnabled = ProfilerDriver.enabled;
        bool originalProfileEditor = ProfilerDriver.profileEditor;
        bool originalCallstacks = Profiler.enableAllocationCallstacks;
        int originalBuffer = Profiler.maxUsedMemory;
        try
        {
            Require(!ProfilerDriver.deepProfiling, "Raw marker attribution requires deep profiling disabled.");
            Write(id + "-raw-policy.txt", "frameCount=" + frameCount
                + "\ntransportBufferBytes=268435456\nallocationCallstacks=false\ndeepProfiling=false\nclearOwnedHistoryAfterExport=true"
                + "\nqueryCostAllSamples=true\ncalibrationCallsPerFrame=5\ncalibrationArrayPayloadBytes=4096\n"
                + "comparisonProbes=" + includeComparisonProbes + "\nwaitForActualExposureStep=" + waitForExposureStep
                + "\nrequiredMarker=" + (requiredMarker ?? "none")
                + "\nminimumMainThreadAllocationBytes=" + minimumMainThreadAllocationBytes
                + "\nexplicitMarkerSelection=" + explicitMarkerSelection + ";markerMinimumMs=" + markerMinimumMs.ToString(CultureInfo.InvariantCulture)
                + "\nslowFrameSelection=" + slowFrames + "\nslowFrameMinimumMs=" + slowFrameMinimumMs
                + "\nsevereFrameSelection=" + severeFrames + ";includeJitAndExposure=" + (explicitMarkerSelection || severeFrames)
                + "\nwarmQuantitySelection=" + warmQuantity
                + "\nwarmWorldSignalSelection=" + warmWorldSignal
                + "\nexcludeExposureAboveMs=" + (explicitMarkerSelection || severeFrames || waitForExposureStep || warmMedical || medicalBurst ? "none" : "1")
                + "\nexcludeRecordedJitAboveMs=" + (explicitMarkerSelection || severeFrames ? "none" : maximumJitMs.ToString(CultureInfo.InvariantCulture))
                + "\nobservationSeconds=" + (warmProfiler ? 60 : 20) + ";profilerWarmupSeconds=" + (warmProfiler ? 2 : 0)
                + "\nprofileEditor=" + captureEditor + "\nhistoryCandidateWindow=" + (boundedHistory ? "128" : "unbounded-default") + "\nallMainThreadMarkerPaths=" + collectAllMarkerPaths
                + "\nclockSampling=after frame selection; point-in-time values, not producer metadata\n");
            ProfilerDriver.ClearAllFrames();
            Profiler.maxUsedMemory = 256 * 1024 * 1024;
            Profiler.enableAllocationCallstacks = false;
            ProfilerDriver.profileEditor = captureEditor;
            ProfilerDriver.enabled = true;
            yield return null;
            yield return null;
            if (warmProfiler)
            {
                double profilerWarmUntil = EditorApplication.timeSinceStartup + 2;
                while (EditorApplication.timeSinceStartup < profilerWarmUntil) yield return null;
            }
            // Long marker waits retain only a short diagnostic history. A selected
            // frame stays pinned until export; game simulation is never paused here.
            if (boundedHistory) ProfilerDriver.ClearAllFrames();
            var seenIndices = new HashSet<int>();
            int observedDistinctIndices = 0;
            int historyClears = 0;
            int captured = 0;
            int validCandidates = 0;
            float largestFrameMs = 0f;
            long largestKnownAllocationBytes = 0;
            double selectionDeadline = EditorApplication.timeSinceStartup + (warmProfiler ? 60 : 20);
            int maximumAttempts = warmProfiler ? 6000 : waitForSelection ? 1200 : frameCount * 4;
            for (int attempt = 0; attempt < maximumAttempts && captured < frameCount
                && (!waitForSelection || EditorApplication.timeSinceStartup < selectionDeadline); ++attempt)
            {
                if (boundedHistory && captured == 0 && seenIndices.Count >= 128)
                {
                    ProfilerDriver.ClearAllFrames();
                    seenIndices.Clear();
                    historyClears++;
                }
                yield return null;
                int index = ProfilerDriver.lastFrameIndex;
                // -1 can address the most recent frame instead of a distinct
                // capture. Never count that alias or repeated indices as samples.
                if (index < 0 || !seenIndices.Add(index)) continue;
                observedDistinctIndices++;
                if (waitForSelection)
                {
                    using RawFrameDataView candidate = ProfilerDriver.GetRawFrameDataView(index, 0);
                    if (!candidate.valid) continue;
                    validCandidates++;
                    largestFrameMs = Mathf.Max(largestFrameMs, candidate.frameTimeMs);
                    if (allocationPeak)
                    {
                        long knownBytes = 0;
                        int allocationMarker = candidate.GetMarkerId("GC.Alloc");
                        if (allocationMarker != FrameDataView.invalidMarkerId)
                        {
                            int sampleCount = candidate.sampleCount;
                            for (int sample = 0; sample < sampleCount; sample++)
                                if (candidate.GetSampleMarkerId(sample) == allocationMarker
                                    && candidate.GetSampleMetadataCount(sample) > 0)
                                    knownBytes += Math.Max(0L, candidate.GetSampleMetadataAsLong(sample, 0));
                        }
                        largestKnownAllocationBytes = Math.Max(largestKnownAllocationBytes, knownBytes);
                        if (knownBytes < minimumMainThreadAllocationBytes) continue;
                    }
                    if (slowFrames || warmQuantity || warmWorldSignal || warmMedical || medicalBurst || warmOffsets || warmSourceSort || warmSkillPolicy || waitForExposureStep)
                    {
                        if (slowFrames && candidate.frameTimeMs < slowFrameMinimumMs) continue;
                        int exposure = candidate.GetMarkerId("Environment.CharacterExposure.Tick");
                        int jit = candidate.GetMarkerId("Mono.JIT");
                        float exposureMs = 0f, jitMs = 0f;
                        for (int sample = 0; sample < candidate.sampleCount; sample++)
                        {
                            int marker = candidate.GetSampleMarkerId(sample);
                            if (marker == exposure && exposure != FrameDataView.invalidMarkerId)
                                exposureMs += candidate.GetSampleTimeMs(sample);
                            if (marker == jit && jit != FrameDataView.invalidMarkerId)
                                jitMs += candidate.GetSampleTimeMs(sample);
                        }
                        if (!explicitMarkerSelection && !severeFrames && ((!waitForExposureStep && !warmMedical && !medicalBurst && exposureMs > 1f) || jitMs > maximumJitMs)) continue;
                    }
                    if (waitForMarker)
                    {
                        int marker = candidate.GetMarkerId(requiredMarker);
                        bool found = false;
                        float markerTimeMs = 0f;
                        if (marker != FrameDataView.invalidMarkerId)
                            for (int sample = 0; sample < candidate.sampleCount && (!found || markerMinimumMs > 0f); sample++)
                                if (candidate.GetSampleMarkerId(sample) == marker)
                                {
                                    found = true;
                                    if (markerMinimumMs > 0f) markerTimeMs += candidate.GetSampleTimeMs(sample);
                                }
                        if (!found || markerTimeMs < markerMinimumMs) continue;
                    }
                    if (waitForExposureStep)
                    {
                        var clock = gameplay.Resolve<IGameClock>();
                        clockFrames[captured] = clock.FrameCount;
                        clockDeltas[captured] = clock.DeltaTime;
                        accumulators[captured] = ReadExposureAccumulator();
                    }
                }
                frames[captured] = Time.unscaledDeltaTime * 1000;
                allocations[captured] = gc.Valid ? gc.LastValue : -1;
                indices[captured++] = index;
            }
            Write(id + "-raw-selection.txt", $"captured={captured}/{frameCount}; distinctIndices={observedDistinctIndices}; historyClears={historyClears}; retainedWindowIndices={seenIndices.Count}; validCandidates={validCandidates}; largestCandidateMs={largestFrameMs.ToString(CultureInfo.InvariantCulture)}; requiredMarker={requiredMarker ?? "none"}; markerMinimumMs={markerMinimumMs.ToString(CultureInfo.InvariantCulture)}; largestMainThreadKnownAllocationBytes={largestKnownAllocationBytes}\n");
            if (allocationPeak && captured == 0)
            {
                Debug.Log($"ALLOCATION_PEAK_NOT_OBSERVED; {id}; largestKnownBytes={largestKnownAllocationBytes}");
                yield break;
            }
            Require(captured == frameCount, "Raw profiler selection incomplete: " + id
                + $"; captured={captured}/{frameCount}; validCandidates={validCandidates}; requiredMarker={requiredMarker ?? "none"}");
            ProfilerDriver.enabled = false;
            if (waitForExposureStep)
            {
                var timing = new System.Text.StringBuilder("profiler_frame,sampled_clock_frame,clock_delta,remaining_accumulator\n");
                for (int sample = 0; sample < captured; sample++)
                    timing.Append(indices[sample]).Append(',').Append(clockFrames[sample]).Append(',')
                        .Append(clockDeltas[sample].ToString("R", CultureInfo.InvariantCulture)).Append(',')
                        .Append(accumulators[sample].ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                Write(id + "-clock.csv", timing.ToString());
            }
            var profiles = new List<SlowFrameProfile>();
            var queryFrames = new List<GameplayQueryCostCollector.FrameReport>();
            foreach (int index in Enumerable.Range(0, frameCount).OrderByDescending(i => allocations[i]))
            {
                using RawFrameDataView view = ProfilerDriver.GetRawFrameDataView(indices[index], 0);
                if (!view.valid) continue;
                var times = new List<SlowFrameSample>();
                for (int i = 0; i < view.sampleCount; ++i)
                {
                    float milliseconds = view.GetSampleTimeMs(i);
                    if (milliseconds < 0.05f) continue;
                    string name = view.GetSampleName(i);
                    if (name != "PlayerLoop" && name != "Main Thread")
                        times.Add(new SlowFrameSample { name = name, milliseconds = milliseconds });
                }
                ISet<string> tracked = null;
                if (collectAllMarkerPaths)
                {
                    tracked = new HashSet<string>(StringComparer.Ordinal);
                    for (int sample = 0; sample < view.sampleCount; sample++)
                    {
                        string name = view.GetSampleName(sample);
                        if (name != "GC.Alloc" && name != "PlayerLoop" && name != "Main Thread") tracked.Add(name);
                    }
                }
                var rawReader = new GameplayQueryCostCollector.RawReader(view);
                var queryCosts = collectAllMarkerPaths ? GameplayQueryCostCollector.Collect(rawReader, tracked)
                    : GameplayQueryCostCollector.Collect(rawReader);
                var bytesByPath = queryCosts.AllocationPaths;
                queryFrames.Add(GameplayQueryCostCollector.Describe(view, indices[index], queryCosts));
                profiles.Add(new SlowFrameProfile {
                    profilerFrameIndex = indices[index], measuredFrameMilliseconds = frames[index], profilerFrameMilliseconds = view.frameTimeMs,
                    samples = times.OrderByDescending(value => value.milliseconds).Take(32).ToArray(),
                    allocations = bytesByPath.OrderByDescending(value => value.Value).Take(32)
                        .Select(value => new SlowFrameAllocation { path = value.Key, bytes = value.Value }).ToArray()
                });
            }
            Write(id + "-raw.json", JsonUtility.ToJson(new GameplayPerformanceReport {
                profileId = id + "-attribution-only", slowFrames = profiles.ToArray(), measurementIncludesRendering = false
            }, true));
            Write(id + "-query-costs.json", JsonUtility.ToJson(new GameplayQueryCostCollector.Report {
                profileId = id, frames = queryFrames.ToArray()
            }, true));
            if (requiredMarker == "WorldItems.HaulPlanning.Warehouse")
            {
                var owner = gameplay.Resolve<IWarehouseMassAdmissionService>();
                const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var states = (System.Collections.IDictionary)typeof(WarehouseMassAdmissionService)
                    .GetField("statesByTokenId", fields).GetValue(owner);
                int reserved = 0;
                foreach (object state in states.Values)
                    if ((WarehouseMassAdmissionTokenStatus)state.GetType().GetField("Status", fields).GetValue(state)
                        == WarehouseMassAdmissionTokenStatus.Reserved) reserved++;
                Write(id + "-warehouse-admission-state.json", Newtonsoft.Json.JsonConvert.SerializeObject(new {
                    capturedFrames = profiles.Select(profile => profile.profilerFrameIndex).ToArray(),
                    observedGameTime = gameplay.Resolve<IGameClock>().Time,
                    tokenCount = states.Count, reserved, terminal = states.Count - reserved,
                    scope = "Read-only owner counts after selected raw capture; no expiry query, token payload or gameplay command."
                }, Newtonsoft.Json.Formatting.Indented));
            }
            Require(profiles.Count == frameCount, "Raw profiler lost a captured frame: " + id);
            Require(queryFrames.Count == frameCount && queryFrames.All(frame => frame.calibrationPassed),
                "Raw query cost calibration failed (expected five calls and at least 4096 known allocation bytes): " + id);
        }
        finally
        {
            ProfilerDriver.enabled = false;
            ProfilerDriver.ClearAllFrames();
            Profiler.maxUsedMemory = originalBuffer;
            Profiler.enableAllocationCallstacks = originalCallstacks;
            ProfilerDriver.profileEditor = originalProfileEditor;
            ProfilerDriver.enabled = originalEnabled;
        }
    }

    // Read the pinned dispatcher's existing TickableLoopItem, not a freshly
    // resolved collection: fallback ContainerLocal registrations are recreated.
    // Exact private field names below were checked against this package source.
    // Wrappers preserve order, exceptions and exactly one call per service.
    // Only separate raw attribution frames use these markers; timing runs do not.
    private sealed class TickMarkerLease : IDisposable
    {
        private readonly ITickable[] entries;
        private readonly ITickable[] originals;
        private readonly TickMarker[] wrappers;
        public string[] ProducerTypes => originals.Select(value => value.GetType().FullName).ToArray();
        public TickMarkerLease(IObjectResolver container, bool includeComparisonProbes = true, Action dedicatedProbe = null,
            bool emitCalibration = true)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var dispatcher = container.Resolve<EntryPointDispatcher>();
            object composite = typeof(EntryPointDispatcher).GetField("disposable", flags)?.GetValue(dispatcher);
            Require(composite != null, "Pinned dispatcher ownership field changed.");
            var owned = composite.GetType().GetField("disposables", flags)?.GetValue(composite) as IEnumerable<IDisposable>;
            Require(owned != null, "Pinned dispatcher ownership stack changed.");
            object loop = owned.Single(value => value.GetType().FullName == "VContainer.Unity.TickableLoopItem");
            entries = loop.GetType().GetField("entries", flags)?.GetValue(loop) as ITickable[];
            Require(entries != null, "Unexpected pinned VContainer collection type.");
            Require(entries.Length > 0, "Query calibration requires an actual gameplay Tick producer.");
            var expected = container.Resolve<ContainerLocal<IReadOnlyList<ITickable>>>().Value;
            Require(entries.Length == expected.Count && entries.Select((value, index) => ReferenceEquals(value, expected[index])).All(value => value),
                "Dispatcher service identities differ from the actual gameplay container.");
            originals = (ITickable[])entries.Clone();
            Action combinedProbe = dedicatedProbe;
            if (includeComparisonProbes && NumericGameplayProjectionVerifier.IsFocused)
                combinedProbe = NumericGameplayProjectionVerifier.CreateRawProbe(container,
                    UnityEngine.Object.FindObjectsByType<CharacterActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                        .First(actor => actor.profile != null));
            else if (includeComparisonProbes)
            {
                var probeActor = UnityEngine.Object.FindObjectsByType<CharacterActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                    .First(actor => actor.profile != null);
                Action revisionProbe = RevisionKeyBufferOptimizationVerifier.CreateRawProbe(
                    probeActor, container.Resolve<CharacterDerivedStatsSnapshotProjector>());
                Action numericProbe = RevisionKeyNumericOptimizationVerifier.CreateRawProbe(
                    probeActor, container.Resolve<CharacterDerivedStatsSnapshotProjector>());
                Action lengthProbe = RevisionKeyLengthPrefixVerifier.CreateRawProbe(
                    probeActor, container.Resolve<CharacterDerivedStatsSnapshotProjector>());
                Action cacheProbe = RevisionKeyCacheOutcomeVerifier.CreateRawProbe(
                    probeActor, container.Resolve<CharacterDerivedStatsSnapshotProjector>());
                Action elisionProbe = RevisionKeyCacheElisionVerifier.CreateRawProbe(
                    probeActor, container.Resolve<CharacterDerivedStatsSnapshotProjector>());
                Action singleProbe = CharacterCapacityBatchProjectionVerifier.CreateSingleEvaluationRawProbe(
                    probeActor, container.Resolve<ICharacterPerformanceQuery>());
                Action skillProbe = SkillDrawbackProjectionOptimizationVerifier.CreateRawProbe(probeActor.Progression);
                Action acquiredProbe = AcquiredTraitEffectValidationDebugScenarios.CreateRawProbe(out var publicContext);
                Action hashProbe = PublicContextHashOptimizationVerifier.CreateRawProbe(publicContext);
                Action factProbe = PublicFactTupleOptimizationVerifier.CreateRawProbe(publicContext);
                Action valueProbe = PerformanceValueQueryOptimizationVerifier.CreateRawProbe(
                    probeActor, container.Resolve<ICharacterPerformanceQuery>());
                Action emptyEffectProbe = GameplayEffectEmptyProjectionVerifier.CreateRawProbe();
                Action thermalProbe = ThermalReadProjectionOptimizationVerifier.CreateRawProbe(
                    probeActor, container.Resolve<ICharacterPerformanceQuery>());
                Action workMoveProbe = WorkMoveValueQueryOptimizationVerifier.CreateRawProbe(container, probeActor);
                Action carryProbe = CarryValueQueryOptimizationVerifier.CreateRawProbe(probeActor);
                Action definitionProbe = DefinitionValidationReuseVerifier.CreateRawProbe();
                Action harnessProbe = HarnessSingleSnapshotVerifier.CreateRawProbe(probeActor);
                Action catalogProbe = SkillDraftCatalogValidationVerifier.CreateRawProbe();
                Action policyProbe = SkillPolicyDraftValidationVerifier.CreateRawProbe();
                Action serviceLinkProbe = ServiceRoomLinkOptimizationVerifier.CreateRawProbe();
                Action apparelPolicyProbe = ApparelPolicyItemReadVerifier.CreateRawProbe(container.Resolve<CharacterApparelAggregate>());
                Action exposureReadProbe = ExposureReadContinuationVerifier.CreateRawProbe(probeActor, container.Resolve<ICharacterPerformanceQuery>());
                Action cardinalityProbe = EffectCardinalityOptimizationVerifier.CreateRawProbe(probeActor, container.Resolve<CharacterDerivedStatsSnapshotProjector>());
                Action pendingContextProbe = PendingContextReadOptimizationVerifier.CreateRawProbe();
                Action consumableProbe = ConsumableSnapshotOptimizationVerifier.CreateRawProbe(container);
                Action researchArchiveProbe = ResearchArchiveOptimizationVerifier.CreateRawProbe(container);
                Action bindingOrderProbe = BindingOrderReadOptimizationVerifier.CreateRawProbe(probeActor, container.Resolve<CharacterDerivedStatsSnapshotProjector>());
                Action sourceArrayProbe = SourceArrayOwnershipVerifier.CreateRawProbe(probeActor, container.Resolve<CharacterDerivedStatsSnapshotProjector>());
                Action contextLineageProbe = AcquiredContextLineageVerifier.CreateRawProbe();
                combinedProbe = () => { revisionProbe(); numericProbe(); lengthProbe(); cacheProbe(); elisionProbe(); singleProbe(); skillProbe(); acquiredProbe(); hashProbe(); factProbe(); valueProbe(); emptyEffectProbe(); thermalProbe(); workMoveProbe(); carryProbe(); definitionProbe(); harnessProbe(); catalogProbe(); policyProbe(); serviceLinkProbe(); apparelPolicyProbe(); exposureReadProbe(); cardinalityProbe(); pendingContextProbe(); consumableProbe(); researchArchiveProbe(); bindingOrderProbe(); sourceArrayProbe(); contextLineageProbe(); };
            }
            wrappers = originals.Select((value, index) => new TickMarker(value, emitCalibration && index == 0,
                index == 0 ? combinedProbe : null)).ToArray();
            for (int i = 0; i < entries.Length; ++i) entries[i] = wrappers[i];
        }
        public void Dispose()
        {
            bool changed = false;
            for (int i = 0; i < entries.Length; ++i)
            {
                changed |= !ReferenceEquals(entries[i], wrappers[i]);
                entries[i] = originals[i];
            }
            Require(!changed && wrappers.All(value => value.Calls > 0), "Tick attribution did not observe the original dispatcher or ownership changed.");
        }
    }
    private sealed class TickMarker : ITickable
    {
        private readonly ITickable target;
        private readonly ProfilerMarker marker;
        private readonly bool calibrate;
        private readonly Action revisionProbe;
        public int Calls { get; private set; }
        public TickMarker(ITickable target, bool calibrate, Action revisionProbe)
        { this.target = target; this.calibrate = calibrate; this.revisionProbe = revisionProbe; marker = new ProfilerMarker("Audit.Tick." + target.GetType().Name); }
        public void Tick()
        {
            if (calibrate) EmitQueryCalibration();
            revisionProbe?.Invoke();
            using (marker.Auto()) { ++Calls; target.Tick(); }
        }
    }

    private static void EmitQueryCalibration()
    {
        for (int call = 0; call < 5; call++)
        {
            using var calibrationScope = QueryCalibrationMarker.Auto();
            if (call != 0) continue;
            var allocation = new byte[4096];
            allocation[0] = 17;
            GC.KeepAlive(allocation);
        }
    }
}
#endif
