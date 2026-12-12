#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;

// Detached Editor fixtures only. ReferenceGet* retains the pre-index query.
public static class GameplayOutcomeCanonicalQueryOptimizationVerifier
{
    private static readonly FieldInfo StateField = typeof(GameplayOutcomeLedger).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly GameplayEntityId Subject = new(new GameplayEntityKindId("character"), "subject-a");
    private static long consumed;

    public static string Verify(GameplayOutcomeLedger ledger)
    {
        var state = (GameplayOutcomeLedgerRuntimeState)StateField.GetValue(ledger);
        var original = state.CompactedMemories;
        var report = new List<object>();
        int comparisons = 0, failures = 0;
        try
        {
            foreach (int count in new[] { 0, 1, 31, 32, 64 })
            foreach (int grouping in new[] { 0, 1, 2 })
            foreach (int order in new[] { 0, 1, 2 })
            {
                state.CompactedMemories = Corpus(count, grouping, order);
                CheckQueries(ledger, ref comparisons, ref failures, paginate: true);
            }

            // Raw malformed/legacy edge inputs are deliberately not restored as valid saves.
            var edges = Corpus(40, 0, 0);
            string[] aggregateIds = { null, "", " ", " group", "group", "GROUP" };
            foreach (string group in aggregateIds)
            {
                edges.Add(Row("z", group, 10, "larger"));
                edges.Add(Row(null, group, 100, "null-min-filtered", "blocked"));
                edges.Add(Row(null, group, 10, "null-min-first"));
                edges.Add(Row(null, group, 10, "null-min-second"));
            }
            edges.Add(Row("duplicate", "same", 10, "first-filtered", "blocked"));
            edges.Add(Row("duplicate", "same", 10, "second-matching"));
            edges.Add(Row("duplicate", "same", 10, "third-matching"));
            edges.Add(Row("outside", "outside-cursor", 500, "minimum"));
            edges.Add(Row("zz", "outside-cursor", 10, "suppressed"));
            state.CompactedMemories = edges;
            CheckQueries(ledger, ref comparisons, ref failures, paginate: true);
            var detached = ledger.GetGlobal(OutcomeCursor.FirstPage(200), OutcomeFilter.All);
            string before = Fingerprint(state);
            foreach (var item in detached.Items)
            {
                if (!item.IsCompacted) continue;
                item.Compacted.tags.Add("external-mutation");
                item.Compacted.metrics[0].sum = -987d;
                item.Compacted.facts[0].value = "external-mutation";
                item.Compacted.participants[0].displayText = "external-mutation";
                item.Compacted.provenance[0].value = "external-mutation";
            }
            Require(before == Fingerprint(state), "Returned compacted payload aliases its live owner.");
            CheckQueries(ledger, ref comparisons, ref failures, paginate: false);

            foreach (int nullAt in new[] { 0, 1, 20, 40 })
            foreach (int brokenKind in new[] { 0, 1, 2, 3 })
            {
                var rows = Corpus(40, 2, 1);
                if (brokenKind == 1) rows[0].metrics.Add(null);
                if (brokenKind == 2) rows[0].facts.Add(null);
                if (brokenKind == 3) rows[0].provenance.Add(null);
                rows.Insert(nullAt, null);
                state.CompactedMemories = rows;
                CheckQueries(ledger, ref comparisons, ref failures, paginate: false);
            }

            // A different root with the same revision must never inherit a query index.
            var replacement = new GameplayOutcomeLedgerRuntimeState(state.RunId, state.WorldEpoch, state.Limits)
            { Revision = state.Revision, CompactedMemories = Corpus(40, 1, 2) };
            StateField.SetValue(ledger, replacement);
            CheckQueries(ledger, ref comparisons, ref failures, paginate: true);
            StateField.SetValue(ledger, state);
            state.CompactedMemories = edges;
            CheckQueries(ledger, ref comparisons, ref failures, paginate: false);

            state.CompactedMemories = Corpus(1000, 0, 0);
            foreach (int limit in new[] { 20, 200 })
            {
                OutcomeCursor cursor = OutcomeCursor.FirstPage(limit);
                for (int pageIndex = 0; pageIndex < 100; pageIndex++)
                {
                    Compare(ledger, cursor, OutcomeFilter.All, 0, ref comparisons, ref failures);
                    var page = ledger.GetGlobal(cursor, OutcomeFilter.All);
                    if (page.Items.Count == 0) break;
                    cursor = page.NextCursor;
                    Require(pageIndex < 99, "Thousand-row pagination did not terminate.");
                }
            }

            foreach (int count in new[] { 0, 1, 31, 32, 1000, 10000 })
            foreach (int grouping in new[] { 0, 1, 2 })
            foreach (int order in new[] { 0, 1, 2 })
            {
                // Small-path controls do not need repeated identical order/group cases.
                if (count < 32 && (grouping != 0 || order != 0)) continue;
                state.CompactedMemories = Corpus(count, grouping, order);
                if (count >= 1000) VerifyEntireCanonicalMask(ledger, state.CompactedMemories);
                UnityEngine.Debug.Log($"CANONICAL_QUERY_MEASURE C={count} grouping={grouping} order={order}");
                foreach (int limit in new[] { 20, 200 })
                foreach (bool middle in new[] { false, true })
                {
                    OutcomeCursor cursor = middle ? new OutcomeCursor(Math.Max(1, count / 2), limit) : OutcomeCursor.FirstPage(limit);
                    Compare(ledger, cursor, OutcomeFilter.All, 0, ref comparisons, ref failures);
                    report.Add(Measure(ledger, count, grouping, order, limit, middle, cursor));
                }
            }
            // These controls retain the no-index path even with a large compacted list.
            state.CompactedMemories = Corpus(10000, 0, 0);
            foreach (var control in new[] { "no-cursor-candidate", "exclude-compacted", "entity", "operation", "filter-rejects-all" })
                report.Add(MeasureControl(ledger, control));
            foreach (int grouping in new[] { 0, 1, 2 })
            {
                state.CompactedMemories = Corpus(10000, grouping, 0);
                report.Add(MeasureIndexLiveBytes(state.CompactedMemories));
            }
        }
        finally
        {
            StateField.SetValue(ledger, state);
            state.CompactedMemories = original;
        }
        return JsonConvert.SerializeObject(new { result = "PASS", comparisons, matchedFailures = failures,
            corpus = "Detached synthetic query roots, with two officially published exact rows; not a compaction/save benchmark.",
            allocationMeasured = false, allocationBytes = -1,
            samples = report, checksum = consumed }, Formatting.Indented);
    }

