#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VContainer;

internal static class ProgressionCaptureCopyVerifier
{
    internal static JObject VerifyActual(IObjectResolver services, Grid grid, CharacterActor[] actors)
    {
        if (actors.Length != 300) throw new InvalidOperationException("Progression capture requires actual300cohort.");
        var saved = services.Resolve<ICharacterWorldSaveService>().Capture(grid).actors
            .ToDictionary(value => value.persistentId, StringComparer.Ordinal);
        int comparisons = 0;
        foreach (CharacterActor actor in actors.Where((_, index) => index % 19 == 0))
        {
            var previous = LegacyRead(actor.Progression);
            var dto = saved[actor.Identity.PersistentId];
            if (Encode(previous) != Encode((dto.growth, dto.narrative, dto.acquiredTraits)))
                throw new InvalidOperationException("Saved progression differs from original copy path: " + actor.Identity.PersistentId);
            comparisons++;
        }
        CharacterProgression progression = actors[0].Progression;
        var untouched = CurrentRead(progression);
        string before = Encode(untouched);
        var firstDto = saved[actors[0].Identity.PersistentId];
        firstDto.growth.traitIds.Add(int.MinValue);
        firstDto.narrative.facts.Clear();
        firstDto.narrative.nextEventSequence += 123;
        firstDto.acquiredTraits.processedMilestones.Add(int.MinValue);
        if (Encode(CurrentRead(progression)) != before || Encode(untouched) != before)
            throw new InvalidOperationException("Save DTO mutation reached the owner or another snapshot.");
        var changed = CurrentRead(progression);
        changed.growth.traitIds.Clear();
        changed.growth.displayName = "qa-detached-snapshot";
        changed.narrative.nextEventSequence += 123;
        changed.traits.processedMilestones.Add(int.MinValue);
        if (Encode(CurrentRead(progression)) != before || Encode(untouched) != before)
            throw new InvalidOperationException("Independent progression snapshot mutation reached another owner.");

        double checksum = 0;
        foreach (CharacterActor actor in actors) { Read(actor, true); Read(actor, false); }
        var pairs = new List<object>();
        var oldTimes = new List<double>();
        var newTimes = new List<double>();
        for (int pair = 0; pair < 5; pair++)
        {
            double oldMs, newMs;
            if ((pair & 1) == 0) { oldMs = Measure(true); newMs = Measure(false); }
            else { newMs = Measure(false); oldMs = Measure(true); }
            oldTimes.Add(oldMs); newTimes.Add(newMs);
            pairs.Add(new { pair, oldMs, newMs });
        }
        return JObject.FromObject(new { passed = true, population = actors.Length, comparisons,
            dtoIsolation = true, independentSnapshotIsolation = true, pairs,
            oldMedianMs = oldTimes.OrderBy(x => x).ElementAt(2),
            newMedianMs = newTimes.OrderBy(x => x).ElementAt(2), checksum,
            allocationMeasured = false,
            scope = "Actual300frozen actors, public world capture compared with the prior local progression-copy path on16actors. Two ownership boundaries mutated only detached DTOs/snapshots. Five alternating300read pairs; no original class copy or whole-FPS claim." });

        double Measure(bool legacy)
        {
            long start = Stopwatch.GetTimestamp();
            foreach (CharacterActor actor in actors) Read(actor, legacy);
            return (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
        }
        void Read(CharacterActor actor, bool legacy)
        {
            var value = legacy ? LegacyRead(actor.Progression) : CurrentRead(actor.Progression);
            checksum += value.growth.traitIds.Count + value.narrative.facts.Count + value.traits.instances.Count;
        }
    }

    private static (CharacterGrowthState growth, CharacterNarrativeLedger narrative, CharacterAcquiredTraitAggregateState traits)
        CurrentRead(CharacterProgression progression)
    {
        var snapshot = progression.CapturePersistentState();
        return (snapshot.GrowthState, snapshot.NarrativeLedger, snapshot.AcquiredTraitState);
    }

    private static (CharacterGrowthState growth, CharacterNarrativeLedger narrative, CharacterAcquiredTraitAggregateState traits)
        LegacyRead(CharacterProgression progression)
    {
        // Original capture cloned each source before the defensive constructor,
        // then cloned growth/narrative again and recaptured acquired traits.
        var snapshot = new CharacterProgressionSnapshot(progression.Level, progression.CurrentExperience,
            progression.GrowthState, progression.NarrativeLedger, progression.CaptureAcquiredTraitState());
        return (snapshot.GrowthState.Clone(), snapshot.NarrativeLedger.Clone(), progression.CaptureAcquiredTraitState());
    }

    private static string Encode((CharacterGrowthState growth, CharacterNarrativeLedger narrative, CharacterAcquiredTraitAggregateState traits) value) =>
        JsonUtility.ToJson(value.growth) + "\n" + JsonUtility.ToJson(value.narrative) + "\n" + JsonUtility.ToJson(value.traits);
}
#endif
