using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;

/// <summary>Need-directed episodes. The deprivation owner persists progress; existing
/// item, facility, filth and social commands remain the owners of their effects.</summary>
internal sealed class CharacterBreakdownVariantRunner
{
    private readonly CharacterBreakdownWorld world;
    private readonly CharacterDeprivationStateStore store;
    private readonly IGameClock clock;
    private readonly IRandomStream random;
    private readonly IFieldMealConsumptionCommand meals;
    private readonly IWorldItemStackRuntime items;
    private readonly IWorldFilthQuery filth;
    private readonly IWorldWaterQuery water;
    private readonly IRoomEnvironmentExperienceService rooms;
    private readonly IIdleSocialInteractionCommand social;
    private readonly CharacterEmergencyMovement movement;
    private readonly CharacterDeprivationConsequences consequences;
    private readonly CharacterPrimitiveSurvivalRunner primitive;
    private readonly CharacterBreakdownMealAction eating;
    private readonly Func<CharacterActor, CharacterActionIntentLease, string, IEnumerator> drink;

    internal CharacterBreakdownVariantRunner(CharacterBreakdownWorld world,
        CharacterDeprivationStateStore store, IGameClock clock, IRandomStream random,
        IFieldMealConsumptionCommand meals, IWorldItemStackRuntime items,
        IWorldFilthQuery filth, IWorldWaterQuery water,
        IRoomEnvironmentExperienceService rooms, IIdleSocialInteractionCommand social,
        CharacterEmergencyMovement movement, CharacterDeprivationConsequences consequences,
        CharacterPrimitiveSurvivalRunner primitive,
        Func<CharacterActor, CharacterActionIntentLease, string, IEnumerator> drink)
    {
        this.world = world; this.store = store; this.clock = clock; this.random = random;
        this.meals = meals; this.items = items; this.filth = filth; this.water = water;
        this.rooms = rooms; this.social = social; this.movement = movement;
        this.consequences = consequences; this.primitive = primitive; this.drink = drink;
        eating = new CharacterBreakdownMealAction(meals, store, movement);
    }

    internal bool EnsureSelected(CharacterActor actor, CharacterDeprivationState state, out string status)
    {
        if (state.breakdown.variant != CharacterBreakdownVariant.None)
        {
            status = CharacterBreakdownVariantCatalog.TryGet(state.breakdown.variant, out var saved)
                ? saved.DisplayName : "지원하지 않는 붕괴 사건";
            return CharacterBreakdownVariantCatalog.TryGet(state.breakdown.variant, out _);
        }
        var candidates = new List<(CharacterBreakdownVariant variant, float weight)>();
        CharacterAiPersonality personality = CharacterBreakdownActionRunner.GetPersonality(actor);
        foreach (var definition in CharacterBreakdownVariantCatalog.All)
        {
            if (definition.Cause != state.breakdown.cause || !IsEligible(actor, definition.Variant)) continue;
            float weight = definition.Variant switch
            {
                CharacterBreakdownVariant.FoodBinge or CharacterBreakdownVariant.ImpulsiveDrink => personality.riskTaking,
                CharacterBreakdownVariant.FoodSecurityFixation or CharacterBreakdownVariant.WaterSourceAttachment
                    or CharacterBreakdownVariant.ToiletFixation or CharacterBreakdownVariant.BedFixation => personality.routineAdherence,
                CharacterBreakdownVariant.CompulsiveWash or CharacterBreakdownVariant.CleaningFixation
                    or CharacterBreakdownVariant.ContaminationAvoidance => personality.orderliness,
                CharacterBreakdownVariant.SeekComfort => personality.sociability,
                CharacterBreakdownVariant.SocialWithdrawal => 2.25f - personality.sociability,
                CharacterBreakdownVariant.LeisureFixation => personality.curiosity,
                _ => personality.patience
            };
            weight = Mathf.Max(0.1f, weight);
            if (state.breakdown.previousVariant == definition.Variant) weight *= 0.35f;
            candidates.Add((definition.Variant, weight));
        }
        if (candidates.Count == 0)
        {
            status = state.breakdown.lastReplanReason = "해당 욕구를 해결할 실제 물자·장소·도움이 필요함";
            return false;
        }
        float ticket = random.NextFloat() * candidates.Sum(value => value.weight);
        var chosen = candidates[candidates.Count - 1].variant;
        foreach (var candidate in candidates)
        { ticket -= candidate.weight; if (ticket <= 0f) { chosen = candidate.variant; break; } }
        state.breakdown.variant = chosen;
        CharacterBreakdownVariantCatalog.TryGet(chosen, out var selected);
        status = state.breakdown.lastReplanReason = selected.DisplayName;
        actor.AddActivity(CharacterActivityEvent.Create(CharacterActivityKinds.Health,
            CharacterActivityOutcomes.Started, selected.DisplayName,
            actionId: "survival:breakdown:" + chosen, bubbleEligible: true));
        return true;
    }

    internal bool TryReleaseEpisodeCargo(CharacterActor actor, CharacterDeprivationState state, out string failure)
    {
        failure = string.Empty;
        string operation = "breakdown-food-reserve:" + state.characterId + ":" + state.breakdownGeneration;
        if (actor.CarryInventory == null || !actor.CarryInventory.Items.Any(value => value.ownerOperationId == operation)) return true;
        if (items is IWorldItemCarryRecoveryRuntime recovery)
            return recovery.TryDropCarriedItems(actor, actor.CarryInventory, new[] { operation }, out failure);
        failure = "통제력 회복 후 확보 식량의 실제 내려놓기 기능이 없음";
        return false;
    }

