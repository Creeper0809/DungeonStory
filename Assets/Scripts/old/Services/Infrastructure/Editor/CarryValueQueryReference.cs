#if UNITY_EDITOR
using System;
using System.Reflection;
using DungeonStory.Foundation;
using UnityEngine;

internal sealed class CarryValueQueryReference
{
    private readonly CharacterCarryInventory source;
    private readonly Func<bool> harness;
    private CharacterActor actor;
    internal CarryValueQueryReference(CharacterCarryInventory source)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        actor = (CharacterActor)typeof(CharacterCarryInventory).GetField("actor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(source);
        harness = (Func<bool>)typeof(CharacterCarryInventory).GetMethod("IsHaulingHarnessEquipped", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate(typeof(Func<bool>), source);
    }
    private T GetComponent<T>() where T : Component => source.GetComponent<T>();
    private bool IsHaulingHarnessEquipped() => harness();

    public float GetBaseCarryLimit()
    {
        if (actor == null)
        {
            actor = GetComponent<CharacterActor>();
        }
        CharacterStats stats = actor?.Stats
            ?? throw new InvalidOperationException(
                "Carry capacity requires an initialized character runtime.");
        const string performanceId = "performance:survival:haul-capacity";
        CharacterPerformanceSnapshot performance = stats.EvaluatePerformance(
                performanceId)
            ?? throw new InvalidOperationException(
                "Carry-capacity performance authority returned no snapshot.");
        if (!string.Equals(
                performance.FormulaId,
                performanceId,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Carry-capacity performance authority returned the wrong formula. "
                + $"actual={performance.FormulaId ?? "<missing>"}");
        }
        if (!performance.IsApplicable)
        {
            CharacterPerformanceFailure failure = performance.Failure;
            bool requiredCapacityUnavailable = failure != null
                && performance.Value == 0f
                && string.Equals(
                    failure.Code,
                    "RequiredFunctionalCapacityBelowThreshold",
                    StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(failure.CapacityId)
                && !float.IsNaN(failure.CurrentValue)
                && !float.IsInfinity(failure.CurrentValue)
                && failure.CurrentValue >= 0f
                && !float.IsNaN(failure.RequiredValue)
                && !float.IsInfinity(failure.RequiredValue)
                && failure.RequiredValue > 0f
                && failure.CurrentValue < failure.RequiredValue;
            if (requiredCapacityUnavailable)
            {
                return 0f;
            }

            throw new InvalidOperationException(
                "Carry-capacity performance is unavailable without a valid "
                + "required-functional-capacity failure. "
                + $"code={failure?.Code ?? "<missing>"}");
        }
        if (performance.Failure != null)
        {
            throw new InvalidOperationException(
                "Applicable carry-capacity performance cannot contain a failure. "
                + $"code={performance.Failure.Code}");
        }

        return CharacterCarryTuning.ResolveSoftCapacityKilograms(
            performance.Value,
            IsHaulingHarnessEquipped());
    }

}
#endif
