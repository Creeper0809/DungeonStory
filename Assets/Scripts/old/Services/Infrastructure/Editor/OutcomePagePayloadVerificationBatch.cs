#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

public static class OutcomePagePayloadVerificationBatch
{
    private static readonly string[] Arrays = { "Participants", "Metrics", "Subjects", "InitialSubjects",
        "Tags", "Anchors", "InitialAnchors", "Provenance", "Facts" };
    private static readonly string[] Counts = { "ParticipantCount", "MetricCount", "SubjectCount", "InitialSubjectCount",
        "TagCount", "AnchorCount", "InitialAnchorCount", "ProvenanceCount", "FactCount" };
    private static string Output => Path.GetDirectoryName(DungeonPersistencePaths.Root);
    private static int checks;

    public static void RequestRawMeasurementsForBatch()
    {
        try { OutcomePagePayloadRawMeasurement.Start(); }
        catch (Exception error)
        { Write("outcome-page-raw-start-error.txt", error.ToString()); Debug.LogException(error); EditorApplication.Exit(1); }
    }

    internal static Action CreateRawOperation(string phase, bool after)
    {
        if (phase == "full-default-pool-lifetime") return CreateFullPoolOperation(after);
        if (phase == "resized-default-budget-lifetime") return CreateFullPoolOperation(after, previousBudget: true);
        if (phase == "default-pool-constructor") return () => {
            object value = after ? new GameplayOutcomeValuePagePool(GameplayOutcomeBufferLimits.Default)
                : (object)new EagerOutcomeValuePagePool(GameplayOutcomeBufferLimits.Default);
            GC.KeepAlive(value);
        };
        Pool pool = after ? new Current(GameplayOutcomeBufferLimits.Default) : new Original(GameplayOutcomeBufferLimits.Default);
        bool large = phase == "cold-first-large-rent" || phase == "warmed-large-rent-return" || phase == "prepared-large-promotion";
        var request = Request(large ? 33 : 1);
        if (phase == "cold-first-rent" || phase == "cold-first-large-rent")
            return () => Require(pool.Rent(request) && pool.LastIsLarge == large, "Raw cold rent storage class changed.");
        Require(pool.Rent(request), "Raw setup rent failed.");
        Require(pool.LastIsLarge == large, "Raw setup storage class changed.");
        if (phase == "warmed-rent-return" || phase == "warmed-large-rent-return")
        {
            Require(pool.ReturnLast(), "Raw warmup return failed.");
            return () => { for (int i = 0; i < 256; i++) Require(pool.Rent(request) && pool.ReturnLast(), "Raw warmed reuse failed."); };
        }
        Require(phase == "prepared-promotion" || phase == "prepared-large-promotion", "Unknown raw phase."); Fill(pool.Page); pool.Acknowledge();
        return () => Require(pool.Promote(), "Raw prepared promotion failed.");
    }

    private static Action CreateFullPoolOperation(bool after, bool previousBudget = false)
    {
        var limits = previousBudget && !after
            ? new GameplayOutcomeBufferLimits(retainedSmallPageCount: 4096)
            : GameplayOutcomeBufferLimits.Default;
        var indices = new int[Math.Max(limits.SmallPageCount, limits.LargePageCount)];
        var generations = new int[indices.Length]; var small = Request(); var large = Request(33);
        return () => {
            // Common adapter and all pool construction are included. Scratch
            // arrays and requests above are identical and outside both variants.
            Pool pool = after ? new Current(limits) : new Original(limits);
            for (int storage = 0; storage < 2; storage++)
            {
                bool useLarge = storage == 1;
                while ((useLarge ? pool.RetainedLargeFree : pool.RetainedSmallFree) > 0)
                {
                    int batch = Math.Min(useLarge ? limits.LargePageCount : limits.SmallPageCount,
                        useLarge ? pool.RetainedLargeFree : pool.RetainedSmallFree);
                    for (int i = 0; i < batch; i++)
                    {
                        Require(pool.Rent(useLarge ? large : small) && pool.LastIsLarge == useLarge, "Full materialization rent changed storage class.");
                        indices[i] = pool.Index; generations[i] = pool.Generation;
                    }
                    for (int i = 0; i < batch; i++)
                    {
                        pool.Index = indices[i]; pool.Generation = generations[i]; pool.Page = pool.Get(indices[i]);
                        pool.Acknowledge(); Require(pool.Promote() && pool.ReturnLast(), "Full materialization promotion/ordinary return failed.");
                    }
                }
            }
            Require(pool.SmallFree == limits.SmallPageCount && pool.LargeFree == limits.LargePageCount
                && pool.AllPayloadsPrepared, "Full lifecycle did not materialize every bounded slot or changed ordinary capacity.");
            GC.KeepAlive(pool);
        };
    }