    internal bool IsEligible(CharacterActor actor, CharacterBreakdownVariant variant)
    {
        switch (variant)
        {
            case CharacterBreakdownVariant.FoodBinge: return eating.CanEat(actor);
            case CharacterBreakdownVariant.FoodSecurityFixation:
                return eating.CanEat(actor) && actor.CarryInventory != null
                    && items is IWorldItemQuantityLeaseRuntime && items is IWorldItemCarryRecoveryRuntime;
            case CharacterBreakdownVariant.MealProtest:
                return FindVenue(actor, FacilityRole.Meal, usable: false) != null
                    && !FacilityCandidateScorer.HasUsableCandidate(actor, FacilityRole.Meal);
            case CharacterBreakdownVariant.ImpulsiveDrink:
                return water.GetAllSources().Any(value => value.CanDrink) || HasCleanWater(actor);
            case CharacterBreakdownVariant.WaterSourceAttachment:
                return water.GetAllSources().Any(value => value.CanDrink);
            case CharacterBreakdownVariant.WaterSearchPanic:
                return water.GetAllSources().Any(value => !value.CanDrink);
            case CharacterBreakdownVariant.ExhaustionCollapse: return true;
            case CharacterBreakdownVariant.BedFixation: return FindVenue(actor, FacilityRole.Rest, true) != null;
            case CharacterBreakdownVariant.HypervigilantSleep:
                return FindVenue(actor, FacilityRole.Rest, false) is Facility rest && Stimulated(actor, rest);
            case CharacterBreakdownVariant.ReliefPanic: return true;
            case CharacterBreakdownVariant.AccidentWithdrawal: return HasOwnAccident(actor);
            case CharacterBreakdownVariant.ToiletFixation: return FindVenue(actor, FacilityRole.Toilet, false) != null;
            case CharacterBreakdownVariant.CompulsiveWash:
                return HasCleanWater(actor) || FindVenue(actor, FacilityRole.Hygiene, true) != null;
            case CharacterBreakdownVariant.ContaminationAvoidance:
                return filth.GetCleanlinessPenalty(actor.GetNowXY(), 2) > 0f && TryQuietPlace(actor, out _);
            case CharacterBreakdownVariant.CleaningFixation: return filth.GetAll().Any(value => value.Amount > 0f);
            case CharacterBreakdownVariant.LeisureFixation: return FindVenue(actor, FacilityRole.Entertainment, true) != null;
            case CharacterBreakdownVariant.SocialWithdrawal: return TryQuietPlace(actor, out _);
            case CharacterBreakdownVariant.SeekComfort: return social != null && FindHelper(actor) != null;
            default: return false;
        }
    }

    internal IEnumerator Run(CharacterActor actor, CharacterActionIntentLease lease)
    {
        if (!Current(actor, lease, out var state)) yield break;
        if (state.breakdown.phase == 32)
        {
            consequences.EndBreakdown(actor, state, "저장된 붕괴 행동 완료", 45f);
            yield break;
        }
        CharacterBreakdownVariant variant = state.breakdown.variant;
        if (variant != CharacterBreakdownVariant.ExhaustionCollapse)
        {
            yield return LifeReflex(actor, lease);
            if (!Current(actor, lease, out _) || OtherLethalNeed(actor, lease)) yield break;
        }
        switch (variant)
        {
            case CharacterBreakdownVariant.FoodBinge:
                yield return EatUntil(actor, lease, Mathf.Max(90f, RecoveryTarget(actor, CharacterCondition.HUNGER))); break;
            case CharacterBreakdownVariant.FoodSecurityFixation:
                yield return FoodSecurity(actor, lease); break;
            case CharacterBreakdownVariant.MealProtest:
                yield return Protest(actor, lease); break;
            case CharacterBreakdownVariant.ImpulsiveDrink:
            case CharacterBreakdownVariant.WaterSourceAttachment:
            case CharacterBreakdownVariant.WaterSearchPanic:
                yield return DrinkEpisode(actor, lease, variant); break;
            case CharacterBreakdownVariant.ExhaustionCollapse:
                yield return Collapse(actor, lease); break;
            case CharacterBreakdownVariant.BedFixation:
            case CharacterBreakdownVariant.HypervigilantSleep:
                yield return RestEpisode(actor, lease, variant == CharacterBreakdownVariant.HypervigilantSleep); break;
            case CharacterBreakdownVariant.ReliefPanic:
                yield return Relief(actor, lease); break;
            case CharacterBreakdownVariant.AccidentWithdrawal:
                if (!HasOwnAccident(actor)) { Block(actor, lease, "이번 사고의 실제 오염 기록이 없음"); yield break; }
                yield return Withdrawal(actor, lease, aftermath: true); break;
            case CharacterBreakdownVariant.ToiletFixation:
                yield return ToiletEpisode(actor, lease); break;
            case CharacterBreakdownVariant.CompulsiveWash:
                yield return WashUntil(actor, lease); break;
            case CharacterBreakdownVariant.ContaminationAvoidance:
                yield return AvoidFilth(actor, lease); break;
            case CharacterBreakdownVariant.CleaningFixation:
                yield return Cleaning(actor, lease); break;
            case CharacterBreakdownVariant.LeisureFixation:
                yield return Leisure(actor, lease); break;
            case CharacterBreakdownVariant.SocialWithdrawal:
                yield return Withdrawal(actor, lease, aftermath: false); break;
            case CharacterBreakdownVariant.SeekComfort:
                yield return Comfort(actor, lease); break;
            default: Block(actor, lease, "붕괴 사건이 선택되지 않음"); break;
        }
        if (Current(actor, lease, out state) && state.breakdown.phase == 32)
            consequences.EndBreakdown(actor, state, "원인 회복과 붕괴 행동 완료", 45f);
    }

