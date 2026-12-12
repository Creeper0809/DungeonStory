using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DungeonStory.Foundation;
using DungeonStory.Foundation.Facts;
using UnityEngine;
using VContainer.Unity;

public interface ICharacterIdentityEvent
{
    string EventId { get; }
    int AbsoluteDay { get; }
    CharacterCommandOrigin Origin { get; }
}

public readonly struct CharacterKilledEvent : ICharacterIdentityEvent
{
    public CharacterKilledEvent(
        CharacterId killer,
        CharacterId victim,
        IReadOnlyList<CharacterId> witnesses,
        bool wasHostile,
        bool wasPrisoner,
        bool wasInnocent,
        CharacterCommandOrigin origin,
        int absoluteDay)
    {
        if (!killer.IsValid) throw new ArgumentException("Killer is required.", nameof(killer));
        if (!victim.IsValid) throw new ArgumentException("Victim is required.", nameof(victim));
        Killer = killer;
        Victim = victim;
        Witnesses = (witnesses ?? Array.Empty<CharacterId>())
            .Where(value => value.IsValid && !value.Equals(killer) && !value.Equals(victim))
            .Distinct()
            .OrderBy(value => value.Value, StringComparer.Ordinal)
            .ToArray();
        WasHostile = wasHostile;
        WasPrisoner = wasPrisoner;
        WasInnocent = wasInnocent;
        Origin = origin;
        AbsoluteDay = Math.Max(0, absoluteDay);
    }

    public string EventId => WasInnocent
        ? "event:character-killed-innocent"
        : WasPrisoner
            ? "event:character-killed-prisoner"
            : "event:character-killed-hostile";
    public CharacterId Killer { get; }
    public CharacterId Victim { get; }
    public IReadOnlyList<CharacterId> Witnesses { get; }
    public bool WasHostile { get; }
    public bool WasPrisoner { get; }
    public bool WasInnocent { get; }
    public CharacterCommandOrigin Origin { get; }
    public int AbsoluteDay { get; }
}

public readonly struct CharacterDiedEvent : ICharacterIdentityEvent
{
    public CharacterDiedEvent(CharacterId character, string causeId, int absoluteDay)
    {
        if (!character.IsValid) throw new ArgumentException("Character is required.", nameof(character));
        Character = character;
        CauseId = string.IsNullOrWhiteSpace(causeId)
            ? throw new ArgumentException("Cause is required.", nameof(causeId))
            : causeId.Trim();
        AbsoluteDay = Math.Max(0, absoluteDay);
    }
    public string EventId => "event:character-died";
    public CharacterId Character { get; }
    public string CauseId { get; }
    public int AbsoluteDay { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.ScriptedForced;
}

public readonly struct ApparelChangedEvent : ICharacterIdentityEvent
{
    public ApparelChangedEvent(CharacterId character, string apparelId, bool equipped, CharacterCommandOrigin origin, int day)
    { Character = character; ApparelId = Require(apparelId); Equipped = equipped; Origin = origin; AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:apparel-changed";
    public CharacterId Character { get; }
    public string ApparelId { get; }
    public bool Equipped { get; }
    public CharacterCommandOrigin Origin { get; }
    public int AbsoluteDay { get; }
    private static string Require(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Apparel id is required.") : value.Trim();
}

public readonly struct WorkCompletedIdentityEvent : ICharacterIdentityEvent
{
    public WorkCompletedIdentityEvent(CharacterId character, string workId, string productId, CharacterCommandOrigin origin, int day)
        : this(
            character,
            workId,
            productId,
            origin,
            day,
            WorkCompletionIdentityReferenceDefaults.None,
            WorkCompletionIdentityReferenceDefaults.LegacyTerminalOwner,
            WorkCompletionIdentityReferenceDefaults.None,
            WorkCompletionIdentityReferenceDefaults.None,
            0f,
            WorkCompletionIdentityReferenceDefaults.None)
    {
    }

    public WorkCompletedIdentityEvent(
        CharacterId character,
        string workId,
        string productId,
        CharacterCommandOrigin origin,
        int day,
        string operationId,
        string terminalOwnerId,
        string childResultKey,
        string targetEntityId,
        float contributionWorkUnits,
        string skillModifierProvenance =
            WorkCompletionIdentityReferenceDefaults.None)
    {
        if (!character.IsValid)
            throw new ArgumentException(
                "A valid work-completion character is required.",
                nameof(character));
        if (!Enum.IsDefined(typeof(CharacterCommandOrigin), origin))
            throw new ArgumentOutOfRangeException(nameof(origin));
        if (day < 0)
            throw new ArgumentOutOfRangeException(nameof(day));
        if (!float.IsFinite(contributionWorkUnits)
            || contributionWorkUnits < 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(contributionWorkUnits));
        }
        Character = character;
        WorkId = Required(workId);
        ProductId = productId?.Trim() ?? string.Empty;
        Origin = origin;
        AbsoluteDay = day;
        OperationId = Required(operationId);
        TerminalOwnerId = Required(terminalOwnerId);
        ChildResultKey = Required(childResultKey);
        TargetEntityId = Required(targetEntityId);
        ContributionWorkUnits = contributionWorkUnits;
        SkillModifierProvenance = RequiredBoundedFact(
            skillModifierProvenance,
            nameof(skillModifierProvenance));
    }
    public string EventId => "event:work-completed";
    public CharacterId Character { get; }
    public string WorkId { get; }
    public string ProductId { get; }
    public CharacterCommandOrigin Origin { get; }
    public int AbsoluteDay { get; }
    public string OperationId { get; }
    public string TerminalOwnerId { get; }
    public string ChildResultKey { get; }
    public string TargetEntityId { get; }
    public float ContributionWorkUnits { get; }
    public string SkillModifierProvenance { get; }
    private static string Required(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Work id is required.") : value.Trim();
    private static string RequiredBoundedFact(string value, string parameterName)
    {
        string normalized = Required(value);
        if (!DomainFactValueSyntax.IsText(
                normalized,
                4096,
                allowEmpty: false))
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                "Work-completion fact exceeds the gameplay outcome bound.");
        }
        return normalized;
    }
}

public static class WorkCompletionIdentityReferenceDefaults
{
    public const string None = "none";
    public const string LegacyTerminalOwner = "legacy-work-event";
    public const string ExecutorTerminalOwner = "work-executor";
    public const string CheckpointTerminalOwner = "work-checkpoint";
}

public readonly struct WorkCompletionIdentityDeliveryRequest
{
    public WorkCompletionIdentityDeliveryRequest(
        string deliveryId,
        string producerStreamId,
        int operationSequence,
        CharacterId character,
        string workId,
        string productId,
        CharacterCommandOrigin origin,
        int absoluteDay)
        : this(
            deliveryId,
            producerStreamId,
            operationSequence,
            character,
            workId,
            productId,
            origin,
            absoluteDay,
            WorkCompletionIdentityReferenceDefaults.None,
            WorkCompletionIdentityReferenceDefaults.LegacyTerminalOwner,
            WorkCompletionIdentityReferenceDefaults.None,
            WorkCompletionIdentityReferenceDefaults.None,
            0f,
            WorkCompletionIdentityReferenceDefaults.None)
    {
    }

    public WorkCompletionIdentityDeliveryRequest(
        string deliveryId,
        string producerStreamId,
        int operationSequence,
        CharacterId character,
        string workId,
        string productId,
        CharacterCommandOrigin origin,
        int absoluteDay,
        string operationId,
        string terminalOwnerId,
        string childResultKey,
        string targetEntityId,
        float contributionWorkUnits,
        string skillModifierProvenance =
            WorkCompletionIdentityReferenceDefaults.None)
    {
        DeliveryId = RequireCanonical(deliveryId, nameof(deliveryId));
        ProducerStreamId = RequireCanonical(
            producerStreamId,
            nameof(producerStreamId));
        if (operationSequence < 0)
            throw new ArgumentOutOfRangeException(nameof(operationSequence));
        if (!character.IsValid)
            throw new ArgumentException(
                "A valid completion character is required.",
                nameof(character));
        OperationSequence = operationSequence;
        Character = character;
        WorkId = RequireCanonical(workId, nameof(workId));
        ProductId = OptionalCanonical(productId, nameof(productId));
        if (!Enum.IsDefined(typeof(CharacterCommandOrigin), origin))
            throw new ArgumentOutOfRangeException(nameof(origin));
        if (absoluteDay < 0)
            throw new ArgumentOutOfRangeException(nameof(absoluteDay));
        if (!float.IsFinite(contributionWorkUnits)
            || contributionWorkUnits < 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(contributionWorkUnits));
        }
        Origin = origin;
        AbsoluteDay = absoluteDay;
        OperationId = RequireCanonical(operationId, nameof(operationId));
        TerminalOwnerId = RequireCanonical(
            terminalOwnerId,
            nameof(terminalOwnerId));
        ChildResultKey = RequireCanonical(
            childResultKey,
            nameof(childResultKey));
        TargetEntityId = RequireCanonical(
            targetEntityId,
            nameof(targetEntityId));
        ContributionWorkUnits = contributionWorkUnits;
        SkillModifierProvenance = RequireBoundedFact(
            skillModifierProvenance,
            nameof(skillModifierProvenance));
        PayloadFingerprint = ComputeFingerprint(
            DeliveryId,
            ProducerStreamId,
            OperationSequence,
            Character,
            WorkId,
            ProductId,
            Origin,
            AbsoluteDay,
            OperationId,
            TerminalOwnerId,
            ChildResultKey,
            TargetEntityId,
            ContributionWorkUnits,
            SkillModifierProvenance);
    }

    public string DeliveryId { get; }
    public string ProducerStreamId { get; }
    public int OperationSequence { get; }
    public CharacterId Character { get; }
    public string WorkId { get; }
    public string ProductId { get; }
    public CharacterCommandOrigin Origin { get; }
    public int AbsoluteDay { get; }
    public string OperationId { get; }
    public string TerminalOwnerId { get; }
    public string ChildResultKey { get; }
    public string TargetEntityId { get; }
    public float ContributionWorkUnits { get; }
    public string SkillModifierProvenance { get; }
    public string PayloadFingerprint { get; }

    public WorkCompletedIdentityEvent ToEvent() => new(
        Character,
        WorkId,
        ProductId,
        Origin,
        AbsoluteDay,
        OperationId,
        TerminalOwnerId,
        ChildResultKey,
        TargetEntityId,
        ContributionWorkUnits,
        SkillModifierProvenance);

    public static string ComputeFingerprint(
        string deliveryId,
        string producerStreamId,
        int operationSequence,
        CharacterId character,
        string workId,
        string productId,
        CharacterCommandOrigin origin,
        int absoluteDay)
        => ComputeFingerprint(
            deliveryId,
            producerStreamId,
            operationSequence,
            character,
            workId,
            productId,
            origin,
            absoluteDay,
            WorkCompletionIdentityReferenceDefaults.None,
            WorkCompletionIdentityReferenceDefaults.LegacyTerminalOwner,
            WorkCompletionIdentityReferenceDefaults.None,
            WorkCompletionIdentityReferenceDefaults.None,
            0f,
            WorkCompletionIdentityReferenceDefaults.None);

    public static string ComputeFingerprint(
        string deliveryId,
        string producerStreamId,
        int operationSequence,
        CharacterId character,
        string workId,
        string productId,
        CharacterCommandOrigin origin,
        int absoluteDay,
        string operationId,
        string terminalOwnerId,
        string childResultKey,
        string targetEntityId,
        float contributionWorkUnits,
        string skillModifierProvenance =
            WorkCompletionIdentityReferenceDefaults.None)
    {
        bool legacy = string.Equals(
                operationId,
                WorkCompletionIdentityReferenceDefaults.None,
                StringComparison.Ordinal)
            && string.Equals(
                terminalOwnerId,
                WorkCompletionIdentityReferenceDefaults.LegacyTerminalOwner,
                StringComparison.Ordinal)
            && string.Equals(
                childResultKey,
                WorkCompletionIdentityReferenceDefaults.None,
                StringComparison.Ordinal)
            && string.Equals(
                targetEntityId,
                WorkCompletionIdentityReferenceDefaults.None,
                StringComparison.Ordinal)
            && contributionWorkUnits == 0f;
        bool hasSkillModifiers = !string.Equals(
            skillModifierProvenance,
            WorkCompletionIdentityReferenceDefaults.None,
            StringComparison.Ordinal);
        CanonicalSemanticDigestBuilder digest = new();
        digest.Append(hasSkillModifiers
            ? "work-completion-identity-delivery@3"
            : legacy
                ? "work-completion-identity-delivery@1"
                : "work-completion-identity-delivery@2");
        digest.Append(deliveryId);
        digest.Append(producerStreamId);
        digest.Append(operationSequence);
        digest.Append(character.Value);
        digest.Append(workId);
        digest.Append(productId);
        digest.AppendEnum(origin);
        digest.Append(absoluteDay);
        if (!legacy)
        {
            digest.Append(operationId);
            digest.Append(terminalOwnerId);
            digest.Append(childResultKey);
            digest.Append(targetEntityId);
            digest.AppendFloat(contributionWorkUnits);
        }
        if (hasSkillModifiers)
            digest.Append(skillModifierProvenance);
        return digest.ComputeSha256();
    }

    private static string RequireBoundedFact(
        string value,
        string parameterName)
    {
        string canonical = RequireCanonical(value, parameterName);
        if (!DomainFactValueSyntax.IsText(
                canonical,
                4096,
                allowEmpty: false))
        {
            throw new ArgumentException(
                "A bounded canonical fact is required.",
                parameterName);
        }
        return canonical;
    }

    private static string RequireCanonical(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value)
            || !string.Equals(value, value.Trim(), StringComparison.Ordinal))
            throw new ArgumentException(
                "A nonempty canonical token is required.",
                parameterName);
        return value;
    }

    private static string OptionalCanonical(string value, string parameterName)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        if (string.IsNullOrWhiteSpace(value)
            || !string.Equals(value, value.Trim(), StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "An optional canonical token cannot contain surrounding whitespace.",
                parameterName);
        }
        return value;
    }
}

