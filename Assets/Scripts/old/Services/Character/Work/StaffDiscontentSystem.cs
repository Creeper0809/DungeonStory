using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VContainer;

public sealed class StaffDiscontentSnapshot
{
    public StaffDiscontentSnapshot(
        string staffId,
        string displayName,
        StaffDiscontentStage stage,
        StaffDiscontentOutcome outcome,
        float mood,
        int lowMoodDays,
        bool permanentLoss,
        bool departed,
        bool localRebellion,
        bool ownerThreat,
        bool isolated,
        bool suppressed,
        int lastProcessedAbsoluteDay = -1,
        int localRebellionDays = 0)
    {
        CharacterId typedStaffId = new CharacterId(staffId);
        if (!typedStaffId.IsValid
            || !string.Equals(
                typedStaffId.Value,
                staffId,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Staff ID must be non-empty and canonical.",
                nameof(staffId));
        }
        if (string.IsNullOrWhiteSpace(displayName)
            || !string.Equals(
                displayName,
                displayName.Trim(),
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Display name must be non-empty and canonical.",
                nameof(displayName));
        }
        if (!Enum.IsDefined(typeof(StaffDiscontentStage), stage)
            || !Enum.IsDefined(typeof(StaffDiscontentOutcome), outcome))
        {
            throw new ArgumentOutOfRangeException(
                nameof(stage),
                "Staff-discontent stage and outcome must be defined values.");
        }
        if (float.IsNaN(mood)
            || float.IsInfinity(mood)
            || mood < 0f
            || mood > 100f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(mood),
                "Mood must be finite and between 0 and 100.");
        }
        if (lowMoodDays < 0 || localRebellionDays < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lowMoodDays),
                "Low-mood day count cannot be negative.");
        }
        if (lastProcessedAbsoluteDay < -1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lastProcessedAbsoluteDay),
                "Last processed absolute day cannot be below -1.");
        }

        this.staffId = staffId;
        this.displayName = displayName;
        this.stage = stage;
        this.outcome = outcome;
        this.mood = mood;
        this.lowMoodDays = lowMoodDays;
        this.localRebellionDays = localRebellionDays;
        this.permanentLoss = permanentLoss;
        this.departed = departed;
        this.localRebellion = localRebellion;
        this.ownerThreat = ownerThreat;
        this.isolated = isolated;
        this.suppressed = suppressed;
        this.lastProcessedAbsoluteDay = lastProcessedAbsoluteDay;
    }

    public string staffId { get; }
    public string displayName { get; }
    public StaffDiscontentStage stage { get; }
    public StaffDiscontentOutcome outcome { get; }
    public float mood { get; }
    public int lowMoodDays { get; }
    public int localRebellionDays { get; }
    public bool permanentLoss { get; }
    public bool departed { get; }
    public bool localRebellion { get; }
    public bool ownerThreat { get; }
    public bool isolated { get; }
    public bool suppressed { get; }
    public int lastProcessedAbsoluteDay { get; }

    public string ToSummaryText()
    {
        return $"{displayName} / {stage} / 기분 {mood:0.#} / 저기분 {lowMoodDays}일";
    }
}

public sealed class StaffDiscontentRecord
{
    public StaffDiscontentRecord(string staffId, CharacterActor staff)
    {
        StaffId = staffId;
        DisplayName = StaffDiscontentService.GetStaffDisplayName(staff, staffId);
    }

    public static StaffDiscontentRecord FromSnapshot(StaffDiscontentSnapshot snapshot)
    {
        if (snapshot == null)
        {
            throw new ArgumentNullException(nameof(snapshot));
        }

        StaffDiscontentRecord record = new StaffDiscontentRecord(snapshot.staffId, null)
        {
            DisplayName = snapshot.displayName,
            Stage = snapshot.stage,
            LastMood = snapshot.mood,
            LowMoodDays = snapshot.lowMoodDays,
            LocalRebellionDays = snapshot.localRebellionDays,
            IsPermanentLoss = snapshot.permanentLoss,
            IsDeparted = snapshot.departed,
            IsInLocalRebellion = snapshot.localRebellion,
            IsOwnerThreat = snapshot.ownerThreat,
            IsIsolated = snapshot.isolated,
            IsSuppressed = snapshot.suppressed,
            LastProcessedAbsoluteDay = snapshot.lastProcessedAbsoluteDay
        };
        return record;
    }

