using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using DungeonStory.Foundation.Facts;
using UnityEngine;

internal sealed class CharacterBreakdownActionPolicyDependencies
{
    internal CharacterBreakdownActionPolicyDependencies(
        IRandomStream breakdownRandom,
        ICharacterNeedBalanceRuntime needBalanceRuntime,
        IItemDefinitionCatalog itemCatalog,
        ICharacterBodyHealthCommand bodyHealthCommands,
        ICharacterPerformanceQuery performance)
    {
        BreakdownRandom = breakdownRandom
            ?? throw new ArgumentNullException(nameof(breakdownRandom));
        NeedBalanceRuntime = needBalanceRuntime
            ?? throw new ArgumentNullException(nameof(needBalanceRuntime));
        ItemCatalog = itemCatalog
            ?? throw new ArgumentNullException(nameof(itemCatalog));
        BodyHealthCommands = bodyHealthCommands
            ?? throw new ArgumentNullException(nameof(bodyHealthCommands));
        Performance = performance
            ?? throw new ArgumentNullException(nameof(performance));
    }

    internal IRandomStream BreakdownRandom { get; }
    internal ICharacterNeedBalanceRuntime NeedBalanceRuntime { get; }
    internal IItemDefinitionCatalog ItemCatalog { get; }
    internal ICharacterBodyHealthCommand BodyHealthCommands { get; }
    internal ICharacterPerformanceQuery Performance { get; }
}

internal sealed class CharacterBreakdownActionExecutionDependencies
{
    internal CharacterBreakdownActionExecutionDependencies(
        CharacterDeprivationStateStore stateStore,
        CharacterSafeDrinkPlanner safeDrinkPlanner,
        CharacterEmergencyMovement emergencyMovement,
        CharacterDeprivationDiagnostics diagnostics,
        CharacterDeprivationConsequences consequences,
        IFieldMealConsumptionCommand fieldMeals,
        IGameCalendar calendar,
        CharacterWaterPublicationOutbox waterPublications,
        ICharacterVandalismCommand vandalismCommands = null)
    {
        StateStore = stateStore
            ?? throw new ArgumentNullException(nameof(stateStore));
        SafeDrinkPlanner = safeDrinkPlanner
            ?? throw new ArgumentNullException(nameof(safeDrinkPlanner));
        EmergencyMovement = emergencyMovement
            ?? throw new ArgumentNullException(nameof(emergencyMovement));
        Diagnostics = diagnostics
            ?? throw new ArgumentNullException(nameof(diagnostics));
        Consequences = consequences
            ?? throw new ArgumentNullException(nameof(consequences));
        FieldMeals = fieldMeals
            ?? throw new ArgumentNullException(nameof(fieldMeals));
        Calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
        WaterPublications = waterPublications
            ?? throw new ArgumentNullException(nameof(waterPublications));
        VandalismCommands = vandalismCommands;
    }

    internal CharacterDeprivationStateStore StateStore { get; }
    internal CharacterSafeDrinkPlanner SafeDrinkPlanner { get; }
    internal CharacterEmergencyMovement EmergencyMovement { get; }
    internal CharacterDeprivationDiagnostics Diagnostics { get; }
    internal CharacterDeprivationConsequences Consequences { get; }
    internal IFieldMealConsumptionCommand FieldMeals { get; }
    internal IGameCalendar Calendar { get; }
    internal CharacterWaterPublicationOutbox WaterPublications { get; }
    internal ICharacterVandalismCommand VandalismCommands { get; }
}

internal sealed class CharacterBreakdownActionRunner
{
    internal const string IntentOwnerId = "survival:breakdown";
    private const int AccidentSearchRadius = 32;
    private static readonly WaitForSeconds CannibalAttackDelay =
        new WaitForSeconds(0.75f);
    private static readonly WaitForSeconds CorpseSpawnDelay =
        new WaitForSeconds(0.1f);
    private static readonly WaitForSeconds CollapseDelay =
        new WaitForSeconds(30f);
    private static readonly WaitForSeconds ViolentActionDelay =
        new WaitForSeconds(0.8f);
    private static readonly WaitForSeconds BreakdownIdleDelay =
        new WaitForSeconds(1.5f);

    private readonly CharacterBreakdownWorld world;
    private readonly IRandomStream breakdownRandom;
    private readonly ICharacterNeedBalanceRuntime needBalanceRuntime;
    private readonly IItemDefinitionCatalog itemCatalog;
    private readonly CharacterDeprivationStateStore stateStore;
    private readonly CharacterSafeDrinkPlanner safeDrinkPlanner;
    private readonly CharacterEmergencyMovement emergencyMovement;
    private readonly CharacterDeprivationDiagnostics diagnostics;
    private readonly CharacterDeprivationConsequences consequences;
    private readonly IFieldMealConsumptionCommand fieldMeals;
    private readonly ICharacterBodyHealthCommand bodyHealthCommands;
    private readonly ICharacterPerformanceQuery performance;
    private readonly IGameCalendar calendar;
    private readonly CharacterWaterPublicationOutbox waterPublications;
    private readonly CharacterPrimitiveSurvivalRunner primitiveSurvivalRunner;
    private readonly CharacterCorpseConsumptionTransaction corpseConsumption;
    private readonly Dictionary<CharacterId, RunningBreakdownAction> runningActions = new();
    private CharacterBreakdownVariantRunner variants;

    internal void ConfigureVariants(CharacterBreakdownVariantRunner runner) =>
        variants = runner ?? throw new ArgumentNullException(nameof(runner));

    private bool WantsControlRecovery(CharacterActor actor) => actor?.Stats != null && actor.Stats.Mood >= 30f
        && stateStore.TryGet(actor, out var state) && state.breakdown.active
        && state.breakdown.controlRecoveryRequested
        && state.breakdown.variant != CharacterBreakdownVariant.ExhaustionCollapse
        && !(state.breakdown.variant == CharacterBreakdownVariant.None && state.breakdown.kind == CharacterBreakdownKind.Collapse);