    private IEnumerator EatUntil(CharacterActor actor, CharacterActionIntentLease lease, float target,
        bool preservePhase = false)
    {
        while (Current(actor, lease, out var state)
            && (Need(actor, CharacterCondition.HUNGER) < target || state.breakdown.pendingOperationId.Length > 0))
        {
            int before = state.breakdown.progress;
            if (!preservePhase) yield return Delay(actor, lease, 2f, 1);
            yield return eating.EatOnce(actor, lease);
            if (!Current(actor, lease, out state) || state.breakdown.progress == before) yield break;
            if (!preservePhase) Phase(actor, lease, 0);
        }
        Complete(actor, lease);
    }

    private IEnumerator FoodSecurity(CharacterActor actor, CharacterActionIntentLease lease)
    {
        if (!Current(actor, lease, out var state)) yield break;
        if (state.breakdown.phase < 3)
        {
            if (Need(actor, CharacterCondition.HUNGER) < 30f)
                yield return eating.EatOnce(actor, lease);
            if (!Current(actor, lease, out state) || Need(actor, CharacterCondition.HUNGER) < 30f) yield break;
            Phase(actor, lease, 3);
        }
        string operation = "breakdown-food-reserve:" + state.characterId + ":" + state.breakdownGeneration;
        if (state.breakdown.phase == 3)
        {
            if (!actor.CarryInventory.Items.Any(row => row.ownerOperationId == operation && row.quantity > 0))
            {
                if (meals is not ICharacterBreakdownMealCommand breakdownMeals
                    || !breakdownMeals.TryFindBreakdownFieldMeal(actor, out ItemStackId foodId, out _, out _)
                    || !items.GetAllStacks().Any(row => row.StackId == foodId.Value))
                { Block(actor, lease, "곁에 확보할 허용 식량이 없음"); yield break; }
                var food = items.GetAllStacks().First(row => row.StackId == foodId.Value);
                if (items is not IWorldItemQuantityLeaseRuntime leases
                    || !leases.TryReserveAvailableItemForDirectPickup(actor, food.ItemId, 1,
                        ItemReservationPurpose.PersonalConsumption, operation, out var reservation, out var stand, out string failure))
                { Block(actor, lease, "확보할 음식 예약 불가"); yield break; }
                try
                {
                    yield return movement.MoveNear(actor, stand, 0);
                    if (!Current(actor, lease, out _) || actor.GetNowXY() != stand) yield break;
                    if (!items.TryPickupReservedStackQuantity(actor, actor.CarryInventory, reservation, out int quantity, out failure)
                        || quantity != 1)
                    { Block(actor, lease, "음식 확보 실패: " + failure); yield break; }
                }
                finally { leases.ReleaseQuantityLease(reservation.LeaseId, ItemReservationReleaseReason.Cancelled); }
            }
            Phase(actor, lease, 4);
        }
        yield return Delay(actor, lease, 8f, 4);
        if (!Current(actor, lease, out state)) yield break;
        if (state.breakdown.phase == 4)
        {
            if (items is not IWorldItemCarryRecoveryRuntime recovery
                || !recovery.TryDropCarriedItems(actor, actor.CarryInventory, new[] { operation }, out string failure))
            { Block(actor, lease, "확보한 음식 내려놓기 실패"); yield break; }
            actor.ApplyMoodFactor("survival:food-secured", "먹을거리를 곁에 확보함", 6f, 180f, 1);
            Phase(actor, lease, 5);
        }
        yield return EatUntil(actor, lease, RecoveryTarget(actor, CharacterCondition.HUNGER), preservePhase: true);
    }

    private IEnumerator Protest(CharacterActor actor, CharacterActionIntentLease lease)
    {
        Facility venue = FindVenue(actor, FacilityRole.Meal, false);
        if (venue == null) { Block(actor, lease, "항의하던 배식 장소가 사라짐"); yield break; }
        yield return movement.MoveNear(actor, venue.centerPos, 1);
        if (!Current(actor, lease, out _) || Distance(actor.GetNowXY(), venue.centerPos) > 1) yield break;
        actor.AddActivity(CharacterActivityEvent.Create(CharacterActivityKinds.Health,
            CharacterActivityOutcomes.Started, "배식 장소에서 음식을 요구함",
            actionId: "survival:meal-protest", bubbleEligible: true));
        yield return Delay(actor, lease, 10f, 1);
        if (FindVenue(actor, FacilityRole.Meal, true) != null)
            yield return UseFacility(actor, lease, FacilityRole.Meal);
        else yield return eating.EatOnce(actor, lease);
        if (Need(actor, CharacterCondition.HUNGER) >= RecoveryTarget(actor, CharacterCondition.HUNGER)) Complete(actor, lease);
        else Block(actor, lease, "배식 공급 또는 입장 조건 해결 필요");
    }

