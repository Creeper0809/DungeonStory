#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using VContainer;

internal static class MovementCapacityReuseVerifier
{
    private static readonly ProfilerMarker NumericBeforeMarker = new("Audit.NumericBatch.BeforeB524");
    private static readonly Func<float, int, GameplayEffectContribution, List<GameplayEffectContribution>, float>
        PreviousCompleteProjection = (Func<float, int, GameplayEffectContribution, List<GameplayEffectContribution>, float>)
            typeof(CharacterGameplayEffectProjector).GetMethod("CompleteProjection", BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Func<float, int, GameplayEffectContribution, List<GameplayEffectContribution>, float>));

    private static Dictionary<string, float> PreviousNumericValues(
        IReadOnlyDictionary<string, float> baseValues,
        IReadOnlyList<IGameplayEffectSource> sources, GameplayEffectContext context = null)
    {
        using var sample = NumericBeforeMarker.Auto();
        if (baseValues == null) throw new ArgumentNullException(nameof(baseValues));
        var targets = new Dictionary<string, PreviousNumericTargetProjection>(StringComparer.Ordinal);
        foreach (var pair in baseValues)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
                throw new ArgumentException("Gameplay effect target id is required.", nameof(baseValues));
            if (float.IsNaN(pair.Value) || float.IsInfinity(pair.Value))
                throw new ArgumentOutOfRangeException(nameof(baseValues));
            targets.TryAdd(pair.Key.Trim(), null);
        }
        GameplayEffectContext requiredContext = context ?? new GameplayEffectContext();
        foreach (var source in sources ?? Array.Empty<IGameplayEffectSource>())
        {
            if (source == null) continue;
            GameplayEffectSourceRef sourceRef = source.SourceRef;
            foreach (var binding in source.Effects ?? Array.Empty<GameplayEffectBinding>())
            {
                string target = binding?.definition?.TargetId;
                if (target == null || !targets.TryGetValue(target, out var projection)
                    || !binding.IsValidFor(sourceRef, out _)
                    || !requiredContext.IsActive(binding.condition)) continue;
                if (projection == null) targets[target] = projection = new();
                string bindingId = binding.bindingId?.Trim() ?? string.Empty;
                if (!projection.SeenBindings.Add($"{sourceRef.Kind}:{sourceRef.SourceId}:{bindingId}")) continue;
                var contribution = new GameplayEffectContribution
                {
                    EffectId = binding.definition.EffectId, Source = sourceRef, BindingId = bindingId,
                    AuthoredValue = binding.value, Definition = binding.definition,
                    Suppressed = false, SuppressionReason = string.Empty
                };
                if (projection.ActiveCount == 0) projection.Single = contribution;
                else (projection.Contributions ??= new() { projection.Single }).Add(contribution);
                projection.ActiveCount = Math.Min(2, projection.ActiveCount + 1);
            }
        }
        var values = new Dictionary<string, float>(baseValues.Count, StringComparer.Ordinal);
        foreach (var pair in baseValues)
        {
            string target = pair.Key.Trim();
            PreviousNumericTargetProjection projection = targets[target];
            values.Add(pair.Key, PreviousCompleteProjection(pair.Value, projection?.ActiveCount ?? 0,
                projection?.Single, projection?.Contributions));
        }
        return values;
    }

    private sealed class PreviousNumericTargetProjection
    {
        internal readonly HashSet<string> SeenBindings = new(StringComparer.Ordinal);
        internal GameplayEffectContribution Single;
        internal List<GameplayEffectContribution> Contributions;
        internal int ActiveCount;
    }

    internal static object VerifyNumericTargetCost(IObjectResolver services, IReadOnlyList<CharacterActor> population)
    {
        var projector = services.Resolve<CharacterDerivedStatsSnapshotProjector>();
        var bases = ((CharacterFunctionalCapacityId[])Enum.GetValues(typeof(CharacterFunctionalCapacityId)))
            .ToDictionary(CharacterFunctionalCapacityIds.GetStableId, _ => 1f, StringComparer.Ordinal);
        var cases = new List<(string Name, IReadOnlyList<IGameplayEffectSource> Sources, GameplayEffectContext Context)>();
        var getContext = (Func<CharacterDerivedStatsSnapshotProjector.ReadProjection, GameplayEffectContext, GameplayEffectContext>)
            typeof(CharacterDerivedStatsSnapshotProjector.ReadProjection).GetMethod("NumericContext", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Func<CharacterDerivedStatsSnapshotProjector.ReadProjection, GameplayEffectContext, GameplayEffectContext>));
        foreach (var actor in population.Where(a => a != null).Take(3))
            cases.Add(("actual:" + cases.Count, projector.CollectSources(actor), getContext(projector.CreateReadProjection(actor), null)));
        Require(cases.Count >= 2, "Numeric cost check requires live actors.");
        cases.Add(("empty", Array.Empty<IGameplayEffectSource>(), null));
        var definition = UnityEngine.ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        try
        {
            definition.Configure(1, "qa:cost:single", bases.Keys.First(), GameplayEffectOperation.AddFlat, default,
                GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.StackAll, -100f, 100f);
            cases.Add(("single", new[] { new BatchEffectSource("qa:cost", new[] {
                new GameplayEffectBinding { bindingId = "single", definition = definition, value = .25f } }) }, null));
            long calibrationBefore = GC.GetAllocatedBytesForCurrentThread();
            var allocation = new byte[4096];
            long calibration = GC.GetAllocatedBytesForCurrentThread() - calibrationBefore;
            GC.KeepAlive(allocation);
            bool allocationMeasured = calibration >= 4096;
            var reports = new List<object>(); double sink = 0;
            foreach (var input in cases)
            {
                var before = PreviousNumericValues(bases, input.Sources, input.Context);
                var after = CharacterGameplayEffectProjector.ResolveValues(bases, input.Sources, input.Context);
                Require(before.All(pair => Bits(pair.Value) == Bits(after[pair.Key])), "Numeric batch cost comparison changed values.");
                (double Ms, long? Bytes) Measure(bool current)
                {
                    long bytes = allocationMeasured ? GC.GetAllocatedBytesForCurrentThread() : 0;
                    long started = Stopwatch.GetTimestamp();
                    for (int call = 0; call < 128; call++)
                    {
                        var values = current ? CharacterGameplayEffectProjector.ResolveValues(bases, input.Sources, input.Context)
                            : PreviousNumericValues(bases, input.Sources, input.Context);
                        foreach (float value in values.Values) sink += value;
                    }
                    double ms = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                    return (ms, allocationMeasured ? GC.GetAllocatedBytesForCurrentThread() - bytes : (long?)null);
                }
                for (int warm = 0; warm < 3; warm++) { Measure(false); Measure(true); }
                var pairs = new List<object>();
                for (int pair = 0; pair < 6; pair++)
                {
                    (double Ms, long? Bytes) prior, current;
                    if ((pair & 1) == 0) { prior = Measure(false); current = Measure(true); }
                    else { current = Measure(true); prior = Measure(false); }
                    pairs.Add(new { beforeMs = prior.Ms, afterMs = current.Ms, beforeBytes = prior.Bytes, afterBytes = current.Bytes });
                }
                reports.Add(new { input.Name, sources = input.Sources.Count, pairs });
            }
            return new { passed = true, callsPerSample = 128, allocationMeasured, reports, sink,
                scope = "Paused actual sources and controlled empty/single input. Previous batch kernel versus current; same unchanged arithmetic helper (previous calls cached delegate). Not whole-frame or live frequency measurement." };
        }
        finally { UnityEngine.Object.DestroyImmediate(definition); }
    }

    internal static object VerifyWorkContextCost(IObjectResolver services, IReadOnlyList<CharacterActor> population)
    {
        var query = services.Resolve<ICharacterPerformanceQuery>();
        var resolver = services.Resolve<CharacterWorkPerformanceContextResolver>();
        var actors = population.Where(actor => actor != null).Take(3).ToArray();
        Require(actors.Length >= 2, "Work context comparison needs live actors.");
        VerifyDeferredWorkContext(services, actors[0]);
        var reports = new List<object>(); double sink = 0;
        foreach (var workType in new[] { BuiltInWorkTypeIds.Repair, BuiltInWorkTypeIds.Cook, BuiltInWorkTypeIds.Research })
        {
            float Evaluate(CharacterActor actor, bool deferred)
            {
                Require(resolver.TryResolve(actor, null, workType, out var profile, out string failure), failure);
                var effects = deferred ? null : actor.Stats.BuildWorkEffectContext(workType);
                float factor = actor.Stats.GetWorkContextMultiplier(workType, out var capacities, out var read);
                var context = resolver.BuildEvaluationContext(profile, effects, factor,
                    deferred ? () => actor.Stats.BuildWorkEffectContext(workType) : null);
                var result = CharacterPerformanceValueQueries.EvaluateWork(query, actor, workType,
                    CharacterPerformanceResultChannel.Speed, context, capacities, read);
                Require(result.IsApplicable, result.Failure?.Message ?? "Work performance unavailable.");
                return result.Value;
            }
            foreach (var actor in actors)
                Require(Bits(Evaluate(actor, false)) == Bits(Evaluate(actor, true)), "Actual work context changed value.");
            double Measure(bool deferred)
            {
                long start = Stopwatch.GetTimestamp();
                for (int call = 0; call < 32; call++)
                    foreach (var actor in actors) sink += Evaluate(actor, deferred);
                return (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            }
            for (int warm = 0; warm < 2; warm++) { Measure(false); Measure(true); }
            var pairs = new List<object>();
            for (int pair = 0; pair < 6; pair++)
            {
                double before, after;
                if ((pair & 1) == 0) { before = Measure(false); after = Measure(true); }
                else { after = Measure(true); before = Measure(false); }
                pairs.Add(new { beforeMs = before, afterMs = after });
            }
            reports.Add(new { workType = workType.Value, pairs });
        }
        return new { passed = true, actors = actors.Length, callsPerSample = actors.Length * 32,
            reports, sink, allocationMeasured = false,
            scope = "Paused actual actors; eager versus deferred work context, same current performance query and context multipliers. Repair/Cook/Research. Not whole-frame throughput." };
    }

    internal static object VerifySynchronousReadSharing(IObjectResolver services, IReadOnlyList<CharacterActor> population)
    {
        var query = services.Resolve<ICharacterPerformanceQuery>();
        var numeric = (ICharacterPerformanceValueQuery)query;
        var shared = (ICharacterPerformanceReadProjectionQuery)query;
        var stats = services.Resolve<CharacterStatsProjectionService>();
        var actors = population.Take(2).ToArray();
        Require(actors.Length == 2, "Shared read check requires two actual actors.");
        int compared = 0;
        foreach (var actor in actors)
            foreach (var effects in new[] { (GameplayEffectContext)null,
                new GameplayEffectContext(new[] { "work:repair", "work:dangerous" }) })
            {
                var fresh = Evaluate(actor, effects, false);
                var reused = Evaluate(actor, effects, true);
                Require(fresh == reused, "Synchronous effect source reuse changed a value/context: " + actor.name);
                compared++;
            }
        bool wrongActorRejected = false;
        try { shared.GetFunctionalCapacitiesValuesForRead(actors[1], shared.CreateReadProjection(actors[0])); }
        catch (ArgumentException) { wrongActorRejected = true; }
        Require(wrongActorRejected, "Shared read accepted a different actor.");
        var pairs = new List<object>();
        for (int warm = 0; warm < 3; warm++) { Sample(false); Sample(true); }
        for (int pair = 0; pair < 6; pair++)
        {
            double beforeMs, afterMs;
            if ((pair & 1) == 0) { beforeMs = Sample(false); afterMs = Sample(true); }
            else { afterMs = Sample(true); beforeMs = Sample(false); }
            pairs.Add(new { beforeMs, afterMs, calls = actors.Length * 16 });
        }
        return new { passed = true, compared, wrongActorRejected, pairs, allocationMeasured = false,
            scope = "Same actual actors: full numeric capacities, haul value, movement and repair formula. Original per-call reads versus one synchronous source read; explicit and default contexts; later calls create fresh reads. Existing movement/work checks cover real consumers, injury/heal and alternate query implementations." };
        string Evaluate(CharacterActor actor, GameplayEffectContext effects, bool reuse)
        {
            var read = reuse ? shared.CreateReadProjection(actor) : null;
            var capacities = CharacterPerformanceValueQueries.GetFunctionalCapacities(query, actor, read);
            float haul = stats.GetStatMultiplierValue(Context(actor, 100f), GameplayEffectTargetIds.HaulCapacity, read: read);
            var context = new CharacterPerformanceEvaluationContext { ContextFactor = .83f, GameplayEffectContext = effects };
            var movement = reuse
                ? shared.EvaluateValueForRead(actor, "performance:survival:movement-speed", context, capacities, read)
                : numeric.EvaluateValue(actor, "performance:survival:movement-speed", context, capacities);
            var work = CharacterPerformanceValueQueries.EvaluateWork(query, actor, BuiltInWorkTypeIds.Repair,
                CharacterPerformanceResultChannel.Speed, context, capacities, read);
            return Bits(haul) + ":" + WorkMoveValueQueryOptimizationVerifier.Numeric(movement)
                + ":" + WorkMoveValueQueryOptimizationVerifier.Numeric(work);
        }
        double Sample(bool reuse)
        {
            long start = Stopwatch.GetTimestamp();
            foreach (var actor in actors) for (int call = 0; call < 16; call++)
                consumed += Evaluate(actor, null, reuse).Length;
            return (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
        }
    }

    internal static object VerifyNumericTargetBatch(IObjectResolver container, IReadOnlyList<CharacterActor> population)
    {
        int controlledComparisons = VerifyTargetBatchBoundaries();
        var projector = container.Resolve<CharacterDerivedStatsSnapshotProjector>();
        var query = container.Resolve<ICharacterPerformanceQuery>();
        var numeric = (ICharacterPerformanceValueQuery)query;
        var ids = (CharacterFunctionalCapacityId[])Enum.GetValues(typeof(CharacterFunctionalCapacityId));
        var bases = ids.ToDictionary(CharacterFunctionalCapacityIds.GetStableId, _ => 1f, StringComparer.Ordinal);
        var actors = population.Where(actor => actor != null && actor.CanRunAi).Take(8).ToArray();
        Require(actors.Length >= 2, "Target batch comparison requires actual live actors.");
        VerifyDeferredWorkContext(container, actors[0]);
        var getContext = (Func<CharacterDerivedStatsSnapshotProjector.ReadProjection, GameplayEffectContext, GameplayEffectContext>)
            Delegate.CreateDelegate(typeof(Func<CharacterDerivedStatsSnapshotProjector.ReadProjection, GameplayEffectContext, GameplayEffectContext>),
                typeof(CharacterDerivedStatsSnapshotProjector.ReadProjection).GetMethod("NumericContext", BindingFlags.Instance | BindingFlags.NonPublic));
        int capacityComparisons = 0, projectionComparisons = 0;
        foreach (var actor in actors)
        {
            var read = projector.CreateReadProjection(actor);
            var sources = projector.CollectSources(actor);
            var context = getContext(read, null);
            var after = CharacterGameplayEffectProjector.ResolveValues(bases, sources, context);
            foreach (var pair in bases)
            {
                Require(Bits(CharacterGameplayEffectProjector.ResolveValue(pair.Key, pair.Value, sources, context))
                    == Bits(after[pair.Key]), "Actual target batch projection differs: " + pair.Key);
                projectionComparisons++;
            }
            var expected = query.GetFunctionalCapacities(actor);
            var actual = numeric.GetFunctionalCapacitiesValues(actor);
            foreach (var id in ids)
            {
                var beforeValue = expected.Get(id); var afterValue = actual.Get(id);
                Require(Bits(beforeValue.Value) == Bits(afterValue.Value)
                    && beforeValue.IsApplicable == afterValue.IsApplicable
                    && beforeValue.NonApplicableReason == afterValue.NonApplicableReason,
                    "Actual numeric capacity differs: " + id);
                capacityComparisons++;
            }
        }
        double observed = 0;
        for (int warmup = 0; warmup < 4; warmup++) { Measure(false); Measure(true); }
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double before, after;
            if ((pair & 1) == 0) { before = Measure(false); after = Measure(true); }
            else { after = Measure(true); before = Measure(false); }
            pairs.Add(new { pair, beforeMs = before, afterMs = after });
        }
        return new { passed = true, actors = actors.Length, controlledComparisons,
            projectionComparisons, capacityComparisons, pairs, observed, allocationMeasured = false,
            scope = "One synchronous frame outside captured activity. Actual14capacity targets; both timing paths collect sources/default conditions once per actor, before scans all source bindings per target, after scans source bindings once and groups matching contributions. Full public versus numeric capacity values/applicability/N-A also compared. No precision change or cross-call cache. Selected-input formulas use a target batch for multiple validated scalar anatomy bases; single-target and node compatibility retain their scalar path. Actual selected formulas checked separately." };

        double Measure(bool current)
        {
            var timer = Stopwatch.StartNew();
            foreach (var actor in actors)
            {
                var read = projector.CreateReadProjection(actor);
                Dictionary<string, float> values;
                if (current) values = read.ProjectNumericValues(bases);
                else
                {
                    var sources = projector.CollectSources(actor);
                    var context = getContext(read, null);
                    values = new Dictionary<string, float>(StringComparer.Ordinal);
                    foreach (var pair in bases)
                        values.Add(pair.Key, CharacterGameplayEffectProjector.ResolveValue(pair.Key, pair.Value, sources, context));
                }
                foreach (var value in values.Values) observed += value;
            }
            timer.Stop(); return timer.Elapsed.TotalMilliseconds;
        }
    }

    private static void VerifyDeferredWorkContext(IObjectResolver container, CharacterActor actor)
    {
        var query = container.Resolve<ICharacterPerformanceQuery>();
        var shared = (ICharacterPerformanceReadProjectionQuery)query;
        var projector = container.Resolve<CharacterDerivedStatsSnapshotProjector>();
        var formula = container.Resolve<CharacterPerformanceFormulaCatalog>().RequireWork(
            BuiltInWorkTypeIds.Repair, CharacterPerformanceResultChannel.Speed);
        var capacities = query.GetFunctionalCapacities(actor);
        var effect = UnityEngine.ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var condition = UnityEngine.ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        try
        {
            condition.Configure(1, "qa:work:active", "Work condition");
            effect.Configure(1, "qa:work:effect", formula.GameplayEffectTargetId,
                GameplayEffectOperation.Multiply, default, GameplayEffectSourceKind.Equipment,
                GameplayEffectStackingPolicy.StackAll, -100f, 100f);
            var binding = new GameplayEffectBinding {
                bindingId = "qa:work:binding", definition = effect, value = 2f, condition = condition };
            var sources = new IGameplayEffectSource[] { new BatchEffectSource("work", new[] { binding }) };
            var sourcesField = typeof(CharacterDerivedStatsSnapshotProjector.ReadProjection)
                .GetField("sources", BindingFlags.Instance | BindingFlags.NonPublic);
            bool active = false;
            int calls = 0;
            GameplayEffectContext Current() => new(active ? new[] { "qa:work:active" } : Array.Empty<string>());
            var deferred = new CharacterPerformanceEvaluationContext {
                GameplayEffectContextFactory = () => { calls++; return Current(); } };
            float Evaluate(CharacterPerformanceEvaluationContext context, IGameplayEffectSource[] input)
            {
                var read = projector.CreateReadProjection(actor);
                sourcesField.SetValue(read, input);
                var value = shared.EvaluateWorkValueForRead(actor, BuiltInWorkTypeIds.Repair,
                    CharacterPerformanceResultChannel.Speed, context, capacities, read);
                Require(value.IsApplicable, "Controlled work formula is unavailable.");
                return value.Value;
            }
            float inactive = Evaluate(deferred, sources);
            Require(Bits(inactive) == Bits(Evaluate(new() { GameplayEffectContext = Current() }, sources)),
                "Inactive work condition differs.");
            active = true;
            float enabled = Evaluate(deferred, sources);
            Require(Bits(enabled) == Bits(Evaluate(new() { GameplayEffectContext = Current() }, sources))
                && enabled > inactive, "Reused work context missed changed conditions.");
            deferred.GameplayEffectContext = new GameplayEffectContext();
            Require(Bits(Evaluate(deferred, sources)) == Bits(inactive), "Explicit work context lost precedence.");
            deferred.GameplayEffectContext = null;
            deferred.GameplayEffectContextFactory = () => throw new InvalidOperationException("Unexpected condition read");
            Evaluate(deferred, Array.Empty<IGameplayEffectSource>());
            binding.condition = null;
            Evaluate(deferred, sources);
            Require(calls == 2, "Conditional work evaluation did not use its live context.");
            binding.condition = condition;
            bool failed = false;
            try { Evaluate(deferred, sources); }
            catch (InvalidOperationException error) when (error.Message == "Unexpected condition read") { failed = true; }
            Require(failed, "Required work condition failure was hidden.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(condition);
            UnityEngine.Object.DestroyImmediate(effect);
        }
    }

    private static int VerifyTargetBatchBoundaries()
    {
        var a = UnityEngine.ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var b = UnityEngine.ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var condition = UnityEngine.ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        try
        {
            a.Configure(1, "qa:batch:a", "qa:a", GameplayEffectOperation.AddFlat, default,
                GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.StackAll, -100f, 100f);
            b.Configure(2, "qa:batch:b", "qa:b", GameplayEffectOperation.Multiply, default,
                GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.StackAll, -100f, 100f);
            condition.Configure(1, "qa:batch:active", "Batch condition");
            var binding = new GameplayEffectBinding { bindingId = "same", definition = a, value = 2f };
            var first = new BatchEffectSource("first", new[] { binding,
                new GameplayEffectBinding { bindingId = "same", definition = a, value = 9f },
                new GameplayEffectBinding { bindingId = "conditional", definition = b, value = 3f, condition = condition } });
            var second = new BatchEffectSource("second", new[] {
                new GameplayEffectBinding { bindingId = "other", definition = a, value = 4f } });
            IGameplayEffectSource[] sources = { first, null, second, first };
            var bases = new Dictionary<string, float> { ["qa:a"] = 1f, ["qa:b"] = 1f, ["qa:absent"] = -0f };
            var active = new GameplayEffectContext(new[] { "qa:batch:active" });
            int comparisons = 0;
            Compare(null); Compare(active);
            Require(CharacterGameplayEffectProjector.ResolveValues(
                new Dictionary<string, float> { ["qa:a"] = 1f }, sources, active)["qa:a"] == 7f,
                "Single-target batch differs.");
            var values = CharacterGameplayEffectProjector.ResolveValues(bases, sources, active);
            Require(values["qa:a"] == 7f && values["qa:b"] == 3f,
                "Source or binding duplicates were applied twice.");
            binding.value = float.NaN;
            Compare(active);
            binding.value = 2f;
            a.Configure(1, "qa:batch:a", "qa:a", GameplayEffectOperation.AddFlat, default,
                GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.HighestMagnitude, -100f, 100f);
            Compare(active);
            Require(CharacterGameplayEffectProjector.ResolveValues(bases, sources, active)["qa:a"] == 5f,
                "Batch changed stacking selection.");
            b.Configure(2, "qa:batch:b", "qa:absent", GameplayEffectOperation.Multiply, default,
                GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.StackAll, -100f, 100f);
            Compare(active); // A later batch must observe changed membership.
            bases = new Dictionary<string, float>(StringComparer.Ordinal) {
                [" qa:a "] = 1f, ["qa:a"] = 4f, ["qa:absent"] = -0f };
            Compare(active); // Normalized aliases retain their original output keys and bases.
            bases = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) {
                ["QA:A"] = 1f, ["qa:absent"] = 2f };
            Compare(active); // Effect target matching remains ordinal even for a different input comparer.
            bases = new Dictionary<string, float>(StringComparer.Ordinal) { ["qa:absent"] = 2f };
            var empty = CharacterGameplayEffectProjector.ResolveValues(bases, Array.Empty<IGameplayEffectSource>());
            empty["qa:absent"] = 999f;
            Require(bases["qa:absent"] == 2f, "No-effect projection exposed its caller's mutable input.");
            ExpectArgument(() => CharacterGameplayEffectProjector.ResolveValues(null, sources));
            ExpectArgument(() => CharacterGameplayEffectProjector.ResolveValues(new Dictionary<string, float> { [" "] = 1f }, sources));
            ExpectArgument(() => CharacterGameplayEffectProjector.ResolveValues(new Dictionary<string, float> { ["qa:a"] = float.NaN }, sources));
            return comparisons;

            void Compare(GameplayEffectContext context)
            {
                var after = CharacterGameplayEffectProjector.ResolveValues(bases, sources, context);
                foreach (var pair in bases)
                {
                    Require(Bits(after[pair.Key]) == Bits(CharacterGameplayEffectProjector.ResolveValue(
                        pair.Key, pair.Value, sources, context)), "Controlled batch differs: " + pair.Key);
                    comparisons++;
                }
            }
            void ExpectArgument(Action call)
            {
                try { call(); } catch (ArgumentException) { return; }
                throw new InvalidOperationException("Invalid numeric batch input was accepted.");
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(condition);
            UnityEngine.Object.DestroyImmediate(a);
            UnityEngine.Object.DestroyImmediate(b);
        }
    }

    private sealed class BatchEffectSource : IGameplayEffectSource
    {
        internal BatchEffectSource(string id, IReadOnlyList<GameplayEffectBinding> effects)
        { SourceRef = new GameplayEffectSourceRef(GameplayEffectSourceKind.Equipment, id); Effects = effects; }
        public GameplayEffectSourceRef SourceRef { get; }
        public IReadOnlyList<GameplayEffectBinding> Effects { get; }
    }

    internal static object VerifyNumericCapacityRead(IObjectResolver container, IReadOnlyList<CharacterActor> population)
    {
        var query = container.Resolve<ICharacterPerformanceQuery>() as CharacterPerformanceQuery
            ?? throw new InvalidOperationException("Numeric capacity comparison requires the production query.");
        var numeric = (ICharacterPerformanceValueQuery)query;
        var oldMethod = typeof(CharacterPerformanceQuery).GetMethod("GetFunctionalCapacities",
            BindingFlags.Instance | BindingFlags.NonPublic, null,
            new[] { typeof(CharacterActor), typeof(CharacterDerivedStatsSnapshotProjector.ReadProjection), typeof(bool) }, null)
            ?? throw new InvalidOperationException("Original capacity calculation is unavailable.");
        var oldRead = (Func<CharacterPerformanceQuery, CharacterActor,
            CharacterDerivedStatsSnapshotProjector.ReadProjection, bool, CharacterFunctionalCapacitySnapshot>)
            oldMethod.CreateDelegate(typeof(Func<CharacterPerformanceQuery, CharacterActor,
                CharacterDerivedStatsSnapshotProjector.ReadProjection, bool, CharacterFunctionalCapacitySnapshot>));
        var ids = (CharacterFunctionalCapacityId[])Enum.GetValues(typeof(CharacterFunctionalCapacityId));
        var actors = population.Where(actor => actor != null && actor.CanRunAi).Take(8).ToArray();
        Require(actors.Length >= 2, "Numeric capacity comparison requires actual actors.");
        int comparisons = 0;
        foreach (var actor in actors)
        {
            var before = Read(actor, false); var after = Read(actor, true);
            foreach (var id in ids)
            {
                var expected = before.Get(id); var actual = after.Get(id);
                Require(expected.IsApplicable == actual.IsApplicable && Bits(expected.Value) == Bits(actual.Value)
                    && expected.NonApplicableReason == actual.NonApplicableReason && actual.Contributions.Count == 0,
                    "Numeric capacity value, applicability or N/A reason changed: " + id);
                comparisons++;
            }
        }
        foreach (bool current in new[] { false, true })
        {
            bool rejected = false;
            try { Read(null, current); }
            catch (ArgumentNullException error) { rejected = error.ParamName == "actor"; }
            Require(rejected, "Numeric capacity null actor was accepted.");
        }
        double observedTotal = 0;
        for (int warmup = 0; warmup < 4; warmup++) { Measure(false); Measure(true); }
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double before, after;
            if ((pair & 1) == 0) { before = Measure(false); after = Measure(true); }
            else { after = Measure(true); before = Measure(false); }
            pairs.Add(new { pair, beforeMs = before, afterMs = after });
        }
        return new { passed = true, actualActors = actors.Length, capacityComparisons = comparisons,
            nullActorRejected = true, pairs, observedTotal, allocationMeasured = false,
            scope = "All capacity numeric values and N/A reasons, same paused world. Before uses existing full effect projection without traces; after uses the existing synchronous numeric read. No precision reduction or cross-call cache." };

        CharacterFunctionalCapacitySnapshot Read(CharacterActor actor, bool current) => current
            ? numeric.GetFunctionalCapacitiesValues(actor) : oldRead(query, actor, null, false);
        double Measure(bool current)
        {
            var timer = Stopwatch.StartNew();
            foreach (var actor in actors)
            {
                var values = Read(actor, current);
                foreach (var id in ids) observedTotal += values.Get(id).Value;
            }
            timer.Stop(); return timer.Elapsed.TotalMilliseconds;
        }
    }

    internal static object VerifyFacadeCapacityReuse(IObjectResolver container, IReadOnlyList<CharacterActor> population)
    {
        var weighted = population.Where(actor => actor != null && actor.CanRunAi && actor.CarryInventory != null)
            .Select(actor => new { Actor = actor, Weight = actor.CarryInventory.GetCurrentWeight() })
            .OrderByDescending(value => value.Weight).ToArray();
        Require(weighted.Length >= 2, "Facade comparison requires actual active actors.");
        CharacterActor[] actors = weighted.Take(4).Concat(weighted.Reverse().Take(4))
            .Select(value => value.Actor).Distinct().ToArray();
        int cases = 0;
        foreach (CharacterActor actor in actors) Compare(actor);
        var anatomy = container.Resolve<IAnatomyHealthRuntime>();
        var values = (ICharacterPerformanceValueQuery)container.Resolve<ICharacterPerformanceQuery>();
        CharacterActor probe = actors.First(actor => actor.GetMoveSpeed() > 0f);
        var body = anatomy.GetAnatomySnapshot(probe);
        Require(container.Resolve<IAnatomyProfileCatalog>().TryGet(body.ProfileId, out var profile),
            "Facade body profile is missing.");
        var node = body.Nodes.First(node => !node.missing && node.currentHealth > node.maxHealth * 0.2f
            && profile.Nodes.Any(definition => definition.NodeId == node.nodeId && !definition.Vital
                && (definition.ExpandedFunctions & AnatomyFunction.PhysicalMobility) != 0));
        float mobility = values.GetFunctionalCapacitiesValues(probe).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value;
        float health = node.currentHealth;
        Require(anatomy.TryDamageNode(probe, node.nodeId, node.maxHealth * 0.1f, 0f,
            "qa:facade-capacity-reuse"), "Facade body damage failed.");
        try
        {
            Require(values.GetFunctionalCapacitiesValues(probe).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value < mobility,
                "Facade body damage did not change mobility.");
            Compare(probe);
        }
        finally
        {
            float currentHealth = anatomy.GetAnatomySnapshot(probe).Nodes.Single(value => value.nodeId == node.nodeId).currentHealth;
            Require(anatomy.TryHealNode(probe, node.nodeId, health - currentHealth, 0f), "Facade body healing failed.");
        }
        Require(Bits(values.GetFunctionalCapacitiesValues(probe).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value) == Bits(mobility),
            "Facade healed mobility changed.");
        Compare(probe);
        float[] expected = actors.Select(Original).ToArray();
        for (int warmup = 0; warmup < 4; warmup++) { Read(false); Read(true); }
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double before, after;
            if ((pair & 1) == 0) { before = Time(false); after = Time(true); }
            else { after = Time(true); before = Time(false); }
            pairs.Add(new { pair, beforeMs = before, afterMs = after });
        }
        return new { passed = true, exactValueCases = cases, actualActors = actors.Length,
            damageAndHealFreshReads = true, loads = weighted.Where(value => actors.Contains(value.Actor))
                .Select(value => new { actor = value.Actor.Identity.PersistentId, kilograms = value.Weight }).ToArray(),
            pairs, allocationMeasured = false,
            scope = "Same paused-world valid actor facade computation. Original Stats speed and carry multiplier read independently; current facade also includes unchanged range checks. No cross-call cache or whole-frame claim." };

        float Original(CharacterActor actor)
        {
            float speed = actor.Stats.GetMoveSpeed();
            return speed == 0f ? 0f : speed * actor.CarryInventory.GetMoveSpeedMultiplier();
        }
        float Current(CharacterActor actor) => CharacterActorRuntimeFacade.GetMoveSpeed(
            actor.Stats, actor.Identity, actor.CarryInventory);
        void Compare(CharacterActor actor)
        {
            Require(Bits(Original(actor)) == Bits(Current(actor)), "Facade movement speed changed.");
            cases++;
        }
        void Read(bool reuse)
        {
            for (int index = 0; index < actors.Length; index++)
            {
                float speed = reuse ? Current(actors[index]) : Original(actors[index]);
                Require(Bits(speed) == Bits(expected[index]), "Measured facade speed changed.");
            }
        }
        double Time(bool reuse)
        {
            var watch = Stopwatch.StartNew(); Read(reuse); watch.Stop();
            return watch.Elapsed.TotalMilliseconds;
        }
    }

    internal const string BurdenBeforeName = "Audit.BurdenHaul.Before", BurdenAfterName = "Audit.BurdenHaul.After";

    internal static Action CreateBurdenHaulProbe(IObjectResolver container,
        IReadOnlyList<CharacterActor> population, out string report)
    {
        var service = container.Resolve<CharacterStatsProjectionService>();
        var actors = population.Where(actor => actor != null).Take(2).ToArray();
        Require(actors.Length == 2, "Burden value comparison requires two actual actors.");
        var contexts = actors.Select(actor => Context(actor,
            actor.Stats.GetConditionValue(CharacterCondition.SLEEP, 100f))).ToArray();
        foreach (var context in contexts)
            Require(Bits(service.GetDetailedStatMultiplier(context, GameplayEffectTargetIds.HaulCapacity))
                == Bits(service.GetStatMultiplierValue(context, GameplayEffectTargetIds.HaulCapacity)),
                "Burden haul multiplier changed.");
        var noActor = new CharacterStatsProjectionContext(null, null, 100f, 0f);
        Require(Bits(service.GetDetailedStatMultiplier(noActor, GameplayEffectTargetIds.HaulCapacity))
            == Bits(service.GetStatMultiplierValue(noActor, GameplayEffectTargetIds.HaulCapacity)),
            "Burden no-actor value changed.");
        report = "PASS_BURDEN_HAUL_VALUE; actualActors=2; haulMultiplierBits=equal; noActor=equal; fullCapacityCache=unchanged; burdenAuthorityValidation=unchanged";
        var before = new ProfilerMarker(BurdenBeforeName); var after = new ProfilerMarker(BurdenAfterName);
        bool reverse = false; int remaining = 12;
        return () =>
        {
            if (remaining-- <= 0) return;
            foreach (var context in contexts)
            {
                float expected = 0f, actual = 0f;
                for (int turn = 0; turn < 2; turn++)
                    if ((turn == 0) == reverse)
                    { using (after.Auto()) actual = service.GetStatMultiplierValue(context, GameplayEffectTargetIds.HaulCapacity); }
                    else
                    { using (before.Auto()) expected = service.GetDetailedStatMultiplier(context, GameplayEffectTargetIds.HaulCapacity); }
                Require(Bits(expected) == Bits(actual), "Paired burden haul multiplier changed.");
            }
            reverse = !reverse;
        };
    }

    internal static JObject VerifyWork(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        Require(actors.Count >= 2, "Work capacity reuse requires two actual actors.");
        var query = container.Resolve<ICharacterPerformanceQuery>();
        var numeric = (ICharacterPerformanceValueQuery)query;
        var unshared = new UnsharedQuery(query);
        FieldInfo field = typeof(CharacterStats).GetField("performance", BindingFlags.Instance | BindingFlags.NonPublic);
        var calculator = container.Resolve<IWorkAmountCalculator>();
        var unsharedCalculator = new WorkAmountCalculator(container.Resolve<IWorkStatPolicyRegistry>(),
            container.Resolve<IFacilityEvolutionModifierQuery>(), container.Resolve<IAutomationInfrastructureQuery>(),
            unshared, container.Resolve<CharacterWorkPerformanceContextResolver>());
        int formulaCases = 0, consumerCases = 0, rateCases = 0;
        string Outcome(Func<CharacterPerformanceSnapshot> read)
        {
            try { return WorkMoveValueQueryOptimizationVerifier.Numeric(read()); }
            catch (Exception error) { return error.GetType().FullName + ":" + error.Message; }
        }
        foreach (var actor in actors.Take(2))
        {
            var capacities = numeric.GetFunctionalCapacitiesValues(actor);
            foreach (var formula in container.Resolve<CharacterPerformanceFormulaCatalog>().All
                .Where(value => value.ExecutionWorkTypeId.Length > 0 && value.ResultChannel == CharacterPerformanceResultChannel.Speed))
            {
                var id = new WorkTypeId(formula.ExecutionWorkTypeId);
                Require(Outcome(() => numeric.EvaluateWorkValue(actor, id, formula.ResultChannel, null))
                    == Outcome(() => numeric.EvaluateWorkValue(actor, id, formula.ResultChannel, null, capacities)),
                    "Shared work formula value/failure differs: " + id.Value);
                formulaCases++;
            }
            float savedSleep = actor.Stats.GetConditionValue(CharacterCondition.SLEEP, 100f);
            try
            {
                foreach (float sleep in new[] { 0f, 50f, 100f })
                {
                    actor.stats[CharacterCondition.SLEEP] = sleep;
                    foreach (var id in new[] { BuiltInWorkTypeIds.Repair, BuiltInWorkTypeIds.Research }) Compare(actor, id);
                }
                Compare(actor, default); Compare(actor, new WorkTypeId("qa:unknown-work-capacity"));
            }
            finally { actor.stats[CharacterCondition.SLEEP] = savedSleep; }
        }
        var first = actors[0]; var anatomy = container.Resolve<IAnatomyHealthRuntime>();
        var body = anatomy.GetAnatomySnapshot(first);
        Require(container.Resolve<IAnatomyProfileCatalog>().TryGet(body.ProfileId, out var profile), "Missing anatomy profile.");
        var node = body.Nodes.First(n => !n.missing && n.currentHealth == n.maxHealth
            && profile.Nodes.Any(d => d.NodeId == n.nodeId && !d.Vital && (d.ExpandedFunctions & AnatomyFunction.PhysicalMobility) != 0));
        float mobility = numeric.GetFunctionalCapacitiesValues(first).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value;
        Require(anatomy.TryDamageNode(first, node.nodeId, node.maxHealth * .1f, 0f, "qa:work-capacity-reuse"), "Work body damage failed.");
        try
        {
            Require(numeric.GetFunctionalCapacitiesValues(first).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value < mobility,
                "Work fixture did not change live capacity.");
            Compare(first, BuiltInWorkTypeIds.Repair); Compare(first, BuiltInWorkTypeIds.Research);
        }
        finally
        {
            float current = anatomy.GetAnatomySnapshot(first).Nodes.Single(n => n.nodeId == node.nodeId).currentHealth;
            Require(anatomy.TryHealNode(first, node.nodeId, node.currentHealth - current, 0f), "Work body healing failed.");
        }
        Require(Bits(numeric.GetFunctionalCapacitiesValues(first).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value) == Bits(mobility),
            "Work body healing did not restore capacity.");
        Compare(first, BuiltInWorkTypeIds.Repair);
        CompareRate(null, null, BuiltInWorkTypeIds.Repair, .05f);
        CompareRate(null, null, BuiltInWorkTypeIds.Research, 2f);
        return new JObject { ["status"] = "PASS_WORK_CAPACITY_REUSE", ["formula_value_failure_comparisons"] = formulaCases,
            ["actual_speed_result_failure_comparisons"] = consumerCases,
            ["actual_work_rate_result_failure_comparisons"] = rateCases, ["sleep_damage_heal_freshness"] = true,
            ["reference"] = "Same numeric work backend ignores supplied capacities and computes a second snapshot; no full class clone." };

        void Compare(CharacterActor actor, WorkTypeId id)
        {
            Require(Read(unshared) == Read(query), "Work speed/result failure changed: " + id.Value); consumerCases++;
            CompareRate(actor, actor.TryGetAbility(out AbilityWork work) ? work.assignedShop : null, id, 1f);
            string Read(ICharacterPerformanceQuery backend)
            {
                object previous = field.GetValue(actor.Stats);
                try
                {
                    field.SetValue(actor.Stats, backend);
                    try { return "value:" + Bits(actor.GetWorkSpeedMultiplier(id)); }
                    catch (Exception error) { return error.GetType().FullName + ":" + error.Message; }
                }
                finally { field.SetValue(actor.Stats, previous); }
            }
        }
        void CompareRate(CharacterActor actor, BuildableObject target, WorkTypeId id, float environment)
        {
            Require(ReadRate(unsharedCalculator) == ReadRate(calculator), "Work rate/result failure changed: " + id.Value);
            rateCases++;
            string ReadRate(IWorkAmountCalculator source)
            {
                try { return "value:" + Bits(source.CalculateWorkPerSecond(actor, target, id, environment)); }
                catch (Exception error) { return error.GetType().FullName + ":" + error.Message; }
            }
        }
    }

    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_MOVEMENT_CAPACITY_QA") == "1";
    internal const string BeforeName = "Audit.MovementCapacities.Before", AfterName = "Audit.MovementCapacities.After";
    private static readonly ProfilerMarker Before = new(BeforeName), After = new(AfterName);
    private static long consumed;

    internal static JObject Verify(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        var current = container.Resolve<CharacterStatsProjectionService>();
        var original = WithoutReuse(current, container.Resolve<ICharacterPerformanceQuery>());
        int cases = 0;
        foreach (var actor in actors.Take(2))
            foreach (float sleep in new[] { 0f, 50f, 100f }) Compare(actor, sleep);

        // A later query must observe real body changes, then observe healing again.
        var first = actors[0]; var anatomy = container.Resolve<IAnatomyHealthRuntime>();
        var snapshot = anatomy.GetAnatomySnapshot(first);
        Require(container.Resolve<IAnatomyProfileCatalog>().TryGet(snapshot.ProfileId, out var profile), "Missing actual anatomy profile.");
        var node = snapshot.Nodes.First(n => !n.missing && n.currentHealth == n.maxHealth
            && profile.Nodes.Any(d => d.NodeId == n.nodeId && !d.Vital
                && (d.ExpandedFunctions & AnatomyFunction.PhysicalMobility) != 0));
        var values = (ICharacterPerformanceValueQuery)container.Resolve<ICharacterPerformanceQuery>();
        float mobility = values.GetFunctionalCapacitiesValues(first).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value;
        float originalHealth = node.currentHealth;
        Require(anatomy.TryDamageNode(first, node.nodeId, node.maxHealth * 0.1f, 0f, "qa:movement-capacity-reuse"), "Body damage failed.");
        try
        {
            Require(values.GetFunctionalCapacitiesValues(first).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value < mobility, "Damage did not change mobility.");
            Compare(first, 100f);
        }
        finally
        {
            float health = anatomy.GetAnatomySnapshot(first).Nodes.Single(n => n.nodeId == node.nodeId).currentHealth;
            Require(anatomy.TryHealNode(first, node.nodeId, originalHealth - health, 0f), "Body healing failed.");
        }
        Require(Bits(values.GetFunctionalCapacitiesValues(first).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value) == Bits(mobility), "Healing did not restore mobility.");
        Compare(first, 100f);

        var context = Context(first, first.Stats.GetConditionValue(CharacterCondition.SLEEP, 100f));
        for (int i = 0; i < 8; i++) { Read(original, context); Read(current, context); }
        var timing = new JArray();
        for (int pair = 0; pair < 32; pair++) for (int turn = 0; turn < 2; turn++)
        {
            bool reuse = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0); long start = Stopwatch.GetTimestamp();
            for (int call = 0; call < 5; call++) Read(reuse ? current : original, context);
            timing.Add(new JObject { ["pair"] = pair, ["variant"] = reuse ? "after" : "before",
                ["ms"] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency, ["gen0"] = GC.CollectionCount(0) - gc });
        }
        return new JObject { ["status"] = "PASS_MOVEMENT_CAPACITY_REUSE", ["value_cases"] = cases,
            ["damage_heal_fresh_reads"] = true, ["timing_five_calls"] = timing, ["baseline"] = "Same numeric query; only supplied capacities ignored, so movement computes them twice." };

        void Compare(CharacterActor actor, float sleep)
        {
            var context = Context(actor, sleep);
            Require(Bits(original.GetMoveSpeed(context)) == Bits(current.GetMoveSpeed(context)), "Movement speed changed."); cases++;
        }
    }

    internal static Action CreateRawProbe(IObjectResolver container, CharacterActor actor)
    {
        var current = container.Resolve<CharacterStatsProjectionService>();
        var original = WithoutReuse(current, container.Resolve<ICharacterPerformanceQuery>());
        var context = Context(actor, actor.Stats.GetConditionValue(CharacterCondition.SLEEP, 100f)); bool reverse = false;
        return () =>
        {
            Read(original, context); Read(current, context);
            if (reverse) { Run(current, After); Run(original, Before); } else { Run(original, Before); Run(current, After); }
            reverse = !reverse;
        };
        void Run(CharacterStatsProjectionService service, ProfilerMarker marker)
        { using (marker.Auto()) for (int i = 0; i < 5; i++) Read(service, context); }
    }

    private static CharacterStatsProjectionContext Context(CharacterActor actor, float sleep) => new(actor, actor.Identity, sleep, actor.Stats.InjurySeverity);
    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    private static void Read(CharacterStatsProjectionService service, CharacterStatsProjectionContext context) => consumed += Bits(service.GetMoveSpeed(context));
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static CharacterStatsProjectionService WithoutReuse(CharacterStatsProjectionService source, ICharacterPerformanceQuery query)
    {
        var ctor = typeof(CharacterStatsProjectionService).GetConstructors().Single();
        var args = ctor.GetParameters().Select(p => p.Name == "performance" ? (object)new UnsharedQuery(query)
            : typeof(CharacterStatsProjectionService).GetField(p.Name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(source)).ToArray();
        return (CharacterStatsProjectionService)ctor.Invoke(args);
    }

    private sealed class UnsharedQuery : ICharacterPerformanceQuery, ICharacterPerformanceValueQuery
    {
        private readonly ICharacterPerformanceQuery query; private readonly ICharacterPerformanceValueQuery numeric;
        internal UnsharedQuery(ICharacterPerformanceQuery query) { this.query = query; numeric = (ICharacterPerformanceValueQuery)query; }
        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(CharacterActor actor) => query.GetFunctionalCapacities(actor);
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, float factor = 1f, GameplayEffectContext context = null) => query.Evaluate(actor, id, factor, context);
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, CharacterPerformanceEvaluationContext context) => query.Evaluate(actor, id, context);
        public CharacterPerformanceSnapshot EvaluateWork(CharacterActor actor, WorkTypeId id, CharacterPerformanceResultChannel channel, CharacterPerformanceEvaluationContext context) => query.EvaluateWork(actor, id, channel, context);
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateDomain(CharacterActor actor, CharacterPerformanceFormulaDomain domain) => query.EvaluateDomain(actor, domain);
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateMany(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null) => query.EvaluateMany(actor, ids, context);
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyValues(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null) => query.EvaluateManyValues(actor, ids, context);
        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacitiesValues(CharacterActor actor) => numeric.GetFunctionalCapacitiesValues(actor);
        public CharacterPerformanceSnapshot EvaluateValue(CharacterActor actor, string id, CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities = null) => numeric.EvaluateValue(actor, id, context);
        public CharacterPerformanceSnapshot EvaluateWorkValue(CharacterActor actor, WorkTypeId id, CharacterPerformanceResultChannel channel, CharacterPerformanceEvaluationContext context) => numeric.EvaluateWorkValue(actor, id, channel, context);
    }
}
#endif