    internal bool TryFinishControlRecovery(CharacterActor actor, bool afterDisposal = false)
    {
        if (!WantsControlRecovery(actor) || !stateStore.TryGetWritable(actor, out var state)
            || !afterDisposal && runningActions.ContainsKey(CharacterPersistentIdentity.Require(actor))) return false;
        if (variants != null && !variants.TryReleaseEpisodeCargo(actor, state, out string failure))
        { state.breakdown.lastReplanReason = failure; return false; }
        foreach (Facility facility in world.Buildings.OfType<Facility>().Where(value => value != null).ToArray())
        {
            var use = facility.FindActiveUse(state.characterId);
            if (use?.IsExternalBreakdownUse == true && use.externalGeneration == state.breakdownGeneration)
                facility.ReleaseTransientCharacterOwnership(actor.BuildingVisitor, "통제력 회복으로 시설 이용 정리");
        }
        consequences.EndBreakdown(actor, state, "실제 진정으로 통제력 회복", 45f);
        return true;
    }

    internal IEnumerator RunWorldDrink(CharacterActor actor, CharacterActionIntentLease lease, string sourceId) =>
        RunDesperateDrink(actor, lease, allowWaste: false, safeOnly: false,
            preferredSourceId: sourceId, worldSourceOnly: !string.IsNullOrEmpty(sourceId));

    private sealed class RunningBreakdownAction
    {
        internal RunningBreakdownAction(CharacterActor actor, CharacterBreakdownKind kind,
            int generation, CharacterActionIntentLease intentLease)
        {
            Actor = actor;
            Kind = kind;
            Generation = generation;
            IntentLease = intentLease;
        }

        internal CharacterActor Actor { get; }
        internal CharacterBreakdownKind Kind { get; }
        internal int Generation { get; }
        internal CharacterActionIntentLease IntentLease { get; }

        internal bool Matches(CharacterActor actor, CharacterBreakdownKind kind,
            int generation, CharacterActionIntentLease lease) =>
            ReferenceEquals(Actor, actor) && Kind == kind && Generation == generation
            && SharesIntent(actor, lease);

        internal bool SharesIntent(CharacterActor actor, CharacterActionIntentLease lease) =>
            ReferenceEquals(Actor, actor) && IntentLease.Epoch == lease.Epoch
            && IntentLease.Kind == lease.Kind
            && string.Equals(IntentLease.OwnerId, lease.OwnerId, StringComparison.Ordinal);
    }
    private readonly Dictionary<CharacterBreakdownKind, Func<CharacterActor, CharacterActionIntentLease, IEnumerator>>
        actionRoutines =
            new Dictionary<CharacterBreakdownKind, Func<CharacterActor, CharacterActionIntentLease, IEnumerator>>();

    public CharacterBreakdownActionRunner(
        CharacterBreakdownWorld world,
        CharacterBreakdownActionPolicyDependencies policy,
        CharacterBreakdownActionExecutionDependencies execution,
        CharacterPrimitiveSurvivalRunner primitiveSurvivalRunner = null)
    {
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        _ = policy ?? throw new ArgumentNullException(nameof(policy));
        _ = execution ?? throw new ArgumentNullException(nameof(execution));
        breakdownRandom = policy.BreakdownRandom;
        needBalanceRuntime = policy.NeedBalanceRuntime;
        itemCatalog = policy.ItemCatalog;
        bodyHealthCommands = policy.BodyHealthCommands;
        performance = policy.Performance;
        stateStore = execution.StateStore;
        safeDrinkPlanner = execution.SafeDrinkPlanner;
        emergencyMovement = execution.EmergencyMovement;
        diagnostics = execution.Diagnostics;
        consequences = execution.Consequences;
        fieldMeals = execution.FieldMeals;
        calendar = execution.Calendar;
        waterPublications = execution.WaterPublications;
        this.primitiveSurvivalRunner = primitiveSurvivalRunner;
        corpseConsumption = new CharacterCorpseConsumptionTransaction(
            world, stateStore, consequences, calendar);
        CreateActionRoutines();
    }

    public bool TryRunActive(CharacterActor actor, out string status)
    {
        status = string.Empty;
        if (!stateStore.TryGetWritable(actor, out CharacterDeprivationState state)
            || state.breakdown == null
            || !state.breakdown.active)
        {
            return false;
        }

        if (state.breakdown.kind == CharacterBreakdownKind.ViolentImpulse)
            state.breakdown.kind = CharacterDeprivationRuntime.ResolveBreakdownKind(state.breakdown.cause);

        if (variants != null && !variants.EnsureSelected(actor, state, out status))
            return true; // Keep the unresolved episode and expose its actual missing capability.

        if (runningActions.TryGetValue((CharacterId)state.characterId, out RunningBreakdownAction running)
            && running.Matches(actor, state.breakdown.kind, state.breakdownGeneration, running.IntentLease)
            && actor.Brain?.IsExternalIntentCurrent(running.IntentLease) == true)
        {
            status = GetBreakdownLabel(state.breakdown.kind) + " 진행 중";
            return true;
        }

        if (!actionRoutines.ContainsKey(state.breakdown.kind))
        {
            state.breakdown.kind = ResolveBreakdownKind(state.breakdown.cause);
            status = "붕괴 행동을 다시 고르는 중";
            return true;
        }

        status = GetBreakdownLabel(state.breakdown.kind);
        if (actor.Brain == null
            || !actor.Brain.TryBeginExternallyDrivenAction(
                IntentOwnerId,
                CharacterActionIntentKind.Breakdown,
                "결핍 붕괴",
                status,
                "붕괴 행동이 끝날 때까지 유지",
                out CharacterActionIntentLease intentLease))
        {
            status = "붕괴 행동 권위를 획득하지 못함";
            return true;
        }

        if (!TryStart(actor, state.breakdown.kind, intentLease))
            status = "붕괴 행동을 시작하지 못함";
        return true;
    }

    public void Begin(
        CharacterActor actor,
        CharacterBreakdownKind kind,
        CharacterActionIntentLease intentLease) => TryStart(actor, kind, intentLease);