    private IEnumerator DrinkEpisode(CharacterActor actor, CharacterActionIntentLease lease, CharacterBreakdownVariant variant)
    {
        if (!Current(actor, lease, out var state)) yield break;
        var sources = water.GetAllSources().OrderBy(value => Distance(actor.GetNowXY(), value.Position)).ToArray();
        if (variant == CharacterBreakdownVariant.WaterSearchPanic && state.breakdown.phase == 0)
        {
            foreach (var empty in sources.Where(value => !value.CanDrink))
            {
                yield return movement.MoveNear(actor, empty.Position, empty.TerrainType == GridCellTerrainType.DeepWater ? 1 : 0);
                if (!Current(actor, lease, out _)) yield break;
                yield return Delay(actor, lease, 2f, 1);
                Phase(actor, lease, 0);
                if (water.TryGetSource(empty.SourceId, out var changed) && changed.CanDrink) break;
            }
            Phase(actor, lease, 2);
        }
        if (!Current(actor, lease, out state)) yield break;
        string sourceId = state.breakdown.focusId;
        if (string.IsNullOrEmpty(sourceId) || !water.TryGetSource(sourceId, out var focused)
            || variant != CharacterBreakdownVariant.WaterSourceAttachment && !focused.CanDrink)
        {
            sourceId = water.GetAllSources().Where(value => value.CanDrink)
                .OrderBy(value => Distance(actor.GetNowXY(), value.Position)).Select(value => value.SourceId).FirstOrDefault() ?? string.Empty;
            state.breakdown.focusId = sourceId;
        }
        var failedSources = new HashSet<string>(StringComparer.Ordinal);
        while (Current(actor, lease, out _) && Need(actor, CharacterCondition.THIRST) < RecoveryTarget(actor, CharacterCondition.THIRST))
        {
            float before = Need(actor, CharacterCondition.THIRST);
            yield return drink(actor, lease, sourceId);
            if (!Current(actor, lease, out state)) yield break;
            if (Need(actor, CharacterCondition.THIRST) <= before)
            {
                failedSources.Add(sourceId);
                string next = variant == CharacterBreakdownVariant.WaterSourceAttachment ? null
                    : water.GetAllSources().Where(value => value.CanDrink && !failedSources.Contains(value.SourceId))
                        .OrderBy(value => Distance(actor.GetNowXY(), value.Position)).Select(value => value.SourceId).FirstOrDefault();
                if (string.IsNullOrEmpty(next))
                { Block(actor, lease, "실제로 마실 물 또는 접근 경로가 없음"); yield break; }
                state.breakdown.focusId = sourceId = next;
            }
        }
        if (variant == CharacterBreakdownVariant.WaterSourceAttachment)
        {
            if (!water.TryGetSource(sourceId, out var source) || !source.CanDrink)
            { Block(actor, lease, "집착하는 수원의 공급 안정화 필요"); yield break; }
            yield return movement.MoveNear(actor, source.Position, 1);
            yield return Delay(actor, lease, 30f, 3,
                () => water.TryGetSource(sourceId, out var live) && live.CanDrink
                    && Distance(actor.GetNowXY(), live.Position) <= 1);
            if (!Current(actor, lease, out state) || state.breakdown.remainingSeconds > 0f) yield break;
        }
        Complete(actor, lease);
    }

    private IEnumerator Collapse(CharacterActor actor, CharacterActionIntentLease lease)
    {
        // Less efficient than controlled floor rest (55 / 60 game seconds).
        while (Current(actor, lease, out _) && Need(actor, CharacterCondition.SLEEP) < RecoveryTarget(actor, CharacterCondition.SLEEP))
        {
            Vector2Int fallenAt = actor.GetNowXY();
            yield return Delay(actor, lease, 30f, 1, () => actor.GetNowXY() == fallenAt);
            if (!Current(actor, lease, out var state) || state.breakdown.remainingSeconds > 0f) yield break;
            actor.Stats.RecoverNeed(CharacterCondition.SLEEP, 20f, CharacterNeedRecoverySource.Emergency);
            state.breakdown.progress++;
            Phase(actor, lease, 0);
        }
        actor.ApplyMoodFactor("survival:floor-collapse", "차가운 바닥에서 깨어남", -5f, 180f, 1);
        Complete(actor, lease);
    }

    private IEnumerator RestEpisode(CharacterActor actor, CharacterActionIntentLease lease, bool hypervigilant)
    {
        while (Current(actor, lease, out _) && Need(actor, CharacterCondition.SLEEP) < RecoveryTarget(actor, CharacterCondition.SLEEP))
        {
            float before = Need(actor, CharacterCondition.SLEEP);
            yield return UseFacility(actor, lease, FacilityRole.Rest, hypervigilant);
            if (!Current(actor, lease, out _) || Need(actor, CharacterCondition.SLEEP) <= before) yield break;
        }
        if (hypervigilant)
            yield return Delay(actor, lease, 12f, 2, () => !Stimulated(actor, null));
        else yield return Delay(actor, lease, 30f, 2);
        if (Current(actor, lease, out var state) && state.breakdown.remainingSeconds <= 0f) Complete(actor, lease);
    }

    private IEnumerator Relief(CharacterActor actor, CharacterActionIntentLease lease)
    {
        if (!Current(actor, lease, out var state)) yield break;
        if (state.breakdown.phase == 0)
        {
            // Losing control happens where the resident actually is.
            Vector2Int place = actor.GetNowXY();
            world.AddFilth(WorldFilthType.Waste, place, 22f, state.characterId, 0.8f);
            world.AddFilth(WorldFilthType.Stain, place, 8f, state.characterId, 0.55f, true);
            actor.Stats.RecoverNeed(CharacterCondition.EXCRETION, 90f, CharacterNeedRecoverySource.Emergency);
            actor.ChangesStat(CharacterCondition.HYGIENE, -25f);
            actor.ApplyMoodFactor("survival:public-accident", "참지 못하고 사고를 냄", -10f, 360f, 1);
            consequences.ApplyWitnessMood(actor, place, "배변 사고를 목격함", -4f);
            state.breakdown.phase = 1;
            state.breakdown.hadAccident = true;
            state.breakdown.timerInitialized = false;
        }
        yield return Delay(actor, lease, 3f, 1);
        if (!Current(actor, lease, out state)) yield break;
        if (CharacterBreakdownActionRunner.GetPersonality(actor).sociability < 1f && HasOwnAccident(actor))
        {
            state.breakdown.variant = CharacterBreakdownVariant.AccidentWithdrawal;
            state.breakdown.phase = 0;
            state.breakdown.timerInitialized = false;
            yield return Withdrawal(actor, lease, true);
        }
        else Complete(actor, lease);
    }

