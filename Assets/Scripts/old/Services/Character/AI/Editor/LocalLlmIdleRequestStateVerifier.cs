#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;

// Uses the real internal state through the same assembly boundary as the
// existing responsive-lane fixture. No queue component, transport, or model.
public static class LocalLlmIdleRequestStateVerifier
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static string Verify()
    {
        ResponsiveLlmLaneDebugScenarios.VerifyForBatch();
        EmptyReturnsAndState();
        RunningRetirementAndCompletion();
        PredicateExceptionPreservesMembership();
        OrdinaryAndExpiry();
        var state = new State();
        MethodInfo benchmark = typeof(LocalLlmIdleRequestStateVerifier)
            .GetMethod(nameof(BenchmarkTyped), BindingFlags.NonPublic | BindingFlags.Static)
            .MakeGenericMethod(state.RequestType);
        string timings = (string)benchmark.Invoke(null, new[] { state.Value });
        return "LOCAL_LLM_IDLE_STATE=PASS\n"
            + "focused_cases=4; existing_responsive_lane_fixture=PASS\n"
            + "covered=empty out-null and retained scheduler state; queued0/running1 retirement; completed predicate skip; slot release only at Finish; predicate exception; ordinary FIFO; exact expiry boundary\n"
            + "reused=R80 2/3/4 lanes, priority/fairness, dedicated limits, cancellation exactly once and running ownership\n"
            + "measurement=production-only; 8 alternating helper-order Stopwatch samples; bound typed delegates; no before/after speedup or allocation-byte claim\n"
            + timings;
    }

    private static void EmptyReturnsAndState()
    {
        var state = new State();
        int predicateCalls = 0;
        object former = state.Put(LocalLlmRequestProfiles.Persona, "empty:former",
            () => { predicateCalls++; return true; });
        Require(ReferenceEquals(state.Begin(false, 1), former), "Empty setup did not start ordinary work.");
        state.Finish(former);
        object[] scheduler = state.SchedulerSnapshot();
        IList first = state.Retired();
        foreach (bool separate in new[] { false, true })
            foreach (int slots in new[] { int.MinValue, 0, 1, 2, 3, 4, int.MaxValue })
                foreach (float now in new[] { float.NaN, float.NegativeInfinity, 0f, float.PositiveInfinity })
                {
                    Require(state.Begin(separate, slots, now, former) == null,
                        "Empty dispatch returned a stale out request.");
                    Require(ReferenceEquals(first, state.Retired()) && first.Count == 0,
                        "Empty retirement did not reuse its empty result.");
                    Require(state.Queued == 0 && state.Running == 0 && predicateCalls == 0,
                        "Empty helpers changed membership or called a former owner predicate.");
                    state.AssertScheduler(scheduler);
                }
    }

    private static void RunningRetirementAndCompletion()
    {
        var state = new State();
        int calls = 0, callbacks = 0;
        bool alive = true, mustThrow = false;
        object active = state.Put(LocalLlmRequestProfiles.CharacterSkillModuleSelection, "running:owner",
            () => { calls++; if (mustThrow) throw new InvalidOperationException("Completed owner predicate called."); return alive; },
            result => { Require(result.Status == LocalLlmRequestStatus.Cancelled, "Retirement changed result status."); callbacks++; });
        Require(ReferenceEquals(state.Begin(false, 1), active), "Running-only setup did not dispatch.");
        Require(state.Queued == 0 && state.Running == 1 && state.Retired().Count == 0 && calls == 1,
            "Running-only retirement skipped its live owner.");
        object[] scheduler = state.SchedulerSnapshot();
        Require(state.Begin(true, 4) == null && calls == 1,
            "Empty dispatch inspected the running owner or produced another request.");
        state.AssertScheduler(scheduler);
        alive = false;
        IList retired = state.Retired();
        Require(retired.Count == 1 && ReferenceEquals(retired[0], active) && calls == 2
            && state.IsRunning(active) && state.Contains("running:owner"),
            "Running-only retirement released the accepted slot/correlation.");
        Require(state.CompleteCancelled(active) && callbacks == 1, "Cancellation callback was not delivered once.");
        mustThrow = true;
        Require(state.Retired().Count == 0 && calls == 2 && !state.CompleteCancelled(active) && callbacks == 1,
            "Completed retirement rechecked its owner or repeated completion.");
        object waiting = state.Put(LocalLlmRequestProfiles.Persona, "running:waiting");
        Require(state.Begin(false, 1) == null && state.IsRunning(active),
            "Cancellation reused a running slot before execution Finish.");
        state.Finish(active);
        Require(ReferenceEquals(state.Begin(false, 1), waiting), "Finish did not release its slot.");
        state.Finish(waiting);
        Require(state.Queued == 0 && state.Running == 0 && state.Retired().Count == 0 && calls == 2,
            "Empty retirement retained or called its completed owner.");
    }

    private static void PredicateExceptionPreservesMembership()
    {
        var state = new State();
        var injected = new InvalidOperationException("A08 controlled owner failure");
        int calls = 0;
        bool fault = true;
        object request = state.Put(LocalLlmRequestProfiles.Persona, "predicate:throw",
            () => { calls++; if (fault) throw injected; return false; });
        Exception actual = null;
        try { state.Retired(); }
        catch (Exception error) { actual = error; }
        Require(ReferenceEquals(actual, injected) && calls == 1
            && state.Queued == 1 && state.Running == 0 && state.Contains("predicate:throw"),
            "Owner predicate exception was replaced or partially removed membership.");
        fault = false;
        IList retired = state.Retired();
        Require(calls == 2 && retired.Count == 1 && ReferenceEquals(retired[0], request)
            && state.Queued == 0 && !state.Contains("predicate:throw"),
            "A failed retirement could not retry its original queued request.");
        Require(state.Retired().Count == 0 && calls == 2,
            "Empty retirement called a detached throwing predicate.");
    }

    private static void OrdinaryAndExpiry()
    {
        var ordinary = new State();
        object first = ordinary.Put(LocalLlmRequestProfiles.Persona, "ordinary:first", enqueued: 0f);
        object second = ordinary.Put(LocalLlmRequestProfiles.Persona, "ordinary:second", enqueued: 0.1f);
        Require(ReferenceEquals(ordinary.Begin(false, 1, 1f), first), "Ordinary dispatch changed FIFO selection.");
        Require(ordinary.Begin(false, 1, 1f) == null, "Ordinary dispatch exceeded its running limit.");
        ordinary.Finish(first);
        Require(ReferenceEquals(ordinary.Begin(false, 1, 1f), second), "Ordinary waiting request did not resume.");
        ordinary.Finish(second);

        var expiry = new State();
        LocalLlmRequestProfile bubble = LocalLlmRequestProfiles.BubbleLine.WithMaxQueueAge(3f);
        object earliest = expiry.Put(bubble, "expiry:first", enqueued: 0f);
        object later = expiry.Put(bubble, "expiry:second", enqueued: 1f);
        object persistent = expiry.Put(LocalLlmRequestProfiles.Persona.WithMaxQueueAge(0f), "expiry:persistent");
        Require(expiry.Expired(3f).Count == 0, "Exact maximum queue age expired early.");
        IList expired = expiry.Expired(3.25f);
        Require(expired.Count == 1 && ReferenceEquals(expired[0], earliest)
            && expiry.Contains("expiry:second") && expiry.Contains("expiry:persistent"),
            "Expiry removed the wrong request or persistent work.");
        Require(expiry.Expired(4f).Count == 0, "Later request expired at its exact boundary.");
        expired = expiry.Expired(4.25f);
        Require(expired.Count == 1 && ReferenceEquals(expired[0], later)
            && expiry.Expired(float.PositiveInfinity).Count == 0
            && ReferenceEquals(expiry.Begin(false, 1, 10f), persistent),
            "Expiry changed strict age comparison or persistent dispatch.");
        expiry.Finish(persistent);
    }

    private delegate bool BeginRequest<T>(float now, int maximumRunning, out T request, bool separate);

    private static string BenchmarkTyped<T>(object state)
    {
        Type type = state.GetType();
        var take = (Func<IReadOnlyList<T>>)Delegate.CreateDelegate(
            typeof(Func<IReadOnlyList<T>>), state, type.GetMethod("TakeRetired", Members));
        var begin = (BeginRequest<T>)Delegate.CreateDelegate(
            typeof(BeginRequest<T>), state, type.GetMethod("TryBeginNext", Members));
        const int iterations = 10000;
        for (int warm = 0; warm < 256; warm++)
        {
            Require(take().Count == 0 && !begin(1f, 4, out T request, true)
                && ReferenceEquals(request, null), "Benchmark warmup did not use an empty production state.");
        }
        var takeTicks = new long[8];
        var beginTicks = new long[8];
        long takeChecksum = 0, beginChecksum = 0;
        for (int sample = 0; sample < 8; sample++)
        {
            if ((sample & 1) == 0) { MeasureTake(sample); MeasureBegin(sample); }
            else { MeasureBegin(sample); MeasureTake(sample); }
        }
        Require(takeChecksum == 8L * iterations && beginChecksum == takeChecksum,
            "Empty helper benchmark did not consume the expected real return values.");
        return "iterations_per_sample=" + iterations + "; stopwatch_frequency=" + Stopwatch.Frequency
            + "\nTakeRetired_ticks=" + string.Join(",", takeTicks)
            + "\nTryBeginNext_R80_4slot_ticks=" + string.Join(",", beginTicks)
            + "\nchecksum_each=" + takeChecksum.ToString(CultureInfo.InvariantCulture)
            + "\nallocation_bytes=NOT_MEASURED\n";

        void MeasureTake(int sample)
        {
            long start = Stopwatch.GetTimestamp();
            for (int index = 0; index < iterations; index++) takeChecksum += take().Count + 1;
            takeTicks[sample] = Stopwatch.GetTimestamp() - start;
        }
        void MeasureBegin(int sample)
        {
            long start = Stopwatch.GetTimestamp();
            for (int index = 0; index < iterations; index++)
            {
                bool began = begin(1f, 4, out T request, true);
                if (began || !ReferenceEquals(request, null)) throw new InvalidOperationException("Empty dispatch became active.");
                beginChecksum++;
            }
            beginTicks[sample] = Stopwatch.GetTimestamp() - start;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class State
    {
        private readonly Type type = typeof(LocalLlmRequestQueue).Assembly.GetType("LocalLlmRequestState", true);
        public readonly Type RequestType = typeof(LocalLlmRequestQueue).Assembly.GetType("LocalLlmQueuedRequest", true);
        public State() { Value = Activator.CreateInstance(type, nonPublic: true); }
        public object Value { get; }
        public int Queued => (int)type.GetProperty("QueuedCount", Members).GetValue(Value);
        public int Running => (int)type.GetProperty("RunningCount", Members).GetValue(Value);
        public object Put(LocalLlmRequestProfile profile, string correlation,
            Func<bool> alive = null, Action<LocalLlmResult> callback = null, float enqueued = 0f)
        {
            object request = Activator.CreateInstance(RequestType, new object[] {
                profile, "controlled idle-state input", "", 30f, enqueued, correlation, null, callback, false, 0, alive });
            object[] args = { request, 64, null };
            Require(Call("Admit", args).ToString() == "Accepted" && args[2] == null, "State admission failed.");
            return request;
        }
        public object Begin(bool separate, int slots, float now = 1f, object sentinel = null)
        {
            object[] args = { now, slots, sentinel, separate };
            bool began = (bool)Call("TryBeginNext", args);
            Require(began == (args[2] != null), "Dispatch out request and return disagree.");
            return args[2];
        }
        public IList Retired() => (IList)Call("TakeRetired");
        public IList Expired(float now) => (IList)Call("TakeExpired", now);
        public void Finish(object request) => Call("Finish", request);
        public bool IsRunning(object request) => (bool)Call("IsRunning", request);
        public bool Contains(string correlation) => (bool)Call("ContainsCorrelation", correlation);
        public bool CompleteCancelled(object request)
        {
            object[] args = { null };
            bool taken = (bool)RequestType.GetMethod("TryTakeCallback").Invoke(request, args);
            if (taken) ((Action<LocalLlmResult>)args[0])?.Invoke(
                new LocalLlmResult(LocalLlmRequestStatus.Cancelled, "", "", ""));
            return taken;
        }
        public object[] SchedulerSnapshot() => new[] { "affinity", "affinityBurst", "ephemeralBurst" }
            .Select(name => type.GetField(name, Members).GetValue(Value)).ToArray();
        public void AssertScheduler(object[] before) =>
            Require(before.SequenceEqual(SchedulerSnapshot()), "Empty helper reset affinity/fairness state.");
        private object Call(string name, params object[] arguments)
        {
            try { return type.GetMethod(name, Members).Invoke(Value, arguments); }
            catch (TargetInvocationException error) when (error.InnerException != null)
            { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
        }
    }
}
#endif