    private bool TryStart(CharacterActor actor, CharacterBreakdownKind kind,
        CharacterActionIntentLease intentLease)
    {
        bool admitted = false;
        CharacterId actorId = default;
        RunningBreakdownAction run = null;
        try
        {
            if (!string.Equals(intentLease.OwnerId, IntentOwnerId, StringComparison.Ordinal)
                || intentLease.Kind != CharacterActionIntentKind.Breakdown
                || actor?.Brain?.IsExternalIntentCurrent(intentLease) != true
                || !stateStore.TryGetWritable(actor, out CharacterDeprivationState state)
                || state.breakdown == null || !state.breakdown.active || state.breakdown.kind != kind)
                return false;

            if (variants != null && !variants.EnsureSelected(actor, state, out _)) return false;

            actorId = CharacterPersistentIdentity.Require(actor);
            if (runningActions.TryGetValue(actorId, out RunningBreakdownAction current)
                && current.Matches(actor, kind, state.breakdownGeneration, intentLease))
            {
                admitted = true;
                return true;
            }

            run = new RunningBreakdownAction(actor, kind, state.breakdownGeneration, intentLease);
            runningActions[actorId] = run;
            try
            {
                Coroutine coroutine = actor.StartCoroutine(RunBreakdownAction(actor, actorId, kind,
                    state.breakdownGeneration, intentLease, run));
                if (coroutine == null && IsCurrentRun(actorId, run))
                    throw new InvalidOperationException("Breakdown coroutine was not scheduled.");
                admitted = true;
                return true;
            }
            catch
            {
                CompleteRunningAction(actorId, run);
                throw;
            }
        }
        finally
        {
            if (!admitted && string.Equals(intentLease.OwnerId, IntentOwnerId, StringComparison.Ordinal)
                && intentLease.Kind == CharacterActionIntentKind.Breakdown
                && !ReplacementSharesIntent(actorId, run, actor, intentLease)
                && actor?.Brain?.IsExternalIntentCurrent(intentLease) == true)
                actor.Brain.EndExternallyDrivenAction(intentLease, clearFailures: true);
        }
    }

    public bool TryBegin(
        CharacterActor actor,
        CharacterBreakdownKind kind)
    {
        if (actor?.Brain == null
            || !actor.Brain.TryBeginExternallyDrivenAction(
                IntentOwnerId,
                CharacterActionIntentKind.Breakdown,
                "결핍 붕괴",
                GetBreakdownLabel(kind),
                "붕괴 행동이 끝날 때까지 유지",
                out CharacterActionIntentLease intentLease))
        {
            return false;
        }

        return TryStart(actor, kind, intentLease);
    }

    public void ReleaseActor(CharacterId actorId)
    {
        if (actorId.IsValid)
        {
            runningActions.Remove(actorId);
        }
    }

    public void Reset()
    {
        runningActions.Clear();
    }

    private IEnumerator RunBreakdownAction(
        CharacterActor actor,
        CharacterId actorId,
        CharacterBreakdownKind kind,
        int generation,
        CharacterActionIntentLease intentLease,
        RunningBreakdownAction run)
    {
        try
        {
            if (!IsCurrentRun(actorId, run))
                yield break;
            if (variants != null)
            {
                IEnumerator action = RunWhileCurrent(variants.Run(actor, intentLease),
                    () => IsCurrentRun(actorId, run) && CanCommit(actor, intentLease) && !WantsControlRecovery(actor));
                try { yield return action; }
                finally { (action as IDisposable)?.Dispose(); }
                if (IsCurrentRun(actorId, run) && CanCommit(actor, intentLease))
                    TryFinishControlRecovery(actor, afterDisposal: true);
            }
            else if (actionRoutines.TryGetValue(
                    kind,
                    out Func<CharacterActor, CharacterActionIntentLease, IEnumerator> routine))
            {
                IEnumerator action = RunWhileCurrent(routine(actor, intentLease),
                    () => IsCurrentRun(actorId, run) && CanCommit(actor, intentLease));
                try { yield return action; }
                finally { (action as IDisposable)?.Dispose(); }
            }

        }
        finally
        {
            bool wasCurrent = CompleteRunningAction(actorId, run);
            bool replacementSharesIntent = ReplacementSharesIntent(actorId, run, actor, intentLease);
            if (!replacementSharesIntent && actor?.Brain?.IsExternalIntentCurrent(intentLease) == true)
            {
                actor.Brain.EndExternallyDrivenAction(
                    intentLease,
                    clearFailures: true);
            }
            if (wasCurrent
                && actor != null
                && !actor.IsDead
                && stateStore.TryGet(actor, out CharacterDeprivationState current)
                && current.breakdown != null
                && current.breakdown.active
                && current.breakdownGeneration != generation)
            {
                TryRunActive(actor, out _);
            }
        }
    }


    private bool IsCurrentRun(CharacterId actorId, RunningBreakdownAction run) =>
        runningActions.TryGetValue(actorId, out RunningBreakdownAction current) && ReferenceEquals(current, run);

    private static IEnumerator RunWhileCurrent(IEnumerator action, Func<bool> isCurrent)
    {
        try
        {
            while (isCurrent() && action.MoveNext())
            {
                object current = action.Current;
                if (current is IEnumerator nested)
                {
                    IEnumerator guardedNested = RunWhileCurrent(nested, isCurrent);
                    try { yield return guardedNested; }
                    finally { (guardedNested as IDisposable)?.Dispose(); }
                }
                else
                    yield return current;
            }
        }
        finally
        {
            (action as IDisposable)?.Dispose();
        }
    }

    private bool ReplacementSharesIntent(CharacterId actorId, RunningBreakdownAction run,
        CharacterActor actor, CharacterActionIntentLease lease) =>
        runningActions.TryGetValue(actorId, out RunningBreakdownAction replacement)
        && !ReferenceEquals(replacement, run) && replacement.SharesIntent(actor, lease);

    private bool CompleteRunningAction(CharacterId actorId, RunningBreakdownAction run)
    {
        if (!IsCurrentRun(actorId, run)) return false;
        runningActions.Remove(actorId);
        return true;
    }

    internal void RecoverCorpsePublications() => corpseConsumption.RecoverCorpsePublications();

    internal bool TryConsumeHumanoidCorpse(CharacterActor actor, WorldItemStackSnapshot selected,
        float recovery, int standDistance, string operationId, string reasonCode) =>
        corpseConsumption.TryConsumeHumanoidCorpse(actor, selected, recovery, standDistance, operationId, reasonCode);