    private IEnumerator ToiletEpisode(CharacterActor actor, CharacterActionIntentLease lease)
    {
        Facility target = FindVenue(actor, FacilityRole.Toilet, false);
        if (target == null) { Block(actor, lease, "이용할 화장실이 없음"); yield break; }
        if (Current(actor, lease, out var saved) && saved.breakdown.phase < 2)
        {
            yield return movement.MoveNear(actor, target.centerPos, 1);
            if (Distance(actor.GetNowXY(), target.centerPos) > 1) yield break;
            yield return Delay(actor, lease, 8f, 1);
            if (Need(actor, CharacterCondition.EXCRETION) < RecoveryTarget(actor, CharacterCondition.EXCRETION))
                yield return UseFacility(actor, lease, FacilityRole.Toilet);
        }
        if (Need(actor, CharacterCondition.EXCRETION) < RecoveryTarget(actor, CharacterCondition.EXCRETION))
        { Block(actor, lease, "화장실 입장·급수·수용량 해결 필요"); yield break; }
        yield return Delay(actor, lease, 20f, 2);
        if (Current(actor, lease, out var state) && state.breakdown.remainingSeconds <= 0f) Complete(actor, lease);
    }

    private IEnumerator WashUntil(CharacterActor actor, CharacterActionIntentLease lease, bool complete = true)
    {
        while (Current(actor, lease, out _) && Need(actor, CharacterCondition.HYGIENE) < RecoveryTarget(actor, CharacterCondition.HYGIENE))
        {
            float before = Need(actor, CharacterCondition.HYGIENE);
            if (FindVenue(actor, FacilityRole.Hygiene, true) != null)
                yield return UseFacility(actor, lease, FacilityRole.Hygiene);
            else
            {
                bool avoid = Current(actor, lease, out var active)
                    && active.breakdown.variant == CharacterBreakdownVariant.ContaminationAvoidance;
                yield return primitive.RunBreakdownWash(actor, lease,
                    avoid ? (target, distance) => MoveClean(actor, target, distance) : null);
            }
            if (!Current(actor, lease, out var state) || Need(actor, CharacterCondition.HYGIENE) <= before)
            { Block(actor, lease, "실제 세척용 물 또는 세면 경로가 필요함"); yield break; }
            state.breakdown.progress++;
        }
        if (complete) Complete(actor, lease);
    }

    private IEnumerator AvoidFilth(CharacterActor actor, CharacterActionIntentLease lease)
    {
        if (!TryQuietPlace(actor, out Vector2Int clean, avoidFilth: true) || !world.TryGetGrid(out Grid grid))
        { Block(actor, lease, "도달 가능한 깨끗한 장소가 없음"); yield break; }
        Vector2Int origin = actor.GetNowXY();
        var route = grid.SearchPathTo(origin, clean,
            cell => cell == origin || filth.GetCleanlinessPenalty(cell, 0) <= 0f,
            DefaultGridTraversalCostPolicy.Instance,
            GridTraversalContext.ForCharacter(CharacterPersistentIdentity.Require(actor), movementIntent: GridMovementIntent.EscapeHazard))
            .GetMovePathTo(clean);
        if (origin != clean && route.Count == 0)
        { Block(actor, lease, "깨끗한 경로가 오염 또는 접근 제한으로 막힘"); yield break; }
        yield return movement.MoveNear(actor, clean, 0, route);
        if (!Current(actor, lease, out _) || actor.GetNowXY() != clean
            || filth.GetCleanlinessPenalty(clean, 0) > 0f) yield break;
        yield return Delay(actor, lease, 12f, 1, () => filth.GetCleanlinessPenalty(actor.GetNowXY(), 0) <= 0f);
        if (!Current(actor, lease, out var state) || state.breakdown.remainingSeconds > 0f) yield break;
        yield return WashUntil(actor, lease);
    }

    private IEnumerator Cleaning(CharacterActor actor, CharacterActionIntentLease lease)
    {
        if (!Current(actor, lease, out var state)) yield break;
        if (state.breakdown.phase < 2)
        {
            var dirt = filth.GetAll().Where(value => value.Amount > 0f)
                .OrderBy(value => Distance(actor.GetNowXY(), value.Position)).FirstOrDefault();
            if (dirt.Amount <= 0f) { Block(actor, lease, "청소할 실제 오염이 없음"); yield break; }
            yield return movement.MoveNear(actor, dirt.Position, 0);
            if (!Current(actor, lease, out _) || actor.GetNowXY() != dirt.Position) yield break;
            yield return Delay(actor, lease, dirt.RequiredCleaningWork, 1);
            if (!Current(actor, lease, out state) || state.breakdown.remainingSeconds > 0f) yield break;
            if (!filth.Clean(dirt.FilthId, dirt.RequiredCleaningWork, out _))
            { Block(actor, lease, "청소 대상이 소실됨"); yield break; }
            state.breakdown.progress++;
            Phase(actor, lease, 2);
        }
        yield return WashUntil(actor, lease); // Cleaning the room does not wash the resident.
    }

    private IEnumerator Leisure(CharacterActor actor, CharacterActionIntentLease lease)
    {
        while (Current(actor, lease, out _) && Need(actor, CharacterCondition.FUN) < RecoveryTarget(actor, CharacterCondition.FUN))
        {
            float before = Need(actor, CharacterCondition.FUN);
            yield return UseFacility(actor, lease, FacilityRole.Entertainment);
            if (!Current(actor, lease, out _) || Need(actor, CharacterCondition.FUN) <= before) yield break;
        }
        yield return Delay(actor, lease, 30f, 2);
        if (!Current(actor, lease, out var state) || state.breakdown.remainingSeconds > 0f) yield break;
        Calm(actor);
        Complete(actor, lease);
    }

