using System;
using DungeonStory.Foundation;
using TMPro;
using UnityEngine;
using VContainer;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
[RequireComponent(typeof(CharacterActor))]
[RequireComponent(typeof(CharacterLog))]
public sealed class CharacterDialogueRuntime : MonoBehaviour
{
    [SerializeField] private Vector3 localOffset = new Vector3(0f, 1.75f, 0f);
    [SerializeField] private float visibleDuration = 2.5f;
    [SerializeField] private float minSecondsBetweenRequests = 1.5f;
    [SerializeField] private TextMeshPro text;
    [SerializeField] private string lastBubbleLine;
    [FormerlySerializedAs("lastGeneratedBubbleLine")]
    [SerializeField] private string lastAuthoredBubbleLine;
    [SerializeField] private string lastError;

    private CharacterActor actor;
    private CharacterLog characterLog;
    private CharacterVisual visual;
    private float visibleUntil;
    private float nextRequestTime;
    private int nextHiddenRefreshFrame;
    private ICharacterAiSchedulingService aiSchedulingService;
    private ICharacterDialogueBubbleFactory bubbleFactory;
    private IGameClock gameClock;
    private IDynamicFrameWorkBudget frameWorkBudget;
    private CharacterBubbleTemplateBank templates;
    private bool runtimeInjected;
    private bool logSubscribed;
    public int SuppressedOffscreenBubbleCount { get; private set; }
    public int AuthoredBubbleCount { get; private set; }
    public int UnselectedBubbleCount { get; private set; }
    public string LastTemplateKey => templates?.LastKey ?? string.Empty;

    public string LastBubbleLine => lastBubbleLine;
    public string LastAuthoredBubbleLine => lastAuthoredBubbleLine;
    public string LastError => lastError;

    [Inject]
    public void ConstructCharacterDialogueRuntime(
        ICharacterNarrativeTextQuery narrativeText,
        ICharacterAiSchedulingService aiSchedulingService,
        ICharacterDialogueBubbleFactory bubbleFactory,
        IGameClock gameClock,
        IDynamicFrameWorkBudget frameWorkBudget)
    {
        templates = new CharacterBubbleTemplateBank(narrativeText, GetInstanceID());
        this.aiSchedulingService = aiSchedulingService
            ?? throw new ArgumentNullException(nameof(aiSchedulingService));
        this.bubbleFactory = bubbleFactory
            ?? throw new ArgumentNullException(nameof(bubbleFactory));
        this.gameClock = gameClock
            ?? throw new ArgumentNullException(nameof(gameClock));
        this.frameWorkBudget = frameWorkBudget;
        runtimeInjected = true;
        TrySubscribeToLog();
    }

    private void Awake()
    {
        EnsureRuntimeReferences();
    }

    private void OnEnable()
    {
        EnsureRuntimeReferences();
        nextHiddenRefreshFrame = (gameClock != null ? gameClock.FrameCount : 0)
            + Mathf.Abs(actor != null ? actor.GetInstanceID() : GetInstanceID()) % 8;
        TrySubscribeToLog();
    }

    private void OnDisable()
    {
        UnsubscribeFromLog();

        if (text != null)
        {
            text.gameObject.SetActive(false);
        }
    }

    internal void PrepareForScopeTeardown()
    {
        UnsubscribeFromLog();
        HideLine();
    }

    private void TrySubscribeToLog()
    {
        if (logSubscribed
            || !runtimeInjected
            || !isActiveAndEnabled
            || characterLog == null)
        {
            return;
        }

        characterLog.OnLogAdded += OnLogAdded;
        logSubscribed = true;
    }

    private void UnsubscribeFromLog()
    {
        if (!logSubscribed)
        {
            return;
        }

        characterLog.OnLogAdded -= OnLogAdded;
        logSubscribed = false;
    }

    private void LateUpdate()
    {
        if (text == null)
        {
            return;
        }

        bool currentlyVisible = text.gameObject.activeSelf;
        if (!currentlyVisible
            && gameClock != null
            && gameClock.FrameCount < nextHiddenRefreshFrame)
        {
            return;
        }

        if (!currentlyVisible
            && frameWorkBudget != null
            && !frameWorkBudget.CanStart(
                DynamicFrameWorkDomain.Presentation))
        {
            nextHiddenRefreshFrame = gameClock.FrameCount + 1;
            return;
        }

        if (gameClock == null || aiSchedulingService == null)
        {
            EnsureRuntimeReferences();
        }

        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        nextHiddenRefreshFrame = gameClock.FrameCount + 8;
        if (gameClock.Time > visibleUntil
            || !RequireAiSchedulingService().ShouldShowCharacterFeedback(actor))
        {
            text.gameObject.SetActive(false);
            ReportPresentationWork(started);
            return;
        }

        text.transform.localPosition = GetLocalOffset();
        ReportPresentationWork(started);
    }