    public static void RunForBatch()
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification
            && !EditorApplication.isPlayingOrWillChangePlaymode && !SceneManager.GetActiveScene().isDirty,
            "Payload verification requires a fresh owned isolated Editor.");
        string source = V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest(); int errors = 0;
        void Observe(string text, string stack, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors++; }
        Application.logMessageReceived += Observe;
        try
        {
            Directory.CreateDirectory(Output);
            var cases = new JArray(); ComparePool(cases); VerifyAllocationFailures(cases);
            JObject retainedSizing = VerifyRetainedPayloadSizing(cases);
            string collector = GameplayQueryCostCollector.VerifyControlled();
            Require(collector.StartsWith("QUERY_COST_COLLECTOR=PASS;", StringComparison.Ordinal), collector);
            JArray lifecycle = VerifyMaterialization();
            var direct = new GameplayOutcomeValuePage(1, 1, 1, 1, 1, 1, 1, false);
            Require(direct.PreparedPayload != null && direct.Facts.Length == 1, "Direct page constructor lost eager compatibility.");
            EvolutionInitialAnchorShapeDebugScenarios.VerifyForBatch();
            cases.Add("direct replay/shape-fixture constructor remains eager");
            Write("outcome-page-payload-pre-storage.json", new JObject { ["source"] = source,
                ["checks"] = checks, ["cases"] = cases, ["payloadLifecycle"] = lifecycle,
                ["retainedPayloadSizing"] = retainedSizing,
                ["stage"] = "pool/direct-shape checks completed; storage and timings still pending" }.ToString());
            string storage = GameplayOutcomeLedgerDebugScenarios.RunLedgerStorageContractsForBatch();
            Require(storage.StartsWith("PASS ", StringComparison.Ordinal), storage);
            string retainedBudget = GameplayOutcomeLedgerDebugScenarios.VerifyDefaultRetainedBudgetForBatch();
            long counterDelta = ProbeThreadAllocationCounter();
            bool counterSupported = counterDelta >= 4096;
            JArray timing = Benchmark(counterSupported);
            Require(errors == 0 && V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest() == source,
                "Console error or source change during payload verification.");
            Write("outcome-page-payload.json", new JObject { ["status"] = "PASS_OUTCOME_PAGE_POOL_STORAGE_AND_CPU",
                ["source"] = source, ["checks"] = checks, ["cases"] = cases, ["storageContracts"] = storage,
                ["defaultRetainedBudget"] = retainedBudget,
                ["rawCollectorControlledBoundaries"] = collector,
                ["measurements"] = timing, ["payloadLifecycle"] = lifecycle, ["explicitGcCollectCalled"] = false,
                ["retainedPayloadSizing"] = retainedSizing,
                ["existingDirectShapeFixturePassed"] = true,
                ["threadCounterPositiveControlPayloadBytes"] = 4096, ["threadCounterPositiveControlDelta"] = counterDelta,
                ["threadAllocationCounterSupported"] = counterSupported,
                ["operationAllocationRequiresSeparateRawCalibration"] = true,
                ["scope"] = "Frozen eager pool oracle; fixed shapes, reservation/cancel/promotion/reuse/exhaustion, controlled allocation failures, public storage/query/retention/restore. CPU timing phases separate for small/default-large and a synthetic complete default pool lifetime; unsupported thread bytes are null. Operation bytes require calibrated raw metadata. No OS RAM/FPS claim." }.ToString());
            EditorApplication.Exit(0);
        }
        catch (Exception error) { Write("outcome-page-payload-error.txt", error.ToString()); Debug.LogException(error); EditorApplication.Exit(1); }
        finally { Application.logMessageReceived -= Observe; }
    }

    private static GameplayOutcomeBufferLimits Limits() => new GameplayOutcomeBufferLimits(
        smallPageCount: 2, largePageCount: 1, smallParticipants: 1, smallMetrics: 1, smallSubjects: 1,
        smallTags: 1, smallAnchors: 1, smallProvenance: 1, smallFacts: 1,
        largeParticipants: 4, largeMetrics: 4, largeSubjects: 4, largeTags: 4, largeAnchors: 4,
        largeProvenance: 4, largeFacts: 4, retainedSmallPageCount: 3, retainedLargePageCount: 1);
    private static OutcomeWriteRequirements Request(int count = 1) => new OutcomeWriteRequirements(
        new GameplayResultKey("qa-payload", new GameplayOperationId("qa:payload"), 1, 0),
        new GameplayOutcomeTypeId("qa.payload"), 2, GameplayOutcomeStatus.Succeeded, 1, 3,
        count, count, count, count, count, count, count);

    private abstract class Pool
    {
        internal object Page, Detached;
        internal int Index, Generation, DetachedIndex, DetachedGeneration;
        internal abstract bool Rent(OutcomeWriteRequirements request);
        internal abstract bool Return(int index, int generation);
        internal abstract bool Promote();
        internal abstract object Get(int index);
        internal abstract int Addressable { get; }
        internal abstract int SmallFree { get; }
        internal abstract int LargeFree { get; }
        internal abstract int RetainedSmallFree { get; }
        internal abstract int RetainedLargeFree { get; }
        internal abstract bool LastIsLarge { get; }
        internal abstract bool AllPayloadsPrepared { get; }
        internal abstract void Acknowledge();
        internal bool ReturnLast() => Return(Index, Generation);
    }
    private sealed class Original : Pool
    {
        private readonly EagerOutcomeValuePagePool pool;
        internal Original(GameplayOutcomeBufferLimits limits) { pool = new EagerOutcomeValuePagePool(limits); }
        internal override bool Rent(OutcomeWriteRequirements request)
        { bool ok = pool.TryRent(request, out int index, out var page); Index = index; Page = page; Generation = page?.Generation ?? 0; return ok; }
        internal override bool Return(int index, int generation) => pool.Return(index, generation);
        internal override bool Promote()
        { bool ok = pool.TryPromotePublishedToDetached(Index, Generation, out int index, out var page); DetachedIndex = index; Detached = page; DetachedGeneration = page?.Generation ?? 0; return ok; }
        internal override void Acknowledge() => ((EagerOutcomeValuePage)Page).State = GameplayOutcomePageState.PublishedAcknowledged;
        internal override object Get(int index) => pool.Get(index);
        internal override int Addressable => pool.AddressableCount;
        internal override int SmallFree => pool.FreeSmallCount;
        internal override int LargeFree => pool.FreeLargeCount;
        internal override int RetainedSmallFree => pool.FreeRetainedSmallCount;
        internal override int RetainedLargeFree => pool.FreeRetainedLargeCount;
        internal override bool LastIsLarge => ((EagerOutcomeValuePage)Page).IsLarge;
        internal override bool AllPayloadsPrepared
        { get { for (int i = 0; i < pool.AddressableCount; i++) if (pool.Get(i).Participants == null) return false; return true; } }
    }
    private sealed class Current : Pool
    {
        internal readonly GameplayOutcomeValuePagePool Value;
        internal Current(GameplayOutcomeBufferLimits limits) { Value = new GameplayOutcomeValuePagePool(limits); }
        internal override bool Rent(OutcomeWriteRequirements request)
        { bool ok = Value.TryRent(request, out int index, out var page); Index = index; Page = page; Generation = page?.Generation ?? 0; return ok; }
        internal override bool Return(int index, int generation) => Value.Return(index, generation);
        internal override bool Promote()
        { bool ok = Value.TryPromotePublishedToDetached(Index, Generation, out int index, out var page); DetachedIndex = index; Detached = page; DetachedGeneration = page?.Generation ?? 0; return ok; }
        internal override void Acknowledge() => ((GameplayOutcomeValuePage)Page).State = GameplayOutcomePageState.PublishedAcknowledged;
        internal override object Get(int index) => Value.Get(index);
        internal override int Addressable => Value.AddressableCount;
        internal override int SmallFree => Value.FreeSmallCount;
        internal override int LargeFree => Value.FreeLargeCount;
        internal override int RetainedSmallFree => Value.FreeRetainedSmallCount;
        internal override int RetainedLargeFree => Value.FreeRetainedLargeCount;
        internal override bool LastIsLarge => ((GameplayOutcomeValuePage)Page).IsLarge;
        internal override bool AllPayloadsPrepared
        { get { for (int i = 0; i < Value.AddressableCount; i++) if (Value.Get(i).PreparedPayload == null) return false; return true; } }
    }

    private static void ComparePool(JArray cases)
    {
        var old = new Original(Limits()); var current = new Current(Limits());
        EqualMetadata(old, current);
        Require(PreparedCount(current.Value) == 0, "Constructor allocated unused payload groups.");
        Require(current.Value.Get(0).HasCapacity(Request()) && !current.Value.Get(0).HasCapacity(Request(4)), "Metadata shape capacity changed.");
        Require(old.Get(-1) == null && current.Get(-1) == null && current.Get(current.Addressable) == null, "Invalid slot lookup changed.");
        Require(!old.Rent(Request(5)) && !current.Rent(Request(5)) && PreparedCount(current.Value) == 0, "Oversized request allocated or rented.");
        cases.Add("constructor metadata and oversized/invalid slots preserve fixed bounds without payloads");
        var detached = new List<(int Index, int Generation)>();
        object[] firstArrays = null;
        for (int i = 0; i < 3; i++)
        {
            Require(old.Rent(Request()) && current.Rent(Request()), "Small rent failed.");
            Require(old.Index == current.Index && old.Generation == current.Generation, "LIFO slot or generation changed.");
            EqualPage(old.Page, current.Page); EqualMetadata(old, current);
            object[] arrays = Arrays.Select(name => Property(current.Page, name)).ToArray();
            if (firstArrays != null) Require(arrays.Zip(firstArrays, ReferenceEquals).All(x => x), "Warmed ordinary payload was replaced.");
            firstArrays = arrays;
            Fill(old.Page); Fill(current.Page); old.Acknowledge(); current.Acknowledge();
            if (i == 0)
            {
                Set(old.Page, "AnchorReservationActive", true); Set(current.Page, "AnchorReservationActive", true);
                Require(!old.Promote() && !current.Promote(), "Active anchor lease was promoted.");
                EqualPage(old.Page, current.Page);
                Set(old.Page, "AnchorReservationActive", false); Set(current.Page, "AnchorReservationActive", false);
            }
            Require(old.Promote() && current.Promote() && old.DetachedIndex == current.DetachedIndex
                && old.DetachedGeneration == current.DetachedGeneration, "Retained promotion changed.");
            EqualPage(old.Detached, current.Detached); EqualPage(old.Page, current.Page);
            Require(Arrays.All(name => !ReferenceEquals(Property(current.Page, name), Property(current.Detached, name))), "Ordinary and retained payloads alias.");
            detached.Add((current.DetachedIndex, current.DetachedGeneration));
            Require(!old.Return(old.Index, old.Generation + 1) && !current.Return(current.Index, current.Generation + 1), "Wrong generation returned a page.");
            Require(old.ReturnLast() && current.ReturnLast(), "Ordinary return failed.");
            EqualPage(old.Page, current.Page); EqualMetadata(old, current);
        }
        int prepared = PreparedCount(current.Value);
        Require(!old.Rent(Request()) && !current.Rent(Request()) && PreparedCount(current.Value) == prepared,
            "Retained exhaustion changed availability, allocated, or fell back to giant slabs.");
        EqualMetadata(old, current);
        cases.Add("small LIFO, current/initial rows, generation, active lease, retained promotion, reference clearing, reuse, and exhaustion match eager oracle");
        Require(old.Rent(Request(4)) && current.Rent(Request(4)), "Large rent failed.");
        EqualPage(old.Page, current.Page); Fill(old.Page); Fill(current.Page); old.Acknowledge(); current.Acknowledge();
        Require(old.Promote() && current.Promote(), "Large promotion failed."); EqualPage(old.Detached, current.Detached);
        detached.Add((current.DetachedIndex, current.DetachedGeneration));
        Require(old.ReturnLast() && current.ReturnLast(), "Large return failed.");
        foreach (var slot in detached)
        {
            Require(old.Return(slot.Index, slot.Generation) && current.Return(slot.Index, slot.Generation), "Retained return failed.");
            EqualPage(old.Get(slot.Index), current.Get(slot.Index));
            Require(!old.Return(slot.Index, slot.Generation) && !current.Return(slot.Index, slot.Generation), "Repeated return was accepted.");
        }
        Require(old.Rent(Request()) && current.Rent(Request()), "Reuse after retained release failed.");
        Set(old.Page, "Generation", int.MaxValue); Set(current.Page, "Generation", int.MaxValue);
        Require(old.Return(old.Index, int.MaxValue) && current.Return(current.Index, int.MaxValue), "Maximum generation return failed.");
        Require(old.Rent(Request()) && current.Rent(Request()) && current.Generation == 1 && old.Generation == 1, "Generation wrap changed.");
        EqualPage(old.Page, current.Page); EqualMetadata(old, current);
        cases.Add("large fixed shape, retained release/retry, repeated return rejection and generation wrap match eager oracle");
    }

    private static void VerifyAllocationFailures(JArray cases)
    {
        for (int failAt = 1; failAt <= 2; failAt++)
        {
            int calls = 0, target = failAt; bool armed = true;
            var sentinel = new OutOfMemoryException("controlled-before-payload-allocation");
            var pool = new GameplayOutcomeValuePagePool(Limits(), () => { if (++calls == target && armed) throw sentinel; });
            string before = Metadata(pool); int index = 99; GameplayOutcomeValuePage page = null; bool rejected = false;
            try { pool.TryRent(Request(), out index, out page); }
            catch (OutOfMemoryException error) { rejected = ReferenceEquals(error, sentinel); }
            Require(rejected && index == -1 && page == null && Metadata(pool) == before && PreparedCount(pool) == 0,
                "Payload allocation failure published partial buffers or changed reservation metadata.");
            armed = false;
            Require(pool.TryRent(Request(), out index, out page) && index == 1 && page.Generation == 1
                && PreparedCount(pool) == 2 && page.RetainedReservationSlot == 2, "Retry after failed preparation changed LIFO/generation/reservation.");
            cases.Add("controlled allocation failure " + failAt + " propagates unchanged; both payloads unpublished; metadata unchanged; retry succeeds");
        }
    }

    private static JObject VerifyRetainedPayloadSizing(JArray cases)
    {
        var limits = new GameplayOutcomeBufferLimits(smallPageCount: 1, largePageCount: 0,
            retainedSmallPageCount: 1, retainedLargePageCount: 0);
        bool armed = false; int allocations = 0;
        var sentinel = new OutOfMemoryException("controlled-retained-growth");
        var pool = new GameplayOutcomeValuePagePool(limits, () => {
            allocations++; if (armed) throw sentinel;
        });
        Require(pool.TryRent(Request(), out int index, out var page), "Tight retained setup rent failed.");
        var ordinaryPayload = page.PreparedPayload;
        int retainedIndex = limits.TotalPageCount + page.RetainedReservationSlot;
        var retained = pool.Get(retainedIndex);
        var first = retained.PreparedPayload;
        Require(first.Participants.Length == 1 && first.Metrics.Length == 1
            && first.InitialSubjects.Length == 1 && first.Tags.Length == 1
            && first.InitialAnchors.Length == 1 && first.Provenance.Length == 1 && first.Facts.Length == 1,
            "Immutable retained arrays did not use reservation counts.");
        Require(first.Subjects.Length == limits.SmallSubjects && first.Anchors.Length == limits.SmallAnchors,
            "Retained witness or live-anchor headroom was reduced.");
        int retainedElements = Arrays.Sum(name => ((Array)Property(retained, name)).Length);
        Fill(page); page.EvidenceRevision = 17;
        page.State = GameplayOutcomePageState.PublishedAcknowledged;
        Require(pool.TryPromotePublishedToDetached(index, page.Generation, out int detachedIndex, out var detached)
            && detachedIndex == retainedIndex && detached.InitialSubjectCount == 1 && detached.InitialAnchorCount == 1
            && detached.EvidenceRevision == 17,
            "Tight retained promotion lost initial rows.");
        JObject ordinaryRows = Snapshot(page), retainedRows = Snapshot(detached);
        ordinaryRows.Remove("IsDetached"); retainedRows.Remove("IsDetached");
        for (int row = 0; row < Arrays.Length; row++)
        {
            int count = (int)Field(page, Counts[row]);
            ordinaryRows[Arrays[row]] = new JArray(((JArray)ordinaryRows[Arrays[row]]).Take(count));
            retainedRows[Arrays[row]] = new JArray(((JArray)retainedRows[Arrays[row]]).Take(count));
        }
        Require(JToken.DeepEquals(ordinaryRows, retainedRows),
            "Tight retained promotion changed metadata or occupied current/initial rows.");
        Require(pool.Return(index, page.Generation) && pool.Return(detachedIndex, detached.Generation),
            "Tight retained release failed.");
        string metadata = Metadata(pool); bool rejected = false;
        armed = true;
        try { pool.TryRent(Request(2), out index, out page); }
        catch (OutOfMemoryException error) { rejected = ReferenceEquals(error, sentinel); }
        Require(rejected && index == -1 && page == null && Metadata(pool) == metadata
            && ReferenceEquals(first, retained.PreparedPayload),
            "Retained growth failure changed published payloads or reservation metadata.");
        armed = false;
        Require(pool.TryRent(Request(2), out index, out page)
            && ReferenceEquals(page.PreparedPayload, ordinaryPayload), "Ordinary warmed payload was replaced.");
        var grown = retained.PreparedPayload;
        Require(grown.Participants.Length == 2 && grown.Facts.Length == 2
            && grown.InitialSubjects.Length == 2 && grown.InitialAnchors.Length == 2
            && grown.Subjects.Length == limits.SmallSubjects && grown.Anchors.Length == limits.SmallAnchors,
            "Retained reuse did not grow before reservation or changed live headroom.");
        Require(pool.Return(index, page.Generation), "Grown retained cancellation failed.");
        int warmedAllocations = allocations;
        Require(pool.TryRent(Request(), out index, out page)
            && ReferenceEquals(retained.PreparedPayload, grown) && allocations == warmedAllocations,
            "Smaller retained reuse allocated or discarded warmed capacity.");
        Require(pool.Return(index, page.Generation), "Warmed retained cancellation failed.");

        var emptyPool = new GameplayOutcomeValuePagePool(limits);
        var zero = new OutcomeWriteRequirements(Request().ResultKey, Request().OutcomeTypeId,
            2, GameplayOutcomeStatus.Succeeded, 1, 3, 1, 0, 1, 0, 0, 0, 0);
        Require(emptyPool.TryRent(zero, out int emptyIndex, out var emptyPage), "Zero immutable rows could not rent.");
        var empty = emptyPool.Get(limits.TotalPageCount + emptyPage.RetainedReservationSlot).PreparedPayload;
        Require(empty.Metrics.Length == 0 && empty.Tags.Length == 0 && empty.InitialAnchors.Length == 0
            && empty.Provenance.Length == 0 && empty.Facts.Length == 0
            && empty.Subjects.Length == limits.SmallSubjects && empty.Anchors.Length == limits.SmallAnchors,
            "Empty immutable rows changed live headroom or allocated padded arrays.");
        Require(emptyPool.Return(emptyIndex, emptyPage.Generation), "Zero immutable row cancellation failed.");
        cases.Add("tight retained immutable rows; unchanged witness/live-anchor headroom; complete initial rows; growth failure atomicity; warmed reuse; empty immutable rows");
        return new JObject { ["oneRowRetainedElementSlots"] = retainedElements,
            ["ordinaryElementSlots"] = Arrays.Sum(name => ((Array)Property(pool.Get(0), name)).Length),
            ["currentSubjectsCapacity"] = first.Subjects.Length, ["currentAnchorsCapacity"] = first.Anchors.Length,
            ["growthFailurePreservesPayloadAndMetadata"] = true, ["warmedPayloadPreparationCalls"] = allocations - warmedAllocations };
    }

    private static long ProbeThreadAllocationCounter()
    {
        long before = GC.GetAllocatedBytesForCurrentThread(); var value = new byte[4096];
        long delta = GC.GetAllocatedBytesForCurrentThread() - before; GC.KeepAlive(value); return delta;
    }

    private static JArray Benchmark(bool counterSupported)
    {
        var result = new JArray(); var limits = GameplayOutcomeBufferLimits.Default; var request = Request();
        foreach (bool after in new[] { false, true })
        {
            Pool warm = after ? new Current(Limits()) : new Original(Limits());
            Require(warm.Rent(request), "Benchmark warmup rent failed."); warm.Acknowledge(); Require(warm.Promote(), "Benchmark warmup promotion failed.");
        }
        for (int pair = 0; pair < 6; pair++) for (int turn = 0; turn < 2; turn++)
        {
            bool after = (turn == 0) == ((pair & 1) == 0);
            object created = null;
            Measure("default-pool-constructor", pair, after, 1,
                () => { created = after ? new GameplayOutcomeValuePagePool(limits) : (object)new EagerOutcomeValuePagePool(limits); });
            GC.KeepAlive(created);
            created = null;
            Pool cold = after ? new Current(limits) : new Original(limits);
            Measure("cold-first-rent", pair, after, 1, () => Require(cold.Rent(request), "Cold rent failed."));
            cold.ReturnLast();
            Measure("warmed-rent-return", pair, after, 256, () => {
                for (int i = 0; i < 256; i++) Require(cold.Rent(request) && cold.ReturnLast(), "Warmed reuse failed."); });
            Require(cold.Rent(request), "Promotion setup rent failed."); Fill(cold.Page); cold.Acknowledge();
            Measure("prepared-promotion", pair, after, 1, () => Require(cold.Promote(), "Prepared promotion failed."));
            Require(cold.ReturnLast() && cold.Return(cold.DetachedIndex, cold.DetachedGeneration), "Promotion cleanup failed.");
            foreach (string phase in new[] { "cold-first-large-rent", "warmed-large-rent-return", "prepared-large-promotion", "full-default-pool-lifetime" })
                Measure(phase, pair, after, phase == "warmed-large-rent-return" ? 256 : 1, CreateRawOperation(phase, after));
        }
        if (counterSupported)
            Require(result.Where(x => ((string)x["phase"]).StartsWith("warmed-", StringComparison.Ordinal) || ((string)x["phase"]).StartsWith("prepared-", StringComparison.Ordinal))
                .All(x => (long)x["allocatedBytes"] == 0), "Calibrated thread counter found warmed allocation.");
        return result;

        void Measure(string phase, int pair, bool after, int operations, Action action)
        {
            int collections = GC.CollectionCount(0); long bytes = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
            action(); long ticks = Stopwatch.GetTimestamp() - start; bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            int collectionsDuring = GC.CollectionCount(0) - collections;
            result.Add(new JObject { ["phase"] = phase, ["pair"] = pair, ["variant"] = after ? "deferred" : "frozen-eager",
                ["operations"] = operations, ["allocatedBytes"] = counterSupported ? (JToken)new JValue(bytes) : JValue.CreateNull(),
                ["allocationMeasured"] = counterSupported, ["ms"] = ticks * 1000.0 / Stopwatch.Frequency,
                ["gcCollections"] = collectionsDuring });
        }
    }

    private static JArray VerifyMaterialization()
    {
        var pool = new GameplayOutcomeValuePagePool(Limits()); var rows = new JArray();
        Record("constructor", 0);
        var rented = new List<(int Index, int Generation)>();
        for (int i = 0; i < 3; i++)
        {
            Require(pool.TryRent(Request(), out int index, out var page), "Concurrent materialization rent failed.");
            rented.Add((index, page.Generation));
        }
        Record("three-concurrent-rents", 6);
        Require(!pool.TryRent(Request(), out _, out _), "Ordinary capacity saturation changed.");
        foreach (var slot in rented) Require(pool.Return(slot.Index, slot.Generation), "Cancellation return failed.");
        Record("all-three-cancelled", 6);
        var retained = new List<(int Index, int Generation)>();
        for (int i = 0; i < 3; i++)
        {
            Require(pool.TryRent(Request(), out int index, out var page), "Retained fill rent failed.");
            page.State = GameplayOutcomePageState.PublishedAcknowledged;
            Require(pool.TryPromotePublishedToDetached(index, page.Generation, out int target, out var detached), "Retained fill promotion failed.");
            retained.Add((target, detached.Generation)); Require(pool.Return(index, page.Generation), "Retained fill ordinary return failed.");
        }
        Record("every-logical-payload-materialized", 7);
        foreach (var slot in retained) Require(pool.Return(slot.Index, slot.Generation), "Retained materialization release failed.");
        Record("all-returned-buffers-reused", 7);
        return rows;

        void Record(string phase, int expected)
        {
            int ready = PreparedCount(pool); Require(ready == expected, "Payload preparation/return high-water accounting changed.");
            long elements = 0;
            for (int i = 0; i < pool.AddressableCount; i++)
            {
                var page = pool.Get(i); if (page.PreparedPayload == null) continue;
                foreach (string name in Arrays) elements += ((Array)Property(page, name)).Length;
            }
            rows.Add(new JObject { ["phase"] = phase, ["logicalPages"] = pool.AddressableCount,
                ["materializedPayloadGroups"] = ready, ["payloadArrays"] = ready * 9,
                ["payloadElementSlots"] = elements, ["digestArraysRemainEager"] = true });
        }
    }

    private static void Fill(object page)
    {
        ((GameplayOutcomeParticipant[])Property(page, "Participants"))[0] = new GameplayOutcomeParticipant(default,
            new GameplayRoleId("actor"), default, true, default);
        ((GameplayOutcomeMetric[])Property(page, "Metrics"))[0] = new GameplayOutcomeMetric(new GameplayMetricId("amount"), -0.125d, new GameplayMetricUnitId("count"), default);
        ((GameplayOutcomeSubjectLink[])Property(page, "Subjects"))[0] = new GameplayOutcomeSubjectLink(default, 0.625f, NarrativeMemoryTier.Episodic, true, false, 7, 3, 5, 9);
        ((GameplayOutcomeTagId[])Property(page, "Tags"))[0] = new GameplayOutcomeTagId("qa");
        ((GameplayOutcomeAnchorRow[])Property(page, "Anchors"))[0] = new GameplayOutcomeAnchorRow(default, new NarrativeEvidenceReference("qa", "initial"));
        ((GameplayOutcomeProvenanceReference[])Property(page, "Provenance"))[0] = new GameplayOutcomeProvenanceReference("qa", "source");
        ((GameplayOutcomeFact[])Property(page, "Facts"))[0] = new GameplayOutcomeFact(new GameplayOutcomeFactId("detail"), "payload-reference");
        foreach (string field in Counts.Where(x => !x.StartsWith("Initial", StringComparison.Ordinal))) Set(page, field, 1);
        page.GetType().GetMethod("CaptureImmutableRows").Invoke(page, null);
        ((GameplayOutcomeSubjectLink[])Property(page, "Subjects"))[0] = new GameplayOutcomeSubjectLink(default, 0.75f, NarrativeMemoryTier.Episodic, false, false, 8);
        ((GameplayOutcomeAnchorRow[])Property(page, "Anchors"))[0] = new GameplayOutcomeAnchorRow(default, new NarrativeEvidenceReference("qa", "current"));
        byte[] digest = (byte[])Property(page, "ImmutablePayloadDigest"); for (int i = 0; i < digest.Length; i++) digest[i] = (byte)(i + 1);
        Set(page, "HasImmutablePayloadDigest", true); Set(page, "ImmutablePayloadHash", "qa-immutable");
        Set(page, "DeliveryClockId", "qa-clock"); Set(page, "RecordedAbsoluteHour", 14L);
    }
    private static void EqualPage(object original, object current)
    { Require(JToken.DeepEquals(Snapshot(original), Snapshot(current)), "Page fields/payload differ from frozen eager oracle."); }
    private static JObject Snapshot(object value)
    {
        var result = new JObject();
        foreach (var field in value.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            result[field.Name] = field.GetValue(value) is object row ? JToken.FromObject(row) : JValue.CreateNull();
        foreach (var property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            result[property.Name] = JToken.FromObject(property.GetValue(value));
        // The frozen pre-revision oracle never changes evidence. Its original
        // corpus therefore expects zero; nonzero promotion is checked separately.
        if (value is EagerOutcomeValuePage) result["EvidenceRevision"] = 0L;
        return result;
    }
    private static void EqualMetadata(Pool old, Pool current)
    {
        Require(old.Addressable == current.Addressable && old.SmallFree == current.SmallFree && old.LargeFree == current.LargeFree
            && old.RetainedSmallFree == current.RetainedSmallFree && old.RetainedLargeFree == current.RetainedLargeFree, "Pool capacities/free counts changed.");
        for (int i = 0; i < old.Addressable; i++) foreach (string name in new[] { "Generation", "State", "RetainedReservationSlot" })
            Require(Equals(Field(old.Get(i), name), Field(current.Get(i), name)), "Free-slot metadata changed.");
    }
    private static string Metadata(GameplayOutcomeValuePagePool pool) => string.Join("|", pool.FreeSmallCount, pool.FreeLargeCount,
        pool.FreeRetainedSmallCount, pool.FreeRetainedLargeCount, string.Join(";", Enumerable.Range(0, pool.AddressableCount)
            .Select(i => pool.Get(i).Generation + ":" + pool.Get(i).State + ":" + pool.Get(i).RetainedReservationSlot)));
    private static int PreparedCount(GameplayOutcomeValuePagePool pool) => Enumerable.Range(0, pool.AddressableCount).Count(i => pool.Get(i).PreparedPayload != null);
    private static object Field(object value, string name) => value.GetType().GetField(name).GetValue(value);
    private static void Set(object value, string name, object field) => value.GetType().GetField(name).SetValue(value, field);
    private static object Property(object value, string name) => value.GetType().GetProperty(name).GetValue(value);
    private static void Write(string name, string text) { Directory.CreateDirectory(Output); using var writer = new StreamWriter(new FileStream(Path.Combine(Output, name), FileMode.CreateNew)); writer.Write(text); }
    private static void Require(bool condition, string message) { checks++; if (!condition) throw new InvalidOperationException(message); }
}
#endif
