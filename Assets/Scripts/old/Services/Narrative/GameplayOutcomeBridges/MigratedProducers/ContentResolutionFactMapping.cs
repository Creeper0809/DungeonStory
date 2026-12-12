using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal static class ContentResolutionFactMapping
{
    internal static MigratedDomainFactCapture Capture(
        ContentResolutionFact fact)
    {
        ContentResolutionFactData data = fact.Snapshot();
        V20ResolvedEventResult resolution =
            ContentResolutionFact.ToResult(data.resolution);
        string operationId = data.operationId.Trim();
        string index = data.resolutionIndex.ToString("D4");
        GameplayOperationId rootOperationId = new(
            "content-resolution:"
            + NarrativeInferenceHash.ComputeSha256Utf8(operationId));
        string childIdentity = rootOperationId.Value + ":resolution:" + index;
        MigratedProducerOutcomeDetails details = CreateDetails(
            operationId,
            rootOperationId,
            childIdentity,
            resolution,
            data,
            includeDurableEquipment: data.resolutionIndex == 0);

        return new MigratedDomainFactCapture(
            MigratedProducerOutcomeKind.V20ResolvedEventResult,
            operationId + ":resolution:" + index,
            Math.Max(1, data.absoluteDay),
            GameplayOutcomeStatus.Succeeded,
            details);
    }

    private static MigratedProducerOutcomeDetails CreateDetails(
        string operationId,
        GameplayOperationId rootOperationId,
        string childIdentity,
        V20ResolvedEventResult resolution,
        ContentResolutionFactData data,
        bool includeDurableEquipment)
    {
        List<MigratedProducerOutcomeSubject> subjects = new();
        foreach (string characterId in resolution.ParticipantCharacterIds
                     .Where(value => !string.IsNullOrWhiteSpace(value))
                     .Distinct(StringComparer.Ordinal))
        {
            AddSubject(
                subjects,
                MigratedProducerOutcomeIds.CharacterKind,
                characterId,
                characterId,
                MigratedProducerOutcomeIds.ActorRole);
        }
        if (!string.IsNullOrWhiteSpace(resolution.ContextFactionId))
        {
            AddSubject(
                subjects,
                MigratedProducerOutcomeIds.FactionKind,
                resolution.ContextFactionId,
                resolution.ContextFactionId,
                MigratedProducerOutcomeIds.FactionRole);
        }
        for (int index = 0; index < resolution.Effects.Count; index++)
        {
            V20ContentEffect effect = resolution.Effects[index];
            if (effect == null || !effect.IsValid) continue;
            V20EffectApplicationEvidence[] projections = resolution.Applications
                .Where(value => value.effectIndex == index && value.projectionVersion == 1).ToArray();
            if (projections.Length > 0)
            {
                foreach (V20EffectApplicationEvidence projection in projections)
                    AddSubject(subjects, new GameplayEntityKindId(projection.targetKindId),
                        projection.targetId, projection.targetId, new GameplayRoleId(projection.targetRoleId));
                continue;
            }
            // Explicit compatibility for facts written before projectionVersion 1.
            // New receipts carry their executing handler's frozen identity and unit.
            if (string.IsNullOrWhiteSpace(effect.targetId))
                continue;
            GameplayEntityKindId kind = effect.kind switch
            {
                V20ContentEffectKind.ItemGrant
                    or V20ContentEffectKind.ItemConsume =>
                    MigratedProducerOutcomeIds.ItemDefinitionKind,
                V20ContentEffectKind.FactionRapport
                    or V20ContentEffectKind.FactionGrievance
                    or V20ContentEffectKind.FactionObligation =>
                    MigratedProducerOutcomeIds.FactionKind,
                _ => MigratedProducerOutcomeIds.OperationKind
            };
            GameplayRoleId role = effect.kind switch
            {
                V20ContentEffectKind.ItemGrant =>
                    MigratedProducerOutcomeIds.RewardRole,
                V20ContentEffectKind.ItemConsume =>
                    MigratedProducerOutcomeIds.SourceRole,
                V20ContentEffectKind.FactionRapport
                    or V20ContentEffectKind.FactionGrievance
                    or V20ContentEffectKind.FactionObligation =>
                    MigratedProducerOutcomeIds.FactionRole,
                _ => MigratedProducerOutcomeIds.TargetRole
            };
            AddSubject(
                subjects,
                kind,
                effect.targetId,
                effect.targetId,
                role);
        }
        if (subjects.Count == 0)
        {
            AddSubject(
                subjects,
                MigratedProducerOutcomeIds.OperationKind,
                childIdentity,
                string.IsNullOrWhiteSpace(resolution.DisplayName)
                    ? resolution.DefinitionId
                    : resolution.DisplayName,
                MigratedProducerOutcomeIds.OperationRole);
        }

        List<GameplayOutcomeMetric> metrics = new();
        List<GameplayOutcomeFact> facts = new()
        {
            new GameplayOutcomeFact(
                MigratedProducerOutcomeIds.OperationFact,
                operationId.Trim()),
            new GameplayOutcomeFact(
                MigratedProducerOutcomeIds.IdentityFact,
                resolution.DefinitionId),
            new GameplayOutcomeFact(
                MigratedProducerOutcomeIds.ActionFact,
                resolution.ResolutionId),
            new GameplayOutcomeFact(
                MigratedProducerOutcomeIds.StateBeforeFingerprintFact,
                string.IsNullOrWhiteSpace(data.stateBeforeFingerprint)
                    ? "unavailable"
                    : data.stateBeforeFingerprint),
            new GameplayOutcomeFact(
                MigratedProducerOutcomeIds.StateAfterFingerprintFact,
                string.IsNullOrWhiteSpace(data.stateAfterFingerprint)
                    ? "unavailable"
                    : data.stateAfterFingerprint)
        };
        if (!string.IsNullOrWhiteSpace(resolution.OccurrenceInstanceId))
        {
            facts.Add(new GameplayOutcomeFact(
                MigratedProducerOutcomeIds.OccurrenceFact,
                resolution.OccurrenceInstanceId));
        }

        int effectIndex = 0;
        foreach (V20ContentEffect effect in resolution.Effects
                     .Where(value => value != null && value.IsValid))
        {
            string childCommitId = ChildCommitId(data, effect.kind);
            if ((effect.kind is V20ContentEffectKind.Money
                    or V20ContentEffectKind.ItemGrant
                    or V20ContentEffectKind.ItemConsume)
                && string.IsNullOrWhiteSpace(childCommitId))
            {
                throw new InvalidOperationException(
                    "V20 transactional effect is missing its exact child commit identity: "
                    + effect.kind + ".");
            }
            V20EffectApplicationEvidence projection = resolution.Applications.FirstOrDefault(
                value => value.effectIndex == effectIndex && value.projectionVersion == 1);
            GameplayEntityId reference = projection != null
                ? new GameplayEntityId(new GameplayEntityKindId(projection.targetKindId), projection.targetId)
                : ResolveEffectReference(subjects, resolution, effect);
            metrics.Add(new GameplayOutcomeMetric(
                MigratedProducerOutcomeIds.AmountMetric,
                projection?.appliedAmount ?? effect.amount,
                projection != null ? new GameplayMetricUnitId(projection.metricUnitId) : EffectUnit(effect.kind),
                reference));
            facts.Add(new GameplayOutcomeFact(
                MigratedProducerOutcomeIds.EffectFact,
                "index=" + effectIndex
                + "; kind=" + effect.kind
                + "; target=" + (string.IsNullOrWhiteSpace(effect.targetId)
                    ? "participants"
                    : effect.targetId)
                + "; amount=" + effect.amount.ToString(
                    "R",
                    CultureInfo.InvariantCulture)
                + "; durationDays=" + effect.durationDays
                + "; childOutcomeId=" + (childCommitId.Length == 0
                    ? "none"
                    : childCommitId)));
            effectIndex++;
        }

        string[] effectDetails = facts
            .Where(value => value.FactId.Equals(
                MigratedProducerOutcomeIds.EffectFact))
            .Select(value => value.Value)
            .ToArray();
        facts.RemoveAll(value => value.FactId.Equals(
            MigratedProducerOutcomeIds.EffectFact));
        if (effectDetails.Length > 0)
        {
            ContentResolutionEvidenceEncoding.Append(facts,
                MigratedProducerOutcomeIds.EffectFact,
                string.Join(" | ", effectDetails));
        }

        string[] applicationDetails = resolution.Applications
            .Select(application =>
                "effectIndex=" + application.effectIndex
                + "; target=" + application.targetId
                + "; status=" + application.status.ToString()
                    .ToLowerInvariant()
                + "; requested=" + FormatFloat(application.requestedAmount)
                + "; applied=" + FormatFloat(application.appliedAmount)
                + "; before=" + application.beforeValue
                + "; after=" + application.afterValue
                + "; semantic=" + application.semantic
                + "; childOutcomeId="
                + (string.IsNullOrWhiteSpace(application.childCommitId)
                    ? "none"
                    : application.childCommitId))
            .ToArray();
        if (applicationDetails.Length > 0)
        {
            ContentResolutionEvidenceEncoding.Append(facts,
                MigratedProducerOutcomeIds.EffectApplicationFact,
                string.Join(" | ", applicationDetails));
        }
        if (subjects.Count > GameplayOutcomeBufferLimits.AbsoluteMaximumParticipantsPerOutcome
            || subjects.Count > GameplayOutcomeBufferLimits.AbsoluteMaximumSubjectsPerOutcome
            || metrics.Count > 16
            // The adapter adds the source type and summary facts.
            || facts.Count > GameplayOutcomeBufferLimits.AbsoluteMaximumFactsPerOutcome - 2)
        {
            throw new InvalidOperationException(
                "V20 resolved-event evidence exceeds fixed ledger capacity: "
                + "subjects=" + subjects.Count
                + "; metrics=" + metrics.Count
                + "; facts=" + facts.Count + ".");
        }

        MigratedProducerOutcomeDetails details = new(
            subjects.ToArray(),
            metrics.ToArray(),
            facts.ToArray(),
            "캠페인 사건 해결: definition=" + resolution.DefinitionId
            + "; resolution=" + resolution.ResolutionId
            + "; participants=" + resolution.ParticipantCharacterIds.Count
            + "; effects=" + effectIndex
            + "; faction=" + (string.IsNullOrWhiteSpace(
                resolution.ContextFactionId)
                ? "none"
                : resolution.ContextFactionId),
            new GameplayOutcomeCausation(
                default,
                rootOperationId,
                "campaign-event-effect-resolved"));
        return DurableFacilityEquipmentOutcomeEncoding.Append(
            details,
            includeDurableEquipment
                ? data.durableEquipmentStackId
                : string.Empty,
            includeDurableEquipment
                ? data.durableEquipmentItemId
                : string.Empty,
            includeDurableEquipment
                ? data.durableEquipmentContext
                : string.Empty);
    }

    private static string ChildCommitId(
        ContentResolutionFactData data,
        V20ContentEffectKind kind) => kind switch
    {
        V20ContentEffectKind.Money => data.moneyTransactionId,
        V20ContentEffectKind.ItemConsume => data.itemConsumptionOperationId,
        V20ContentEffectKind.ItemGrant => data.itemGrantBatchCommitId,
        _ => string.Empty
    };

    private static GameplayEntityId ResolveEffectReference(
        IReadOnlyList<MigratedProducerOutcomeSubject> subjects,
        V20ResolvedEventResult resolution,
        V20ContentEffect effect)
    {
        if (RequiresCharacter(effect.kind))
        {
            string participant = resolution.ParticipantCharacterIds
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            if (!string.IsNullOrWhiteSpace(participant))
            {
                return new GameplayEntityId(
                    MigratedProducerOutcomeIds.CharacterKind,
                    participant);
            }
        }
        if (!string.IsNullOrWhiteSpace(effect.targetId))
        {
            MigratedProducerOutcomeSubject target = subjects.FirstOrDefault(
                value => string.Equals(
                    value.EntityId.Value,
                    effect.targetId,
                    StringComparison.Ordinal));
            if (target.EntityId.IsValid)
                return target.EntityId;
        }
        return subjects[0].EntityId;
    }

    private static GameplayMetricUnitId EffectUnit(
        V20ContentEffectKind kind) => V21ContentEffectExecutionRegistry.Default.Require(kind).MetricUnit;

    private static void AddSubject(
        ICollection<MigratedProducerOutcomeSubject> subjects,
        GameplayEntityKindId kind,
        string stableId,
        string displayName,
        GameplayRoleId role)
    {
        string normalized = stableId?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
            return;
        MigratedProducerOutcomeSubject candidate = new(
            kind,
            normalized,
            string.IsNullOrWhiteSpace(displayName)
                ? normalized
                : displayName,
            role);
        if (subjects.Any(value => value.EntityId == candidate.EntityId))
            return;
        subjects.Add(candidate);
    }

    private static bool RequiresCharacter(V20ContentEffectKind kind) =>
        V21ContentEffectExecutionRegistry.Default.Require(kind).MinimumParticipants > 0;

    private static string FormatFloat(float value) => value.ToString(
        "R",
        CultureInfo.InvariantCulture);
}