public enum WorkCompletionIdentityDeliveryStatus
{
    Applied = 0,
    AlreadyApplied = 1,
    Deferred = 2,
    Conflict = 3
}

public readonly struct WorkCompletionIdentityDeliveryResult
{
    public WorkCompletionIdentityDeliveryResult(
        WorkCompletionIdentityDeliveryStatus status,
        string failureReason = "")
    {
        Status = status;
        FailureReason = failureReason ?? string.Empty;
    }

    public WorkCompletionIdentityDeliveryStatus Status { get; }
    public string FailureReason { get; }
    public bool IsApplied => Status is WorkCompletionIdentityDeliveryStatus.Applied
        or WorkCompletionIdentityDeliveryStatus.AlreadyApplied;
}

public interface IWorkCompletionIdentityDeliveryCommand
{
    WorkCompletionIdentityDeliveryResult EnsureApplied(
        WorkCompletionIdentityDeliveryRequest request);

    bool RetireProducerStream(string producerStreamId);
}

public readonly struct RestOutcomeIdentityEvent : ICharacterIdentityEvent
{
    public RestOutcomeIdentityEvent(
        CharacterId character,
        float previousSleep,
        float currentSleep,
        IReadOnlyList<string> conditionIds,
        int day)
    {
        if (!character.IsValid)
            throw new ArgumentException("Character is required.", nameof(character));
        Character = character;
        PreviousSleep = Mathf.Clamp(previousSleep, 0f, 100f);
        CurrentSleep = Mathf.Clamp(currentSleep, 0f, 100f);
        ConditionIds = (conditionIds ?? Array.Empty<string>())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        AbsoluteDay = Math.Max(0, day);
    }

    public string EventId => "event:rest-outcome";
    public CharacterId Character { get; }
    public float PreviousSleep { get; }
    public float CurrentSleep { get; }
    public IReadOnlyList<string> ConditionIds { get; }
    public int AbsoluteDay { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.Autonomous;
}

public readonly struct ProductQualityResolvedEvent : ICharacterIdentityEvent
{
    public ProductQualityResolvedEvent(CharacterId maker, string definitionId, CraftsmanshipQualityTier quality, int attemptIndex, int day, bool rejectedBelowMinimum = false)
    { Maker = maker; DefinitionId = string.IsNullOrWhiteSpace(definitionId) ? throw new ArgumentException("Definition id is required.") : definitionId.Trim(); Quality = quality; AttemptIndex = Math.Max(0, attemptIndex); AbsoluteDay = Math.Max(0, day); RejectedBelowMinimum = rejectedBelowMinimum; }
    public string EventId => "event:product-quality-resolved";
    public CharacterId Maker { get; }
    public string DefinitionId { get; }
    public CraftsmanshipQualityTier Quality { get; }
    public int AttemptIndex { get; }
    public int AbsoluteDay { get; }
    public bool RejectedBelowMinimum { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.Autonomous;
}

public readonly struct WorkStartedIdentityEvent : ICharacterIdentityEvent
{
    public WorkStartedIdentityEvent(
        CharacterId character,
        string workId,
        CharacterCommandOrigin origin,
        int day)
    { Character = Require(character); WorkId = Require(workId); Origin = origin; AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:work-started";
    public CharacterId Character { get; }
    public string WorkId { get; }
    public CharacterCommandOrigin Origin { get; }
    public int AbsoluteDay { get; }
    private static CharacterId Require(CharacterId value) => value.IsValid ? value : throw new ArgumentException("Character is required.");
    private static string Require(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Work id is required.") : value.Trim();
}

public readonly struct MealConsumedEvent : ICharacterIdentityEvent
{
    public MealConsumedEvent(CharacterId character, string mealId, IReadOnlyList<string> tags, bool wasSufficient, CharacterCommandOrigin origin, int day)
    { Character = Valid(character); MealId = Text(mealId); Tags = Normalize(tags); WasSufficient = wasSufficient; Origin = origin; AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:meal-consumed";
    public CharacterId Character { get; }
    public string MealId { get; }
    public IReadOnlyList<string> Tags { get; }
    public bool WasSufficient { get; }
    public CharacterCommandOrigin Origin { get; }
    public int AbsoluteDay { get; }
    private static CharacterId Valid(CharacterId value) => value.IsValid ? value : throw new ArgumentException("Character is required.");
    private static string Text(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Meal id is required.") : value.Trim();
    private static string[] Normalize(IEnumerable<string> values) => (values ?? Array.Empty<string>()).Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal).ToArray();
}

public readonly struct MealMissedEvent : ICharacterIdentityEvent
{
    public MealMissedEvent(CharacterId character, int consecutiveMisses, int day)
    { Character = character.IsValid ? character : throw new ArgumentException("Character is required."); ConsecutiveMisses = Math.Max(1, consecutiveMisses); AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:meal-missed";
    public CharacterId Character { get; }
    public int ConsecutiveMisses { get; }
    public int AbsoluteDay { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.Autonomous;
}

public readonly struct ResearchProgressEvent : ICharacterIdentityEvent
{
    public ResearchProgressEvent(CharacterId researcher, string projectId, float approvedWork, float progressDelta, int day)
    { Researcher = researcher.IsValid ? researcher : throw new ArgumentException("Researcher is required."); ProjectId = Text(projectId); ApprovedWork = Mathf.Max(0f, approvedWork); ProgressDelta = progressDelta; AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:research-progress";
    public CharacterId Researcher { get; }
    public string ProjectId { get; }
    public float ApprovedWork { get; }
    public float ProgressDelta { get; }
    public int AbsoluteDay { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.Autonomous;
    private static string Text(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Project id is required.") : value.Trim();
}

public readonly struct ResearchOutcomeEvent : ICharacterIdentityEvent
{
    public ResearchOutcomeEvent(CharacterId researcher, string projectId, string outcomeId, CharacterCommandOrigin origin, int day)
    { Researcher = researcher.IsValid ? researcher : throw new ArgumentException("Researcher is required."); ProjectId = Text(projectId); OutcomeId = Text(outcomeId); Origin = origin; AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:research-outcome";
    public CharacterId Researcher { get; }
    public string ProjectId { get; }
    public string OutcomeId { get; }
    public CharacterCommandOrigin Origin { get; }
    public int AbsoluteDay { get; }
    private static string Text(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Research outcome field is required.") : value.Trim();
}

public readonly struct SocialConflictEvent : ICharacterIdentityEvent
{
    public SocialConflictEvent(CharacterId instigator, CharacterId target, string conflictId, float severity, CharacterCommandOrigin origin, int day, string operationId = "")
    { Instigator = Valid(instigator); Target = Valid(target); ConflictId = Text(conflictId); Severity = Mathf.Max(0f, severity); Origin = origin; AbsoluteDay = Math.Max(0, day); OperationId = operationId?.Trim() ?? string.Empty; }
    public string EventId => "event:social-conflict";
    public CharacterId Instigator { get; }
    public CharacterId Target { get; }
    public string ConflictId { get; }
    public float Severity { get; }
    public CharacterCommandOrigin Origin { get; }
    public int AbsoluteDay { get; }
    public string OperationId { get; }
    private static CharacterId Valid(CharacterId value) => value.IsValid ? value : throw new ArgumentException("Conflict participant is required.");
    private static string Text(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Conflict id is required.") : value.Trim();
}

public readonly struct ApologyEvent : ICharacterIdentityEvent
{
    public ApologyEvent(
        CharacterId offender,
        CharacterId recipient,
        string offenseId,
        bool restitutionProvided,
        int day,
        string operationId,
        string offendingPublicationId,
        string rootOperationId,
        string causationRelationId)
    {
        Offender = Valid(offender);
        Recipient = Valid(recipient);
        OffenseId = Text(offenseId);
        RestitutionProvided = restitutionProvided;
        AbsoluteDay = Math.Max(0, day);
        OperationId = operationId?.Trim() ?? string.Empty;
        OffendingPublicationId = DungeonStory.Foundation.Facts.DomainFactValueSyntax.IsText(offendingPublicationId, 1024, false)
            ? offendingPublicationId
            : throw new ArgumentException(
                "The offending outcome is required.",
                nameof(offendingPublicationId));
        RootOperationId = DungeonStory.Foundation.Facts.DomainFactValueSyntax.IsIdentity(rootOperationId)
            ? rootOperationId
            : throw new ArgumentException(
                "The offending root operation is required.",
                nameof(rootOperationId));
        CausationRelationId = Text(causationRelationId);
    }
    public string EventId => "event:apology";
    public CharacterId Offender { get; }
    public CharacterId Recipient { get; }
    public string OffenseId { get; }
    public bool RestitutionProvided { get; }
    public int AbsoluteDay { get; }
    public string OperationId { get; }
    public string OffendingPublicationId { get; }
    public string RootOperationId { get; }
    public string CausationRelationId { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.DirectPlayerOrder;
    private static CharacterId Valid(CharacterId value) => value.IsValid ? value : throw new ArgumentException("Apology participant is required.");
    private static string Text(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Offense id is required.") : value.Trim();
}

public readonly struct FestivalOutcomeEvent : ICharacterIdentityEvent
{
    public FestivalOutcomeEvent(CharacterId participant, string festivalId, string outcomeId, int day)
    { Participant = participant.IsValid ? participant : throw new ArgumentException("Participant is required."); FestivalId = Text(festivalId); OutcomeId = Text(outcomeId); AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:festival-outcome";
    public CharacterId Participant { get; }
    public string FestivalId { get; }
    public string OutcomeId { get; }
    public int AbsoluteDay { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.ScriptedForced;
    private static string Text(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Festival outcome field is required.") : value.Trim();
}

public readonly struct PrisonerDecisionEvent : ICharacterIdentityEvent
{
    public PrisonerDecisionEvent(CharacterId decider, CharacterId prisoner, string decisionId, CharacterCommandOrigin origin, int day)
    { Decider = Valid(decider); Prisoner = Valid(prisoner); DecisionId = Text(decisionId); Origin = origin; AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:prisoner-decision";
    public CharacterId Decider { get; }
    public CharacterId Prisoner { get; }
    public string DecisionId { get; }
    public CharacterCommandOrigin Origin { get; }
    public int AbsoluteDay { get; }
    private static CharacterId Valid(CharacterId value) => value.IsValid ? value : throw new ArgumentException("Prisoner decision participant is required.");
    private static string Text(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Decision id is required.") : value.Trim();
}

public readonly struct HealthThresholdCrossedEvent : ICharacterIdentityEvent
{
    public HealthThresholdCrossedEvent(CharacterId character, float previousRatio, float currentRatio, bool coreOrganCritical, int day)
    { Character = character.IsValid ? character : throw new ArgumentException("Character is required."); PreviousRatio = Mathf.Clamp01(previousRatio); CurrentRatio = Mathf.Clamp01(currentRatio); CoreOrganCritical = coreOrganCritical; AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:health-threshold-crossed";
    public CharacterId Character { get; }
    public float PreviousRatio { get; }
    public float CurrentRatio { get; }
    public bool CoreOrganCritical { get; }
    public int AbsoluteDay { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.ScriptedForced;
}

public readonly struct CharacterInjuredIdentityEvent : ICharacterIdentityEvent
{
    public CharacterInjuredIdentityEvent(
        CharacterId character,
        CharacterId attacker,
        CombatDamageType damageType,
        float appliedDamage,
        int day)
        : this(
            character,
            attacker,
            damageType,
            appliedDamage,
            day,
            string.Empty,
            string.Empty,
            default,
            default,
            string.Empty,
            default,
            string.Empty,
            string.Empty,
            CharacterCommandOrigin.ScriptedForced)
    {
    }

    public CharacterInjuredIdentityEvent(
        CharacterId character,
        CharacterId attacker,
        CombatDamageType damageType,
        float appliedDamage,
        int day,
        string workAccidentOperationId,
        string workAccidentWorkerDisplayName,
        WorkTypeId workAccidentWorkTypeId,
        BuildingInstanceId workAccidentFacilityInstanceId,
        string workAccidentFacilityDisplayName,
        CoreGridCell workAccidentLocation,
        string workAccidentDamagedAnatomyNodeId,
        string workAccidentObservedCause,
        CharacterCommandOrigin origin,
        float workAccidentRiskMultiplier = 0f)
    {
        Character = character.IsValid
            ? character
            : throw new ArgumentException("Injured character is required.");
        Attacker = attacker;
        DamageType = damageType;
        AppliedDamage = Mathf.Max(0f, appliedDamage);
        AbsoluteDay = Math.Max(0, day);
        WorkAccidentOperationId = workAccidentOperationId?.Trim()
            ?? string.Empty;
        WorkAccidentWorkerDisplayName =
            workAccidentWorkerDisplayName?.Trim() ?? string.Empty;
        WorkAccidentWorkTypeId = workAccidentWorkTypeId;
        WorkAccidentFacilityInstanceId = workAccidentFacilityInstanceId;
        WorkAccidentFacilityDisplayName =
            workAccidentFacilityDisplayName?.Trim() ?? string.Empty;
        WorkAccidentLocation = workAccidentLocation;
        WorkAccidentDamagedAnatomyNodeId =
            workAccidentDamagedAnatomyNodeId?.Trim() ?? string.Empty;
        WorkAccidentObservedCause = workAccidentObservedCause?.Trim()
            ?? string.Empty;
        Origin = origin;
        if (!float.IsFinite(workAccidentRiskMultiplier) || workAccidentRiskMultiplier < 0f)
            throw new ArgumentOutOfRangeException(nameof(workAccidentRiskMultiplier));
        WorkAccidentRiskMultiplier = workAccidentRiskMultiplier;
        if (WorkAccidentOperationId.Length > 0
            && (WorkAccidentWorkerDisplayName.Length == 0
                || !WorkAccidentWorkTypeId.IsValid
                || !WorkAccidentFacilityInstanceId.IsValid
                || WorkAccidentFacilityDisplayName.Length == 0
                || WorkAccidentDamagedAnatomyNodeId.Length == 0
                || WorkAccidentObservedCause.Length == 0
                || AppliedDamage <= 0f))
        {
            throw new ArgumentException(
                "Work-accident injury evidence must contain the exact worker, work, facility, node, damage and observed cause.",
                nameof(workAccidentOperationId));
        }
        if (WorkAccidentOperationId.Length == 0
            && (WorkAccidentWorkerDisplayName.Length > 0
                || WorkAccidentWorkTypeId.IsValid
                || WorkAccidentFacilityInstanceId.IsValid
                || WorkAccidentFacilityDisplayName.Length > 0
                || WorkAccidentDamagedAnatomyNodeId.Length > 0
                || WorkAccidentObservedCause.Length > 0))
        {
            throw new ArgumentException(
                "Partial work-accident injury evidence is not allowed.",
                nameof(workAccidentOperationId));
        }
    }

    public string EventId => "event:character-injured";
    public CharacterId Character { get; }
    public CharacterId Attacker { get; }
    public CombatDamageType DamageType { get; }
    public float AppliedDamage { get; }
    public int AbsoluteDay { get; }
    public string WorkAccidentOperationId { get; }
    public string WorkAccidentWorkerDisplayName { get; }
    public WorkTypeId WorkAccidentWorkTypeId { get; }
    public BuildingInstanceId WorkAccidentFacilityInstanceId { get; }
    public string WorkAccidentFacilityDisplayName { get; }
    public CoreGridCell WorkAccidentLocation { get; }
    public string WorkAccidentDamagedAnatomyNodeId { get; }
    public string WorkAccidentObservedCause { get; }
    public float WorkAccidentRiskMultiplier { get; }
    public bool HasWorkAccidentEvidence =>
        WorkAccidentOperationId.Length > 0;
    public CharacterCommandOrigin Origin { get; }
}

public readonly struct ExpeditionOutcomeEvent : ICharacterIdentityEvent
{
    public ExpeditionOutcomeEvent(string expeditionId, IReadOnlyList<CharacterId> participants, string outcomeId, int day)
    { ExpeditionId = Text(expeditionId); Participants = (participants ?? Array.Empty<CharacterId>()).Where(value => value.IsValid).Distinct().OrderBy(value => value.Value, StringComparer.Ordinal).ToArray(); if (Participants.Count == 0) throw new ArgumentException("Expedition participants are required."); OutcomeId = Text(outcomeId); AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:expedition-outcome";
    public string ExpeditionId { get; }
    public IReadOnlyList<CharacterId> Participants { get; }
    public string OutcomeId { get; }
    public int AbsoluteDay { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.ScriptedForced;
    private static string Text(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Expedition outcome field is required.") : value.Trim();
}

public readonly struct RoomConditionChangedEvent : ICharacterIdentityEvent
{
    public RoomConditionChangedEvent(CharacterId observer, string roomId, float previousCleanliness, float currentCleanliness, int day)
    { Observer = observer.IsValid ? observer : throw new ArgumentException("Observer is required."); RoomId = Text(roomId); PreviousCleanliness = Mathf.Clamp01(previousCleanliness); CurrentCleanliness = Mathf.Clamp01(currentCleanliness); AbsoluteDay = Math.Max(0, day); }
    public string EventId => "event:room-condition-changed";
    public CharacterId Observer { get; }
    public string RoomId { get; }
    public float PreviousCleanliness { get; }
    public float CurrentCleanliness { get; }
    public int AbsoluteDay { get; }
    public CharacterCommandOrigin Origin => CharacterCommandOrigin.ScriptedForced;
    private static string Text(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Room id is required.") : value.Trim();
}

public sealed class CharacterIdentityEventPublisher
{
    private readonly IGameEventBus events;
    public CharacterIdentityEventPublisher(IGameEventBus events) =>
        this.events = events ?? throw new ArgumentNullException(nameof(events));
    [GameplayInternalOnly(
        "Typed domain adapters publish identity events through one event-bus boundary.",
        "WorkTaskExecutor|BlueprintResearchRuntime")]
    public void Publish<T>(T gameEvent) where T : struct, ICharacterIdentityEvent =>
        events.Publish(gameEvent);
}

public sealed class WorkCompletionIdentityDeliveryLedger
{
    public const string DirectEventStreamId =
        "work-identity:direct-events";
    public const string DirectEventDeliveryPrefix =
        "work-identity-direct:";

    private readonly Dictionary<string,
        WorkCompletionIdentityDeliveryCursorSaveData> cursors =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> activeDeliveries =
        new(StringComparer.Ordinal);
    private readonly HashSet<string> pendingObservations = new(StringComparer.Ordinal);
    public bool HasPendingObservations => pendingObservations.Count != 0;

    public WorkCompletionIdentityDeliveryCursorSaveData[] CapturePendingObservations()
    {
        if (activeDeliveries.Count != 0)
            throw new InvalidOperationException("Work-completion delivery capture is unavailable during apply.");
        return pendingObservations.Select(stream => cursors[stream].Clone()).ToArray();
    }

    public IReadOnlyList<WorkCompletionIdentityDeliveryCursorSaveData> Capture()
    {
        if (activeDeliveries.Count != 0)
            throw new InvalidOperationException(
                "Work-completion delivery capture is unavailable during apply.");
        return cursors.Values
            .OrderBy(value => value.producerStreamId, StringComparer.Ordinal)
            .Select(value => value.Clone())
            .ToArray();
    }

    public void Restore(
        IEnumerable<WorkCompletionIdentityDeliveryCursorSaveData> source)
    {
        if (activeDeliveries.Count != 0)
            throw new InvalidOperationException(
                "Work-completion delivery restore is unavailable during apply.");
        WorkCompletionIdentityDeliveryCursorSaveData[] candidate =
            ValidateAndClone(source);
        cursors.Clear();
        pendingObservations.Clear();
        foreach (WorkCompletionIdentityDeliveryCursorSaveData cursor in candidate)
        {
            cursors.Add(cursor.producerStreamId, cursor);
            if (cursor.disposition == WorkCompletionIdentityDeliveryDisposition.EffectsAppliedPendingObservation)
                pendingObservations.Add(cursor.producerStreamId);
        }
    }

    public WorkCompletionIdentityDeliveryStatus Inspect(
        WorkCompletionIdentityDeliveryRequest request,
        out string failureReason)
    {
        failureReason = string.Empty;
        if (!cursors.TryGetValue(
                request.ProducerStreamId,
                out WorkCompletionIdentityDeliveryCursorSaveData cursor))
        {
            if (request.OperationSequence == 0)
                return WorkCompletionIdentityDeliveryStatus.Applied;
            failureReason =
                "The completion delivery stream has no preceding sequence.";
            return WorkCompletionIdentityDeliveryStatus.Conflict;
        }

        if (request.OperationSequence == cursor.operationSequence)
        {
            if (string.Equals(
                    request.DeliveryId,
                    cursor.deliveryId,
                    StringComparison.Ordinal)
                && string.Equals(
                    request.PayloadFingerprint,
                    cursor.payloadFingerprint,
                    StringComparison.Ordinal))
                return WorkCompletionIdentityDeliveryStatus.AlreadyApplied;
            failureReason =
                "The completion delivery sequence has conflicting provenance.";
            return WorkCompletionIdentityDeliveryStatus.Conflict;
        }

        if (request.OperationSequence == checked(cursor.operationSequence + 1))
        {
            if (cursor.disposition == WorkCompletionIdentityDeliveryDisposition.EffectsAppliedPendingObservation)
            { failureReason = "The preceding completion observation is still pending."; return WorkCompletionIdentityDeliveryStatus.Deferred; }
            return WorkCompletionIdentityDeliveryStatus.Applied;
        }

        failureReason = request.OperationSequence < cursor.operationSequence
            ? "The completion delivery sequence is stale."
            : "The completion delivery sequence is not contiguous.";
        return WorkCompletionIdentityDeliveryStatus.Conflict;
    }

    public WorkCompletionIdentityDeliveryRequest CreateNextDirectRequest(
        WorkCompletedIdentityEvent gameEvent)
    {
        if (activeDeliveries.ContainsKey(DirectEventStreamId))
            throw new InvalidOperationException(
                "A direct work-completion identity event is already applying.");
        int operationSequence = cursors.TryGetValue(
            DirectEventStreamId,
            out WorkCompletionIdentityDeliveryCursorSaveData cursor)
            ? checked(cursor.operationSequence + 1)
            : 0;
        if (cursor?.disposition == WorkCompletionIdentityDeliveryDisposition.EffectsAppliedPendingObservation)
            throw new InvalidOperationException("The direct work-completion observation is still pending.");
        return new WorkCompletionIdentityDeliveryRequest(
            DirectEventDeliveryPrefix + operationSequence,
            DirectEventStreamId,
            operationSequence,
            gameEvent.Character,
            gameEvent.WorkId,
            gameEvent.ProductId,
            gameEvent.Origin,
            gameEvent.AbsoluteDay,
            gameEvent.OperationId,
            gameEvent.TerminalOwnerId,
            gameEvent.ChildResultKey,
            gameEvent.TargetEntityId,
            gameEvent.ContributionWorkUnits,
            gameEvent.SkillModifierProvenance);
    }

    public static WorkCompletionIdentityDeliveryRequest CreateReferencedRequest(
        WorkCompletedIdentityEvent gameEvent)
    {
        string child = gameEvent.ChildResultKey;
        if (!DomainFactValueSyntax.IsText(child, 4096, false) || child != child.Trim()
            || child == WorkCompletionIdentityReferenceDefaults.None)
            throw new ArgumentException("Referenced completion requires its opaque child publication key.");
        // The payload is deliberately not part of the identity. A changed retry
        // must conflict with the original completion, not allocate a new delivery.
        CanonicalSemanticDigestBuilder digest = new();
        digest.Append("work-completion-referenced-child@1");
        digest.Append(child);
        digest.Append(gameEvent.Character.Value);
        string identity = digest.ComputeSha256();
        return new WorkCompletionIdentityDeliveryRequest(
            "work-identity-child:" + identity,
            "work-identity:child:" + identity,
            0,
            gameEvent.Character,
            gameEvent.WorkId,
            gameEvent.ProductId,
            gameEvent.Origin,
            gameEvent.AbsoluteDay,
            gameEvent.OperationId,
            gameEvent.TerminalOwnerId,
            gameEvent.ChildResultKey,
            gameEvent.TargetEntityId,
            gameEvent.ContributionWorkUnits,
            gameEvent.SkillModifierProvenance);
    }


    public bool TryGetCommittedDisposition(
        WorkCompletionIdentityDeliveryRequest request,
        out WorkCompletionIdentityDeliveryDisposition disposition)
    {
        disposition = default;
        if (!cursors.TryGetValue(
                request.ProducerStreamId,
                out WorkCompletionIdentityDeliveryCursorSaveData cursor)
            || cursor.operationSequence != request.OperationSequence
            || !string.Equals(
                cursor.deliveryId,
                request.DeliveryId,
                StringComparison.Ordinal)
            || !string.Equals(
                cursor.payloadFingerprint,
                request.PayloadFingerprint,
                StringComparison.Ordinal))
        {
            return false;
        }
        disposition = cursor.disposition;
        return true;
    }

    public bool TryMarkNotificationAttempted(
        WorkCompletionIdentityDeliveryRequest request, out bool alreadyAttempted)
    {
        alreadyAttempted = false;
        if (activeDeliveries.ContainsKey(request.ProducerStreamId)
            || !TryGetCommittedDisposition(request, out var disposition)
            || disposition is not (WorkCompletionIdentityDeliveryDisposition.EffectsAppliedWithOutcome
                or WorkCompletionIdentityDeliveryDisposition.TerminalRecipientUnavailable))
            return false;
        var cursor = cursors[request.ProducerStreamId];
        alreadyAttempted = cursor.notificationAttempted;
        cursor.notificationAttempted = true;
        return true;
    }

    public bool TryGetCursor(WorkCompletionIdentityDeliveryRequest request, out WorkCompletionIdentityDeliveryCursorSaveData cursor)
    {
        cursor = null;
        if (!TryGetCommittedDisposition(request, out _)) return false;
        cursor = cursors[request.ProducerStreamId].Clone();
        return true;
    }

    public void CommitObservation(WorkIdentityAppliedFact fact, string key, string id, string fingerprint, bool complete)
    {
        var request = fact.Request;
        var candidate = new WorkCompletionIdentityDeliveryCursorSaveData
        {
            producerStreamId = request.ProducerStreamId, operationSequence = request.OperationSequence,
            deliveryId = request.DeliveryId, payloadFingerprint = request.PayloadFingerprint,
            disposition = complete ? WorkCompletionIdentityDeliveryDisposition.EffectsAppliedWithOutcome
                : WorkCompletionIdentityDeliveryDisposition.EffectsAppliedPendingObservation,
            observation = fact.Snapshot(), publicationKey = key,
            publicationId = complete ? id : string.Empty, publicationFingerprint = complete ? fingerprint : string.Empty
        };
        ValidateObservation(candidate);
        var state = Inspect(request, out string failure);
        if (state != WorkCompletionIdentityDeliveryStatus.Applied
            && !(state == WorkCompletionIdentityDeliveryStatus.AlreadyApplied
                && cursors[request.ProducerStreamId].disposition == WorkCompletionIdentityDeliveryDisposition.EffectsAppliedPendingObservation
                && cursors[request.ProducerStreamId].publicationKey == key))
            throw new InvalidOperationException("Work identity observation cursor conflict: " + failure);
        cursors[request.ProducerStreamId] = candidate;
        if (complete) pendingObservations.Remove(request.ProducerStreamId);
        else pendingObservations.Add(request.ProducerStreamId);
    }

    private static void ValidateObservation(WorkCompletionIdentityDeliveryCursorSaveData value)
    {
        bool hasObservation = value.disposition is WorkCompletionIdentityDeliveryDisposition.EffectsAppliedWithOutcome
            or WorkCompletionIdentityDeliveryDisposition.EffectsAppliedPendingObservation;
        bool complete = value.disposition == WorkCompletionIdentityDeliveryDisposition.EffectsAppliedWithOutcome;
        if (value.observation == null || value.publicationKey == null || value.publicationId == null || value.publicationFingerprint == null)
            throw new InvalidOperationException("Work identity observation fields are missing.");
        if (!hasObservation)
        {
            if (!value.observation.IsEmpty || value.publicationKey.Length != 0 || value.publicationId.Length != 0 || value.publicationFingerprint.Length != 0)
                throw new InvalidOperationException("Work identity non-observation cursor has a publication.");
            return;
        }
        var fact = new WorkIdentityAppliedFact(value.observation);
        if (fact.Request.DeliveryId != value.deliveryId || fact.Request.ProducerStreamId != value.producerStreamId
            || fact.Request.OperationSequence != value.operationSequence || fact.Request.PayloadFingerprint != value.payloadFingerprint
            || !DomainFactValueSyntax.IsText(value.publicationKey, 4096, false) || value.publicationKey != value.publicationKey.Trim()
            || (complete ? !DomainFactValueSyntax.IsText(value.publicationId, 4096, false) || value.publicationId != value.publicationId.Trim()
                || value.publicationFingerprint.Length != 64 || value.publicationFingerprint.Any(c => c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
                : value.publicationId.Length != 0 || value.publicationFingerprint.Length != 0 || value.notificationAttempted))
            throw new InvalidOperationException("Work identity observation cursor does not match its frozen fact.");
    }

    public WorkCompletionIdentityDeliveryStatus Commit(
        WorkCompletionIdentityDeliveryRequest request,
        out string failureReason,
        WorkCompletionIdentityDeliveryDisposition disposition =
            WorkCompletionIdentityDeliveryDisposition.EffectsApplied)
    {
        if (!Enum.IsDefined(
                typeof(WorkCompletionIdentityDeliveryDisposition),
                disposition))
            throw new ArgumentOutOfRangeException(nameof(disposition));
        if (disposition is WorkCompletionIdentityDeliveryDisposition.EffectsAppliedWithOutcome
            or WorkCompletionIdentityDeliveryDisposition.EffectsAppliedPendingObservation)
            throw new InvalidOperationException("Observed identity effects require a frozen observation and proof.");
        WorkCompletionIdentityDeliveryStatus status = Inspect(
            request,
            out failureReason);
        if (status != WorkCompletionIdentityDeliveryStatus.Applied)
            return status;
        cursors[request.ProducerStreamId] = new()
        {
            producerStreamId = request.ProducerStreamId,
            operationSequence = request.OperationSequence,
            deliveryId = request.DeliveryId,
            payloadFingerprint = request.PayloadFingerprint,
            disposition = disposition
        };
        return WorkCompletionIdentityDeliveryStatus.Applied;
    }

    public void BeginApply(WorkCompletionIdentityDeliveryRequest request)
    {
        if (!activeDeliveries.TryAdd(
                request.ProducerStreamId,
                request.DeliveryId))
            throw new InvalidOperationException(
                "Work-completion delivery stream is already applying.");
    }

    public void EndApply(WorkCompletionIdentityDeliveryRequest request)
    {
        if (!activeDeliveries.TryGetValue(
                request.ProducerStreamId,
                out string activeDeliveryId)
            || !string.Equals(
                activeDeliveryId,
                request.DeliveryId,
                StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Work-completion delivery apply scope is inconsistent.");
        activeDeliveries.Remove(request.ProducerStreamId);
    }

    public bool RetireProducerStream(string producerStreamId)
    {
        if (string.IsNullOrWhiteSpace(producerStreamId)
            || !string.Equals(
                producerStreamId,
                producerStreamId.Trim(),
                StringComparison.Ordinal))
            throw new ArgumentException(
                "A nonempty canonical producer stream is required.",
                nameof(producerStreamId));
        if (activeDeliveries.ContainsKey(producerStreamId))
            throw new InvalidOperationException(
                "An active work-completion delivery stream cannot retire.");
        if (cursors.TryGetValue(producerStreamId, out var pending)
            && pending.disposition == WorkCompletionIdentityDeliveryDisposition.EffectsAppliedPendingObservation)
            throw new InvalidOperationException("A pending work-completion observation cannot retire.");
        cursors.Remove(producerStreamId);
        return true;
    }

    public static WorkCompletionIdentityDeliveryCursorSaveData[]
        ValidateAndClone(
            IEnumerable<WorkCompletionIdentityDeliveryCursorSaveData> source)
    {
        Dictionary<string, WorkCompletionIdentityDeliveryCursorSaveData> result =
            new(StringComparer.Ordinal);
        foreach (WorkCompletionIdentityDeliveryCursorSaveData value in
                 source ?? Array.Empty<
                     WorkCompletionIdentityDeliveryCursorSaveData>())
        {
            if (value != null) ValidateObservation(value);
            if (value == null
                || string.IsNullOrWhiteSpace(value.producerStreamId)
                || !string.Equals(
                    value.producerStreamId,
                    value.producerStreamId.Trim(),
                    StringComparison.Ordinal)
                || value.operationSequence < 0
                || string.IsNullOrWhiteSpace(value.deliveryId)
                || !string.Equals(
                    value.deliveryId,
                    value.deliveryId.Trim(),
                    StringComparison.Ordinal)
                || value.payloadFingerprint?.Length != 64
                || value.payloadFingerprint.Any(character =>
                    character is not (>= '0' and <= '9')
                        and not (>= 'a' and <= 'f'))
                || !Enum.IsDefined(
                    typeof(WorkCompletionIdentityDeliveryDisposition),
                    value.disposition)
                || value.notificationAttempted
                    && value.disposition == WorkCompletionIdentityDeliveryDisposition.EffectsApplied
                || !result.TryAdd(value.producerStreamId, value.Clone()))
                throw new InvalidOperationException(
                    "Work-completion delivery cursor is invalid or duplicated.");
        }
        return result.Values
            .OrderBy(value => value.producerStreamId, StringComparer.Ordinal)
            .ToArray();
    }
}

public interface ICharacterIdentityDeathStateRetentionPolicy
{
    bool TryRetainForPendingExternalOwner(
        string characterId,
        CharacterIdentityRuleStateSaveData state);
}

[Serializable]
public sealed class CharacterIdentityRuleStateSaveData
{
    public string traitDefinitionId = string.Empty;
    public string ruleId = string.Empty;
    public int revision = 1;
    public string statePayload = string.Empty;

    public CharacterIdentityRuleStateSaveData Clone() => new()
    {
        traitDefinitionId = traitDefinitionId?.Trim() ?? string.Empty,
        ruleId = ruleId?.Trim() ?? string.Empty,
        revision = revision,
        statePayload = statePayload ?? string.Empty
    };
}

[Serializable]
public sealed class CharacterIdentityRuntimeStateSaveData
{
    public string characterId = string.Empty;
    public List<CharacterIdentityRuleStateSaveData> rules = new();

    public CharacterIdentityRuntimeStateSaveData Clone() => new()
    {
        characterId = characterId?.Trim() ?? string.Empty,
        rules = (rules ?? new List<CharacterIdentityRuleStateSaveData>())
            .Where(value => value != null)
            .Select(value => value.Clone())
            .ToList()
    };
}

public sealed class CharacterIdentityStateStore
{
    private sealed class Entry
    {
        public string CharacterId;
        public CharacterIdentityRuleStateSaveData State;
    }

    private readonly Dictionary<string, Entry> states = new(StringComparer.Ordinal);
    // Process-local invalidation only; saved rule payloads remain the authority.
    public long Revision { get; private set; }

    public static string BuildKey(string characterId, string traitDefinitionId, string ruleId) =>
        $"{EscapeKeyPart(Required(characterId))}+{EscapeKeyPart(Required(traitDefinitionId))}+{EscapeKeyPart(Required(ruleId))}";

    [GameplayInternalOnly(
        "Only identity-rule runtimes may mutate their own stable rule-state record.",
        "CharacterPersistentNeedRuntime|ExtremeTraitRuleAccess|GoldenHarvestTraitRuntime|ForbiddenResearchLeapPreparation|CharacterRitualFastingRuntime")]
    public void Set(string characterId, string traitDefinitionId, string ruleId, int revision, string payload)
    {
        if (revision <= 0) throw new ArgumentOutOfRangeException(nameof(revision));
        string key = BuildKey(characterId, traitDefinitionId, ruleId);
        states[key] = new Entry
        {
            CharacterId = characterId.Trim(),
            State = new CharacterIdentityRuleStateSaveData
            {
                traitDefinitionId = traitDefinitionId.Trim(),
                ruleId = ruleId.Trim(),
                revision = revision,
                statePayload = payload ?? string.Empty
            }
        };
        Revision++;
    }

    public bool TryGet(
        string characterId,
        string traitDefinitionId,
        string ruleId,
        out CharacterIdentityRuleStateSaveData state)
    {
        if (states.TryGetValue(
                BuildKey(characterId, traitDefinitionId, ruleId),
                out Entry stored))
        {
            state = stored.State.Clone();
            return true;
        }
        state = null;
        return false;
    }

    [GameplayInternalOnly(
        "Character death cleanup removes every identity-rule state owned by that character.",
        "CharacterDeathIdentityEventAdapter")]
    public int RemoveCharacter(
        string characterId,
        IEnumerable<ICharacterIdentityDeathStateRetentionPolicy>
            retentionPolicies = null)
    {
        string normalized = Required(characterId);
        ICharacterIdentityDeathStateRetentionPolicy[] policies =
            (retentionPolicies
                ?? Array.Empty<ICharacterIdentityDeathStateRetentionPolicy>())
            .Where(value => value != null)
            .ToArray();
        KeyValuePair<string, Entry>[] owned = states
            .Where(pair => string.Equals(
                pair.Value.CharacterId,
                normalized,
                StringComparison.Ordinal))
            .ToArray();
        string[] keys = owned
            .Where(pair => !policies.Any(policy =>
                policy.TryRetainForPendingExternalOwner(
                    normalized,
                    pair.Value.State.Clone())))
            .Select(pair => pair.Key)
            .ToArray();
        foreach (string key in keys)
            states.Remove(key);
        if (keys.Length > 0) Revision++;
        return keys.Length;
    }

    [GameplayInternalOnly(
        "Retire a death-retained state or restore the absent preimage of an uncommitted attempt.",
        "GoldenHarvestTraitRuntime|ForbiddenResearchLeapPreparation|CharacterRitualFastingRuntime")]
    public bool RemoveRule(
        string characterId,
        string traitDefinitionId,
        string ruleId)
    {
        bool removed = states.Remove(BuildKey(characterId, traitDefinitionId, ruleId));
        if (removed) Revision++;
        return removed;
    }

    public IReadOnlyList<(string CharacterId, CharacterIdentityRuleStateSaveData State)> CaptureForRule(string ruleId) =>
        states.Values.Where(value => value.State.ruleId == ruleId)
            .Select(value => (value.CharacterId, value.State.Clone())).ToArray();

    // Entries are replaced by Set; callers only receive cloned rule DTOs.
    // A private rollback preimage can therefore retain these immutable entries.
    internal readonly struct TransactionSnapshot
    {
        private readonly CharacterIdentityStateStore owner;
        private readonly KeyValuePair<string, Entry>[] before;
        internal TransactionSnapshot(CharacterIdentityStateStore owner)
        {
            this.owner = owner;
            before = owner.states.ToArray();
        }
        internal void Restore()
        {
            var restored = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var pair in before.OrderBy(p => p.Value.CharacterId, StringComparer.Ordinal)
                         .ThenBy(p => p.Value.State.traitDefinitionId, StringComparer.Ordinal)
                         .ThenBy(p => p.Value.State.ruleId, StringComparer.Ordinal))
                restored.Add(pair.Key, pair.Value);
            owner.states.Clear();
            foreach (var pair in restored) owner.states.Add(pair.Key, pair.Value);
            owner.Revision++;
        }
    }

    internal TransactionSnapshot CaptureTransactionSnapshot() => new(this);

    public IReadOnlyList<CharacterIdentityRuntimeStateSaveData> Capture() => states
        .GroupBy(pair => pair.Value.CharacterId,
            pair => pair.Value.State,
            StringComparer.Ordinal)
        .OrderBy(group => group.Key, StringComparer.Ordinal)
        .Select(group => new CharacterIdentityRuntimeStateSaveData
        {
            characterId = group.Key,
            rules = group.OrderBy(value => value.traitDefinitionId, StringComparer.Ordinal)
                .ThenBy(value => value.ruleId, StringComparer.Ordinal)
                .Select(value => value.Clone())
                .ToList()
        }).ToArray();

    internal void RestoreTrustedTransactionSnapshot(
        IEnumerable<CharacterIdentityRuntimeStateSaveData> source)
    {
        Dictionary<string, Entry> restored = new(StringComparer.Ordinal);
        foreach (CharacterIdentityRuntimeStateSaveData character in
                 source ?? throw new ArgumentNullException(nameof(source)))
        {
            if (character == null
                || string.IsNullOrWhiteSpace(character.characterId)
                || !string.Equals(
                    character.characterId,
                    character.characterId.Trim(),
                    StringComparison.Ordinal)
                || character.rules == null)
                throw new InvalidOperationException(
                    "Trusted identity transaction snapshot is invalid.");
            foreach (CharacterIdentityRuleStateSaveData state in character.rules)
            {
                if (state == null
                    || state.revision <= 0
                    || string.IsNullOrWhiteSpace(state.traitDefinitionId)
                    || string.IsNullOrWhiteSpace(state.ruleId)
                    || !string.Equals(
                        state.traitDefinitionId,
                        state.traitDefinitionId.Trim(),
                        StringComparison.Ordinal)
                    || !string.Equals(
                        state.ruleId,
                        state.ruleId.Trim(),
                        StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "Trusted identity transaction rule snapshot is invalid.");
                string key = BuildKey(
                    character.characterId,
                    state.traitDefinitionId,
                    state.ruleId);
                if (!restored.TryAdd(key, new Entry
                    {
                        CharacterId = character.characterId,
                        State = state.Clone()
                    }))
                    throw new InvalidOperationException(
                        "Trusted identity transaction snapshot is duplicated.");
            }
        }

        states.Clear();
        foreach (KeyValuePair<string, Entry> pair in restored)
            states.Add(pair.Key, pair.Value);
        Revision++;
    }

    [GameplayInternalOnly(
        "Character narrative restore validates the complete candidate state before atomic replacement.",
        "CharacterNarrativeRuntime")]
    public void Restore(
        IEnumerable<CharacterIdentityRuntimeStateSaveData> source,
        IEnumerable<CharacterTraitSO> traitCatalog)
    {
        Dictionary<string, CharacterTraitSO> traits = (traitCatalog ?? Array.Empty<CharacterTraitSO>())
            .Where(value => value != null)
            .ToDictionary(value => value.DefinitionId.Value, StringComparer.Ordinal);
        Dictionary<string, Entry> restored = new(StringComparer.Ordinal);
        foreach (CharacterIdentityRuntimeStateSaveData character in source ?? Array.Empty<CharacterIdentityRuntimeStateSaveData>())
        {
            string characterId = Required(character?.characterId);
            foreach (CharacterIdentityRuleStateSaveData state in character.rules ?? new List<CharacterIdentityRuleStateSaveData>())
            {
                if (state == null || state.revision != 1)
                    throw new InvalidOperationException("Identity rule state has an invalid revision.");
                if (!traits.TryGetValue(Required(state.traitDefinitionId), out CharacterTraitSO trait)
                    || !(trait.identityRules ?? new List<CharacterIdentityRule>()).Any(rule => rule != null && string.Equals(rule.ruleId, state.ruleId?.Trim(), StringComparison.Ordinal)))
                    throw new InvalidOperationException($"Unknown identity rule state '{state?.traitDefinitionId}:{state?.ruleId}'.");
                if (state.ruleId == CharacterRitualFastingRuntime.StateRuleId)
                    CharacterRitualFastingRuntime.ValidateStatePayload(state.statePayload, characterId, state.traitDefinitionId);
                string key = BuildKey(characterId, state.traitDefinitionId, state.ruleId);
                if (!restored.TryAdd(key, new Entry
                    {
                        CharacterId = characterId,
                        State = state.Clone()
                    }))
                    throw new InvalidOperationException($"Duplicate identity rule state '{key}'.");
            }
        }
        states.Clear();
        foreach (var pair in restored) states.Add(pair.Key, pair.Value);
        Revision++;
    }

    private static string Required(string value) => string.IsNullOrWhiteSpace(value)
        ? throw new InvalidOperationException("Identity state key component is empty.")
        : value.Trim();

    private static string EscapeKeyPart(string value) => value
        .Replace("%", "%25")
        .Replace("+", "%2B");
}

[Serializable]
public sealed class CharacterPersistentNeedRuntimeState
{
    public int firstDeprivedDay = -1;
    public int lastSatisfiedDay = -1;
    public int lastMoodAppliedDay = -1;
}

public sealed class CharacterPersistentNeedRuntime
{
    private readonly CharacterIdentityStateStore states;
    private readonly IGameCalendar calendar;

    public CharacterPersistentNeedRuntime(
        CharacterIdentityStateStore states,
        IGameCalendar calendar)
    {
        this.states = states ?? throw new ArgumentNullException(nameof(states));
        this.calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
    }

    public float ResolveMoodDelta(CharacterActor actor, string eventId)
    {
        if (actor?.Progression == null || string.IsNullOrWhiteSpace(eventId))
            return 0f;
        string normalizedEvent = eventId.Trim();
        string characterId = actor.Identity?.PersistentId?.Trim() ?? string.Empty;
        if (characterId.Length == 0)
            throw new InvalidOperationException(
                "Persistent identity needs require a persistent character id.");
        int absoluteDay = calendar.Day;
        float moodDelta = 0f;

        foreach (CharacterTraitSO trait in actor.Progression.ResolveSelectedTraits()
                     .Where(value => value != null)
                     .OrderBy(value => value.id))
        foreach (PersistentNeedRule rule in (trait.identityRules
                     ?? new List<CharacterIdentityRule>())
                     .OfType<PersistentNeedRule>()
                     .OrderBy(value => value.priority)
                     .ThenBy(value => value.ruleId, StringComparer.Ordinal))
        {
            bool satisfied = string.Equals(
                rule.satisfiedEventId,
                normalizedEvent,
                StringComparison.Ordinal);
            bool deprived = string.Equals(
                rule.deprivedEventId,
                normalizedEvent,
                StringComparison.Ordinal);
            if (!satisfied && !deprived)
                continue;

            CharacterPersistentNeedRuntimeState state = Read(
                characterId,
                trait,
                rule);
            if (satisfied)
            {
                state.lastSatisfiedDay = absoluteDay;
                state.firstDeprivedDay = -1;
                state.lastMoodAppliedDay = absoluteDay;
                moodDelta += rule.satisfiedMoodDelta;
            }
            else
            {
                if (state.firstDeprivedDay < 0
                    || state.lastSatisfiedDay >= state.firstDeprivedDay)
                    state.firstDeprivedDay = absoluteDay;
                int deprivedDays = absoluteDay - state.firstDeprivedDay + 1;
                if (deprivedDays >= Math.Max(1, rule.deprivationDays)
                    && state.lastMoodAppliedDay != absoluteDay)
                {
                    state.lastMoodAppliedDay = absoluteDay;
                    moodDelta += rule.deprivedMoodDelta;
                }
            }
            states.Set(
                characterId,
                trait.DefinitionId.Value,
                rule.ruleId,
                1,
                JsonUtility.ToJson(state));
        }
        return moodDelta;
    }

    [GameplayInternalOnly(
        "Authoritative domain outcomes reset persistent-needs state without granting an invented outcome.",
        "ResearchIdentityEventAdapter|WorkIdentityEventAdapter")]
    public void MarkSatisfied(CharacterActor actor, string needId)
    {
        if (actor?.Progression == null || string.IsNullOrWhiteSpace(needId))
            return;
        string normalizedNeed = needId.Trim();
        string characterId = actor.Identity?.PersistentId?.Trim() ?? string.Empty;
        if (characterId.Length == 0)
            throw new InvalidOperationException(
                "Persistent identity needs require a persistent character id.");
        int absoluteDay = calendar.Day;
        foreach (CharacterTraitSO trait in actor.Progression.ResolveSelectedTraits()
                     .Where(value => value != null)
                     .OrderBy(value => value.id))
        foreach (PersistentNeedRule rule in (trait.identityRules
                     ?? new List<CharacterIdentityRule>())
                     .OfType<PersistentNeedRule>()
                     .Where(value => string.Equals(
                         value.needId,
                         normalizedNeed,
                         StringComparison.Ordinal)))
        {
            CharacterPersistentNeedRuntimeState state = Read(
                characterId,
                trait,
                rule);
            state.lastSatisfiedDay = absoluteDay;
            state.firstDeprivedDay = -1;
            states.Set(
                characterId,
                trait.DefinitionId.Value,
                rule.ruleId,
                1,
                JsonUtility.ToJson(state));
        }
    }

    private CharacterPersistentNeedRuntimeState Read(
        string characterId,
        CharacterTraitSO trait,
        PersistentNeedRule rule)
    {
        if (states.TryGet(
                characterId,
                trait.DefinitionId.Value,
                rule.ruleId,
                out CharacterIdentityRuleStateSaveData saved)
            && !string.IsNullOrWhiteSpace(saved.statePayload))
            return JsonUtility.FromJson<CharacterPersistentNeedRuntimeState>(
                       saved.statePayload)
                   ?? new CharacterPersistentNeedRuntimeState();
        return new CharacterPersistentNeedRuntimeState();
    }
}

[Serializable]
public sealed class ExtremeCraftInspirationRuntimeState
{
    public string lastProductDefinitionId = string.Empty;
    public string lastCompletionOperationId = string.Empty;
    public int consecutiveEligibleCompletions;
    public float lastCompletionElapsedSeconds = -1f;
}

public sealed class ExtremeCraftInspirationRuntime
{
    public const string RuleId =
        CharacterTraitIdentityRuleContract.MythicInspirationRuleId;
    private readonly CharacterIdentityStateStore states;
    private readonly CharacterMoodPolicyService moods;

    public ExtremeCraftInspirationRuntime(
        CharacterIdentityStateStore states,
        CharacterMoodPolicyService moods)
    {
        this.states = states ?? throw new ArgumentNullException(nameof(states));
        this.moods = moods ?? throw new ArgumentNullException(nameof(moods));
    }

    internal static bool TryResolveRule(
        CharacterActor maker,
        out ExtremeCraftInspirationRule rule)
    {
        rule = ExtremeTraitRuleAccess.ResolveRule<ExtremeCraftInspirationRule>(
            maker,
            CharacterTraitIdentityRuleContract.MythicInspirationTraitId,
            RuleId,
            out _);
        return rule != null;
    }

    [GameplayInternalOnly(
        "Only an authoritative eligible equipment or apparel completion may advance repetition state.",
        "CombatEquipmentCraftingRuntime|ApparelWorkOrderRuntime")]
    public float RecordEligibleCompletion(
        CharacterActor maker,
        string productDefinitionId,
        bool mythic,
        float elapsedSeconds,
        string operationId = "")
    {
        CharacterTraitSO trait = maker?.Progression?.ResolveSelectedTraits()
            .FirstOrDefault(value => value != null
                && value.id ==
                    CharacterTraitIdentityRuleContract.MythicInspirationTraitId);
        TryResolveRule(maker, out ExtremeCraftInspirationRule rule);
        string characterId = maker?.Identity?.PersistentId?.Trim() ?? string.Empty;
        string definitionId = productDefinitionId?.Trim() ?? string.Empty;
        if (trait == null || rule == null || characterId.Length == 0 || definitionId.Length == 0)
        {
            return 0f;
        }

        string traitDefinitionId = trait.DefinitionId.Value;
        ExtremeCraftInspirationRuntimeState state = new();
        if (states.TryGet(characterId, traitDefinitionId, RuleId, out CharacterIdentityRuleStateSaveData saved)
            && !string.IsNullOrWhiteSpace(saved.statePayload))
        {
            state = JsonUtility.FromJson<ExtremeCraftInspirationRuntimeState>(saved.statePayload)
                ?? new ExtremeCraftInspirationRuntimeState();
        }

        string canonicalOperationId = operationId?.Trim() ?? string.Empty;
        if (canonicalOperationId.Length > 0
            && string.Equals(
                state.lastCompletionOperationId,
                canonicalOperationId,
                StringComparison.Ordinal))
        {
            return 0f;
        }

        float resetSeconds = Mathf.Max(1, rule.resetAfterHours)
            * (GameCalendarRules.SecondsPerDay / 24f);
        bool reset = !string.Equals(
                state.lastProductDefinitionId,
                definitionId,
                StringComparison.Ordinal)
            || state.lastCompletionElapsedSeconds < 0f
            || elapsedSeconds - state.lastCompletionElapsedSeconds >= resetSeconds;
        state.consecutiveEligibleCompletions = reset
            ? 1
            : Mathf.Max(1, state.consecutiveEligibleCompletions + 1);
        state.lastProductDefinitionId = definitionId;
        state.lastCompletionElapsedSeconds = Mathf.Max(0f, elapsedSeconds);
        state.lastCompletionOperationId = canonicalOperationId;

        float moodDelta = 0f;
        if (mythic)
        {
            state.consecutiveEligibleCompletions = 0;
            state.lastProductDefinitionId = string.Empty;
            moodDelta = moods.Apply(
                maker,
                "mood:mythic-inspiration-success",
                rule.mythicMoodDelta,
                rule.mythicMoodDurationDays,
                "신화적 영감");
        }
        else if (state.consecutiveEligibleCompletions > rule.repetitionFreeCount)
        {
            float penalty = rule.repetitionMoodStep
                * (state.consecutiveEligibleCompletions - rule.repetitionFreeCount);
            moodDelta = moods.Apply(
                maker,
                "mood:repetitive-crafting",
                Mathf.Max(rule.repetitionMoodMinimum, penalty),
                1,
                "반복 제작 권태");
        }

        states.Set(
            characterId,
            traitDefinitionId,
            RuleId,
            revision: 1,
            JsonUtility.ToJson(state));
        return moodDelta;
    }
}

public sealed class CharacterIdentityRuleRouter
{
    public IReadOnlyList<(int TraitId, CharacterIdentityRule Rule)> Resolve(CharacterActor actor) =>
        (actor?.Progression?.ResolveSelectedTraits() ?? Array.Empty<CharacterTraitSO>())
        .Where(trait => trait != null)
        .SelectMany(trait => (trait.identityRules ?? new List<CharacterIdentityRule>())
            .Where(rule => rule != null)
            .Select(rule => (trait.id, rule)))
        .OrderBy(value => value.rule.priority)
        .ThenBy(value => value.id)
        .ThenBy(value => value.rule.ruleId, StringComparer.Ordinal)
        .Select(value => (value.id, value.rule))
        .ToArray();

    public float ResolveMood(CharacterActor actor, string eventId, float baseDelta)
    {
        string id = eventId?.Trim() ?? string.Empty;
        var rules = Resolve(actor);
        if (rules.Any(value => value.Rule is MoodImmunityRule immunity
                && string.Equals(immunity.eventId, id, StringComparison.Ordinal)))
            return 0f;
        float value = baseDelta;
        foreach (MoodTransformRule rule in rules.Select(item => item.Rule).OfType<MoodTransformRule>()
                     .Where(rule => string.Equals(rule.eventId, id, StringComparison.Ordinal)))
            value = value * rule.multiplier + rule.additiveDelta;
        value += rules.Select(item => item.Rule).OfType<EventMoodRule>()
            .Where(rule => string.Equals(rule.eventId, id, StringComparison.Ordinal))
            .Sum(rule => rule.moodDelta);
        return value;
    }

    public int ResolveMoodDurationDays(
        CharacterActor actor,
        string eventId,
        int fallbackDays)
    {
        string id = eventId?.Trim() ?? string.Empty;
        int[] authored = Resolve(actor)
            .Select(item => item.Rule)
            .Select(rule => rule switch
            {
                EventMoodRule mood when string.Equals(
                    mood.eventId,
                    id,
                    StringComparison.Ordinal) => mood.durationDays,
                PersistentNeedRule need when string.Equals(
                        need.satisfiedEventId,
                        id,
                        StringComparison.Ordinal)
                    || string.Equals(
                        need.deprivedEventId,
                        id,
                        StringComparison.Ordinal) => need.moodDurationDays,
                _ => 0
            })
            .Where(days => days > 0)
            .ToArray();
        return authored.Length > 0
            ? authored.Max()
            : Math.Max(0, fallbackDays);
    }

    public IReadOnlyList<PostActionConsequenceRule> ResolvePostAction(
        CharacterActor actor,
        string actionTag,
        CharacterCommandOrigin origin)
    {
        string normalizedTag = actionTag?.Trim() ?? string.Empty;
        return Resolve(actor)
            .Select(item => item.Rule)
            .OfType<PostActionConsequenceRule>()
            .Where(rule => string.Equals(rule.actionTag, normalizedTag, StringComparison.Ordinal))
            .Where(rule => !rule.directOrdersOnly || origin == CharacterCommandOrigin.DirectPlayerOrder)
            .ToArray();
    }
}

public static class CharacterAutonomousWorkPolicy
{
    public static bool IsAllowed(
        CharacterActor actor,
        WorkTypeId workTypeId,
        out string failureReason)
    {
        failureReason = string.Empty;
        if (actor == null || !workTypeId.IsValid)
            return true;

        string[] actionTags = ResolveActionTags(workTypeId);
        if (actionTags.Length == 0)
            return true;
        AutonomousWorkRestrictionRule rule = (actor.Progression?
                .ResolveSelectedTraits() ?? Array.Empty<CharacterTraitSO>())
            .Where(trait => trait != null)
            .OrderBy(trait => trait.id)
            .SelectMany(trait => trait.identityRules
                ?? new List<CharacterIdentityRule>())
            .OfType<AutonomousWorkRestrictionRule>()
            .Where(candidate => actionTags.Contains(
                candidate.actionTag?.Trim() ?? string.Empty,
                StringComparer.Ordinal))
            .OrderBy(candidate => candidate.priority)
            .ThenBy(candidate => candidate.ruleId, StringComparer.Ordinal)
            .FirstOrDefault(candidate => !IsRequiredConditionSatisfied(
                workTypeId,
                candidate.requiredConditionId));
        if (rule == null)
            return true;
        failureReason = string.IsNullOrWhiteSpace(rule.failureReason)
            ? $"특성 규칙 '{rule.ruleId}'이 자율 작업을 제한합니다."
            : rule.failureReason.Trim();
        return false;
    }

    private static string[] ResolveActionTags(WorkTypeId workTypeId)
    {
        if (workTypeId == BuiltInWorkTypeIds.Guard
            || workTypeId == BuiltInWorkTypeIds.Hunt
            || workTypeId == BuiltInWorkTypeIds.ThreatMitigation
            || workTypeId == BuiltInWorkTypeIds.Rescue)
            return new[] { "work:dangerous" };
        return Array.Empty<string>();
    }

    private static bool IsRequiredConditionSatisfied(
        WorkTypeId workTypeId,
        string conditionId)
    {
        if (string.IsNullOrWhiteSpace(conditionId))
            return false;
        return string.Equals(
                conditionId.Trim(),
                "condition:no-safe-alternative",
                StringComparison.Ordinal)
            && (workTypeId == BuiltInWorkTypeIds.Rescue
                || workTypeId == BuiltInWorkTypeIds.ThreatMitigation);
    }
}

public sealed class CharacterMoodPolicyService
{
    private const string RequiredFunctionalCapacityBelowThreshold =
        "RequiredFunctionalCapacityBelowThreshold";
    private readonly CharacterIdentityRuleRouter router;
    private readonly CharacterPersistentNeedRuntime persistentNeeds;
    public CharacterMoodApplicationRejection LastRejectedApplication { get; private set; }

    public CharacterMoodPolicyService(
        CharacterIdentityRuleRouter router,
        CharacterPersistentNeedRuntime persistentNeeds)
    {
        this.router = router ?? throw new ArgumentNullException(nameof(router));
        this.persistentNeeds = persistentNeeds
            ?? throw new ArgumentNullException(nameof(persistentNeeds));
    }

    [GameplayInternalOnly(
        "Typed identity adapters submit day-based mood impulses through immunity, transform and need policies.",
        "MealIdentityEventAdapter|WorkIdentityEventAdapter")]
    public float Apply(CharacterActor actor, string eventId, float baseDelta, int durationDays, string label)
        => ApplyDaysCore(actor, eventId, baseDelta, durationDays, label, publish: true, out _);

    internal float ApplyDaysBeforeOutcomeCommit(CharacterActor actor, string eventId, float baseDelta, int durationDays, string label)
        => ApplyDaysCore(actor, eventId, baseDelta, durationDays, label, publish: false, out _);

    internal float ApplyDaysWithoutNotification(CharacterActor actor, string eventId, float baseDelta,
        int durationDays, string label, out bool applied)
        => ApplyDaysCore(actor, eventId, baseDelta, durationDays, label, publish: false, out applied);

    private float ApplyDaysCore(CharacterActor actor, string eventId, float baseDelta, int durationDays, string label,
        bool publish, out bool applied)
    {
        applied = false;
        if (actor == null) return 0f;
        float resolved = router.ResolveMood(actor, eventId, baseDelta)
            + persistentNeeds.ResolveMoodDelta(actor, eventId);
        if (!Mathf.Approximately(resolved, 0f))
        {
            float durationSeconds = router.ResolveMoodDurationDays(
                    actor,
                    eventId,
                    durationDays)
                * GameCalendarRules.SecondsPerDay;
            if (resolved < 0f)
            {
                if (!TryResolveNegativeMoodDuration(
                        actor,
                        eventId,
                        durationSeconds,
                        durationDays * GameCalendarRules.SecondsPerDay,
                        "CharacterMoodPolicyService.Apply",
                        out durationSeconds))
                    return 0f;
            }
            applied = actor.ApplyResolvedMoodFactor(
                $"identity:{eventId}",
                label?.Trim() ?? eventId,
                resolved,
                Mathf.Max(0f, durationSeconds),
                1,
                publish);
        }
        return resolved;
    }

    [GameplayInternalOnly(
        "Legacy-duration domain impulses still enter the same identity mood policy.",
        "CharacterActor|CharacterDirectOrderCostPreviewService")]
    public float ApplySeconds(
        CharacterActor actor,
        string eventId,
        float baseDelta,
        float durationSeconds,
        string label,
        int maxStacks = 1,
        int absoluteDay = 0,
        GameplayNarrativeEventContext eventContext = null)
        => ApplySecondsCore(actor, eventId, baseDelta, durationSeconds, label,
            maxStacks, publish: true, absoluteDay: absoluteDay,
            eventContext: eventContext?.ToDomainContext(), applied: out _);

    internal float ApplySecondsFromEvent(CharacterActor actor, string eventId, float baseDelta,
        float durationSeconds, string label, int maxStacks, int absoluteDay, CharacterEventContext eventContext)
        => ApplySecondsCore(actor, eventId, baseDelta, durationSeconds, label,
            maxStacks, publish: true, absoluteDay: absoluteDay, eventContext: eventContext, applied: out _);

    internal float ApplySecondsBeforeOutcomeCommit(
        CharacterActor actor, string eventId, float baseDelta, float durationSeconds,
        string label, int maxStacks, out bool applied)
        => ApplySecondsCore(actor, eventId, baseDelta, durationSeconds, label,
            maxStacks, publish: false, absoluteDay: 0, eventContext: null,
            applied: out applied);

    private float ApplySecondsCore(
        CharacterActor actor, string eventId, float baseDelta, float durationSeconds,
        string label, int maxStacks, bool publish, int absoluteDay,
        CharacterEventContext eventContext, out bool applied)
    {
        if (absoluteDay < 0)
            throw new ArgumentOutOfRangeException(nameof(absoluteDay));
        applied = false;
        if (actor == null) return 0f;
        float resolved = router.ResolveMood(actor, eventId, baseDelta)
            + persistentNeeds.ResolveMoodDelta(actor, eventId);
        if (!Mathf.Approximately(resolved, 0f))
        {
            float resolvedDuration = Mathf.Max(0f, durationSeconds);
            int authoredDays = router.ResolveMoodDurationDays(
                actor,
                eventId,
                0);
            if (authoredDays > 0)
                resolvedDuration = authoredDays * GameCalendarRules.SecondsPerDay;
            if (resolved < 0f)
            {
                if (!TryResolveNegativeMoodDuration(
                        actor,
                        eventId,
                        resolvedDuration,
                        durationSeconds,
                        "CharacterMoodPolicyService.ApplySeconds",
                        out resolvedDuration))
                    return 0f;
            }
            applied = actor.ApplyResolvedMoodFactorFromEvent(
                eventId?.Trim() ?? string.Empty,
                label?.Trim() ?? eventId,
                resolved,
                Mathf.Max(0f, resolvedDuration),
                Mathf.Max(1, maxStacks),
                publish,
                absoluteDay,
                eventContext);
        }
        return resolved;
    }

    private bool TryResolveNegativeMoodDuration(
        CharacterActor actor,
        string eventId,
        float durationSeconds,
        float traceInputSeconds,
        string consumerId,
        out float resolvedDuration)
    {
        CharacterPerformanceSnapshot duration = actor.Stats.EvaluatePerformanceValue(
            CharacterPerformanceFormulaIds.NegativeMoodDuration);
        if (duration.IsApplicable)
        {
            resolvedDuration = durationSeconds * duration.Value;
            CharacterPerformanceExecutionTrace.Record(
                CharacterPerformanceFormulaIds.NegativeMoodDuration,
                consumerId,
                traceInputSeconds,
                resolvedDuration,
                eventId);
            return true;
        }

        if (string.Equals(
                duration.Failure?.Code,
                RequiredFunctionalCapacityBelowThreshold,
                StringComparison.Ordinal))
        {
            LastRejectedApplication = new CharacterMoodApplicationRejection(
                actor,
                eventId,
                duration.Failure);
            resolvedDuration = 0f;
            return false;
        }

        throw new InvalidOperationException(
            duration.Failure?.Message
            ?? "Negative mood duration is unavailable.");
    }
}

public readonly struct SocialConflictCommittedReceiptEvent
{
    public SocialConflictCommittedReceiptEvent(
        string operationId,
        CharacterId instigator,
        CharacterId target,
        CharacterId customer,
        SpeciesCultureId instigatorCulture,
        SpeciesCultureId targetCulture,
        BuildingInstanceId facilityInstanceId,
        CoreGridCell location,
        int absoluteDay)
    {
        OperationId = string.IsNullOrWhiteSpace(operationId)
            ? throw new ArgumentException("Social conflict operation id is required.")
            : operationId.Trim();
        Instigator = instigator.IsValid
            ? instigator
            : throw new ArgumentException("Social conflict instigator is required.");
        Target = target.IsValid
            ? target
            : throw new ArgumentException("Social conflict target is required.");
        Customer = customer.IsValid
            ? customer
            : throw new ArgumentException("Social conflict customer is required.");
        InstigatorCulture = instigatorCulture.IsValid
            ? instigatorCulture
            : throw new ArgumentException("Instigator culture is required.");
        TargetCulture = targetCulture.IsValid
            ? targetCulture
            : throw new ArgumentException("Target culture is required.");
        if (Instigator.Equals(Target))
        {
            throw new ArgumentException(
                "Social conflict participants must be distinct.");
        }
        if (!Customer.Equals(Instigator) && !Customer.Equals(Target))
        {
            throw new ArgumentException(
                "Social conflict customer must be a participant.");
        }
        if (InstigatorCulture.Equals(TargetCulture))
        {
            throw new ArgumentException(
                "Social conflict cultures must be distinct.");
        }
        FacilityInstanceId = facilityInstanceId.IsValid
            ? facilityInstanceId
            : throw new ArgumentException("Visitor facility is required.");
        Location = location;
        AbsoluteDay = Math.Max(1, absoluteDay);
    }

    public string OperationId { get; }
    public CharacterId Instigator { get; }
    public CharacterId Target { get; }
    public CharacterId Customer { get; }
    public SpeciesCultureId InstigatorCulture { get; }
    public SpeciesCultureId TargetCulture { get; }
    public BuildingInstanceId FacilityInstanceId { get; }
    public CoreGridCell Location { get; }
    public int AbsoluteDay { get; }
}

public sealed class CharacterMoodApplicationRejection
{
    public CharacterMoodApplicationRejection(
        CharacterActor actor,
        string eventId,
        CharacterPerformanceFailure failure)
    {
        Actor = actor;
        EventId = eventId?.Trim() ?? string.Empty;
        Failure = failure == null
            ? null
            : new CharacterPerformanceFailure
            {
                Code = failure.Code,
                CapacityId = failure.CapacityId,
                CurrentValue = failure.CurrentValue,
                RequiredValue = failure.RequiredValue,
                Message = failure.Message
            };
    }

    public CharacterActor Actor { get; }
    public string EventId { get; }
    public CharacterPerformanceFailure Failure { get; }
}

public sealed class CombatIdentityEventAdapter : IStartable, IDisposable
{
    private readonly IGameEventBus events;
    private readonly ICharacterWorldQuery world;
    private readonly CharacterMoodPolicyService moods;
    private IDisposable subscription;

    public CombatIdentityEventAdapter(IGameEventBus events, ICharacterWorldQuery world, CharacterMoodPolicyService moods)
    { this.events = events ?? throw new ArgumentNullException(nameof(events)); this.world = world ?? throw new ArgumentNullException(nameof(world)); this.moods = moods ?? throw new ArgumentNullException(nameof(moods)); }

    [GameplayInternalOnly(
        "The runtime entry-point container starts the registered combat identity adapter.",
        "IStartable|DungeonCharacterRegistration")]
    public void Start() => subscription ??= events.Subscribe<CharacterKilledEvent>(OnKilled);

    [GameplayInternalOnly(
        "The runtime lifetime container disposes the combat identity subscription.",
        "IDisposable|DungeonCharacterRegistration")]
    public void Dispose() { subscription?.Dispose(); subscription = null; }

    private void OnKilled(CharacterKilledEvent gameEvent)
    {
        CharacterActor killer = Find(gameEvent.Killer);
        string guiltEvent = gameEvent.WasInnocent
            ? "mood:innocent-kill-guilt"
            : gameEvent.WasPrisoner
                ? "mood:hostile-execution-guilt"
                : "mood:hostile-kill-guilt";
        float guilt = gameEvent.WasInnocent ? -8f : -3f;
        if (gameEvent.WasPrisoner && killer != null)
        {
            guilt *= killer.GetDetailedStatMultiplier(
                "character:combat-stress",
                new[] { "event:hostile-execution" });
        }
        moods.Apply(killer, guiltEvent, guilt, 3, "살해의 기억");
        foreach (CharacterId witnessId in gameEvent.Witnesses)
            moods.Apply(Find(witnessId), "mood:witnessed-kill", -2f, 2, "살해 목격");
    }

    private CharacterActor Find(CharacterId id) => world.Characters.FirstOrDefault(actor =>
        CharacterPersistentIdentity.TryGet(actor, out CharacterId candidate) && candidate.Equals(id));
}