    public string StaffId { get; }
    public string DisplayName { get; private set; }
    public StaffDiscontentStage Stage { get; private set; } = StaffDiscontentStage.Stable;
    public float LastMood { get; private set; } = 100f;
    public int LowMoodDays { get; private set; }
    public int LocalRebellionDays { get; private set; }
    public bool IsPermanentLoss { get; private set; }
    public bool IsDeparted { get; private set; }
    public bool IsInLocalRebellion { get; private set; }
    public bool IsOwnerThreat { get; private set; }
    public bool IsIsolated { get; private set; }
    public bool IsSuppressed { get; private set; }
    public int LastProcessedAbsoluteDay { get; private set; } = -1;

    public StaffDiscontentOutcome Update(
        CharacterActor staff,
        StaffDiscontentRules rules,
        int absoluteDay)
    {
        rules ??= StaffDiscontentRules.CreateDefault();
        if (absoluteDay < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(absoluteDay));
        }
        if (staff != null)
        {
            DisplayName = StaffDiscontentService.GetStaffDisplayName(staff, StaffId);
        }

        if (absoluteDay <= LastProcessedAbsoluteDay)
        {
            return StaffDiscontentOutcome.None;
        }
        LastProcessedAbsoluteDay = absoluteDay;

        if (IsPermanentLoss || IsSuppressed)
        {
            return StaffDiscontentOutcome.None;
        }

        LastMood = StaffDiscontentService.GetMood(staff);
        LowMoodDays = LastMood <= rules.lowMoodThreshold ? LowMoodDays + 1 : 0;
        StaffDiscontentStage previousStage = Stage;
        Stage = StaffDiscontentService.EvaluateStage(LastMood, LowMoodDays, rules);

        if (Stage == previousStage)
        {
            return StaffDiscontentOutcome.None;
        }

        return Stage == StaffDiscontentStage.LowSatisfaction
            ? StaffDiscontentOutcome.Warning : StaffDiscontentOutcome.None;
    }

    public bool MarkIsolated()
    {
        if (IsDeparted || IsSuppressed || !IsInLocalRebellion)
        {
            return false;
        }

        IsIsolated = true;
        IsOwnerThreat = false;
        return true;
    }

    public bool MarkSuppressed()
    {
        if (IsDeparted || IsSuppressed || !IsInLocalRebellion)
        {
            return false;
        }

        IsSuppressed = true;
        IsInLocalRebellion = false;
        IsOwnerThreat = false;
        IsPermanentLoss = true;
        return true;
    }

    public bool TryCalm(
        CharacterActor staff,
        StaffDiscontentRules rules,
        float negotiationMultiplier,
        out string failureReason,
        out bool moodApplied,
        out float resolvedMoodDelta)
    {
        rules ??= StaffDiscontentRules.CreateDefault();
        failureReason = string.Empty;
        moodApplied = false;
        resolvedMoodDelta = 0f;

        if (IsDeparted)
        {
            failureReason = "이미 이탈했습니다";
            return false;
        }

        if (IsPermanentLoss || IsInLocalRebellion)
        {
            failureReason = "이미 영구 손실 상태입니다";
            return false;
        }

        if (Stage == StaffDiscontentStage.Stable
            && (staff?.Stats == null || StaffDiscontentService.GetMood(staff) >= rules.lowMoodThreshold))
        {
            failureReason = "진정이 필요하지 않습니다";
            return false;
        }

        if (staff?.Stats != null)
        {
            float resolved = staff.ApplyMoodFactorBeforeOutcomeCommit(
                "management:calmed",
                "상담으로 진정됨",
                Mathf.Max(0f, rules.calmMoodRecovery)
                    * Mathf.Max(0f, negotiationMultiplier),
                240f,
                1,
                out moodApplied);
            if (moodApplied) resolvedMoodDelta = resolved;
        }
        LastMood = StaffDiscontentService.GetMood(staff);
        LowMoodDays = 0;
        Stage = StaffDiscontentService.EvaluateStage(LastMood, LowMoodDays, rules);
        return true;
    }

    public StaffDiscontentSnapshot ToSnapshot(StaffDiscontentOutcome outcome = StaffDiscontentOutcome.None)
    {
        return new StaffDiscontentSnapshot(
            StaffId,
            DisplayName,
            Stage,
            outcome,
            LastMood,
            LowMoodDays,
            IsPermanentLoss,
            IsDeparted,
            IsInLocalRebellion,
            IsOwnerThreat,
            IsIsolated,
            IsSuppressed,
            LastProcessedAbsoluteDay,
            LocalRebellionDays);
    }
}