    private IEnumerator Withdrawal(CharacterActor actor, CharacterActionIntentLease lease, bool aftermath)
    {
        if (!Current(actor, lease, out var state)) yield break;
        if (state.breakdown.phase < 2)
        {
            if (!TryQuietPlace(actor, out Vector2Int quiet))
            { Block(actor, lease, "안정할 수 있는 조용한 장소가 없음"); yield break; }
            yield return movement.MoveNear(actor, quiet, 0);
            if (!Current(actor, lease, out _) || actor.GetNowXY() != quiet) yield break;
            yield return Delay(actor, lease, 60f, 1,
                () => actor.GetNowXY() == quiet && !Stimulated(actor, null)
                    && filth.GetCleanlinessPenalty(quiet, 0) <= 0f);
            if (!Current(actor, lease, out state) || state.breakdown.remainingSeconds > 0f) yield break;
            Calm(actor);
            Phase(actor, lease, 2);
        }
        if (aftermath && Need(actor, CharacterCondition.HYGIENE) < 30f)
        {
            yield return WashUntil(actor, lease, complete: false);
            if (!Current(actor, lease, out _) || Need(actor, CharacterCondition.HYGIENE) < 30f) yield break;
        }
        if (actor.Stats.Mood >= 30f) Complete(actor, lease);
        else Block(actor, lease, "안정 활동을 마쳤으나 기분 원인 개선 또는 진정 도움 필요");
    }

    private IEnumerator Comfort(CharacterActor actor, CharacterActionIntentLease lease)
    {
        if (!Current(actor, lease, out var episode)) yield break;
        CharacterActor helper = string.IsNullOrEmpty(episode.breakdown.focusId)
            ? FindHelper(actor) : world.Characters.FirstOrDefault(value => value != null
                && CharacterPersistentIdentity.Require(value).Value == episode.breakdown.focusId && Willing(value));
        if (helper == null || social == null) { Block(actor, lease, "도움에 응할 신뢰 관계의 주민이 없음"); yield break; }
        episode.breakdown.focusId = CharacterPersistentIdentity.Require(helper).Value;
        yield return movement.MoveNear(actor, helper.GetNowXY(), 1);
        if (!Current(actor, lease, out _) || !Willing(helper)
            || Distance(actor.GetNowXY(), helper.GetNowXY()) > 1) yield break;
        if (!helper.Brain.TryBeginExternallyDrivenAction("survival:comfort-helper",
                CharacterActionIntentKind.RoutineNeed, "위로", "동료를 위로함", "대화 종료까지", out var helperLease))
        { Block(actor, lease, "도울 주민이 현재 대화할 수 없음"); yield break; }
        try
        {
            if (episode.breakdown.phase <= 1)
                yield return Delay(actor, lease, 30f, 1,
                    () => helper != null && !helper.IsDead && helper.Brain.IsExternalIntentCurrent(helperLease)
                        && Distance(actor.GetNowXY(), helper.GetNowXY()) <= 1);
            if (!Current(actor, lease, out var state) || state.breakdown.remainingSeconds > 0f) yield break;
            if (state.breakdown.phase is 1 or 2)
            {
                if (!social.TryExecute(helper, actor, "social:comfort", out string failure))
                { Block(actor, lease, "위로 대화 실패: " + failure); yield break; }
                // No yield between the atomic social command and phase commit.
                // Saving during that command is rejected by its own owner.
                Phase(actor, lease, 3);
            }
            if (actor.Stats.Mood >= 30f) Complete(actor, lease);
            else Block(actor, lease, "위로 후에도 실제 불만 원인 개선 필요");
        }
        finally { if (helper != null) helper.Brain.EndExternallyDrivenAction(helperLease, true); }
    }

    private IEnumerator UseFacility(CharacterActor actor, CharacterActionIntentLease lease,
        FacilityRole role, bool sensitive = false)
    {
        if (!Current(actor, lease, out var state)) yield break;
        bool firstSensitiveAttempt = sensitive && state.breakdown.progress == 0;
        Facility facility = world.Buildings.OfType<Facility>().FirstOrDefault(value => value != null
            && value.FindActiveUse(state.characterId)?.externalGeneration == state.breakdownGeneration)
            ?? FindVenue(actor, role, true, sensitive && !firstSensitiveAttempt);
        if (facility == null) { Block(actor, lease, "실제 이용 가능한 " + role + " 시설이 없음"); yield break; }
        CharacterAiBranch branch = role switch {
            FacilityRole.Rest => CharacterAiBranch.Rest, FacilityRole.Toilet => CharacterAiBranch.Toilet,
            FacilityRole.Hygiene => CharacterAiBranch.Hygiene, FacilityRole.Meal => CharacterAiBranch.Eat,
            _ => CharacterAiBranch.LeisureVisit };
        float duration = state.breakdown.variant switch {
            CharacterBreakdownVariant.BedFixation => 1.5f,
            CharacterBreakdownVariant.LeisureFixation => 2f,
            CharacterBreakdownVariant.ToiletFixation => 1.25f,
            _ => 1f };
        bool avoidFilth = state.breakdown.variant == CharacterBreakdownVariant.ContaminationAvoidance;
        var visitor = new CharacterBuildingVisitorAdapter(actor, lease, state.breakdownGeneration, state.breakdown.variant, branch, duration,
            avoidFilth ? target => MoveClean(actor, target) : null,
            avoidFilth ? (target, speed) => MoveCleanWorld(actor, target, speed) : null);
        AbilityShopping shopping = actor.GetAbility<AbilityShopping>();
        shopping.BeginVisitInteraction(facility);
        IEnumerator interaction = facility.Interact(visitor);
        float stimulusStartedAt = -1f;
        bool ContinueUse()
        {
            if (OtherLethalNeed(actor, lease)) return false;
            if (!sensitive || !Stimulated(actor, facility)) { stimulusStartedAt = -1f; return true; }
            if (facility.FindActiveUse(actor.BuildingCharacterId.Value) == null) return true;
            if (stimulusStartedAt < 0f) stimulusStartedAt = clock.Time;
            if (clock.Time - stimulusStartedAt < 1f) return true;
            if (Current(actor, lease, out var episode)) episode.breakdown.progress++;
            Block(actor, lease, "주변 자극으로 휴식이 끊김; 조용한 침상 필요");
            return false;
        }
        try
        {
            IEnumerator guarded = GuardFacility(interaction, ContinueUse);
            try { yield return guarded; } finally { (guarded as IDisposable)?.Dispose(); }
        }
        finally { facility.ReleaseTransientCharacterOwnership(actor.BuildingVisitor, "breakdown-facility-action-ended"); }
        if (shopping.LastVisitOutcome != ShoppingVisitOutcome.Completed)
            Block(actor, lease, sensitive && Stimulated(actor, facility)
                ? "주변 자극으로 잠에서 깸; 조용한 침상 필요" : "시설 이용이 완료되지 않음");
    }