    private IEnumerator RunDesperateRelief(
        CharacterActor actor,
        CharacterActionIntentLease intentLease)
    {
        if (!TryChooseAccidentPosition(actor, out Vector2Int target))
        {
            yield break;
        }

        yield return emergencyMovement.MoveNear(actor, target, 0);
        if (!CanCommit(actor, intentLease))
        {
            yield break;
        }

        Vector2Int position = actor.GetNowXY();
        string id = GetPersistentId(actor);
        world.AddFilth(WorldFilthType.Waste, position, 22f, id, 0.8f);
        world.AddFilth(WorldFilthType.Stain, position, 8f, id, 0.55f, wallStain: true);
        RecoverNeed(
            actor,
            CharacterCondition.EXCRETION,
            90f,
            CharacterNeedRecoverySource.Emergency);
        consequences.EndActiveBreakdownIfRelieved(actor);
        actor.ChangesStat(CharacterCondition.HYGIENE, -25f);
        actor.ApplyMoodFactor("survival:public-accident", "아무 데서나 사고를 냄", -10f, 360f, 1);
        consequences.ApplyWitnessMood(actor, position, "끔찍한 사고를 목격함", -4f);
        consequences.RecordTaboo(actor, "통제력을 잃고 던전을 오염시켰다");
    }


    private IEnumerator RunDesperateDrink(
        CharacterActor actor,
        CharacterActionIntentLease intentLease,
        bool allowWaste,
        bool safeOnly = false,
        string preferredSourceId = null,
        bool worldSourceOnly = false)
    {
        diagnostics.DesperateDrinkAttempts++;
        CharacterId actorId = CharacterPersistentIdentity.Require(actor);
        if (!worldSourceOnly && world.TryGetGrid(out Grid grid)
            && safeDrinkPlanner.TryFindReservableWaterStack(
                grid,
                actor,
                actorId.Value,
                out WorldItemStockCandidate waterStack,
                out Vector2Int approach,
                out Queue<GridMoveStep> path,
                out _,
                countSafeReliefPlan: false))
        {
            try
            {
                yield return emergencyMovement.MoveNear(actor, approach, 0, path);
                if (CanCommit(actor, intentLease)
                    && actor.GetNowXY() == approach
                    && Manhattan(actor.GetNowXY(), waterStack.Position) <= 1)
                {
                    diagnostics.DesperateDrinkStackArrivals++;
                    if (world.TryConsumeStack(
                            waterStack.StackId,
                            1,
                            $"breakdown-drink:{actorId.Value}:{waterStack.StackId}",
                            "breakdown-emergency-drink",
                            out _))
                    {
                        diagnostics.DesperateDrinkStackConsumptions++;
                        RecoverNeed(
                            actor,
                            CharacterCondition.THIRST,
                            65f,
                            CharacterNeedRecoverySource.Emergency);
                        actor.ApplyMoodFactor(
                            "survival:clean-water",
                            "물을 마심",
                            2f,
                            90f,
                            1);
                        consequences.EndActiveBreakdownIfRelieved(actor);
                        yield break;
                    }
                }
                else
                {
                    diagnostics.DesperateDrinkStackMoveFailures++;
                }
            }
            finally
            {
                safeDrinkPlanner.Release(actorId.Value, approach);
            }
        }

        Vector2Int facilityApproach = default;
        if (!worldSourceOnly && world.TryGetGrid(out grid)
            && safeDrinkPlanner.TryFindReservableWaterFacility(
                grid,
                actor,
                actorId.Value,
                out BuildableObject waterFacility,
                out facilityApproach,
                out Queue<GridMoveStep> facilityPath,
                out _))
        {
            yield return emergencyMovement.MoveNear(
                actor,
                facilityApproach,
                0,
                facilityPath);
            if (CanCommit(actor, intentLease)
                && waterFacility != null
                && !waterFacility.IsGridDestroyed
                && actor.GetNowXY() == facilityApproach
                && Manhattan(actor.GetNowXY(), waterFacility.centerPos) <= 1)
            {
                RecoverNeed(
                    actor,
                    CharacterCondition.THIRST,
                    65f,
                    CharacterNeedRecoverySource.Emergency);
                consequences.EndActiveBreakdownIfRelieved(actor);
                safeDrinkPlanner.Release(actorId.Value, facilityApproach);
                actor.ApplyMoodFactor("survival:well-water", "수원에서 물을 마심", 1f, 90f, 1);
                yield break;
            }
        }

        if (safeDrinkPlanner.HasReservation(actorId.Value))
        {
            safeDrinkPlanner.Release(actorId.Value, facilityApproach);
        }

        WorldWaterSourceSnapshot source;
        bool sourceFound = string.IsNullOrEmpty(preferredSourceId)
            ? world.TryFindDrinkSource(actor.GetNowXY(), allowFoul: !safeOnly, out source)
            : world.TryGetWaterSource(preferredSourceId, out source) && source.CanDrink;
        if (sourceFound
            && (!safeOnly || source.Quality == WorldWaterQuality.Clean))
        {
            int standDistance = source.TerrainType == GridCellTerrainType.DeepWater ? 1 : 0;
            yield return emergencyMovement.MoveNear(actor, source.Position, standDistance);
            if (CanCommit(actor, intentLease)
                && Manhattan(actor.GetNowXY(), source.Position) <= standDistance)
            {
                var data = new CharacterWaterFactData
                {
                    characterId = actorId.Value, characterName = actor.BuildingDisplayName,
                    sourceId = source.SourceId, sourceKind = CharacterWaterSourceKind.WorldWater,
                    quality = source.Quality, pathogenDiseaseId = source.PathogenDiseaseId,
                    absoluteDay = Math.Max(1, calendar.Day)
                };
                DomainFactLease lease = waterPublications.Reserve(new CharacterWaterConsumedFact(data, true));

                CharacterBreakdownWorld.WaterTransactionSnapshot waterBefore;
                CharacterMoodDeliveryTransactionSnapshot statsBefore;
                CharacterDeprivationAggregateState deprivationBefore;
                ICharacterBodyHealthPersistence bodyPersistence;
                DungeonCharacterBodyHealthSaveData bodyBefore;
                try
                {
                    waterBefore = world.CaptureWater();
                    statsBefore = actor.Stats?
                        .CaptureMoodDeliveryTransactionState();
                    deprivationBefore = stateStore.CaptureTransactionState();
                    bodyPersistence = bodyHealthCommands
                        as ICharacterBodyHealthPersistence;
                    if (source.Quality != WorldWaterQuality.Clean
                        && bodyPersistence == null)
                    {
                        throw new InvalidOperationException(
                            "Breakdown foul-water rollback requires body-health persistence.");
                    }
                    bodyBefore = bodyPersistence?.Capture();
                }
                catch
                {
                    waterPublications.Cancel(lease);
                    throw;
                }

                bool drank;
                WorldWaterQuality quality;
                float consumed;
                bool mayBeCommitted = false;
                try
                {
                    drank = world.TryDrink(
                        source.SourceId,
                        ApplyPersonalWaterConsumption(1f),
                        out quality,
                        out consumed)
                        && consumed > 0f && quality == source.Quality;
                    if (drank)
                    {
                        float healthBefore = actor.CurrentHealth;
                        float thirstBefore = SnapshotStat(
                            statsBefore,
                            CharacterCondition.THIRST);
                        float hygieneBefore = SnapshotStat(
                            statsBefore,
                            CharacterCondition.HYGIENE);
                        float moodBefore = SnapshotStat(
                            statsBefore,
                            CharacterCondition.MOOD);
                        float infectionBefore = deprivationBefore.TryGet(
                            actorId,
                            out CharacterDeprivationState deprivationSnapshot)
                                ? deprivationSnapshot.infectionBurden
                                : 0f;
                        RecoverNeed(
                            actor,
                            CharacterCondition.THIRST,
                            GetWaterRecovery(quality),
                            CharacterNeedRecoverySource.Emergency);
                        consequences.EndActiveBreakdownIfRelieved(actor);
                        if (quality != WorldWaterQuality.Clean)
                        {
                            bodyHealthCommands.ApplyLegacyDamage(
                                actor,
                                quality == WorldWaterQuality.Foul ? 5f : 2f,
                                "오염된 물",
                                allowDeath: true);
                            actor.ChangesStat(CharacterCondition.HYGIENE, -12f);
                            consequences.AddInfection(
                                actor,
                                quality == WorldWaterQuality.Foul ? 22f : 10f);
                            actor.ApplyMoodFactor(
                                "survival:foul-water",
                                "썩은 물을 삼킴",
                                -7f,
                                240f,
                                1);
                        }

                        float infectionAfter = stateStore.TryGet(
                            actorId,
                            out CharacterDeprivationState currentDeprivation)
                                ? currentDeprivation.infectionBurden
                                : infectionBefore;
                        data.consumed = consumed;
                        data.thirstBefore = thirstBefore;
                        data.thirstAfter = GetNeed(actor, CharacterCondition.THIRST);
                        data.healthBefore = healthBefore;
                        data.healthAfter = actor.CurrentHealth;
                        data.hygieneBefore = hygieneBefore;
                        data.hygieneAfter = GetNeed(actor, CharacterCondition.HYGIENE);
                        data.infectionBefore = infectionBefore;
                        data.infectionAfter = infectionAfter;
                        data.moodBefore = moodBefore;
                        data.moodAfter = actor.Stats?.Mood ?? moodBefore;
                        var delivery = waterPublications.Publish(lease, new CharacterWaterConsumedFact(data));
                        mayBeCommitted = delivery.MayBeCommitted;
                        if (!mayBeCommitted)
                            throw new InvalidOperationException("breakdown-water-publication-rejected:" + delivery.Detail);
                    }
                }
                catch
                {
                    if (!mayBeCommitted)
                    {
                        waterPublications.Cancel(lease);
                        RestoreWorldDrinkTransaction(actor, waterBefore, statsBefore,
                            deprivationBefore, bodyPersistence, bodyBefore);
                    }
                    throw;
                }

                if (!drank)
                {
                    waterPublications.Cancel(lease);
                    RestoreWorldDrinkTransaction(
                        actor,
                        waterBefore,
                        statsBefore,
                        deprivationBefore,
                        bodyPersistence,
                        bodyBefore);
                    yield break;
                }

                if (!waterPublications.Deliver(actorId.Value, out string deliveryFailure))
                    throw new InvalidOperationException("water-effects-applied-publication-pending:" + deliveryFailure);
                yield break;
            }
        }

        if (!CanCommit(actor, intentLease)
            || !allowWaste
            || GetNeed(actor, CharacterCondition.EXCRETION) > 25f)
        {
            yield break;
        }

        Vector2Int position = actor.GetNowXY();
        string id = GetPersistentId(actor);
        world.AddFilth(WorldFilthType.Waste, position, 12f, id, 0.95f);
        RecoverNeed(
            actor,
            CharacterCondition.EXCRETION,
            70f,
            CharacterNeedRecoverySource.Emergency);
        RecoverNeed(
            actor,
            CharacterCondition.THIRST,
            25f,
            CharacterNeedRecoverySource.Emergency);
        consequences.EndActiveBreakdownIfRelieved(actor);
        actor.ChangesStat(CharacterCondition.HYGIENE, -35f);
        bodyHealthCommands.ApplyLegacyDamage(
            actor,
            7f,
            "체액 오염 섭취",
            allowDeath: true);
        consequences.AddInfection(actor, 35f);
        actor.ApplyMoodFactor("survival:taboo-drink", "마셔서는 안 될 것을 마심", -14f, 600f, 1);
        consequences.RecordTaboo(actor, "갈증 끝에 자신의 오염물을 마셨다");
    }