public readonly struct StaffRebellionResponseResult
{
    public StaffRebellionResponseResult(
        bool success,
        StaffRebellionResponseType responseType,
        StaffDiscontentSnapshot snapshot,
        CharacterActor actor,
        string message)
    {
        Success = success;
        ResponseType = responseType;
        Snapshot = snapshot;
        Actor = actor;
        Message = message ?? string.Empty;
    }

    public bool Success { get; }
    public StaffRebellionResponseType ResponseType { get; }
    public StaffDiscontentSnapshot Snapshot { get; }
    public CharacterActor Actor { get; }
    public string Message { get; }
}

public sealed class StaffDiscontentState
{
    private Dictionary<string, StaffDiscontentRecord> records =
        new Dictionary<string, StaffDiscontentRecord>(StringComparer.Ordinal);

    public IReadOnlyCollection<StaffDiscontentRecord> Records => records.Values;
    public long OutcomeRevision { get; private set; }
    public long TransitionRevision { get; private set; }
    private StaffDiscontentObservationData responseObservation = new();
    private StaffDiscontentObservationData transitionObservation = new();
    public StaffDiscontentObservationData ResponseObservation => responseObservation.Clone();
    public StaffDiscontentObservationData TransitionObservation => transitionObservation.Clone();
    public bool HasPendingPublication => responseObservation.pending || transitionObservation.pending;
    public bool HasPendingNotification => responseObservation.notificationPending || transitionObservation.notificationPending;

    internal void RecordAppliedPublication(StaffDiscontentFactData fact, string key)
    {
        if (HasPendingPublication) throw new InvalidOperationException("staff-discontent-publication-pending");
        var observation = new StaffDiscontentObservationData
        { fact = fact.Clone(), publicationKey = key, pending = true, notificationPending = true };
        StaffDiscontentFactValues.ValidateObservation(observation, fact.kind, fact.revision);
        if (!records.TryGetValue(fact.after.staffId, out var record)
            || !StaffDiscontentFactValues.SameState(StaffDiscontentFactValues.Capture(record.ToSnapshot()), fact.after))
            throw new InvalidOperationException("staff-discontent-applied-state-conflict");
        if (fact.kind == StaffDiscontentFactKind.DailyTransition)
        { AdvanceTransitionRevision(fact.revision); transitionObservation = observation; }
        else { AdvanceOutcomeRevision(fact.revision); responseObservation = observation; }
    }

    internal void MarkPublicationDelivered(StaffDiscontentFactKind kind, string key)
    {
        var observation = kind == StaffDiscontentFactKind.DailyTransition ? transitionObservation : responseObservation;
        if (observation.fact == null || StaffDiscontentFactValues.IsEmpty(observation.fact) || observation.publicationKey != key)
            throw new InvalidOperationException("staff-discontent-publication-identity-conflict");
        observation.pending = false;
    }

    internal StaffDiscontentFactData TakePublicationNotification(StaffDiscontentFactKind kind)
    {
        var observation = kind == StaffDiscontentFactKind.DailyTransition ? transitionObservation : responseObservation;
        if (observation.pending || !observation.notificationPending) return null;
        observation.notificationPending = false;
        return observation.fact.Clone();
    }

    public long GetNextOutcomeRevision()
    {
        if (OutcomeRevision == long.MaxValue)
        {
            throw new InvalidOperationException(
                "Staff-discontent outcome revision is exhausted.");
        }
        return OutcomeRevision + 1L;
    }

    public void AdvanceOutcomeRevision(long expectedNextRevision)
    {
        if (expectedNextRevision != GetNextOutcomeRevision())
        {
            throw new InvalidOperationException(
                $"Staff-discontent outcome revision mismatch: current={OutcomeRevision}, next={expectedNextRevision}.");
        }
        OutcomeRevision = expectedNextRevision;
    }