    private static IEnumerator GuardFacility(IEnumerator action, Func<bool> allowed)
    {
        try
        {
            while (allowed() && action.MoveNext())
            {
                if (action.Current is IEnumerator nested) yield return GuardFacility(nested, allowed);
                else yield return action.Current;
            }
        }
        finally { (action as IDisposable)?.Dispose(); }
    }

    private IEnumerator Delay(CharacterActor actor, CharacterActionIntentLease lease, float seconds,
        int phase, Func<bool> condition = null)
    {
        if (!Current(actor, lease, out var state)) yield break;
        if (state.breakdown.phase != phase || !state.breakdown.timerInitialized)
        {
            state.breakdown.phase = phase;
            state.breakdown.remainingSeconds = seconds;
            state.breakdown.timerInitialized = true;
        }
        while (Current(actor, lease, out state) && state.breakdown.remainingSeconds > 0f)
        {
            if (state.breakdown.variant != CharacterBreakdownVariant.ExhaustionCollapse && OtherLethalNeed(actor, lease))
            {
                yield return LifeReflex(actor, lease);
                if (!Current(actor, lease, out state) || OtherLethalNeed(actor, lease)) yield break;
            }
            if (condition?.Invoke() == false)
            { Block(actor, lease, "안정 행동의 실제 장소·동료·공급 조건이 깨짐"); yield break; }
            state.breakdown.remainingSeconds = Mathf.Max(0f, state.breakdown.remainingSeconds - clock.DeltaTime);
            yield return null;
        }
    }

    private Facility FindVenue(CharacterActor actor, FacilityRole role, bool usable, bool quiet = false)
    {
        if (!world.TryGetGrid(out Grid grid)) return null;
        Vector2Int origin = actor.GetNowXY();
        var search = store.TryGet(actor, out var episode)
                && episode.breakdown.active && episode.breakdown.variant == CharacterBreakdownVariant.ContaminationAvoidance
            ? grid.SearchPathWithTraversalFilter(origin, cell => cell == origin || filth.GetCleanlinessPenalty(cell, 0) <= 0f)
            : grid.SearchPath(origin);
        IEnumerable<Facility> candidates = usable
            ? FacilityCandidateScorer.GetCandidates(actor, search, role).OfType<Facility>()
            : world.Buildings.OfType<Facility>().Where(value => value != null && !value.IsGridDestroyed && value.SupportsFacilityRole(role));
        return candidates.Where(value => (!usable || role is not (FacilityRole.Hygiene or FacilityRole.Toilet)
                    || value.CanStartWaterDependentUse(out _))
                && (!usable || role != FacilityRole.Meal || value.CanStartPhysicalMealUse(actor.BuildingCharacterId, out _))
                && (!quiet || !Stimulated(actor, value)))
            .OrderBy(value => Distance(actor.GetNowXY(), value.centerPos)).FirstOrDefault();
    }

    private IEnumerator MoveClean(CharacterActor actor, Vector2Int target, int distance = 0)
    {
        Vector2Int origin = actor.GetNowXY();
        yield return movement.MoveNear(actor, target, distance,
            traversalFilter: cell => cell == origin || filth.GetCleanlinessPenalty(cell, 0) <= 0f);
    }

    private IEnumerator MoveCleanWorld(CharacterActor actor, Vector3 target, float speed)
    {
        if (!world.TryGetGrid(out Grid grid)) yield break;
        Vector2Int destination = grid.GetXY(target);
        yield return MoveClean(actor, destination);
        if (actor.GetNowXY() == destination && filth.GetCleanlinessPenalty(destination, 0) <= 0f)
            yield return actor.GetAbility<AbilityMove>().Move2PosBySpeed(target, speed);
    }

    private bool OtherLethalNeed(CharacterActor actor, CharacterActionIntentLease lease) =>
        Current(actor, lease, out var state)
        && (state.breakdown.cause != DeprivationKind.Hunger
                && CharacterNeedAiThresholds.GetEmergencyIntentKind(actor, CharacterCondition.HUNGER)
                    == CharacterActionIntentKind.EmergencyPhysicalCritical
            || state.breakdown.cause != DeprivationKind.Thirst
                && CharacterNeedAiThresholds.GetEmergencyIntentKind(actor, CharacterCondition.THIRST)
                    == CharacterActionIntentKind.EmergencyPhysicalCritical);