    public static void VerifyOfficialLedger(GameplayOutcomeLedger ledger)
    {
        int comparisons = 0, failures = 0;
        string before = JsonConvert.SerializeObject(ledger.CaptureGameplayOutcomes());
        CheckQueries(ledger, ref comparisons, ref failures, paginate: true);
        Require(failures == 0, "Official ledger query unexpectedly failed.");
        Require(before == JsonConvert.SerializeObject(ledger.CaptureGameplayOutcomes()), "Official queries changed saved state.");
    }

    public static string VerifyPageMaterialization(GameplayOutcomeLedger ledger)
    {
        var state = (GameplayOutcomeLedgerRuntimeState)StateField.GetValue(ledger);
        var original = state.CompactedMemories;
        int comparisons = 0, failures = 0;
        var timings = new List<object>();
        try
        {
            foreach (int count in new[] { 0, 1, 20, 21, 64, 201 })
            foreach (int order in new[] { 0, 1 })
            foreach (int grouping in new[] { 0, 1 })
            {
                state.CompactedMemories = Corpus(count, grouping, order);
                CheckMaterialization(ledger, ref comparisons, ref failures);
            }
            foreach (int position in new[] { 0, 19, 20, 63 })
            foreach (int brokenKind in new[] { 0, 1, 2, 3, 4, 5 })
            {
                var rows = Corpus(64, 0, 0);
                if (brokenKind == 0) rows[position].metrics.Add(null);
                if (brokenKind == 1) rows[position].provenance.Add(null);
                if (brokenKind == 2) rows[position].facts.Add(null);
                if (brokenKind == 3) rows[position].participants.Add(null); // Allowed by the original clone.
                if (brokenKind == 4) { rows[position].metrics = null; rows[position].provenance = null;
                    rows[position].facts = null; rows[position].participants = null; rows[position].tags = null; }
                if (brokenKind == 5) rows[position] = null;
                state.CompactedMemories = rows;
                CheckMaterialization(ledger, ref comparisons, ref failures);
            }
            var edges = Corpus(64, 0, 2);
            foreach (string id in new[] { null, "", " ", "A", "a", "한글😀" })
                edges.Add(Row(id, "edge-group:" + id, 10, "edge:" + id));
            edges.Add(Row("same", "same-group", 10, "first duplicate"));
            edges.Add(Row("same", "same-group", 10, "second duplicate"));
            var filteredBroken = Row("filtered-broken", "filtered-group", 10, "bad", "blocked");
            filteredBroken.metrics.Add(null); edges.Add(filteredBroken);
            state.CompactedMemories = edges;
            CheckMaterialization(ledger, ref comparisons, ref failures);
            foreach (int mode in new[] { 0, 1 })
                CompareMaterialization(ledger, OutcomeCursor.FirstPage(20),
                    new OutcomeFilter(new GameplayOutcomeTypeId("test.outcome"), default, null, 0, 0, true),
                    mode, ref comparisons, ref failures);
            state.CompactedMemories = null;
            CheckMaterialization(ledger, ref comparisons, ref failures);
            state.CompactedMemories = Corpus(64, 0, 0);
            string ownerBefore = Fingerprint(state);
            var returned = ledger.GetForEntity(Subject, OutcomeCursor.FirstPage(20), OutcomeFilter.All);
            Require(returned.Items.Count == 20, "Materialization fixture did not return20 rows.");
            Require(returned.Items is List<GameplayOutcomeQueryItem> list && list.Capacity == list.Count,
                "Large candidate backing array was retained by the returned page.");
            foreach (var item in returned.Items.Where(value => value.IsCompacted))
            {
                Require(!state.CompactedMemories.Any(value => ReferenceEquals(value, item.Compacted)), "Owner compacted row escaped.");
                item.Compacted.tags.Add("external mutation"); item.Compacted.metrics[0].sum = -123;
                item.Compacted.participants[0].displayText = "external mutation";
                item.Compacted.provenance[0].value = "external mutation"; item.Compacted.facts[0].value = "external mutation";
            }
            Require(ownerBefore == Fingerprint(state), "Returned page mutation reached the ledger owner.");
            foreach (int count in new[] { 0, 1, 20, 21, 1000, 10000 })
            {
                state.CompactedMemories = Corpus(count, 0, 0);
                foreach (int mode in new[] { 0, 1 })
                {
                    var cursor = OutcomeCursor.FirstPage(20);
                    CompareMaterialization(ledger, cursor, OutcomeFilter.All, mode, ref comparisons, ref failures);
                    timings.Add(new { count, mode = mode == 0 ? "global" : "entity", limit = 20,
                        timing = Timings(() => MaterializationQuery(ledger, true, cursor, OutcomeFilter.All, mode),
                            () => MaterializationQuery(ledger, false, cursor, OutcomeFilter.All, mode), count < 1000 ? 20 : 2) });
                }
            }
            state.CompactedMemories = Corpus(1000, 0, 2);
            foreach (int limit in new[] { 1, 20, 200 })
            {
                OutcomeCursor cursor = OutcomeCursor.FirstPage(limit);
                int total = 0;
                for (int guard = 0; guard < 1100; guard++)
                {
                    CompareMaterialization(ledger, cursor, OutcomeFilter.All, 1, ref comparisons, ref failures);
                    var page = ledger.GetForEntity(Subject, cursor, OutcomeFilter.All);
                    total += page.Items.Count;
                    if (page.Items.Count == 0) break;
                    Require(CursorText(cursor) != CursorText(page.NextCursor), "Materialized cursor failed to advance.");
                    cursor = page.NextCursor; Require(guard < 1099, "Materialization paging did not terminate.");
                }
                Require(total >= 1000, "Entity pagination lost compacted rows.");
            }
            var replacement = new GameplayOutcomeLedgerRuntimeState(state.RunId, state.WorldEpoch, state.Limits)
                { Revision = state.Revision, CompactedMemories = Corpus(64, 1, 1) };
            StateField.SetValue(ledger, replacement);
            CheckMaterialization(ledger, ref comparisons, ref failures);
            StateField.SetValue(ledger, state);
        }
        finally { StateField.SetValue(ledger, state); state.CompactedMemories = original; }
        return JsonConvert.SerializeObject(new { result = "PASS", comparisons, matchedFailures = failures, timings,
            checksum = consumed, allocationMeasured = false,
            scope = "Post-N02 eager oracle; full public pages/cursors, malformed rows outside page, null collections/participants, copies, bounded result backing array, same-revision root; official restore checked by caller." }, Formatting.Indented);
    }