    public long GetNextTransitionRevision()
    {
        if (TransitionRevision == long.MaxValue)
        {
            throw new InvalidOperationException(
                "Staff-discontent transition revision is exhausted.");
        }
        return TransitionRevision + 1L;
    }

    public void AdvanceTransitionRevision(long expectedNextRevision)
    {
        if (expectedNextRevision != GetNextTransitionRevision())
        {
            throw new InvalidOperationException(
                $"Staff-discontent transition revision mismatch: current={TransitionRevision}, next={expectedNextRevision}.");
        }
        TransitionRevision = expectedNextRevision;
    }

    public StaffDiscontentRecord ProcessStaff(
        CharacterActor staff,
        StaffDiscontentRules rules,
        int absoluteDay,
        out StaffDiscontentOutcome outcome)
    {
        outcome = StaffDiscontentOutcome.None;
        if (!StaffDiscontentService.IsTrackableStaff(staff))
        {
            return null;
        }

        string staffId = StaffDiscontentService.GetStaffId(staff);
        StaffDiscontentRecord record = GetOrCreate(staffId, staff);
        outcome = record.Update(staff, rules, absoluteDay);
        return record;
    }

    public bool TryGetRecord(CharacterActor staff, out StaffDiscontentRecord record)
    {
        record = null;
        if (!StaffDiscontentService.IsTrackableStaff(staff))
        {
            return false;
        }

        return records.TryGetValue(StaffDiscontentService.GetStaffId(staff), out record);
    }

    public bool TryGetRecord(string staffId, out StaffDiscontentRecord record)
    {
        record = null;
        return !string.IsNullOrWhiteSpace(staffId)
            && records.TryGetValue(staffId.Trim(), out record);
    }

    public bool IsPermanentLoss(CharacterActor staff)
    {
        return TryGetRecord(staff, out StaffDiscontentRecord record) && record.IsPermanentLoss;
    }

    public IReadOnlyList<StaffDiscontentSnapshot> CaptureSnapshots()
    {
        return records.Values
            .OrderBy(record => record.StaffId, StringComparer.Ordinal)
            .Select(record => record.ToSnapshot())
            .ToList();
    }

    internal Action CaptureCommandRollback(string staffId)
    {
        // A guarded command changes one staff record and the publication cursors.
        var savedRecord = records.TryGetValue(staffId, out var record)
            ? StaffDiscontentRecord.FromSnapshot(record.ToSnapshot()) : null;
        long responseRevision = OutcomeRevision, transitionRevision = TransitionRevision;
        var response = responseObservation.Clone();
        var transition = transitionObservation.Clone();
        return () =>
        {
            if (savedRecord == null) records.Remove(staffId);
            else records[staffId] = savedRecord;
            OutcomeRevision = responseRevision;
            TransitionRevision = transitionRevision;
            responseObservation = response;
            transitionObservation = transition;
        };
    }

    public void Restore(
        IEnumerable<StaffDiscontentSnapshot> savedRecords,
        long outcomeRevision = 0L,
        long transitionRevision = 0L,
        StaffDiscontentObservationData responseObservation = null,
        StaffDiscontentObservationData transitionObservation = null)
    {
        if (savedRecords == null)
        {
            throw new ArgumentNullException(nameof(savedRecords));
        }
        if (outcomeRevision < 0L)
        {
            throw new ArgumentOutOfRangeException(nameof(outcomeRevision));
        }
        if (transitionRevision < 0L)
        {
            throw new ArgumentOutOfRangeException(nameof(transitionRevision));
        }

        var response = responseObservation?.Clone() ?? new StaffDiscontentObservationData();
        var transition = transitionObservation?.Clone() ?? new StaffDiscontentObservationData();
        StaffDiscontentFactValues.ValidateObservation(response, StaffDiscontentFactKind.Response, outcomeRevision);
        StaffDiscontentFactValues.ValidateObservation(transition, StaffDiscontentFactKind.DailyTransition, transitionRevision);
        Dictionary<string, StaffDiscontentRecord> restored =
            new Dictionary<string, StaffDiscontentRecord>(StringComparer.Ordinal);
        foreach (StaffDiscontentSnapshot snapshot in savedRecords)
        {
            StaffDiscontentRecord record = StaffDiscontentRecord.FromSnapshot(snapshot);
            if (!restored.TryAdd(record.StaffId, record))
            {
                throw new InvalidOperationException($"Duplicate staff discontent ID '{record.StaffId}'.");
            }
        }

        foreach (var observation in new[] { response, transition })
        {
            if (StaffDiscontentFactValues.IsEmpty(observation.fact)) continue;
            if (!restored.TryGetValue(observation.fact.after.staffId, out var record)
                || observation.pending && !StaffDiscontentFactValues.SameState(StaffDiscontentFactValues.Capture(record.ToSnapshot()), observation.fact.after))
                throw new ArgumentException("staff-discontent-restored-observation-owner-conflict");
        }
        records = restored;
        OutcomeRevision = outcomeRevision;
        TransitionRevision = transitionRevision;
        this.responseObservation = response;
        this.transitionObservation = transition;
    }