/// <summary>Preserves complete content evidence across bounded ledger fact values.</summary>
public static class ContentResolutionEvidenceEncoding
{
    internal static void Append(List<GameplayOutcomeFact> facts,
        GameplayOutcomeFactId factId, string value)
    {
        int limit = GameplayOutcomeBufferLimits.MaximumFactValueUtf16Length;
        if (value.Length <= limit)
        {
            facts.Add(new GameplayOutcomeFact(factId, value));
            return;
        }

        int part = 0;
        for (int offset = 0; offset < value.Length; part++)
        {
            int length = Math.Min(limit, value.Length - offset);
            if (offset + length < value.Length && char.IsHighSurrogate(value[offset + length - 1]))
                length--;
            facts.Add(new GameplayOutcomeFact(part == 0 ? factId : PartId(factId, part),
                value.Substring(offset, length)));
            offset += length;
        }
        facts.Add(new GameplayOutcomeFact(new GameplayOutcomeFactId(factId.Value + ":part-count"),
            part.ToString(CultureInfo.InvariantCulture)));
    }

    public static string ReadApplications(GameplayOutcomeSnapshot outcome) =>
        Read(outcome, MigratedProducerOutcomeIds.EffectApplicationFact);

    public static string ReadEffects(GameplayOutcomeSnapshot outcome) =>
        Read(outcome, MigratedProducerOutcomeIds.EffectFact);

    private static string Read(GameplayOutcomeSnapshot outcome, GameplayOutcomeFactId factId)
    {
        if (outcome == null) throw new ArgumentNullException(nameof(outcome));
        string first = outcome.facts.Single(fact => fact != null && fact.factId == factId.Value).value;
        GameplayOutcomeFactSnapshot count = outcome.facts.SingleOrDefault(fact =>
            fact != null && fact.factId == factId.Value + ":part-count");
        if (count == null) return first;
        if (!int.TryParse(count.value, NumberStyles.None, CultureInfo.InvariantCulture, out int parts)
            || parts < 2 || parts > GameplayOutcomeBufferLimits.AbsoluteMaximumFactsPerOutcome)
            throw new InvalidOperationException("Invalid content evidence part count: " + factId.Value);

        var text = new System.Text.StringBuilder(first);
        for (int part = 1; part < parts; part++)
        {
            string id = PartId(factId, part).Value;
            text.Append(outcome.facts.Single(fact => fact != null && fact.factId == id).value);
        }
        return text.ToString();
    }

    private static GameplayOutcomeFactId PartId(GameplayOutcomeFactId factId, int part) =>
        new(factId.Value + ":part:" + part.ToString("D2", CultureInfo.InvariantCulture));
}