    public static void VerifyOfficialMaterialization(GameplayOutcomeLedger ledger)
    {
        int comparisons = 0, failures = 0;
        string before = JsonConvert.SerializeObject(ledger.CaptureGameplayOutcomes());
        CheckMaterialization(ledger, ref comparisons, ref failures);
        Require(failures == 0 && before == JsonConvert.SerializeObject(ledger.CaptureGameplayOutcomes()),
            "Official page materialization failed or changed saved state.");
    }

    private static void CheckMaterialization(GameplayOutcomeLedger ledger, ref int comparisons, ref int failures)
    {
        foreach (var cursor in new[] { default, OutcomeCursor.FirstPage(1), OutcomeCursor.FirstPage(20), OutcomeCursor.FirstPage(200),
            new OutcomeCursor(11, 20), new OutcomeCursor(10, 2, "duplicate", true, 20) })
        foreach (var filter in new[] { OutcomeFilter.All, new OutcomeFilter(default, default, null, 0, 0, false),
            new OutcomeFilter(new GameplayOutcomeTypeId("absent"), default, null, 0, 0, true) })
        foreach (int mode in new[] { 0, 1, 2, 3, 4 })
            CompareMaterialization(ledger, cursor, filter, mode, ref comparisons, ref failures);
    }

    private static void CompareMaterialization(GameplayOutcomeLedger ledger, OutcomeCursor cursor, OutcomeFilter filter, int mode,
        ref int comparisons, ref int failures)
    {
        var state = (GameplayOutcomeLedgerRuntimeState)StateField.GetValue(ledger);
        string before = Fingerprint(state);
        string expected = Capture(() => MaterializationQuery(ledger, true, cursor, filter, mode), out bool expectedFailure);
        string actual = Capture(() => MaterializationQuery(ledger, false, cursor, filter, mode), out bool actualFailure);
        Require(expected == actual && expectedFailure == actualFailure, "Page materialization differs: " + mode + "/" + CursorText(cursor)
            + "\nexpectedFailure=" + expectedFailure + "; actualFailure=" + actualFailure + "\nexpected=" + expected + "\nactual=" + actual);
        Require(ReferenceEquals(state, StateField.GetValue(ledger)) && before == Fingerprint(state), "Materialization changed owner/root/revision.");
        comparisons++; if (expectedFailure) failures++;
    }

