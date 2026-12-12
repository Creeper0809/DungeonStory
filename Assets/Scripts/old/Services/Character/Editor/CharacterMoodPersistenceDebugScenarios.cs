#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using VContainer;
using UnityEditor;
using UnityEngine;

public static class CharacterMoodPersistenceDebugScenarios
{
    private const string MenuPath =
        "Tools/Dungeon Story/QA/Character Mood Persistence Exact Round Trip";

    [MenuItem(MenuPath)]
    public static void RunFromMenu()
    {
        VerifyExactRemainingDurationRoundTrip();
        Debug.Log(
            "[PASS] CHARACTER_MOOD_REMAINING_DURATION_EXACT_ROUND_TRIP");
    }

    internal const string FactorIdsBeforeName = "Audit.EffectContext.MoodSnapshot";
    internal const string FactorIdsAfterName = "Audit.EffectContext.MoodIds";
    internal const string MealMoodBeforeName = "Audit.MealMood.Snapshot";
    internal const string MealMoodAfterName = "Audit.MealMood.Value";

    internal static Action VerifyMealMoodRead(IObjectResolver services, CharacterActor liveActor)
    {
        const string mealFactor = "meal:best-active";
        const System.Reflection.BindingFlags instance = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.NonPublic;
        var host = new GameObject("QA Meal Mood Read");
        host.SetActive(false);
        int comparisons = 0;
        try
        {
            var actor = (CharacterActor)typeof(PhysicalItemDebugScenarios).GetMethod("InitializeFixtureActor",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, new object[] { host });
            var stats = actor.Stats;
            var memories = (List<CharacterMoodMemory>)typeof(CharacterStats).GetField("interactionMoodFactors", instance).GetValue(stats);
            var clock = (DungeonStory.Foundation.IGameClock)typeof(CharacterStats).GetField("gameClock", instance).GetValue(stats);
            Check(mealFactor);
            var meal = new CharacterMoodMemory(mealFactor, "QA meal", 8f, 60f, 3, clock.Time);
            meal.Apply("QA meal", 8f, 60f, 3, clock.Time);
            memories.Add(meal);
            memories.Add(new CharacterMoodMemory("qa:unrelated-mood", "QA unrelated", -7f, 60f, 1, clock.Time));
            Check(mealFactor);
            foreach (float assigned in new[] { 0f, 100f })
            {
                stats.Stats[CharacterCondition.MOOD] = assigned;
                Check(mealFactor);
            }
            stats.Stats[CharacterCondition.HUNGER] = 0f;
            foreach (var need in stats.NeedDefinitionCatalog.All.Where(need => need.HasTag(CharacterNeedTag.MoodInteraction)))
                Check(need.Id);
            var expired = CharacterMoodMemory.RestoreExact(mealFactor, "QA expired meal", 25f, 1f, clock.Time - 2f);
            memories.Add(expired);
            Check(mealFactor);
            if (memories.Contains(expired))
                throw new InvalidOperationException("Meal mood read retained an expired factor.");

            void Check(string factorId)
            {
                float after = stats.GetMoodWithoutFactor(factorId);
                float before = SnapshotWithout(stats, factorId);
                if (BitConverter.SingleToInt32Bits(before) != BitConverter.SingleToInt32Bits(after))
                    throw new InvalidOperationException("Meal mood read changed the clamped value.");
                comparisons++;
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }

        var world = services.Resolve<ICharacterConsumablesWorldPort>();
        CharacterId actorId = CharacterPersistentIdentity.Require(liveActor);
        var beforeMarker = new Unity.Profiling.ProfilerMarker(MealMoodBeforeName);
        var afterMarker = new Unity.Profiling.ProfilerMarker(MealMoodAfterName);
        Func<float> snapshot = () => SnapshotWithout(liveActor.Stats, mealFactor);
        Func<float> value = () => world.GetBaseMoodForMealChoice(actorId);
        for (int warmup = 0; warmup < 10; warmup++)
            if (snapshot() != value()) throw new InvalidOperationException("Live meal mood value changed.");
        Debug.Log($"MEAL_MOOD_READ_PASS; cases={comparisons}; actualAdapter=true");
        bool reverse = false;
        return () => {
            double after = reverse ? Measure(afterMarker, value) : 0d;
            double before = Measure(beforeMarker, snapshot);
            if (!reverse) after = Measure(afterMarker, value);
            if (before != after) throw new InvalidOperationException("Paired meal mood values changed.");
            reverse = !reverse;
        };

        static float SnapshotWithout(CharacterStats stats, string factorId)
        {
            CharacterMoodSnapshot mood = stats.GetMoodSnapshot();
            float offset = mood.Factors.Where(factor => factor != null
                && string.Equals(factor.Id, factorId, StringComparison.Ordinal)).Sum(factor => factor.Value);
            return Mathf.Clamp(mood.Value - offset, 0f, 100f);
        }

        static double Measure(Unity.Profiling.ProfilerMarker marker, Func<float> read)
        {
            using var sample = marker.Auto();
            double total = 0d;
            for (int repeat = 0; repeat < 20; repeat++) total += read();
            return total;
        }
    }

    internal static Action CreateFactorIdReadProbe(IObjectResolver services,
        IReadOnlyList<CharacterActor> actors, out string report)
    {
        var live = actors.Where(actor => actor != null && actor.Stats != null && !actor.IsDead).ToArray();
        string regression = VerifyRecalculatedSnapshotReuse(live, services.Resolve<DungeonStory.Foundation.IGameClock>());
        var projection = services.Resolve<CharacterStatsProjectionService>();
        var build = (Func<CharacterStatsProjectionContext, IEnumerable<string>, GameplayEffectContext>)typeof(CharacterStatsProjectionService)
            .GetMethod("BuildCharacterEffectContext", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .CreateDelegate(typeof(Func<CharacterStatsProjectionContext, IEnumerable<string>, GameplayEffectContext>), projection);
        var inputs = live.Select(actor => build(new CharacterStatsProjectionContext(actor, actor.Identity,
            actor.Stats.GetConditionValue(CharacterCondition.SLEEP), actor.Stats.InjurySeverity), null).ActiveConditionIds.ToArray()).ToArray();
        GameplayEffectContext Construct(IEnumerable<string> source, bool list)
        {
            ICollection<string> values = list ? (ICollection<string>)new List<string>() : new HashSet<string>(StringComparer.Ordinal);
            foreach (string value in source)
                if (!string.IsNullOrWhiteSpace(value)) values.Add(value.Trim());
            return new GameplayEffectContext(values);
        }
        foreach (var values in inputs.Take(2).Concat(new[] { new[] { null, "", "  ", " state:sated ", "state:sated", "STATE:SATED" } }))
            if (!new HashSet<string>(Construct(values, false).ActiveConditionIds, StringComparer.Ordinal)
                    .SetEquals(Construct(values, true).ActiveConditionIds))
                throw new InvalidOperationException("Condition collection changed normalized membership.");
        report = "PASS_EFFECT_CONTEXT_FACTOR_IDS; " + regression + $"; actualActors={live.Length}; condition collection membership/duplicates/whitespace/case=equal; scope=mood ID read and construction over captured final condition sets, not whole context/FPS";
        var moodBefore = new Unity.Profiling.ProfilerMarker(FactorIdsBeforeName);
        var moodAfter = new Unity.Profiling.ProfilerMarker(FactorIdsAfterName);
        var setBefore = new Unity.Profiling.ProfilerMarker("Audit.EffectContext.DoubleSet");
        var setAfter = new Unity.Profiling.ProfilerMarker("Audit.EffectContext.OneSet");
        int calls = 0, consumed = 0;
        return () =>
        {
            if (++calls > 6) return;
            if ((calls & 1) == 0) { Read(false); Read(true); Build(false); Build(true); }
            else { Read(true); Read(false); Build(true); Build(false); }
            void Read(bool ids)
            {
                using ((ids ? moodAfter : moodBefore).Auto())
                    foreach (var actor in live)
                    {
                        if (ids) foreach (string id in actor.Stats.GetMoodFactorIds()) consumed += id.Length;
                        else foreach (var factor in actor.Stats.GetMoodSnapshot().Factors) consumed += factor.Id.Length;
                    }
            }
            void Build(bool list)
            {
                using ((list ? setAfter : setBefore).Auto())
                    foreach (var input in inputs) consumed += Construct(input, list).ActiveConditionIds.Count;
            }
        };
    }

    private sealed class MoodSnapshotClock : DungeonStory.Foundation.IGameClock
    {
        public float Time { get; set; }
        public float DeltaTime => 0f;
        public int FrameCount => (int)Time;
        public bool IsPaused => false;
    }

    internal static string VerifyRecalculatedSnapshotReuse(
        System.Collections.Generic.IReadOnlyList<CharacterActor> actors,
        DungeonStory.Foundation.IGameClock gameClock)
    {
        var sample = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Take(actors, 2));
        if (sample.Length != 2) throw new InvalidOperationException("Mood comparison requires two actual actors.");
        var definitions = sample[0].Stats.NeedDefinitionCatalog;
        var clock = new MoodSnapshotClock();
        var service = new CharacterMoodStateService(clock, definitions);
        var values = new System.Collections.Generic.Dictionary<CharacterCondition, float>();
        foreach (var definition in definitions.All) values[definition.Condition] = definition.DefaultValue;
        float baseMood = 50f, lastCalculated = float.NaN;
        values[CharacterCondition.MOOD] = baseMood;
        var factors = new System.Collections.Generic.List<CharacterMoodMemory>();
        int controlled = 0;
        string Json(object value) => Newtonsoft.Json.JsonConvert.SerializeObject(value);
        void Check(bool shouldExpire = false)
        {
            var idStats = new Dictionary<CharacterCondition, float>(values);
            var idFactors = factors.Select(factor => factor.DeepClone()).ToList();
            float idBase = baseMood, idLast = lastCalculated;
            service.SynchronizeExternalOverride(idStats, idFactors, ref idBase, ref idLast);
            var ids = service.RecalculateFactorIds(idStats, idFactors, ref idBase, ref idLast, false);
            var valueOnlyStats = new System.Collections.Generic.Dictionary<CharacterCondition, float>(values);
            var valueOnlyFactors = new System.Collections.Generic.List<CharacterMoodMemory>();
            foreach (var factor in factors) valueOnlyFactors.Add(factor.DeepClone());
            float valueOnlyBase = baseMood, valueOnlyLast = lastCalculated;
            service.SynchronizeExternalOverride(valueOnlyStats, valueOnlyFactors, ref valueOnlyBase, ref valueOnlyLast);
            var update = service.RecalculateValues(valueOnlyStats, valueOnlyFactors, ref valueOnlyBase, ref valueOnlyLast, false);
            service.SynchronizeExternalOverride(values, factors, ref baseMood, ref lastCalculated);
            var result = service.Recalculate(values, factors, ref baseMood, ref lastCalculated, false);
            if (update.Expired != result.Expired || update.Previous != result.Previous || update.Current != result.Current
                || valueOnlyBase != baseMood || valueOnlyLast != lastCalculated
                || Json(valueOnlyStats) != Json(values) || Json(valueOnlyFactors) != Json(factors))
                throw new InvalidOperationException("Value-only mood update differs from full recalculation state.");
            if (!ids.SequenceEqual(result.Snapshot.Factors.Select(factor => factor.Id))
                || idBase != baseMood || idLast != lastCalculated
                || Json(idStats) != Json(values) || Json(idFactors) != Json(factors))
                throw new InvalidOperationException("Factor-ID read differs from full mood settlement or active membership.");
            var previousGetterResult = service.BuildSnapshot(values, factors, baseMood, clock.Time);
            if (Json(result.Snapshot) != Json(previousGetterResult) || result.Expired != shouldExpire)
                throw new InvalidOperationException("Recalculated mood snapshot differs from the previous getter result.");
            controlled++;
        }
        Check();
        factors.Add(CharacterMoodMemory.RestoreExact("food:sated:qa", "sated", 2f, 2f, 0f));
        factors.Add(CharacterMoodMemory.RestoreExact("food:sweet:qa", "sweet", 3f, 5f, 0f));
        factors.Add(CharacterMoodMemory.RestoreExact("event:insult:qa", "insult", -4f, 10f, 0f));
        clock.Time = 1f;
        Check();
        values[CharacterCondition.MOOD] = 40f;
        Check();
        foreach (float now in new[] { 2f, 5f, 10f }) { clock.Time = now; Check(true); }
        if (factors.Count != 0) throw new InvalidOperationException("Expired mood factors were retained.");
        foreach (float value in new[] { 0f, 50f, 100f })
        {
            foreach (var definition in definitions.All) values[definition.Condition] = value;
            Check();
        }
        var build = typeof(CharacterStats).GetMethod("BuildMoodSnapshot",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        int actual = 0;
        foreach (var actor in sample)
        {
            int notifications = 0;
            Action onInvalidated = () => notifications++;
            Action<CharacterMoodSnapshot> onMood = _ => notifications++;
            actor.Stats.OnStatsInvalidated += onInvalidated;
            actor.Stats.OnMoodChange += onMood;
            try
            {
                var current = actor.Stats.GetMoodSnapshot();
                if (!current.Factors.Select(factor => factor.Id).SequenceEqual(actor.Stats.GetMoodFactorIds()))
                    throw new InvalidOperationException("Actual active mood factor IDs changed.");
                var previousGetterResult = (CharacterMoodSnapshot)build.Invoke(actor.Stats, new object[] { gameClock.Time });
                if (Json(current) != Json(previousGetterResult) || notifications != 0)
                    throw new InvalidOperationException("Actual mood snapshot changed fields or emitted a read notification.");
                actual++;
            }
            finally
            {
                actor.Stats.OnStatsInvalidated -= onInvalidated;
                actor.Stats.OnMoodChange -= onMood;
            }
        }
        return $"PASS_MOOD_SNAPSHOT_REUSE; controlled={controlled}; actual_actors={actual}; empty/active/external override/three expiry boundaries; full fields/remaining duration/read notifications; reference=previous second snapshot build; factor IDs and settled state equal; need0/50/100";
    }

    internal static string VerifyMoodValueUpdateModes(
        System.Collections.Generic.IReadOnlyList<CharacterActor> actors,
        DungeonStory.Foundation.IGameClock gameClock)
    {
        string shared = VerifyRecalculatedSnapshotReuse(actors, gameClock);
        var host = new GameObject("QA Mood Update Modes");
        host.SetActive(false);
        try
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var actor = (CharacterActor)typeof(PhysicalItemDebugScenarios).GetMethod("InitializeFixtureActor",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, new object[] { host });
            var stats = actor.Stats;
            var memories = (System.Collections.Generic.List<CharacterMoodMemory>)typeof(CharacterStats).GetField("interactionMoodFactors", flags).GetValue(stats);
            var clock = (DungeonStory.Foundation.IGameClock)typeof(CharacterStats).GetField("gameClock", flags).GetValue(stats);
            var update = typeof(CharacterStats).GetMethod("RecalculateMood", flags);
            var expected = stats.GetMoodSnapshot();
            CharacterMoodSnapshot delivered = null;
            int notifications = 0;
            Action<CharacterMoodSnapshot> lateObserver = snapshot => { delivered = snapshot; notifications++; };
            Action onInvalidated = null;
            onInvalidated = () =>
            {
                stats.OnStatsInvalidated -= onInvalidated;
                memories.Add(CharacterMoodMemory.RestoreExact("qa:late-mood-factor", "late factor", 2f, 60f, clock.Time));
                stats.OnMoodChange += lateObserver;
            };
            stats.OnStatsInvalidated += onInvalidated;
            try
            {
                update.Invoke(stats, new object[] { true, true, false, false });
                if (notifications != 1 || delivered == null
                    || Newtonsoft.Json.JsonConvert.SerializeObject(delivered) != Newtonsoft.Json.JsonConvert.SerializeObject(expected))
                    throw new InvalidOperationException("Notifying update did not preserve the pre-callback snapshot for a late observer.");
                notifications = 0;
                object valueOnlyResult = update.Invoke(stats, new object[] { false, false, false, false });
                float updatedMood = stats.Mood;
                var current = stats.GetMoodSnapshot();
                bool found = false;
                foreach (var factor in current.Factors) found |= factor.Id == "qa:late-mood-factor";
                if (valueOnlyResult != null || notifications != 0 || !found || updatedMood != current.Value)
                    throw new InvalidOperationException("Value-only update lost state, allocated a snapshot result or emitted notifications.");
            }
            finally
            {
                stats.OnStatsInvalidated -= onInvalidated;
                stats.OnMoodChange -= lateObserver;
            }
            var definitions = stats.NeedDefinitionCatalog.All;
            var selected = definitions[0];
            stats.Stats[selected.Condition] = 37f;
            if (stats.GetConditionValue(selected.Condition) != 37f)
                throw new InvalidOperationException("Default check overwrote an existing condition value.");
            if (!stats.Stats.Remove(selected.Condition) || stats.GetConditionValue(selected.Condition) != selected.DefaultValue)
                throw new InvalidOperationException("Removed condition did not regain its authored default.");
            stats.Stats.Clear();
            foreach (var definition in definitions)
                if (stats.GetConditionValue(definition.Condition) != definition.DefaultValue)
                    throw new InvalidOperationException("Cleared conditions did not regain authored defaults.");
            var replacement = new System.Collections.Generic.Dictionary<CharacterCondition, float>();
            foreach (var definition in definitions) replacement[definition.Condition] = 17f;
            stats.Stats = replacement;
            foreach (var definition in definitions)
                if (stats.GetConditionValue(definition.Condition) != 17f)
                    throw new InvalidOperationException("Bulk replacement was overwritten by defaults.");
            var conditionValues = stats.StatSnapshot;
            var expectedFactors = new System.Collections.Generic.List<CharacterMoodFactorSnapshot>();
            foreach (var definition in definitions)
                if (definition.HasTag(CharacterNeedTag.MoodInteraction)
                    && CharacterMoodRules.TryCreateNeedMoodFactor(definition, conditionValues, out var factor))
                    expectedFactors.Add(factor);
            if (Newtonsoft.Json.JsonConvert.SerializeObject(expectedFactors)
                != Newtonsoft.Json.JsonConvert.SerializeObject(CharacterMoodRules.BuildNeedFactors(conditionValues, stats.NeedDefinitionCatalog)))
                throw new InvalidOperationException("Need mood-factor fields or definition order changed.");
            return shared + "; defaults=existing/remove/clear/bulk; need factor order/fields=legacy; value/full core states_equal=6; modes=2; late observer receives pre-callback snapshot; value update returns no snapshot and no notification";
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    internal static void VerifyExactRemainingDurationRoundTrip()
    {
        CharacterMoodFactorSnapshot authoredMinimum = new CharacterMoodMemory(
                "qa:mood-authored-minimum",
                "QA authored minimum",
                2f,
                0.0001f,
                1,
                0f)
            .CreateSnapshot(0f);
        if (BitConverter.SingleToInt32Bits(authoredMinimum.RemainingSeconds)
            != BitConverter.SingleToInt32Bits(0.25f))
        {
            throw new InvalidOperationException(
                "New gameplay mood effects must retain the authored 0.25 second minimum.");
        }

        float[] captureTimes = { 0f, 17.125f, 32.1f, 4096.03125f, 16384.125f };
        float[] restoreTimes = { 0f, 31.375f, 32.1f, 8192.0625f, 32768.25f };
        float[] durations =
        {
            0.0001f,
            0.00164794921875f,
            0.249999f,
            0.25f,
            1.001f,
            178.27427673339845f,
            1800.125f
        };

        for (int captureIndex = 0; captureIndex < captureTimes.Length; captureIndex++)
        for (int restoreIndex = 0; restoreIndex < restoreTimes.Length; restoreIndex++)
        for (int durationIndex = 0; durationIndex < durations.Length; durationIndex++)
        {
            CharacterMoodMemory original = CharacterMoodMemory.RestoreExact(
                "qa:mood-round-trip", "QA mood round trip", 2f,
                durations[durationIndex], captureTimes[captureIndex]);
            CharacterMoodFactorSnapshot captured =
                original.CreateSnapshot(captureTimes[captureIndex]);
            int expectedBits = BitConverter.SingleToInt32Bits(captured.RemainingSeconds);
            CharacterMoodFactorSnapshot current = captured;
            for (int cycle = 0; cycle < 8; cycle++)
            {
                float cycleNow = restoreTimes[restoreIndex] + (cycle * 32.1f);
                CharacterMoodMemory restored = CharacterMoodMemory.RestoreExact(
                    current.Id, current.Label, current.Value,
                    current.RemainingSeconds, cycleNow);
                current = restored.CreateSnapshot(cycleNow);
                int actualBits = BitConverter.SingleToInt32Bits(current.RemainingSeconds);
                if (expectedBits != actualBits)
                    throw new InvalidOperationException(
                        "Character mood remaining duration did not survive an exact save/restore round trip. "
                        + $"captureTime={captureTimes[captureIndex]:R};restoreTime={cycleNow:R};cycle={cycle};"
                        + $"duration={durations[durationIndex]:R};expectedBits={expectedBits};actualBits={actualBits}");
            }
        }
    }
}
#endif