    private StaffDiscontentRecord GetOrCreate(string staffId, CharacterActor staff)
    {
        if (!records.TryGetValue(staffId, out StaffDiscontentRecord record))
        {
            record = new StaffDiscontentRecord(staffId, staff);
            records[staffId] = record;
        }

        return record;
    }
}

public static class StaffDiscontentWorkSpeedAuthority
{
    public const string Schema = "staff-discontent-work-speed-authority@1";
    public const float MaximumMultiplier = 1f;

    public static float Resolve(
        StaffDiscontentStage stage,
        StaffDiscontentRules rules)
    {
        // Historical terminal records remain terminal. Current complaints act
        // through the mood owner, without a second stage-based speed penalty.
        return stage is StaffDiscontentStage.Departure or StaffDiscontentStage.LocalRebellion
            ? 0f : MaximumMultiplier;
    }

}

public static class StaffDiscontentService
{
    public static bool IsTrackableStaff(CharacterActor staff)
    {
        CharacterIdentity identity = staff != null ? staff.Identity : null;
        return staff != null
            && identity != null
            && !identity.IsOwner
            && identity.CharacterType == CharacterType.NPC
            && !string.IsNullOrWhiteSpace(identity.PersistentId)
            && staff.TryGetAbility(out AbilityWork _);
    }

    public static string GetStaffId(CharacterActor staff)
    {
        if (staff == null)
        {
            return string.Empty;
        }

        CharacterIdentity identity = staff.Identity;
        return identity != null ? identity.PersistentId : string.Empty;
    }

    public static string GetStaffDisplayName(CharacterActor staff, string staffId)
    {
        CharacterIdentity identity = staff != null ? staff.Identity : null;
        if (!string.IsNullOrWhiteSpace(identity != null ? identity.DisplayName : null))
        {
            return identity.DisplayName;
        }

        if (!string.IsNullOrWhiteSpace(staff != null ? staff.name : null))
        {
            return staff.name;
        }

        return $"Staff {staffId}";
    }

    public static float GetMood(CharacterActor staff)
    {
        CharacterStats stats = staff != null ? staff.Stats : null;
        if (stats == null)
        {
            return 100f;
        }

        return stats.Stats.TryGetValue(CharacterCondition.MOOD, out float mood)
            ? Mathf.Clamp(mood, 0f, 100f)
            : 100f;
    }

    public static StaffDiscontentStage EvaluateStage(float mood, int lowMoodDays, StaffDiscontentRules rules)
    {
        rules ??= StaffDiscontentRules.CreateDefault();
        return Mathf.Clamp(mood, 0f, 100f) <= rules.lowMoodThreshold
            ? StaffDiscontentStage.LowSatisfaction : StaffDiscontentStage.Stable;
    }

    public static float GetWorkEfficiencyMultiplier(StaffDiscontentStage stage, StaffDiscontentRules rules)
    {
        return StaffDiscontentWorkSpeedAuthority.Resolve(stage, rules);
    }

    public static bool ShouldBlockWork(StaffDiscontentStage stage)
    {
        return stage == StaffDiscontentStage.Departure
            || stage == StaffDiscontentStage.LocalRebellion;
    }

    public static string GetBlockReason(StaffDiscontentStage stage)
    {
        return stage switch
        {
            StaffDiscontentStage.WorkDisruption => "태업/결근",
            StaffDiscontentStage.Departure => "이탈",
            StaffDiscontentStage.LocalRebellion => "반란",
            _ => string.Empty
        };
    }
}
