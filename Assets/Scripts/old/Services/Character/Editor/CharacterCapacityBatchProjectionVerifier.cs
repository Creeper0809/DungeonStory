#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using DiagnosticsProcess = System.Diagnostics.Process;
using DiagnosticsStopwatch = System.Diagnostics.Stopwatch;

public static class CharacterCapacityBatchProjectionVerifier
{
    internal const string SingleBeforeName = "Audit.SingleEvaluation.Before";
    internal const string SingleAfterName = "Audit.SingleEvaluation.After";
    private static readonly ProfilerMarker SingleBefore = new(ProfilerCategory.Scripts, SingleBeforeName);
    private static readonly ProfilerMarker SingleAfter = new(ProfilerCategory.Scripts, SingleAfterName);

    // Reconnect the pre-optimization single-query flow to its unchanged capacity
    // builder and resolver. Delegate setup is outside the measured scopes.
    private static Func<CharacterActor, string, CharacterPerformanceEvaluationContext, CharacterPerformanceSnapshot>
        OriginalSingle(CharacterPerformanceQuery query, out CharacterPerformanceFormulaCatalog catalog)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        catalog = (CharacterPerformanceFormulaCatalog)typeof(CharacterPerformanceQuery)
            .GetField("formulas", flags).GetValue(query);
        MethodInfo method = typeof(CharacterPerformanceQuery).GetMethod("EvaluateResolved", flags);
        var actor = Expression.Parameter(typeof(CharacterActor));
        var formula = Expression.Parameter(typeof(CharacterPerformanceFormulaDefinitionSO));
        var context = Expression.Parameter(typeof(CharacterPerformanceEvaluationContext));
        var capacities = Expression.Parameter(typeof(CharacterFunctionalCapacitySnapshot));
        var resolve = Expression.Lambda<Func<CharacterActor, CharacterPerformanceFormulaDefinitionSO,
            CharacterPerformanceEvaluationContext, CharacterFunctionalCapacitySnapshot, CharacterPerformanceSnapshot>>(
            Expression.Call(Expression.Constant(query), method, actor, formula, context, capacities,
                Expression.Constant(null, method.GetParameters()[4].ParameterType), Expression.Constant(false)),
            actor, formula, context, capacities).Compile();
        CharacterPerformanceFormulaCatalog capturedCatalog = catalog;
        return (currentActor, formulaId, currentContext) =>
        {
            if (currentActor == null) throw new ArgumentNullException("actor");
            currentContext ??= new CharacterPerformanceEvaluationContext();
            float contextFactor = currentContext.ContextFactor;
            if (float.IsNaN(contextFactor) || float.IsInfinity(contextFactor) || contextFactor < 0f)
                throw new ArgumentOutOfRangeException(nameof(contextFactor));
            CharacterPerformanceFormulaDefinitionSO selected = capturedCatalog.Require(formulaId);
            CharacterFunctionalCapacitySnapshot snapshot = query.GetFunctionalCapacities(currentActor);
            return resolve(currentActor, selected, currentContext, snapshot);
        };
    }

    private static string SingleFingerprint(CharacterPerformanceSnapshot value)
    {
        var bits = new List<int> { BitConverter.SingleToInt32Bits(value.BaseValue),
            BitConverter.SingleToInt32Bits(value.FunctionalCapacityFactor), BitConverter.SingleToInt32Bits(value.ProficiencyFactor),
            BitConverter.SingleToInt32Bits(value.GameplayEffectFactor), BitConverter.SingleToInt32Bits(value.ContextFactor),
            BitConverter.SingleToInt32Bits(value.Value), BitConverter.SingleToInt32Bits(value.WeightedCapacityValue),
            BitConverter.SingleToInt32Bits(value.BottleneckCap) };
        if (value.Failure != null)
        {
            bits.Add(BitConverter.SingleToInt32Bits(value.Failure.CurrentValue));
            bits.Add(BitConverter.SingleToInt32Bits(value.Failure.RequiredValue));
        }
        foreach (CharacterPerformanceContributionTrace trace in value.Contributions)
        {
            bits.Add(BitConverter.SingleToInt32Bits(trace.AuthoredValue));
            bits.Add(BitConverter.SingleToInt32Bits(trace.AppliedValue));
        }
        return JObject.FromObject(value).ToString(Newtonsoft.Json.Formatting.None) + "|" + string.Join(",", bits);
    }

    private static string SingleOutcome(Func<CharacterActor, string, CharacterPerformanceEvaluationContext,
        CharacterPerformanceSnapshot> evaluate, CharacterActor actor, string id, CharacterPerformanceEvaluationContext context)
    {
        try { return "value:" + SingleFingerprint(evaluate(actor, id, context)); }
        catch (Exception error)
        { return "error:" + error.GetType().FullName + "|" + (error as ArgumentException)?.ParamName + "|" + error.Message; }
    }

    public static string VerifySingleEvaluationReadReuse(CharacterActor actor, ICharacterPerformanceQuery performance)
    {
        var query = (CharacterPerformanceQuery)performance;
        var original = OriginalSingle(query, out var catalog);
        Func<CharacterActor, string, CharacterPerformanceEvaluationContext, CharacterPerformanceSnapshot> current = query.Evaluate;
        int compared = 0;
        foreach (var formula in catalog.All)
            foreach (float factor in new[] { 0f, 0.5f, 1f, 2f })
            {
                var context = new CharacterPerformanceEvaluationContext { ContextFactor = factor };
                if (SingleOutcome(original, actor, formula.FormulaId, context)
                    != SingleOutcome(current, actor, formula.FormulaId, context))
                    throw new InvalidOperationException("Single-evaluation result/trace/float bits differ: " + formula.FormulaId);
                compared++;
            }
        int failed = 0;
        foreach (var currentActor in new[] { actor, null })
            foreach (string id in new[] { (string)null, "qa:unknown-single-evaluation" })
                foreach (float factor in new[] { -1f, float.NaN, float.PositiveInfinity, 1f })
                {
                    var context = new CharacterPerformanceEvaluationContext { ContextFactor = factor };
                    string expected = SingleOutcome(original, currentActor, id, context);
                    if (!expected.StartsWith("error:", StringComparison.Ordinal)
                        || expected != SingleOutcome(current, currentActor, id, context))
                        throw new InvalidOperationException("Single-evaluation rejection order changed.");
                    failed++;
                }
        string probeId = catalog.All.First(value => !string.IsNullOrWhiteSpace(value.GameplayEffectTargetId)
            && original(actor, value.FormulaId, null).IsApplicable).FormulaId;
        string frozen = SingleFingerprint(original(actor, probeId, null));
        CharacterPerformanceSnapshot first = current(actor, probeId, null);
        CharacterPerformanceSnapshot second = current(actor, probeId, null);
        if (first.Contributions.Count == 0 || second.Contributions.Count == 0)
            throw new InvalidOperationException("Single-evaluation fixture has no trace to test isolation.");
        first.Contributions[0].Detail = "qa:detached-single-trace";
        first.Contributions[0].AppliedValue = -173f;
        if (SingleFingerprint(second) != frozen || SingleFingerprint(current(actor, probeId, null)) != frozen)
            throw new InvalidOperationException("Single-evaluation traces share mutable state across queries.");
        IReadOnlyList<CharacterPerformanceSnapshot> many = query.EvaluateMany(actor, new[] { probeId, probeId });
        if (SingleFingerprint(many[0]) != frozen || SingleFingerprint(many[1]) != frozen)
            throw new InvalidOperationException("Batch evaluation changed while sharing single-query sources.");
        many[0].Contributions[0].Detail = "qa:detached-batch-trace";
        many[0].Contributions[0].AppliedValue = -174f;
        if (SingleFingerprint(many[1]) != frozen || SingleFingerprint(current(actor, probeId, null)) != frozen)
            throw new InvalidOperationException("Batch evaluation lost per-result trace ownership.");
        return $"SINGLE_EVALUATION_READ_REUSE=PASS\ncomparisons={compared};rejections={failed};all authored formulas;float bits;trace order;external mutation isolation\nprobe_formula={probeId}\n";
    }

    internal static Action CreateSingleEvaluationRawProbe(CharacterActor actor, ICharacterPerformanceQuery performance)
    {
        var query = (CharacterPerformanceQuery)performance;
        var original = OriginalSingle(query, out var catalog);
        string id = catalog.All.First(value => !string.IsNullOrWhiteSpace(value.GameplayEffectTargetId)
            && original(actor, value.FormulaId, null).IsApplicable).FormulaId;
        bool reverse = false;
        return () =>
        {
            CharacterPerformanceSnapshot before = null, after = null;
            for (int turn = 0; turn < 2; turn++)
            {
                bool useCurrent = (turn == 0) == reverse;
                if (useCurrent) { using (SingleAfter.Auto()) after = query.Evaluate(actor, id, (CharacterPerformanceEvaluationContext)null); }
                else { using (SingleBefore.Auto()) before = original(actor, id, null); }
            }
            reverse = !reverse;
            if (before.IsApplicable != after.IsApplicable
                || BitConverter.SingleToInt32Bits(before.Value) != BitConverter.SingleToInt32Bits(after.Value))
                throw new InvalidOperationException("Paired single-evaluation raw probe changed its result.");
        };
    }

    public static string VerifyContributionSnapshotReuse(CharacterActor actor,
        CharacterDerivedStatsSnapshotProjector effects, ICharacterPerformanceQuery performance)
    {
        var first = performance.GetFunctionalCapacities(actor);
        var second = performance.GetFunctionalCapacities(actor);
        var ids = Enum.GetValues(typeof(CharacterFunctionalCapacityId)).Cast<CharacterFunctionalCapacityId>().ToArray();
        var seen = new HashSet<CharacterPerformanceContributionTrace>();
        var secondTraces = new HashSet<CharacterPerformanceContributionTrace>(second.Values.SelectMany(value => value.Contributions));
        int compared = 0;
        foreach (var id in ids)
        {
            compared += CompareCapacity(first.Get(id), second.Get(id));
            foreach (var trace in first.Get(id).Contributions)
                if (!seen.Add(trace) || secondTraces.Contains(trace))
                    throw new InvalidOperationException("Capacity traces share mutable objects across rows/queries.");
        }
        if (seen.Count == 0) throw new InvalidOperationException("Capacity fixture contains no observable traces.");
        var edited = seen.First();
        edited.Detail = "qa:external trace mutation";
        edited.AuthoredValue = -123f;
        var fresh = performance.GetFunctionalCapacities(actor);
        foreach (var id in ids) CompareCapacity(second.Get(id), fresh.Get(id));
        bool nullRejected = false;
        try { performance.GetFunctionalCapacities(null); }
        catch (ArgumentNullException error) { nullRejected = error.ParamName == "actor"; }
        if (!nullRejected) throw new InvalidOperationException("Capacity null actor did not retain its failure contract.");

        var baseValues = second.Values.Where(value => value.IsApplicable)
            .ToDictionary(value => value.StableId, value => value.Value, StringComparer.Ordinal);
        var projection = effects.Project(actor, baseValues);
        string[] targets = baseValues.Keys.ToArray();
        long Run(bool shared)
        {
            long checksum = 17;
            for (int query = 0; query < 50; ++query)
            {
                IReadOnlyList<GameplayEffectContribution> detached = null;
                foreach (string target in targets)
                {
                    var rows = shared ? (detached ??= projection.Contributions) : projection.Contributions;
                    foreach (var contribution in rows)
                        if (string.Equals(contribution.Definition?.TargetId, target, StringComparison.Ordinal))
                        {
                            checksum = unchecked(checksum * 31 + BitConverter.SingleToInt32Bits(contribution.AuthoredValue));
                            checksum = unchecked(checksum * 31 + BitConverter.SingleToInt32Bits(contribution.AppliedValue));
                        }
                }
            }
            return checksum;
        }
        long expected = Run(false);
        if (Run(true) != expected) throw new InvalidOperationException("Contribution getter/filter checksum differs.");
        var text = new System.Text.StringBuilder($"CAPACITY_CONTRIBUTION_REUSE=PASS\nactor={actor.Identity?.PersistentId}; trace_rows_compared={compared}; independent_row/query objects; external mutation isolation; null actor\n");
        text.AppendLine($"measurement=public detached contribution getter/filter only; queries_per_method=50; targets={targets.Length}; contribution_count={projection.Contributions.Count}; excludes source collection, trace construction and whole game FPS; no allocation bytes");
        for (int sample = 0; sample < 8; ++sample)
        {
            var times = new double[2];
            for (int order = 0; order < 2; ++order)
            {
                int mode = (sample + order) % 2;
                var watch = DiagnosticsStopwatch.StartNew();
                if (Run(mode == 1) != expected) throw new InvalidOperationException("Measured contribution checksum changed.");
                watch.Stop(); times[mode] = watch.Elapsed.TotalMilliseconds;
            }
            text.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "sample={0};repeated_ms={1:R};shared_ms={2:R};checksum={3}", sample, times[0], times[1], expected));
        }
        return text.ToString();
    }

    public static JObject Verify(
        CharacterActor actor,
        IAnatomyHealthRuntime anatomy,
        IAnatomyProfileCatalog profiles,
        CharacterDerivedStatsSnapshotProjector effects,
        ICharacterPerformanceQuery performance,
        IHeritableTraitEffectQuery heritableTraits)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        if (anatomy == null) throw new ArgumentNullException(nameof(anatomy));
        if (profiles == null) throw new ArgumentNullException(nameof(profiles));
        if (effects == null) throw new ArgumentNullException(nameof(effects));
        if (performance == null) throw new ArgumentNullException(nameof(performance));
        if (heritableTraits == null) throw new ArgumentNullException(nameof(heritableTraits));

        using DiagnosticsProcess process = DiagnosticsProcess.GetCurrentProcess();
        Measurement reference = Measure(
            process,
            () => BuildSingleTargetReference(actor, anatomy, profiles, effects, heritableTraits));
        Measurement production = Measure(
            process,
            () => performance.GetFunctionalCapacities(actor));

        JArray capacities = new JArray();
        int checkedTraceCount = 0;
        foreach (CharacterFunctionalCapacityId capacityId in Enum
                     .GetValues(typeof(CharacterFunctionalCapacityId))
                     .Cast<CharacterFunctionalCapacityId>())
        {
            CharacterFunctionalCapacityValue expected =
                reference.Snapshot.Get(capacityId);
            CharacterFunctionalCapacityValue actual =
                production.Snapshot.Get(capacityId);
            checkedTraceCount += CompareCapacity(expected, actual);
            capacities.Add(new JObject
            {
                ["capacityId"] = expected.StableId,
                ["isApplicable"] = expected.IsApplicable,
                ["value"] = expected.Value,
                ["nonApplicableReason"] = expected.NonApplicableReason,
                ["traceCount"] = expected.Contributions.Count
            });
        }

        return new JObject
        {
            ["passed"] = true,
            ["actorId"] = actor.Identity?.PersistentId ?? string.Empty,
            ["caps"] = capacities,
            ["checks"] = new JObject
            {
                ["capacityCount"] = capacities.Count,
                ["traceCount"] = checkedTraceCount,
                ["valuesExact"] = true,
                ["applicabilityExact"] = true,
                ["nonApplicableReasonsOrdinalExact"] = true,
                ["traceFieldsAndOrderExact"] = true,
                ["performanceThresholdApplied"] = false
            },
            ["elapsed"] = new JObject
            {
                ["reference"] = reference.ToJson(),
                ["production"] = production.ToJson(),
                ["cpuScope"] = "process-total-delta",
                ["timingsArePassCriteria"] = false
            },
            ["fullAuditClosure"] = false,
            ["humanApprovalClaimed"] = false,
            ["trainingEligible"] = false
        };
    }

    private static CharacterFunctionalCapacitySnapshot BuildSingleTargetReference(
        CharacterActor actor,
        IAnatomyHealthRuntime anatomy,
        IAnatomyProfileCatalog profiles,
        CharacterDerivedStatsSnapshotProjector effects,
        IHeritableTraitEffectQuery heritableTraits)
    {
        AnatomyHealthSnapshot anatomySnapshot = anatomy.GetAnatomySnapshot(actor);
        if (!profiles.TryGet(
                anatomySnapshot.ProfileId,
                out AnatomyProfileDefinition profile))
        {
            throw new InvalidOperationException(
                $"Anatomy profile '{anatomySnapshot.ProfileId}' is not available for character "
                + $"'{actor.Identity?.PersistentId}'.");
        }

        Dictionary<string, AnatomyNodeHealthState> nodeStates = anatomySnapshot.Nodes
            .Where(value => value != null && !string.IsNullOrWhiteSpace(value.nodeId))
            .ToDictionary(value => value.nodeId, StringComparer.Ordinal);
        List<CharacterFunctionalCapacityValue> values = new();
        foreach (CharacterFunctionalCapacityId capacityId in Enum
                     .GetValues(typeof(CharacterFunctionalCapacityId))
                     .Cast<CharacterFunctionalCapacityId>())
        {
            AnatomyFunction function = ToAnatomyFunction(capacityId);
            AnatomyNodeDefinition[] producers = profile.Nodes
                .Where(value => (value.ExpandedFunctions & function) != 0)
                .ToArray();
            if (producers.Length == 0)
            {
                if (capacityId == CharacterFunctionalCapacityId.ArcaneConduction)
                {
                    throw new InvalidOperationException(
                        $"Anatomy profile '{profile.ProfileId}' has no arcane-conduction producer. "
                        + "Arcane conduction must be numeric for every species.");
                }
                if (!profile.TryGetNotApplicableReason(capacityId, out string reason))
                {
                    throw new InvalidOperationException(
                        $"Anatomy profile '{profile.ProfileId}' has neither a producer nor "
                        + $"an explicit N/A reason for {CharacterFunctionalCapacityIds.GetStableId(capacityId)}.");
                }
                values.Add(new CharacterFunctionalCapacityValue(
                    capacityId,
                    false,
                    0f,
                    reason,
                    Array.Empty<CharacterPerformanceContributionTrace>()));
                continue;
            }

            float weightedTotal = 0f;
            float totalWeight = 0f;
            List<CharacterPerformanceContributionTrace> trace = new();
            foreach (AnatomyNodeDefinition producer in producers)
            {
                float weight = Math.Max(0.01f, producer.CapacityWeight);
                float efficiency = nodeStates.TryGetValue(
                        producer.NodeId,
                        out AnatomyNodeHealthState node)
                    ? node.FunctionalEfficiency
                    : 0f;
                weightedTotal += efficiency * weight;
                totalWeight += weight;
                trace.Add(new CharacterPerformanceContributionTrace
                {
                    SourceKind = "anatomy-node",
                    SourceId = producer.NodeId,
                    TargetId = CharacterFunctionalCapacityIds.GetStableId(capacityId),
                    AuthoredValue = weight,
                    AppliedValue = efficiency * weight,
                    Detail = $"{producer.DisplayName}: efficiency {efficiency:0.###} × weight {weight:0.###}"
                });
            }
            float value = totalWeight > 0f ? weightedTotal / totalWeight : 0f;
            if (capacityId == CharacterFunctionalCapacityId.PowerCirculation)
            {
                value = anatomySnapshot.PowerCirculation;
                trace.Add(new CharacterPerformanceContributionTrace
                {
                    SourceKind = "health-state",
                    SourceId = "blood-loss",
                    TargetId = CharacterFunctionalCapacityIds.PowerCirculation,
                    AuthoredValue = 1f,
                    AppliedValue = value,
                    Detail = "Power circulation includes current blood-loss pressure."
                });
            }
            string targetId = CharacterFunctionalCapacityIds.GetStableId(capacityId);
            GameplayEffectProjectionResult projection = effects.ProjectValue(
                actor,
                targetId,
                value);
            value = projection.Value;
            string hereditaryCapacity = capacityId switch
            {
                CharacterFunctionalCapacityId.PhysicalPower => "joints",
                CharacterFunctionalCapacityId.PrecisionManipulation => "dexterity",
                CharacterFunctionalCapacityId.PhysicalMobility => "mobility",
                _ => null
            };
            if (hereditaryCapacity != null)
            {
                float multiplier = CharacterPersistentIdentity.TryGet(actor, out var id)
                    ? heritableTraits.GetMultiplier(id, HeritableTraitConsequenceKind.AnatomyCapacity,
                        hereditaryCapacity) : 1f;
                value *= multiplier;
                trace.Add(new CharacterPerformanceContributionTrace
                {
                    SourceKind = "heritable-trait", SourceId = hereditaryCapacity,
                    TargetId = targetId, AuthoredValue = multiplier, AppliedValue = multiplier,
                    Detail = "expressed hereditary capacity; capped modifier"
                });
            }
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
            {
                throw new InvalidOperationException(
                    $"Capacity projection '{targetId}' produced invalid value {value} "
                    + $"for character '{actor.Identity?.PersistentId}'.");
            }
            trace.AddRange(projection.Contributions.Select(contribution =>
                new CharacterPerformanceContributionTrace
                {
                    SourceKind = contribution.Source.Kind.ToString(),
                    SourceId = contribution.Source.SourceId,
                    TargetId = targetId,
                    AuthoredValue = contribution.AuthoredValue,
                    AppliedValue = contribution.AppliedValue,
                    Detail = contribution.Suppressed
                        ? $"suppressed: {contribution.SuppressionReason}"
                        : contribution.EffectId
                }));
            values.Add(new CharacterFunctionalCapacityValue(
                capacityId,
                true,
                value,
                string.Empty,
                trace));
        }
        return new CharacterFunctionalCapacitySnapshot(values);
    }

    private static int CompareCapacity(
        CharacterFunctionalCapacityValue expected,
        CharacterFunctionalCapacityValue actual)
    {
        string capacityId = expected.StableId;
        RequireEqual(
            expected.CapacityId == actual.CapacityId,
            capacityId,
            "capacity-id",
            expected.CapacityId.ToString(),
            actual.CapacityId.ToString());
        RequireEqual(
            expected.IsApplicable == actual.IsApplicable,
            capacityId,
            "is-applicable",
            expected.IsApplicable.ToString(),
            actual.IsApplicable.ToString());
        RequireEqual(
            expected.Value.Equals(actual.Value),
            capacityId,
            "value",
            FormatFloat(expected.Value),
            FormatFloat(actual.Value));
        RequireEqual(
            string.Equals(
                expected.NonApplicableReason,
                actual.NonApplicableReason,
                StringComparison.Ordinal),
            capacityId,
            "non-applicable-reason",
            expected.NonApplicableReason,
            actual.NonApplicableReason);
        RequireEqual(
            expected.Contributions.Count == actual.Contributions.Count,
            capacityId,
            "trace-count",
            expected.Contributions.Count.ToString(CultureInfo.InvariantCulture),
            actual.Contributions.Count.ToString(CultureInfo.InvariantCulture));

        for (int index = 0; index < expected.Contributions.Count; index++)
        {
            CompareTrace(
                capacityId,
                index,
                expected.Contributions[index],
                actual.Contributions[index]);
        }
        return expected.Contributions.Count;
    }

    private static void CompareTrace(
        string capacityId,
        int index,
        CharacterPerformanceContributionTrace expected,
        CharacterPerformanceContributionTrace actual)
    {
        if (actual == null)
        {
            throw new InvalidOperationException(
                $"Capacity batch projection mismatch: capacity={capacityId}; "
                + $"traceIndex={index}; field=trace; expected={DescribeTrace(expected)}; actual=<null>.");
        }
        if (expected == null)
        {
            throw new InvalidOperationException(
                $"Capacity batch projection reference is invalid: capacity={capacityId}; "
                + $"traceIndex={index}; expected=<null>; actual={DescribeTrace(actual)}.");
        }

        RequireTraceString(capacityId, index, "source-kind", expected.SourceKind, actual.SourceKind);
        RequireTraceString(capacityId, index, "source-id", expected.SourceId, actual.SourceId);
        RequireTraceString(capacityId, index, "target-id", expected.TargetId, actual.TargetId);
        RequireTraceFloat(
            capacityId,
            index,
            "authored-value",
            expected.AuthoredValue,
            actual.AuthoredValue);
        RequireTraceFloat(
            capacityId,
            index,
            "applied-value",
            expected.AppliedValue,
            actual.AppliedValue);
        RequireTraceString(capacityId, index, "detail", expected.Detail, actual.Detail);
    }

    private static void RequireTraceString(
        string capacityId,
        int index,
        string field,
        string expected,
        string actual)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            throw TraceMismatch(capacityId, index, field, expected, actual);
        }
    }

    private static void RequireTraceFloat(
        string capacityId,
        int index,
        string field,
        float expected,
        float actual)
    {
        if (!expected.Equals(actual))
        {
            throw TraceMismatch(
                capacityId,
                index,
                field,
                FormatFloat(expected),
                FormatFloat(actual));
        }
    }

    private static InvalidOperationException TraceMismatch(
        string capacityId,
        int index,
        string field,
        string expected,
        string actual) => new InvalidOperationException(
        $"Capacity batch projection mismatch: capacity={capacityId}; "
        + $"traceIndex={index}; field={field}; expected={expected ?? "<null>"}; "
        + $"actual={actual ?? "<null>"}.");

    private static void RequireEqual(
        bool condition,
        string capacityId,
        string field,
        string expected,
        string actual)
    {
        if (!condition)
        {
            throw new InvalidOperationException(
                $"Capacity batch projection mismatch: capacity={capacityId}; "
                + $"field={field}; expected={expected ?? "<null>"}; "
                + $"actual={actual ?? "<null>"}.");
        }
    }

    private static string DescribeTrace(
        CharacterPerformanceContributionTrace trace) => trace == null
        ? "<null>"
        : $"{trace.SourceKind}|{trace.SourceId}|{trace.TargetId}|"
          + $"{FormatFloat(trace.AuthoredValue)}|{FormatFloat(trace.AppliedValue)}|"
          + trace.Detail;

    private static string FormatFloat(float value) =>
        value.ToString("R", CultureInfo.InvariantCulture)
        + $"/0x{BitConverter.SingleToInt32Bits(value):X8}";

    private static Measurement Measure(
        DiagnosticsProcess process,
        Func<CharacterFunctionalCapacitySnapshot> capture)
    {
        TimeSpan cpuAtStart = process.TotalProcessorTime;
        long wallAtStart = DiagnosticsStopwatch.GetTimestamp();
        CharacterFunctionalCapacitySnapshot snapshot = capture();
        long wallAtEnd = DiagnosticsStopwatch.GetTimestamp();
        TimeSpan cpuAtEnd = process.TotalProcessorTime;
        return new Measurement(
            snapshot,
            (wallAtEnd - wallAtStart)
            * 1000.0
            / DiagnosticsStopwatch.Frequency,
            (cpuAtEnd - cpuAtStart).TotalMilliseconds,
            -1L);
    }

    private static AnatomyFunction ToAnatomyFunction(
        CharacterFunctionalCapacityId capacityId) => capacityId switch
    {
        CharacterFunctionalCapacityId.MentalMaintenance => AnatomyFunction.MentalMaintenance,
        CharacterFunctionalCapacityId.VisualDiscernment => AnatomyFunction.VisualDiscernment,
        CharacterFunctionalCapacityId.AuditorySensing => AnatomyFunction.AuditorySensing,
        CharacterFunctionalCapacityId.RespiratoryExchange => AnatomyFunction.RespiratoryExchange,
        CharacterFunctionalCapacityId.PowerCirculation => AnatomyFunction.PowerCirculation,
        CharacterFunctionalCapacityId.IntakeProcessing => AnatomyFunction.IntakeProcessing,
        CharacterFunctionalCapacityId.PurificationProcessing => AnatomyFunction.PurificationProcessing,
        CharacterFunctionalCapacityId.VitalityResponse => AnatomyFunction.VitalityResponse,
        CharacterFunctionalCapacityId.PhysicalPower => AnatomyFunction.PhysicalPower,
        CharacterFunctionalCapacityId.PrecisionManipulation => AnatomyFunction.PrecisionManipulation,
        CharacterFunctionalCapacityId.PhysicalMobility => AnatomyFunction.PhysicalMobility,
        CharacterFunctionalCapacityId.Communication => AnatomyFunction.Communication,
        CharacterFunctionalCapacityId.ArcaneConduction => AnatomyFunction.ArcaneConduction,
        CharacterFunctionalCapacityId.ImmuneDefense => AnatomyFunction.ImmuneDefense,
        _ => throw new ArgumentOutOfRangeException(nameof(capacityId), capacityId, null)
    };

    private readonly struct Measurement
    {
        public Measurement(
            CharacterFunctionalCapacitySnapshot snapshot,
            double wallMilliseconds,
            double processCpuMilliseconds,
            long allocatedBytes)
        {
            Snapshot = snapshot;
            WallMilliseconds = wallMilliseconds;
            ProcessCpuMilliseconds = processCpuMilliseconds;
            AllocatedBytes = allocatedBytes;
        }

        public CharacterFunctionalCapacitySnapshot Snapshot { get; }
        public double WallMilliseconds { get; }
        public double ProcessCpuMilliseconds { get; }
        public long AllocatedBytes { get; }

        public JObject ToJson() => new JObject
        {
            ["wallMilliseconds"] = WallMilliseconds,
            ["processCpuMilliseconds"] = ProcessCpuMilliseconds,
            ["allocatedBytes"] = AllocatedBytes,
            ["allocationMeasured"] = false
        };
    }
}
#endif