    private IEnumerator RunDesperateEat(
        CharacterActor actor,
        CharacterActionIntentLease intentLease)
    {
        if (TryFindEmergencyFood(actor, out WorldItemStackSnapshot food))
        {
            yield return emergencyMovement.MoveNear(actor, food.Position, 0);
            if (!CanCommit(actor, intentLease)
                || Manhattan(actor.GetNowXY(), food.Position) != 0)
            {
                yield break;
            }

            // Authored meals must use the same physical consumption authority as
            // ordinary and primitive meals. Directly deleting their stack here
            // bypassed nutrition projection, mood policy and PhysicalMealConsumedEvent,
            // making starvation breakdowns appear to eat while the rest of the
            // simulation saw no meal at all.
            if (itemCatalog.TryGet(
                    (ItemDefinitionId)food.ItemId,
                    out ItemDefinitionSO mealDefinition)
                && mealDefinition.TryGetFeature(out FoodItemFeature _))
            {
                if (fieldMeals.TryConsumeFieldMeal(
                        actor,
                        (ItemStackId)food.StackId,
                        out MealConsumptionResult mealResult)
                    && mealResult.Success)
                {
                    consequences.EndActiveBreakdownIfRelieved(actor);
                }
                yield break;
            }

            if (food.ItemId == DarkSurvivalItemDefinitions.HumanoidCorpseItemId)
            {
                TryConsumeHumanoidCorpse(actor, food, 75f, 0,
                    $"breakdown-eat:{GetPersistentId(actor)}:{food.StackId}",
                    "breakdown-emergency-food");
                yield break;
            }

            if (world.TryConsumeStack(
                    food.StackId,
                    1,
                    $"breakdown-eat:{GetPersistentId(actor)}:{food.StackId}",
                    "breakdown-emergency-food",
                    out WorldItemStackSnapshot consumed))
            {
                bool humanoid = consumed.ItemId == DarkSurvivalItemDefinitions.HumanoidCorpseItemId
                    || consumed.ItemId == DarkSurvivalItemDefinitions.HumanoidMeatItemId;
                actor.Stats?.RecoverNeed(
                    CharacterCondition.HUNGER,
                    humanoid ? 75f : 55f,
                    CharacterNeedRecoverySource.Emergency);
                consequences.EndActiveBreakdownIfRelieved(actor);
                if (humanoid)
                {
                    corpseConsumption.ApplyCannibalismConsequences(actor, consumed);
                }
                else if (IsUnsafeFood(consumed))
                {
                    bodyHealthCommands.ApplyLegacyDamage(
                        actor,
                        3f,
                        "오염 음식",
                        allowDeath: true);
                    consequences.AddInfection(actor, 12f);
                }
                yield break;
            }
        }

        CharacterActor victim = FindLivingVictim(actor, world.Characters);
        if (victim == null)
        {
            yield break;
        }

        if (stateStore.TryGetWritable(actor, out CharacterDeprivationState state))
        {
            state.breakdown.targetId = GetPersistentId(victim);
            state.breakdown.targetGridX = victim.GetNowXY().x;
            state.breakdown.targetGridY = victim.GetNowXY().y;
        }

        while (CanCommit(actor, intentLease)
            && victim != null
            && !victim.IsDead)
        {
            yield return emergencyMovement.MoveNear(actor, victim.GetNowXY(), 1);
            if (!CanCommit(actor, intentLease)
                || victim == null
                || victim.IsDead)
            {
                break;
            }

            if (Manhattan(actor.GetNowXY(), victim.GetNowXY()) > 1)
            {
                break;
            }

            float damage = Mathf.Max(
                4f,
                6f * performance.Evaluate(
                    actor,
                    "performance:combat:melee-power").Value);
            bodyHealthCommands.ApplyLegacyDamage(
                victim,
                damage,
                $"굶주린 {actor.Identity?.DisplayName ?? actor.name}의 습격",
                allowDeath: true);
            if (!victim.IsDead)
            {
                bodyHealthCommands.ApplyLegacyDamage(
                    actor,
                    Mathf.Max(
                        1f,
                        1.75f * performance.Evaluate(
                            victim,
                            "performance:combat:melee-power").Value),
                    "필사적인 반격",
                    allowDeath: true);
            }
            yield return CannibalAttackDelay;
        }

        if (victim != null && victim.IsDead)
        {
            yield return CorpseSpawnDelay;
            WorldItemStackSnapshot corpse = FindHumanoidCorpse(victim);
            if (CanCommit(actor, intentLease) && corpse != null)
            {
                TryConsumeHumanoidCorpse(actor, corpse, 85f, 1,
                    $"breakdown-cannibal:{GetPersistentId(actor)}:{corpse.StackId}",
                    "breakdown-cannibal-corpse");
            }
        }
    }


