using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class StaffDutyDebugScenarios
{
    public static void VerifyActionObserverFocused()
    {
        CharacterActor staff = CreateStaff("B98 Expedition Observer", withShopping: false, withWorkAction: false);
        var entries = new List<CharacterLogEntry>();
        var transitions = new List<CharacterExpeditionPresenceChangedEvent>();
        staff.OnLogAdded += entries.Add;
        using IDisposable subscription = CharacterAiEditorTestDependencies.GameEvents
            .Subscribe<CharacterExpeditionPresenceChangedEvent>(value =>
            {
                if (ReferenceEquals(value.Actor, staff))
                {
                    if (staff.IsOnExpedition != value.OnExpedition)
                        throw new InvalidOperationException("Expedition fact preceded its owner state.");
                    transitions.Add(value);
                }
            });
        try
        {
            if (!staff.BeginExpedition() || !staff.IsOnExpedition
                || staff.BeginExpedition() || transitions.Count != 1)
                throw new InvalidOperationException("Actual departure failed or duplicated its transition.");
            staff.EndExpedition(alive: true);
            var expedition = entries.Where(value => value.Activity?.ActionId == "expedition").ToArray();
            if (staff.IsOnExpedition || transitions.Count != 2
                || expedition.Length != 2
                || expedition[0].Activity.FactText != "원정 출발"
                || expedition[1].Activity.FactText != "원정 복귀")
                throw new InvalidOperationException("Actual return did not preserve expedition activity payloads.");

            var macro = new CharacterAiMacroDecisionRunner((_, _, _) =>
                throw new InvalidOperationException("Unexpected macro action selection."));
            int before = entries.Count(value => value.Activity?.ActionId == "macro:complain");
            macro.RunComplain(staff, staff.Blackboard, new CharacterMacroGoal
            { type = CharacterMacroGoalType.Complain, reason = "qa-complaint" });
            var complaints = entries.Where(value => value.Activity?.ActionId == "macro:complain").ToArray();
            if (complaints.Length != before + 1
                || complaints[^1].Activity.FactText != "불만을 표현함: qa-complaint")
                throw new InvalidOperationException("Actual macro complaint missed its activity observer.");

            var events = new DungeonStory.Foundation.GameEventBus();
            using var observer = new CharacterActionActivityObserver(events);
            var fact = new CharacterExpeditionPresenceChangedEvent(staff, true);
            int count = entries.Count;
            observer.Initialize(); observer.Initialize(); events.Publish(fact);
            if (entries.Count != count + 1) throw new InvalidOperationException("Action observer subscribed twice.");
            observer.Dispose(); events.Publish(fact);
            if (entries.Count != count + 1) throw new InvalidOperationException("Disposed action observer still emitted.");
            observer.Initialize(); events.Publish(fact);
            if (entries.Count != count + 2) throw new InvalidOperationException("Action observer did not reconnect.");
            Debug.Log("B98_ACTION_OBSERVER_ACTUAL_EXPEDITION_COMPLAINT_AND_LIFETIME=PASS");
        }
        finally
        {
            staff.OnLogAdded -= entries.Add;
            Object.DestroyImmediate(staff.gameObject);
        }
    }

    [MenuItem("DungeonStory/Debug/Character/Run P1 Staff Duty Scenarios")]
    public static void RunFromMenu()
    {
        bool success = RunAll(true);
        if (!success)
        {
            Debug.LogError("P1 staff duty scenarios failed.");
        }
    }

    public static void RunForBatchMode()
    {
        bool success = RunAll(true);
        if (Application.isBatchMode)
        {
            EditorApplication.Exit(success ? 0 : 1);
        }
    }

    public static void RunWorkControlObserversForBatchMode()
    {
        if (!Application.isBatchMode)
            throw new InvalidOperationException("Work-control verification requires isolated batch mode.");
        List<string> errors = new();
        RunScenario("Actual duty commands reach the activity observer once", VerifyWorkControlObserverDelivery, errors);
        RunScenario("Fatigue still changes the actual duty state", VerifyWorkFatigueTriggersOffDuty, errors);
        RunScenario("Hunger interrupts without forcing off-duty", VerifyHungerInterruptsWithoutForcingOffDuty, errors);
        foreach (string error in errors) Debug.LogError(error);
        Debug.Log("WORK_CONTROL_OBSERVERS=" + (errors.Count == 0 ? "PASS" : "FAIL")
            + "; scenarios=3; scope=controlled-owner-not-natural-AI-or-whole-save");
        EditorApplication.Exit(errors.Count == 0 ? 0 : 1);
    }

    private static bool VerifyWorkControlObserverDelivery()
    {
        CharacterActor staff = CreateStaff("Work Control Observer", withShopping: false, withWorkAction: false);
        AbilityWork work = staff.GetAbility<AbilityWork>();
        CharacterId characterId = CharacterPersistentIdentity.Require(staff);
        List<WorkControlChangedEvent> events = new();
        List<CharacterLogEntry> entries = new();
        staff.OnLogAdded += entries.Add;
        using IDisposable subscription = CharacterAiEditorTestDependencies.GameEvents
            .Subscribe<WorkControlChangedEvent>(value =>
            {
                if (value.Character.Equals(characterId)) events.Add(value);
            });
        try
        {
            work.BeginOffDuty("qa-duty-reason");
            bool first = work.IsOffDuty && events.Count == 1 && entries.Count == 1
                && events[0].Transition == WorkControlTransition.DutyOffDutyStarted
                && entries[0].Activity.ActorId == characterId.Value
                && entries[0].Activity.KindId == CharacterActivityKinds.Duty
                && entries[0].Activity.OutcomeId == CharacterActivityOutcomes.Departed
                && entries[0].Activity.ReasonCode == "qa-duty-reason"
                && entries[0].Activity.FactText == "비번 시작: qa-duty-reason";
            work.BeginOffDuty("qa-duty-reason");
            WorkControlChangedEvent.PublishAssigned(staff, WorkControlTransition.AssignedWorkStarted);
            WorkControlChangedEvent.PublishAssigned(staff, WorkControlTransition.AssignedWorkStopped);
            bool noDuplicateOrUnassigned = events.Count == 1 && entries.Count == 1;
            work.PrepareForExpedition();
            bool returned = !work.IsOffDuty && events.Count == 2 && entries.Count == 2
                && events[1].Transition == WorkControlTransition.DutyExpeditionPrepared
                && entries[1].Activity.ActorId == characterId.Value
                && entries[1].Activity.KindId == CharacterActivityKinds.Duty
                && entries[1].Activity.OutcomeId == CharacterActivityOutcomes.Changed
                && entries[1].Activity.ReasonCode == "expedition-preparation"
                && entries[1].Activity.FactText == "원정 준비: 작업 해제";
            Debug.Log($"WORK_CONTROL_DELIVERY first={first}; duplicateAndUnassigned={noDuplicateOrUnassigned}; "
                + $"returned={returned}; facts={events.Count}; activities={entries.Count}");
            return first && noDuplicateOrUnassigned && returned;
        }
        finally
        {
            staff.OnLogAdded -= entries.Add;
            Object.DestroyImmediate(staff.gameObject);
        }
    }

    public static void RunOffDutyActionConfigurationForBatchMode()
    {
        if (!Application.isBatchMode)
        {
            throw new InvalidOperationException("Staff action configuration verification requires isolated batch mode.");
        }
        List<string> errors = new List<string>();
        RunScenario("Fresh staff gets one off-duty visit action", VerifyStaffBrainAddsOffDutyActions, errors);
        RunScenario("On-duty staff excludes visitor look-around", VerifyOnDutyStaffDoesNotUseLookAround, errors);
        RunScenario("Owner excludes discretionary shopping", VerifyOwnerSelfCareActionPolicy, errors);
        RunScenario("Staff visits do not create retail revenue", VerifyOffDutyStaffDoesNotCreateRevenue, errors);
        foreach (string error in errors) Debug.LogError(error);
        Debug.Log("STAFF_OFF_DUTY_ACTION_CONFIGURATION=" + (errors.Count == 0 ? "PASS" : "FAIL"));
        EditorApplication.Exit(errors.Count == 0 ? 0 : 1);
    }

    public static void RunRoutineAdmissionForBatchMode()
    {
        if (!Application.isBatchMode)
            throw new InvalidOperationException("Routine admission verification requires isolated batch mode.");
        if (!VerifyRoutineAdmission() || !VerifyWorkerInitialCondition() || !VerifyCriticalFatigueEntersOffDuty()
            || !VerifyEmergencyCanInterruptOffDuty() || !VerifyHungerInterruptsWithoutForcingOffDuty())
            throw new InvalidOperationException("Routine admission or existing duty/priority contract failed.");
        CharacterAiNaturalnessDebugScenarios.RunRoutineNeedRecoveryFromCommandLine();
        Debug.Log("ROUTINE_NEED_ADMISSION=PASS; six needs/autonomous urgent fallback; existing critical fatigue/explicit urgent/live hunger/owner recovery and physical meal admission preserved");
        EditorApplication.Exit(0);
    }

    private static bool VerifyRoutineAdmission()
    {
        UnityEngine.Localization.Settings.LocalizationSettings.InitializationOperation.WaitForCompletion();
        var previousLocale = UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale;
        try
        {
            UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale =
                UnityEngine.Localization.Settings.LocalizationSettings.AvailableLocales.Locales
                    .Single(locale => locale.Identifier.Code == "ko");
            CharacterCondition[] needs = { CharacterCondition.HUNGER, CharacterCondition.THIRST,
                CharacterCondition.SLEEP, CharacterCondition.FUN, CharacterCondition.EXCRETION, CharacterCondition.HYGIENE };
            int cases = 0;
            foreach (CharacterCondition condition in new[] { CharacterCondition.HYGIENE, CharacterCondition.HUNGER,
                CharacterCondition.THIRST, CharacterCondition.SLEEP, CharacterCondition.EXCRETION, CharacterCondition.FUN })
            {
                CharacterActor staff = CreateStaff("Routine admission " + condition, withShopping: true, withWorkAction: true);
                try
                {
                    Reset(staff);
                    var work = staff.GetAbility<AbilityWork>();
                    var response = staff.Stats.GetNeedResponse(condition);
                    staff.stats[condition] = response.routineStart - 1f;
                    var preview = work.CaptureWorkStartDiagnostics();
                    Check(!preview.CanStartByDutyGate && !work.RequiresRoutineNeedRecovery(condition),
                        "Admission preview admitted the need or mutated its recovery owner: " + condition);
                    bool admitted = work.CanStartWorkAction();
                    if (admitted)
                    {
                        bool immediatelyInterrupted = work.ShouldInterruptCurrentWork(out string reason);
                        throw new InvalidOperationException($"ROUTINE_ADMISSION_MISMATCH condition={condition}; admitted={admitted}; immediatelyInterrupted={immediatelyInterrupted}; reason={reason}");
                    }
                    Check(work.RequiresRoutineNeedRecovery(condition) && !work.IsOffDuty
                        && !work.LastWorkRunInterruptedForRoutineNeed,
                        "Admission failed without recovery intent or fabricated a work interruption: " + condition);
                    Check(!work.CanStartAnyWorkAction(null)
                        && !work.CanStartWorkAction(BuiltInWorkTypeIds.Refuel, null),
                        "Routine recovery was bypassed by a work-kind gate: " + condition);
                    staff.stats[condition] = (response.routineStart + response.resumeTarget) * 0.5f;
                    Check(!work.CanStartWorkAction() && work.RequiresRoutineNeedRecovery(condition),
                        "Partial recovery admitted work: " + condition);
                    staff.stats[condition] = response.resumeTarget;
                    Check(work.CanStartWorkAction() && !work.RequiresRoutineNeedRecovery(condition),
                        "Exact recovery did not reopen work admission: " + condition);
                    cases++;
                }
                finally { Object.DestroyImmediate(staff.gameObject); }
            }
            using (WorkScenarioWorld world = new WorkScenarioWorld())
            {
                BuildableObject damaged = world.Place("R01_간이침대", new Vector2Int(2, 0));
                damaged.SetDamaged(true);
                CharacterActor staff = CreateStaff("Routine admission urgent candidate", withShopping: true, withWorkAction: true);
                try
                {
                    Reset(staff);
                    var work = staff.GetAbility<AbilityWork>();
                    work.SetWorkPriority(BuiltInWorkTypeIds.Repair, WorkPriorityLevel.Priority1);
                    GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
                    Check(work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Repair, search, out var urgent)
                        && urgent.UrgencyScore >= 60f && work.PriorityWorkTarget == null,
                        "Routine fallback fixture did not expose a real autonomous urgent candidate.");
                    staff.stats[CharacterCondition.HYGIENE] = staff.Stats.GetNeedResponse(CharacterCondition.HYGIENE).routineStart - 1f;
                    Check(!work.CanStartWorkAction(BuiltInWorkTypeIds.Repair, search),
                        "Fresh routine recovery was bypassed by the autonomous urgent candidate fallback.");
                    cases++;
                }
                finally { Object.DestroyImmediate(staff.gameObject); }
            }
            Debug.Log($"ROUTINE_NEED_ADMISSION_CASES=PASS; cases={cases}");
            return true;

            void Reset(CharacterActor actor)
            {
                foreach (var need in needs) actor.stats[need] = 100f;
                actor.stats[CharacterCondition.MOOD] = 100f;
                actor.GetAbility<AbilityWork>().SetDutyState(AbilityWork.DutyState.OnDuty);
            }
            void Check(bool condition, string detail)
            { if (!condition) throw new InvalidOperationException(detail); }
        }
        finally { UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale = previousLocale; }
    }

    public static bool RunAll(bool logSuccess)
    {
        List<string> errors = new List<string>();

        RunScenario("Recruited staff cancels customer exit behavior", VerifyRecruitedStaffCancelsCustomerExit, errors);
        RunScenario("Spawner exit handoff preserves recruited staff", VerifySpawnerExitHandoffPreservesRecruitedStaff, errors);
        RunScenario("On-duty injured expedition staff can use recovery rest", VerifyOnDutyExpeditionRecoveryRest, errors);

        RunScenario("직원 초기 컨디션 보정", VerifyWorkerInitialCondition, errors);
        RunScenario("근무 피로로 비번 전환", VerifyWorkFatigueTriggersOffDuty, errors);
        RunScenario("Critical fatigue enters off-duty instead of stuck rest protection", VerifyCriticalFatigueEntersOffDuty, errors);
        RunScenario("비번 방문 사이클 시작", VerifyOffDutyVisitCycle, errors);
        RunScenario("직원 AI 비번 행동 보강", VerifyStaffBrainAddsOffDutyActions, errors);
        RunScenario("업무 중 직원 구경 행동 제외", VerifyOnDutyStaffDoesNotUseLookAround, errors);
        RunScenario("Owner keeps self-care but excludes discretionary visitor actions", VerifyOwnerSelfCareActionPolicy, errors);
        RunScenario("비번 직원 매출 제외", VerifyOffDutyStaffDoesNotCreateRevenue, errors);
        RunScenario("긴급 작업이 비번을 중단", VerifyEmergencyCanInterruptOffDuty, errors);

        RunScenario("Hunger interrupts work without forcing off-duty", VerifyHungerInterruptsWithoutForcingOffDuty, errors);
        RunScenario("Routine need admission waits for owner recovery", VerifyRoutineAdmission, errors);
        RunScenario("비번 대기는 허기를 회복하지 않음", VerifyWaitDoesNotRecoverHunger, errors);
        RunScenario("업무 중 대기 직원의 순환 배회 경로", VerifyOnDutyWaitCanWander, errors);
        RunScenario("On-duty wait selects dungeon wander", VerifyOnDutyWaitSelectsDungeonWander, errors);
        RunScenario("Idle wander can use valid stairs", VerifyIdleWanderCanUseValidStairs, errors);
        RunScenario("Off-duty wait can wander", VerifyOffDutyWaitCanWander, errors);
        RunScenario("Occupied work wait uses dungeon wander", VerifyOccupiedWorkWaitUsesDungeonWander, errors);
        RunScenario("NPC로 승격된 직원은 직원 AI 규칙 적용", VerifyPromotedNpcWorkerUsesStaffRules, errors);
        RunScenario("Expedition return wakes staff work decision", VerifyExpeditionReturnWakesWorkDecision, errors);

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
            Debug.Log("P1 staff duty scenarios passed.");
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

    private static bool VerifyWorkerInitialCondition()
    {
        CharacterActor staff = CreateStaff("Staff Initial Condition", withShopping: true, withWorkAction: true);
        AbilityWork work = staff.GetAbility<AbilityWork>();
        bool canStartWork = work.CanStartWorkAction();

        bool valid = staff.stats[CharacterCondition.SLEEP] >= 80f
            && staff.stats[CharacterCondition.MOOD] >= 70f
            && !work.IsOffDuty
            && canStartWork;

        if (!valid)
        {
            Debug.LogError(
                $"Worker initial condition detail: " +
                $"sleep={staff.stats[CharacterCondition.SLEEP]}, " +
                $"mood={staff.stats[CharacterCondition.MOOD]}, " +
                $"offDuty={work.IsOffDuty}, " +
                $"restProtection={work.ShouldUseRestProtection()}, " +
                $"canStartWork={canStartWork}, " +
                $"actions={(staff.ai != null && staff.ai.availableActions != null ? staff.ai.availableActions.Length : -1)}");
        }

        Object.DestroyImmediate(staff.gameObject);
        return valid;
    }

    private static bool VerifyWorkFatigueTriggersOffDuty()
    {
        CharacterActor staff = CreateStaff("Staff Fatigue", withShopping: true, withWorkAction: true);
        AbilityWork work = staff.GetAbility<AbilityWork>();
        staff.stats[CharacterCondition.SLEEP] = 26f;
        staff.stats[CharacterCondition.MOOD] = 26f;

        work.ApplyWorkFatigueTick();
        bool canWork = work.CanStartWorkAction();
        bool valid = !canWork
            && work.IsOffDuty
            && staff.stats[CharacterCondition.SLEEP] < 26f
            && staff.stats[CharacterCondition.MOOD] < 26f;

        Object.DestroyImmediate(staff.gameObject);
        return valid;
    }

    private static bool VerifyCriticalFatigueEntersOffDuty()
    {
        CharacterActor staff = CreateStaff("Staff Critical Fatigue", withShopping: true, withWorkAction: true);
        AbilityWork work = staff.GetAbility<AbilityWork>();
        staff.stats[CharacterCondition.SLEEP] = 0.5f;
        staff.stats[CharacterCondition.MOOD] = 100f;

        bool canWork = work.CanStartWorkAction();
        bool valid = !canWork
            && work.IsOffDuty
            && staff.ai.isBestActionEnd;

        Object.DestroyImmediate(staff.gameObject);
        return valid;
    }

    private static bool VerifyOffDutyVisitCycle()
    {
        CharacterActor staff = CreateStaff("Staff Off Duty Visit", withShopping: true, withWorkAction: true);
        AbilityWork work = staff.GetAbility<AbilityWork>();
        AbilityShopping shopping = staff.GetAbility<AbilityShopping>();
        BuildableObject visited = CreateDummyBuilding();

        shopping.RegisterVisit(visited);
        work.BeginOffDuty("test");
        bool valid = work.IsOffDuty
            && shopping.visitCount >= 1
            && shopping.lookAroundCount >= 1
            && shopping.visitedBuilding.Count == 0;

        Object.DestroyImmediate(visited.gameObject);
        Object.DestroyImmediate(staff.gameObject);
        return valid;
    }

    private static bool VerifyStaffBrainAddsOffDutyActions()
    {
        CharacterActor staff = CreateStaff("Staff Brain Actions", withShopping: true, withWorkAction: true);
        try
        {
            // The old fixture supplied Shopping before normalization and could
            // not detect a missing action in a fresh authored staff catalog.
            staff.ai.availableActions = staff.ai.availableActions
                .Where(action => action?.actionset is AIWork).ToArray();
            staff.ai.UseStaffWorkActions();
            staff.ai.UseStaffWorkActions();
            Type[] actionTypes = staff.ai.availableActions
                .Where(action => action?.actionset != null)
                .Select(action => action.actionset.GetType()).ToArray();
            AIShopping shoppingAction = staff.ai.availableActions
                .Select(action => action?.actionset).OfType<AIShopping>().SingleOrDefault();
            AbilityWork work = staff.GetAbility<AbilityWork>();
            work.SetDutyState(AbilityWork.DutyState.OnDuty);
            bool rejectsOnDuty = shoppingAction != null && !shoppingAction.CanStart(staff);
            work.BeginOffDuty("test:registered-staff-visit");
            bool admitsOffDuty = shoppingAction != null && shoppingAction.CanStart(staff);
            FacilityRole interests = CharacterVisitPolicy.GetInterestRoles(staff);
            bool valid = actionTypes.Contains(typeof(AIWork))
                && actionTypes.Contains(typeof(AIWait))
                && actionTypes.Contains(typeof(AIEat))
                && actionTypes.Contains(typeof(AIRest))
                && actionTypes.Count(type => type == typeof(AIShopping)) == 1
                && !actionTypes.Contains(typeof(AIExitDungeon))
                && rejectsOnDuty && admitsOffDuty
                && (interests & FacilityRole.Training) != 0
                && (interests & FacilityRole.Purchase) == 0;
            Debug.Log($"STAFF_VISIT_ACTION_BOUNDARY: oneAction={actionTypes.Count(type => type == typeof(AIShopping))}; "
                + $"onDutyRejected={rejectsOnDuty}; offDutyAdmitted={admitsOffDuty}; interests={interests}");
            return valid;
        }
        finally
        {
            Object.DestroyImmediate(staff.gameObject);
        }
    }

    private static bool VerifyRecruitedStaffCancelsCustomerExit()
    {
        CharacterActor staff = CreateStaff(
            "Recruited Staff Exit Guard",
            withShopping: true,
            withWorkAction: true);
        AbilityShopping shopping = staff.GetAbility<AbilityShopping>();
        AIExitDungeon exitAction = ScriptableObject.CreateInstance<AIExitDungeon>();

        staff.ai.availableActions = AiDebugScenarioActionFactory.CreateCustomerActions();
        staff.SetLifecycleState(CharacterLifecycleState.ExitingDungeon);
        shopping.RestorePersistentState(0, 3, 0);
        staff.ai.UseStaffWorkActions();
        staff.SetLifecycleState(CharacterLifecycleState.Active);
        staff.GetAbility<AbilityMove>()?.StartExitDungeon();

        CharacterAiBranch[] branches = staff.ai.availableActions
            .Where(action => action?.actionset != null)
            .Select(action => action.actionset.Branch)
            .ToArray();
        bool valid = staff.CurrentLifecycleState == CharacterLifecycleState.Active
            && branches.Contains(CharacterAiBranch.Work)
            && branches.Contains(CharacterAiBranch.Wait)
            && !branches.Contains(CharacterAiBranch.ExitDungeon)
            && shopping.ShouldExitDungeon()
            && !exitAction.CanStart(staff);

        Object.DestroyImmediate(exitAction);
        Object.DestroyImmediate(staff.gameObject);
        return valid;
    }

    private static bool VerifySpawnerExitHandoffPreservesRecruitedStaff()
    {
        CharacterActor staff = CreateStaff(
            "Recruited Staff Spawner Guard",
            withShopping: true,
            withWorkAction: true);
        GameObject spawnerObject = new GameObject("Spawner Exit Guard");
        CharacterSpawner spawner = spawnerObject.AddComponent<CharacterSpawner>();

        staff.SetLifecycleState(CharacterLifecycleState.Despawned);
        staff.gameObject.SetActive(true);

        System.Collections.IEnumerator routine = spawner.Interact(staff);
        while (routine.MoveNext())
        {
        }

        bool valid = staff.gameObject.activeSelf
            && staff.CurrentLifecycleState == CharacterLifecycleState.Active
            && staff.Identity.CharacterType == CharacterType.NPC
            && staff.TryGetAbility(out AbilityWork _);

        Object.DestroyImmediate(spawnerObject);
        Object.DestroyImmediate(staff.gameObject);
        return valid;
    }

    private static bool VerifyOnDutyExpeditionRecoveryRest()
    {
        FieldInfo instanceField = typeof(GridSystemManager)
            .GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo gridField = typeof(GridSystemManager)
            .GetField("<grid>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        object previousGridSystem = instanceField?.GetValue(null);

        GameObject managerObject = null;
        CharacterActor staff = null;
        try
        {
            using WorkScenarioWorld world = new WorkScenarioWorld();
            managerObject = new GameObject("Expedition Recovery Facility GridSystem");
            instanceField?.SetValue(null, null);
            GridSystemManager manager = managerObject.AddComponent<GridSystemManager>();
            gridField?.SetValue(manager, world.Grid);
            instanceField?.SetValue(null, manager);

            BuildableObject restFacility = world.Place("R01_간이침대", new Vector2Int(2, 0));
            BuildableObject hygieneFacility = world.Place("H03_세면대", new Vector2Int(8, 0));

            staff = CreateStaff(
                "Staff Expedition Recovery Rest",
                withShopping: true,
                withWorkAction: true);
            staff.transform.position = world.Grid.GetWorldPos(Vector2Int.zero);
            staff.ApplyDamage(staff.MaxHealth * 0.45f, "test expedition injury");
            staff.Lifecycle.RecordExpeditionReturn(70f, alive: true);

            AbilityWork work = staff.GetAbility<AbilityWork>();
            float restNeed = FacilityCandidateScorer.GetNeedScore(staff, FacilityRole.Rest);
            float hygieneNeed = FacilityCandidateScorer.GetNeedScore(staff, FacilityRole.Hygiene);
            bool foundRestAction = staff.ai.TryFindBestScoredAction(
                actionSet => actionSet is AIRest,
                out CharacterAiActionCandidate restActionCandidate);
            bool foundHygieneAction = staff.ai.TryFindBestScoredAction(
                actionSet => actionSet is AIFacilityRoleAction roleAction
                    && roleAction.Role == FacilityRole.Hygiene,
                out CharacterAiActionCandidate hygieneActionCandidate);
            bool restJobEvaluated = CharacterAiJobGiverRegistry.Rest.TryEvaluate(
                staff,
                out CharacterAiJobCandidate restJobCandidate);
            bool hygieneJobEvaluated = CharacterAiJobGiverRegistry.Hygiene.TryEvaluate(
                staff,
                out CharacterAiJobCandidate hygieneJobCandidate);
            GridPathSearchResult search = staff.ai.GetPathSearch(staff) ?? world.Grid.SearchPath(Vector2Int.zero);
            bool restReachable = search != null && search.ContainsVisitableOccupant(restFacility);
            bool hygieneReachable = search != null && search.ContainsVisitableOccupant(hygieneFacility);
            bool restCanVisit = restFacility.CanVisit(staff, out string restVisitReason);
            bool hygieneCanVisit = hygieneFacility.CanVisit(staff, out string hygieneVisitReason);
            bool restCandidate = FacilityCandidateScorer.IsCandidate(
                staff,
                restFacility,
                FacilityRole.Rest,
                out string restCandidateReason);
            bool hygieneCandidate = FacilityCandidateScorer.IsCandidate(
                staff,
                hygieneFacility,
                FacilityRole.Hygiene,
                out string hygieneCandidateReason);
            BuildableObject restResolvedDestination = null;
            BuildableObject hygieneResolvedDestination = null;
            AIActionFailure restResolveFailure = AIActionFailure.None;
            AIActionFailure hygieneResolveFailure = AIActionFailure.None;
            bool restResolved = restActionCandidate.ActionSet != null
                && restActionCandidate.ActionSet.TryResolveDestinationWithFailure(
                    staff,
                    search,
                    out restResolvedDestination,
                    out restResolveFailure);
            bool hygieneResolved = hygieneActionCandidate.ActionSet != null
                && hygieneActionCandidate.ActionSet.TryResolveDestinationWithFailure(
                    staff,
                    search,
                    out hygieneResolvedDestination,
                    out hygieneResolveFailure);
            string visitableNames = search != null
                ? string.Join(",", search.GetAllVisitableBuilding().Select(building => building.name))
                : "no-search";

            bool valid = work != null
                && !work.IsOffDuty
                && restNeed >= 0.65f
                && foundRestAction
                && restActionCandidate.Score >= 0.65f
                && restResolved
                && restResolvedDestination == restFacility
                && restJobEvaluated
                && restJobCandidate.ActionCandidate.ActionSet is AIRest;

            if (!valid)
            {
                Debug.LogError(
                    $"Expedition recovery rest detail: " +
                    $"offDuty={work?.IsOffDuty}, restNeed={restNeed:0.###}, hygieneNeed={hygieneNeed:0.###}, " +
                    $"restAction={foundRestAction}:{restActionCandidate.DebugLabel}:{restActionCandidate.Failure}, " +
                    $"restDest={(restActionCandidate.Action?.destination != null ? restActionCandidate.Action.destination.name : "null")}, " +
                    $"hygieneAction={foundHygieneAction}:{hygieneActionCandidate.DebugLabel}:{hygieneActionCandidate.Failure}, " +
                    $"hygieneDest={(hygieneActionCandidate.Action?.destination != null ? hygieneActionCandidate.Action.destination.name : "null")}, " +
                    $"restJob={restJobEvaluated}:{restJobCandidate.DebugSummary}, " +
                    $"hygieneJob={hygieneJobEvaluated}:{hygieneJobCandidate.DebugSummary}, " +
                    $"restResolved={restResolved}:{restResolvedDestination?.name ?? "null"}:{restResolveFailure}, " +
                    $"hygieneResolved={hygieneResolved}:{hygieneResolvedDestination?.name ?? "null"}:{hygieneResolveFailure}, " +
                    $"restReachable={restReachable}, restVisit={restCanVisit}:{restVisitReason}, restCandidate={restCandidate}:{restCandidateReason}, " +
                    $"hygieneReachable={hygieneReachable}, hygieneVisit={hygieneCanVisit}:{hygieneVisitReason}, hygieneCandidate={hygieneCandidate}:{hygieneCandidateReason}, " +
                    $"visitable={visitableNames}");
            }

            return valid;
        }
        finally
        {
            if (staff != null)
            {
                Object.DestroyImmediate(staff.gameObject);
            }
            if (managerObject != null)
            {
                Object.DestroyImmediate(managerObject);
            }
            instanceField?.SetValue(null, previousGridSystem);
        }
    }

    private static bool VerifyOnDutyStaffDoesNotUseLookAround()
    {
        CharacterActor staff = CreateStaff("Staff LookAround Guard", withShopping: true, withWorkAction: true);
        CharacterActor customer = CreateCustomer();
        CharacterActor staffActor = CharacterActor.From(staff);
        CharacterActor customerActor = CharacterActor.From(customer);
        ConsiderationCanLookAround consideration = ScriptableObject.CreateInstance<ConsiderationCanLookAround>();

        bool valid = !AILookAround.CanUseVisitLookAround(staffActor)
            && Mathf.Approximately(consideration.ScoreConsideration(staffActor), 0f)
            && AILookAround.CanUseVisitLookAround(customerActor)
            && Mathf.Approximately(consideration.ScoreConsideration(customerActor), 1f);

        Object.DestroyImmediate(consideration);
        Object.DestroyImmediate(staff.gameObject);
        Object.DestroyImmediate(customer.gameObject);
        return valid;
    }

    private static bool VerifyOwnerSelfCareActionPolicy()
    {
        CharacterActor owner = CreateOwner("Owner_Orc");
        Type[] actionTypes = owner.ai.availableActions
            .Where((action) => action != null && action.actionset != null)
            .Select((action) => action.actionset.GetType())
            .ToArray();

        bool valid = actionTypes.Contains(typeof(AIWork))
            && actionTypes.Contains(typeof(AIWait))
            && actionTypes.Contains(typeof(AIEat))
            && actionTypes.Contains(typeof(AIRest))
            && !actionTypes.Contains(typeof(AIShopping))
            && !actionTypes.Contains(typeof(AIExitDungeon));

        Object.DestroyImmediate(owner.gameObject);
        return valid;
    }

    private static bool VerifyOffDutyStaffDoesNotCreateRevenue()
    {
        CharacterActor staff = CreateStaff("Staff No Revenue", withShopping: true, withWorkAction: true);
        CharacterActor customer = CreateCustomer();
        CharacterActor npcVisitor = CreateCustomer();
        npcVisitor.characterType = CharacterType.NPC;

        bool valid = !Shop.CreatesRevenueFor(staff.BuildingVisitor)
            && Shop.CreatesRevenueFor(customer.BuildingVisitor)
            && Shop.CreatesRevenueFor(npcVisitor.BuildingVisitor)
            && Shop.CreatesRevenueFor(null);

        Object.DestroyImmediate(staff.gameObject);
        Object.DestroyImmediate(customer.gameObject);
        Object.DestroyImmediate(npcVisitor.gameObject);
        return valid;
    }

    private static bool VerifyEmergencyCanInterruptOffDuty()
    {
        using WorkScenarioWorld world = new WorkScenarioWorld();
        BuildableObject damaged = world.Place("R01_간이침대", new Vector2Int(2, 0));
        damaged.SetDamaged(true);

        CharacterActor staff = CreateStaff("Staff Emergency", withShopping: true, withWorkAction: true);
        AbilityWork work = staff.GetAbility<AbilityWork>();
        staff.stats[CharacterCondition.SLEEP] = 10f;
        staff.stats[CharacterCondition.MOOD] = 10f;
        work.BeginOffDuty("test");

        GridPathSearchResult search = world.Grid.SearchPath(Vector2Int.zero);
        bool prioritySet = work.TrySetPriorityWorkTarget(damaged, BuiltInWorkTypeIds.Repair, search, out _);
        bool assigned = work.TryAssignShop(search);
        bool valid = prioritySet
            && assigned
            && !work.IsOffDuty
            && work.assignedShop == damaged
            && work.AssignedWorkTypeId == BuiltInWorkTypeIds.Repair;
        if (!valid)
        {
            Debug.LogError(
                $"Emergency priority detail: prioritySet={prioritySet}, assigned={assigned}, "
                + $"offDuty={work.IsOffDuty}, canStart={work.CanStartWorkAction()}, "
                + $"assignedShop={work.assignedShop?.name ?? "null"}, assignedType={work.AssignedWorkTypeId}, "
                + $"sleep={staff.stats[CharacterCondition.SLEEP]:0.##}, hunger={staff.stats[CharacterCondition.HUNGER]:0.##}, "
                + $"mood={staff.stats[CharacterCondition.MOOD]:0.##}, "
                + $"priorityTarget={work.PriorityWorkTarget?.name ?? "null"}");
        }

        Object.DestroyImmediate(staff.gameObject);
        return valid;
    }

    private static bool VerifyHungerInterruptsWithoutForcingOffDuty()
    {
        CharacterActor staff = CreateStaff("Staff Hungry Still Works", withShopping: true, withWorkAction: true);
        AbilityWork work = staff.GetAbility<AbilityWork>();

        staff.stats[CharacterCondition.SLEEP] = 100f;
        staff.stats[CharacterCondition.MOOD] = 100f;
        staff.stats[CharacterCondition.HUNGER] = 5f;

        bool interruptsForFood = work.ShouldInterruptCurrentWork(out string interruptReason)
            && interruptReason == "식사 필요";
        // The need interruption latches a short-lived work-start blocker until
        // the meal is actually completed. Remaining on duty must not make the
        // actor immediately restart the same work and interrupt it again.
        bool workStartBlockedUntilFed = !work.CanStartWorkAction();
        bool valid = workStartBlockedUntilFed
            && !work.IsOffDuty
            && !work.ShouldTakeOffDuty()
            && interruptsForFood;

        if (!valid)
        {
            Debug.LogError(
                "Hunger interruption detail: "
                + $"interrupts={interruptsForFood}:{interruptReason}; "
                + $"workStartBlocked={workStartBlockedUntilFed}; "
                + $"offDuty={work.IsOffDuty}; shouldTakeOffDuty={work.ShouldTakeOffDuty()}; "
                + $"hunger={staff.stats[CharacterCondition.HUNGER]:0.##}");
        }

        Object.DestroyImmediate(staff.gameObject);
        return valid;
    }

    private static bool VerifyWaitDoesNotRecoverHunger()
    {
        CharacterActor staff = CreateStaff("Staff Wait Hunger", withShopping: true, withWorkAction: true);
        AbilityWork work = staff.GetAbility<AbilityWork>();
        AIWait wait = ScriptableObject.CreateInstance<AIWait>();

        staff.stats[CharacterCondition.SLEEP] = 20f;
        staff.stats[CharacterCondition.MOOD] = 20f;
        staff.stats[CharacterCondition.FUN] = 20f;
        staff.stats[CharacterCondition.HUNGER] = 10f;
        work.BeginOffDuty("test");

        float beforeHunger = staff.stats[CharacterCondition.HUNGER];
        wait.Execute(CharacterActor.From(staff));
        float afterHunger = staff.stats[CharacterCondition.HUNGER];
        CharacterMoodSnapshot mood = staff.Mood;
        bool recoveredOtherStats = staff.stats[CharacterCondition.SLEEP] > 20f
            && staff.stats[CharacterCondition.FUN] > 20f;
        bool addedRestMoodFactor = mood.Factors.Any(factor =>
            factor.Id == "rest:off-duty" && factor.Value > 0f);

        if (!(Mathf.Approximately(beforeHunger, afterHunger)
            && recoveredOtherStats
            && addedRestMoodFactor))
        {
            Debug.LogError(
                $"Wait recovery detail: hunger={beforeHunger:0.#}->{afterHunger:0.#}, "
                + $"sleep={staff.stats[CharacterCondition.SLEEP]:0.#}, "
                + $"mood={staff.stats[CharacterCondition.MOOD]:0.#}, "
                + $"fun={staff.stats[CharacterCondition.FUN]:0.#}, "
                + $"restFactor={addedRestMoodFactor}, "
                + $"offDuty={work.IsOffDuty}, recovery={work.RestRecoveryOnWait:0.#}");
        }

        Object.DestroyImmediate(wait);
        Object.DestroyImmediate(staff.gameObject);
        return Mathf.Approximately(beforeHunger, afterHunger)
            && recoveredOtherStats
            && addedRestMoodFactor;
    }

    private static bool VerifyOnDutyWaitCanWander()
    {
        FieldInfo instanceField = typeof(GridSystemManager)
            .GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo gridField = typeof(GridSystemManager)
            .GetField("<grid>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        object previousGridSystem = instanceField?.GetValue(null);

        GameObject managerObject = null;
        GameObject staffObject = null;
        CharacterSO data = null;
        try
        {
            managerObject = new GameObject("Idle Wander GridSystem");
            instanceField?.SetValue(null, null);
            GridSystemManager manager = managerObject.AddComponent<GridSystemManager>();

            Grid grid = new Grid(6, 1);
            for (int x = 0; x < grid.width; x++)
            {
                grid.RegisterOccupant(
                    new TestHallwayOccupant(),
                    GridLayer.Hallway,
                    new List<Vector2Int> { new Vector2Int(x, 0) },
                    false);
            }

            gridField?.SetValue(manager, grid);
            instanceField?.SetValue(null, manager);

            data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
                CharacterType.NPC, "Staff Idle Wander", "Orc");
            data.characterType = CharacterType.NPC;
            data.role = CharacterRole.Regular;
            data.characterName = "Staff Idle Wander";
            data.speciesTag = "Orc";

            staffObject = new GameObject("Staff Idle Wander");
            staffObject.AddComponent<SpriteRenderer>();
            staffObject.AddComponent<CharacterActor>();
            staffObject.AddComponent<AbilityMove>();
            staffObject.transform.position = grid.GetWorldPos(Vector2Int.zero);

            CharacterActor staff = InitializeCharacterObject(staffObject, data);
            AbilityMove move = staff.GetAbility<AbilityMove>();
            bool foundPath = move.TryFindIdleWanderPath(2, 8, out Queue<GridMoveStep> path);
            GridMoveStep lastStep = path != null && path.Count > 0 ? path.Last() : default;
            int distance = lastStep.IsValid
                ? Mathf.Abs(lastStep.To.x) + Mathf.Abs(lastStep.To.y)
                : 0;
            return foundPath
                && path != null
                && path.Count > 0
                && IsAdjacentWalkPath(path)
                && lastStep.IsValid
                && distance >= 2;
        }
        finally
        {
            if (staffObject != null)
            {
                Object.DestroyImmediate(staffObject);
            }
            if (data != null)
            {
                Object.DestroyImmediate(data);
            }
            if (managerObject != null)
            {
                Object.DestroyImmediate(managerObject);
            }
            instanceField?.SetValue(null, previousGridSystem);
        }
    }

    private static bool VerifyOnDutyWaitSelectsDungeonWander()
    {
        FieldInfo instanceField = typeof(GridSystemManager)
            .GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo gridField = typeof(GridSystemManager)
            .GetField("<grid>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        object previousGridSystem = instanceField?.GetValue(null);

        GameObject managerObject = null;
        GameObject staffObject = null;
        CharacterSO data = null;
        try
        {
            managerObject = new GameObject("On Duty Wait Selection GridSystem");
            instanceField?.SetValue(null, null);
            GridSystemManager manager = managerObject.AddComponent<GridSystemManager>();

            Grid grid = new Grid(6, 1);
            for (int x = 0; x < grid.width; x++)
            {
                grid.RegisterOccupant(
                    new TestHallwayOccupant(),
                    GridLayer.Hallway,
                    new List<Vector2Int> { new Vector2Int(x, 0) },
                    false);
            }

            gridField?.SetValue(manager, grid);
            instanceField?.SetValue(null, manager);

            data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
                CharacterType.NPC, "Staff On Duty Wait Selection", "Orc");
            data.characterType = CharacterType.NPC;
            data.role = CharacterRole.Regular;
            data.characterName = "Staff On Duty Wait Selection";
            data.speciesTag = "Orc";
            data.defaultWorkPriorities = WorkPriorityProfile.CreateDefault();

            staffObject = new GameObject("Staff On Duty Wait Selection");
            staffObject.AddComponent<SpriteRenderer>();
            staffObject.AddComponent<CharacterActor>();
            staffObject.AddComponent<AbilityMove>();
            staffObject.AddComponent<AbilityWork>();
            AIBrain brain = staffObject.AddComponent<AIBrain>();
            brain.availableActions = AiDebugScenarioActionFactory.CreateStaffActions();
            staffObject.transform.position = grid.GetWorldPos(Vector2Int.zero);

            CharacterActor staff = InitializeCharacterObject(staffObject, data);
            string selected = IdleBehaviorRunner.GetSelectedBehaviorTypeNameForDebug(CharacterActor.From(staff), true);
            AbilityMove move = staff.GetAbility<AbilityMove>();
            bool foundPath = move.TryFindIdleWanderPath(2, 8, out Queue<GridMoveStep> path);

            return selected == nameof(StaffWanderIdleBehavior)
                && foundPath
                && path != null
                && path.Count > 0
                && IsAdjacentWalkPath(path);
        }
        finally
        {
            if (staffObject != null)
            {
                Object.DestroyImmediate(staffObject);
            }
            if (data != null)
            {
                Object.DestroyImmediate(data);
            }
            if (managerObject != null)
            {
                Object.DestroyImmediate(managerObject);
            }
            instanceField?.SetValue(null, previousGridSystem);
        }
    }

    private static bool VerifyIdleWanderCanUseValidStairs()
    {
        FieldInfo instanceField = typeof(GridSystemManager)
            .GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo gridField = typeof(GridSystemManager)
            .GetField("<grid>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        object previousGridSystem = instanceField?.GetValue(null);

        GameObject managerObject = null;
        GameObject staffObject = null;
        CharacterSO data = null;
        try
        {
            managerObject = new GameObject("Idle Wander Stair Link GridSystem");
            instanceField?.SetValue(null, null);
            GridSystemManager manager = managerObject.AddComponent<GridSystemManager>();

            Grid grid = new Grid(3, 2);
            grid.RegisterOccupant(
                new TestHallwayOccupant(),
                GridLayer.Hallway,
                new List<Vector2Int> { new Vector2Int(0, 0), new Vector2Int(2, 1) },
                false);

            grid.RegisterOccupant(
                new TestStairOccupant(),
                GridLayer.Building,
                new List<Vector2Int> { new Vector2Int(1, 0), new Vector2Int(1, 1) },
                true);

            gridField?.SetValue(manager, grid);
            instanceField?.SetValue(null, manager);

            data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
                CharacterType.NPC, "Staff Idle Wander Stair Link", "Orc");
            data.characterType = CharacterType.NPC;
            data.role = CharacterRole.Regular;
            data.characterName = "Staff Idle Wander Stair Link";
            data.speciesTag = "Orc";

            staffObject = new GameObject("Staff Idle Wander Stair Link");
            staffObject.AddComponent<SpriteRenderer>();
            staffObject.AddComponent<CharacterActor>();
            staffObject.AddComponent<AbilityMove>();
            staffObject.transform.position = grid.GetWorldPos(Vector2Int.zero);

            CharacterActor staff = InitializeCharacterObject(staffObject, data);
            AbilityMove move = staff.GetAbility<AbilityMove>();
            bool foundPath = move.TryFindIdleWanderPath(2, 8, out Queue<GridMoveStep> path);
            GridMoveStep lastStep = path != null && path.Count > 0 ? path.Last() : default;

            return foundPath
                && path != null
                && path.Count > 0
                && path.Any((step) => step.MoveType == GridMoveType.Stair)
                && path.All((step) => step.MoveType == GridMoveType.Walk || step.MoveType == GridMoveType.Stair)
                && lastStep.IsValid
                && lastStep.To == new Vector2Int(2, 1);
        }
        finally
        {
            if (staffObject != null)
            {
                Object.DestroyImmediate(staffObject);
            }
            if (data != null)
            {
                Object.DestroyImmediate(data);
            }
            if (managerObject != null)
            {
                Object.DestroyImmediate(managerObject);
            }
            instanceField?.SetValue(null, previousGridSystem);
        }
    }

    private static bool VerifyOffDutyWaitCanWander()
    {
        FieldInfo instanceField = typeof(GridSystemManager)
            .GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo gridField = typeof(GridSystemManager)
            .GetField("<grid>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        object previousGridSystem = instanceField?.GetValue(null);

        GameObject managerObject = null;
        GameObject staffObject = null;
        CharacterSO data = null;
        AIWait wait = null;
        try
        {
            managerObject = new GameObject("Off Duty Wait Wander GridSystem");
            instanceField?.SetValue(null, null);
            GridSystemManager manager = managerObject.AddComponent<GridSystemManager>();

            Grid grid = new Grid(6, 1);
            for (int x = 0; x < grid.width; x++)
            {
                grid.RegisterOccupant(
                    new TestHallwayOccupant(),
                    GridLayer.Hallway,
                    new List<Vector2Int> { new Vector2Int(x, 0) },
                    false);
            }

            gridField?.SetValue(manager, grid);
            instanceField?.SetValue(null, manager);

            data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
                CharacterType.NPC, "Staff Off Duty Wait Wander", "Orc");
            data.characterType = CharacterType.NPC;
            data.role = CharacterRole.Regular;
            data.characterName = "Staff Off Duty Wait Wander";
            data.speciesTag = "Orc";
            data.defaultWorkPriorities = WorkPriorityProfile.CreateDefault();

            staffObject = new GameObject("Staff Off Duty Wait Wander");
            staffObject.AddComponent<SpriteRenderer>();
            staffObject.AddComponent<CharacterActor>();
            staffObject.AddComponent<AbilityMove>();
            staffObject.AddComponent<AbilityWork>();
            AIBrain brain = staffObject.AddComponent<AIBrain>();
            brain.availableActions = AiDebugScenarioActionFactory.CreateStaffActions();
            staffObject.transform.position = grid.GetWorldPos(Vector2Int.zero);

            CharacterActor staff = InitializeCharacterObject(staffObject, data);
            AbilityWork work = staff.GetAbility<AbilityWork>();
            AbilityMove move = staff.GetAbility<AbilityMove>();
            wait = ScriptableObject.CreateInstance<AIWait>();
            work.BeginOffDuty("test");

            bool canStartWait = wait.CanStart(CharacterActor.From(staff));
            bool foundPath = move.TryFindIdleWanderPath(2, 8, out Queue<GridMoveStep> path);
            GridMoveStep lastStep = path != null && path.Count > 0 ? path.Last() : default;
            return work.IsOffDuty
                && canStartWait
                && foundPath
                && IsAdjacentWalkPath(path)
                && lastStep.IsValid
                && grid.IsWalkable(lastStep.To);
        }
        finally
        {
            if (wait != null)
            {
                Object.DestroyImmediate(wait);
            }
            if (staffObject != null)
            {
                Object.DestroyImmediate(staffObject);
            }
            if (data != null)
            {
                Object.DestroyImmediate(data);
            }
            if (managerObject != null)
            {
                Object.DestroyImmediate(managerObject);
            }
            instanceField?.SetValue(null, previousGridSystem);
        }
    }

    private static bool VerifyOccupiedWorkWaitUsesDungeonWander()
    {
        FieldInfo instanceField = typeof(GridSystemManager)
            .GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo gridField = typeof(GridSystemManager)
            .GetField("<grid>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo lastFailureField = typeof(AIBrain)
            .GetField("lastActionFailure", BindingFlags.Instance | BindingFlags.NonPublic);
        object previousGridSystem = instanceField?.GetValue(null);

        GameObject managerObject = null;
        GameObject staffObject = null;
        BuildableObject occupiedTarget = null;
        CharacterSO data = null;
        try
        {
            managerObject = new GameObject("Occupied Wait Wander GridSystem");
            instanceField?.SetValue(null, null);
            GridSystemManager manager = managerObject.AddComponent<GridSystemManager>();

            Grid grid = new Grid(8, 1);
            for (int x = 0; x < grid.width; x++)
            {
                grid.RegisterOccupant(
                    new TestHallwayOccupant(),
                    GridLayer.Hallway,
                    new List<Vector2Int> { new Vector2Int(x, 0) },
                    false);
            }

            gridField?.SetValue(manager, grid);
            instanceField?.SetValue(null, manager);

            data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
                CharacterType.NPC, "Staff Occupied Wait Wander", "Orc");
            data.characterType = CharacterType.NPC;
            data.role = CharacterRole.Regular;
            data.characterName = "Staff Occupied Wait Wander";
            data.speciesTag = "Orc";
            data.defaultWorkPriorities = WorkPriorityProfile.CreateDefault();

            staffObject = new GameObject("Staff Occupied Wait Wander");
            staffObject.AddComponent<SpriteRenderer>();
            staffObject.AddComponent<CharacterActor>();
            staffObject.AddComponent<AbilityMove>();
            staffObject.AddComponent<AbilityWork>();
            AIBrain brain = staffObject.AddComponent<AIBrain>();
            brain.availableActions = AiDebugScenarioActionFactory.CreateStaffActions();
            staffObject.transform.position = grid.GetWorldPos(Vector2Int.zero);

            CharacterActor staff = InitializeCharacterObject(staffObject, data);
            occupiedTarget = CreateDummyBuilding();
            lastFailureField?.SetValue(
                staff.ai,
                AIActionFailure.Create(
                    AIActionFailureKind.DestinationOccupied,
                    "test occupied",
                    occupiedTarget));

            string selected = IdleBehaviorRunner.GetSelectedBehaviorTypeNameForDebug(CharacterActor.From(staff), true);
            return selected == nameof(StaffWanderIdleBehavior);
        }
        finally
        {
            if (occupiedTarget != null)
            {
                Object.DestroyImmediate(occupiedTarget.gameObject);
            }
            if (staffObject != null)
            {
                Object.DestroyImmediate(staffObject);
            }
            if (data != null)
            {
                Object.DestroyImmediate(data);
            }
            if (managerObject != null)
            {
                Object.DestroyImmediate(managerObject);
            }
            instanceField?.SetValue(null, previousGridSystem);
        }
    }

    private static bool VerifyPromotedNpcWorkerUsesStaffRules()
    {
        CharacterActor staff = CreateStaff(
            "Promoted NPC Staff",
            withShopping: true,
            withWorkAction: true,
            characterType: CharacterType.NPC);
        AbilityWork work = staff.GetAbility<AbilityWork>();
        AIWait wait = ScriptableObject.CreateInstance<AIWait>();
        ConsiderationCanLookAround lookAround = ScriptableObject.CreateInstance<ConsiderationCanLookAround>();

        Type[] actionTypes = staff.ai.availableActions
            .Where((action) => action != null && action.actionset != null)
            .Select((action) => action.actionset.GetType())
            .ToArray();

        bool valid = CharacterWorkRoleUtility.IsOnDutyWorker(CharacterActor.From(staff))
            && work.CanStartWorkAction()
            && wait.CanStart(CharacterActor.From(staff))
            && !AILookAround.CanUseVisitLookAround(CharacterActor.From(staff))
            && Mathf.Approximately(lookAround.ScoreConsideration(CharacterActor.From(staff)), 0f)
            && actionTypes.Contains(typeof(AIWork))
            && actionTypes.Contains(typeof(AIWait))
            && actionTypes.Contains(typeof(AIEat))
            && actionTypes.Contains(typeof(AIRest))
            && actionTypes.Contains(typeof(AIShopping));

        Object.DestroyImmediate(lookAround);
        Object.DestroyImmediate(wait);
        Object.DestroyImmediate(staff.gameObject);
        return valid;
    }

    private static bool VerifyExpeditionReturnWakesWorkDecision()
    {
        FieldInfo instanceField = typeof(GridSystemManager)
            .GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo gridField = typeof(GridSystemManager)
            .GetField("<grid>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo schedulerInstanceField = typeof(CharacterAiScheduler)
            .GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        object previousGridSystem = instanceField?.GetValue(null);
        object previousScheduler = schedulerInstanceField?.GetValue(null);

        GameObject managerObject = null;
        CharacterActor staff = null;
        try
        {
            using WorkScenarioWorld world = new WorkScenarioWorld();
            managerObject = new GameObject("Expedition Return GridSystem");
            instanceField?.SetValue(null, null);
            GridSystemManager manager = managerObject.AddComponent<GridSystemManager>();
            gridField?.SetValue(manager, world.Grid);
            instanceField?.SetValue(null, manager);

            BuildableObject damaged = world.Place("R01_간이침대", new Vector2Int(2, 0));
            damaged.SetDamaged(true);

            staff = CreateStaff("Staff Expedition Return", withShopping: true, withWorkAction: true);
            staff.transform.position = world.Grid.GetWorldPos(Vector2Int.zero);

            bool leftDungeon = staff.BeginExpedition()
                && staff.IsOnExpedition
                && !staff.CanRunAi
                && !staff.ai.isBestActionEnd;

            staff.EndExpedition(alive: true);

            bool returnedReady = !staff.IsOnExpedition
                && staff.CanRunAi
                && staff.ai.isBestActionEnd;
            schedulerInstanceField?.SetValue(null, null);
            AbilityWork work = staff.GetAbility<AbilityWork>();
            bool canStartWork = work != null && work.CanStartWorkAction();
            bool decided = staff.ai.DecideAction();
            bool selectedWork = decided
                && staff.ai.bestAction != null
                && staff.ai.bestAction.actionset is AIWork
                && staff.ai.bestAction.destination == damaged;

            bool valid = leftDungeon && returnedReady && selectedWork;
            if (!valid)
            {
                Debug.LogError(
                    $"Expedition return detail: left={leftDungeon}, returned={returnedReady}, decided={decided}, " +
                    $"best={staff.ai.bestAction?.actionset?.GetType().Name ?? "null"}, " +
                    $"dest={(staff.ai.bestAction?.destination != null ? staff.ai.bestAction.destination.name : "null")}, " +
                    $"target={damaged.name}, failure={staff.ai.LastActionFailure}, "
                    + $"canStartWork={canStartWork}, offDuty={work?.IsOffDuty}, "
                    + $"sleep={staff.stats[CharacterCondition.SLEEP]:0.##}, hunger={staff.stats[CharacterCondition.HUNGER]:0.##}, "
                    + $"mood={staff.stats[CharacterCondition.MOOD]:0.##}, excretion={staff.stats[CharacterCondition.EXCRETION]:0.##}, "
                    + $"hygiene={staff.stats[CharacterCondition.HYGIENE]:0.##}");
            }

            return valid;
        }
        finally
        {
            if (staff != null)
            {
                Object.DestroyImmediate(staff.gameObject);
            }
            if (managerObject != null)
            {
                Object.DestroyImmediate(managerObject);
            }
            schedulerInstanceField?.SetValue(null, previousScheduler);
            instanceField?.SetValue(null, previousGridSystem);
        }
    }

    private static CharacterActor CreateStaff(
        string name,
        bool withShopping,
        bool withWorkAction,
        CharacterType characterType = CharacterType.NPC)
    {
        CharacterSO data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
            characterType,
            name,
            "Orc");
        data.characterType = characterType;
        data.role = CharacterRole.Regular;
        data.characterName = name;
        data.speciesTag = "Orc";
        data.defaultWorkPriorities = WorkPriorityProfile.CreateDefault();

        GameObject obj = new GameObject(name);
        obj.AddComponent<SpriteRenderer>();
        obj.AddComponent<CharacterActor>();
        obj.AddComponent<AbilityMove>();
        if (withShopping)
        {
            obj.AddComponent<AbilityShopping>();
        }
        obj.AddComponent<AbilityWork>();
        AIBrain brain = obj.AddComponent<AIBrain>();
        if (withWorkAction)
        {
            brain.availableActions = AiDebugScenarioActionFactory.CreateStaffActions();
        }

        CharacterActor character = InitializeCharacterObject(obj, data);

        return character;
    }

    private static CharacterActor CreateOwner(string ownerAssetName)
    {
        CharacterSO data = AssetDatabase.LoadAssetAtPath<CharacterSO>(
            $"Assets/Resources/SO/Character/Owners/{ownerAssetName}.asset");

        GameObject obj = new GameObject(ownerAssetName);
        obj.AddComponent<SpriteRenderer>();
        obj.AddComponent<CharacterActor>();
        obj.AddComponent<AbilityMove>();
        obj.AddComponent<AbilityShopping>();
        obj.AddComponent<AbilityWork>();
        obj.AddComponent<AIBrain>();

        return InitializeCharacterObject(obj, data);
    }

    private static CharacterActor CreateCustomer()
    {
        CharacterSO data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
            CharacterType.Customer,
            "Customer",
            "Slime");
        data.characterType = CharacterType.Customer;
        data.role = CharacterRole.Regular;
        data.characterName = "Customer";
        data.speciesTag = "Slime";

        GameObject obj = new GameObject("Customer");
        obj.AddComponent<SpriteRenderer>();
        obj.AddComponent<CharacterActor>();
        obj.AddComponent<AbilityMove>();
        obj.AddComponent<AbilityShopping>();
        return InitializeCharacterObject(obj, data);
    }

    private static CharacterActor InitializeCharacterObject(GameObject obj, CharacterSO data)
    {
        CharacterAiEditorTestDependencies.Inject(obj);
        obj.GetComponent<AbilityMove>()?.ConstructDoorAccessQuery(
            OpenDoorAccessQuery.Instance);
        CharacterActor character = obj.GetComponent<CharacterActor>();
        typeof(CharacterActor)
            .GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.Invoke(character, null);
        character.RefreshAbilityCache();
        character.Initialization(data);
        if (character.Identity != null && character.Identity.CharacterType == CharacterType.NPC)
        {
            character.Identity.SetPersistentId(
                new GuidPersistentIdGenerator().NewCharacterId());
        }
        character.SetLifecycleState(CharacterLifecycleState.Active);
        return character;
    }

    private sealed class OpenDoorAccessQuery : IDoorAccessQuery
    {
        public static readonly OpenDoorAccessQuery Instance = new();

        public int DoorAccessVersion => 0;

        public DoorAccessSubjectRef ResolveSubject(GridTraversalContext context) =>
            default;

        public bool CanUse(
            Door door,
            GridTraversalContext context,
            out string denialReason)
        {
            denialReason = string.Empty;
            return true;
        }

        public bool CanTraverse(
            Grid grid,
            Vector2Int position,
            GridTraversalContext context,
            out string denialReason)
        {
            denialReason = string.Empty;
            return true;
        }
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

    private static BuildableObject CreateDummyBuilding()
    {
        GameObject obj = new GameObject("Dummy Building");
        return obj.AddComponent<BuildableObject>();
    }

    private sealed class WorkScenarioWorld : IDisposable
    {
        private readonly List<GameObject> objects = new List<GameObject>();
        private readonly List<ScriptableObject> scriptableObjects = new List<ScriptableObject>();

        public WorkScenarioWorld()
        {
            Grid = new Grid(14, 1);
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
            if (buildingData == null)
            {
                throw new InvalidOperationException($"{assetName} asset not found.");
            }

            GridBuildingFactory factory = new GridBuildingFactory();
            BuildableObject building = factory.Create(Grid, buildingData, position);
            objects.Add(building.gameObject);
            CharacterAiEditorTestDependencies.Inject(building);
            if (building is Shop shop)
            {
                CharacterAiEditorTestDependencies.InjectShop(shop);
            }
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

            if (building.BuildingData.RequiresRoomRole())
            {
                PlaceRoomDoorsFor(building);
            }

            return building;
        }

        private void PlaceRoomDoorsFor(BuildableObject building)
        {
            if (building == null || building.buildPoses == null || building.buildPoses.Count == 0)
            {
                return;
            }

            int minX = building.buildPoses.Min(pos => pos.x);
            int maxX = building.buildPoses.Max(pos => pos.x);
            int y = building.centerPos.y;
            PlaceRuntimeDoor(new Vector2Int(minX - 1, y));
            PlaceRuntimeDoor(new Vector2Int(maxX + 1, y));
        }

        private void PlaceRuntimeDoor(Vector2Int position)
        {
            if (!Grid.IsValidGridPos(position))
            {
                return;
            }

            GridCell cell = Grid.GetGridCell(position);
            if (cell == null || cell.HasOccupantInLayer(GridLayer.Building))
            {
                return;
            }

            BuildingSO buildingData = ScriptableObject.CreateInstance<BuildingSO>();
            scriptableObjects.Add(buildingData);
            buildingData.id = 901;
            buildingData.objectName = "Door";
            buildingData.width = 1;
            buildingData.height = 1;
            buildingData.layer = GridLayer.Building;
            buildingData.category = BuildingCategory.None;
            buildingData.runtimeArchetype = BuildingRuntimeArchetypeKind.Door;
            buildingData.unlocked = true;
            buildingData.Facility = new FacilityData();

            GameObject obj = new GameObject("Room Boundary Door");
            objects.Add(obj);
            BuildableObject door = obj.AddComponent<BuildableObject>();
            CharacterAiEditorTestDependencies.Inject(door);
            door.SetGrid(Grid);
            door.Initialization(buildingData, position);
            Grid.RegisterOccupant(
                door,
                GridLayer.Building,
                buildingData.GetGridPosList(position),
                false);
        }

        public void Dispose()
        {
            foreach (GameObject obj in objects.Where((obj) => obj != null))
            {
                Object.DestroyImmediate(obj);
            }

            foreach (ScriptableObject obj in scriptableObjects.Where((obj) => obj != null))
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

    private sealed class TestStairOccupant : IGridOccupant, IGridMovementOccupant, IGridMovementHandler
    {
        public int GridId => 1;
        public bool IsGridDestroyed => false;
        public bool IsGridVisitable => true;
        public bool IsGridMovement => true;
        public GridMoveType GridMoveType => GridMoveType.Stair;

        public System.Collections.IEnumerator Traverse(
            IBuildingVisitorPort actor,
            GridMoveStep step)
        {
            yield break;
        }
    }
}
