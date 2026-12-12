#if UNITY_EDITOR
using System;
using System.Collections.Generic;

public sealed partial class GameplayOutcomeLedger
{
    internal GameplayOutcomeQueryPage MaterializedReferenceGetGlobal(OutcomeCursor cursor, OutcomeFilter filter)
    {
        lock (gate)
            return MaterializedReferenceBuildQueryPage(default, default, cursor, filter, entityOnly: false, operationOnly: false);
    }

    internal GameplayOutcomeQueryPage MaterializedReferenceGetForEntity(
        GameplayEntityId id,
        OutcomeCursor cursor,
        OutcomeFilter filter)
    {
        if (!id.IsValid)
            return new GameplayOutcomeQueryPage(Array.Empty<GameplayOutcomeQueryItem>(), OutcomeCursor.FirstPage(cursor.Limit));
        lock (gate)
            return MaterializedReferenceBuildQueryPage(id, default, cursor, filter, entityOnly: true, operationOnly: false);
    }

    internal GameplayOutcomeQueryPage MaterializedReferenceGetForOperation(GameplayOperationId id)
    {
        if (!id.IsValid)
            return new GameplayOutcomeQueryPage(Array.Empty<GameplayOutcomeQueryItem>(), OutcomeCursor.FirstPage());
        lock (gate)
            return MaterializedReferenceBuildQueryPage(default, id, OutcomeCursor.FirstPage(200), OutcomeFilter.All, entityOnly: false, operationOnly: true);
    }

    private GameplayOutcomeQueryPage MaterializedReferenceBuildQueryPage(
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
            CanonicalGlobalMemoryIndex canonicalIndex = null;
            bool canonicalIndexAttempted = false;
            for (int index = 0; index < state.CompactedMemories.Count; index++)
            {
                CompactedNarrativeMemorySnapshot memory = state.CompactedMemories[index];
                if (!IsAfterCursor(memory.lastSequence, 2, memory.memoryId, cursor)
                    || entityOnly && !MatchesEntity(memory, entityId))
                    continue;
                if (!entityOnly)
                {
                    if (!canonicalIndexAttempted)
                    {
                        canonicalIndexAttempted = true;
                        canonicalIndex = CanonicalGlobalMemoryIndex.TryBuild(state.CompactedMemories);
                    }
                    bool canonical = canonicalIndex != null
                        ? canonicalIndex.ContainsMinimum(memory)
                        : IsCanonicalGlobalMemory(index);
                    if (!canonical) continue;
                }
                if (!MatchesFilter(memory, filter))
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

}
#endif