    private IEnumerator LifeReflex(CharacterActor actor, CharacterActionIntentLease lease)
    {
        if (!Current(actor, lease, out var state)) yield break;
        if (state.breakdown.pendingOperationId.Length > 0)
        {
            yield return eating.EatOnce(actor, lease);
            if (!Current(actor, lease, out state) || state.breakdown.pendingOperationId.Length > 0) yield break;
        }
        if (state.breakdown.cause != DeprivationKind.Hunger
            && CharacterNeedAiThresholds.GetEmergencyIntentKind(actor, CharacterCondition.HUNGER)
                == CharacterActionIntentKind.EmergencyPhysicalCritical)
            yield return eating.EatOnce(actor, lease);
        if (!Current(actor, lease, out state)) yield break;
        if (state.breakdown.cause != DeprivationKind.Thirst
            && CharacterNeedAiThresholds.GetEmergencyIntentKind(actor, CharacterCondition.THIRST)
                == CharacterActionIntentKind.EmergencyPhysicalCritical)
            yield return drink(actor, lease, string.Empty);
        if (OtherLethalNeed(actor, lease)) Block(actor, lease, "생명에 임박한 허기·갈증을 해결할 실제 물자가 필요함");
    }

    private bool TryQuietPlace(CharacterActor actor, out Vector2Int place, bool avoidFilth = false)
    {
        place = default;
        if (!world.TryGetGrid(out Grid grid)) return false;
        Vector2Int origin = actor.GetNowXY();
        var search = avoidFilth
            ? grid.SearchPathWithTraversalFilter(origin, cell => cell == origin || filth.GetCleanlinessPenalty(cell, 0) <= 0f)
            : grid.SearchPath(origin);
        foreach (Vector2Int candidate in search.GetReachablePositions()
                     .Where(grid.IsWalkable).OrderBy(value => Distance(actor.GetNowXY(), value)))
        {
            if (filth.GetCleanlinessPenalty(candidate, 1) > 0f
                || world.Characters.Any(other => other != null && other != actor && !other.IsDead && Distance(candidate, other.GetNowXY()) <= 3)
                || world.Buildings.Any(value => value != null && !value.IsGridDestroyed
                    && (value.SupportsFacilityRole(FacilityRole.Training) || value.category == BuildingCategory.Production)
                    && Distance(candidate, value.centerPos) <= 3)) continue;
            place = candidate; return true;
        }
        return false;
    }

    private bool Stimulated(CharacterActor actor, Facility facility) =>
        facility != null && rooms?.GetActiveConditionIds(facility).Contains("room:noise") == true
        || world.Characters.Count(other => other != null && other != actor && !other.IsDead
            && Distance(other.GetNowXY(), actor.GetNowXY()) <= 3) >= 2;

    private CharacterActor FindHelper(CharacterActor actor) => world.Characters
        .Where(value => value != null && value != actor && Willing(value)
            && actor.SocialMemory?.GetRelationshipSentiment(value) > 0f)
        .OrderByDescending(value => actor.SocialMemory.GetRelationshipSentiment(value))
        .ThenBy(value => Distance(actor.GetNowXY(), value.GetNowXY())).FirstOrDefault();

    private static bool Willing(CharacterActor actor) => actor != null && !actor.IsDead && actor.CanRunAi
        && actor.Brain != null && !actor.Brain.IsManualCommandActive && !actor.Brain.IsExternallyDrivenActionActive
        && actor.Brain.bestAction?.actionset?.Branch != CharacterAiBranch.Work
        && new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST, CharacterCondition.SLEEP,
            CharacterCondition.EXCRETION }.All(condition => Need(actor, condition) >= 30f);

    private bool HasOwnAccident(CharacterActor actor) => store.TryGet(actor, out var state)
        && state.breakdown.active && state.breakdown.hadAccident;
    private bool HasCleanWater(CharacterActor actor) => world.TryFindBestAvailableStack(actor.GetNowXY(),
        id => id == PrimitiveSurvivalBalanceAuthority.CleanWaterItemId ? 0 : int.MaxValue, out _);
    private static void Calm(CharacterActor actor) => actor.ApplyMoodFactor("survival:calmed",
        "안정할 시간을 가짐", 20f, 180f, 1);
    private static float RecoveryTarget(CharacterActor actor, CharacterCondition condition) =>
        Mathf.Max(30f, actor.Stats.GetNeedResponse(condition).resumeTarget);
    private static float Need(CharacterActor actor, CharacterCondition condition) => actor.stats[condition];
    private static int Distance(Vector2Int a, Vector2Int b) => Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);
    private bool Current(CharacterActor actor, CharacterActionIntentLease lease, out CharacterDeprivationState state)
    {
        state = null;
        return actor != null && !actor.IsDead && actor.Brain?.IsExternalIntentCurrent(lease) == true
            && store.TryGetWritable(actor, out state) && state.breakdown?.active == true;
    }
    private void Phase(CharacterActor actor, CharacterActionIntentLease lease, int phase)
    { if (Current(actor, lease, out var state)) { state.breakdown.phase = phase; state.breakdown.remainingSeconds = 0f; state.breakdown.timerInitialized = false; } }
    private void Complete(CharacterActor actor, CharacterActionIntentLease lease) => Phase(actor, lease, 32);
    private void Block(CharacterActor actor, CharacterActionIntentLease lease, string reason)
    { if (Current(actor, lease, out var state)) state.breakdown.lastReplanReason = reason; }
}