    private static GameplayOutcomeQueryPage MaterializationQuery(GameplayOutcomeLedger ledger, bool reference,
        OutcomeCursor cursor, OutcomeFilter filter, int mode)
    {
        if (mode == 0) return reference ? ledger.MaterializedReferenceGetGlobal(cursor, filter) : ledger.GetGlobal(cursor, filter);
        if (mode == 1 || mode == 2) return reference ? ledger.MaterializedReferenceGetForEntity(mode == 1 ? Subject : default, cursor, filter)
            : ledger.GetForEntity(mode == 1 ? Subject : default, cursor, filter);
        var operation = mode == 3 ? new GameplayOperationId("operation-1") : default;
        return reference ? ledger.MaterializedReferenceGetForOperation(operation) : ledger.GetForOperation(operation);
    }

    private static void CheckQueries(GameplayOutcomeLedger ledger, ref int comparisons, ref int failures, bool paginate)
    {
        foreach (var cursor in new[] { default, OutcomeCursor.FirstPage(1), OutcomeCursor.FirstPage(20), OutcomeCursor.FirstPage(200),
            new OutcomeCursor(11, 20), new OutcomeCursor(10, 2, "duplicate", true, 20), new OutcomeCursor(1, 20) })
        foreach (var filter in new[] { OutcomeFilter.All, new OutcomeFilter(default, default, null, 0, 0, false),
            new OutcomeFilter(new GameplayOutcomeTypeId("test.outcome"), default, null, 0, 50, true),
            new OutcomeFilter(default, new GameplayOutcomeTagId("selected"), null, 0, 50, true),
            new OutcomeFilter(default, default, GameplayOutcomeStatus.Failed, 0, 50, true) })
        foreach (int mode in new[] { 0, 1, 2, 3, 4 })
            Compare(ledger, cursor, filter, mode, ref comparisons, ref failures);
        if (!paginate) return;
        foreach (int limit in new[] { 1, 20, 200 })
        {
            OutcomeCursor cursor = OutcomeCursor.FirstPage(limit);
            for (int guard = 0; guard < 2000; guard++)
            {
                Compare(ledger, cursor, OutcomeFilter.All, 0, ref comparisons, ref failures);
                var page = ledger.GetGlobal(cursor, OutcomeFilter.All);
                if (page.Items.Count == 0) break;
                Require(CursorText(page.NextCursor) != CursorText(cursor), "Cursor failed to advance.");
                cursor = page.NextCursor;
                Require(guard < 1999, "Pagination exceeded its finite fixture bound.");
            }
        }
    }