    private void ReportPresentationWork(long started)
    {
        if (frameWorkBudget == null)
        {
            return;
        }

        frameWorkBudget.ReportConsumed(
            DynamicFrameWorkDomain.Presentation,
            (System.Diagnostics.Stopwatch.GetTimestamp() - started)
            * 1000.0
            / System.Diagnostics.Stopwatch.Frequency);
    }

    public void ShowLine(string line)
    {
        EnsureRuntimeReferences();
        if (string.IsNullOrWhiteSpace(line)
            || !RequireAiSchedulingService().ShouldShowCharacterFeedback(actor))
        {
            return;
        }

        EnsureText();
        lastBubbleLine = line.Trim();
        text.text = lastBubbleLine;
        text.gameObject.SetActive(true);
        visibleUntil = gameClock.Time + Mathf.Max(0.1f, visibleDuration);
    }

    private static readonly Unity.Profiling.ProfilerMarker ActivityDialogueMarker = new("ActivityLog.Observer.Dialogue");

    private void OnLogAdded(CharacterLogEntry entry)
    {
        using var observation = ActivityDialogueMarker.Auto();
        EnsureRuntimeReferences();
        // Ability shutdown can publish one last activity after the scene scope
        // has begun disposal and before OnDisable unsubscribes this listener.
        // Dialogue is presentation-only, so suppress that teardown event when
        // its injected runtime authority is no longer available.
        if (!isActiveAndEnabled
            || !runtimeInjected
            || gameClock == null
            || aiSchedulingService == null
            || actor == null
            || gameClock.Time < nextRequestTime
            || !ShouldRequestBubble(entry))
        {
            return;
        }

        if (!RequireAiSchedulingService().ShouldShowCharacterFeedback(actor))
        {
            SuppressedOffscreenBubbleCount++;
            return;
        }
        float mood = actor.Stats != null ? actor.Stats.Mood : 50f;
        float patience = actor.TryGetComponent(out CustomerPersonaRuntime persona) && persona.Persona != null
            ? persona.Persona.patienceMultiplier : 1f;
        CharacterBreakdownKind breakdown = CharacterBreakdownKind.None;
        if (actor.DeprivationQuery != null
            && actor.DeprivationQuery.TryGetDisplayState(actor, out var state)
            && state.BreakdownActive)
            breakdown = state.BreakdownKind;
        if (!templates.TryBuildLine(entry.Activity, mood, patience, breakdown, out string line))
        {
            UnselectedBubbleCount++;
            return;
        }
        lastError = string.Empty;
        lastAuthoredBubbleLine = line;
        AuthoredBubbleCount++;
        ShowLine(line);
        nextRequestTime = gameClock.Time + Mathf.Max(minSecondsBetweenRequests, visibleDuration);
    }

    private ICharacterAiSchedulingService RequireAiSchedulingService()
    {
        return aiSchedulingService
            ?? throw new InvalidOperationException($"{nameof(CharacterDialogueRuntime)} requires {nameof(ICharacterAiSchedulingService)} injection.");
    }

    private void HideLine()
    {
        lastBubbleLine = string.Empty;
        lastAuthoredBubbleLine = string.Empty;
        visibleUntil = 0f;
        if (text != null)
        {
            text.gameObject.SetActive(false);
        }
    }

    private static bool ShouldRequestBubble(CharacterLogEntry entry)
    {
        return entry.Activity != null
            && entry.Activity.VisibleToPlayer
            && entry.Activity.BubbleEligible;
    }

    private void EnsureText()
    {
        if (text != null)
        {
            return;
        }

        text = RequireBubbleFactory().Create(transform);
    }

    private Vector3 GetLocalOffset()
    {
        EnsureRuntimeReferences();
        if (visual == null)
        {
            return localOffset;
        }

        float y = Mathf.Max(localOffset.y, visual.GetVisualTopLocalY() + 0.75f);
        return new Vector3(localOffset.x, y, localOffset.z);
    }

    private ICharacterDialogueBubbleFactory RequireBubbleFactory()
    {
        return bubbleFactory
            ?? throw new InvalidOperationException(
                $"{nameof(CharacterDialogueRuntime)} requires {nameof(ICharacterDialogueBubbleFactory)} injection.");
    }

    private void EnsureRuntimeReferences()
    {
        if (actor == null)
        {
            actor = GetComponent<CharacterActor>();
        }

        if (characterLog == null)
        {
            characterLog = GetComponent<CharacterLog>();
        }

        if (visual == null)
        {
            visual = GetComponent<CharacterVisual>();
        }
    }

}
