#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

public static class PublicFactNormalizationB49Reference
{
    public static NarrativePublicFact[] NormalizeFacts(
        IEnumerable<NarrativePublicFactInput> source,
        IReadOnlyCollection<NarrativePublicEntity> entities)
    {
        Dictionary<string, string> tupleByProjectedId = new(StringComparer.Ordinal);
        HashSet<string> sourceTuples = new(StringComparer.Ordinal);
        HashSet<string> entityIds = entities.Select(value => value.EntityId)
            .ToHashSet(StringComparer.Ordinal);
        List<NarrativePublicFact> result = new();
        foreach (NarrativePublicFactInput input in source ?? Array.Empty<NarrativePublicFactInput>())
        {
            if (input == null)
                throw new InvalidOperationException("Public fact input cannot contain null.");
            string tuple = BuildCanonicalFactTuple(
                input.Domain,
                input.OriginalFactId,
                input.SourceSubjectId);
            if (!sourceTuples.Add(tuple))
                throw new InvalidOperationException("Duplicate public fact source tuple.");
            string factId = "public-fact:" + NarrativeInferenceHash.ComputeSha256Utf8(tuple);
            if (tupleByProjectedId.TryGetValue(factId, out string existingTuple)
                && !string.Equals(existingTuple, tuple, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Distinct public fact source tuples produced one ID '{factId}'.");
            }
            tupleByProjectedId[factId] = tuple;

            string publicSubject = OptionalId(input.PublicSubjectId, nameof(input.PublicSubjectId));
            if (publicSubject.Length > 0 && !entityIds.Contains(publicSubject))
                throw new InvalidOperationException(
                    $"Public fact '{factId}' references unresolved subject '{publicSubject}'.");
            if (input.LastDay < 0 || input.Count < 0 || input.MilestoneCount < 0)
                throw new InvalidOperationException("Public fact numeric metadata cannot be negative.");
            const NarrativePublicFactCategory knownCategories =
                NarrativePublicFactCategory.Background
                | NarrativePublicFactCategory.Relationship
                | NarrativePublicFactCategory.Memory
                | NarrativePublicFactCategory.PriorHistory;
            if ((input.Category & ~knownCategories) != 0)
                throw new InvalidOperationException(
                    "Public fact contains an unknown reference category.");
            string outcome = RequireComponent(input.Outcome, nameof(input.Outcome), 512, allowEmpty: true);
            NarrativePublicEventInput eventData = NormalizeEventInput(input.EventData, entityIds);
            if (eventData != null
                && !string.Equals(publicSubject, eventData.TargetId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Public fact '{factId}' subject does not match its event target.");
            }
            if (eventData != null
                && !string.Equals(outcome, eventData.Outcome, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Public fact '{factId}' outcome does not match its event outcome.");
            }
            if (eventData != null
                && (input.LastDay != eventData.Day || input.Count != eventData.Count))
            {
                throw new InvalidOperationException(
                    $"Public fact '{factId}' time/count metadata does not match its event.");
            }

            result.Add(new NarrativePublicFact(
                factId,
                RequireComponent(input.Domain, nameof(input.Domain), 128, allowEmpty: false),
                RequireComponent(input.OriginalFactId, nameof(input.OriginalFactId), 512, allowEmpty: false),
                RequireComponent(input.SourceSubjectId, nameof(input.SourceSubjectId), 512, allowEmpty: true),
                publicSubject,
                RequireText(input.Text, nameof(input.Text), 2000),
                input.Priority,
                input.Category,
                outcome,
                input.LastDay,
                input.Count,
                input.MilestoneCount,
                input.TotalValue?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                eventData,
                tuple));
        }
        return result.ToArray();
    }

    public static string BuildCanonicalFactTuple(
        string domain,
        string originalFactId,
        string sourceSubjectId)
    {
        string canonicalDomain = RequireComponent(domain, nameof(domain), 128, allowEmpty: false);
        string canonicalFact = RequireComponent(
            originalFactId,
            nameof(originalFactId),
            512,
            allowEmpty: false);
        string canonicalSubject = RequireComponent(
            sourceSubjectId,
            nameof(sourceSubjectId),
            512,
            allowEmpty: true);
        StringBuilder builder = new();
        AppendLengthPrefixed(builder, "domain", canonicalDomain);
        AppendLengthPrefixed(builder, "originalFactId", canonicalFact);
        AppendLengthPrefixed(builder, "subjectId", canonicalSubject);
        return builder.ToString();
    }

    private static NarrativePublicEventInput NormalizeEventInput(
        NarrativePublicEventInput input,
        ISet<string> entityIds)
    {
        if (input == null) return null;
        string actor = OptionalId(input.ActorId, nameof(input.ActorId));
        string target = OptionalId(input.TargetId, nameof(input.TargetId));
        if ((actor.Length > 0 && !entityIds.Contains(actor))
            || (target.Length > 0 && !entityIds.Contains(target)))
        {
            throw new InvalidOperationException(
                "Public event contains an unresolved actor or target entity.");
        }
        if (input.Count <= 0 || input.Day < 0 || input.Generation < 0)
            throw new InvalidOperationException(
                "Public event count must be positive and optional time metadata cannot be negative.");
        return new NarrativePublicEventInput(
            RequireComponent(input.EvidenceId, nameof(input.EvidenceId), 512, allowEmpty: true),
            actor,
            target,
            RequireId(input.EventType, nameof(input.EventType)),
            RequireComponent(input.Outcome, nameof(input.Outcome), 512, allowEmpty: true),
            input.Day,
            input.Count,
            input.Generation);
    }

    private static string RequireId(string value, string parameterName)
    {
        string normalized = RequireComponent(value, parameterName, 512, allowEmpty: false);
        if (normalized.Any(char.IsWhiteSpace))
            throw new ArgumentException("Public narrative identifiers cannot contain whitespace.", parameterName);
        return normalized;
    }

    private static string OptionalId(string value, string parameterName)
    {
        string normalized = RequireComponent(value, parameterName, 512, allowEmpty: true);
        if (normalized.Any(char.IsWhiteSpace))
            throw new ArgumentException("Public narrative identifiers cannot contain whitespace.", parameterName);
        return normalized;
    }

    private static string RequireText(string value, string parameterName, int maximumLength)
    {
        string normalized = (value ?? string.Empty)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();
        if (normalized.Length == 0 || normalized.Length > maximumLength)
            throw new ArgumentException(
                $"Public narrative text must contain 1..{maximumLength} characters.",
                parameterName);
        return normalized;
    }

    private static string RequireComponent(
        string value,
        string parameterName,
        int maximumLength,
        bool allowEmpty)
    {
        string normalized = value?.Trim() ?? string.Empty;
        if ((!allowEmpty && normalized.Length == 0) || normalized.Length > maximumLength)
            throw new ArgumentException(
                $"Public narrative value must contain {(allowEmpty ? 0 : 1)}..{maximumLength} characters.",
                parameterName);
        return normalized;
    }

    internal static void AppendLengthPrefixed(
        StringBuilder builder,
        string field,
        string value)
    {
        string normalized = value ?? string.Empty;
        builder.Append(field).Append('#')
            .Append(Encoding.UTF8.GetByteCount(normalized).ToString(CultureInfo.InvariantCulture))
            .Append(':').Append(normalized).Append(';');
    }

}
#endif
