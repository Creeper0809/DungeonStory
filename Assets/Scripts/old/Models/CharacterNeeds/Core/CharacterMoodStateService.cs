using System;
using System.Collections.Generic;
using DungeonStory.Foundation;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public readonly struct CharacterMoodRecalculation
{
    public CharacterMoodRecalculation(
        bool expired,
        float previous,
        float current,
        CharacterMoodSnapshot snapshot)
    {
        Expired = expired;
        Previous = previous;
        Current = current;
        Snapshot = snapshot;
    }

    public bool Expired { get; }
    public float Previous { get; }
    public float Current { get; }
    public CharacterMoodSnapshot Snapshot { get; }
}

/// <summary>
/// Applies mood projection rules to caller-owned condition dictionaries and memories
/// without owning a second copy of that state.
/// </summary>
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class CharacterMoodStateService
{
    private readonly IGameClock gameClock;
    private readonly ICharacterNeedDefinitionQuery needDefinitions;

    public CharacterMoodStateService(
        IGameClock gameClock,
        ICharacterNeedDefinitionQuery needDefinitions)
    {
        this.gameClock = gameClock
            ?? throw new ArgumentNullException(nameof(gameClock));
        this.needDefinitions = needDefinitions
            ?? throw new ArgumentNullException(nameof(needDefinitions));
    }

    public float Time => gameClock.Time;

    public bool TryApplyFactor(
        List<CharacterMoodMemory> factors,
        string id,
        string label,
        float value,
        float durationSeconds,
        int maxStacks,
        out float now)
    {
        now = Time;
        if (string.IsNullOrWhiteSpace(id)
            || string.IsNullOrWhiteSpace(label)
            || Mathf.Approximately(value, 0f))
        {
            return false;
        }

        CharacterMoodRuntimeRules.PruneExpired(factors, now);
        CharacterMoodMemory factor = factors.Find(item =>
            item != null && item.Id == id);
        if (factor == null)
        {
            factors.Add(new CharacterMoodMemory(
                id,
                label,
                value,
                durationSeconds,
                maxStacks,
                now));
        }
        else
        {
            factor.Apply(label, value, durationSeconds, maxStacks, now);
        }

        return true;
    }

    public bool RemoveFactor(
        List<CharacterMoodMemory> factors,
        string id)
    {
        return !string.IsNullOrWhiteSpace(id)
            && factors != null
            && factors.RemoveAll(item => item != null && item.Id == id) > 0;
    }

    public List<CharacterMoodMemory> RestoreFactors(
        IReadOnlyList<CharacterMoodFactorSnapshot> snapshots)
    {
        List<CharacterMoodMemory> restored = new List<CharacterMoodMemory>();
        if (snapshots == null)
        {
            return restored;
        }

        float now = Time;
        foreach (CharacterMoodFactorSnapshot factor in snapshots)
        {
            if (factor == null
                || factor.Kind != CharacterMoodFactorKind.Interaction
                || string.IsNullOrWhiteSpace(factor.Id)
                || string.IsNullOrWhiteSpace(factor.Label)
                || Mathf.Approximately(factor.Value, 0f)
                || factor.RemainingSeconds <= 0f)
            {
                continue;
            }

            restored.Add(CharacterMoodMemory.RestoreExact(
                factor.Id,
                factor.Label,
                factor.Value,
                factor.RemainingSeconds,
                now));
        }

        return restored;
    }

    public void AdoptAssignedMoodAsBase(
        Dictionary<CharacterCondition, float> stats,
        IReadOnlyList<CharacterMoodMemory> factors,
        ref float baseMood,
        ref float lastCalculatedMood)
    {
        float requestedMood = stats.TryGetValue(
                CharacterCondition.MOOD,
                out float assigned)
            ? Mathf.Clamp(assigned, 0f, 100f)
            : CharacterMoodRules.DefaultBaseMood;
        float factorTotal = CharacterMoodRuntimeRules.CalculateFactorTotal(
            BuildSnapshot(stats, factors, baseMood, Time).Factors);
        baseMood = Mathf.Clamp(requestedMood - factorTotal, 0f, 100f);
        lastCalculatedMood = requestedMood;
    }

    public void SynchronizeExternalOverride(
        Dictionary<CharacterCondition, float> stats,
        IReadOnlyList<CharacterMoodMemory> factors,
        ref float baseMood,
        ref float lastCalculatedMood)
    {
        if (float.IsNaN(lastCalculatedMood)
            || !stats.TryGetValue(
                CharacterCondition.MOOD,
                out float currentMood)
            || Mathf.Approximately(currentMood, lastCalculatedMood))
        {
            return;
        }

        float factorTotal = CharacterMoodRuntimeRules.CalculateFactorTotal(
            BuildSnapshot(stats, factors, baseMood, Time).Factors);
        baseMood = Mathf.Clamp(currentMood - factorTotal, 0f, 100f);
        lastCalculatedMood = Mathf.Clamp(currentMood, 0f, 100f);
    }

    public CharacterMoodRecalculation Recalculate(
        Dictionary<CharacterCondition, float> stats,
        List<CharacterMoodMemory> factors,
        ref float baseMood,
        ref float lastCalculatedMood,
        bool adoptExternalOverride)
    {
        var update = RecalculateValues(stats, factors, ref baseMood,
            ref lastCalculatedMood, adoptExternalOverride);
        return new CharacterMoodRecalculation(update.Expired, update.Previous, update.Current,
            BuildSnapshot(stats, factors, baseMood, update.Time));
    }

    public float RecalculateValueWithoutFactor(
        Dictionary<CharacterCondition, float> stats, List<CharacterMoodMemory> factors,
        ref float baseMood, ref float lastCalculatedMood, string factorId)
    {
        RecalculateValues(stats, factors, ref baseMood, ref lastCalculatedMood, adoptExternalOverride: false);

        // Read the settled stats just as BuildSnapshot does, without creating
        // the contribution list or the display labels for interaction stacks.
        float total = CharacterMoodRules.CalculateNeedFactorTotal(stats, needDefinitions);
        double offset = 0d;
        if (needDefinitions.TryGet(factorId, out var need)
            && string.Equals(need.Id, factorId, StringComparison.Ordinal)
            && need.HasTag(CharacterNeedTag.MoodInteraction)
            && CharacterMoodRules.TryCreateNeedMoodFactor(need, stats, out var needFactor))
        {
            offset += needFactor.Value;
        }
        if (factors != null)
        {
            foreach (CharacterMoodMemory factor in factors)
            {
                float value = factor.TotalValue;
                total += value;
                if (string.Equals(factor.Id, factorId, StringComparison.Ordinal))
                    offset += value;
            }
        }
        float mood = Mathf.Clamp(baseMood + total, 0f, 100f);
        return Mathf.Clamp(mood - (float)offset, 0f, 100f);
    }

    public IReadOnlyList<string> RecalculateFactorIds(
        Dictionary<CharacterCondition, float> stats,
        List<CharacterMoodMemory> factors,
        ref float baseMood,
        ref float lastCalculatedMood,
        bool adoptExternalOverride)
    {
        var update = RecalculateValues(stats, factors, ref baseMood,
            ref lastCalculatedMood, adoptExternalOverride);
        return CharacterMoodRuntimeRules.BuildFactorIds(stats, factors, update.Time, needDefinitions);
    }

    public (bool Expired, float Previous, float Current, float Time) RecalculateValues(
        Dictionary<CharacterCondition, float> stats,
        List<CharacterMoodMemory> factors,
        ref float baseMood,
        ref float lastCalculatedMood,
        bool adoptExternalOverride)
    {
        if (adoptExternalOverride)
        {
            SynchronizeExternalOverride(
                stats,
                factors,
                ref baseMood,
                ref lastCalculatedMood);
        }

        float now = Time;
        bool expired = CharacterMoodRuntimeRules.PruneExpired(factors, now);
        float nextMood = CharacterMoodRuntimeRules.CalculateValue(
            stats,
            factors,
            baseMood,
            now,
            needDefinitions);
        float previous = stats.TryGetValue(
                CharacterCondition.MOOD,
                out float current)
            ? current
            : nextMood;
        stats[CharacterCondition.MOOD] = nextMood;
        lastCalculatedMood = nextMood;
        return (expired, previous, nextMood, now);
    }

    public bool PruneExpired(
        List<CharacterMoodMemory> factors,
        float now) => CharacterMoodRuntimeRules.PruneExpired(factors, now);

    public CharacterMoodSnapshot BuildSnapshot(
        IReadOnlyDictionary<CharacterCondition, float> stats,
        IReadOnlyList<CharacterMoodMemory> factors,
        float baseMood,
        float now) => CharacterMoodRuntimeRules.BuildSnapshot(
            stats,
            factors,
            baseMood,
            now,
            needDefinitions);
}
