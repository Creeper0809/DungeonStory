using System;
using System.Collections;

internal sealed class CharacterBreakdownMealAction
{
    private readonly ICharacterBreakdownMealCommand breakdownMeals;
    private readonly IMealConsumptionQuery mealQuery;
    private readonly CharacterDeprivationStateStore store;
    private readonly CharacterEmergencyMovement movement;

    internal CharacterBreakdownMealAction(
        IFieldMealConsumptionCommand meals,
        CharacterDeprivationStateStore store,
        CharacterEmergencyMovement movement)
    {
        if (meals == null) throw new ArgumentNullException(nameof(meals));
        breakdownMeals = meals as ICharacterBreakdownMealCommand;
        mealQuery = meals as IMealConsumptionQuery;
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.movement = movement ?? throw new ArgumentNullException(nameof(movement));
    }

    internal bool CanEat(CharacterActor actor)
    {
        if (actor == null || actor.IsDead) return false;
        if (breakdownMeals == null)
        {
            if (store.TryGetWritable(actor, out CharacterDeprivationState state)
                && state.breakdown != null)
                state.breakdown.lastReplanReason = "breakdown-field-meal-command-unavailable";
            return false;
        }
        return breakdownMeals.TryFindBreakdownFieldMeal(actor, out _, out _, out _);
    }

    internal IEnumerator EatOnce(CharacterActor actor, CharacterActionIntentLease lease)
    {
        if (!store.TryGetWritable(actor, out CharacterDeprivationState state)
            || state.breakdown == null || !state.breakdown.active)
            yield break;
        int generation = state.breakdownGeneration;
        if (!TryGetCurrent(actor, lease, generation, out state))
            yield break;
        if (mealQuery == null)
        {
            state.breakdown.lastReplanReason = "field-meal-operation-query-unavailable";
            yield break;
        }

        ConsumableOperationId operation = new(state.breakdown.pendingOperationId);
        if (state.breakdown.pendingOperationId.Length > 0 && !operation.IsValid)
        {
            state.breakdown.lastReplanReason = "field-meal-pending-operation-invalid";
            state.breakdown.pendingOperationId = string.Empty;
            yield break;
        }
        if (!operation.IsValid)
        {
            if (breakdownMeals == null)
            {
                state.breakdown.lastReplanReason = "breakdown-field-meal-command-unavailable";
                yield break;
            }
            if (!breakdownMeals.TryFindBreakdownFieldMeal(actor, out ItemStackId stackId, out var position,
                    out CharacterConsumablesFailure failure))
            {
                state.breakdown.lastReplanReason = "field-meal-source-unavailable:" + failure.Code;
                yield break;
            }

            yield return movement.MoveNear(actor, position, 0);
            if (!TryGetCurrent(actor, lease, generation, out state))
                yield break;
            if (actor.GetNowXY() != position)
            {
                state.breakdown.lastReplanReason = "field-meal-approach-failed";
                yield break;
            }
            if (!breakdownMeals.TryFindBreakdownFieldMeal(actor, out ItemStackId currentStack, out var currentPosition,
                    out failure) || !currentStack.Equals(stackId) || currentPosition != position)
            {
                state.breakdown.lastReplanReason = "field-meal-source-changed:" + failure.Code;
                yield break;
            }

            breakdownMeals.TryConsumeBreakdownFieldMeal(actor, stackId, out MealConsumptionResult result);
            if (!TryGetCurrent(actor, lease, generation, out state))
                yield break;
            if (result.Success)
            {
                state.breakdown.pendingOperationId = string.Empty;
                state.breakdown.progress++;
                yield break;
            }
            if (!result.IsAcceptedPending)
            {
                state.breakdown.lastReplanReason = "field-meal-consumption-failed:" + result.FailureCode;
                yield break;
            }
            operation = result.OperationId;
            state.breakdown.pendingOperationId = operation.Value;
        }

        while (TryGetCurrent(actor, lease, generation, out state)
            && string.Equals(state.breakdown.pendingOperationId, operation.Value,
                StringComparison.Ordinal))
        {
            bool found = mealQuery.TryGetMealOperationResult(operation, out MealConsumptionResult result);
            if (!TryGetCurrent(actor, lease, generation, out state)
                || !string.Equals(state.breakdown.pendingOperationId, operation.Value,
                    StringComparison.Ordinal))
                yield break;
            if (!found || !result.OperationId.Equals(operation)
                || !result.Success && !result.IsAcceptedPending)
            {
                state.breakdown.lastReplanReason = !found
                    ? "field-meal-operation-unavailable:" + result.FailureCode
                    : !result.OperationId.Equals(operation)
                        ? "field-meal-operation-id-mismatch"
                        : "field-meal-operation-failed:" + result.FailureCode;
                if (found && result.OperationId.Equals(operation))
                    state.breakdown.pendingOperationId = string.Empty;
                yield break;
            }
            if (result.Success)
            {
                state.breakdown.pendingOperationId = string.Empty;
                state.breakdown.progress++;
                yield break;
            }
            yield return null;
        }
    }

    private bool TryGetCurrent(CharacterActor actor, CharacterActionIntentLease lease,
        int generation, out CharacterDeprivationState state)
    {
        state = null;
        return generation > 0 && actor != null && !actor.IsDead
            && lease.Kind == CharacterActionIntentKind.Breakdown
            && actor.Brain?.IsExternalIntentCurrent(lease) == true
            && store.TryGetWritable(actor, out state)
            && state.breakdown != null && state.breakdown.active
            && state.breakdownGeneration == generation;
    }
}