    private static void Compare(GameplayOutcomeLedger ledger, OutcomeCursor cursor, OutcomeFilter filter, int mode,
        ref int comparisons, ref int failures)
    {
        var state = (GameplayOutcomeLedgerRuntimeState)StateField.GetValue(ledger);
        string before = Fingerprint(state);
        string expected = Capture(() => Query(ledger, true, cursor, filter, mode), out bool expectedFailure);
        string actual = Capture(() => Query(ledger, false, cursor, filter, mode), out bool actualFailure);
        Require(expected == actual, $"Canonical query differs: mode={mode}, C={state.CompactedMemories.Count}, cursor={CursorText(cursor)}\n{expected}\n{actual}");
        Require(expectedFailure == actualFailure && ReferenceEquals(state, StateField.GetValue(ledger)) && before == Fingerprint(state),
            "Query changed its root, revision, or compacted input.");
        comparisons++;
        if (expectedFailure) failures++;
    }

    private static GameplayOutcomeQueryPage Query(GameplayOutcomeLedger ledger, bool reference, OutcomeCursor cursor, OutcomeFilter filter, int mode)
    {
        if (mode == 0) return reference ? ledger.ReferenceGetGlobal(cursor, filter) : ledger.GetGlobal(cursor, filter);
        if (mode == 1 || mode == 2)
        {
            var entity = mode == 1 ? Subject : default;
            return reference ? ledger.ReferenceGetForEntity(entity, cursor, filter) : ledger.GetForEntity(entity, cursor, filter);
        }
        var operation = mode == 3 ? new GameplayOperationId("operation-1") : default;
        return reference ? ledger.ReferenceGetForOperation(operation) : ledger.GetForOperation(operation);
    }

