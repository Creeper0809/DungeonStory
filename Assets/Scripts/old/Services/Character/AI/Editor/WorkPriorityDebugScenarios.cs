using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public static class WorkPriorityDebugScenarios
{
    internal static string VerifyRetirementEligibilityReadsForBatch()
    {
        var careers = new CareerRuntime(new DungeonRuntimeAggregateRootStore());
        var mentor = new CharacterId("character:qa:eligibility-mentor");
        var student = new CharacterId("character:qa:eligibility-student");
        var outsider = new CharacterId("character:qa:eligibility-outsider");
        var obj = new GameObject("Retirement eligibility fixture");
        int checks = 0;
        void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Retirement eligibility: " + message);
            checks++;
        }
        var measurements = new List<object>();
        try
        {
            var definition = AssetDatabase.LoadAssetAtPath<BuildingSO>(
                "Assets/Resources/SO/Building/ResearchOverhaul/RF96_멘토_학원.asset");
            Check(definition != null && definition.ResearchFacilityCommand == ResearchFacilityCommandKind.MentorAcademy,
                "authored academy missing");
            var academy = obj.AddComponent<BuildableObject>();
            academy.ConstructPersistentIdentity(new GuidPersistentIdGenerator());
            CharacterAiEditorTestDependencies.Inject(academy);
            academy.Initialization(definition, Vector2Int.zero);
            bool Safe(WorkTypeId type, CharacterId actor, BuildableObject target) =>
                CareerWorkEligibilityRules.IsSafeRetireeWork(type, actor, target, careers);
            foreach (var type in new[] { BuiltInWorkTypeIds.Clean, BuiltInWorkTypeIds.Research,
                BuiltInWorkTypeIds.Reception, BuiltInWorkTypeIds.Craft, BuiltInWorkTypeIds.Cook,
                BuiltInWorkTypeIds.Perform, BuiltInWorkTypeIds.Sow, BuiltInWorkTypeIds.Harvest, BuiltInWorkTypeIds.AnimalCare })
                Check(Safe(type, mentor, null), "safe work changed: " + type.Value);
            Check(!Safe(BuiltInWorkTypeIds.Haul, mentor, academy), "unsafe work allowed");
            Check(!Safe(BuiltInWorkTypeIds.Operate, mentor, null)
                && !Safe(BuiltInWorkTypeIds.Operate, default, academy)
                && !Safe(BuiltInWorkTypeIds.Operate, mentor, academy), "invalid or unassigned academy allowed");
            Check(careers.CanPerformRetiredWork(mentor, 3, false, out _), "ordinary worker was restricted");

            int consumed = 0;
            double Sample(bool previous)
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int repeat = 0; repeat < 64; repeat++)
                {
                    // The former caller materialized this list even for Craft.
                    if (previous) consumed += careers.Mentorships.Count;
                    bool safe = Safe(BuiltInWorkTypeIds.Craft, mentor, academy);
                    if (careers.CanPerformRetiredWork(mentor, 4, safe, out _)) consumed++;
                }
                return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            }
            void Measure(int count)
            {
                Check(careers.Mentorships.Count == count, "benchmark mentorship count changed");
                for (int i = 0; i < 3; i++) { Sample(true); Sample(false); }
                var pairs = new List<object>();
                for (int pair = 0; pair < 6; pair++)
                {
                    double beforeMs, currentMs;
                    if ((pair & 1) == 0) { beforeMs = Sample(true); currentMs = Sample(false); }
                    else { currentMs = Sample(false); beforeMs = Sample(true); }
                    pairs.Add(new { beforeMs, currentMs });
                }
                measurements.Add(new { mentorships = count, readsPerSample = 64, pairs });
            }
            Measure(0);
            careers.AssignMentorship(mentor, student, academy.PersistentInstanceId, BuiltInCharacterProficiencyIds.Social);
            Check(Safe(BuiltInWorkTypeIds.Operate, mentor, academy)
                && Safe(BuiltInWorkTypeIds.Operate, student, academy)
                && !Safe(BuiltInWorkTypeIds.Operate, outsider, academy), "mentor/student identity changed");
            careers.Retire(mentor, 3);
            Check(!careers.CanPerformRetiredWork(mentor, 3, Safe(BuiltInWorkTypeIds.Haul, mentor, academy), out var unsafeReason)
                && unsafeReason == "career:retiree-unsafe-work", "retiree unsafe reason changed");
            Check(careers.CanPerformRetiredWork(mentor, 3, Safe(BuiltInWorkTypeIds.Operate, mentor, academy), out _),
                "retired mentor could not work");
            careers.RecordRetiredWork(mentor, 3, CareerRules.RetireeMaximumSafeWorkSeconds);
            Check(!careers.CanPerformRetiredWork(mentor, 3, true, out var limitReason)
                && limitReason == "career:retiree-daily-limit"
                && careers.CanPerformRetiredWork(mentor, 4, true, out _), "daily limit/reset changed");
            careers.ClearMentorship(student);
            Check(!Safe(BuiltInWorkTypeIds.Operate, mentor, academy), "cleared mentorship remained eligible");
            for (int i = 0; i < 12; i++)
                careers.AssignMentorship(new CharacterId("character:qa:mentor:" + i),
                    new CharacterId("character:qa:student:" + i), academy.PersistentInstanceId, BuiltInCharacterProficiencyIds.Social);
            Measure(12);
            string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            System.IO.File.WriteAllText(System.IO.Path.Combine(output, "work-retirement-eligibility-read.json"),
                Newtonsoft.Json.JsonConvert.SerializeObject(new { passed = true, checks, measurements, consumed,
                    scope = "Authored academy eligibility, current career owner, ordinary/retired/cleared/daily cap; local read CPU only." },
                    Newtonsoft.Json.Formatting.Indented));
            return "RETIREMENT_ELIGIBILITY_READ_PASS checks=" + checks;
        }
        finally { Object.DestroyImmediate(obj); }
    }

    internal static string VerifyRoutineNeedAdmissionForBatch()
    {
        int checks = 0;
        foreach (CharacterCondition condition in new[]
                 { CharacterCondition.EXCRETION, CharacterCondition.HYGIENE })
        {
            using WorkScenarioWorld world = new WorkScenarioWorld();
            BuildableObject target = world.Place("R01_간이침대", new Vector2Int(2, 0));
            target.SetDamaged(true);
            CharacterActor actor = CreateRegularWorker(
                "Assets/Resources/SO/Character/Customer_Vampire.asset");
            try
            {
                AbilityWork work = actor.GetAbility<AbilityWork>();
                SetOnly(work, BuiltInWorkTypeIds.Repair);
                foreach (CharacterCondition need in new[]
                         { CharacterCondition.HUNGER, CharacterCondition.THIRST,
                           CharacterCondition.SLEEP, CharacterCondition.EXCRETION,
                           CharacterCondition.HYGIENE, CharacterCondition.FUN,
                           CharacterCondition.MOOD })
                    actor.stats[need] = 100f;
                GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
                if (!work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair,
                        search, out WorkTargetCandidate candidate)
                    || candidate.UrgencyScore < 60f)
                    throw new InvalidOperationException("Fixture has no urgent repair candidate.");
                checks++;

                CharacterNeedResponseProfile response = actor.Stats.GetNeedResponse(condition);
                actor.stats[condition] = response.routineStart - 1f;
                if (work.CanStartWorkAction())
                    throw new InvalidOperationException("Routine need did not block normal admission: " + condition);
                float before = actor.stats[condition];
                AbilityWork.DutyState dutyBefore = work.CurrentDutyState;
                if (work.TryAssignWork(BuiltInWorkTypeIds.Repair, search)
                    || work.assignedShop != null
                    || work.AssignedWorkTypeId.IsValid
                    || work.CurrentDutyState != dutyBefore
                    || actor.stats[condition] != before)
                    throw new InvalidOperationException(
                        "Urgent selection bypassed routine recovery: " + condition);
                checks++;

                actor.stats[condition] = response.resumeTarget + 1f;
                if (!work.CanStartWorkAction(BuiltInWorkTypeIds.Repair, search)
                    || !work.TryAssignWork(BuiltInWorkTypeIds.Repair, search)
                    || work.assignedShop != target)
                    throw new InvalidOperationException("Recovered worker could not accept urgent work: " + condition);
                checks++;
            }
            finally { Object.DestroyImmediate(actor.gameObject); }
        }
        if (!VerifyUrgentWorkOverridesRestProtection())
            throw new InvalidOperationException("Existing urgent/rest-protection behavior changed.");
        checks++;
        return $"ROUTINE_WORK_ADMISSION_PASS checks={checks}; excretion/hygiene/recovered/urgentRest=true";
    }

    internal static string VerifyCandidateEnvironmentReuseForBatch()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject target = world.Place("R01_간이침대", new Vector2Int(2, 0));
        target.SetDamaged(true);
        CharacterActor actor = CreateCharacter("Owner_Slime");
        try
        {
            AbilityWork work = actor.GetAbility<AbilityWork>();
            SetOnly(work, BuiltInWorkTypeIds.Repair);
            bool estimateAllowed = true;
            bool routeAllowed = true;
            var policy = DispatchProxy.Create<IEnvironmentWorkPolicy, ApparelPolicyItemReadVerifier.PortProxy>();
            ((ApparelPolicyItemReadVerifier.PortProxy)(object)policy).Handler = (method, args) =>
            {
                bool hasRoute;
                bool forced;
                if (method.Name == "Assess") { hasRoute = false; forced = (bool)args[4]; }
                else if (method.Name == "AssessStart")
                {
                    hasRoute = ((IReadOnlyList<GridMoveStep>)args[2]).Count > 0;
                    forced = (bool)args[5];
                }
                else throw new InvalidOperationException("Unexpected environment command: " + method.Name);
                bool allowed = forced || (hasRoute ? routeAllowed : estimateAllowed);
                return new WorkEnvironmentAssessment(allowed, false, 0f, 1f,
                    allowed ? DomainFailure.None : new DomainFailure(FailureCode.EnvironmentWorkTargetUnavailable));
            };
            var selector = new WorkTargetSelector(work, null, null, policy);
            MethodInfo evaluate = typeof(WorkTargetSelector).GetMethod("TryEvaluateWorkTarget", BindingFlags.Instance | BindingFlags.NonPublic);
            int cases = 0;
            void Check(WorkTargetSelector source, GridPathSearchResult path, bool forced, bool expected)
            {
                object[] args = { target, path, FacilityWorkType.Repair, forced, default(WorkTargetCandidate) };
                bool found = (bool)evaluate.Invoke(source, args);
                var candidate = (WorkTargetCandidate)args[4];
                if (found != expected || expected && (!candidate.IsValid || candidate.WorkTypeId != BuiltInWorkTypeIds.Repair)
                    || !expected && (candidate.FailureKind != AIActionFailureKind.NoWork
                        || !candidate.FailureReason.Contains(nameof(FailureCode.EnvironmentWorkTargetUnavailable))))
                    throw new InvalidOperationException("Environment candidate result/failure changed: " + candidate.FailureReason);
                cases++;
            }
            Check(selector, null, false, true);
            estimateAllowed = false; Check(selector, null, false, false);
            estimateAllowed = true; routeAllowed = false;
            GridPathSearchResult path = world.Grid.SearchPath(Vector2Int.zero);
            if (path.GetMovePathTo(target.centerPos).Count() == 0)
                throw new InvalidOperationException("Environment route fixture needs a nonempty path.");
            Check(selector, path, false, false);
            routeAllowed = true; Check(selector, path, false, true);
            estimateAllowed = false; routeAllowed = false; Check(selector, path, true, true);
            Check(new WorkTargetSelector(work, null, null, null), null, false, true);
            return $"PASS_CANDIDATE_ENVIRONMENT_REUSE; cases={cases}; safe_blocked_real_route_forced_no_policy; live_input_changes=true";
        }
        finally { Object.DestroyImmediate(actor.gameObject); }
    }

    public static void RunDirectOrderCostsBatch()
    {
        var failures = new List<Exception>();
        foreach (string channel in new[] { "none", "activity", "mood", "both" })
        {
            try
            {
                VerifyDirectOrderCostThroughPriorityButton(channel);
                Debug.Log($"DIRECT_ORDER_COST_CASE={channel}; result=PASS");
            }
            catch (Exception exception)
            {
                failures.Add(exception);
                Debug.Log($"DIRECT_ORDER_COST_CASE={channel}; result=FAIL; reason={exception.Message}");
            }
        }
        if (failures.Count != 0)
            throw new AggregateException("Actual priority-button cost verification failed.", failures);
        Debug.Log("DIRECT_ORDER_COST_BATCH=PASS; cases=4; producer=StaffWorkPriorityPanel.Button.onClick");
    }

    public static void RunDirectOrderCostRegressionBatch()
    {
        var failures = new List<Exception>();
        try { RunDirectOrderCostsBatch(); }
        catch (Exception exception) { failures.Add(exception); }
        try
        {
            if (!RunAll(true)) throw new InvalidOperationException("Existing work priority scenarios failed.");
            Debug.Log("DIRECT_ORDER_PRIORITY_REGRESSION=PASS");
        }
        catch (Exception exception) { failures.Add(exception); }
        if (failures.Count != 0)
            throw new AggregateException("Direct-order cost regression failed.", failures);
        Debug.Log("DIRECT_ORDER_COST_REGRESSION_BATCH=PASS; groups=2");
    }

    private static void VerifyDirectOrderCostThroughPriorityButton(string faultChannel)
    {
        const string actionTag = "order:defer-cleaning";
        const string factorId = "identity:post-action:order:defer-cleaning";
        CharacterActor actor = null;
        GameObject panelObject = null;
        try
        {
            actor = CreateCharacter("Owner_Orc");
            actor.Progression.ApplyPreparedIdentity("Direct Order Cost Probe", "audit",
                new[] { 245 }, CharacterPotentialGrade.Ordinary, 245,
                autoChooseDrafts: false, ensureInitialDrafts: false);
            CharacterTraitSO trait = actor.Progression.ResolveSelectedTraits().Single(value => value.id == 245);
            string originalTrait = JsonUtility.ToJson(trait);
            var router = new CharacterIdentityRuleRouter();
            var costs = new CharacterDirectOrderCostPreviewService(router,
                new CharacterMoodPolicyService(router, new CharacterPersistentNeedRuntime(
                    new CharacterIdentityStateStore(), CharacterAiEditorTestDependencies.GameCalendar)));
            CharacterDirectOrderCostPreview preview = costs.Preview(actor, actionTag);
            if (!Mathf.Approximately(preview.MoodDelta, -2f)
                || !Mathf.Approximately(preview.StressDelta, 3f)
                || !preview.RuleIds.SequenceEqual(new[] { "post:defer-cleaning" }))
                throw new InvalidOperationException("The authored direct-order rule was not resolved exactly.");

            AbilityWork work = actor.GetAbility<AbilityWork>();
            work.SetWorkPriority(BuiltInWorkTypeIds.Clean, WorkPriorityLevel.Priority1);
            panelObject = new GameObject("Direct Order Priority Probe", typeof(RectTransform));
            panelObject.SetActive(false);
            var panel = panelObject.AddComponent<StaffWorkPriorityPanel>();
            var workforce = new StaffWorkforceSceneAdapter(CharacterAiEditorTestDependencies.WorldRegistry);
            panel.ConstructStaffWorkPriorityPanel(new StaffWorkPriorityPanelModelBuilder(
                new StaffWorkforceRuntimeQueryServiceAdapter(workforce,
                    new DungeonStory.Work.StaffWorkforceRuntimeQueryService(workforce))),
                new StaffWorkPriorityPanelUiFactory(TMPKoreanFontEditorResolver.CreateService()),
                new DungeonStory.Foundation.UnityUiClock());
            panel.ConstructStaffWorkPriorityArcane(
                BatchACoreSessionSaveDebugScenarios.DefaultInterfaceProxy.Create<ICharacterManaQuery>(),
                BatchACoreSessionSaveDebugScenarios.DefaultInterfaceProxy.Create<IArcaneOverchargeCommand>(),
                OffenseEditorTestDependencies.CreateCombatEquipmentRuntime(),
                CharacterAiEditorTestDependencies.NeutralPerformance);
            panel.ConstructStaffWorkPriorityIdentityCosts(costs);
            panel.Refresh();
            string cellName = $"Cell_{actor.GetInstanceID()}_{FacilityWorkType.Clean}";
            Button button = panelObject.GetComponentsInChildren<Button>(true)
                .Single(value => value.gameObject.name == cellName);
            int oldButtonId = button.GetInstanceID();
            CharacterLog log = actor.GetComponent<CharacterLog>();
            int ActivityCount() => log.ActivityEntries.Count(value =>
                value.ActionId == BuiltInWorkTypeIds.Clean.Value
                && value.OutcomeId == CharacterActivityOutcomes.Changed
                && value.ReasonCode == $"priority:{(int)WorkPriorityLevel.Priority2}");
            int activitiesBefore = ActivityCount();
            float stressBefore = actor.Lifecycle.ExpeditionRecovery.stress;
            int activityCalls = 0;
            int moodCalls = 0;
            int faultCalls = 0;
            void Fault(string channel)
            {
                if (channel == faultChannel || faultChannel == "both")
                {
                    faultCalls++;
                    throw new InvalidOperationException("direct-order-observer-fault:" + channel);
                }
            }
            Action<CharacterLogEntry> activity = entry =>
            {
                if (entry.Activity?.ActionId != BuiltInWorkTypeIds.Clean.Value
                    || entry.Activity.OutcomeId != CharacterActivityOutcomes.Changed
                    || entry.Activity.ReasonCode != $"priority:{(int)WorkPriorityLevel.Priority2}") return;
                activityCalls++;
                Fault("activity");
            };
            Action<CharacterMoodSnapshot> mood = _ =>
            {
                if (!actor.Mood.Factors.Any(value => value.Id == factorId)) return;
                moodCalls++;
                Fault("mood");
            };
            Exception observed = null;
            log.OnLogAdded += activity;
            actor.Stats.OnMoodChange += mood;
            try { button.onClick.Invoke(); }
            catch (Exception exception) { observed = exception; }
            finally
            {
                log.OnLogAdded -= activity;
                actor.Stats.OnMoodChange -= mood;
            }
            Exception[] errors = observed is AggregateException aggregate
                ? aggregate.Flatten().InnerExceptions.ToArray()
                : observed == null ? Array.Empty<Exception>() : new[] { observed };
            string[] expectedErrors = faultChannel == "none" ? Array.Empty<string>()
                : faultChannel == "both" ? new[] { "activity", "mood" } : new[] { faultChannel };
            bool exactError = faultCalls == expectedErrors.Length
                && errors.Select(value => value.Message).OrderBy(value => value, StringComparer.Ordinal)
                    .SequenceEqual(expectedErrors.Select(value => "direct-order-observer-fault:" + value)
                        .OrderBy(value => value, StringComparer.Ordinal));
            var facts = actor.Progression.NarrativeLedger.Facts.Where(value =>
                value.domain == CharacterNarrativeDomain.Mood && value.factId == factorId).ToArray();
            float stressDelta = actor.Lifecycle.ExpeditionRecovery.stress - stressBefore;
            int factors = actor.Mood.Factors.Count(value => value.Id == factorId);
            bool moodExact = factors == 1 && facts.Length == 1 && facts[0].count == 1
                && Mathf.Approximately(actor.Mood.Factors.Single(value => value.Id == factorId).Value, -2f)
                && Mathf.Approximately(facts[0].totalValue, -2f);
            bool priorityExact = work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Clean)
                == WorkPriorityLevel.Priority2;
            Debug.Log("DIRECT_ORDER_COST_WITNESS=" + Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                faultChannel, priorityExact, stressBefore, stressDelta, factors, moodExact,
                activityStored = ActivityCount() - activitiesBefore, activityCalls, moodCalls,
                faultCalls, exactError, errors = errors.Select(value => value.Message).ToArray(),
                authoredTraitUnchanged = JsonUtility.ToJson(trait) == originalTrait
            }));
            if (!priorityExact || !Mathf.Approximately(stressDelta, 3f) || !moodExact
                || ActivityCount() - activitiesBefore != 1 || activityCalls != 1 || moodCalls != 1
                || !exactError || JsonUtility.ToJson(trait) != originalTrait)
                throw new InvalidOperationException($"Priority cost was incomplete or duplicated after {faultChannel} notification.");

            // Each click is a new command, not a retry or a replay identity.
            Button nextButton = panelObject.GetComponentsInChildren<Button>(true)
                .Single(value => value.gameObject.name == cellName);
            if (nextButton.GetInstanceID() == oldButtonId)
                throw new InvalidOperationException("The priority UI did not refresh after the accepted command.");
            int nextActivitiesBefore = log.ActivityEntries.Count(value =>
                value.ActionId == BuiltInWorkTypeIds.Clean.Value
                && value.OutcomeId == CharacterActivityOutcomes.Changed
                && value.ReasonCode == $"priority:{(int)WorkPriorityLevel.Priority3}");
            nextButton.onClick.Invoke();
            var nextFact = actor.Progression.NarrativeLedger.Facts.Single(value =>
                value.domain == CharacterNarrativeDomain.Mood && value.factId == factorId);
            if (work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Clean) != WorkPriorityLevel.Priority3
                || !Mathf.Approximately(actor.Lifecycle.ExpeditionRecovery.stress - stressBefore, 6f)
                || nextFact.count != 2 || !Mathf.Approximately(nextFact.totalValue, -4f)
                || log.ActivityEntries.Count(value => value.ActionId == BuiltInWorkTypeIds.Clean.Value
                    && value.OutcomeId == CharacterActivityOutcomes.Changed
                    && value.ReasonCode == $"priority:{(int)WorkPriorityLevel.Priority3}") - nextActivitiesBefore != 1)
                throw new InvalidOperationException("The next real button command lost or duplicated its cost.");
            Debug.Log($"DIRECT_ORDER_NEXT_COMMAND=PASS; faultChannel={faultChannel}; stressDelta=6; moodCount=2; moodTotal=-4");

            if (faultChannel == "none")
            {
                work.SetWorkPriority(BuiltInWorkTypeIds.Clean, WorkPriorityLevel.Off);
                panel.Refresh();
                panelObject.GetComponentsInChildren<Button>(true)
                    .Single(value => value.gameObject.name == cellName).onClick.Invoke();
                WorkPriorityLevel previousOther = work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Operate);
                string otherCell = $"Cell_{actor.GetInstanceID()}_{FacilityWorkType.Operate}";
                panelObject.GetComponentsInChildren<Button>(true)
                    .Single(value => value.gameObject.name == otherCell).onClick.Invoke();
                var afterControls = actor.Progression.NarrativeLedger.Facts.Single(value =>
                    value.domain == CharacterNarrativeDomain.Mood && value.factId == factorId);
                if (work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Clean) != WorkPriorityLevel.Priority1
                    || work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Operate) != previousOther.Next()
                    || !Mathf.Approximately(actor.Lifecycle.ExpeditionRecovery.stress - stressBefore, 6f)
                    || afterControls.count != 2 || !Mathf.Approximately(afterControls.totalValue, -4f))
                    throw new InvalidOperationException("A non-deferred-cleaning priority change was charged.");
                Debug.Log("DIRECT_ORDER_ZERO_COST_BOUNDARIES=PASS; cleanOffToPriority1=true; otherWork=true");
            }
            if (JsonUtility.ToJson(trait) != originalTrait)
                throw new InvalidOperationException("A priority command mutated the authored trait.");
        }
        finally
        {
            if (panelObject != null) Object.DestroyImmediate(panelObject);
            if (actor != null) Object.DestroyImmediate(actor.gameObject);
        }
    }

    [MenuItem("DungeonStory/Debug/Character/Run P1 Work Priority Scenarios")]
    public static void RunFromMenu()
    {
        bool success = RunAll(true);
        if (!success)
        {
            Debug.LogError("P1 work priority scenarios failed.");
        }
    }

    public static bool RunAll(bool logSuccess)
    {
        List<string> errors = new List<string>();
        RunScenario("Urgent work overrides rest protection", VerifyUrgentWorkOverridesRestProtection, errors);
        RunScenario("Rest protection has hysteresis", VerifyRestProtectionHysteresis, errors);

        RunScenario("우선순위 기본값", VerifyPriorityDefaults, errors);
        RunScenario("꺼진 작업 제외", VerifyDisabledWorkIsExcluded, errors);
        RunScenario("종족/능력에 따른 작업 차이", VerifySpeciesWorkPreferenceChangesTarget, errors);
        RunScenario("파손 시설 긴급도", VerifyDamagedFacilityUrgency, errors);
        RunScenario("Undamaged repair is excluded", VerifyUndamagedRepairIsExcluded, errors);
        RunScenario("창고 재고 없으면 보충 작업 제외", VerifyRestockWithoutWarehouseSupplyIsExcluded, errors);
        RunScenario("피로 보호", VerifyFatigueProtection, errors);
        RunScenario("우선순위 UI 프리팹", VerifyPriorityPanelPrefab, errors);
        RunScenario("림월드식 우선순위 UI 매트릭스", VerifyPriorityPanelBuildsMatrix, errors);

        RunScenario("작업 지속은 AI bestAction 흔들림에 즉시 종료되지 않음", VerifyWorkContinuationIgnoresTransientBestActionLoss, errors);
        RunScenario("파손으로 중단된 운영은 완료로 집계하지 않음", VerifyInterruptedOperationIsNotCompleted, errors);
        RunScenario("진행 중 작업 우선순위 끄면 즉시 중단", VerifyDisablingCurrentWorkPriorityStopsWork, errors);
        RunScenario("상향한 최선 작업은 진행 중 작업을 재계획", VerifyRaisedBestPriorityReplansCurrentWork, errors);
        RunScenario("다른 작업 우선순위 변경은 진행 중 작업 유지", VerifyUnrelatedPriorityChangeKeepsCurrentWork, errors);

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
            Debug.Log("P1 work priority scenarios passed.");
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

    private static bool VerifyPriorityDefaults()
    {
        WorkPriorityProfile priorities = WorkPriorityProfile.CreateDefault();
        return WorkTypeCatalog.TryGet(BuiltInWorkTypeIds.Construct, out _)
            && priorities.GetPriority(BuiltInWorkTypeIds.Construct) == WorkPriorityLevel.Priority2
            && priorities.GetPriority(BuiltInWorkTypeIds.Operate) == WorkPriorityLevel.Priority1
            && priorities.GetPriority(BuiltInWorkTypeIds.Restock) == WorkPriorityLevel.Priority2
            && priorities.GetPriority(BuiltInWorkTypeIds.Research) == WorkPriorityLevel.Priority2
            && priorities.GetPriority(BuiltInWorkTypeIds.Craft) == WorkPriorityLevel.Priority2
            && priorities.GetPriority(BuiltInWorkTypeIds.Reception) == WorkPriorityLevel.Priority2
            && priorities.GetPriority(BuiltInWorkTypeIds.Rest) == WorkPriorityLevel.Priority3
            && WorkPriorityLevel.Priority1.Next() == WorkPriorityLevel.Priority2
            && WorkPriorityLevel.Priority3.Next() == WorkPriorityLevel.Off
            && WorkPriorityLevel.Off.Next() == WorkPriorityLevel.Priority1;
    }

    private static bool VerifyDisabledWorkIsExcluded()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject lab = world.Place("Q01_연구책상", new Vector2Int(2, 0));
        CharacterActor character = CreateCharacter("Owner_Vampire");
        AbilityWork work = character.GetAbility<AbilityWork>();

        work.SetWorkPriority(BuiltInWorkTypeIds.Operate, WorkPriorityLevel.Off);
        work.SetWorkPriority(BuiltInWorkTypeIds.Repair, WorkPriorityLevel.Off);
        work.SetWorkPriority(BuiltInWorkTypeIds.Research, WorkPriorityLevel.Off);

        bool valid = !work.TryAssignShop(world.Grid.SearchPath(Vector2Int.zero))
            && work.assignedShop == null
            && lab != null;

        Object.DestroyImmediate(character.gameObject);
        return valid;
    }

    private static bool VerifySpeciesWorkPreferenceChangesTarget()
    {
        DestroyScenarioResearchRuntimes();

        GameObject runtimeObject = new GameObject("Work Priority Research Runtime");
        WorkScenarioWorld world = null;
        CharacterActor orc = null;
        CharacterActor vampire = null;

        try
        {
            BlueprintResearchRuntime researchRuntime =
                runtimeObject.AddComponent<BlueprintResearchRuntime>();
            CharacterAiEditorTestDependencies.Inject(researchRuntime);
            researchRuntime.EnqueueBlueprint(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(
                "Assets/Resources/SO/Blueprint/P1/BP_SupportBasics.asset"));
            world = new WorkScenarioWorld(researchRuntime);
            // Training dummies expose Operate/Repair, not Guard. Compare two
            // authored, admissible jobs rather than expecting an unsupported one.
            BuildableObject guardPost = world.Place(
                "G01_경비초소책상",
                new Vector2Int(2, 0));
            BuildableObject lab = world.Place(
                "Q01_연구책상",
                new Vector2Int(6, 0));
            if (!guardPost.SupportsWork(BuiltInWorkTypeIds.Guard)
                || !lab.SupportsWork(BuiltInWorkTypeIds.Research))
                throw new InvalidOperationException("Species priority fixture requires real Guard and Research work capabilities.");
            GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);

            orc = CreateCharacter("Owner_Orc", researchRuntime);
            AbilityWork orcWork = orc.GetAbility<AbilityWork>();
            SetOnly(orcWork, BuiltInWorkTypeIds.Guard, BuiltInWorkTypeIds.Research);
            bool orcAssigned = orcWork.TryAssignShop(search);
            BuildableObject orcTarget = orcWork.assignedShop;

            Object.DestroyImmediate(orc.gameObject);
            orc = null;

            vampire = CreateCharacter("Owner_Vampire", researchRuntime);
            AbilityWork vampireWork = vampire.GetAbility<AbilityWork>();
            SetOnly(vampireWork, BuiltInWorkTypeIds.Guard, BuiltInWorkTypeIds.Research);
            bool vampireAssigned = vampireWork.TryAssignShop(search);
            BuildableObject vampireTarget = vampireWork.assignedShop;
            bool valid = orcAssigned
                && vampireAssigned
                && orcTarget == guardPost
                && vampireTarget == lab;

            if (!valid)
            {
                Debug.LogError(
                    $"Species work preference detail: " +
                    $"researchActive={researchRuntime.HasActiveResearch}, " +
                    $"guardPost={(guardPost != null ? guardPost.name : "null")}, " +
                    $"lab={(lab != null ? lab.name : "null")}, " +
                    $"guardPostGuard={guardPost != null && guardPost.SupportsWork(BuiltInWorkTypeIds.Guard)}, " +
                    $"labResearch={lab != null && lab.SupportsWork(BuiltInWorkTypeIds.Research)}, " +
                    $"labHasResearchWork={lab != null && lab.SupportsWork(BuiltInWorkTypeIds.Research) && researchRuntime.HasActiveResearch}, " +
                    $"orcAssigned={orcAssigned}, " +
                    $"vampireAssigned={vampireAssigned}, " +
                    $"orcTarget={(orcTarget != null ? orcTarget.name : "null")}, " +
                    $"vampireTarget={(vampireTarget != null ? vampireTarget.name : "null")}");
            }

            return valid;
        }
        finally
        {
            if (orc != null)
            {
                Object.DestroyImmediate(orc.gameObject);
            }
            if (vampire != null)
            {
                Object.DestroyImmediate(vampire.gameObject);
            }
            world?.Dispose();
            Object.DestroyImmediate(runtimeObject);
            DestroyScenarioResearchRuntimes();
        }
    }

    private static bool VerifyDamagedFacilityUrgency()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject normal = world.Place("R01_간이침대", new Vector2Int(2, 0));
        BuildableObject damaged = world.Place("R01_간이침대", new Vector2Int(6, 0));
        damaged.SetDamaged(true);

        CharacterActor slime = CreateCharacter("Owner_Slime");
        AbilityWork work = slime.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair);

        bool valid = work.TryAssignShop(world.Grid.SearchPath(Vector2Int.zero))
            && work.assignedShop == damaged
            && normal != null;

        Object.DestroyImmediate(slime.gameObject);
        return valid;
    }

    private static bool VerifyUndamagedRepairIsExcluded()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject normal = world.Place("R01_간이침대", new Vector2Int(2, 0));

        CharacterActor slime = CreateCharacter("Owner_Slime");
        AbilityWork work = slime.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair);

        bool structurallySupportsRepair =
            normal.CanAssignWork(BuiltInWorkTypeIds.Repair, out _);
        bool assigned = work.TryAssignWork(
            BuiltInWorkTypeIds.Repair,
            world.Grid.SearchPath(Vector2Int.zero));
        bool valid = !normal.IsDamaged
            && structurallySupportsRepair
            && !assigned
            && work.assignedShop == null;
        if (!valid)
        {
            Debug.Log(
                $"Undamaged repair diagnostics: damaged={normal.IsDamaged}; "
                + $"structurallySupportsRepair={structurallySupportsRepair}; "
                + $"assigned={assigned}; "
                + $"target={(work.assignedShop != null ? work.assignedShop.name : "none")}; "
                + $"registeredBuildings={CharacterAiEditorTestDependencies.WorldRegistry.Buildings.Count}");
        }

        Object.DestroyImmediate(slime.gameObject);
        return valid;
    }

    private static bool VerifyFatigueProtection()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        world.Place("Q01_연구책상", new Vector2Int(2, 0));
        CharacterActor vampire = CreateCharacter("Owner_Vampire");
        vampire.stats[CharacterCondition.SLEEP] = 0f;
        AbilityWork work = vampire.GetAbility<AbilityWork>();

        bool valid = work.ShouldUseRestProtection()
            && !work.TryAssignShop(world.Grid.SearchPath(Vector2Int.zero));

        Object.DestroyImmediate(vampire.gameObject);
        return valid;
    }

    private static bool VerifyRestProtectionHysteresis()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        world.Place("Q01_연구책상", new Vector2Int(2, 0));
        CharacterActor vampire = CreateCharacter("Owner_Vampire");
        AbilityWork work = vampire.GetAbility<AbilityWork>();

        vampire.stats[CharacterCondition.SLEEP] = 0f;
        bool enteredProtection = work.ShouldUseRestProtection();
        vampire.stats[CharacterCondition.SLEEP] = 20f;
        bool stillProtected = work.ShouldUseRestProtection()
            && !work.TryAssignShop(world.Grid.SearchPath(Vector2Int.zero));

        Object.DestroyImmediate(vampire.gameObject);
        return enteredProtection
            && stillProtected
            && work.assignedShop == null;
    }

    private static bool VerifyRestockWithoutWarehouseSupplyIsExcluded()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject shopBuilding = world.Place("S01_판매카운터", new Vector2Int(2, 0));
        BuildableObject warehouseBuilding = world.Place("L01_대형보관선반", new Vector2Int(8, 0));
        Shop shop = shopBuilding as Shop;
        IWarehouseFacility warehouse = warehouseBuilding as IWarehouseFacility;
        CharacterActor slime = CreateCharacter("Owner_Slime");
        AbilityWork work = slime.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Restock);

        try
        {
            ClearShopStock(shopBuilding);
            DrainWarehouse(warehouse);

            GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
            string failureReason = string.Empty;
            bool hasSupply = shop != null && shop.HasRestockSupply(new[] { warehouse }, out failureReason);
            bool assigned = work.TryAssignWork(BuiltInWorkTypeIds.Restock, search);

            bool valid = shop != null
                && shop.NeedsRestock
                && !hasSupply
                && !string.IsNullOrWhiteSpace(failureReason)
                && !assigned
                && work.assignedShop == null;
            if (!valid)
            {
                Debug.LogError(
                    $"Restock exclusion detail: shop={(shop != null)}, " +
                    $"needs={(shop != null && shop.NeedsRestock)}, " +
                    $"hasSupply={hasSupply}, reason={failureReason}, " +
                    $"assigned={assigned}, assignedShop={(work.assignedShop != null ? work.assignedShop.name : "null")}");
            }

            return valid;
        }
        finally
        {
            Object.DestroyImmediate(slime.gameObject);
        }
    }

    private static bool VerifyUrgentWorkOverridesRestProtection()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject damaged = world.Place("R01_간이침대", new Vector2Int(2, 0));
        damaged.SetDamaged(true);

        CharacterActor slime = CreateCharacter("Owner_Slime");
        slime.stats[CharacterCondition.SLEEP] = 0f;
        AbilityWork work = slime.GetAbility<AbilityWork>();
        SetOnly(work, BuiltInWorkTypeIds.Repair, BuiltInWorkTypeIds.Rest);

        GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
        bool restProtectionBegan = work.ShouldUseRestProtection();
        // Isolate minimum-rest protection from an unmet physiological need.
        // Urgent work may bypass the former while routine recovery retains priority.
        slime.stats[CharacterCondition.SLEEP] = 100f;
        bool restProtectionBlocksNormalStart = restProtectionBegan
            && work.ShouldUseRestProtection()
            && !work.CanStartWorkAction();
        bool urgentStartAllowed = work.CanStartWorkAction(BuiltInWorkTypeIds.Repair, search);
        bool assigned = work.TryAssignWork(BuiltInWorkTypeIds.Repair, search)
            && work.assignedShop == damaged;
        bool valid = restProtectionBlocksNormalStart
            && urgentStartAllowed
            && assigned;

        Object.DestroyImmediate(slime.gameObject);
        return valid;
    }

    private static bool VerifyPriorityPanelPrefab()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/UI/StaffWorkPriorityPanel.prefab");
        return prefab != null
            && prefab.GetComponent<StaffWorkPriorityPanel>() != null;
    }

    private static bool VerifyPriorityPanelBuildsMatrix()
    {
        GameObject panelObject = null;
        CharacterActor orc = null;
        CharacterActor worker = null;

        try
        {
            panelObject = new GameObject(
                "Work Priority Matrix Test",
                typeof(RectTransform));
            StaffWorkPriorityPanel panel =
                panelObject.AddComponent<StaffWorkPriorityPanel>();
            StaffWorkforceSceneAdapter workforceScene = new(
                CharacterAiEditorTestDependencies.WorldRegistry);
            panel.ConstructStaffWorkPriorityPanel(
                new StaffWorkPriorityPanelModelBuilder(
                    new StaffWorkforceRuntimeQueryServiceAdapter(
                        workforceScene,
                        new DungeonStory.Work.StaffWorkforceRuntimeQueryService(
                            workforceScene))),
                new StaffWorkPriorityPanelUiFactory(
                    TMPKoreanFontEditorResolver.CreateService()),
                new DungeonStory.Foundation.UnityUiClock());
            panel.ConstructStaffWorkPriorityArcane(
                BatchACoreSessionSaveDebugScenarios.DefaultInterfaceProxy
                    .Create<ICharacterManaQuery>(),
                BatchACoreSessionSaveDebugScenarios.DefaultInterfaceProxy
                    .Create<IArcaneOverchargeCommand>(),
                OffenseEditorTestDependencies.CreateCombatEquipmentRuntime(),
                CharacterAiEditorTestDependencies.NeutralPerformance);
            orc = CreateCharacter("Owner_Orc");
            worker = CreateRegularWorker(
                "Assets/Resources/SO/Character/Customer_Vampire.asset");
            AbilityWork orcWork = orc.GetAbility<AbilityWork>();
            AbilityWork workerWork = worker.GetAbility<AbilityWork>();

            panel.Refresh();
            Button[] buttons = panelObject.GetComponentsInChildren<Button>(true);
            int buttonCount = buttons.Length;
            string[] buttonNames = buttons
                .Where((button) => button != null)
                .Select((button) => button.gameObject.name)
                .Take(12)
                .ToArray();
            Dictionary<AbilityWork, WorkPriorityLevel> beforeByWorker = new[]
                {
                    orcWork,
                    workerWork
                }
                .Where((work) => work != null)
                .Distinct()
                .ToDictionary(
                    (work) => work,
                    (work) => work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Operate));

            Button operateButton = buttons.FirstOrDefault((button) =>
                button != null
                && button.gameObject.name.Contains($"_{FacilityWorkType.Operate}"));
            bool hadOperateButton = operateButton != null;
            string operateButtonName = hadOperateButton ? operateButton.gameObject.name : "null";
            if (operateButton != null)
            {
                operateButton.onClick.Invoke();
            }

            bool anyOperatePriorityChanged = beforeByWorker.Any((pair) =>
                pair.Key.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Operate) == pair.Value.Next());
            int requiredCells = WorkTaskCatalog.Definitions.Count * 2;
            bool valid = panel.VisibleWorkerCount >= 2
                && panel.VisibleCellCount >= requiredCells
                && buttonCount >= requiredCells
                && hadOperateButton
                && orcWork != null
                && anyOperatePriorityChanged
                && worker != null;

            if (!valid)
            {
                Debug.LogError(
                    $"Priority panel matrix detail: " +
                    $"visibleWorkers={panel.VisibleWorkerCount}, " +
                    $"visibleCells={panel.VisibleCellCount}, " +
                    $"requiredCells={requiredCells}, " +
                    $"buttons={buttonCount}, " +
                    $"operateButton={operateButtonName}, " +
                    $"operateChanged={anyOperatePriorityChanged}, " +
                    $"buttonNames={string.Join(", ", buttonNames)}");
            }

            return valid;
        }
        finally
        {
            if (orc != null)
            {
                Object.DestroyImmediate(orc.gameObject);
            }
            if (worker != null)
            {
                Object.DestroyImmediate(worker.gameObject);
            }
            if (panelObject != null)
            {
                Object.DestroyImmediate(panelObject);
            }
        }
    }

    private static void DestroyScenarioResearchRuntimes()
    {
        foreach (BlueprintResearchRuntime runtime in Object.FindObjectsByType<BlueprintResearchRuntime>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None))
        {
            if (runtime != null && runtime.name == "Work Priority Research Runtime")
            {
                Object.DestroyImmediate(runtime.gameObject);
            }
        }
    }

    private static bool VerifyWorkContinuationIgnoresTransientBestActionLoss()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject training = world.Place("T01_훈련허수아비", new Vector2Int(2, 0));
        CharacterActor worker = CreateCharacter("Owner_Slime");
        AbilityWork work = worker.GetAbility<AbilityWork>();

        try
        {
            if (!work.TryAssignWorkTarget(training, BuiltInWorkTypeIds.Operate, world.Grid.SearchPath(worker.GetNowXY())))
            {
                return false;
            }

            work.isWorking = true;
            worker.ai.SetSelectedActionForDebug(null);

            var routine = work.CheckActionWork();
            bool yielded = routine.MoveNext();
            bool stillWorkingAfterFirstTick = yielded && work.isWorking;

            work.isWorking = false;
            return training != null
                && stillWorkingAfterFirstTick;
        }
        finally
        {
            Object.DestroyImmediate(worker.gameObject);
        }
    }

    private static bool VerifyDisablingCurrentWorkPriorityStopsWork()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject training = world.Place("T01_훈련허수아비", new Vector2Int(2, 0));
        CharacterActor worker = CreateCharacter("Owner_Slime");
        AbilityWork work = worker.GetAbility<AbilityWork>();

        try
        {
            bool assigned = work.TryAssignWorkTarget(
                training,
                BuiltInWorkTypeIds.Operate,
                world.Grid.SearchPath(worker.GetNowXY()));
            work.isWorking = true;
            worker.ai.SetSelectedActionForDebug(new AIAction(
                AssetDatabase.LoadAssetAtPath<AIWork>("Assets/Resources/SO/AI/Action/Work.asset"),
                AIActionPlan.AtDestination(training)));
            worker.ai.SetDecisionPendingForDebug(false);

            work.SetWorkPriority(BuiltInWorkTypeIds.Operate, WorkPriorityLevel.Off);

            return assigned
                && !work.isWorking
                && work.assignedShop == null
                && !work.AssignedWorkTypeId.IsValid
                && worker.ai.bestAction == null
                && worker.ai.isBestActionEnd;
        }
        finally
        {
            Object.DestroyImmediate(worker.gameObject);
        }
    }

    private static bool VerifyUnrelatedPriorityChangeKeepsCurrentWork()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject training = world.Place("T01_훈련허수아비", new Vector2Int(2, 0));
        CharacterActor worker = CreateCharacter("Owner_Slime");
        AbilityWork work = worker.GetAbility<AbilityWork>();

        try
        {
            bool assigned = work.TryAssignWorkTarget(
                training,
                BuiltInWorkTypeIds.Operate,
                world.Grid.SearchPath(worker.GetNowXY()));
            work.isWorking = true;

            work.SetWorkPriority(BuiltInWorkTypeIds.Research, WorkPriorityLevel.Off);

            bool valid = assigned
                && work.isWorking
                && work.assignedShop == training
                && work.AssignedWorkTypeId == BuiltInWorkTypeIds.Operate;
            work.isWorking = false;
            return valid;
        }
        finally
        {
            Object.DestroyImmediate(worker.gameObject);
        }
    }

    private static bool VerifyInterruptedOperationIsNotCompleted()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject training = world.Place("T01_훈련허수아비", new Vector2Int(2, 0));
        CharacterActor worker = CreateCharacter("Owner_Slime");
        AbilityWork work = worker.GetAbility<AbilityWork>();

        try
        {
            if (training == null
                || !work.TryAssignWorkTarget(
                    training,
                    BuiltInWorkTypeIds.Operate,
                    world.Grid.SearchPath(worker.GetNowXY())))
            {
                return false;
            }

            work.isWorking = true;
            var routine = work.CheckActionWork();
            bool beganWork = routine.MoveNext() && work.isWorking;

            training.SetDamaged(true);
            bool yieldedAfterDamage = routine.MoveNext();
            PropertyInfo completionProperty = typeof(AbilityWork).GetProperty(
                "LastWorkRunCompleted",
                BindingFlags.Instance | BindingFlags.NonPublic);
            bool markedCompleted = completionProperty != null
                && (bool)completionProperty.GetValue(work);

            return beganWork
                && !yieldedAfterDamage
                && !work.isWorking
                && !markedCompleted;
        }
        finally
        {
            Object.DestroyImmediate(worker.gameObject);
        }
    }

    private static bool VerifyRaisedBestPriorityReplansCurrentWork()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject training = world.Place("T01_훈련허수아비", new Vector2Int(2, 0));
        BuildableObject damaged = world.Place("R01_간이침대", new Vector2Int(6, 0));
        damaged.SetDamaged(true);
        CharacterActor worker = CreateCharacter("Owner_Slime");
        AbilityWork work = worker.GetAbility<AbilityWork>();
        GridPathSearchResult search = world.Grid.SearchPath(worker.GetNowXY());

        try
        {
            work.WorkPriorities.SetPriority(BuiltInWorkTypeIds.Operate, WorkPriorityLevel.Priority3);
            work.WorkPriorities.SetPriority(BuiltInWorkTypeIds.Repair, WorkPriorityLevel.Priority2);
            bool assigned = work.TryAssignWorkTarget(
                training,
                BuiltInWorkTypeIds.Operate,
                search);
            work.isWorking = true;
            worker.ai.SetSelectedActionForDebug(new AIAction(
                AssetDatabase.LoadAssetAtPath<AIWork>("Assets/Resources/SO/AI/Action/Work.asset"),
                AIActionPlan.AtDestination(training)));
            worker.ai.SetDecisionPendingForDebug(false);

            work.SetWorkPriority(
                BuiltInWorkTypeIds.Repair,
                WorkPriorityLevel.Priority1,
                search);

            bool valid = assigned
                && damaged.IsDamaged
                && !work.isWorking
                && work.assignedShop == null
                && !work.AssignedWorkTypeId.IsValid
                && worker.ai.bestAction == null
                && worker.ai.isBestActionEnd;
            if (!valid)
            {
                bool repairFound = work.TryGetBestWorkCandidate(
                    BuiltInWorkTypeIds.Repair,
                    search,
                    out WorkTargetCandidate repairCandidate);
                bool overallFound = work.TryGetBestAnyWorkCandidate(
                    search,
                    out WorkTargetCandidate overallCandidate);
                Debug.LogError(
                    $"Raised priority replan detail: assigned={assigned}, " +
                    $"damaged={damaged.IsDamaged}, working={work.isWorking}, " +
                    $"assignedType={work.AssignedWorkTypeId}, " +
                    $"assignedTarget={(work.assignedShop != null ? work.assignedShop.name : "none")}, " +
                    $"repair={repairFound}:{WorkTargetCandidateRuntimeAdapter.ResolveBuilding(repairCandidate)?.name}:{repairCandidate.Score:0.##}, " +
                    $"overall={overallFound}:{overallCandidate.WorkTypeId}:{WorkTargetCandidateRuntimeAdapter.ResolveBuilding(overallCandidate)?.name}:{overallCandidate.Score:0.##}, " +
                    $"bestAction={(worker.ai.bestAction != null ? worker.ai.bestAction.actionset?.name : "none")}, " +
                    $"actionEnded={worker.ai.isBestActionEnd}");
            }

            return valid;
        }
        finally
        {
            Object.DestroyImmediate(worker.gameObject);
        }
    }

    private static void SetOnly(AbilityWork work, params WorkTypeId[] enabledTypes)
    {
        foreach (WorkTypeDefinition definition in WorkTaskCatalog.Definitions)
        {
            WorkTypeId workTypeId = definition.WorkTypeId;
            work.SetWorkPriority(workTypeId, enabledTypes.Contains(workTypeId)
                ? WorkPriorityLevel.Priority1
                : WorkPriorityLevel.Off);
        }
    }

    private static void ClearShopStock(BuildableObject building)
    {
        if (building is Shop shop)
        {
            shop.DebugClearStock();
        }
    }

    private static void DrainWarehouse(IWarehouseFacility warehouse)
    {
        if (warehouse == null || warehouse.Inventory == null)
        {
            return;
        }

        foreach (StockCategoryDefinition definition in
                 ((IStockCategoryDefinitionCatalog)CharacterAiEditorTestDependencies.AuthoredGameplay).All)
        {
            StockCategory category = definition.Category;
            warehouse.Inventory.ConsumePhysicalStockForTest(category, int.MaxValue);
        }
    }

    private static CharacterActor CreateCharacter(
        string ownerAssetName,
        BlueprintResearchRuntime researchRuntime = null)
    {
        CharacterSO data = AssetDatabase.LoadAssetAtPath<CharacterSO>(
            $"Assets/Resources/SO/Character/Owners/{ownerAssetName}.asset");

        return CreateCharacter(data, ownerAssetName, researchRuntime, regularWorker: false);
    }

    private static CharacterActor CreateRegularWorker(string assetPath)
    {
        CharacterSO data = AssetDatabase.LoadAssetAtPath<CharacterSO>(assetPath);
        return CreateCharacter(data, "Work Priority Regular Worker", null, regularWorker: true);
    }

    private static CharacterActor CreateCharacter(
        CharacterSO data,
        string objectName,
        BlueprintResearchRuntime researchRuntime,
        bool regularWorker)
    {
        GameObject obj = new GameObject(objectName);

        obj.AddComponent<SpriteRenderer>();
        obj.AddComponent<CharacterActor>();
        obj.AddComponent<AbilityMove>();
        obj.AddComponent<AbilityWork>();
        AIBrain brain = obj.AddComponent<AIBrain>();
        brain.availableActions = AiDebugScenarioActionFactory.CreateStaffActions();

        if (researchRuntime != null)
        {
            CharacterAiEditorTestDependencies.Inject(obj, researchRuntime);
        }
        else
        {
            CharacterAiEditorTestDependencies.Inject(obj);
        }
        CharacterActor character = obj.GetComponent<CharacterActor>();
        typeof(CharacterActor)
            .GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.Invoke(character, null);
        character.RefreshAbilityCache();
        character.Initialization(data);
        if (regularWorker)
        {
            character.Identity.SetCharacterType(CharacterType.NPC);
        }
        character.SetLifecycleState(CharacterLifecycleState.Active);
        return character;
    }

    private sealed class WorkScenarioWorld : IDisposable
    {
        private readonly List<GameObject> objects = new List<GameObject>();
        private readonly BlueprintResearchRuntime researchRuntime;

        public WorkScenarioWorld(BlueprintResearchRuntime researchRuntime = null)
        {
            this.researchRuntime = researchRuntime;
            Grid = new Grid(12, 1);
            for (int x = 0; x < Grid.width; x++)
            {
                Grid.RegisterOccupant(
                    new TestHallwayOccupant(),
                    GridLayer.Hallway,
                    new List<Vector2Int> { new Vector2Int(x, 0) },
                    false);
            }
        }

        public Grid Grid { get; }

        public BuildableObject Place(string assetName, Vector2Int position)
        {
            BuildingSO buildingData = AssetDatabase.LoadAssetAtPath<BuildingSO>(
                $"Assets/Resources/SO/Building/Modular/{assetName}.asset");
            GridBuildingFactory factory = new GridBuildingFactory();
            BuildableObject building = factory.Create(Grid, buildingData, position);
            objects.Add(building.gameObject);
            if (researchRuntime != null)
            {
                CharacterAiEditorTestDependencies.Inject(building, researchRuntime);
            }
            else
            {
                CharacterAiEditorTestDependencies.Inject(building);
            }
            if (building is Shop shop)
            {
                CharacterAiEditorTestDependencies.InjectShop(shop);
            }
            building.SetGrid(Grid);
            building.Initialization(buildingData, position);
            Grid.RegisterOccupant(
                building,
                buildingData.Placement.Layer,
                buildingData.GetGridPosList(position),
                buildingData.Placement.IsMovement);
            return building;
        }

        public void Dispose()
        {
            foreach (GameObject obj in objects.Where((obj) => obj != null))
            {
                Object.DestroyImmediate(obj);
            }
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
