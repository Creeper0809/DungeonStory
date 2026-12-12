#if UNITY_EDITOR
using System;
using System.Reflection;

internal sealed class WorkMoveValueQueryReference
{
    private delegate CharacterFunctionalCapacitySnapshot Cap(
        CharacterActor actor,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read,
        bool includeTrace);

    private delegate CharacterPerformanceSnapshot Resolve(
        CharacterActor actor,
        CharacterPerformanceFormulaDefinitionSO formula,
        CharacterPerformanceEvaluationContext context,
        CharacterFunctionalCapacitySnapshot capacities,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read,
        bool copyCapacityTrace);

    private readonly CharacterPerformanceFormulaCatalog formulas;
    private readonly CharacterDerivedStatsSnapshotProjector gameplayEffects;
    private readonly Cap cap;
    private readonly Resolve resolve;

    internal WorkMoveValueQueryReference(CharacterPerformanceQuery query)
    {
        if (query == null) throw new ArgumentNullException(nameof(query));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type queryType = typeof(CharacterPerformanceQuery);
        formulas = (CharacterPerformanceFormulaCatalog)queryType.GetField("formulas", flags).GetValue(query);
        gameplayEffects = (CharacterDerivedStatsSnapshotProjector)queryType.GetField("gameplayEffects", flags).GetValue(query);
        cap = (Cap)queryType.GetMethod("GetFunctionalCapacities", flags, null,
            new[] { typeof(CharacterActor), typeof(CharacterDerivedStatsSnapshotProjector.ReadProjection), typeof(bool) }, null)
            .CreateDelegate(typeof(Cap), query);
        resolve = (Resolve)queryType.GetMethod("EvaluateResolved", flags, null,
            new[] { typeof(CharacterActor), typeof(CharacterPerformanceFormulaDefinitionSO),
                typeof(CharacterPerformanceEvaluationContext), typeof(CharacterFunctionalCapacitySnapshot),
                typeof(CharacterDerivedStatsSnapshotProjector.ReadProjection), typeof(bool) }, null)
            .CreateDelegate(typeof(Resolve), query);
    }

    public CharacterPerformanceSnapshot Evaluate(
        CharacterActor actor,
        string formulaId,
        float contextFactor = 1f,
        GameplayEffectContext effectContext = null) => Evaluate(
            actor,
            formulaId,
            new CharacterPerformanceEvaluationContext
            {
                ContextFactor = contextFactor,
                GameplayEffectContext = effectContext
            });

    public CharacterPerformanceSnapshot Evaluate(
        CharacterActor actor,
        string formulaId,
        CharacterPerformanceEvaluationContext context)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        context ??= new CharacterPerformanceEvaluationContext();
        float contextFactor = context.ContextFactor;
        if (float.IsNaN(contextFactor) || float.IsInfinity(contextFactor)
            || contextFactor < 0f)
            throw new ArgumentOutOfRangeException(nameof(contextFactor));
        CharacterPerformanceFormulaDefinitionSO formula = formulas.Require(formulaId);
        var read = gameplayEffects.CreateReadProjection(actor);
        CharacterFunctionalCapacitySnapshot capacities = GetFunctionalCapacities(actor, read);
        return EvaluateResolved(actor, formula, context, capacities, read, copyCapacityTrace: false);
    }

    public CharacterPerformanceSnapshot EvaluateWork(
        CharacterActor actor,
        WorkTypeId workTypeId,
        CharacterPerformanceResultChannel resultChannel,
        CharacterPerformanceEvaluationContext context)
    {
        CharacterPerformanceFormulaDefinitionSO formula = formulas.RequireWork(
            workTypeId,
            resultChannel);
        return Evaluate(actor, formula.FormulaId, context);
    }

    internal CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(CharacterActor actor) =>
        cap(actor, null, true);

    private CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(
        CharacterActor actor,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read,
        bool includeTrace = true) => cap(actor, read, includeTrace);

    private CharacterPerformanceSnapshot EvaluateResolved(
        CharacterActor actor,
        CharacterPerformanceFormulaDefinitionSO formula,
        CharacterPerformanceEvaluationContext context,
        CharacterFunctionalCapacitySnapshot capacities,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read,
        bool copyCapacityTrace) => resolve(actor, formula, context, capacities, read, copyCapacityTrace);
}
#endif