    private static string Capture(Func<GameplayOutcomeQueryPage> query, out bool failure)
    {
        try
        {
            var page = query();
            failure = false;
            return JsonConvert.SerializeObject(page.Items) + "|" + CursorText(page.NextCursor) + "|" +
                string.Join(";", page.Items.Where(x => x.IsCompacted).Select(x =>
                    BitConverter.SingleToInt32Bits(x.Compacted.salience) + ":" + string.Join(",", x.Compacted.metrics.Select(m =>
                        BitConverter.DoubleToInt64Bits(m.sum) + "/" + BitConverter.DoubleToInt64Bits(m.minimum) + "/" + BitConverter.DoubleToInt64Bits(m.maximum)))));
        }
        catch (Exception exception) { failure = true; return exception.GetType().FullName + ":" + exception.Message; }
    }

    private static string CursorText(OutcomeCursor c) => JsonConvert.SerializeObject(new { c.BeforeSequenceExclusive, c.Limit, c.Kind, c.StableId, c.HasTieBreak });
    private static string Fingerprint(GameplayOutcomeLedgerRuntimeState state) => state.Revision + ":" + JsonConvert.SerializeObject(state.CompactedMemories);

    private static object Measure(GameplayOutcomeLedger ledger, int count, int grouping, int order, int limit, bool middle, OutcomeCursor cursor) =>
        new { count, grouping = new[] { "unique", "pairs", "single" }[grouping], order = new[] { "ascending", "reverse", "shuffle-7401" }[order], limit, middle,
            timing = Timings(() => ledger.ReferenceGetGlobal(cursor, OutcomeFilter.All), () => ledger.GetGlobal(cursor, OutcomeFilter.All), count < 1000 ? 20 : 1) };

    private static object MeasureControl(GameplayOutcomeLedger ledger, string control)
    {
        OutcomeCursor cursor = control == "no-cursor-candidate" ? new OutcomeCursor(1, 20) : OutcomeCursor.FirstPage(20);
        var filter = control == "exclude-compacted" ? new OutcomeFilter(default, default, null, 0, 0, false)
            : control == "filter-rejects-all" ? new OutcomeFilter(new GameplayOutcomeTypeId("absent"), default, null, 0, 0, true) : OutcomeFilter.All;
        int mode = control == "entity" ? 1 : control == "operation" ? 3 : 0;
        return new { control, timing = Timings(() => Query(ledger, true, cursor, filter, mode), () => Query(ledger, false, cursor, filter, mode), 1) };
    }

    private static object Timings(Func<GameplayOutcomeQueryPage> oldQuery, Func<GameplayOutcomeQueryPage> newQuery, int calls)
    {
        Consume(oldQuery()); Consume(newQuery());
        double[] before = new double[8], after = new double[8];
        for (int sample = 0; sample < 8; sample++)
        {
            if ((sample & 1) == 0) { before[sample] = Time(oldQuery, calls); after[sample] = Time(newQuery, calls); }
            else { after[sample] = Time(newQuery, calls); before[sample] = Time(oldQuery, calls); }
        }
        return new { callsPerSample = calls, beforeMs = before, afterMs = after };
    }

