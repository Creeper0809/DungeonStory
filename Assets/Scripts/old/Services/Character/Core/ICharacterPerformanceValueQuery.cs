// Single numeric formulas validate and calculate their declared capacity inputs.
// Full-capacity and public batch queries retain complete validation; explanation queries keep traces.
internal interface ICharacterPerformanceValueQuery
{
    CharacterFunctionalCapacitySnapshot GetFunctionalCapacitiesValues(CharacterActor actor);
    CharacterPerformanceSnapshot EvaluateValue(CharacterActor actor, string formulaId,
        CharacterPerformanceEvaluationContext context,
        CharacterFunctionalCapacitySnapshot capacities = null);
    CharacterPerformanceSnapshot EvaluateWorkValue(CharacterActor actor, WorkTypeId workTypeId,
        CharacterPerformanceResultChannel resultChannel, CharacterPerformanceEvaluationContext context);
    CharacterPerformanceSnapshot EvaluateWorkValue(CharacterActor actor, WorkTypeId workTypeId,
        CharacterPerformanceResultChannel resultChannel, CharacterPerformanceEvaluationContext context,
        CharacterFunctionalCapacitySnapshot capacities) => EvaluateWorkValue(actor, workTypeId, resultChannel, context);
}

// Alternate backends keep the exact original overload and arguments. Routing
// does not catch failures, synthesize values or change the caller's evaluation order.
internal static class CharacterPerformanceValueQueries
{
    internal static CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(
        ICharacterPerformanceQuery query, CharacterActor actor,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read = null) =>
        read != null && query is ICharacterPerformanceReadProjectionQuery shared && shared.OwnsReadProjection(read)
            ? shared.GetFunctionalCapacitiesValuesForRead(actor, read)
            : query is ICharacterPerformanceValueQuery values
            ? values.GetFunctionalCapacitiesValues(actor)
            : query.GetFunctionalCapacities(actor);

    internal static CharacterPerformanceSnapshot Evaluate(ICharacterPerformanceQuery query,
        CharacterActor actor, string formulaId, float contextFactor = 1f,
        GameplayEffectContext effectContext = null) =>
        query is ICharacterPerformanceValueQuery values
            ? values.EvaluateValue(actor, formulaId, new CharacterPerformanceEvaluationContext
                { ContextFactor = contextFactor, GameplayEffectContext = effectContext })
            : query.Evaluate(actor, formulaId, contextFactor, effectContext);

    internal static CharacterPerformanceSnapshot Evaluate(ICharacterPerformanceQuery query,
        CharacterActor actor, string formulaId, CharacterPerformanceEvaluationContext context) =>
        query is ICharacterPerformanceValueQuery values
            ? values.EvaluateValue(actor, formulaId, context)
            : query.Evaluate(actor, formulaId, context);

    internal static CharacterPerformanceSnapshot Evaluate(ICharacterPerformanceQuery query,
        CharacterActor actor, string formulaId, float contextFactor, GameplayEffectContext effectContext,
        CharacterFunctionalCapacitySnapshot capacities,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read = null) =>
        read != null && query is ICharacterPerformanceReadProjectionQuery shared && shared.OwnsReadProjection(read)
            ? shared.EvaluateValueForRead(actor, formulaId, new CharacterPerformanceEvaluationContext
                { ContextFactor = contextFactor, GameplayEffectContext = effectContext }, capacities, read)
            : query is ICharacterPerformanceValueQuery values
            ? values.EvaluateValue(actor, formulaId, new CharacterPerformanceEvaluationContext
                { ContextFactor = contextFactor, GameplayEffectContext = effectContext }, capacities)
            : query.Evaluate(actor, formulaId, contextFactor, effectContext);

    internal static CharacterPerformanceSnapshot EvaluateWork(ICharacterPerformanceQuery query,
        CharacterActor actor, WorkTypeId workTypeId, CharacterPerformanceResultChannel resultChannel,
        CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities = null,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read = null) =>
        read != null && query is ICharacterPerformanceReadProjectionQuery shared && shared.OwnsReadProjection(read)
            ? shared.EvaluateWorkValueForRead(actor, workTypeId, resultChannel, context, capacities, read)
            : query is ICharacterPerformanceValueQuery values
            ? values.EvaluateWorkValue(actor, workTypeId, resultChannel, context, capacities)
            : query.EvaluateWork(actor, workTypeId, resultChannel, context);
}
