#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using UnityEngine;

// Controlled request lifetimes, not model inference or formula-generation QA.
// Reflection only seeds requests and observes their owning queue/scratch storage.
public static class CharacterSkillRequestLifetimeVerifier
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static string Verify()
    {
        using var owners = new Owners();
        ReadyAndEmpty(owners);
        DelayAndCancel(owners);
        SubmissionLimitsAndLateCallback(owners);
        TerminalCallback(owners);
        TimeoutAndCircuit(owners);
        ProviderException(owners);
        ReentrantCircuitReturn(owners);
        return "CHARACTER_SKILL_REQUEST_LIFETIME=PASS\n"
            + "cases=7; public_entry=Tick,CancelRequests\n"
            + "scratch=count:0,non_null_backing_slots:0 after each outer Tick; final external cancellation also checked\n"
            + "covered=ready/empty return; future retry; last-owner cancellation; submissions 1/tick; concurrent 2; provider-result retry; late cancelled callback; fifth-failure terminal completion; timeout/circuit return; provider exception/recovery; nested circuit return and ordered side effects\n"
            + "preserved=pending request identity and retry fields; owner pending keys; cancellation identity; callback result states; outer scratch snapshot until outer exit\n"
            + "scope=controlled in-memory Editor fixtures; no model, GC reachability claim, timing benchmark, or successful formula-generation certification\n";
    }

    private static void ReadyAndEmpty(Owners owners)
    {
        using var h = new Harness(owners);
        Request request = h.Add("ready", owners.First, ready: true);
        h.Service.Tick();
        Require(h.Service.PendingRequestCount == 0, "Ready request was not retired.");
        Require(request.Draft.isReady && request.Draft.presentationFailureCount == 0,
            "Ready retirement changed the completed result.");
        h.AssertScratchEmpty("ready return");
        h.Service.Tick();
        h.AssertScratchEmpty("empty return");
    }

    private static void DelayAndCancel(Owners owners)
    {
        using var h = new Harness(owners);
        Request request = h.Add("delayed", owners.First, nextAttempt: 100f);
        string before = JsonUtility.ToJson(request.Draft);
        h.Service.Tick();
        h.AssertPending(request, 1);
        Require(before == JsonUtility.ToJson(request.Draft)
            && request.Read<int>("attempts") == 0 && h.Runtime.Submitted.Count == 0,
            "A delayed request changed before its retry boundary.");
        h.AssertScratchEmpty("delayed return");
        h.Service.CancelRequests(owners.First);
        Require(h.Service.PendingRequestCount == 0 && request.Read<bool>("cancelled")
            && !request.Draft.requestSubmitted && !owners.First.GrowthState.pendingRequestKeys.Contains(request.Key)
            && h.Runtime.Cancelled.SequenceEqual(new[] { request.TransportKey }),
            "Final cancellation did not retire the exact pending request.");
        h.AssertScratchEmpty("last cancellation");
        h.Service.Tick();
        h.AssertScratchEmpty("cancelled empty return");
    }

    private static void SubmissionLimitsAndLateCallback(Owners owners)
    {
        using var h = new Harness(owners);
        Request first = h.Add("first", owners.First);
        Request second = h.Add("second", owners.First);
        Request third = h.Add("third", owners.First);
        h.Service.Tick();
        Require(h.Runtime.Submitted.SequenceEqual(new[] { first.TransportKey }) && h.InFlight == 1,
            "First Tick did not submit exactly one request.");
        h.AssertScratchEmpty("first submission");
        h.Service.Tick();
        Require(h.Runtime.Submitted.SequenceEqual(new[] { first.TransportKey, second.TransportKey })
            && h.InFlight == 2, "Second Tick did not fill exactly the second concurrent slot.");
        h.AssertScratchEmpty("second submission");
        h.Service.Tick();
        Require(h.Runtime.Submitted.Count == 2 && h.InFlight == 2,
            "Concurrent limit allowed a third accepted request.");
        h.AssertScratchEmpty("concurrency return");

        h.Runtime.Complete(first.TransportKey, Failed());
        h.AssertPending(first, 3);
        Require(first.Draft.presentationFailureCount == 1 && first.Read<int>("attempts") == 1
            && !first.Read<bool>("inFlight") && first.Read<float>("nextAttemptAt") > h.Clock.Time,
            "A failed provider result lost its delayed retry.");
        h.Service.Tick();
        Require(h.Runtime.Submitted.SequenceEqual(new[] {
                first.TransportKey, second.TransportKey, third.TransportKey }) && h.InFlight == 2,
            "Freed concurrency slot did not admit the next waiting request in order.");
        h.AssertScratchEmpty("retry and next submission");
        Action<LocalLlmResult> late = h.Runtime.Callback(second.TransportKey);
        h.Service.CancelRequests(owners.First);
        Require(h.Service.PendingRequestCount == 0 && !owners.First.GrowthState.pendingRequestKeys.Any(),
            "Cancellation left owner requests pending.");
        string secondBefore = JsonUtility.ToJson(second.Draft);
        late(Failed());
        Require(secondBefore == JsonUtility.ToJson(second.Draft) && h.Service.PendingRequestCount == 0,
            "A cancelled late callback changed or requeued its draft.");
        h.AssertScratchEmpty("late callback after cancellation");
    }

    private static void TerminalCallback(Owners owners)
    {
        using var h = new Harness(owners);
        Request request = h.Add("terminal", owners.First);
        request.Draft.presentationFailureCount = 4;
        request.Write("attempts", 4);
        h.Runtime.ImmediateResult = Failed();
        h.Service.Tick();
        Require(h.Runtime.Submitted.SequenceEqual(new[] { request.TransportKey })
            && h.Service.PendingRequestCount == 0
            && request.Draft.presentationFailureCount == 5
            && request.Draft.presentationState == CharacterSkillPresentationState.AwaitingNarrativeRetry
            && !request.Draft.requestSubmitted && request.Read<bool>("cancelled")
            && !request.Read<bool>("inFlight")
            && !owners.First.GrowthState.pendingRequestKeys.Contains(request.Key),
            "The final provider callback did not preserve terminal retry semantics.");
        h.AssertScratchEmpty("terminal completion during Tick");
        h.Service.Tick();
        h.AssertScratchEmpty("terminal empty return");
    }

    private static void TimeoutAndCircuit(Owners owners)
    {
        using var h = new Harness(owners);
        Request request = h.Add("timeout", owners.First);
        request.Write("inFlight", true);
        request.Write("submittedAt", 0f);
        h.Clock.Advance(h.Service.RequestTimeoutSeconds + 1f);
        h.Service.Tick();
        h.AssertPending(request, 1);
        Require(h.Service.IsProviderCircuitOpen && h.Service.ProviderCircuitTripCount == 1
            && !request.Read<bool>("inFlight") && request.Draft.presentationFailureCount == 1
            && request.Read<float>("nextAttemptAt") > h.Clock.Time,
            "Timeout lost its pending retry or failed to open the provider circuit.");
        h.AssertScratchEmpty("timeout early return");
        string before = JsonUtility.ToJson(request.Draft);
        h.Service.Tick();
        h.AssertPending(request, 1);
        Require(before == JsonUtility.ToJson(request.Draft)
            && h.Service.ProviderCircuitTripCount == 1 && h.Runtime.Submitted.Count == 0,
            "An open circuit resubmitted or altered its pending request.");
        h.AssertScratchEmpty("open circuit early return");
        h.Clock.Advance(h.Service.ProviderCircuitCooldownRemainingSeconds + 1f);
        h.Service.Tick();
        h.AssertPending(request, 1);
        Require(h.Runtime.Submitted.SequenceEqual(new[] { request.TransportKey })
            && request.Read<bool>("inFlight"), "Circuit recovery did not resume its original pending request.");
        h.AssertScratchEmpty("circuit recovery");
    }

    private static void ProviderException(Owners owners)
    {
        using var h = new Harness(owners);
        Request request = h.Add("throw", owners.First);
        var injected = new InvalidOperationException("N14 injected provider failure");
        h.Runtime.ResolveFailure = injected;
        Exception actual = null;
        try { h.Service.Tick(); }
        catch (Exception error) { actual = error; }
        Require(ReferenceEquals(actual, injected), "Tick swallowed or replaced the provider exception.");
        h.AssertPending(request, 1);
        Require(!request.Read<bool>("inFlight") && request.Read<int>("attempts") == 0
            && request.Draft.presentationFailureCount == 0,
            "Provider exception changed the unsubmitted pending request.");
        h.AssertScratchEmpty("exception finally");
        h.Runtime.ResolveFailure = null;
        h.Service.Tick();
        Require(h.Runtime.Submitted.Count == 1 && request.Read<bool>("inFlight"),
            "A failed outer Tick left the following Tick unable to submit.");
        h.AssertScratchEmpty("exception recovery");
    }

    private static void ReentrantCircuitReturn(Owners owners)
    {
        using var h = new Harness(owners);
        Request first = h.Add("outer-first", owners.First);
        Request cancelled = h.Add("outer-second", owners.Second);
        first.Draft.presentationFailureCount = 4;
        first.Write("attempts", 4);
        Request deferred = null;
        var order = new List<string>();
        h.Runtime.Events = order;
        h.Runtime.ImmediateResult = Failed();
        h.Runtime.OnResolve = () =>
        {
            order.Add("outer-provider");
            h.Service.CancelRequests(owners.Second);
            deferred = h.Add("new-during-outer", owners.Second, nextAttempt: 100f);
            Set(h.Service, "providerUnhealthyUntil", h.Clock.Time + 20f);
            order.Add("before-inner");
            h.Service.Tick();
            order.Add("after-inner");
            Require(h.Buffer.Count == 2
                && ReferenceEquals(h.Buffer[0], first.Value)
                && ReferenceEquals(h.Buffer[1], cancelled.Value),
                "Nested Tick cleared/replaced the still-running outer snapshot.");
            h.AssertPending(first, 2);
            Set(h.Service, "providerUnhealthyUntil", 0f);
        };
        h.Service.Tick();
        order.Add("outer-return");
        Require(order.SequenceEqual(new[] {
                "outer-provider", "cancel:" + cancelled.TransportKey,
                "before-inner", "after-inner", "submit:" + first.TransportKey,
                "completed:" + first.TransportKey, "outer-return" }),
            "Reentrant cancellation/completion side-effect order changed: " + string.Join(",", order));
        Require(first.Draft.presentationState == CharacterSkillPresentationState.AwaitingNarrativeRetry
            && cancelled.Read<bool>("cancelled") && !cancelled.Draft.requestSubmitted
            && deferred != null && deferred.Read<int>("attempts") == 0
            && !deferred.Read<bool>("inFlight") && deferred.Draft.presentationFailureCount == 0,
            "Nested Tick processed a newly queued request or lost original callback/cancellation state.");
        h.AssertPending(deferred, 1);
        h.AssertScratchEmpty("outer reentrant completion");
        h.Service.Tick();
        h.AssertPending(deferred, 1);
        h.AssertScratchEmpty("next deferred pass");
    }

    private static LocalLlmResult Failed() =>
        new LocalLlmResult(LocalLlmRequestStatus.Failed, "", "controlled N14 failure", "");

    private static object Get(object target, string name) =>
        RequireField(target.GetType(), name).GetValue(target);

    private static void Set(object target, string name, object value) =>
        RequireField(target.GetType(), name).SetValue(target, value);

    private static FieldInfo RequireField(Type type, string name) =>
        type.GetField(name, Fields) ?? throw new MissingFieldException(type.FullName, name);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Request
    {
        public Request(object value, CharacterSkillDraft draft)
        { Value = value; Draft = draft; }
        public object Value { get; }
        public CharacterSkillDraft Draft { get; }
        public string Key => Draft.requestKey;
        public string TransportKey => Read<string>("transportRequestKey");
        public T Read<T>(string field) => (T)Get(Value, field);
        public void Write(string field, object value) => Set(Value, field, value);
    }

    private sealed class Harness : IDisposable
    {
        private readonly Owners owners;
        private readonly IDictionary pending;
        public Harness(Owners owners)
        {
            this.owners = owners;
            Runtime = new ControlledRuntime();
            Clock = new MutableClock();
            Service = new CharacterSkillGenerationService(
                NarrativeRequestContextTestFixture.CreateEmpty(), owners, Runtime, Clock);
            pending = (IDictionary)Get(Service, "pending");
            Buffer = (IList)Get(Service, "tickBuffer");
        }
        public CharacterSkillGenerationService Service { get; }
        public ControlledRuntime Runtime { get; }
        public MutableClock Clock { get; }
        public IList Buffer { get; }
        public int InFlight => pending.Values.Cast<object>().Count(value => (bool)Get(value, "inFlight"));

        public Request Add(string key, CharacterProgression progression, float nextAttempt = 0f, bool ready = false)
        {
            var draft = new CharacterSkillDraft {
                requestKey = "n14:" + key, kind = CharacterSkillKind.Active,
                formulaVersion = 1, requestSubmitted = !ready, isReady = ready,
                ownerBinding = CharacterNarrativeRequestOwnerBinding.Capture(progression),
                frozenMechanics = new List<CharacterSkillInstance> {
                    new CharacterSkillInstance {
                        presentationId = "presentation:skill:" + new string('a', 64),
                        mechanicalDescription = "Controlled lifetime fixture."
                    }
                }
            };
            Require(draft.ownerBinding.Matches(progression, out _), "Fixture owner binding is incomplete.");
            Type type = typeof(CharacterSkillGenerationService).GetNestedType("PendingRequest", BindingFlags.NonPublic)
                ?? throw new MissingMemberException("CharacterSkillGenerationService.PendingRequest");
            object value = Activator.CreateInstance(type, nonPublic: true);
            Set(value, "progression", progression);
            Set(value, "draft", draft);
            Set(value, "nextAttemptAt", nextAttempt);
            Set(value, "transportRequestKey", "transport:" + key);
            Set(value, "preparedPrompt", "N14 controlled prompt: " + key);
            Set(value, "publicMaterial", owners.Material);
            pending.Add(draft.requestKey, value);
            if (!ready) progression.MarkGenerationRequestPending(draft.requestKey);
            return new Request(value, draft);
        }

        public void AssertPending(Request request, int expectedCount)
        {
            Require(Service.PendingRequestCount == expectedCount
                && pending.Contains(request.Key) && ReferenceEquals(pending[request.Key], request.Value)
                && request.Draft.requestSubmitted
                && ((CharacterProgression)Get(request.Value, "progression"))
                    .GrowthState.pendingRequestKeys.Contains(request.Key),
                "Pending request identity/owner was lost: " + request.Key);
        }

        public void AssertScratchEmpty(string boundary)
        {
            Require(Buffer.Count == 0, boundary + ": scratch count retained requests.");
            var array = (Array)Get(Buffer, "_items");
            int retained = 0;
            foreach (object item in array) if (item != null) retained++;
            Require(retained == 0, boundary + ": scratch backing storage retained " + retained + " requests.");
        }

        public void Dispose()
        {
            Runtime.ResolveFailure = null;
            Runtime.OnResolve = null;
            Runtime.Events = null;
            Service.CancelRequests(owners.First);
            Service.CancelRequests(owners.Second);
            Runtime.ReleaseCallbacks();
        }
    }

    private sealed class Owners : IDisposable, ICharacterSkillSystemSettingsProvider
    {
        private readonly List<GameObject> objects = new();
        public Owners()
        {
            try
            {
                Settings = EditorCharacterSkillSettingsFactory.CreateTransientDefaults();
                Settings.initialRetrySeconds = 1f;
                Settings.maximumRetrySeconds = 2f;
                First = CreateOwner("character:n14-first");
                Second = CreateOwner("character:n14-second");
                Material = NarrativePublicContextFactory.Build(
                    LocalLlmRequestProfiles.CharacterSkill.Id, "character:n14-first",
                    NarrativePublicSubjectKind.Character, "human", false, false,
                    new[] { new NarrativePublicEntityInput("character:n14-first",
                        NarrativePublicEntityKind.Character, "수명 검증자") },
                    new[] { new NarrativePublicFactInput("work", "work:n14",
                        "character:n14-first", "수명 검증자는 경험을 쌓았다.", 100,
                        publicSubjectId: "character:n14-first", outcome: "completed", lastDay: 1, count: 1,
                        eventData: new NarrativePublicEventInput("evidence:n14", "character:n14-first",
                            "character:n14-first", "work", "completed", 1, 1, null)) },
                    "n14:lifetime-fixture");
            }
            catch { Dispose(); throw; }
        }
        public CharacterSkillSystemSettingsSO Settings { get; }
        public CharacterProgression First { get; }
        public CharacterProgression Second { get; }
        public NarrativePublicContextMaterial Material { get; }

        private CharacterProgression CreateOwner(string id)
        {
            var go = new GameObject("N14 request owner " + id);
            objects.Add(go);
            go.AddComponent<SpriteRenderer>();
            CharacterActor actor = go.AddComponent<CharacterActor>();
            go.AddComponent<AbilityMove>();
            go.AddComponent<AbilityWork>();
            actor.EnsureRuntimeState();
            CharacterAiEditorTestDependencies.Inject(go);
            actor.Identity.SetPersistentId(id);
            Require(actor.Progression != null && !actor.IsDead,
                "N14 owner fixture did not create a living progression.");
            return actor.Progression;
        }

        public void Dispose()
        {
            foreach (GameObject go in objects)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            objects.Clear();
            if (Settings != null) UnityEngine.Object.DestroyImmediate(Settings);
        }
    }

    private sealed class MutableClock : IUiClock
    {
        public float Time { get; private set; }
        public float DeltaTime { get; private set; }
        public void Advance(float seconds)
        { DeltaTime = Mathf.Max(0f, seconds); Time += DeltaTime; }
    }

    private sealed class ControlledRuntime :
        ILocalLlmRuntimeProvider, ILocalLlmRuntime, ICorrelatedCharacterSkillLlmRuntime
    {
        private readonly Dictionary<string, Action<LocalLlmResult>> callbacks = new();
        public List<string> Submitted { get; } = new();
        public List<string> Cancelled { get; } = new();
        public List<string> Events { get; set; }
        public Exception ResolveFailure { get; set; }
        public Action OnResolve { get; set; }
        public LocalLlmResult? ImmediateResult { get; set; }

        public bool TryGetRuntime(out ILocalLlmRuntime runtime)
        {
            runtime = this;
            if (ResolveFailure != null) throw ResolveFailure;
            Action onResolve = OnResolve;
            OnResolve = null; // A callback may call CancelRequests, which resolves the provider again.
            onResolve?.Invoke();
            return true;
        }
        public ILocalLlmRuntime GetRequiredRuntime() => this;
        public bool GenerateCharacterSkillAsync(string requestKey, string prompt, Action<LocalLlmResult> callback)
        {
            Submitted.Add(requestKey);
            Events?.Add("submit:" + requestKey);
            if (ImmediateResult.HasValue)
            {
                callback(ImmediateResult.Value);
                Events?.Add("completed:" + requestKey);
            }
            else callbacks.Add(requestKey, callback);
            return true;
        }
        public void CancelCharacterSkillRequest(string requestKey)
        {
            Cancelled.Add(requestKey);
            Events?.Add("cancel:" + requestKey);
            callbacks.Remove(requestKey);
        }
        public Action<LocalLlmResult> Callback(string requestKey) => callbacks[requestKey];
        public void Complete(string requestKey, LocalLlmResult result)
        {
            Action<LocalLlmResult> callback = callbacks[requestKey];
            callbacks.Remove(requestKey);
            callback(result);
        }
        public void ReleaseCallbacks() => callbacks.Clear();
        public bool GenerateCharacterSkillAsync(string prompt, Action<LocalLlmResult> callback) =>
            throw new InvalidOperationException("N14 expects correlated skill dispatch.");
        public bool GeneratePersonaAsync(string prompt, Action<LocalLlmResult> callback) => false;
        public bool GenerateMacroGoalAsync(string prompt, Action<LocalLlmResult> callback) => false;
        public bool GenerateMoodImpulseAsync(string prompt, Action<LocalLlmResult> callback) => false;
        public bool GenerateSocialRumorAsync(string prompt, Action<LocalLlmResult> callback) => false;
        public bool GenerateFacilityEvolutionAsync(string prompt, Action<LocalLlmResult> callback) => false;
        public bool GenerateCharacterRecordAsync(string prompt, string originalText, Action<LocalLlmResult> callback) => false;
        public bool GenerateBubbleLineAsync(string prompt, string originalText, Action<LocalLlmResult> callback) => false;
    }
}
#endif