    private IEnumerator RunCollapse(
        CharacterActor actor,
        CharacterActionIntentLease intentLease)
    {
        if (actor == null)
        {
            yield break;
        }

        actor.AddActivity(CharacterActivityEvent.Create(
            CharacterActivityKinds.Health,
            CharacterActivityOutcomes.Started,
            "바닥에 쓰러져 잠듦",
            actionId: "survival/collapse",
            sentiment: -0.65f,
            bubbleEligible: true));
        yield return CollapseDelay;
        if (CanCommit(actor, intentLease))
        {
            RecoverNeed(
                actor,
                CharacterCondition.SLEEP,
                20f,
                CharacterNeedRecoverySource.Emergency);
            consequences.EndActiveBreakdownIfRelieved(actor);
            actor.ApplyMoodFactor("survival:floor-collapse", "차가운 바닥에서 깨어남", -5f, 180f, 1);
        }
    }


    private IEnumerator RunDesperateWash(CharacterActor actor, CharacterActionIntentLease intentLease)
    {
        if (primitiveSurvivalRunner == null)
            throw new InvalidOperationException("Breakdown wash requires the physical primitive care runtime.");
        yield return primitiveSurvivalRunner.RunBreakdownWash(actor, intentLease);
        if (CanCommit(actor, intentLease)) consequences.EndActiveBreakdownIfRelieved(actor);
    }

