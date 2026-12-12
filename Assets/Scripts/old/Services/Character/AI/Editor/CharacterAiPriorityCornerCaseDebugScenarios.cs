using System;
using DungeonStory.Foundation;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class CharacterAiPriorityCornerCaseDebugScenarios
{
    public static void RunDisabledWorkReadForBatch()
    {
        static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
        RunWorkSelectionForBatch();
        Require(VerifyRequestedWorkTypeDoesNotSubstitute(), "Requested work type substituted another type.");
        using PriorityScenarioWorld world = new();
        BuildableObject target = world.Place("R01_간이침대", new Vector2Int(2, 0));
        target.SetDamaged(true);
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = actor.GetAbility<AbilityWork>();
        var policy = new DisabledWorkReadPolicy();
        var evaluator = new WorkTargetEvaluator(work, policy, null, null,
            new WorkTargetEnvironmentPolicy(work, null), _ => Array.Empty<IWarehouseFacility>(),
            (building, definition, priority, path, estimate) => throw new InvalidOperationException("Rejected policy produced a work candidate."),
            (building, path) => true);
        SetOnly(work);
        Require(!evaluator.TryEvaluate(target, null, FacilityWorkType.None, false, out var off, out _, FacilityWorkType.Repair)
            && off.FailureKind == AIActionFailureKind.NoWork && policy.Calls.Count == 0,
            "Disabled work evaluated its policy or reported an unrelated resource failure.");
        SetOnly(work, BuiltInWorkTypeIds.Clean);
        Require(!evaluator.TryEvaluate(target, null, FacilityWorkType.None, false, out var mixed, out _, FacilityWorkType.Clean | FacilityWorkType.Repair)
            && mixed.FailureKind == AIActionFailureKind.ResourceUnavailable && mixed.FailureReason.Contains(BuiltInWorkTypeIds.Clean.Value)
            && policy.Calls.SequenceEqual(new[] { BuiltInWorkTypeIds.Clean }),
            "Disabled work obscured the enabled work's actual failure.");
        policy.Calls.Clear(); SetOnly(work);
        Require(!evaluator.TryEvaluate(target, null, FacilityWorkType.Repair, true, out var forced, out _, FacilityWorkType.Repair)
            && forced.FailureKind == AIActionFailureKind.ResourceUnavailable
            && policy.Calls.SequenceEqual(new[] { BuiltInWorkTypeIds.Repair }),
            "Forced work bypassed the real policy check or was blocked by Off.");
        Debug.Log("DISABLED_WORK_READ_PASS; Off/mixed/forced/actual failure and existing work selection");
    }

    private sealed class DisabledWorkReadPolicy : IWorkPolicyRegistry
    {
        internal readonly List<WorkTypeId> Calls = new();
        public bool IsAvailable(WorkTypeId workTypeId, CharacterActor actor, BuildableObject target, out string reason)
        { Calls.Add(workTypeId); reason = "qa:unavailable:" + workTypeId.Value; return false; }
        public float GetAdditionalUrgency(WorkTypeId workTypeId, CharacterActor actor, BuildableObject target) => 0f;
    }

    public static void VerifyHierarchicalCandidateProgressForBatch()
    {
        static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
        var rows = new List<object>();
        bool passed = true;
        foreach (var shape in new[] { (domains: 2, actions: 2), (domains: 3, actions: 2), (domains: 4, actions: 3) })
        {
            using PriorityScenarioWorld world = new();
            var clock = new IncrementalWorkClock();
            CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero,
                clock, scheduling: new CandidateSliceScheduling());
            AIBrain brain = actor.Brain;
            var pipeline = (CharacterAiDecisionPipeline)brain.RequireDecisionPipeline();
            var select = typeof(CharacterAiDecisionPipeline).GetMethod(
                "TrySelectAndRunBestJobGiver", BindingFlags.Instance | BindingFlags.NonPublic);
            object priorities = Activator.CreateInstance(select.GetParameters()[5].ParameterType);
            var branches = new[] { CharacterAiBranch.Work, CharacterAiBranch.Hygiene,
                CharacterAiBranch.Eat, CharacterAiBranch.Drink };
            var probes = new List<CandidateSliceProbe>();
            var givers = new List<CharacterAiJobGiver>();
            try
            {
                for (int domain = 0; domain < shape.domains; domain++)
                {
                    givers.Add(new CandidateSliceJobGiver(branches[domain], 1f - domain * 0.15f));
                    for (int index = 0; index < shape.actions; index++)
                    {
                        var probe = ScriptableObject.CreateInstance<CandidateSliceProbe>();
                        probe.ActionBranch = branches[domain];
                        probes.Add(probe);
                    }
                }
                // Interleave the shared array so progress cannot depend on contiguous branches.
                brain.availableActions = Enumerable.Range(0, shape.actions)
                    .SelectMany(index => Enumerable.Range(0, shape.domains)
                        .Select(domain => new AIAction { actionset = probes[domain * shape.actions + index] }))
                    .ToArray();
                brain.RequestImmediateReplan(clearFailures: true);
                Require(!actor.ShouldCollectDetailedAiDiagnostics,
                    "Progress fixture must exercise the normal hierarchical path.");
                int attempts = 0;
                CharacterAiDecisionTickResult result;
                do
                {
                    clock.FrameCount++;
                    object[] args = { actor, actor.Blackboard, CharacterAiBranch.RoutineUtility,
                        "Candidate progress", givers, priorities, null };
                    result = (CharacterAiDecisionTickResult)select.Invoke(pipeline, args);
                    attempts++;
                } while (brain.IsActionScoringPending && attempts < 128);
                int bound = shape.domains * (shape.actions - 1) + 1;
                int calls = probes.Sum(p => p.StartChecks);
                bool complete = !brain.IsActionScoringPending && !result.Handled;
                bool linear = complete && attempts <= bound && probes.All(p => p.StartChecks == 1);
                // Explicit replan is a new world/priority snapshot: even a previous
                // hard rejection must be evaluated again, never retained indefinitely.
                brain.RequestImmediateReplan(clearFailures: true);
                var context = CharacterAiDecisionContext.Capture(actor, branches[0]);
                bool found = brain.TryFindBestScoredAction(a => a == probes[0], in context, out var retry);
                bool freshAfterReplan = !found && !retry.Failure.IsDeferred
                    && probes[0].StartChecks >= 2;
                passed &= linear && freshAfterReplan;
                rows.Add(new { shape.domains, actionsPerDomain = shape.actions,
                    attempts, linearBound = bound, startChecks = calls,
                    uniqueActions = probes.Count, complete, linear, freshAfterReplan });
            }
            finally
            {
                brain.RequestImmediateReplan(clearFailures: true);
                brain.availableActions = Array.Empty<AIAction>();
                foreach (var probe in probes) Object.DestroyImmediate(probe);
            }
        }
        Debug.Log("HIERARCHICAL_CANDIDATE_PROGRESS=" + Newtonsoft.Json.JsonConvert.SerializeObject(new {
            passed, cases = rows,
            scope = "Real hierarchical pipeline/job-giver/selector with controlled rejecting actions and one fresh evaluation per slice; not physical service throughput or FPS."
        }));
        Require(passed, "Completed higher-ranked branches repeatedly delayed pending lower branches.");
    }

    private sealed class CandidateSliceJobGiver : CharacterAiJobGiver
    {
        private readonly CharacterAiBranch branch;
        private readonly float rank;
        public CandidateSliceJobGiver(CharacterAiBranch branch, float rank)
        { this.branch = branch; this.rank = rank; }
        public override CharacterAiBranch Branch => branch;
        public override string Name => "CandidateSliceProbe";
        protected override float GetDomainScore(CharacterActor actor, out string reason)
        { reason = "controlled domain"; return rank; }
    }

    private sealed class CandidateSliceProbe : AIActionSet
    {
        public CharacterAiBranch ActionBranch;
        public int StartChecks;
        public override bool RequiresDestination => false;
        public override CharacterAiActionDescriptor Descriptor =>
            new CharacterAiActionDescriptor(ActionBranch, "Candidate slice probe");
        public override bool CanStart(CharacterActor actor)
        {
            StartChecks++;
            // Exceed the selector's existing 0.05ms minimum without depending
            // on the machine's speed. No sleep, game-time or rule change.
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            while ((System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d
                / System.Diagnostics.Stopwatch.Frequency < 0.2d) { }
            return false;
        }
    }

    private sealed class CandidateSliceScheduling : ICharacterAiSchedulingService
    {
        public bool IsDrivingAi => false;
        public bool IsSchedulerAvailable => false;
        public void Register(CharacterActor actor) { }
        public void Unregister(CharacterActor actor) { }
        public void RequestImmediateDecision(CharacterActor actor) { }
        public bool TryConsumePathSearchBudget() => true;
        public bool ShouldShowCharacterFeedback(CharacterActor actor) => false;
        public bool ShouldCollectDetailedDiagnostics(CharacterActor actor) => false;
        public int GetMovementFrameStride(CharacterActor actor) => 1;
        public double GetDecisionWorkSliceMilliseconds(CharacterActor actor) => 0d;
        public void ResetPathSearchBudgetForDebug() { }
    }

    public static void VerifyFacilityCoverageForBatch()
    {
        UnityEngine.Localization.Settings.LocalizationSettings.InitializationOperation.WaitForCompletion();
        var previous = UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale;
        try
        {
            UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale =
                UnityEngine.Localization.Settings.LocalizationSettings.AvailableLocales.Locales
                    .Single(locale => locale.Identifier.Code == "ko");
            var result = RunFacilityCoverageForBatch();
            Debug.Log("FACILITY_CANDIDATE_COVERAGE_RESULT=" + result.ToString(Newtonsoft.Json.Formatting.None));
            if (!(bool)result["passed"])
                throw new InvalidOperationException("Usable facilities beyond the near ranking limit were not discovered.");
            var progress = RunFacilityIndexQueryProgressForBatch();
            Debug.Log("FACILITY_INDEX_QUERY_PROGRESS=" + progress.ToString(Newtonsoft.Json.Formatting.None));
            if (!(bool)progress["passed"])
                throw new InvalidOperationException("Existing facility query deferred behind unrelated world registration changes.");
        }
        finally { UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale = previous; }
    }

    private static Newtonsoft.Json.Linq.JObject RunFacilityIndexQueryProgressForBatch()
    {
        using PriorityScenarioWorld world = new(160);
        BuildingSO door = AssetDatabase.LoadAssetAtPath<BuildingSO>("Assets/Resources/SO/Building/InteriorDoor.asset");
        if (door == null) throw new InvalidOperationException("Index progress fixture needs authored interior doors.");
        world.Place(door, Vector2Int.zero);
        world.Place(door, new Vector2Int(159, 0));
        // Ordinary non-service registrations exercise the same structural
        // invalidation as runtime work-only targets, without changing a bed.
        for (int x = 8; x < 136; x++) world.Place(door, new Vector2Int(x, 0));
        BuildableObject bed = world.Place("R01_간이침대", new Vector2Int(2, 0));
        var registry = CharacterAiEditorTestDependencies.WorldRegistry;
        var cache = new FacilityCandidateCacheStore(registry, new SingleCandidateWorkBudget());
        while (cache.HasPendingIndexBuild && cache.AdvanceIndex(double.MaxValue) > 0) { }
        bool published = cache.TryGetNearestCandidates(world.Grid, FacilityRole.Rest,
            Vector2Int.right, 6, 0.15, out var initial) && initial.Contains(bed);
        BuildableObject added = world.Place(door, new Vector2Int(140, 0));
        bool invalidated = cache.HasPendingIndexBuild;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        bool afterAdd = cache.TryGetNearestCandidates(world.Grid, FacilityRole.Rest,
            Vector2Int.right, 6, 0.15, out var afterAddCandidates) && afterAddCandidates.Contains(bed);
        double addQueryMilliseconds = timer.Elapsed.TotalMilliseconds;
        registry.UnregisterBuilding(added);
        Object.DestroyImmediate(added.gameObject);
        bool afterRemove = cache.TryGetNearestCandidates(world.Grid, FacilityRole.Rest,
            Vector2Int.right, 6, 0.15, out var afterRemoveCandidates) && afterRemoveCandidates.Contains(bed);
        registry.UnregisterBuilding(bed);
        Object.DestroyImmediate(bed.gameObject);
        bool removedRejected = cache.TryGetNearestCandidates(world.Grid, FacilityRole.Rest,
            Vector2Int.right, 6, 0.15, out var afterBedRemoved) && afterBedRemoved.Count == 0;
        return new Newtonsoft.Json.Linq.JObject {
            ["passed"] = published && invalidated && afterAdd && afterRemove && removedRejected,
            ["published"] = published, ["invalidated"] = invalidated,
            ["afterAdd"] = afterAdd, ["afterRemove"] = afterRemove,
            ["removedBedRejected"] = removedRejected,
            ["addQueryMilliseconds"] = addQueryMilliseconds,
            ["scope"] = "Public cache query, real authored bed and130ordinary doors under a shared frame budget. Existing service remains queryable after unrelated add/remove; removed service absent. Single observed query cost, not FPS or throughput."
        };
    }

    public static void VerifyPrimitiveFacilityIndexForBatch()
    {
        using PriorityScenarioWorld world = new();
        BuildingSO door = AssetDatabase.LoadAssetAtPath<BuildingSO>("Assets/Resources/SO/Building/InteriorDoor.asset");
        Require(door != null, "Primitive index verification needs authored room doors.");
        var registry = CharacterAiEditorTestDependencies.WorldRegistry;
        foreach (var position in new[] { Vector2Int.zero, new Vector2Int(15, 0) })
            registry.RegisterBuilding(world.Place(door, position));
        BuildableObject bed = world.Place("R01_간이침대", new Vector2Int(2, 0));
        registry.RegisterBuilding(bed);
        var cache = new FacilityCandidateCacheStore(registry, new SingleCandidateWorkBudget());
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.right, facilityCandidates: cache);
        actor.ChangesStat(CharacterCondition.SLEEP, 10f - actor.stats[CharacterCondition.SLEEP]);
        GridPathSearchResult search = actor.Brain.GetPathSearch(actor);
        Require(search != null, "Primitive index verification needs a published actual path search.");
        cache.Clear();
        Require(cache.HasPendingIndexBuild, "Primitive index verification needs an unpublished facility index.");
        bool primitiveWhilePending = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor,
            FacilityRole.Rest, CharacterCondition.SLEEP, out bool pending);
        if (primitiveWhilePending || !pending)
            throw new InvalidOperationException($"PRIMITIVE_PENDING_INDEX_MISMATCH allowed={primitiveWhilePending}; pending={pending}; indexPending={cache.HasPendingIndexBuild}");
        while (cache.HasPendingIndexBuild && cache.AdvanceIndex(double.MaxValue) > 0) { }
        Require(FacilityCandidateScorer.HasImmediateCandidate(actor, search, FacilityRole.Rest),
            "Published authored bed must be actually usable.");
        Require(!AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, FacilityRole.Rest,
                CharacterCondition.SLEEP, out pending) && !pending,
            "Ready nearby service must suppress primitive fallback after index publication.");
        bed.SetDamaged(true);
        Require(AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, FacilityRole.Rest,
                CharacterCondition.SLEEP, out pending) && !pending,
            "Actually unavailable indexed service must preserve primitive fallback.");
        Debug.Log("PRIMITIVE_FACILITY_INDEX=PASS; pending/ready/unavailable actual index and authored bed");
        bed.SetDamaged(false);
        var oneSlot = FacilityQueueProgressVerifier.VerifyApproachAdmission(bed, actor);
        var bunk = world.Place("R03_이층침대", new Vector2Int(6, 0));
        var twoSlots = FacilityQueueProgressVerifier.VerifyApproachAdmission(bunk, actor);
        Debug.Log("APPROACH_ADMISSION_RESULT=" + new Newtonsoft.Json.Linq.JObject {
            ["oneSlot"] = oneSlot, ["twoSlots"] = twoSlots }.ToString(Newtonsoft.Json.Formatting.None));

        static void Require(bool condition, string failure)
        { if (!condition) throw new InvalidOperationException(failure); }
    }

    public static Newtonsoft.Json.Linq.JObject RunFacilityCoverageForBatch()
    {
        using PriorityScenarioWorld world = new(40);
        BuildingSO door = AssetDatabase.LoadAssetAtPath<BuildingSO>("Assets/Resources/SO/Building/InteriorDoor.asset");
        if (door == null) throw new InvalidOperationException("Facility coverage fixture needs authored interior doors.");
        world.Place(door, new Vector2Int(0, 0));
        world.Place(door, new Vector2Int(35, 0));
        var targets = new List<BuildableObject>();
        for (int index = 0; index < 8; index++)
        {
            BuildableObject target = world.Place("R01_간이침대", new Vector2Int(index * 4 + 2, 0));
            target.SetDamaged(index < 6);
            targets.Add(target);
        }
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.right);
        actor.ChangesStat(CharacterCondition.SLEEP, 10f - actor.stats[CharacterCondition.SLEEP]);
        AbilityWork work = actor.GetAbility<AbilityWork>();
        IFacilityCandidateCache cache = work.FacilityCandidateCacheService;
        while (cache.HasPendingIndexBuild && cache.AdvanceIndex(double.MaxValue) > 0) { }
        if (!cache.TryGetNearestCandidates(world.Grid, FacilityRole.Rest, actor.GetNowXY(),
                6, double.MaxValue, out _))
            throw new InvalidOperationException("Facility coverage fixture could not prepare the normal nearest-candidate query.");
        GridPathSearchResult search = world.Grid.SearchPath(actor.GetNowXY());
        var context = FacilityScoringContext.RequireFromActor(actor);
        List<BuildableObject> eligible = FacilityCandidateScorer.GetCandidates(actor, search, FacilityRole.Rest);
        if (eligible.Count != 2)
            throw new InvalidOperationException("Facility coverage fixture needs two usable beds; actual=" + eligible.Count
                + "; " + string.Join(" | ", targets.Select(target => {
                    bool room = context.IsFacilityRoleAvailable(target, FacilityRole.Rest, out string roomReason);
                    bool queue = target.CanQueueVisit(actor, out string queueReason);
                    return target.centerPos + ":room=" + room + "/" + roomReason + ",queue=" + queue + "/" + queueReason;
                })));
        bool immediate = FacilityCandidateScorer.HasImmediateCandidate(actor, search, FacilityRole.Rest);
        bool queueable = FacilityCandidateScorer.HasReachableQueueableCandidate(actor, search, FacilityRole.Rest);
        bool finiteEta = FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(actor, search,
            FacilityRole.Rest, out float eta);
        bool searched = FacilityCandidateScorer.TrySelectBestIncremental(actor, search,
            FacilityRole.Rest, context, out BuildableObject searchedTarget, out bool searchedPending);
        bool incremental = FacilityCandidateScorer.TrySelectBestIncremental(actor, null,
            FacilityRole.Rest, context, out BuildableObject incrementalTarget, out bool incrementalPending);
        bool predicate = FacilityCandidateScorer.TrySelectBestIncremental(actor, search,
            FacilityRole.Rest, context, building => building == targets[7],
            out BuildableObject predicateTarget, out bool predicatePending);
        bool legacy = FacilityCandidateScorer.SelectBest(actor, eligible, FacilityRole.Rest,
            search, context) != null;
        targets[6].SetDamaged(true);
        targets[7].SetDamaged(true);
        bool allBlocked = !FacilityCandidateScorer.HasImmediateCandidate(actor, search, FacilityRole.Rest)
            && !FacilityCandidateScorer.HasReachableQueueableCandidate(actor, search, FacilityRole.Rest)
            && !FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(actor, search, FacilityRole.Rest, out _)
            && !FacilityCandidateScorer.TrySelectBestIncremental(actor, search, FacilityRole.Rest,
                context, out _, out bool blockedPending) && !blockedPending;
        bool passed = immediate && queueable && finiteEta && searched && !searchedPending
            && incremental && !incrementalPending && predicate && !predicatePending
            && searchedTarget != null && incrementalTarget != null && predicateTarget == targets[7]
            && legacy && allBlocked;
        return new Newtonsoft.Json.Linq.JObject {
            ["passed"] = passed, ["targets"] = targets.Count, ["eligibleBeyondNearLimit"] = eligible.Count,
            ["immediate"] = immediate, ["queueable"] = queueable, ["finiteEta"] = finiteEta,
            ["etaSeconds"] = float.IsInfinity(eta) ? -1f : eta, ["searchedSelection"] = searched,
            ["incrementalSelection"] = incremental, ["additionalPredicate"] = predicate,
            ["legacyFilteredSelection"] = legacy, ["allBlockedRejected"] = allBlocked,
            ["scope"] = "Small authored-bed world with six closer damaged facilities and two usable alternatives. Public existence/ETA/both selection routes/predicate/all-invalid boundary; no300population or speed exception."
        };
    }

    public static void VerifyWorkScanRebuildForBatch()
    {
        if (!Application.isBatchMode || !DungeonPersistencePaths.IsIsolatedVerification)
            throw new InvalidOperationException("Work scan rebuild verification requires isolated batch mode.");
        UnityEngine.Localization.Settings.LocalizationSettings.InitializationOperation.WaitForCompletion();
        var previous = UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale;
        try
        {
            UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale =
                UnityEngine.Localization.Settings.LocalizationSettings.AvailableLocales.Locales
                    .Single(locale => locale.Identifier.Code == "ko");
            RunWorkFailureReasonCases();
            RunWorkScanRebuildCases();
            RunAutonomousDutyReturnCase();
            RunSuppressionResolutionCases();
        }
        finally { UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale = previous; }
    }

    private static void RunSuppressionResolutionCases()
    {
        var cases = new Newtonsoft.Json.Linq.JArray {
            RunResolvedSuppressionCase(resolveByOtherGuard: true),
            RunResolvedSuppressionCase(resolveByOtherGuard: false),
            RunIntruderSuppressionControl()
        };
        bool passed = cases.All(row => (bool)row["passed"]);
        Debug.Log("RESOLVED_SUPPRESSION_RESULT=" + new Newtonsoft.Json.Linq.JObject {
            ["passed"] = passed, ["cases"] = cases,
            ["scope"] = "Public priority commands and their real owner coroutine at attack-interval boundaries. Controlled deprivation status/commands; actual body-health writes and target release. No movement/combat completion or health outcome injected."
        }.ToString(Newtonsoft.Json.Formatting.None));
        if (!passed) throw new InvalidOperationException("Resolved suppression inflicted damage or retained its command.");
    }

    private static Newtonsoft.Json.Linq.JObject RunResolvedSuppressionCase(bool resolveByOtherGuard)
    {
        using PriorityScenarioWorld world = new();
        string kind = resolveByOtherGuard ? "other-guard" : "external-recovery";
        CharacterActor target = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        target.Identity.SetPersistentId("character:qa:resolved-suppression:" + kind);
        target.characterType = CharacterType.NPC;
        target.Identity.SetCharacterType(CharacterType.NPC);
        CharacterAiEditorTestDependencies.BodyHealthRuntime.ConfigureVitals(target, 100f, true);
        var bridge = target.GetComponent<CharacterActorRuntimeBridge>();
        var original = bridge.DeprivationRuntime;
        ICharacterDeprivationRuntime runtime = DispatchProxy.Create<ICharacterDeprivationRuntime, SuppressionStateProbe>();
        var probe = (SuppressionStateProbe)(object)runtime;
        probe.Active = true;
        probe.RemainingHits = 2;
        var property = typeof(CharacterActorRuntimeBridge).GetProperty(nameof(CharacterActorRuntimeBridge.DeprivationRuntime));
        property.SetValue(bridge, runtime);
        var actionSet = ScriptableObject.CreateInstance<AIWork>();
        var commands = new List<(AbilityWork Work, IEnumerator Routine)>();
        try
        {
            var first = StartGuard();
            bool firstApplied = first.Routine.MoveNext() && probe.Applied == 1 && probe.Active;
            bool resolved;
            if (resolveByOtherGuard)
            {
                var other = StartGuard();
                resolved = !other.Routine.MoveNext() && !probe.Active && !other.Work.HasPrioritySuppressTarget;
            }
            else
            {
                probe.Active = false;
                resolved = true;
            }
            float before = target.Stats.CurrentHealth;
            bool continued = first.Routine.MoveNext();
            float after = target.Stats.CurrentHealth;
            bool released = !first.Work.HasPrioritySuppressTarget && !first.Work.PriorityWorkTypeId.IsValid;
            bool passed = firstApplied && resolved && !continued && released && Mathf.Approximately(before, after)
                && !target.IsDead && probe.Applied == (resolveByOtherGuard ? 2 : 1);
            return new Newtonsoft.Json.Linq.JObject {
                ["passed"] = passed, ["kind"] = kind, ["firstApplied"] = firstApplied,
                ["resolved"] = resolved, ["continued"] = continued, ["released"] = released,
                ["healthBeforeResume"] = before, ["healthAfterResume"] = after,
                ["suppressionCommands"] = probe.Applied
            };

            (AbilityWork Work, IEnumerator Routine) StartGuard()
            {
                CharacterActor guard = world.CreateOwner("Owner_Slime", Vector2Int.zero);
                AbilityWork work = guard.GetAbility<AbilityWork>();
                if (!work.TrySetPrioritySuppressTarget(target, null, out string failure))
                    throw new InvalidOperationException("Suppression fixture command rejected: " + failure);
                guard.Brain.SetSelectedActionForDebug(new AIAction(actionSet, AIActionPlan.None));
                guard.Brain.SetDecisionPendingForDebug(false);
                var handler = (WorkCommandHandler)typeof(AbilityWork)
                    .GetProperty("CommandHandler", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(work);
                var command = (work, handler.SuppressPriorityTarget());
                commands.Add(command);
                return command;
            }
        }
        finally
        {
            foreach (var command in commands)
            {
                (command.Routine as IDisposable)?.Dispose();
                command.Work.ClearPriorityWorkTarget();
                command.Work.WorkerActor.Brain.StopCurrentActionForReplan("suppression-fixture-cleanup");
            }
            property.SetValue(bridge, original);
            Object.DestroyImmediate(actionSet);
        }
    }

    private static Newtonsoft.Json.Linq.JObject RunIntruderSuppressionControl()
    {
        using PriorityScenarioWorld world = new();
        CharacterActor guard = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        CharacterActor target = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        target.Identity.SetPersistentId("character:qa:resolved-suppression:intruder-control");
        target.characterType = CharacterType.Intruder;
        target.Identity.SetCharacterType(CharacterType.Intruder);
        CharacterAiEditorTestDependencies.BodyHealthRuntime.ConfigureVitals(target, 100f, true);
        AbilityWork work = guard.GetAbility<AbilityWork>();
        var actionSet = ScriptableObject.CreateInstance<AIWork>();
        IEnumerator routine = null;
        try
        {
            if (!work.TrySetPrioritySuppressTarget(target, null, out string failure))
                throw new InvalidOperationException("Intruder control command rejected: " + failure);
            guard.Brain.SetSelectedActionForDebug(new AIAction(actionSet, AIActionPlan.None));
            guard.Brain.SetDecisionPendingForDebug(false);
            var handler = (WorkCommandHandler)typeof(AbilityWork)
                .GetProperty("CommandHandler", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(work);
            routine = handler.SuppressPriorityTarget();
            float before = target.Stats.CurrentHealth;
            bool continued = routine.MoveNext();
            float after = target.Stats.CurrentHealth;
            return new Newtonsoft.Json.Linq.JObject {
                ["passed"] = continued && after < before && work.HasPrioritySuppressTarget && !target.IsDead,
                ["kind"] = "eligible-intruder", ["continued"] = continued,
                ["healthBefore"] = before, ["healthAfter"] = after
            };
        }
        finally
        {
            (routine as IDisposable)?.Dispose();
            work.ClearPriorityWorkTarget();
            guard.Brain.StopCurrentActionForReplan("suppression-fixture-cleanup");
            Object.DestroyImmediate(actionSet);
        }
    }

    public class SuppressionStateProbe : DispatchProxy
    {
        public bool Active;
        public int RemainingHits;
        public int Applied;
        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == nameof(ICharacterDeprivationQuery.IsSuppressible)) return Active;
            if (method.Name == nameof(ICharacterDeprivationCommand.ApplySuppression))
            {
                args[2] = false;
                if (!Active) return false;
                Applied++;
                Active = --RemainingHits > 0;
                args[2] = !Active;
                return true;
            }
            return method.Invoke(NoCharacterDeprivationBoundary.Instance, args);
        }
    }

    private static void RunAutonomousDutyReturnCase()
    {
        using PriorityScenarioWorld world = new();
        BuildableObject target = world.Place("R01_간이침대", new Vector2Int(2, 0));
        target.SetDamaged(true);
        var clock = new IncrementalWorkClock();
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero, gameClock: clock);
        AbilityWork work = actor.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair);
        foreach (var condition in new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST,
            CharacterCondition.SLEEP, CharacterCondition.FUN, CharacterCondition.EXCRETION, CharacterCondition.HYGIENE })
            actor.ChangesStat(condition, 100f - actor.stats[condition]);
        AIWork action = ScriptableObject.CreateInstance<AIWork>();
        try
        {
            actor.Brain.availableActions = new[] { new AIAction { actionset = action } };
            var giver = new WorkJobGiver();
            work.SetDutyState(AbilityWork.DutyState.OffDuty);
            clock.FrameCount += 600; // Advance the injected game clock by10seconds, beyond the authored minimum rest.
            bool recoveryReady = work.ShouldReturnToWork();
            bool gateReady = work.CaptureWorkStartDiagnostics().CanStartByDutyGate;
            float dutyPriority = CharacterAiRoutinePriority.GetPriority(actor, CharacterAiBranch.DutyWork, out _);
            bool automaticCandidate = Evaluate();
            bool automaticReturned = !work.IsOffDuty;

            // Counterfactual control: the existing owner admission command
            // must already permit the same recovered worker and real repair.
            work.SetDutyState(AbilityWork.DutyState.OffDuty);
            clock.FrameCount += 600;
            bool directAdmission = work.CanStartWorkAction();
            bool candidateAfterDirectAdmission = Evaluate();

            work.SetDutyState(AbilityWork.DutyState.OffDuty);
            bool minimumRestRejected = !Evaluate() && work.IsOffDuty;
            clock.FrameCount += 600;
            actor.ChangesStat(CharacterCondition.SLEEP, 20f - actor.stats[CharacterCondition.SLEEP]);
            bool unwellRejected = !Evaluate() && work.IsOffDuty;
            bool passed = recoveryReady && gateReady && dutyPriority > 0f
                && automaticCandidate && automaticReturned && directAdmission
                && candidateAfterDirectAdmission && minimumRestRejected && unwellRejected;
            Debug.Log("AUTONOMOUS_DUTY_RETURN_RESULT=" + new Newtonsoft.Json.Linq.JObject {
                ["passed"] = passed, ["recoveryReady"] = recoveryReady, ["gateReady"] = gateReady,
                ["dutyPriority"] = dutyPriority, ["automaticCandidate"] = automaticCandidate,
                ["automaticReturned"] = automaticReturned, ["directAdmission"] = directAdmission,
                ["candidateAfterDirectAdmission"] = candidateAfterDirectAdmission,
                ["minimumRestRejected"] = minimumRestRejected, ["unwellRejected"] = unwellRejected,
                ["scope"] = "Public routine priority and WorkJobGiver over a real authored repair. Existing injected clock/owner commands; no completion injected. Ready autonomous entry versus direct admission, minimum-rest and still-unwell controls."
            }.ToString(Newtonsoft.Json.Formatting.None));
            if (!passed) throw new InvalidOperationException("Recovered off-duty worker cannot autonomously enter existing work admission.");

            bool Evaluate()
            {
                for (int step = 0; step < 4; step++)
                {
                    clock.FrameCount++;
                    if (giver.TryEvaluate(actor, out _)) return true;
                }
                return false;
            }
        }
        finally { Object.DestroyImmediate(action); }
    }

    private static void RunWorkFailureReasonCases()
    {
        var cases = new List<object>();
        foreach (int count in new[] { 1, 3 })
        {
            using PriorityScenarioWorld world = new(count * 2 + 6);
            var targets = new List<BuildableObject>();
            for (int index = 0; index < count; index++)
                targets.Add(world.Place("R01_간이침대", new Vector2Int(index * 2 + 2, 0)));
            var clock = new IncrementalWorkClock();
            CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero,
                clock, new SingleCandidateWorkBudget());
            AbilityWork work = actor.GetAbility<AbilityWork>();
            SetOnly(work, BuiltInWorkTypeIds.Repair);
            while (work.FacilityCandidateCacheService.HasPendingIndexBuild
                && work.FacilityCandidateCacheService.AdvanceIndex(double.MaxValue) > 0) { }
            Require(!work.WorkPolicyRegistry.IsAvailable(BuiltInWorkTypeIds.Repair,
                    actor, targets[0], out string policyReason)
                && !string.IsNullOrWhiteSpace(policyReason), "Policy fixture did not reject undamaged targets.");
            WorkTargetCandidate synchronous = default;
            WorkTargetCandidate incremental = default;
            Require(!work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair,
                    world.Grid.SearchPath(actor.GetNowXY()), out _)
                && work.TryGetLastRejectedWorkCandidate(out synchronous)
                && synchronous.FailureKind == AIActionFailureKind.ResourceUnavailable,
                "Synchronous policy rejection was not available as the reference behavior.");
            Require(!Resolve(out _) && work.TryGetLastRejectedWorkCandidate(out incremental)
                && incremental.FailureKind == synchronous.FailureKind
                && targets.Contains(WorkTargetCandidateRuntimeAdapter.ResolveBuilding(incremental))
                && incremental.FailureReason.Contains(policyReason),
                "Incremental scan lost the first policy rejection; candidates=" + count
                    + "; actual=" + work.LastRejectedWorkCandidate.FailureKind
                    + "/" + work.LastRejectedWorkCandidate.FailureReason);

            BuildableObject occupied = targets[count - 1];
            occupied.SetDamaged(true);
            CharacterActor blocker = world.CreateOwner("Owner_Slime", new Vector2Int(count * 2 + 3, 0));
            var workable = (IWorkableFacility)occupied;
            IEnumerator allocation = workable.AllocateWorker(blocker.BuildingVisitor);
            try
            {
                allocation?.MoveNext();
                work.FacilityCandidateCacheService.MarkDynamicStateDirty();
                Require(!Resolve(out _) && work.TryGetLastRejectedWorkCandidate(out var busy)
                    && busy.FailureKind == AIActionFailureKind.DestinationOccupied
                    && WorkTargetCandidateRuntimeAdapter.ResolveBuilding(busy) == occupied,
                    "First-failure retention replaced a more relevant occupied-target failure.");
            }
            finally
            {
                workable.DeallocateWorker(blocker.BuildingVisitor);
                (allocation as IDisposable)?.Dispose();
            }
            work.FacilityCandidateCacheService.MarkDynamicStateDirty();
            Require(Resolve(out var available)
                && WorkTargetCandidateRuntimeAdapter.ResolveBuilding(available) == occupied
                && work.TryAssignWork(BuiltInWorkTypeIds.Repair, null) && work.assignedShop == occupied
                && !work.TryGetLastRejectedWorkCandidate(out _),
                "A recorded policy rejection hid newly available work or remained after success.");
            cases.Add(new { count, policyReason, synchronousFailure = synchronous.FailureKind.ToString(),
                incrementalFailure = incremental.FailureKind.ToString(), higherFailureRetained = true,
                assignmentAfterAvailabilityChanged = true });

            bool Resolve(out WorkTargetCandidate result)
            {
                for (int step = 0; step <= count; step++)
                {
                    clock.FrameCount++;
                    bool found = work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair, null, out result);
                    if (found || result.FailureKind != AIActionFailureKind.FacilityCandidateDeferred) return found;
                }
                throw new InvalidOperationException("Policy fixture did not finish its bounded candidate scan.");
            }
        }
        Debug.Log("WORK_SCAN_FAILURE_RESULT=" + Newtonsoft.Json.JsonConvert.SerializeObject(new {
            passed = true, cases,
            scope = "Public policy failure propagation, occupied-target priority and live assignment; existing Editor provider, not physical fuel transaction verification."
        }));

        static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }
    }

    private static void RunWorkScanRebuildCases()
    {
        var steps = new List<int>();
        foreach (int count in new[] { 3, 7 })
        {
            using PriorityScenarioWorld world = new(count * 2 + 4);
            for (int index = 0; index < count; index++)
                world.Place("R01_간이침대", new Vector2Int(index * 2 + 2, 0));
            var clock = new IncrementalWorkClock();
            CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero,
                clock, new SingleCandidateWorkBudget());
            AbilityWork work = actor.GetAbility<AbilityWork>();
            SetOnly(work, BuiltInWorkTypeIds.Repair);
            CompleteIndex(work);
            var host = new GameObject("unrelated-registry-entry");
            host.SetActive(false);
            BuildableObject unrelated = host.AddComponent<BuildableObject>();
            try
            {
                clock.FrameCount++;
                bool found = work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair, null, out var result);
                int advances = 1;
                while (!found && result.FailureKind == AIActionFailureKind.FacilityCandidateDeferred
                    && advances <= count)
                {
                    if (advances % 2 == 1) actor.WorldRegistry.RegisterBuilding(unrelated);
                    else actor.WorldRegistry.UnregisterBuilding(unrelated);
                    Require(work.FacilityCandidateCacheService.HasPendingIndexBuild,
                        "Registry fixture did not invalidate the candidate index.");
                    clock.FrameCount++;
                    found = work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair, null, out result);
                    Require(!work.FacilityCandidateCacheService.HasPendingIndexBuild,
                        "Required work query did not finish the shared replacement index.");
                    advances++;
                }
                Require(!found && !result.IsValid
                    && result.FailureKind != AIActionFailureKind.FacilityCandidateDeferred
                    && advances <= count,
                    "Unchanged candidate scan restarted after unrelated registry rebuilds; candidates="
                        + count + "; advances=" + advances + "; result=" + result.FailureKind);
                steps.Add(advances);
            }
            finally
            {
                actor.WorldRegistry.UnregisterBuilding(unrelated);
                Object.DestroyImmediate(host);
            }
        }
        using (PriorityScenarioWorld world = new())
        {
            BuildableObject first = world.Place("R01_간이침대", new Vector2Int(2, 0));
            world.Place("R01_간이침대", new Vector2Int(6, 0));
            BuildableObject replacement = world.Place("R01_간이침대", new Vector2Int(10, 0));
            first.SetDamaged(true);
            replacement.SetDamaged(true);
            var clock = new IncrementalWorkClock();
            CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero,
                clock, new SingleCandidateWorkBudget());
            AbilityWork work = actor.GetAbility<AbilityWork>();
            SetOnly(work, BuiltInWorkTypeIds.Repair);
            actor.WorldRegistry.UnregisterBuilding(replacement);
            CompleteIndex(work);
            clock.FrameCount++;
            Require(work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair, null, out var initial)
                && WorkTargetCandidateRuntimeAdapter.ResolveBuilding(initial) == first,
                "Replacement fixture did not retain its initial repair winner.");
            actor.WorldRegistry.UnregisterBuilding(first);
            actor.WorldRegistry.RegisterBuilding(replacement);
            CompleteIndex(work);
            WorkTargetCandidate current = default;
            bool found = false;
            for (int step = 0; step < 3 && !found; step++)
            {
                clock.FrameCount++;
                found = work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair, null, out current);
            }
            Require(found && WorkTargetCandidateRuntimeAdapter.ResolveBuilding(current) == replacement
                && work.TryAssignWork(BuiltInWorkTypeIds.Repair, null) && work.assignedShop == replacement,
                "Changed candidates retained an unregistered winner after a same-count replacement.");
        }
        string existing = RunWorkScanProgressForBatch();
        Debug.Log("WORK_SCAN_REBUILD_RESULT=" + Newtonsoft.Json.JsonConvert.SerializeObject(new {
            passed = true, unchangedCandidateSteps = steps, requiredIndexCompletedOnQuery = true,
            sameCountReplacementAssigned = true, existingDynamicChecks = existing
        }));

        static void CompleteIndex(AbilityWork work)
        {
            IFacilityCandidateCache cache = work.FacilityCandidateCacheService;
            while (cache.HasPendingIndexBuild && cache.AdvanceIndex(double.MaxValue) > 0) { }
        }
        static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }
    }

    public static string RunWorkScanProgressForBatch()
    {
        var emptyPassSteps = new List<int>();
        foreach (int count in new[] { 3, 7 })
        {
            using PriorityScenarioWorld world = new(count * 2 + 4);
            var targets = new List<BuildableObject>();
            for (int index = 0; index < count; index++)
                targets.Add(world.Place("R01_간이침대", new Vector2Int(index * 2 + 2, 0)));
            var clock = new IncrementalWorkClock();
            CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero,
                clock, new SingleCandidateWorkBudget());
            AbilityWork work = actor.GetAbility<AbilityWork>();
            SetOnly(work, BuiltInWorkTypeIds.Repair);
            CompleteIndex(work);
            int steps = Resolve(work, clock, count + 1, out WorkTargetCandidate empty);
            Require(!empty.IsValid, "An empty repair scan invented work.");
            emptyPassSteps.Add(steps);

            // A completed negative result must not hide newly available work.
            targets[0].SetDamaged(true);
            Resolve(work, clock, count + 1, out WorkTargetCandidate available);
            Require(WorkTargetCandidateRuntimeAdapter.ResolveBuilding(available) == targets[0]
                && work.TryAssignWork(BuiltInWorkTypeIds.Repair, null)
                && work.assignedShop == targets[0], "A completed empty scan hid newly available repair work.");
        }
        using (PriorityScenarioWorld world = new())
        {
            BuildableObject first = world.Place("R01_간이침대", new Vector2Int(2, 0));
            BuildableObject second = world.Place("R01_간이침대", new Vector2Int(6, 0));
            world.Place("R01_간이침대", new Vector2Int(10, 0));
            first.SetDamaged(true);
            var clock = new IncrementalWorkClock();
            CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero,
                clock, new SingleCandidateWorkBudget());
            AbilityWork work = actor.GetAbility<AbilityWork>();
            SetOnly(work, BuiltInWorkTypeIds.Repair);
            CompleteIndex(work);
            Resolve(work, clock, 4, out WorkTargetCandidate before);
            Require(WorkTargetCandidateRuntimeAdapter.ResolveBuilding(before) == first,
                "Retained-winner fixture did not select the initial repair.");
            first.SetDamaged(false);
            second.SetDamaged(true);
            Resolve(work, clock, 4, out WorkTargetCandidate after);
            Require(WorkTargetCandidateRuntimeAdapter.ResolveBuilding(after) == second,
                "Dynamic continuation retained an ineligible winner.");
            Require(work.TryAssignWork(BuiltInWorkTypeIds.Repair, null)
                && work.assignedShop == second, "Current repair eligibility was not used by assignment.");
        }
        using (PriorityScenarioWorld world = new())
        {
            world.Place("R01_간이침대", new Vector2Int(2, 0));
            world.Place("R01_간이침대", new Vector2Int(6, 0));
            var clock = new IncrementalWorkClock();
            CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero,
                clock, new SingleCandidateWorkBudget());
            AbilityWork work = actor.GetAbility<AbilityWork>();
            SetOnly(work, BuiltInWorkTypeIds.Repair);
            CompleteIndex(work);
            clock.FrameCount++;
            Require(!work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair, null,
                out WorkTargetCandidate pending)
                && pending.FailureKind == AIActionFailureKind.FacilityCandidateDeferred,
                "Membership fixture did not leave an unfinished scan.");
            BuildableObject added = world.Place("R01_간이침대", new Vector2Int(10, 0));
            added.SetDamaged(true);
            CompleteIndex(work);
            Resolve(work, clock, 4, out WorkTargetCandidate changed);
            Require(WorkTargetCandidateRuntimeAdapter.ResolveBuilding(changed) == added,
                "Candidate membership change did not restart the work scan.");
        }
        return "WORK_SCAN_PROGRESS=PASS; empty3/7Steps=" + string.Join("/", emptyPassSteps)
            + "; new work, invalid retained winner, real assignment, changed membership; one-candidate slices";

        static void CompleteIndex(AbilityWork work)
        {
            IFacilityCandidateCache cache = work.FacilityCandidateCacheService;
            while (cache.HasPendingIndexBuild && cache.AdvanceIndex(double.MaxValue) > 0) { }
        }
        static int Resolve(AbilityWork work, IncrementalWorkClock clock, int limit,
            out WorkTargetCandidate result)
        {
            result = default;
            for (int step = 1; step <= limit; step++)
            {
                clock.FrameCount++;
                work.FacilityCandidateCacheService.MarkDynamicStateDirty();
                bool found = work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair, null, out result);
                if (found || result.FailureKind != AIActionFailureKind.FacilityCandidateDeferred)
                    return step;
            }
            throw new InvalidOperationException("Work scan could not finish while only dynamic state changed.");
        }
        static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }
    }

    private sealed class IncrementalWorkClock : IGameClock
    {
        public float DeltaTime => 1f / 60f;
        public float Time => FrameCount * DeltaTime;
        public int FrameCount { get; set; }
        public bool IsPaused => false;
    }

    private sealed class SingleCandidateWorkBudget : IDynamicFrameWorkBudget
    {
        public void SetBacklog(DynamicFrameWorkDomain domain, int count) { }
        public bool CanStart(DynamicFrameWorkDomain domain, bool urgent = false) => true;
        public double GetSliceMilliseconds(DynamicFrameWorkDomain domain,
            double minimumMilliseconds, double maximumMilliseconds, bool urgent = false) => 0;
        public void ReportConsumed(DynamicFrameWorkDomain domain, double elapsedMilliseconds) { }
        public DynamicFrameWorkSnapshot GetSnapshot() => default;
    }

    public static string RunOwnerActionCompositionForBatch()
    {
        if (!VerifyOwnerActionConfigurationPreservesAuthoredVariants())
        {
            throw new InvalidOperationException(
                "Owner action configuration discarded or misordered an authored variant.");
        }

        return "OWNER_ACTION_COMPOSITION=PASS";
    }

    public static string RunWorkerAllocationLifetimeForArchitectureBatch()
    {
        using PriorityScenarioWorld world = new();
        BuildableObject target = world.Place("R01_간이침대", new Vector2Int(2, 0));
        target.SetDamaged(true);
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        IBuildingVisitorPort liveVisitor = actor.BuildingVisitor;
        BuildingVisitorSnapshot originalVisitor = liveVisitor.VisitorSnapshot;
        if (liveVisitor.IsRuntimeActive != originalVisitor.IsRuntimeActive
            || liveVisitor.CanMove != originalVisitor.CanMove || liveVisitor.Position != originalVisitor.Position)
            throw new InvalidOperationException("Worker visitor basic reads differ from the detailed snapshot.");
        if (target is not IWorkableFacility facility
            || target is not IAllocatedWorkerOccupancyQuery occupancy)
            throw new InvalidOperationException("Worker allocation fixture requires a real workable facility.");
        IBuildingVisitorPort visitor = DispatchProxy.Create<IBuildingVisitorPort, WorkerApproachVisitor>();
        var probe = (WorkerApproachVisitor)(object)visitor;
        probe.Actor = actor;
        probe.Target = actor.BuildingVisitor;
        bool current = true;
        if (!facility.TryAllocateWorker(visitor, null, () => current,
                out IBuildingWorkerAllocation cancelled, out string failure))
            throw new InvalidOperationException("Worker admission failed: " + failure);
        IEnumerator approach = cancelled.Approach();
        if (!occupancy.HasAllocatedWorker || !approach.MoveNext()
            || approach.Current is not IEnumerator movement)
            throw new InvalidOperationException("Worker approach did not retain its admitted owner.");
        DrainControlledWorkerApproach(movement);
        current = false;
        if (approach.MoveNext() || occupancy.HasAllocatedWorker || probe.PoseBegins != 0)
            throw new InvalidOperationException("Cancelled worker approach acquired a pose or retained capacity.");

        current = true;
        if (!facility.TryAllocateWorker(visitor, null, () => current, out var replacement, out failure))
            throw new InvalidOperationException("Worker retry admission failed: " + failure);
        DrainControlledWorkerApproach(replacement.Approach());
        if (!replacement.IsReady || !occupancy.HasAllocatedWorker || probe.PoseBegins != 1)
            throw new InvalidOperationException("Worker retry did not finish the actual facility admission.");
        int poseEnds = probe.PoseEnds;
        cancelled.Dispose();
        if (!replacement.IsReady || !occupancy.HasAllocatedWorker || probe.PoseEnds != poseEnds
            || facility.TryAllocateWorker(visitor, null, () => current, out _, out _))
            throw new InvalidOperationException("A stale worker handle released/replaced the new admission.");
        current = false;
        replacement.Dispose();
        replacement.Dispose();
        if (occupancy.HasAllocatedWorker || probe.PoseEnds != poseEnds + 1
            || actor.transform.position != probe.LastApproachPosition)
            throw new InvalidOperationException("Worker grant release was not idempotent.");
        Vector3 originalPosition = liveVisitor.Position;
        liveVisitor.SetWorldPosition(originalPosition + new Vector3(0.05f, 0f, 0f));
        if (liveVisitor.Position != actor.transform.position || liveVisitor.Position == originalPosition)
            throw new InvalidOperationException("Worker visitor position did not observe the current transform.");
        liveVisitor.SetWorldPosition(originalPosition);
        Object.DestroyImmediate(actor.GetAbility<AbilityMove>());
        if (liveVisitor.CanMove)
            throw new InvalidOperationException("Stationary worker visitor retained movement capability.");
        current = true;
        if (!facility.TryAllocateWorker(visitor, null, () => current, out var stationary, out failure))
            throw new InvalidOperationException("Stationary worker admission failed: " + failure);
        int stationaryPoseBegins = probe.PoseBegins;
        DrainControlledWorkerApproach(stationary.Approach());
        if (!stationary.IsReady || probe.PoseBegins != stationaryPoseBegins)
            throw new InvalidOperationException("Stationary worker acquired a movement pose or failed admission.");
        stationary.Dispose();
        actor.gameObject.SetActive(false);
        if (liveVisitor.IsRuntimeActive)
            throw new InvalidOperationException("Inactive worker visitor remained active.");
        actor.gameObject.SetActive(true);
        if (!liveVisitor.IsRuntimeActive)
            throw new InvalidOperationException("Reactivated worker visitor remained inactive.");
        return "worker-allocation=PASS; native facility/actor/pose/registry; controlled movement; cancel/retry/stale-dispose/stationary/live-basic-reads; natural AI/whole-world restore=not-covered";
    }

    private static void DrainControlledWorkerApproach(IEnumerator routine)
    {
        var stack = new Stack<IEnumerator>();
        stack.Push(routine);
        try
        {
            while (stack.Count != 0)
            {
                IEnumerator current = stack.Peek();
                if (!current.MoveNext())
                {
                    (current as IDisposable)?.Dispose();
                    stack.Pop();
                }
                else if (current.Current is IEnumerator child)
                    stack.Push(child);
                else
                    throw new InvalidOperationException("Controlled worker fixture unexpectedly requires frame time.");
            }
        }
        finally
        {
            while (stack.Count != 0)
                (stack.Pop() as IDisposable)?.Dispose();
        }
    }

    public class WorkerApproachVisitor : DispatchProxy
    {
        public CharacterActor Actor;
        public IBuildingVisitorPort Target;
        public int PoseBegins;
        public int PoseEnds;
        public Vector3 LastApproachPosition;

        protected override object Invoke(MethodInfo method, object[] arguments)
        {
            if (method.Name == nameof(IBuildingVisitorPort.MoveToWithResult))
                return MoveThenComplete((Vector3)arguments[0], (float)arguments[1], (Action<string>)arguments[3]);
            if (method.Name == nameof(IBuildingVisitorPort.BeginWorkerPose)) PoseBegins++;
            if (method.Name == nameof(IBuildingVisitorPort.EndWorkerPose)) PoseEnds++;
            try { return method.Invoke(Target, arguments); }
            catch (TargetInvocationException error) when (error.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }

        private IEnumerator MoveThenComplete(Vector3 position, float speed, Action<string> completed)
        {
            if (speed == 1f) LastApproachPosition = position;
            Actor.transform.position = position;
            completed(string.Empty);
            yield break;
        }
    }

    [MenuItem("DungeonStory/Debug/AI/Run Priority Corner Case Scenarios")]
    public static void RunFromMenu()
    {
        bool success = RunAll(true);
        if (!success)
        {
            Debug.LogError("Character AI priority corner case scenarios failed.");
        }
    }

    public static void RunNearestPriorityProbeForBatch()
    {
        string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NEAREST_PRIORITY_OUTPUT");
        if (string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException("Nearest priority probe output is required.");
        using PriorityScenarioWorld world = new(680);
        var registry = CharacterAiEditorTestDependencies.WorldRegistry;
        var buildings = new List<BuildableObject>();
        for (int i = 0; i < 128; i++)
        {
            BuildableObject building = world.Place("R01_간이침대", new Vector2Int(20 + i * 5, 0));
            registry.RegisterBuilding(building);
            buildings.Add(building);
            if (i < 8)
                building.gameObject.AddComponent<RuntimeWorkCapabilityMarker>()
                    .Add("qa:nearest-fire-work:" + i, BuiltInWorkTypeIds.ThreatMitigation);
        }
        var cache = new FacilityCandidateCacheStore(registry, frameWorkBudget: null);
        cache.ConfigureDeterministicQueriesForDiagnostics(true);
        if (!cache.TryGetNearestCandidates(world.Grid, FacilityRole.Rest, Vector2Int.zero,
                6, double.MaxValue, out var primed) || primed.Count != 6
            || cache.GetCandidates(world.Grid, FacilityRole.Rest).Count != 128)
            throw new InvalidOperationException("Nearest priority probe did not index128 actual beds.");
        Vector2Int[] expected = primed.Select(building => building.centerPos).ToArray();
        if (!FacilityWorkTypeMap.TryGetLegacyType(BuiltInWorkTypeIds.ThreatMitigation, out var workType))
            throw new InvalidOperationException("Threat mitigation work type mapping missing.");
        long scansBefore = cache.NearestScansCreated;
        long candidatesBefore = cache.NearestCandidatesScanned;
        int reused = 0;
        var timings = new List<double>();
        var observations = new List<object>();
        for (int i = 0; i < 8; i++)
        {
            int version = cache.CandidateIndexVersion;
            cache.PrioritizeRuntimeWorkCandidate(buildings[i], BuiltInWorkTypeIds.ThreatMitigation);
            if (cache.CandidateIndexVersion == version
                || cache.GetWorkCandidates(world.Grid, workType).FirstOrDefault() != buildings[i])
                throw new InvalidOperationException("Runtime work priority was not published.");
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            bool complete = cache.TryGetNearestCandidates(world.Grid, FacilityRole.Rest, Vector2Int.zero,
                6, double.MaxValue, out var result);
            double milliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started)
                * 1000d / System.Diagnostics.Stopwatch.Frequency;
            if (!complete || !result.Select(building => building.centerPos).SequenceEqual(expected))
                throw new InvalidOperationException("Unrelated work priority changed rest candidates.");
            bool same = ReferenceEquals(primed, result);
            if (same) reused++;
            timings.Add(milliseconds); observations.Add(new { i, milliseconds, reused = same });
        }
        long priorityScans = cache.NearestScansCreated - scansBefore;
        long priorityCandidates = cache.NearestCandidatesScanned - candidatesBefore;
        cache.Clear();
        if (!cache.TryGetNearestCandidates(world.Grid, FacilityRole.Rest, Vector2Int.zero,
                6, double.MaxValue, out var cleared) || ReferenceEquals(primed, cleared)
            || !cleared.Select(building => building.centerPos).SequenceEqual(expected))
            throw new InvalidOperationException("Explicit Clear did not rebuild correct rest candidates.");
        BuildableObject added = world.Place("R01_간이침대", new Vector2Int(2, 0));
        registry.RegisterBuilding(added);
        if (!cache.TryGetNearestCandidates(world.Grid, FacilityRole.Rest, Vector2Int.zero,
                6, double.MaxValue, out var changed) || ReferenceEquals(cleared, changed)
            || !changed.Contains(added))
            throw new InvalidOperationException("Building registration did not invalidate nearest candidates.");
        timings.Sort();
        System.IO.Directory.CreateDirectory(output);
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "nearest-work-priority.json"),
            Newtonsoft.Json.JsonConvert.SerializeObject(new {
                functionalValuesPassed = true, actualBeds = 128, priorityChanges = 8,
                reused, priorityScans, priorityCandidates,
                medianMilliseconds = (timings[3] + timings[4]) / 2,
                observations, clearInvalidation = true, buildingAddInvalidation = true,
                scope = "Paused actual authored beds and runtime work markers, same role/origin and eight producer-API updates. Work priority and structural invalidations verified. Records reuse separately from functional equality; no whole-frame/FPS/restore claim."
            }, Newtonsoft.Json.Formatting.Indented));
        Debug.Log("NEAREST_WORK_PRIORITY_PROBE=OBSERVED; functionalValues=PASS; reused=" + reused
            + "; priorityScans=" + priorityScans + "; priorityCandidates=" + priorityCandidates);
    }

    public static void RunWorkSelectionForBatch()
    {
        List<string> errors = new List<string>();
        RunScenario("Off priority excludes urgent automatic work", VerifyOffPriorityExcludesUrgentAutomaticWork, errors);
        RunScenario("Direct command bypasses Off through assignment", VerifyDirectCommandBypassesOffThroughAssignment, errors);
        RunScenario("Priority level beats lower urgent work", VerifyPriorityLevelBeatsLowerUrgentWork, errors);
        RunScenario("Occupied work target is classified", VerifyOccupiedWorkTargetFailureClassification, errors);
        RunScenario("Routine need recovery resumes the eligible assigned target", VerifyRoutineNeedResumeKeepsTarget, errors);
        RunScenario("Equivalent work keeps the nearest target", VerifyNearestEquivalentWorkTargetWins, errors);
        RunScenario("Dedicated bounded scan starts nearby", VerifyDedicatedScanStartsNearby, errors);
        VerifyDedicatedWorkCandidateSource();
        if (errors.Count > 0)
            throw new InvalidOperationException("Work selection regression: " + string.Join("; ", errors));
        Debug.Log("WORK_SELECTION_PRIORITY_BOUNDARIES=PASS; Off/mixed priorities/direct order/occupied target");
    }

    private static void VerifyDedicatedWorkCandidateSource()
    {
        WorkPriorityProfile priorities = new();
        foreach (WorkTypeDefinition definition in WorkTypeCatalog.All)
            priorities.SetPriority(definition.WorkTypeId, WorkPriorityLevel.Off);
        if (WorkTargetEvaluator.ResolveCandidateSourceType(priorities, FacilityWorkType.None) != FacilityWorkType.None)
            throw new InvalidOperationException("All-Off priorities changed the generic candidate source.");
        priorities.SetPriority(BuiltInWorkTypeIds.Craft, WorkPriorityLevel.Priority1);
        if (WorkTargetEvaluator.ResolveCandidateSourceType(priorities, FacilityWorkType.None) != FacilityWorkType.Craft
            || WorkTargetEvaluator.ResolveCandidateSourceType(priorities, FacilityWorkType.Repair) != FacilityWorkType.Repair)
            throw new InvalidOperationException("Dedicated work did not use its source or changed an explicit request.");
        priorities.SetPriority(BuiltInWorkTypeIds.Refuel, WorkPriorityLevel.Priority2);
        if (WorkTargetEvaluator.ResolveCandidateSourceType(priorities, FacilityWorkType.None) != FacilityWorkType.None)
            throw new InvalidOperationException("Mixed priorities lost the generic candidate source.");
        priorities.SetPriority(BuiltInWorkTypeIds.Craft, WorkPriorityLevel.Off);
        if (WorkTargetEvaluator.ResolveCandidateSourceType(priorities, FacilityWorkType.None) != FacilityWorkType.Refuel)
            throw new InvalidOperationException("Changed priorities reused the previous dedicated source.");
        Debug.Log("WORK_DEDICATED_CANDIDATE_SOURCE=PASS; single/mixed/Off/explicit request/current priority");
    }

    public static bool RunAll(bool logSuccess)
    {
        List<string> errors = new List<string>();

        RunScenario("AI action score edge cases", VerifyActionScoreEdgeCases, errors);
        RunScenario(
            "Owner action configuration preserves authored variants",
            VerifyOwnerActionConfigurationPreservesAuthoredVariants,
            errors);
        RunScenario("AI action plan invariants", VerifyActionPlanInvariants, errors);
        RunScenario("Running AI action execution is idempotent", VerifyRunningActionExecutionIsIdempotent, errors);
        RunScenario("AI Execute exception terminates the expected action", VerifyExecutionExceptionTerminatesExpectedAction, errors);
        RunScenario("Lifecycle transition releases action ownership", VerifyLifecycleTransitionReleasesActionOwnership, errors);
        RunScenario("Orphan Work action is recovered at coroutine boundary", VerifyOrphanWorkActionRecovery, errors);
        RunScenario("Multi-frame self-care actions retain lifecycle ownership", VerifySelfCareActionLifecycleContracts, errors);
        RunScenario("Workforce replans preserve running non-work actions", VerifyWorkforceReplanPreservesRunningNonWorkAction, errors);
        RunScenario("Destroyed committed destination reports exact execution failure", VerifyDestroyedCommittedDestinationFailure, errors);
        RunScenario("Repeated execution failures survive action restart diagnostics", VerifyRepeatedFailureDiagnosticsAcrossRestarts, errors);
        RunScenario("Facility destruction aborts an in-flight interaction", VerifyFacilityDestructionAbortsInFlightInteraction, errors);
        RunScenario("Action replacement aborts only the obsolete interaction", VerifyActionReplacementAbortsOnlyObsoleteInteraction, errors);
        RunScenario("Candidate commit reuses decision evaluation", VerifyCandidateCommitReusesDecisionEvaluation, errors);
        RunScenario("AI selects next action after failed high-score destination", VerifyBrainSelectsNextActionAfterDestinationFailure, errors);
        RunScenario("AI tie keeps action order", VerifyBrainTieKeepsActionOrder, errors);
        RunScenario("Off priority excludes urgent automatic work", VerifyOffPriorityExcludesUrgentAutomaticWork, errors);
        RunScenario("Direct command bypasses Off through assignment", VerifyDirectCommandBypassesOffThroughAssignment, errors);
        RunScenario("Requested work type does not substitute", VerifyRequestedWorkTypeDoesNotSubstitute, errors);
        RunScenario("Unrelated work query preserves priority command", VerifyUnrelatedWorkQueryPreservesPriorityCommand, errors);
        RunScenario("Occupied priority target waits and resumes", VerifyOccupiedPriorityTargetWaitsAndResumes, errors);
        RunScenario("Invalid priority target clears and resumes automatic work", VerifyInvalidPriorityTargetClearsAndResumesAutomaticWork, errors);
        RunScenario("Nearest equivalent work target wins", VerifyNearestEquivalentWorkTargetWins, errors);
        RunScenario("Priority level beats lower urgent work", VerifyPriorityLevelBeatsLowerUrgentWork, errors);
        RunScenario("Combined priority profile edges", VerifyCombinedPriorityProfileEdges, errors);
        RunScenario("AI personality modifies action score", VerifyPersonalityModifierAffectsActionScore, errors);
        RunScenario("Occupied work target is classified", VerifyOccupiedWorkTargetFailureClassification, errors);
        RunScenario("Work and wait scores prefer real work", VerifyWorkAndWaitScoresPreferRealWork, errors);
        RunScenario("No work target uses explicit wait", VerifyNoWorkTargetUsesExplicitWait, errors);
        RunScenario("Thirst outranks work and social wait", VerifyThirstOutranksWorkAndSocialWait, errors);
        RunScenario("Emergency thirst is routed and can fall through", VerifyEmergencyThirstRouting, errors);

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
            Debug.Log("Character AI priority corner case scenarios passed.");
        }

        return true;
    }

    public static bool RunPriorityRetentionRegression(bool logSuccess)
    {
        List<string> errors = new List<string>();
        RunScenario(
            "Unrelated work query preserves priority command",
            VerifyUnrelatedWorkQueryPreservesPriorityCommand,
            errors);
        RunScenario(
            "Occupied priority target waits and resumes",
            VerifyOccupiedPriorityTargetWaitsAndResumes,
            errors);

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
            Debug.Log("Priority command retention scenarios passed.");
        }
        return true;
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

    private static bool VerifyActionPlanInvariants()
    {
        GameObject targetObject = new GameObject("AI Action Plan Target");
        try
        {
            BuildableObject target = targetObject.AddComponent<BuildableObject>();
            Queue<GridMoveStep> sourcePath = new Queue<GridMoveStep>();
            sourcePath.Enqueue(new GridMoveStep(
                Vector2Int.zero,
                Vector2Int.right,
                null,
                null,
                GridMoveType.Walk));

            AIActionPlan movePlan = AIActionPlan.MoveTo(target, sourcePath);
            sourcePath.Clear();

            bool emptyMoveRejected = false;
            try
            {
                AIActionPlan.MoveTo(target, Array.Empty<GridMoveStep>());
            }
            catch (ArgumentException)
            {
                emptyMoveRejected = true;
            }

            bool missingDestinationRejected = false;
            try
            {
                AIActionPlan.AtDestination(null);
            }
            catch (ArgumentException)
            {
                missingDestinationRejected = true;
            }

            return movePlan.Kind == AIActionPlanKind.MovePath
                && movePlan.Destination == target
                && movePlan.PathSteps.Count == 1
                && movePlan.PathSteps is not IList<GridMoveStep>
                && emptyMoveRejected
                && missingDestinationRejected
                && !typeof(AIAction).GetProperty(nameof(AIAction.destination)).CanWrite
                && !typeof(AIAction).GetProperty(nameof(AIAction.pathSteps)).CanWrite
                && !typeof(AIAction).GetProperty(nameof(AIAction.planKind)).CanWrite;
        }
        finally
        {
            Object.DestroyImmediate(targetObject);
        }
    }

    private static bool VerifyOwnerActionConfigurationPreservesAuthoredVariants()
    {
        ICharacterAiActionAssetCatalog catalog =
            new ResourceCharacterAiActionAssetCatalog(
                new ResourceGameContentCatalog(
                    new UnityGameContentRootLoader()));
        IGameClock clock = CharacterAiEditorTestDependencies.GameClock;
        AIWork alternativeWork = ScriptableObject.CreateInstance<AIWork>();
        AIWait additionalWait = ScriptableObject.CreateInstance<AIWait>();
        AIExitDungeon disallowedExit =
            ScriptableObject.CreateInstance<AIExitDungeon>();
        AIAction configuredWork = new AIAction { actionset = alternativeWork };
        AIAction configuredWait = new AIAction { actionset = additionalWait };
        AIAction configuredExit = new AIAction { actionset = disallowedExit };

        try
        {
            AIAction[] configured =
            {
                configuredWork,
                null,
                configuredWait,
                configuredWork,
                configuredExit
            };
            AIAction[] actions = AIBrainActionConfiguration.ConfigureOwner(
                configured,
                catalog,
                clock);

            AIActionSet baselineWork =
                catalog.GetRequiredAction<AIWork>(CharacterAiBranch.Work);
            AIActionSet baselineWait =
                catalog.GetRequiredAction<AIWait>(CharacterAiBranch.Wait);
            int facilityMealIndex = Array.FindIndex(actions, action =>
                action?.actionset?.Branch == CharacterAiBranch.Eat
                && action.actionset is not AIPrimitiveSurvivalAction);
            int primitiveMealIndex = Array.FindIndex(actions, action =>
                action?.actionset is AIPrimitiveFieldMeal);
            FieldInfo clockField = typeof(AIAction).GetField(
                "gameClock",
                BindingFlags.Instance | BindingFlags.NonPublic);

            return actions.Length == 18
                && actions.Count(action => ReferenceEquals(
                    action,
                    configuredWork)) == 1
                && actions.Count(action => ReferenceEquals(
                    action,
                    configuredWait)) == 1
                && actions.Count(action => ReferenceEquals(
                    action?.actionset,
                    alternativeWork)) == 1
                && actions.Count(action => ReferenceEquals(
                    action?.actionset,
                    additionalWait)) == 1
                && actions.Any(action => ReferenceEquals(
                    action?.actionset,
                    baselineWork))
                && actions.Any(action => ReferenceEquals(
                    action?.actionset,
                    baselineWait))
                && actions.All(action =>
                    action?.actionset?.Branch
                        != CharacterAiBranch.ExitDungeon)
                && facilityMealIndex >= 0
                && primitiveMealIndex > facilityMealIndex
                && ReferenceEquals(
                    clockField?.GetValue(configuredWork),
                    clock)
                && ReferenceEquals(
                    clockField?.GetValue(configuredWait),
                    clock);
        }
        finally
        {
            Object.DestroyImmediate(alternativeWork);
            Object.DestroyImmediate(additionalWait);
            Object.DestroyImmediate(disallowedExit);
        }
    }

    private static bool VerifyActionScoreEdgeCases()
    {
        TestActionSet actionSet = ScriptableObject.CreateInstance<TestActionSet>();
        FixedScoreConsideration one = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        FixedScoreConsideration zero = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        FixedScoreConsideration overMax = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        FixedScoreConsideration half = ScriptableObject.CreateInstance<FixedScoreConsideration>();

        try
        {
            AIAction missingSet = new AIAction();
            bool nullActionSetScoresZero = NearlyEqual(missingSet.CalculateScore((CharacterActor)null), 0f);

            SetConsiderations(actionSet);
            bool emptyConsiderationsScoreOne = NearlyEqual(new AIAction { actionset = actionSet }.CalculateScore((CharacterActor)null), 1f);

            SetConsiderations(actionSet, one, null);
            one.FixedScore = 1f;
            bool nullConsiderationScoresZero = NearlyEqual(new AIAction { actionset = actionSet }.CalculateScore((CharacterActor)null), 0f);

            zero.FixedScore = 0f;
            SetConsiderations(actionSet, one, zero);
            bool zeroConsiderationScoresZero = NearlyEqual(new AIAction { actionset = actionSet }.CalculateScore((CharacterActor)null), 0f);

            overMax.FixedScore = 5f;
            half.FixedScore = 0.5f;
            SetConsiderations(actionSet, overMax, half);
            float clampedScore = new AIAction { actionset = actionSet }.CalculateScore((CharacterActor)null);
            bool overMaxIsClamped = NearlyEqual(clampedScore, ExpectedWeightedScore(1f, 0.5f));

            AIAction propertyClamp = new AIAction();
            propertyClamp.score = 2f;
            bool clampsHigh = NearlyEqual(propertyClamp.score, 1f);
            propertyClamp.score = -1f;
            bool clampsLow = NearlyEqual(propertyClamp.score, 0f);

            return nullActionSetScoresZero
                && emptyConsiderationsScoreOne
                && nullConsiderationScoresZero
                && zeroConsiderationScoresZero
                && overMaxIsClamped
                && clampsHigh
                && clampsLow;
        }
        finally
        {
            Object.DestroyImmediate(actionSet);
            Object.DestroyImmediate(one);
            Object.DestroyImmediate(zero);
            Object.DestroyImmediate(overMax);
            Object.DestroyImmediate(half);
        }
    }

    private static bool VerifyBrainSelectsNextActionAfterDestinationFailure()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor character = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        TestActionSet failingHighScore = CreateAction("Failing high score", 1f, requiresDestination: true, resolvesDestination: false);
        TestActionSet nextAction = CreateAction("Next action", 0.25f, requiresDestination: false, resolvesDestination: true);

        try
        {
            character.ai.availableActions = new[]
            {
                new AIAction { actionset = failingHighScore },
                new AIAction { actionset = nextAction }
            };

            bool decided = character.ai.DecideAction();
            return decided
                && character.ai.bestAction != null
                && character.ai.bestAction.actionset == nextAction
                && character.ai.bestAction.planKind == AIActionPlanKind.NoDestination;
        }
        finally
        {
            Object.DestroyImmediate(failingHighScore);
            Object.DestroyImmediate(nextAction);
        }
    }

    private static bool VerifyBrainTieKeepsActionOrder()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor character = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        TestActionSet first = CreateAction("Tie first", 0.5f, requiresDestination: false, resolvesDestination: true);
        TestActionSet second = CreateAction("Tie second", 0.5f, requiresDestination: false, resolvesDestination: true);

        try
        {
            character.ai.availableActions = new[]
            {
                new AIAction { actionset = first },
                new AIAction { actionset = second }
            };

            bool decided = character.ai.DecideAction();
            return decided
                && character.ai.bestAction != null
                && character.ai.bestAction.actionset == first;
        }
        finally
        {
            Object.DestroyImmediate(first);
            Object.DestroyImmediate(second);
        }
    }

    private static bool VerifyOffPriorityExcludesUrgentAutomaticWork()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject damaged = world.Place("R01_간이침대", new Vector2Int(2, 0));
        damaged.SetDamaged(true);
        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetOnly(work);

        GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
        bool assigned = work.TryAssignShop(search);
        return !assigned
            && work.assignedShop == null
            && Mathf.Approximately(work.GetWorkUtilityScore(BuiltInWorkTypeIds.Repair, search), 0f);
    }

    private static bool VerifyDirectCommandBypassesOffThroughAssignment()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject damaged = world.Place("R01_간이침대", new Vector2Int(2, 0));
        damaged.SetDamaged(true);
        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetOnly(work);

        GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
        bool prioritySet = work.TrySetPriorityWorkTarget(damaged, BuiltInWorkTypeIds.Repair, search, out _);
        bool assigned = work.TryAssignWork(BuiltInWorkTypeIds.Repair, search);
        return prioritySet
            && assigned
            && work.assignedShop == damaged
            && work.AssignedWorkTypeId == BuiltInWorkTypeIds.Repair;
    }

    private static bool VerifyRequestedWorkTypeDoesNotSubstitute()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject restRoom = world.Place("R01_간이침대", new Vector2Int(2, 0));
        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Operate, BuiltInWorkTypeIds.Repair);

        GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
        bool assigned = work.TryAssignWork(BuiltInWorkTypeIds.Repair, search);
        return restRoom != null
            && !assigned
            && work.assignedShop == null;
    }

    private static bool VerifyInvalidPriorityTargetClearsAndResumesAutomaticWork()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject priorityTarget = world.Place("R01_간이침대", new Vector2Int(2, 0));
        BuildableObject alternateTarget = world.Place("R01_간이침대", new Vector2Int(7, 0));
        priorityTarget.SetDamaged(true);
        alternateTarget.SetDamaged(true);

        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair);

        GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
        bool prioritySet = work.TrySetPriorityWorkTarget(priorityTarget, BuiltInWorkTypeIds.Repair, search, out _);
        priorityTarget.SetDamaged(false);
        bool assigned = work.TryAssignShop(search);

        return prioritySet
            && assigned
            && work.PriorityWorkTarget == null
            && work.assignedShop == alternateTarget
            && work.AssignedWorkTypeId == BuiltInWorkTypeIds.Repair;
    }

    private static bool VerifyRoutineNeedResumeKeepsTarget()
    {
        using PriorityScenarioWorld world = new();
        BuildableObject near = world.Place("R01_간이침대", new Vector2Int(2, 0));
        BuildableObject interrupted = world.Place("R01_간이침대", new Vector2Int(9, 0));
        near.SetDamaged(true);
        interrupted.SetDamaged(true);
        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair);
        AIWork action = ScriptableObject.CreateInstance<AIWork>();
        try
        {
            owner.Brain.availableActions = new[] { new AIAction { actionset = action } };
            GridPathSearchResult path = world.Grid.SearchPath(Vector2Int.zero);
            if (!Selects(near)) return false;

            work.AssignWork(interrupted, BuiltInWorkTypeIds.Repair);
            owner.ChangesStat(CharacterCondition.HUNGER, -100f);
            if (!work.ShouldInterruptCurrentWork(out _)
                || work.RoutineNeedResumeTarget != interrupted)
                return false;
            work.AssignWork(null, FacilityWorkType.None);
            if (work.NotifyRoutineNeedServiceCompleted()) return false;

            owner.ChangesStat(CharacterCondition.HUNGER, 100f);
            if (!work.NotifyRoutineNeedServiceCompleted() || !Selects(interrupted))
                return false;

            interrupted.SetDamaged(false);
            if (!Selects(near)) return false;
            interrupted.SetDamaged(true);
            if (!work.TrySetPriorityWorkTarget(near, BuiltInWorkTypeIds.Repair, path, out _)
                || !Selects(near))
                return false;

            Debug.Log("WORK_ROUTINE_RESUME_TARGET_PASS; need gate, resumed target, current eligibility, direct command");
            return true;

            bool Selects(BuildableObject expected) =>
                action.TryResolveDestinationWithFailure(owner, path, out var selected, out _)
                && selected == expected;
        }
        finally { Object.DestroyImmediate(action); }
    }

    private static bool VerifyDedicatedScanStartsNearby()
    {
        using PriorityScenarioWorld world = new();
        BuildableObject far = world.Place("R01_간이침대", new Vector2Int(11, 0));
        BuildableObject near = world.Place("R01_간이침대", new Vector2Int(2, 0));
        far.SetDamaged(true);
        near.SetDamaged(true);
        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair);
        bool observed = false, startsNearby = false;
        var previous = WorkTargetSelector.ScanObservedForDiagnostics;
        try
        {
            WorkTargetSelector.ScanObservedForDiagnostics = (actor, requested, scan, restart) =>
            {
                if (actor != owner) return;
                observed = true;
                startsNearby = scan.Source.Count >= 2 && scan.Source[scan.StartOffset] == near;
            };
            bool selected = work.TryAssignShop(null);
            if (!observed || !startsNearby || !selected || work.assignedShop != near) return false;
            Debug.Log("WORK_DEDICATED_NEARBY_SCAN_PASS; native bounded scan/actual assignment/nearest target");
            return true;
        }
        finally { WorkTargetSelector.ScanObservedForDiagnostics = previous; }
    }

    private static bool VerifyNearestEquivalentWorkTargetWins()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject near = world.Place("R01_간이침대", new Vector2Int(2, 0));
        BuildableObject far = world.Place("R01_간이침대", new Vector2Int(9, 0));
        near.SetDamaged(true);
        far.SetDamaged(true);

        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair);

        bool assigned = work.TryAssignShop(world.Grid.SearchPath(Vector2Int.zero));
        return assigned
            && work.assignedShop == near
            && work.assignedShop != far;
    }

    private static bool VerifyPriorityLevelBeatsLowerUrgentWork()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject damagedRepair = world.Place("R01_간이침대", new Vector2Int(2, 0));
        BuildableObject restockShop = world.Place("S01_판매카운터", new Vector2Int(9, 0));
        BuildableObject warehouse = world.Place("L01_대형보관선반", new Vector2Int(14, 0));
        damagedRepair.SetDamaged(true);
        string itemId = ((Shop)restockShop).CreateStockSnapshot().lots
            .First(value => value != null && value.quantity > 0).itemDefinitionId;
        ClearShopStock(restockShop);
        return CharacterAiEditorTestDependencies.WithWarehouseItemStockForSelection(warehouse, itemId, 12, () => {
        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetAllOff(work);
        work.SetWorkPriority(BuiltInWorkTypeIds.Restock, WorkPriorityLevel.Priority1);
        work.SetWorkPriority(BuiltInWorkTypeIds.Repair, WorkPriorityLevel.Priority2);

        bool assigned = work.TryAssignShop(world.Grid.SearchPath(Vector2Int.zero));
        bool passed = warehouse != null
            && assigned
            && work.assignedShop == restockShop
            && work.AssignedWorkTypeId == BuiltInWorkTypeIds.Restock;
        if (!passed)
        {
            bool foundRestock = work.TryGetBestWorkCandidate(
                BuiltInWorkTypeIds.Restock,
                world.Grid.SearchPath(Vector2Int.zero),
                out WorkTargetCandidate restockCandidate);
            bool foundRepair = work.TryGetBestWorkCandidate(
                BuiltInWorkTypeIds.Repair,
                world.Grid.SearchPath(Vector2Int.zero),
                out WorkTargetCandidate repairCandidate);
            Debug.LogError(
                $"Priority work diagnostic: assigned={assigned}; target={work.assignedShop?.name}; type={work.AssignedWorkTypeId}; "
                + $"restock={foundRestock}/{restockCandidate.Score:0.###}/{restockCandidate.FailureKind}/{restockCandidate.FailureReason}; "
                + $"repair={foundRepair}/{repairCandidate.Score:0.###}/{repairCandidate.FailureKind}/{repairCandidate.FailureReason}; "
                + $"lastRejected={work.LastRejectedWorkCandidate.FailureKind}/{work.LastRejectedWorkCandidate.FailureReason}");
        }
        return passed;
        });
    }

    private static bool VerifyCombinedPriorityProfileEdges()
    {
        WorkPriorityProfile priorities = WorkPriorityProfile.CreateDefault();
        priorities.SetPriority(BuiltInWorkTypeIds.Operate, WorkPriorityLevel.Priority3);
        priorities.SetPriority(BuiltInWorkTypeIds.Repair, WorkPriorityLevel.Priority1);
        priorities.SetPriority(BuiltInWorkTypeIds.Guard, WorkPriorityLevel.Off);

        bool bestCombinedPriority = priorities.GetBestPriority(
                BuiltInWorkTypeIds.Operate,
                BuiltInWorkTypeIds.Repair)
            == WorkPriorityLevel.Priority1;
        bool noneIsOff = priorities.GetBestPriority() == WorkPriorityLevel.Off;

        priorities.ApplyPreferredTypes(BuiltInWorkTypeIds.Guard, BuiltInWorkTypeIds.Operate);
        bool preferredRevivesOff = priorities.GetPriority(BuiltInWorkTypeIds.Guard) == WorkPriorityLevel.Priority1;
        bool preferredUpgradesLow = priorities.GetPriority(BuiltInWorkTypeIds.Operate) == WorkPriorityLevel.Priority1;

        return bestCombinedPriority
            && noneIsOff
            && preferredRevivesOff
            && preferredUpgradesLow;
    }

    private static bool VerifyPersonalityModifierAffectsActionScore()
    {
        GameObject obj = new GameObject("Personality Score Character");
        CharacterSO source = AssetDatabase.LoadAssetAtPath<CharacterSO>(
            "Assets/Resources/SO/Character/Owners/Owner_Slime.asset");
        CharacterSO data = source != null
            ? Object.Instantiate(source)
            : null;
        AIWait waitAction = ScriptableObject.CreateInstance<AIWait>();
        try
        {
            if (data == null)
            {
                return false;
            }
            CharacterActor character = obj.AddComponent<CharacterActor>();
            CharacterAiEditorTestDependencies.Inject(obj);
            data.aiPersonality.patience = 0.5f;
            character.data = data;
            character.stats = new Dictionary<CharacterCondition, float>
            {
                [CharacterCondition.MOOD] = 50f
            };

            float score = new AIAction { actionset = waitAction }.CalculateScore(CharacterActor.From(character));
            return NearlyEqual(score, 0.5f);
        }
        finally
        {
            Object.DestroyImmediate(waitAction);
            Object.DestroyImmediate(data);
            Object.DestroyImmediate(obj);
        }
    }

    private static bool VerifyOccupiedWorkTargetFailureClassification()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject shop = world.Place("S01_판매카운터", new Vector2Int(2, 0));
        CharacterActor first = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        CharacterActor second = world.CreateOwner("Owner_Slime", new Vector2Int(5, 0));
        if (shop is not IWorkableFacility workable)
        {
            return false;
        }

        IEnumerator allocation = workable.AllocateWorker(first.BuildingVisitor);
        allocation?.MoveNext();

        AbilityWork secondWork = second.GetAbility<AbilityWork>();
        GridPathSearchResult search = world.Grid.SearchPath(second.GetNowXY());
        bool found = secondWork.TryGetBestAnyWorkCandidate(search, out _);
        bool rejected = secondWork.TryGetLastRejectedWorkCandidate(out WorkTargetCandidate candidate);
        return !found
            && rejected
            && WorkTargetCandidateRuntimeAdapter.ResolveBuilding(candidate) == shop
            && candidate.FailureKind == AIActionFailureKind.DestinationOccupied
            && !string.IsNullOrWhiteSpace(candidate.FailureReason);
    }

    private static bool VerifyWorkAndWaitScoresPreferRealWork()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject shop = world.Place("S01_판매카운터", new Vector2Int(2, 0));
        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AIWork workAction = ScriptableObject.CreateInstance<AIWork>();
        AIWait waitAction = ScriptableObject.CreateInstance<AIWait>();
        try
        {
            owner.ai.availableActions = new[]
            {
                new AIAction { actionset = workAction },
                new AIAction { actionset = waitAction }
            };

            bool decided = owner.ai.DecideAction();
            return shop != null
                && decided
                && owner.ai.bestAction != null
                && owner.ai.bestAction.actionset == workAction
                && owner.ai.bestAction.score > owner.ai.availableActions[1].score;
        }
        finally
        {
            Object.DestroyImmediate(workAction);
            Object.DestroyImmediate(waitAction);
        }
    }

    private static bool VerifyNoWorkTargetUsesExplicitWait()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor owner = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AIWork workAction = ScriptableObject.CreateInstance<AIWork>();
        AIWait waitAction = ScriptableObject.CreateInstance<AIWait>();
        try
        {
            owner.ai.availableActions = new[]
            {
                new AIAction { actionset = workAction },
                new AIAction { actionset = waitAction }
            };

            bool decided = owner.ai.DecideAction();
            return decided
                && owner.ai.bestAction != null
                && owner.ai.bestAction.actionset == waitAction
                && Mathf.Approximately(owner.ai.availableActions[0].score, 0f)
                && owner.ai.availableActions[1].score > 0f;
        }
        finally
        {
            Object.DestroyImmediate(workAction);
            Object.DestroyImmediate(waitAction);
        }
    }

    private static bool VerifyDestroyedCommittedDestinationFailure()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor character = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        BuildableObject destination = world.Place("R01_간이침대", new Vector2Int(4, 0));
        TestActionSet actionSet = CreateAction(
            "Destroyed destination action",
            1f,
            requiresDestination: true,
            resolvesDestination: true);
        actionSet.ResolvedDestination = destination;

        try
        {
            CharacterAiRuntimeDiagnosticsSnapshot before =
                character.ai.CaptureRuntimeDiagnostics();
            character.ai.availableActions = new[]
            {
                new AIAction { actionset = actionSet }
            };
            bool selected = character.ai.DecideAction();
            destination.DestroySelf();

            CharacterAiDecisionTickResult result =
                new CharacterAiDecisionPipeline(
                    NoCharacterDeprivationBoundary.Instance,
                    NoCharacterDeprivationBoundary.Instance)
                .RunSelectedAction(character, "destroyed-destination-regression");
            CharacterAiRuntimeDiagnosticsSnapshot diagnostics =
                character.ai.CaptureRuntimeDiagnostics();

            bool passed = selected
                && !result.Handled
                && result.Status.Contains(AIActionFailureKind.Destroyed.ToString())
                && character.ai.LastActionFailure.Kind == AIActionFailureKind.Destroyed
                && diagnostics.ExecutionFailures - before.ExecutionFailures == 1
                && diagnostics.ImmediateReplans - before.ImmediateReplans == 1
                && character.ai.bestAction == null;
            if (!passed)
            {
                Debug.LogError(
                    $"Destroyed destination diagnostic: selected={selected}, handled={result.Handled}, " +
                    $"status={result.Status}, lastFailure={character.ai.LastActionFailure.Kind}, " +
                    $"executionFailureDelta={diagnostics.ExecutionFailures - before.ExecutionFailures}, " +
                    $"immediateReplanDelta={diagnostics.ImmediateReplans - before.ImmediateReplans}, " +
                    $"bestActionNull={character.ai.bestAction == null}.");
            }

            return passed;
        }
        finally
        {
            Object.DestroyImmediate(actionSet);
        }
    }

    private static bool VerifyRunningActionExecutionIsIdempotent()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor character = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        TestActionSet actionSet = CreateAction(
            "Idempotent running action",
            1f,
            requiresDestination: false,
            resolvesDestination: true);

        try
        {
            character.ai.SetSelectedActionForDebug(new AIAction(
                actionSet,
                AIActionPlan.WithoutDestination));
            character.ai.SetDecisionPendingForDebug(false);
            character.ai.SetExecutionFlagForDebug(false);
            CharacterAiRuntimeDiagnosticsSnapshot before =
                character.ai.CaptureRuntimeDiagnostics();

            bool first = character.TryExecuteSelectedAiAction();
            bool second = character.TryExecuteSelectedAiAction();
            CharacterAiRuntimeDiagnosticsSnapshot after =
                character.ai.CaptureRuntimeDiagnostics();

            return first
                && second
                && actionSet.ExecuteCount == 1
                && character.ai.bestAction.HasStarted
                && character.ai.isExecuted
                && after.ActionStarts - before.ActionStarts == 1
                && after.DuplicateExecutionSuppressions
                    - before.DuplicateExecutionSuppressions == 1;
        }
        finally
        {
            Object.DestroyImmediate(actionSet);
        }
    }

    private static bool VerifyExecutionExceptionTerminatesExpectedAction()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        TestActionSet actionSet = CreateAction(
            "Throwing action",
            1f,
            requiresDestination: false,
            resolvesDestination: true);
        actionSet.ThrowOnExecute = true;

        try
        {
            actor.ai.SetSelectedActionForDebug(new AIAction(
                actionSet,
                AIActionPlan.WithoutDestination));
            actor.ai.SetDecisionPendingForDebug(false);
            actor.ai.SetExecutionFlagForDebug(false);
            CharacterAiRuntimeDiagnosticsSnapshot before =
                actor.ai.CaptureRuntimeDiagnostics();

            bool executed = actor.TryExecuteSelectedAiAction();
            CharacterAiRuntimeDiagnosticsSnapshot after =
                actor.ai.CaptureRuntimeDiagnostics();

            return !executed
                && actionSet.ExecuteCount == 1
                && actionSet.StopCount == 1
                && actor.ai.bestAction == null
                && !actor.ai.isExecuted
                && actor.ai.isBestActionEnd
                && after.ExecutionFailures - before.ExecutionFailures == 1
                && after.LastExecutionFailureDetail.Contains(
                    nameof(InvalidOperationException),
                    StringComparison.Ordinal);
        }
        finally
        {
            Object.DestroyImmediate(actionSet);
        }
    }

    private static bool VerifyLifecycleTransitionReleasesActionOwnership()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        TestActionSet actionSet = CreateAction(
            "Lifecycle-owned action",
            1f,
            requiresDestination: false,
            resolvesDestination: true);

        try
        {
            actor.ai.SetSelectedActionForDebug(new AIAction(
                actionSet,
                AIActionPlan.WithoutDestination));
            actor.ai.SetDecisionPendingForDebug(false);
            actor.ai.NotifyActionStarted();

            actor.SetLifecycleState(CharacterLifecycleState.Downed);
            bool stopped = actionSet.StopCount == 1
                && actor.ai.bestAction == null
                && !actor.ai.isExecuted
                && actor.ai.isBestActionEnd
                && actor.CurrentLifecycleState == CharacterLifecycleState.Downed;

            actor.SetLifecycleState(CharacterLifecycleState.Active);
            return stopped
                && actor.CurrentLifecycleState == CharacterLifecycleState.Active
                && actor.ai.isBestActionEnd;
        }
        finally
        {
            Object.DestroyImmediate(actionSet);
        }
    }

    private static bool VerifySelfCareActionLifecycleContracts()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AIEat eat = ScriptableObject.CreateInstance<AIEat>();
        AIRest rest = ScriptableObject.CreateInstance<AIRest>();
        AIFacilityRoleAction toilet =
            ScriptableObject.CreateInstance<AIFacilityRoleAction>();
        AIFacilityRoleAction hygiene =
            ScriptableObject.CreateInstance<AIFacilityRoleAction>();
        AIFacilityRoleAction recreation =
            ScriptableObject.CreateInstance<AIFacilityRoleAction>();
        toilet.Role = FacilityRole.Toilet;
        hygiene.Role = FacilityRole.Hygiene;
        recreation.Role = FacilityRole.Entertainment;

        try
        {
            AIActionSet[] actions = { eat, rest, toilet, hygiene, recreation };
            return actions.All(action =>
            {
                AIAction running = new(action, AIActionPlan.WithoutDestination);
                actor.ai.SetSelectedActionForDebug(running);
                actor.ai.SetDecisionPendingForDebug(false);
                actor.ai.NotifyActionStarted();
                bool passed = action.IsContinuous
                    && action.MinimumDuration > 0f
                    && action.AllowsSurvivalEmergencyInterrupt
                    && action.CanContinue(actor, running, out _)
                    && !actor.ai.CanInterruptCurrentActionForSurvivalEmergency(
                        out _);
                actor.ai.SetSelectedActionForDebug(null);
                actor.ai.SetDecisionPendingForDebug(true);
                return passed;
            });
        }
        finally
        {
            Object.DestroyImmediate(eat);
            Object.DestroyImmediate(rest);
            Object.DestroyImmediate(toilet);
            Object.DestroyImmediate(hygiene);
            Object.DestroyImmediate(recreation);
        }
    }

    private static bool VerifyOrphanWorkActionRecovery()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = actor.GetComponent<AbilityWork>();
        AIWork workActionSet = ScriptableObject.CreateInstance<AIWork>();
        try
        {
            AIAction running = new(workActionSet, AIActionPlan.WithoutDestination);
            actor.ai.SetSelectedActionForDebug(running);
            actor.ai.SetDecisionPendingForDebug(false);
            actor.ai.NotifyActionStarted();
            work.isWorking = false;
            CharacterAiRuntimeDiagnosticsSnapshot before =
                actor.ai.CaptureRuntimeDiagnostics();

            typeof(AbilityWork).GetMethod(
                    "ClearActiveWorkRoutine",
                    BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(
                    work,
                    new object[] { work.ActiveWorkRunIdForDiagnostics });
            CharacterAiRuntimeDiagnosticsSnapshot after =
                actor.ai.CaptureRuntimeDiagnostics();

            return actor.ai.isBestActionEnd
                && !actor.ai.isExecuted
                && after.OrphanWorkActionRecoveries
                    - before.OrphanWorkActionRecoveries == 1
                && after.LastOrphanWorkActionRecoveryDetail.Contains(
                    "active-work-coroutine-finalized",
                    StringComparison.Ordinal);
        }
        finally
        {
            Object.DestroyImmediate(workActionSet);
        }
    }

    private static bool VerifyWorkforceReplanPreservesRunningNonWorkAction()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AbilityWork work = actor.GetComponent<AbilityWork>();
        AIFacilityRoleAction recreation =
            ScriptableObject.CreateInstance<AIFacilityRoleAction>();
        recreation.Role = FacilityRole.Entertainment;

        try
        {
            AIAction running = new(recreation, AIActionPlan.WithoutDestination);
            actor.ai.SetSelectedActionForDebug(running);
            actor.ai.SetDecisionPendingForDebug(false);
            actor.ai.SetExecutionFlagForDebug(false);
            actor.ai.NotifyActionStarted();
            // AbilityWork can remain true for one scheduling boundary after a
            // routine-need interruption. Preservation must follow the current
            // AI action semantic, not this stale execution flag.
            work.isWorking = true;

            CharacterAiRuntimeDiagnosticsSnapshot before =
                actor.ai.CaptureRuntimeDiagnostics();
            actor.ai.RequestImmediateReplan(clearFailures: true);
            CharacterAiRuntimeDiagnosticsSnapshot diagnostics =
                actor.ai.CaptureRuntimeDiagnostics();
            AIWork workActionSet = ScriptableObject.CreateInstance<AIWork>();
            AIAction runningWork = new(
                workActionSet,
                AIActionPlan.WithoutDestination);
            actor.ai.SetSelectedActionForDebug(runningWork);
            actor.ai.SetDecisionPendingForDebug(false);
            actor.ai.NotifyActionStarted();
            bool preservesRunningWorkWakeup =
                DungeonWorkforceReplanService.ShouldPreserveRunningNonWorkAction(
                    work,
                    actor.ai,
                    forceInterrupt: false);
            Object.DestroyImmediate(workActionSet);

            return preservesRunningWorkWakeup
                && diagnostics.ProtectedRunningActionReplans
                    == before.ProtectedRunningActionReplans + 1
                && diagnostics.ImmediateReplans == before.ImmediateReplans
                && DungeonWorkforceReplanService.ShouldPreserveRunningNonWorkAction(
                    work,
                    actor.ai,
                    forceInterrupt: false)
                && !DungeonWorkforceReplanService.ShouldPreserveRunningNonWorkAction(
                    work,
                    actor.ai,
                    forceInterrupt: true);
        }
        finally
        {
            Object.DestroyImmediate(recreation);
        }
    }

    private static bool VerifyRepeatedFailureDiagnosticsAcrossRestarts()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor character = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        TestActionSet actionSet = CreateAction(
            "Repeated failure action",
            1f,
            requiresDestination: false,
            resolvesDestination: true);

        try
        {
            character.ai.SetSelectedActionForDebug(new AIAction(
                actionSet,
                AIActionPlan.WithoutDestination));
            AIActionFailure failure = AIActionFailure.Create(
                AIActionFailureKind.CannotStart,
                "forced repeated start failure");
            for (int i = 0; i < 3; i++)
            {
                character.ai.NotifyActionStarted();
                ReportRuntimeActionFailureForTest(
                    character.ai,
                    failure,
                    requestImmediateReplan: false);
            }

            CharacterAiRuntimeDiagnosticsSnapshot diagnostics =
                character.ai.CaptureRuntimeDiagnostics();
            return diagnostics.ExecutionFailures == 3
                && diagnostics.CurrentRepeatedFailureCount == 3
                && diagnostics.PeakRepeatedFailureCount == 3
                && diagnostics.RepeatedFailureKind == AIActionFailureKind.CannotStart;
        }
        finally
        {
            Object.DestroyImmediate(actionSet);
        }
    }

    private static void ReportRuntimeActionFailureForTest(
        AIBrain brain,
        AIActionFailure failure,
        bool requestImmediateReplan)
    {
        MethodInfo method = typeof(AIBrain).GetMethod(
            "ReportRuntimeActionFailure",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (method == null)
        {
            throw new MissingMethodException(
                typeof(AIBrain).FullName,
                "ReportRuntimeActionFailure");
        }

        method.Invoke(
            brain,
            new object[] { failure, requestImmediateReplan });
    }

    private static bool VerifyFacilityDestructionAbortsInFlightInteraction()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        Facility facility = world.Place("R01_간이침대", new Vector2Int(4, 0)) as Facility;
        TestActionSet actionSet = CreateAction(
            "In-flight destroyed facility",
            1f,
            requiresDestination: true,
            resolvesDestination: true);
        actionSet.ResolvedDestination = facility;

        try
        {
            if (facility == null)
            {
                return false;
            }

            actor.stats[CharacterCondition.SLEEP] = 10f;
            float sleepBefore = actor.stats[CharacterCondition.SLEEP];
            AIAction action = new AIAction(
                actionSet,
                AIActionPlan.AtDestination(facility));
            actor.ai.SetSelectedActionForDebug(action);
            actor.ai.SetDecisionPendingForDebug(false);
            actor.GetAbility<AbilityShopping>()?.BeginVisitInteraction(facility);

            IEnumerator interaction = facility.Interact(actor.BuildingVisitor);
            bool reachedFirstYield = interaction.MoveNext();
            int usersBeforeDestroy = facility.CurrentUserCount;
            facility.CanQueueVisit(actor.BuildingVisitor, out string queueReasonBeforeDestroy);
            facility.CanVisit(actor.BuildingVisitor, out string visitReasonBeforeDestroy);
            facility.DestroySelf();
            bool yieldedAfterDestroy = interaction.MoveNext();
            CharacterAiRuntimeDiagnosticsSnapshot diagnostics =
                actor.ai.CaptureRuntimeDiagnostics();
            ShoppingVisitOutcome outcome =
                actor.GetAbility<AbilityShopping>()?.LastVisitOutcome
                ?? ShoppingVisitOutcome.None;

            bool passed = reachedFirstYield
                && usersBeforeDestroy == 1
                && !yieldedAfterDestroy
                && Mathf.Approximately(actor.stats[CharacterCondition.SLEEP], sleepBefore)
                && outcome == ShoppingVisitOutcome.Abandoned
                && diagnostics.ExecutionFailures == 1
                && actor.ai.LastActionFailure.Kind == AIActionFailureKind.Destroyed
                && actor.ai.bestAction == null;
            if (!passed)
            {
                Debug.LogError(
                    "In-flight facility destruction detail: "
                    + $"firstYield={reachedFirstYield}; users={usersBeforeDestroy}; "
                    + $"id={actor.Identity?.PersistentId}; queue={queueReasonBeforeDestroy}; visit={visitReasonBeforeDestroy}; "
                    + $"afterDestroyYield={yieldedAfterDestroy}; "
                    + $"sleep={sleepBefore:0.###}->{actor.stats[CharacterCondition.SLEEP]:0.###}; "
                    + $"outcome={outcome}; failures={diagnostics.ExecutionFailures}; "
                    + $"lastFailure={actor.ai.LastActionFailure.Kind}; "
                    + $"bestAction={actor.ai.bestAction != null}.");
            }
            return passed;
        }
        finally
        {
            Object.DestroyImmediate(actionSet);
        }
    }

    private static bool VerifyActionReplacementAbortsOnlyObsoleteInteraction()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor actor = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        Facility facility = world.Place("R01_간이침대", new Vector2Int(4, 0)) as Facility;
        TestActionSet obsoleteActionSet = CreateAction(
            "Obsolete facility interaction",
            1f,
            requiresDestination: true,
            resolvesDestination: true);
        TestActionSet replacementActionSet = CreateAction(
            "Replacement action",
            1f,
            requiresDestination: false,
            resolvesDestination: true);
        obsoleteActionSet.ResolvedDestination = facility;

        try
        {
            if (facility == null)
            {
                return false;
            }

            actor.stats[CharacterCondition.SLEEP] = 10f;
            float sleepBefore = actor.stats[CharacterCondition.SLEEP];
            AIAction obsoleteAction = new AIAction(
                obsoleteActionSet,
                AIActionPlan.AtDestination(facility));
            AIAction replacementAction = new AIAction(
                replacementActionSet,
                AIActionPlan.WithoutDestination);
            actor.ai.SetSelectedActionForDebug(obsoleteAction);
            actor.ai.SetDecisionPendingForDebug(false);
            actor.GetAbility<AbilityShopping>()?.BeginVisitInteraction(facility);

            IEnumerator interaction = facility.Interact(actor.BuildingVisitor);
            bool reachedFirstYield = interaction.MoveNext();
            int usersBeforeReplacement = facility.CurrentUserCount;
            facility.CanQueueVisit(actor.BuildingVisitor, out string queueReasonBeforeReplacement);
            facility.CanVisit(actor.BuildingVisitor, out string visitReasonBeforeReplacement);
            actor.ai.SetSelectedActionForDebug(replacementAction);
            bool yieldedAfterReplacement = interaction.MoveNext();
            CharacterAiRuntimeDiagnosticsSnapshot diagnostics =
                actor.ai.CaptureRuntimeDiagnostics();
            ShoppingVisitOutcome outcome =
                actor.GetAbility<AbilityShopping>()?.LastVisitOutcome
                ?? ShoppingVisitOutcome.None;

            bool passed = reachedFirstYield
                && usersBeforeReplacement == 1
                && !yieldedAfterReplacement
                && facility.CurrentUserCount == 0
                && Mathf.Approximately(actor.stats[CharacterCondition.SLEEP], sleepBefore)
                && outcome == ShoppingVisitOutcome.Abandoned
                && diagnostics.ExecutionFailures == 0
                && diagnostics.InteractionActionReplacements == 1
                && ReferenceEquals(actor.ai.bestAction, replacementAction);
            if (!passed)
            {
                Debug.LogError(
                    "Action replacement interaction detail: "
                    + $"firstYield={reachedFirstYield}; users={usersBeforeReplacement}->{facility.CurrentUserCount}; "
                    + $"id={actor.Identity?.PersistentId}; queue={queueReasonBeforeReplacement}; visit={visitReasonBeforeReplacement}; "
                    + $"afterReplacementYield={yieldedAfterReplacement}; "
                    + $"sleep={sleepBefore:0.###}->{actor.stats[CharacterCondition.SLEEP]:0.###}; "
                    + $"outcome={outcome}; failures={diagnostics.ExecutionFailures}; "
                    + $"interactionReplacements={diagnostics.InteractionActionReplacements}; "
                    + $"replacementPreserved={ReferenceEquals(actor.ai.bestAction, replacementAction)}.");
            }
            return passed;
        }
        finally
        {
            Object.DestroyImmediate(obsoleteActionSet);
            Object.DestroyImmediate(replacementActionSet);
        }
    }

    private static bool VerifyCandidateCommitReusesDecisionEvaluation()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor character = world.CreateOwner(
            "Owner_Slime",
            Vector2Int.zero);
        TestActionSet actionSet = CreateAction(
            "Decision-local evaluation",
            0.75f,
            requiresDestination: false,
            resolvesDestination: true);

        try
        {
            character.ai.availableActions = new[]
            {
                new AIAction { actionset = actionSet }
            };

            bool selected = character.ai.TryFindBestScoredAction(
                candidate => ReferenceEquals(candidate, actionSet),
                out CharacterAiActionCandidate candidate);
            int evaluationsBeforeCommit = actionSet.CanStartRequestCount;
            AIActionFailure failure = AIActionFailure.None;
            bool committed = selected
                && character.ai.TryCommitActionCandidate(
                    candidate,
                    out failure);

            bool passed = selected
                && committed
                && !failure.HasFailure
                && evaluationsBeforeCommit == 1
                && actionSet.CanStartRequestCount == 1
                && character.ai.bestAction?.actionset == actionSet;
            if (!passed)
            {
                Debug.LogError(
                    "Decision-local candidate evaluation was not reused: "
                    + $"selected={selected}; committed={committed}; "
                    + $"before={evaluationsBeforeCommit}; "
                    + $"after={actionSet.CanStartRequestCount}; "
                    + $"failure={failure}");
            }

            return passed;
        }
        finally
        {
            Object.DestroyImmediate(actionSet);
        }
    }

    private static bool VerifyThirstOutranksWorkAndSocialWait()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor thirsty = world.CreateOwner("Owner_Slime", Vector2Int.zero);
        AIWait waitAction = ScriptableObject.CreateInstance<AIWait>();
        try
        {
            thirsty.stats[CharacterCondition.HUNGER] = 100f;
            thirsty.stats[CharacterCondition.THIRST] = 0f;
            thirsty.stats[CharacterCondition.SLEEP] = 100f;
            thirsty.stats[CharacterCondition.EXCRETION] = 100f;
            thirsty.stats[CharacterCondition.HYGIENE] = 100f;
            thirsty.stats[CharacterCondition.FUN] = 100f;
            thirsty.stats[CharacterCondition.MOOD] = 100f;

            CharacterAiDecisionContext drinkContext =
                CharacterAiDecisionContext.Capture(
                    thirsty,
                    CharacterAiBranch.Drink);
            new DrinkJobGiver().TryEvaluate(
                thirsty,
                out CharacterAiJobCandidate drinkCandidate);
            new WorkJobGiver().TryEvaluate(
                thirsty,
                out CharacterAiJobCandidate workCandidate);
            new WaitJobGiver().TryEvaluate(
                thirsty,
                out CharacterAiJobCandidate waitCandidate);
            float drinkDomain = drinkCandidate.DomainScore;
            float workDomain = workCandidate.DomainScore;
            float waitDomain = waitCandidate.DomainScore;
            bool priorityUsesThirst = drinkContext.GetPriorityScore(
                    CharacterAiBranch.Drink)
                >= 0.99f;
            waitAction.Execute(thirsty);
            bool waitIsExplicitlySurvivalBlocked =
                thirsty.Brain.CurrentActionPhaseDetail.Contains(
                    "THIRST=",
                    StringComparison.Ordinal);
            return drinkDomain > workDomain
                && drinkDomain > waitDomain
                && priorityUsesThirst
                && waitIsExplicitlySurvivalBlocked;
        }
        finally
        {
            Object.DestroyImmediate(waitAction);
        }
    }

    private static bool VerifyEmergencyThirstRouting()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        CharacterActor thirsty = world.CreateOwner(
            "Owner_Slime",
            Vector2Int.zero);
        thirsty.stats[CharacterCondition.HUNGER] = 100f;
        thirsty.stats[CharacterCondition.THIRST] = 0f;
        thirsty.stats[CharacterCondition.SLEEP] = 100f;
        thirsty.stats[CharacterCondition.EXCRETION] = 100f;
        thirsty.stats[CharacterCondition.HYGIENE] = 100f;
        thirsty.stats[CharacterCondition.FUN] = 100f;
        thirsty.stats[CharacterCondition.MOOD] = 100f;

        CharacterAiDecisionPipeline pipeline =
            thirsty.Brain.RequireDecisionPipeline()
                as CharacterAiDecisionPipeline;
        MethodInfo builder = typeof(CharacterAiDecisionPipeline).GetMethod(
            "BuildEmergencyJobGivers",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (pipeline == null || builder == null)
        {
            return false;
        }

        CharacterAiDecisionContext context =
            CharacterAiDecisionContext.Capture(
                thirsty,
                CharacterAiBranch.Emergency);
        IReadOnlyList<CharacterAiJobGiver> emergency =
            builder.Invoke(pipeline, new object[] { thirsty, context })
                as IReadOnlyList<CharacterAiJobGiver>;
        bool drinkIncluded = emergency?.Any(
            giver => giver?.Branch == CharacterAiBranch.Drink) == true;
        bool waitExcluded = emergency?.All(
            giver => giver?.Branch != CharacterAiBranch.Wait) == true;
        bool workExcluded = emergency?.All(
            giver => giver?.Branch != CharacterAiBranch.Work) == true;

        CharacterAiDecisionTickResult result =
            pipeline.RunEmergencyDecision(thirsty);
        bool unavailableEmergencyFallsThrough = !result.Handled;
        return context.EmergencyScore >= 0.58f
            && CharacterNeedAiThresholds.IsEmergency(
                thirsty,
                CharacterCondition.THIRST)
            && drinkIncluded
            && waitExcluded
            && workExcluded
            && unavailableEmergencyFallsThrough;
    }


    private static TestActionSet CreateAction(
        string actionName,
        float score,
        bool requiresDestination,
        bool resolvesDestination)
    {
        TestActionSet action = ScriptableObject.CreateInstance<TestActionSet>();
        action.actionName = actionName;
        action.RequireDestination = requiresDestination;
        action.ResolveDestination = resolvesDestination;

        FixedScoreConsideration consideration = ScriptableObject.CreateInstance<FixedScoreConsideration>();
        consideration.FixedScore = score;
        action.OwnedConsideration = consideration;
        SetConsiderations(action, consideration);
        return action;
    }

    private static void SetOnly(AbilityWork work, params WorkTypeId[] enabledTypes)
    {
        SetAllOff(work);
        foreach (WorkTypeId workTypeId in enabledTypes)
        {
            if (WorkTypeCatalog.TryGet(workTypeId, out WorkTypeDefinition definition))
            {
                work.SetWorkPriority(definition.WorkTypeId, WorkPriorityLevel.Priority1);
            }
        }
    }

    private static void SetAllOff(AbilityWork work)
    {
        foreach (WorkTypeDefinition definition in WorkTaskCatalog.Definitions)
        {
            work.SetWorkPriority(definition.WorkTypeId, WorkPriorityLevel.Off);
        }
    }

    private static bool VerifyUnrelatedWorkQueryPreservesPriorityCommand()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject priorityTarget = world.Place(
            "R01_간이침대",
            new Vector2Int(2, 0));
        priorityTarget.SetDamaged(true);

        CharacterActor owner = world.CreateOwner(
            "Owner_Slime",
            Vector2Int.zero);
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair, BuiltInWorkTypeIds.Research);

        GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
        bool prioritySet = work.TrySetPriorityWorkTarget(
            priorityTarget,
            BuiltInWorkTypeIds.Repair,
            search,
            out _);
        bool unrelatedAssigned = work.TryAssignWork(
            BuiltInWorkTypeIds.Research,
            search);

        return prioritySet
            && !unrelatedAssigned
            && work.PriorityWorkTarget == priorityTarget
            && work.PriorityWorkTypeId == BuiltInWorkTypeIds.Repair;
    }

    private static bool VerifyOccupiedPriorityTargetWaitsAndResumes()
    {
        using PriorityScenarioWorld world = new PriorityScenarioWorld();
        BuildableObject priorityTarget = world.Place(
            "R01_간이침대",
            new Vector2Int(2, 0));
        priorityTarget.SetDamaged(true);

        CharacterActor owner = world.CreateOwner(
            "Owner_Slime",
            Vector2Int.zero);
        CharacterActor blocker = world.CreateOwner(
            "Owner_Slime",
            new Vector2Int(5, 0));
        AbilityWork work = owner.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair);

        GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
        bool prioritySet = work.TrySetPriorityWorkTarget(
            priorityTarget,
            BuiltInWorkTypeIds.Repair,
            search,
            out _);
        if (!prioritySet || priorityTarget is not IWorkableFacility workable)
        {
            return false;
        }

        IEnumerator allocation = workable.AllocateWorker(blocker.BuildingVisitor);
        allocation?.MoveNext();
        bool assignedWhileOccupied = work.TryAssignWork(
            BuiltInWorkTypeIds.Repair,
            search);
        bool retainedWhileOccupied = !assignedWhileOccupied
            && work.PriorityWorkTarget == priorityTarget
            && work.TryGetLastRejectedWorkCandidate(out WorkTargetCandidate rejected)
            && rejected.FailureKind == AIActionFailureKind.DestinationOccupied;

        workable.DeallocateWorker(blocker.BuildingVisitor);
        bool assignedAfterRelease = work.TryAssignWork(
            BuiltInWorkTypeIds.Repair,
            search);
        return retainedWhileOccupied
            && assignedAfterRelease
            && work.PriorityWorkTarget == priorityTarget
            && work.assignedShop == priorityTarget
            && work.AssignedWorkTypeId == BuiltInWorkTypeIds.Repair;
    }

    private static void ClearShopStock(BuildableObject building)
    {
        if (building is Shop shop)
        {
            shop.DebugClearStock();
        }
        FacilityCandidateCache.MarkDynamicStateDirty();
    }

    private static void SetConsiderations(AIActionSet actionSet, params Consideration[] considerations)
    {
        FieldInfo field = typeof(AIActionSet).GetField(
            "<considerations>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(actionSet, considerations);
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

    private static bool IsAdjacentWalkPath(Queue<GridMoveStep> path)
    {
        if (path == null || path.Count == 0)
        {
            return false;
        }

        bool first = true;
        Vector2Int expectedFrom = default;
        foreach (GridMoveStep step in path)
        {
            if (!step.IsValid || step.MoveType != GridMoveType.Walk)
            {
                return false;
            }

            if (!first && step.From != expectedFrom)
            {
                return false;
            }

            int distance = Mathf.Abs(step.From.x - step.To.x) + Mathf.Abs(step.From.y - step.To.y);
            if (distance != 1)
            {
                return false;
            }

            expectedFrom = step.To;
            first = false;
        }

        return true;
    }

    private sealed class FixedScoreConsideration : Consideration
    {
        public float FixedScore { get; set; }

        public override float ScoreConsideration(CharacterActor actor)
        {
            return FixedScore;
        }
    }

    private sealed class TestActionSet : AIActionSet
    {
        public bool RequireDestination { get; set; }
        public bool ResolveDestination { get; set; }
        public BuildableObject ResolvedDestination { get; set; }
        public FixedScoreConsideration OwnedConsideration { get; set; }
        public int CanStartRequestCount { get; private set; }
        public int ExecuteCount { get; private set; }
        public int StopCount { get; private set; }
        public bool ThrowOnExecute { get; set; }

        public override bool RequiresDestination => RequireDestination;

        public override bool CanStart(CharacterActor actor)
        {
            CanStartRequestCount++;
            return actor != null;
        }

        public override void Execute(CharacterActor actor)
        {
            ExecuteCount++;
            if (ThrowOnExecute)
            {
                throw new InvalidOperationException("forced execute failure");
            }
        }

        public override void OnStop(
            CharacterActor actor,
            AIAction runningAction,
            string reason)
        {
            StopCount++;
        }

        public override bool TryResolveDestinationWithFailure(
            CharacterActor actor,
            GridPathSearchResult searchResult,
            out BuildableObject destination,
            out AIActionFailure failure)
        {
            destination = null;
            failure = AIActionFailure.None;
            if (!RequireDestination)
            {
                return true;
            }

            if (!ResolveDestination)
            {
                failure = AIActionFailure.Create(
                    AIActionFailureKind.DestinationSelectionFailed,
                    "forced destination failure");
                return false;
            }

            if (ResolvedDestination != null)
            {
                destination = ResolvedDestination;
                return true;
            }

            failure = AIActionFailure.Create(
                AIActionFailureKind.NoDestination,
                "test destination not configured");
            return false;
        }

        private void OnDestroy()
        {
            if (OwnedConsideration != null)
            {
                Object.DestroyImmediate(OwnedConsideration);
            }
        }
    }

    private sealed class PriorityScenarioWorld : IDisposable
    {
        private static readonly FieldInfo GridSystemInstanceField =
            typeof(GridSystemManager).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly FieldInfo GridField =
            typeof(GridSystemManager).GetField("<grid>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo CharacterAiSchedulerInstanceField =
            typeof(CharacterAiScheduler).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);

        private readonly GridSystemManager previousGridSystem;
        private readonly CharacterAiScheduler previousScheduler;
        private readonly List<GameObject> objects = new List<GameObject>();
        private int nextCharacterId = 1;

        public PriorityScenarioWorld(int width = 16)
        {
            previousGridSystem = GridSystemInstanceField?.GetValue(null) as GridSystemManager;
            previousScheduler = CharacterAiSchedulerInstanceField?.GetValue(null) as CharacterAiScheduler;
            CharacterAiSchedulerInstanceField?.SetValue(null, null);
            Grid = new Grid(width, 1);
            for (int x = 0; x < Grid.width; x++)
            {
                Grid.RegisterOccupant(
                    new TestHallwayOccupant(),
                    GridLayer.Hallway,
                    new List<Vector2Int> { new Vector2Int(x, 0) },
                    false);
            }

            GameObject gridSystemObject = new GameObject("Character AI Priority Corner GridSystemManager");
            objects.Add(gridSystemObject);
            GridSystemManager manager = gridSystemObject.AddComponent<GridSystemManager>();
            GridField?.SetValue(manager, Grid);
            GridSystemInstanceField?.SetValue(null, manager);
        }

        public Grid Grid { get; }

        public BuildableObject Place(string assetName, Vector2Int position)
        {
            BuildingSO buildingData = AssetDatabase.LoadAssetAtPath<BuildingSO>(
                $"Assets/Resources/SO/Building/Modular/{assetName}.asset");
            if (buildingData == null)
            {
                throw new InvalidOperationException($"{assetName} asset not found.");
            }

            return Place(buildingData, position);
        }

        public BuildableObject Place(BuildingSO buildingData, Vector2Int position)
        {
            string assetName = buildingData.name;

            GridBuildingFactory factory = new GridBuildingFactory();
            BuildableObject building = factory.Create(Grid, buildingData, position);
            if (building == null)
            {
                throw new InvalidOperationException($"{assetName} could not be created.");
            }

            objects.Add(building.gameObject);
            CharacterAiEditorTestDependencies.InjectWithRoomPolicy(
                building,
                PermissivePriorityRoomPolicy.Instance);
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

            return building;
        }

        public CharacterActor CreateOwner(string ownerAssetName, Vector2Int position,
            IGameClock gameClock = null, IDynamicFrameWorkBudget frameWorkBudget = null,
            IFacilityCandidateCache facilityCandidates = null,
            ICharacterAiSchedulingService scheduling = null)
        {
            CharacterSO data = AssetDatabase.LoadAssetAtPath<CharacterSO>(
                $"Assets/Resources/SO/Character/Owners/{ownerAssetName}.asset");
            if (data == null)
            {
                throw new InvalidOperationException($"{ownerAssetName} asset not found.");
            }

            GameObject obj = new GameObject(ownerAssetName);
            objects.Add(obj);
            obj.SetActive(false);
            obj.transform.position = Grid.GetWorldPos(position);
            obj.AddComponent<SpriteRenderer>();
            obj.AddComponent<CharacterActor>();
            obj.AddComponent<AbilityMove>();
            obj.AddComponent<AbilityShopping>();
            obj.AddComponent<AbilityWork>();
            obj.AddComponent<AIBrain>();
            if (gameClock == null && frameWorkBudget == null && facilityCandidates == null && scheduling == null)
                CharacterAiEditorTestDependencies.Inject(obj);
            else
                CharacterAiEditorTestDependencies.Inject(obj, scheduling: scheduling,
                    gameClock: gameClock, pathSearchBroker: null, frameWorkBudget: frameWorkBudget,
                    facilityCandidates: facilityCandidates);
            obj.SetActive(true);

            CharacterActor character = obj.GetComponent<CharacterActor>();
            character.EnsureRuntimeState();
            character.RefreshAbilityCache();
            character.Initialization(data);
            character.Identity.SetPersistentId(
                $"character:priority-corner:{nextCharacterId++:D4}");
            character.SetLifecycleState(CharacterLifecycleState.Active);
            return character;
        }

        public void Dispose()
        {
            GridSystemInstanceField?.SetValue(null, previousGridSystem);
            CharacterAiSchedulerInstanceField?.SetValue(null, previousScheduler);
            FacilityCandidateCache.Clear();

            foreach (GameObject obj in objects.Where((obj) => obj != null))
            {
                Object.DestroyImmediate(obj);
            }
        }
    }

    private sealed class PermissivePriorityRoomPolicy : IBuildingRoomPolicyPort
    {
        public static readonly PermissivePriorityRoomPolicy Instance = new();

        public bool IsFacilityRoleAvailable(
            IBuildingWorldEntryPort building,
            FacilityRole requestedRole,
            out string rejectReason)
        {
            rejectReason = string.Empty;
            return true;
        }

        public float GetRoomUtilityScore(
            IBuildingWorldEntryPort building,
            FacilityRole role) => 1f;

        public int GetEffectiveCapacity(IBuildingWorldEntryPort building) =>
            building is BuildableObject buildable && buildable.Facility != null
                ? Mathf.Max(1, buildable.Facility.capacity)
                : 1;

        public BuildingRoomOperationalSnapshot GetOperationalProfile(
            IBuildingWorldEntryPort building)
        {
            int capacity = GetEffectiveCapacity(building);
            IReadOnlyList<IBuildingWorldEntryPort> parts = building != null
                ? new[] { building }
                : Array.Empty<IBuildingWorldEntryPort>();
            return new BuildingRoomOperationalSnapshot(
                parts,
                hasRoom: true,
                isUsableRoom: true,
                qualityScore: 1f,
                seatCapacity: capacity,
                tableCapacity: capacity,
                serviceCapacity: capacity,
                retailCategory: StockCategory.General,
                storage: new Dictionary<StockCategory, int>());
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
