#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using VContainer;

internal static class CapacityMaterializationVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_CAPACITY_MATERIALIZATION_QA") == "1";
    internal static readonly string[] MarkerNames = { "Audit.CapacityMaterialization.Numeric.Before", "Audit.CapacityMaterialization.Numeric.After",
        "Audit.CapacityMaterialization.Trace.Before", "Audit.CapacityMaterialization.Trace.After",
        "Audit.CapacityMaterialization.Snapshot.Before", "Audit.CapacityMaterialization.Snapshot.After" };
    private static readonly CharacterFunctionalCapacityId[] Ids = (CharacterFunctionalCapacityId[])Enum.GetValues(typeof(CharacterFunctionalCapacityId));
    private static readonly Func<CharacterFunctionalCapacityId, AnatomyFunction> Function =
        (Func<CharacterFunctionalCapacityId, AnatomyFunction>)Delegate.CreateDelegate(typeof(Func<CharacterFunctionalCapacityId, AnatomyFunction>),
            typeof(CharacterPerformanceQuery).GetMethod("ToAnatomyFunction", BindingFlags.Static | BindingFlags.NonPublic));
    private static long consumed;

    internal static Action CreateAiCarryLoadProbe(IReadOnlyList<CharacterActor> population, out JObject report)
    {
        var rows = population.Where(actor => actor != null && actor.CarryInventory != null)
            .Select(actor => new { Carry = actor.CarryInventory, Weight = actor.CarryInventory.GetCurrentWeight() }).ToArray();
        foreach (var row in rows)
            Check(Bits(Before(row.Carry)) == Bits(CharacterAiDecisionContext.ReadCarryLoad(row.Carry)), "AI carry-load value differs.");
        Check(Bits(CharacterAiDecisionContext.ReadCarryLoad(null)) == Bits(0f), "Null carry load differs.");
        var samples = rows.Where(row => row.Weight == 0f).Take(2)
            .Concat(rows.Where(row => row.Weight != 0f).Take(2)).ToArray();
        Check(samples.Length > 0, "AI carry-load probe has no actual actors.");
        report = new JObject { ["status"] = "PASS_AI_CARRY_LOAD_READ", ["actor_comparisons"] = rows.Length,
            ["zero_mass_actors"] = rows.Count(row => row.Weight == 0f), ["nonzero_mass_actors"] = rows.Count(row => row.Weight != 0f),
            ["sample_weights_kg"] = new JArray(samples.Select(row => row.Weight)), ["null_carry_zero"] = true,
            ["benchmark_scope"] = "After the measured activity window; actual empty/nonempty inventories, original ratio versus zero-mass denominator omission, five calls per sampled actor; no commands or cargo injection." };
        var before = new ProfilerMarker("Audit.AiCarryLoad.Before");
        var after = new ProfilerMarker("Audit.AiCarryLoad.After");
        bool reverse = false;
        for (int warm = 0; warm < 2; warm++) { Sample(false); Sample(true); }
        return () =>
        {
            for (int order = 0; order < 2; order++)
                if ((order == 0) == reverse) { using (after.Auto()) Sample(true); }
                else { using (before.Auto()) Sample(false); }
            reverse = !reverse;
        };
        void Sample(bool current)
        {
            foreach (var row in samples) for (int call = 0; call < 5; call++)
                consumed += Bits(current ? CharacterAiDecisionContext.ReadCarryLoad(row.Carry) : Before(row.Carry));
        }
        static float Before(CharacterCarryInventory carry) =>
            UnityEngine.Mathf.Clamp01(carry.GetCurrentWeight() / UnityEngine.Mathf.Max(1f, carry.GetBaseCarryLimit()));
    }

    internal static Action CreateCapacityNumericProbe(IObjectResolver container,
        IReadOnlyList<CharacterActor> population, out JObject report)
    {
        var query = (CharacterPerformanceQuery)container.Resolve<ICharacterPerformanceQuery>();
        var numeric = (ICharacterPerformanceValueQuery)query;
        var effects = container.Resolve<CharacterDerivedStatsSnapshotProjector>();
        var targets = new[] { CharacterFunctionalCapacityId.PhysicalPower,
            CharacterFunctionalCapacityId.PrecisionManipulation, CharacterFunctionalCapacityId.PhysicalMobility }
            .Select(CharacterFunctionalCapacityIds.GetStableId).ToArray();
        var actors = population.Where(actor => actor != null).Take(2).ToArray();
        Check(actors.Length == 2, "Capacity numeric comparison requires two actual actors.");
        // Reconnect only the previous entry: the unchanged calculation core
        // receives no read projection, so it still builds the detailed effect result.
        var previous = (Func<CharacterActor, CharacterDerivedStatsSnapshotProjector.ReadProjection,
            bool, CharacterFunctionalCapacitySnapshot>)Delegate.CreateDelegate(
            typeof(Func<CharacterActor, CharacterDerivedStatsSnapshotProjector.ReadProjection,
                bool, CharacterFunctionalCapacitySnapshot>), query,
            typeof(CharacterPerformanceQuery).GetMethod("GetFunctionalCapacities",
                BindingFlags.Instance | BindingFlags.NonPublic));
        int compared = 0;
        foreach (var actor in actors) Compare(actor);
        var anatomy = container.Resolve<IAnatomyHealthRuntime>();
        var first = actors[0]; var body = anatomy.GetAnatomySnapshot(first);
        Check(container.Resolve<IAnatomyProfileCatalog>().TryGet(body.ProfileId, out var profile), "Missing capacity injury profile.");
        var node = body.Nodes.First(value => !value.missing && value.currentHealth == value.maxHealth
            && profile.Nodes.Any(definition => definition.NodeId == value.nodeId && !definition.Vital
                && (definition.ExpandedFunctions & AnatomyFunction.PhysicalMobility) != 0));
        Check(anatomy.TryDamageNode(first, node.nodeId, node.maxHealth * .1f, 0f, "qa:capacity-numeric"), "Capacity injury failed.");
        try { Compare(first); }
        finally
        {
            float current = anatomy.GetAnatomySnapshot(first).Nodes.Single(value => value.nodeId == node.nodeId).currentHealth;
            Check(anatomy.TryHealNode(first, node.nodeId, node.currentHealth - current, 0f), "Capacity healing failed.");
        }
        Compare(first);
        bool nullRejected = false;
        try { numeric.GetFunctionalCapacitiesValues(null); } catch (ArgumentNullException error) { nullRejected = error.ParamName == "actor"; }
        Check(nullRejected, "Numeric capacity null actor failure changed.");
        PerformanceReadBatchDebugScenarios.VerifyForBatch();
        report = new JObject { ["status"] = "PASS_CAPACITY_NUMERIC_EFFECT_READ", ["capacity_comparisons"] = compared,
            ["injury_heal_freshness"] = true, ["null_actor_rejected"] = true,
            ["explicit_default_context_and_new_query_source_changes"] = true,
            ["formula_results"] = PerformanceValueQueryOptimizationVerifier.VerifySingleValues(container, actors),
            ["benchmark_scope"] = "Default numeric context reuse only; actual two actors, same paused state; five reads per actor, each with three physical capacity effect targets at base1. Reference supplies a fresh empty explicit context per target, matching the former default construction. Full14-capacity entry stays on its original cache path." };
        var before = new ProfilerMarker("Audit.CapacityContext.Before");
        var after = new ProfilerMarker("Audit.CapacityContext.After");
        foreach (var actor in actors) for (int warm = 0; warm < 2; warm++) { Sample(actor, false); Sample(actor, true); }
        bool reverse = false;
        return () =>
        {
            foreach (var actor in actors) for (int turn = 0; turn < 2; turn++)
                if ((turn == 0) == reverse) { using (after.Auto()) Sample(actor, true); }
                else { using (before.Auto()) Sample(actor, false); }
            reverse = !reverse;
        };
        void Sample(CharacterActor actor, bool current)
        {
            for (int call = 0; call < 5; call++)
            {
                var read = effects.CreateReadProjection(actor);
                foreach (string target in targets)
                    consumed += Bits(read.ProjectNumericValue(target, 1f, current ? null : new GameplayEffectContext()));
            }
        }
        void Compare(CharacterActor actor)
        {
            var expected = previous(actor, null, false); var actual = numeric.GetFunctionalCapacitiesValues(actor);
            foreach (var id in Ids)
            {
                var left = expected.Get(id); var right = actual.Get(id);
                Check(left.IsApplicable == right.IsApplicable && left.NonApplicableReason == right.NonApplicableReason
                    && Bits(left.Value) == Bits(right.Value) && right.Contributions.Count == 0, "Numeric capacity differs: " + id);
                compared++;
            }
        }
    }

    internal static Action CreateAnatomyScalarProbe(IObjectResolver container,
        IReadOnlyList<CharacterActor> population, out JObject report)
    {
        var anatomy = container.Resolve<IAnatomyHealthRuntime>();
        var scalar = anatomy as ICharacterAnatomyCapacityQuery;
        var profiles = container.Resolve<IAnatomyProfileCatalog>();
        var actors = population.Where(actor => actor != null).Take(2).ToArray();
        Check(actors.Length == 2 && scalar != null && scalar.IsOwnedBy(profiles), "Actual anatomy scalar backend is unavailable.");
        var rules = new CharacterBodyHealthStateRules(profiles);
        int comparisons = 0;
        foreach (var actor in actors)
        {
            var full = anatomy.GetAnatomySnapshot(actor);
            Compare(full, scalar.GetAnatomyCapacitySnapshot(actor));
            Check(profiles.TryGet(full.ProfileId, out var profile), "Actual anatomy profile is unavailable.");
            foreach (int mode in new[] { 0, 1, 2 })
            {
                var state = new CharacterBodyHealthState { anatomyProfileId = full.ProfileId,
                    anatomyNodes = full.Nodes.Select(rules.CloneAnatomyNode).ToList(), bloodLoss = mode == 1 ? 50f : 0f };
                var changed = state.anatomyNodes[0];
                changed.currentHealth = mode == 0 ? changed.maxHealth : changed.maxHealth * .37f;
                changed.infection = mode == 1 ? 40f : 0f;
                changed.installedPartEfficiency = mode == 1 ? 1.4f : 1f;
                changed.moduleBonus = mode == 1 ? .2f : 0f;
                changed.missing = mode == 2;
                if (changed.missing) changed.currentHealth = 0f;
                var expected = rules.BuildAnatomySnapshot(state);
                var actual = rules.BuildAnatomyCapacitySnapshot(state);
                Compare(expected, actual);
                var nodes = expected.Nodes.ToDictionary(node => node.nodeId, StringComparer.Ordinal);
                foreach (var id in Ids)
                    if (CharacterPerformanceQuery.TryCalculateAnatomyBaseValue(profile, nodes, id, false, out float value, out _))
                    {
                        if (id == CharacterFunctionalCapacityId.PowerCirculation) value = expected.PowerCirculation;
                        Check(Bits(value) == Bits(actual.Get(id)), "Existing numeric anatomy reduction differs: " + id);
                        comparisons++;
                    }
                if (mode == 0)
                {
                    state.anatomyNodes.Add(rules.CloneAnatomyNode(state.anatomyNodes[0]));
                    bool rejected = false;
                    try { rules.BuildAnatomyCapacitySnapshot(state); } catch (ArgumentException) { rejected = true; }
                    Check(rejected, "Numeric anatomy accepted duplicate node identities.");
                }
            }
        }
        int rejectedNonFinite = 0;
        foreach (bool badBlood in new[] { false, true })
        {
            var full = anatomy.GetAnatomySnapshot(actors[0]);
            var state = new CharacterBodyHealthState { anatomyProfileId = full.ProfileId,
                anatomyNodes = full.Nodes.Select(rules.CloneAnatomyNode).ToList(),
                bloodLoss = badBlood ? float.NaN : 0f };
            if (!badBlood)
            {
                profiles.TryGet(full.ProfileId, out var profile);
                string id = profile.Nodes.First(node => node.ExpandedFunctions != AnatomyFunction.None).NodeId;
                var node = state.anatomyNodes.First(value => value.nodeId == id);
                node.missing = false;
                node.moduleBonus = float.NaN;
            }
            try { rules.BuildAnatomyCapacitySnapshot(state); }
            catch (ArgumentOutOfRangeException) { rejectedNonFinite++; }
        }
        Check(rejectedNonFinite == 2, "Numeric anatomy accepted non-finite function or blood-loss input.");
        var first = actors[0]; var baseline = anatomy.GetAnatomySnapshot(first);
        Check(profiles.TryGet(baseline.ProfileId, out var firstProfile), "Missing injury profile.");
        var injured = baseline.Nodes.First(node => !node.missing && node.currentHealth == node.maxHealth
            && firstProfile.Nodes.Any(definition => definition.NodeId == node.nodeId && !definition.Vital
                && (definition.ExpandedFunctions & AnatomyFunction.PhysicalMobility) != 0));
        Check(anatomy.TryDamageNode(first, injured.nodeId, injured.maxHealth * .1f, 0f, "qa:anatomy-scalar"), "Anatomy injury failed.");
        try { Compare(anatomy.GetAnatomySnapshot(first), scalar.GetAnatomyCapacitySnapshot(first)); }
        finally
        {
            float current = anatomy.GetAnatomySnapshot(first).Nodes.Single(node => node.nodeId == injured.nodeId).currentHealth;
            Check(anatomy.TryHealNode(first, injured.nodeId, injured.currentHealth - current, 0f), "Anatomy healing failed.");
        }
        Compare(baseline, scalar.GetAnatomyCapacitySnapshot(first));
        report = new JObject { ["status"] = "PASS_ANATOMY_SCALAR_READ", ["actors"] = actors.Length,
            ["scalar_bit_comparisons"] = comparisons, ["injury_heal_freshness"] = true, ["non_finite_rejections"] = rejectedNonFinite,
            ["controlled_states"] = "healthy; injury/infection/installed efficiency/module/blood loss; missing node; duplicate rejection",
            ["whole_numeric_query"] = PerformanceValueQueryOptimizationVerifier.VerifySingleValues(container, actors),
            ["benchmark_scope"] = "Paired actual anatomy source reads only; same actors/state; excludes removed consumer reindex/reduction and whole-game FPS." };
        var before = new ProfilerMarker("Audit.AnatomyScalar.Source.Before");
        var after = new ProfilerMarker("Audit.AnatomyScalar.Source.After");
        bool reverse = false;
        // Warm both source paths before native profiler capture.
        foreach (var actor in actors) for (int call = 0; call < 8; call++)
        { consumed += Bits(anatomy.GetAnatomySnapshot(actor).PhysicalMobility); consumed += Bits(scalar.GetAnatomyCapacitySnapshot(actor).PhysicalMobility); }
        return () =>
        {
            foreach (var actor in actors)
                for (int order = 0; order < 2; order++)
                    if ((order == 0) == reverse) { using (after.Auto()) Sample(actor, true); }
                    else { using (before.Auto()) Sample(actor, false); }
            reverse = !reverse;
        };
        void Sample(CharacterActor actor, bool numeric)
        {
            for (int call = 0; call < 5; call++)
                consumed += Bits((numeric ? scalar.GetAnatomyCapacitySnapshot(actor) : anatomy.GetAnatomySnapshot(actor)).PhysicalMobility);
        }
        void Compare(AnatomyHealthSnapshot expected, AnatomyHealthSnapshot actual)
        {
            Check(expected.ProfileId == actual.ProfileId && actual.Nodes.Count == 0, "Anatomy scalar read exposed detached node rows.");
            foreach (var id in Ids) { Check(Bits(expected.Get(id)) == Bits(actual.Get(id)), "Anatomy scalar value differs: " + id); comparisons++; }
        }
    }

    internal static object VerifyAnatomyReductionCost(IObjectResolver services, IReadOnlyList<CharacterActor> actors)
    {
        var profiles = services.Resolve<IAnatomyProfileCatalog>();
        var runtime = services.Resolve<IAnatomyHealthRuntime>();
        var rules = new CharacterBodyHealthStateRules(profiles);
        var states = actors.Take(2).Select(actor => {
            var snapshot = runtime.GetAnatomySnapshot(actor);
            return new CharacterBodyHealthState { anatomyProfileId = snapshot.ProfileId,
                anatomyNodes = snapshot.Nodes.Select(rules.CloneAnatomyNode).ToList(), bloodLoss = 37f };
        }).ToArray();
        Check(states.Length == 2, "Anatomy timing requires two actual anatomy inputs.");
        int comparisons = 0;
        foreach (var state in states)
        {
            var expected = Before(state);
            var actual = rules.BuildAnatomyCapacitySnapshot(state);
            foreach (var id in Ids) { Check(Bits(expected.Get(id)) == Bits(actual.Get(id)), "Indexed anatomy baseline differs: " + id); comparisons++; }
        }
        for (int warm = 0; warm < 4; warm++) { Sample(false); Sample(true); }
        var pairs = new List<object>();
        for (int pair = 0; pair < 6; pair++)
        {
            double beforeMs, afterMs;
            if ((pair & 1) == 0) { beforeMs = Sample(false); afterMs = Sample(true); }
            else { afterMs = Sample(true); beforeMs = Sample(false); }
            pairs.Add(new { beforeMs, afterMs, calls = 32 * states.Length });
        }
        return new { passed = true, comparisons, pairs, allocationMeasured = false,
            scope = "Same detached actual anatomy nodes and fixed bloodLoss37. B508 indexed fourteen-function projection versus current one-pass projection, each includes current normalization and full constructor validation. No full class copy, no old linear-lookup baseline, no whole-FPS claim." };
        double Sample(bool current)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var state in states) for (int call = 0; call < 32; call++)
                consumed += Bits((current ? rules.BuildAnatomyCapacitySnapshot(state) : Before(state)).PhysicalMobility);
            return (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000d / System.Diagnostics.Stopwatch.Frequency;
        }
        AnatomyHealthSnapshot Before(CharacterBodyHealthState state)
        {
            var profile = rules.ResolveProfile(state.anatomyProfileId);
            rules.EnsureAnatomy(state, profile);
            var nodes = new Dictionary<string, AnatomyNodeHealthState>(state.anatomyNodes.Count, StringComparer.Ordinal);
            foreach (var node in state.anatomyNodes) nodes.Add(node.nodeId, node);
            return new AnatomyHealthSnapshot(profile.ProfileId, Array.Empty<AnatomyNodeHealthState>(),
                Reduce(nodes, profile, AnatomyFunction.MentalMaintenance),
                Reduce(nodes, profile, AnatomyFunction.VisualDiscernment),
                Reduce(nodes, profile, AnatomyFunction.AuditorySensing),
                Reduce(nodes, profile, AnatomyFunction.RespiratoryExchange),
                Reduce(nodes, profile, AnatomyFunction.PowerCirculation) * UnityEngine.Mathf.Lerp(1f, 0.2f, state.bloodLoss / 100f),
                Reduce(nodes, profile, AnatomyFunction.IntakeProcessing),
                Reduce(nodes, profile, AnatomyFunction.PurificationProcessing),
                Reduce(nodes, profile, AnatomyFunction.VitalityResponse),
                Reduce(nodes, profile, AnatomyFunction.PhysicalPower),
                Reduce(nodes, profile, AnatomyFunction.PrecisionManipulation),
                Reduce(nodes, profile, AnatomyFunction.PhysicalMobility),
                Reduce(nodes, profile, AnatomyFunction.Communication),
                Reduce(nodes, profile, AnatomyFunction.ArcaneConduction),
                Reduce(nodes, profile, AnatomyFunction.ImmuneDefense));
        }
        static float Reduce(Dictionary<string, AnatomyNodeHealthState> nodes, AnatomyProfileDefinition profile, AnatomyFunction function)
        {
            float total = 0f, weights = 0f;
            foreach (var definition in profile.Nodes)
            {
                if ((definition.ExpandedFunctions & function) == 0) continue;
                nodes.TryGetValue(definition.NodeId, out var node);
                float weight = UnityEngine.Mathf.Max(.01f, definition.CapacityWeight);
                total += (node?.FunctionalEfficiency ?? 0f) * weight;
                weights += weight;
            }
            return weights > 0f ? UnityEngine.Mathf.Max(0f, total / weights) : 1f;
        }
    }

    internal static JObject Controlled()
    {
        var nodes = new[] {
            new AnatomyNodeDefinition("qa:a", "A", "", default, (AnatomyFunction)(-1), 100f, 0f, false, true),
            new AnatomyNodeDefinition("qa:b", "B", "", default, AnatomyFunction.MentalMaintenance | AnatomyFunction.PowerCirculation, 100f, .75f, false, true),
            new AnatomyNodeDefinition("qa:c", "C", "", default, (AnatomyFunction)(-1), 100f, .3f, false, true) };
        var full = new AnatomyProfileDefinition("qa:full", "QA", "QA", Array.Empty<string>(), nodes);
        var empty = new AnatomyProfileDefinition("qa:empty", "QA", "QA", Array.Empty<string>(), Array.Empty<AnatomyNodeDefinition>());
        int comparisons = 0;
        foreach (var profile in new[] { full, empty })
        foreach (int state in new[] { 0, 1, 2 })
        {
            var health = nodes.ToDictionary(n => n.NodeId, n => new AnatomyNodeHealthState {
                nodeId = n.NodeId, maxHealth = 100, currentHealth = state == 0 ? 100 : 37,
                infection = state == 1 ? 40 : 0, rejectionBurden = state == 1 ? 25 : 0,
                installedPartEfficiency = state == 1 ? 1.4f : 1f, moduleBonus = state == 1 ? .2f : 0,
                missing = state == 2 });
            if (state == 1) health.Remove("qa:c");
            foreach (bool trace in new[] { false, true }) foreach (var id in Ids)
            {
                bool expected = OldBase(profile, health, id, trace, out float before, out var oldTrace);
                bool actual = CharacterPerformanceQuery.TryCalculateAnatomyBaseValue(profile, health, id, trace, out float after, out var newTrace);
                Check(expected == actual && Bits(before) == Bits(after)
                    && JToken.DeepEquals(JToken.FromObject(oldTrace ?? new()), JToken.FromObject(newTrace ?? new())), "Anatomy reduction differs.");
                comparisons++;
            }
        }
        var values = Ids.Select(id => new CharacterFunctionalCapacityValue(id, id != Ids[0], .7f, id == Ids[0] ? "qa:N/A" : "", null)).ToArray();
        var old = new OldSnapshot(values); var current = new CharacterFunctionalCapacitySnapshot(values);
        foreach (var id in Ids) Check(JToken.DeepEquals(JToken.FromObject(old.Values[id]), JToken.FromObject(current.Get(id))), "Snapshot value differs.");
        int failures = 0;
        foreach (var input in new IEnumerable<CharacterFunctionalCapacityValue>[] { null, Array.Empty<CharacterFunctionalCapacityValue>(), values.Skip(1), values.Concat(values.Take(1)) })
        {
            string before = Outcome(() => new OldSnapshot(input)), after = Outcome(() => new CharacterFunctionalCapacitySnapshot(input));
            Check(before.StartsWith("error:") && before == after, "Snapshot rejection differs."); failures++;
        }
        values[1] = new CharacterFunctionalCapacityValue(Ids[1], true, .2f, "", null);
        Check(Bits(current.Get(Ids[1]).Value) == Bits(.7f), "Snapshot retained mutable input array.");
        return new JObject { ["status"] = "PASS_CAPACITY_MATERIALIZATION_CONTROLLED", ["anatomy_comparisons"] = comparisons,
            ["snapshot_values"] = Ids.Length, ["snapshot_failure_cases"] = failures, ["detached_input"] = true };
    }

    internal static JObject Actual(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        var results = new JArray();
        foreach (var actor in actors.Take(2))
            results.Add(CharacterCapacityBatchProjectionVerifier.Verify(actor, container.Resolve<IAnatomyHealthRuntime>(),
                container.Resolve<IAnatomyProfileCatalog>(), container.Resolve<CharacterDerivedStatsSnapshotProjector>(),
                container.Resolve<ICharacterPerformanceQuery>(), container.Resolve<IHeritableTraitEffectQuery>()));
        return new JObject { ["status"] = "PASS_ACTUAL_CAPACITY_MATERIALIZATION", ["actors"] = results };
    }

    internal static Action CreateRawProbe(IObjectResolver container, CharacterActor actor)
    {
        var anatomy = container.Resolve<IAnatomyHealthRuntime>().GetAnatomySnapshot(actor);
        Check(container.Resolve<IAnatomyProfileCatalog>().TryGet(anatomy.ProfileId, out var profile), "Missing benchmark profile.");
        var health = anatomy.Nodes.Where(n => n != null && !string.IsNullOrWhiteSpace(n.nodeId)).ToDictionary(n => n.nodeId, StringComparer.Ordinal);
        var values = container.Resolve<ICharacterPerformanceQuery>().GetFunctionalCapacities(actor).Values.ToArray();
        var markers = MarkerNames.Select(n => new ProfilerMarker(n)).ToArray(); bool reverse = false;
        return () => {
            for (int group = 0; group < 3; group++)
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            reverse = !reverse;
        };
        void Run(int group, bool old)
        {
            using (markers[group * 2 + (old ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++)
            {
                if (group == 2)
                {
                    if (old) consumed += Bits(new OldSnapshot(values).Values[Ids[0]].Value);
                    else consumed += Bits(new CharacterFunctionalCapacitySnapshot(values).Get(Ids[0]).Value);
                    continue;
                }
                if (old) foreach (var id in Enum.GetValues(typeof(CharacterFunctionalCapacityId)).Cast<CharacterFunctionalCapacityId>()) Reduce(id, true);
                else foreach (var id in Ids) Reduce(id, false);
                void Reduce(CharacterFunctionalCapacityId id, bool original)
                {
                    float value; List<CharacterPerformanceContributionTrace> trace;
                    bool found = original ? OldBase(profile, health, id, group == 1, out value, out trace)
                        : CharacterPerformanceQuery.TryCalculateAnatomyBaseValue(profile, health, id, group == 1, out value, out trace);
                    consumed += Bits(value) + (found ? 1 : 0) + (trace?.Count ?? 0);
                }
            }
        }
    }

    // Original local producer-filter/reduction kernel; effects and whole-query work are excluded.
    private static bool OldBase(AnatomyProfileDefinition profile, IReadOnlyDictionary<string, AnatomyNodeHealthState> health,
        CharacterFunctionalCapacityId id, bool includeTrace, out float value, out List<CharacterPerformanceContributionTrace> trace)
    {
        var function = Function(id); var producers = profile.Nodes.Where(n => (n.ExpandedFunctions & function) != 0).ToArray();
        trace = includeTrace && producers.Length != 0 ? new() : null;
        float weighted = 0, total = 0;
        foreach (var producer in producers)
        {
            float weight = Math.Max(.01f, producer.CapacityWeight);
            float efficiency = health.TryGetValue(producer.NodeId, out var node) ? node.FunctionalEfficiency : 0f;
            weighted += efficiency * weight; total += weight;
            trace?.Add(new CharacterPerformanceContributionTrace { SourceKind = "anatomy-node", SourceId = producer.NodeId,
                TargetId = CharacterFunctionalCapacityIds.GetStableId(id), AuthoredValue = weight, AppliedValue = efficiency * weight,
                Detail = $"{producer.DisplayName}: efficiency {efficiency:0.###} × weight {weight:0.###}" });
        }
        value = total > 0 ? weighted / total : 0; return producers.Length != 0;
    }
    private sealed class OldSnapshot
    {
        internal readonly Dictionary<CharacterFunctionalCapacityId, CharacterFunctionalCapacityValue> Values;
        internal OldSnapshot(IEnumerable<CharacterFunctionalCapacityValue> values)
        {
            var authored = (values ?? throw new ArgumentNullException(nameof(values))).ToArray();
            Values = authored.ToDictionary(v => v.CapacityId);
            var missing = Enum.GetValues(typeof(CharacterFunctionalCapacityId)).Cast<CharacterFunctionalCapacityId>().Where(id => !Values.ContainsKey(id)).ToArray();
            if (missing.Length > 0) throw new InvalidOperationException("Functional capacity snapshot is incomplete: " + string.Join(", ", missing.Select(CharacterFunctionalCapacityIds.GetStableId)));
        }
    }
    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    private static string Outcome(Action action) { try { action(); return "value"; } catch (Exception e) { return "error:" + e.GetType().Name + "|" + e.Message; } }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