    private IEnumerator RunNeedRecovery(CharacterActor actor, CharacterActionIntentLease intentLease)
    {
        CharacterCondition selected = CharacterCondition.FUN;
        float lowest = 1f;
        foreach (CharacterCondition condition in new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST,
                     CharacterCondition.SLEEP, CharacterCondition.EXCRETION, CharacterCondition.HYGIENE, CharacterCondition.FUN })
        {
            float target = Mathf.Max(1f, actor.Stats.GetNeedResponse(condition).resumeTarget);
            float ratio = actor.stats[condition] / target;
            if (ratio < lowest) { lowest = ratio; selected = condition; }
        }
        IEnumerator care = selected switch {
            CharacterCondition.HUNGER => RunDesperateEat(actor, intentLease),
            CharacterCondition.THIRST => RunDesperateDrink(actor, intentLease, allowWaste: true),
            CharacterCondition.SLEEP => RunCollapse(actor, intentLease),
            CharacterCondition.EXCRETION => RunDesperateRelief(actor, intentLease),
            CharacterCondition.HYGIENE => RunDesperateWash(actor, intentLease),
            _ => null
        };
        if (care != null)
        { yield return care; consequences.EndActiveBreakdownIfRelieved(actor); yield break; }
        if (stateStore.TryGetWritable(actor, out var state))
            state.breakdown.lastReplanReason = "실제 안정 활동이나 동료의 도움이 필요함";
    }

    private bool TryChooseAccidentPosition(CharacterActor actor, out Vector2Int position)
    {
        position = actor != null ? actor.GetNowXY() : default;
        if (actor == null || !world.TryGetGrid(out Grid grid))
        {
            return false;
        }

        Vector2Int origin = actor.GetNowXY();
        GridCell best = null;
        int bestPriority = int.MaxValue;
        int bestDistance = int.MaxValue;
        int minX = Mathf.Max(0, origin.x - AccidentSearchRadius);
        int maxX = Mathf.Min(grid.width - 1, origin.x + AccidentSearchRadius);
        for (int x = minX; x <= maxX; x++)
        {
            Vector2Int candidate = new Vector2Int(x, origin.y);
            GridCell cell = grid.GetGridCell(candidate);
            if (cell == null || !grid.IsWalkable(candidate))
            {
                continue;
            }

            int priority = world.GetAccidentLocationPriority(grid, cell);
            int candidateDistance = Mathf.Abs(x - origin.x);
            if (best != null
                && (priority > bestPriority
                    || (priority == bestPriority
                        && candidateDistance >= bestDistance)))
            {
                continue;
            }

            best = cell;
            bestPriority = priority;
            bestDistance = candidateDistance;
        }
        if (best == null)
        {
            return false;
        }

        position = best.Position;
        return true;
    }


    internal bool TryFindEmergencyFood(CharacterActor actor, out WorldItemStackSnapshot food)
    {
        food = null;
        return actor != null
            && world.TryFindBestAvailableStack(
                actor.GetNowXY(),
                GetEmergencyFoodRank,
                out food);
    }


    private int GetEmergencyFoodRank(string itemId)
    {
        if (!itemCatalog.TryGet((ItemDefinitionId)itemId, out ItemDefinitionSO definition))
        {
            return int.MaxValue;
        }

        ResourceIngredientTag tags =
            definition.GetFeatureOrDefault<ProductionItemFeature>()?.ingredientTags
            ?? ResourceIngredientTag.None;
        if ((tags & (ResourceIngredientTag.Spoiled | ResourceIngredientTag.Forbidden)) != 0)
        {
            return 0;
        }
        if (WildlifeItemDefinitions.TryGetSpeciesIdFromCarcass(itemId, out _)) return 1;
        if (itemId == DarkSurvivalItemDefinitions.HumanoidCorpseItemId) return 2;
        if (itemId == DarkSurvivalItemDefinitions.HumanoidMeatItemId) return 3;
        return definition.TryGetFeature(out FoodItemFeature _)
            ? 4
            : int.MaxValue;
    }

    private bool IsUnsafeFood(WorldItemStackSnapshot stack)
    {
        if (stack == null || stack.Contamination > 0.01f)
        {
            return stack != null;
        }

        if (!itemCatalog.TryGet(
                (ItemDefinitionId)stack.ItemId,
                out ItemDefinitionSO definition))
        {
            return false;
        }

        ResourceIngredientTag tags =
            definition.GetFeatureOrDefault<ProductionItemFeature>()?.ingredientTags
            ?? ResourceIngredientTag.None;
        return (tags & (ResourceIngredientTag.Spoiled | ResourceIngredientTag.Forbidden)) != 0;
    }


    internal static CharacterActor FindLivingVictim(
        CharacterActor attacker, IReadOnlyList<CharacterActor> characters)
    {
        if (attacker == null)
        {
            return null;
        }

        // This synchronous selection owns one eligibility/position read. Count
        // neighbours by occupied grid cell instead of re-reading every body's
        // health for every candidate. Nothing is retained after this query.
        var candidates = new List<(CharacterActor Actor, Vector2Int Position)>(characters.Count);
        var occupants = new Dictionary<Vector2Int, int>();
        for (int index = 0; index < characters.Count; index++)
        {
            CharacterActor candidate = characters[index];
            if (!IsEligibleHumanoid(candidate)) continue;
            Vector2Int position = candidate.GetNowXY();
            candidates.Add((candidate, position));
            occupants.TryGetValue(position, out int count);
            occupants[position] = count + 1;
        }

        CharacterActor best = null;
        float bestHealthRatio = float.PositiveInfinity;
        int bestNearbyCount = int.MaxValue;
        float bestSentiment = float.PositiveInfinity;
        int bestDistance = int.MaxValue;
        Vector2Int origin = attacker.GetNowXY();
        for (int index = 0; index < candidates.Count; index++)
        {
            (CharacterActor candidate, Vector2Int position) = candidates[index];
            if (candidate == attacker)
            {
                continue;
            }

            float healthRatio =
                candidate.CurrentHealth / Mathf.Max(1f, candidate.MaxHealth);
            int nearbyCount = CountNearbyHumanoids(occupants, position, 3);
            float sentiment =
                attacker.SocialMemory?.GetRelationshipSentiment(candidate) ?? 0f;
            int distance = Manhattan(origin, position);
            if (best != null
                && (healthRatio > bestHealthRatio
                    || Mathf.Approximately(healthRatio, bestHealthRatio)
                    && (nearbyCount > bestNearbyCount
                        || nearbyCount == bestNearbyCount
                        && (sentiment > bestSentiment
                            || Mathf.Approximately(sentiment, bestSentiment)
                            && distance >= bestDistance))))
            {
                continue;
            }

            best = candidate;
            bestHealthRatio = healthRatio;
            bestNearbyCount = nearbyCount;
            bestSentiment = sentiment;
            bestDistance = distance;
        }

        return best;
    }


    private static int CountNearbyHumanoids(
        Dictionary<Vector2Int, int> occupants, Vector2Int origin, int radius)
    {
        int count = -1; // The center is an eligible occupant, not its own neighbour.
        for (int y = -radius; y <= radius; y++)
        {
            int horizontalRadius = radius - Mathf.Abs(y);
            for (int x = -horizontalRadius; x <= horizontalRadius; x++)
            {
                if (occupants.TryGetValue(origin + new Vector2Int(x, y), out int occupantsAtCell))
                    count += occupantsAtCell;
            }
        }

        return count;
    }


    private WorldItemStackSnapshot FindHumanoidCorpse(CharacterActor victim)
    {
        if (victim == null)
        {
            return null;
        }

        string victimId = GetPersistentId(victim);
        IReadOnlyList<WorldItemStackSnapshot> stacks =
            world.GetStacksAt(victim.GetNowXY(), includeStored: true);
        for (int index = 0; index < stacks.Count; index++)
        {
            WorldItemStackSnapshot stack = stacks[index];
            if (stack != null
                && stack.ItemId ==
                    DarkSurvivalItemDefinitions.HumanoidCorpseItemId
                && string.Equals(
                    stack.SourceCharacterId,
                    victimId,
                    StringComparison.Ordinal))
            {
                return stack;
            }
        }

        return null;
    }


    private static void GetViolentImpulseThresholds(
        CharacterAiPersonality personality,
        out float vandalThreshold,
        out float assaultThreshold)
    {
        float risk01 = personality != null
            ? Mathf.InverseLerp(0.25f, 2f, personality.riskTaking)
            : 0.5f;
        float order01 = personality != null
            ? Mathf.InverseLerp(0.25f, 2f, personality.orderliness)
            : 0.5f;
        float social01 = personality != null
            ? Mathf.InverseLerp(0.25f, 2f, personality.sociability)
            : 0.5f;
        float vandalWeight = 0.25f + (1f - order01) * 0.35f;
        float assaultWeight = 0.2f + risk01 * 0.4f + (1f - social01) * 0.1f;
        float restlessWeight = 0.2f + (1f - risk01) * 0.25f;
        float total = vandalWeight + assaultWeight + restlessWeight;
        vandalThreshold = vandalWeight / total;
        assaultThreshold = vandalThreshold + assaultWeight / total;
    }


    internal static CharacterAiPersonality GetPersonality(CharacterActor actor)
    {
        return actor != null && actor.Identity != null && actor.Identity.Data != null
            ? actor.Identity.Data.aiPersonality
            : null;
    }

    private float ApplyPersonalWaterConsumption(float amount)
    {
        return needBalanceRuntime.ApplyPersonalContinuousWaterMultiplier(amount);
    }

    private static float GetWaterRecovery(WorldWaterQuality quality)
    {
        return quality switch
        {
            WorldWaterQuality.Clean => 65f,
            WorldWaterQuality.Unsafe => 55f,
            _ => 45f
        };
    }

    private void RestoreWorldDrinkTransaction(
        CharacterActor actor,
        CharacterBreakdownWorld.WaterTransactionSnapshot waterBefore,
        CharacterMoodDeliveryTransactionSnapshot statsBefore,
        CharacterDeprivationAggregateState deprivationBefore,
        ICharacterBodyHealthPersistence bodyPersistence,
        DungeonCharacterBodyHealthSaveData bodyBefore)
    {
        world.RestoreWater(waterBefore);
        stateStore.RestoreTransactionState(deprivationBefore);
        if (bodyPersistence != null && bodyBefore != null)
        {
            bodyPersistence.PublishRestore(
                bodyPersistence.PrepareRestore(bodyBefore));
        }
        if (statsBefore != null)
            actor.Stats?.RestoreMoodDeliveryTransactionState(statsBefore);
    }

    private static void RecoverNeed(
        CharacterActor actor,
        CharacterCondition condition,
        float amount,
        CharacterNeedRecoverySource source)
    {
        actor?.Stats?.RecoverNeed(condition, amount, source);
    }

    private static float GetNeed(
        CharacterActor actor,
        CharacterCondition condition)
    {
        return actor != null
            && actor.Stats != null
            && actor.Stats.Stats.TryGetValue(condition, out float value)
                ? Mathf.Clamp(value, 0f, 100f)
                : 100f;
    }

    private static float SnapshotStat(
        CharacterMoodDeliveryTransactionSnapshot snapshot,
        CharacterCondition condition) =>
        snapshot != null
        && snapshot.Stats != null
        && snapshot.Stats.TryGetValue(condition, out float value)
            ? value
            : 0f;

    private static bool IsEligibleHumanoid(CharacterActor actor)
    {
        return actor != null
            && !actor.IsDead
            && actor.CurrentLifecycleState != CharacterLifecycleState.Despawned
            && actor.CurrentLifecycleState != CharacterLifecycleState.OnExpedition;
    }

    private static string GetPersistentId(CharacterActor actor)
    {
        return actor != null
            ? CharacterPersistentIdentity.Require(actor).Value
            : string.Empty;
    }

    private static int Manhattan(Vector2Int a, Vector2Int b)
    {
        return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);
    }

    private static CharacterBreakdownKind ResolveBreakdownKind(
        DeprivationKind kind)
    {
        return CharacterDeprivationRuntime.ResolveBreakdownKind(kind);
    }

    private static string GetBreakdownLabel(CharacterBreakdownKind kind)
    {
        return kind switch
        {
            CharacterBreakdownKind.DesperateRelief => "배변 붕괴",
            CharacterBreakdownKind.DesperateDrink => "갈증 붕괴",
            CharacterBreakdownKind.DesperateEat => "굶주림 붕괴",
            CharacterBreakdownKind.Collapse => "탈진 실신",
            CharacterBreakdownKind.ViolentImpulse => "욕구 회복",
            CharacterBreakdownKind.DesperateWash => "위생 붕괴",
            CharacterBreakdownKind.NeedRecovery => "욕구 회복",
            _ => "붕괴"
        };
    }

    private void CreateActionRoutines()
    {
        actionRoutines[CharacterBreakdownKind.DesperateRelief] =
            RunDesperateRelief;
        actionRoutines[CharacterBreakdownKind.DesperateDrink] =
            (actor, lease) => RunDesperateDrink(
                actor,
                lease,
                allowWaste: true);
        actionRoutines[CharacterBreakdownKind.DesperateEat] =
            RunDesperateEat;
        actionRoutines[CharacterBreakdownKind.Collapse] =
            RunCollapse;
        actionRoutines[CharacterBreakdownKind.DesperateWash] = RunDesperateWash;
        actionRoutines[CharacterBreakdownKind.NeedRecovery] = RunNeedRecovery;
        actionRoutines[CharacterBreakdownKind.ViolentImpulse] = RunNeedRecovery;
    }

    private static bool CanCommit(
        CharacterActor actor,
        in CharacterActionIntentLease intentLease)
    {
        return actor != null
            && !actor.IsDead
            && actor.Brain != null
            && actor.Brain.IsExternalIntentCurrent(intentLease);
    }
}
