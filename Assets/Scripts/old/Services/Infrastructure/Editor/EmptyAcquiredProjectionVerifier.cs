#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class EmptyAcquiredProjectionVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_EMPTY_ACQUIRED_QA") == "1";
    private static readonly string[] Groups = { "Pending", "Active", "Erased", "Actual" };
    internal static readonly string[] MarkerNames = Groups.SelectMany(g => new[] { "Audit.EmptyAcquired." + g + ".Before", "Audit.EmptyAcquired." + g + ".After" }).ToArray();
    private static readonly Func<CharacterAcquiredTraitInstanceState, CharacterAcquiredTraitSettingsSO,
        IReadOnlyDictionary<string, CharacterAcquiredTraitModuleSO>, IReadOnlyList<GameplayEffectBinding>> Resolve =
        (Func<CharacterAcquiredTraitInstanceState, CharacterAcquiredTraitSettingsSO, IReadOnlyDictionary<string, CharacterAcquiredTraitModuleSO>, IReadOnlyList<GameplayEffectBinding>>)
        Delegate.CreateDelegate(typeof(Func<CharacterAcquiredTraitInstanceState, CharacterAcquiredTraitSettingsSO, IReadOnlyDictionary<string, CharacterAcquiredTraitModuleSO>, IReadOnlyList<GameplayEffectBinding>>),
            typeof(CharacterAcquiredTraitEffectSourceProjection).GetMethod("ResolveEffects", BindingFlags.Static | BindingFlags.NonPublic));
    private static long consumed;
    private sealed class Input
    {
        internal CharacterAcquiredTraitAggregateState State; internal CharacterNarrativeLedger Ledger;
        internal CharacterAcquiredTraitSettingsSO Settings; internal CharacterAcquiredTraitModuleSO[] Modules;
        internal Input Copy() => new() { State = State?.Clone(), Ledger = Ledger, Settings = Settings, Modules = Modules };
        internal IReadOnlyList<IGameplayEffectSource> Current() => CharacterAcquiredTraitEffectSourceProjection.Project(State, Ledger, Settings, Modules);
    }

    internal static JObject VerifyCommittedProjection()
    {
        Input[] fixtures = Fixtures();
        var host = new GameObject("QA committed acquired-effect projection");
        host.SetActive(false);
        var timings = new JArray();
        int commits = 0, rejections = 0;
        try
        {
            var owner = host.AddComponent<CharacterProgression>();
            var authority = (ICharacterTraitInferenceAuthority)owner;
            var ledgerField = typeof(CharacterProgression).GetField("narrativeLedger",
                BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (Input input in fixtures)
            {
                // Retained real save inputs enter through the production commit
                // validator. Only the fixture's prior revision/ledger are seeded.
                ledgerField.SetValue(owner, input.Ledger.Clone());
                var candidate = input.State.Clone();
                Check(candidate.revision > 0, "Retained trait fixture requires a committed revision.");
                authority.ReplaceAcquiredTraitState(new CharacterAcquiredTraitAggregateState
                    { revision = candidate.revision - 1 });
                Check(owner.TryCommitAcquiredTraitState(candidate, candidate.revision - 1,
                    input.Settings, input.Modules, out var issues),
                    "Production commit rejected retained fixture: " + string.Join(" | ", issues));
                commits++;
                string expected = Outcome(input.Current);
                Check(!expected.StartsWith("error:"), "Retained fixture is invalid.");
                IReadOnlyList<IGameplayEffectSource> Current() =>
                    owner.ProjectOwnedAcquiredTraitEffects(input.Settings, input.Modules);
                Check(Outcome(Current) == expected, "Committed effect bindings changed.");

                candidate.instances.Clear();
                var detached = owner.CaptureAcquiredTraitState();
                detached.instances.Clear();
                detached.pendingRequests.Clear();
                Check(Outcome(Current) == expected, "External DTO mutation changed owned effects.");

                var invalid = owner.CaptureAcquiredTraitState();
                invalid.revision++;
                invalid.pendingRequests[0].candidatePacketHash = "invalid";
                Check(!owner.TryCommitAcquiredTraitState(invalid, owner.AcquiredTraitRevision,
                    input.Settings, input.Modules, out issues) && issues.Count > 0
                    && Outcome(Current) == expected,
                    "Invalid pending packet was accepted or changed committed effects.");
                rejections++;

                // Measure the removed production read, including its detached
                // state and ledger, against the owned read; no whole-FPS claim.
                IReadOnlyList<IGameplayEffectSource> Before()
                {
                    var state = owner.CaptureAcquiredTraitState();
                    return CharacterAcquiredTraitEffectSourceProjection.Project(state,
                        owner.CaptureNarrativeLedgerForAcquiredEffects(state), input.Settings, input.Modules);
                }
                Check(Outcome(Before) == expected, "Reference production read changed.");
                if (input.State.ActiveCount > 0)
                {
                    Before(); Current();
                    var before = new List<double>(); var after = new List<double>();
                    double Measure(Func<IReadOnlyList<IGameplayEffectSource>> read)
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        for (int call = 0; call < 16; call++) consumed += read().Count;
                        return watch.Elapsed.TotalMilliseconds;
                    }
                    for (int pair = 0; pair < 4; pair++)
                        if ((pair & 1) == 0) { before.Add(Measure(Before)); after.Add(Measure(Current)); }
                        else { after.Add(Measure(Current)); before.Add(Measure(Before)); }
                    timings.Add(new JObject { ["callsPerSample"] = 16,
                        ["beforeMs"] = new JArray(before), ["afterMs"] = new JArray(after) });
                }
            }
            owner.SetTraitReactionRecoveryBlocked(true);
            try
            {
                bool rejected = false;
                try { owner.ProjectOwnedAcquiredTraitEffects(fixtures[0].Settings, fixtures[0].Modules); }
                catch (InvalidOperationException e) when (e.Message == "trait-reaction-effect-rollback-pending")
                    { rejected = true; }
                Check(rejected, "Owned effect read bypassed recovery blocking.");
            }
            finally { owner.SetTraitReactionRecoveryBlocked(false); }
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
        return new JObject { ["status"] = "PASS_COMMITTED_ACQUIRED_EFFECTS", ["validatedCommits"] = commits,
            ["invalidCommitsRejected"] = rejections, ["detachedInputsPreserved"] = true,
            ["recoveryBlockPreserved"] = true,
            ["localReadTimings"] = timings,
            ["scope"] = "Pending/active/erased retained states; production commit, identical effect bindings, rejected packet and detached input; public validator and world restore validation unchanged. Live population operation is checked separately in the rendered Player." };
    }

    internal static JObject VerifyOwnerReadGuard(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        var fixtures = Fixtures();
        var host = new GameObject("QA active acquired-effect read"); host.SetActive(false);
        int transitions = 0;
        try
        {
            var owner = host.AddComponent<CharacterProgression>();
            var authority = (ICharacterTraitInferenceAuthority)owner;
            foreach (var state in new[] { new CharacterAcquiredTraitAggregateState(), fixtures[0].State,
                fixtures[1].State, fixtures[2].State, fixtures[1].State })
            {
                authority.ReplaceAcquiredTraitState(state.Clone());
                Check(owner.HasActiveAcquiredTraitEffects() == (state.ActiveCount > 0),
                    "Active acquired-effect read missed a pending/active/erased state transition.");
                transitions++;
            }
            owner.SetTraitReactionRecoveryBlocked(true);
            bool blocked = false;
            try { owner.HasActiveAcquiredTraitEffects(); }
            catch (InvalidOperationException e) when (e.Message == "trait-reaction-effect-rollback-pending") { blocked = true; }
            Check(blocked, "Active acquired-effect read bypassed recovery blocking.");
            owner.SetTraitReactionRecoveryBlocked(false);
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
        var rows = new JArray();
        var projector = container.Resolve<CharacterDerivedStatsSnapshotProjector>();
        foreach (var actor in actors.Take(4))
        {
            var input = FromActor(container, actor);
            string expected = Outcome(input.Current);
            string actual = Outcome(() => projector.CollectSources(actor)
                .Where(value => value.SourceRef.Kind == GameplayEffectSourceKind.AcquiredTrait).ToArray());
            Check(expected == actual, "Owner-gated acquired effects differ from validated public projection.");
            rows.Add(new JObject { ["active"] = input.State.ActiveCount,
                ["pending"] = input.State.pendingRequests.Count, ["erased"] = input.State.instances.Count(value => value.erased),
                ["matched_public_projection"] = true });
        }
        Check(rows.Count > 0, "No actual actor was available for acquired-effect comparison.");
        return new JObject { ["status"] = "PASS_ACQUIRED_EFFECT_OWNER_GUARD", ["state_transitions"] = transitions,
            ["recovery_block_preserved"] = true, ["actual_actors"] = rows };
    }

    internal static JObject Controlled()
    {
        var inputs = Fixtures(); var cases = inputs.ToList();
        var empty = inputs[0].Copy(); empty.State = new(); empty.Ledger = null; empty.Settings = null; cases.Add(empty);
        var invalid = inputs[0].Copy(); invalid.State = null; cases.Add(invalid);
        invalid = inputs[0].Copy(); invalid.State.revision = -1; cases.Add(invalid);
        invalid = inputs[0].Copy(); invalid.State.instances = null; cases.Add(invalid);
        invalid = inputs[0].Copy(); invalid.Settings = null; cases.Add(invalid);
        invalid = inputs[2].Copy(); invalid.State.instances[0].erasureAuditId = ""; cases.Add(invalid);
        int failures = 0;
        foreach (var input in cases)
        {
            string old = Outcome(() => Original(input)), current = Outcome(input.Current);
            Check(old == current, "Acquired projection result or validation failure differs.");
            if (current.StartsWith("error:")) failures++;
        }
        Check(failures == 5, "Expected invalid inputs were accepted.");
        Check(inputs[0].Current().Count == 0 && inputs[1].Current().Count > 0 && inputs[2].Current().Count == 0, "Fixture phases differ.");
        return new JObject { ["status"] = "PASS_EMPTY_ACQUIRED_CONTROLLED", ["comparisons"] = cases.Count,
            ["matched_failures"] = failures, ["valid_phases"] = new JArray("pending-only", "active", "all-erased", "canonical-empty") };
    }

    internal static JObject Actual(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        var rows = new JArray();
        foreach (var actor in actors.Take(4))
        {
            var input = FromActor(container, actor);
            Check(Outcome(() => Original(input)) == Outcome(input.Current), "Actual acquired projection differs.");
            rows.Add(new JObject { ["actor"] = actor.Identity?.PersistentId, ["instances"] = input.State.instances.Count,
                ["active"] = input.State.ActiveCount, ["pending_requests"] = input.State.pendingRequests.Count,
                ["canonical_empty"] = CharacterAcquiredTraitEffectSourceProjection.IsCanonicalEmptyState(input.State),
                ["effect_sources"] = input.Current().Count });
        }
        return new JObject { ["status"] = "PASS_ACTUAL_EMPTY_ACQUIRED", ["actors"] = rows };
    }

    internal static Action CreateRawProbe(IObjectResolver container, CharacterActor actor)
    {
        var inputs = Fixtures().Concat(new[] { FromActor(container, actor) }).ToArray();
        foreach (var input in inputs) Check(Outcome(() => Original(input)) == Outcome(input.Current), "Probe input differs.");
        var markers = MarkerNames.Select(n => new ProfilerMarker(n)).ToArray(); bool reverse = false;
        return () => {
            for (int group = 0; group < inputs.Length; group++)
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            reverse = !reverse;
        };
        void Run(int group, bool old)
        {
            using (markers[group * 2 + (old ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++)
                consumed += (old ? Original(inputs[group]) : inputs[group].Current()).Count;
        }
    }

    private static Input FromActor(IObjectResolver container, CharacterActor actor)
    {
        var content = container.Resolve<IGameContentDefinitionSource>();
        var state = actor.Progression.CaptureAcquiredTraitState();
        return new Input { State = state, Ledger = actor.Progression.CaptureNarrativeLedgerForAcquiredEffects(state),
            Modules = content.GetAll<CharacterAcquiredTraitModuleSO>().ToArray(),
            Settings = state.HasPersistentData ? content.GetAll<CharacterAcquiredTraitSettingsSO>().Single() : null };
    }

    private static Input[] Fixtures()
    {
        var modules = AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterAcquiredTraitModuleSO>();
        var settings = AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterAcquiredTraitSettingsSO>();
        var inputs = new List<Input>();
        foreach (bool active in new[] { false, true })
        {
            var saved = AcquiredTraitEffectValidationDebugScenarios.SavedActors().First(a => {
                var state = a["acquiredTraits"].ToObject<CharacterAcquiredTraitAggregateState>();
                return state.HasPersistentData && (state.ActiveCount > 0) == active && state.pendingRequests.Count > 0;
            });
            var input = new Input { State = saved["acquiredTraits"].ToObject<CharacterAcquiredTraitAggregateState>(),
                Ledger = saved["narrative"].ToObject<CharacterNarrativeLedger>(), Modules = modules };
            input.Settings = settings.Single(s => CharacterAcquiredTraitStateValidator.ValidateForEffectProjection(input.State, input.Ledger, s, modules, out _).Count == 0);
            inputs.Add(input);
        }
        var erased = inputs[1].Copy(); erased.State.revision++;
        foreach (var instance in erased.State.instances)
        { instance.erased = true; instance.erasedAt = 0; instance.erasedRevision = erased.State.revision; instance.erasureAuditId = "qa:projection-erasure"; }
        Check(Original(erased).Count == 0, "Erased fixture must pass existing validation and have no effects."); inputs.Add(erased);
        return inputs.ToArray();
    }

    // Original Project body; private unchanged effect resolution is reused through a prepared delegate.
    private static IReadOnlyList<IGameplayEffectSource> Original(Input input)
    {
        if (CharacterAcquiredTraitEffectSourceProjection.IsCanonicalEmptyState(input.State)) return Array.Empty<IGameplayEffectSource>();
        var issues = CharacterAcquiredTraitStateValidator.ValidateForEffectProjection(input.State, input.Ledger, input.Settings, input.Modules, out var modules);
        if (issues.Count > 0) throw new InvalidOperationException("Acquired-trait effect projection rejected invalid state: " + string.Join(" | ", issues.Select(i => i.ToString())));
        var byId = modules.Where(m => m != null).ToDictionary(m => m.ModuleId, StringComparer.Ordinal);
        return input.State.CaptureActiveInstances().Select(i => (IGameplayEffectSource)new Source(i.EffectSourceId, Resolve(i, input.Settings, byId)))
            .OrderBy(s => s.SourceRef.SourceId, StringComparer.Ordinal).ToArray();
    }
    private sealed class Source : IGameplayEffectSource
    {
        internal Source(string id, IReadOnlyList<GameplayEffectBinding> effects) { SourceRef = new(GameplayEffectSourceKind.AcquiredTrait, id); Effects = effects; }
        public GameplayEffectSourceRef SourceRef { get; } public IReadOnlyList<GameplayEffectBinding> Effects { get; }
    }
    private static string Outcome(Func<IReadOnlyList<IGameplayEffectSource>> run)
    {
        try { return "value:" + string.Join("|", run().Select(s => s.SourceRef.Kind + ":" + s.SourceRef.SourceId + ":" + string.Join(";", s.Effects.Select(b => JsonUtility.ToJson(b))))); }
        catch (Exception e) { return "error:" + e.GetType().Name + "|" + e.Message; }
    }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