    private static double Time(Func<GameplayOutcomeQueryPage> query, int calls)
    {
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < calls; i++) Consume(query());
        timer.Stop(); return timer.Elapsed.TotalMilliseconds;
    }
    private static void Consume(GameplayOutcomeQueryPage page)
    {
        unchecked
        {
            consumed += page.Items.Count + page.NextCursor.BeforeSequenceExclusive;
            foreach (var item in page.Items) consumed += item.SortSequence + (item.IsCompacted ? item.Compacted.occurrenceCount : 0);
        }
    }

    private static object MeasureIndexLiveBytes(List<CompactedNarrativeMemorySnapshot> rows)
    {
        var build = typeof(GameplayOutcomeLedger).GetNestedType("CanonicalGlobalMemoryIndex", BindingFlags.NonPublic)
            .GetMethod("TryBuild", BindingFlags.Static | BindingFlags.NonPublic);
        object warm = build.Invoke(null, new object[] { rows }); GC.KeepAlive(warm); warm = null;
        long baseline = GC.GetTotalMemory(true);
        object index = build.Invoke(null, new object[] { rows });
        long live = GC.GetTotalMemory(true);
        GC.KeepAlive(index);
        return new { measure = "GC.GetTotalMemory(true) live retained delta; includes heap noise, excludes transient allocations and query clones", count = rows.Count,
            groups = rows.Select(x => x.sharedAggregateId).Distinct(StringComparer.Ordinal).Count(), baselineBytes = baseline, liveBytes = live, deltaBytes = live - baseline };
    }

    private static void VerifyEntireCanonicalMask(GameplayOutcomeLedger ledger, List<CompactedNarrativeMemorySnapshot> rows)
    {
        var type = typeof(GameplayOutcomeLedger).GetNestedType("CanonicalGlobalMemoryIndex", BindingFlags.NonPublic);
        var build = type.GetMethod("TryBuild", BindingFlags.Static | BindingFlags.NonPublic);
        var contains = type.GetMethod("ContainsMinimum", BindingFlags.Instance | BindingFlags.NonPublic);
        var reference = typeof(GameplayOutcomeLedger).GetMethod("ReferenceIsCanonicalGlobalMemory", BindingFlags.Instance | BindingFlags.NonPublic);
        object index = build.Invoke(null, new object[] { rows });
        Require(index != null, "Large nonnull fixture unexpectedly used the small/corrupt path.");
        for (int row = 0; row < rows.Count; row++)
            Require((bool)reference.Invoke(ledger, new object[] { row }) == (bool)contains.Invoke(index, new object[] { rows[row] }),
                "Full canonical mask differs at " + row);
    }

    private static List<CompactedNarrativeMemorySnapshot> Corpus(int count, int grouping, int order)
    {
        var rows = new List<CompactedNarrativeMemorySnapshot>(count);
        for (int i = 0; i < count; i++) rows.Add(Row("m" + i.ToString("D6"), "g" + (grouping == 0 ? i : grouping == 1 ? i / 2 : 0).ToString("D6"), i + 1, "payload-" + i));
        if (order == 1) rows.Reverse();
        if (order == 2)
        {
            var random = new Random(7401);
            for (int i = rows.Count - 1; i > 0; i--) { int j = random.Next(i + 1); (rows[i], rows[j]) = (rows[j], rows[i]); }
        }
        return rows;
    }

    private static CompactedNarrativeMemorySnapshot Row(string id, string aggregate, long sequence, string payload, string type = "test.outcome") => new()
    {
        memoryId = id, sharedAggregateId = aggregate, lastSequence = sequence, firstSequence = sequence,
        firstDay = 1, lastDay = 1, subjectKindId = "character", subjectId = "subject-a", outcomeTypeId = type,
        occurrenceCount = 1, signature = payload, salience = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)),
        tags = new List<string> { "selected" },
        participants = new List<GameplayOutcomeParticipantSnapshot> { new() { entityKindId = "character", entityId = "subject-a", displayText = payload } },
        provenance = new List<GameplayOutcomeProvenanceReferenceSnapshot> { new() { kindId = "test", value = payload } },
        metrics = new List<GameplayOutcomeMetricAggregateSnapshot> { new() { metricId = "amount", sum = -0d, minimum = double.Epsilon, maximum = 1.23456789012345d, sampleCount = 1 } },
        facts = new List<GameplayOutcomeFactSnapshot> { new() { factId = "detail", value = payload } }
    };
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
