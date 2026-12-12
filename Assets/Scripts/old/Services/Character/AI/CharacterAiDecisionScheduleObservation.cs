using System;

public enum CharacterAiRetryKind
{
    None = 0,
    CandidateEvaluation,
    PathSearch,
    FailureCooldown,
    DecisionRetry,
    ExecutorDeferred
}

public readonly struct CharacterAiDecisionScheduleObservation
{
    public CharacterAiDecisionScheduleObservation(
        bool isScheduled,
        float dueTime,
        float observedAt,
        CharacterAiRetryKind retryKind)
    {
        IsScheduled = isScheduled;
        DueTime = dueTime;
        ObservedAt = observedAt;
        RemainingSeconds = isScheduled
            ? Math.Max(0f, dueTime - observedAt)
            : 0f;
        RetryKind = isScheduled ? retryKind : CharacterAiRetryKind.None;
    }

    public bool IsScheduled { get; }
    public float DueTime { get; }
    public float ObservedAt { get; }
    public float RemainingSeconds { get; }
    public float OverdueSeconds => IsScheduled ? Math.Max(0f, ObservedAt - DueTime) : 0f;
    public CharacterAiRetryKind RetryKind { get; }
    public bool IsRetry => IsScheduled && RetryKind != CharacterAiRetryKind.None;
    public static CharacterAiDecisionScheduleObservation Unscheduled => default;
}

