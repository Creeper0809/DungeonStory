#if UNITY_EDITOR
using System;
using System.Collections.Generic;

public sealed partial class GameplayOutcomeLedger
{
    internal GameplayOutcomeQueryPage ReferenceGetGlobal(OutcomeCursor cursor, OutcomeFilter filter)
    {
        lock (gate)
            return ReferenceBuildQueryPage(default, default, cursor, filter, entityOnly: false, operationOnly: false);
    }

    internal GameplayOutcomeQueryPage ReferenceGetForEntity(
        GameplayEntityId id,
        OutcomeCursor cursor,
        OutcomeFilter filter)
    {
        if (!id.IsValid)
            return new GameplayOutcomeQueryPage(Array.Empty<GameplayOutcomeQueryItem>(), OutcomeCursor.FirstPage(cursor.Limit));
        lock (gate)
            return ReferenceBuildQueryPage(id, default, cursor, filter, entityOnly: true, operationOnly: false);
    }

    internal GameplayOutcomeQueryPage ReferenceGetForOperation(GameplayOperationId id)
    {
        if (!id.IsValid)
            return new GameplayOutcomeQueryPage(Array.Empty<GameplayOutcomeQueryItem>(), OutcomeCursor.FirstPage());
        lock (gate)
            return ReferenceBuildQueryPage(default, id, OutcomeCursor.FirstPage(200), OutcomeFilter.All, entityOnly: false, operationOnly: true);
    }

    private GameplayOutcomeQueryPage ReferenceBuildQueryPage(
        GameplayEntityId entityId,
        GameplayOperationId operationId,
        OutcomeCursor cursor,
        OutcomeFilter filter,
        bool entityOnly,
        bool operationOnly)
    {
        RequireQueryCalendarNoLock();
        List<GameplayOutcomeQueryItem> items = new List<GameplayOutcomeQueryItem>(cursor.Limit + 16);
        HashSet<string> emittedSharedAggregates = entityOnly || operationOnly
            ? null
            : new HashSet<string>(StringComparer.Ordinal);
        for (int slot = state.PublishedPageIndices.Count - 1; slot >= 0; slot--)
        {
            int pageIndex = state.PublishedPageIndices[slot];
            if (pageIndex < 0)
                continue;
            GameplayOutcomeValuePage page = state.Pool.Get(pageIndex);
            if (!IsPublished(page)
                || !IsAfterCursor(page.Sequence, 1, page.OutcomeId.ToString(), cursor)
                || page.StorageTier == NarrativeMemoryTier.Compacted
                || page.StorageTier == NarrativeMemoryTier.Forgotten
                || !MatchesFilter(page, filter)
                || operationOnly && page.OperationId != operationId
                || entityOnly && !HasVisibleSubject(page, entityId))
                continue;
            items.Add(new GameplayOutcomeQueryItem(GameplayOutcomeSnapshotCodec.Capture(page)));
        }
        if (filter.IncludeCompacted && !operationOnly)
        {
            for (int index = 0; index < state.CompactedMemories.Count; index++)
            {
                CompactedNarrativeMemorySnapshot memory = state.CompactedMemories[index];
                if (!IsAfterCursor(memory.lastSequence, 2, memory.memoryId, cursor)
                    || entityOnly && !MatchesEntity(memory, entityId)
                    || !entityOnly && !ReferenceIsCanonicalGlobalMemory(index)
                    || !MatchesFilter(memory, filter))
                    continue;
                if (emittedSharedAggregates != null
                    && !emittedSharedAggregates.Add(memory.sharedAggregateId))
                    continue;
                items.Add(new GameplayOutcomeQueryItem(CloneCompacted(memory)));
            }
        }
        items.Sort(CompareQueryItems);
        if (items.Count > cursor.Limit)
            items.RemoveRange(cursor.Limit, items.Count - cursor.Limit);
        OutcomeCursor next = items.Count > 0
            ? CursorAfter(items[items.Count - 1], cursor.Limit)
            : cursor;
        return new GameplayOutcomeQueryPage(items, next);
    }

    private bool ReferenceIsCanonicalGlobalMemory(int candidateIndex)
    {
        CompactedNarrativeMemorySnapshot candidate = state.CompactedMemories[candidateIndex];
        for (int index = 0; index < state.CompactedMemories.Count; index++)
        {
            if (index == candidateIndex)
                continue;
            CompactedNarrativeMemorySnapshot other = state.CompactedMemories[index];
            if (string.Equals(other.sharedAggregateId, candidate.sharedAggregateId, StringComparison.Ordinal)
                && string.CompareOrdinal(other.memoryId, candidate.memoryId) < 0)
                return false;
        }
        return true;
    }
}
#endif

