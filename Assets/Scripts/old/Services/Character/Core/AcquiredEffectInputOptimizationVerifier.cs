#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

public static class AcquiredEffectInputOptimizationVerifier
{
    private static readonly FieldInfo Ledger = typeof(CharacterProgression).GetField("narrativeLedger", BindingFlags.Instance | BindingFlags.NonPublic);

    public static string Verify()
    {
        var root = new GameObject("Acquired effect input fixture");
        var owner = root.AddComponent<CharacterProgression>();
        try
        {
            Func<CharacterAcquiredTraitAggregateState>[] states =
            {
                () => null,
                () => new(),
                () => new() { instances = null },
                () => new() { processedMilestones = null },
                () => new() { pendingRequests = null },
                () => new() { formatVersion = CharacterAcquiredTraitAggregateState.LegacyFormatVersion },
                () => new() { revision = -1 },
                () => new() { processedMilestones = new() { 0 } },
                () => new() { instances = new() { null } },
                () => new() { pendingRequests = new() { null } },
                () => new() { lastRequestInvalidation = new() },
                () => new() { lastRequestInvalidation = new() { reason = "invalidated" } },
                () => new() { instances = new() { new() { instanceId = "qa:erased", erased = true } } }
            };
            Func<CharacterNarrativeLedger>[] ledgers =
            {
                () => null,
                () => new() { facts = null, nextEventSequence = -99 },
                () => new() { facts = new() { null, new() { factId = " raw ", lastEventContext = null, sourceEventIds = null } } },
                () => MakeLedger(500)
            };
            int comparisons = 0, failures = 0;
            foreach (var makeState in states)
                foreach (var makeLedger in ledgers)
                    foreach (bool moduleFailure in new[] { false, true })
                    {
                        string expected = Evaluate(owner, makeState(), makeLedger(), false, moduleFailure);
                        string expectedOwner = Fingerprint(Ledger.GetValue(owner));
                        string actual = Evaluate(owner, makeState(), makeLedger(), true, moduleFailure);
                        Require(expected == actual && expectedOwner == Fingerprint(Ledger.GetValue(owner)),
                            "Effect input result/failure/owner initialization differed: " + expected + " / " + actual);
                        comparisons++;
                        if (expected.StartsWith("error:", StringComparison.Ordinal)) failures++;
                    }

            // Non-empty inputs keep the full detached ledger, including its old normalization.
            Ledger.SetValue(owner, MakeLedger(2));
            var nonempty = new CharacterAcquiredTraitAggregateState { revision = 1 };
            var oldCopy = owner.NarrativeLedger;
            var newCopy = owner.CaptureNarrativeLedgerForAcquiredEffects(nonempty);
            Require(newCopy != null && !ReferenceEquals(newCopy, Ledger.GetValue(owner))
                && Fingerprint(oldCopy) == Fingerprint(newCopy), "Non-empty effect input lost its detached ledger.");
            newCopy.facts[0].factId = "external mutation";
            Require(Fingerprint(owner.NarrativeLedger) == Fingerprint(oldCopy), "Effect ledger leaked owner state.");

            foreach (string field in new[] { "traitReactionRollbackPending", "memoryErasureRollbackPending" })
            {
                var flag = typeof(CharacterProgression).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
                flag.SetValue(owner, true);
                try { VerifyBlocked(owner); }
                finally { flag.SetValue(owner, false); }
            }
            var inference = new CharacterTraitInferenceTransaction(owner);
            typeof(CharacterProgression).GetField("traitInference", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, inference);
            typeof(CharacterTraitInferenceTransaction).GetField("traitInferenceRollbackPending", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(inference, true);
            VerifyBlocked(owner);
            typeof(CharacterProgression).GetField("traitInference", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, null);

            var report = new StringBuilder($"ACQUIRED_EFFECT_INPUT=PASS\ncomparisons={comparisons}; matched_failures={failures}; rollback_gates=3; nonempty ledger detached\n");
            report.AppendLine("oracle=original canonical-empty predicate + unchanged validator; null/legacy/malformed/persistent state; ledger root/Facts initialization; module failure evaluation; external mutation isolation");
            report.AppendLine("measurement=unused ledger input capture only; 500 facts, 10 event IDs each; 100 captures/method; 8 alternating samples; no GC bytes or whole game speed claim");
            Ledger.SetValue(owner, MakeLedger(500));
            var empty = new CharacterAcquiredTraitAggregateState();
            void Run(bool optimized)
            {
                for (int i = 0; i < 100; ++i)
                {
                    var value = optimized ? owner.CaptureNarrativeLedgerForAcquiredEffects(empty) : owner.NarrativeLedger;
                    Require(optimized ? value == null : value != null && value.facts.Count == 500,
                        "Measured ledger input was not consumed as expected.");
                }
            }
            Run(false); Run(true);
            for (int sample = 0; sample < 8; ++sample)
            {
                var times = new double[2];
                for (int order = 0; order < 2; ++order)
                {
                    int mode = (sample + order) % 2;
                    var watch = Stopwatch.StartNew(); Run(mode == 1); watch.Stop(); times[mode] = watch.Elapsed.TotalMilliseconds;
                }
                report.AppendLine(string.Format(CultureInfo.InvariantCulture, "sample={0};full_ms={1:R};unused_input_ms={2:R}", sample, times[0], times[1]));
            }
            return report.ToString();
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private static string Evaluate(CharacterProgression owner, CharacterAcquiredTraitAggregateState state,
        CharacterNarrativeLedger seed, bool optimized, bool moduleFailure)
    {
        Ledger.SetValue(owner, seed);
        try
        {
            var input = optimized ? owner.CaptureNarrativeLedgerForAcquiredEffects(state) : owner.NarrativeLedger;
            if (optimized)
                Require((input == null) == OriginalEmptyGuard(state), "Effect input shortcut accepted the wrong state.");
            // Keep the original argument order: ledger capture precedes catalog lookup,
            // and the module lookup still executes for canonical-empty state.
            if (moduleFailure) throw new InvalidOperationException("qa:module catalog unavailable");
            if (optimized)
                return "sources=" + CharacterAcquiredTraitEffectSourceProjection.Project(state, input, null, Array.Empty<CharacterAcquiredTraitModuleSO>()).Count;
            if (OriginalEmptyGuard(state)) return "sources=0";
            var validation = CharacterAcquiredTraitStateValidator.ValidateForEffectProjection(state, input, null,
                Array.Empty<CharacterAcquiredTraitModuleSO>(), out _);
            if (validation.Count > 0)
                throw new InvalidOperationException("Acquired-trait effect projection rejected invalid state: "
                    + string.Join(" | ", validation.Select(value => value.ToString())));
            Require(state.CaptureActiveInstances().Count == 0, "Reference fixture requires no valid active effects.");
            return "sources=0";
        }
        catch (Exception error) { return "error:" + error.GetType().FullName + ":" + error.Message; }
    }

    private static bool OriginalEmptyGuard(CharacterAcquiredTraitAggregateState state) =>
        state != null && !state.HasPersistentData
        && state.formatVersion == CharacterAcquiredTraitAggregateState.CurrentFormatVersion
        && state.instances != null && state.processedMilestones != null && state.pendingRequests != null;

    private static CharacterNarrativeLedger MakeLedger(int count) => new()
    {
        nextEventSequence = -10,
        facts = Enumerable.Range(0, count).Select(index => new CharacterNarrativeFact
        {
            factId = "fact:" + index, subjectId = "subject", count = 10,
            lastEventContext = new() { actorDisplayName = " raw ", occurredDay = -2, sequence = -2 },
            sourceEventIds = Enumerable.Range(0, 10).Select(value => "event:" + index + ":" + value).ToList()
        }).ToList()
    };

    private static void VerifyBlocked(CharacterProgression owner)
    {
        Ledger.SetValue(owner, null);
        string Failure(Action action)
        {
            try { action(); }
            catch (InvalidOperationException error) { return error.Message; }
            throw new InvalidOperationException("Expected effect input rollback guard did not throw.");
        }
        Require(Failure(() => { _ = owner.NarrativeLedger; })
            == Failure(() => owner.CaptureNarrativeLedgerForAcquiredEffects(new()))
            && Ledger.GetValue(owner) == null, "Effect input rollback changed failure or initialized the blocked ledger.");
    }
    private static string Fingerprint(object value) => value == null ? "<null>" : JsonUtility.ToJson(value);
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
#endif
