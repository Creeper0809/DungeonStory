using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    internal sealed class ResidentActionContent
    {
        internal readonly Predicate<WorldTagSO> HasTag;
        internal readonly Predicate<WorldItemSO> HasItem;
        internal readonly Dictionary<ResidentNeedSO, int> NeedSlots;
        internal readonly Dictionary<ResidentJournalEventSO, JournalKind> Events;
        internal readonly Predicate<PerformanceReferenceSO> HasPerformance;
        internal readonly Func<WorkProficiencySO, string> RequireProficiency;

        internal ResidentActionContent(Predicate<WorldTagSO> hasTag, Dictionary<ResidentNeedSO, int> needSlots,
            Dictionary<ResidentJournalEventSO, JournalKind> events, Predicate<PerformanceReferenceSO> hasPerformance,
            Func<WorkProficiencySO, string> requireProficiency, Predicate<WorldItemSO> hasItem)
        {
            HasTag = hasTag;
            HasItem = hasItem;
            NeedSlots = needSlots;
            Events = events;
            HasPerformance = hasPerformance;
            RequireProficiency = requireProficiency;
        }
    }

    public abstract class ResidentExecutorSO : ScriptableObject
    {
        public virtual ResidentActivityKind? ObservedKind => null;
        internal abstract ResidentExecutor Compile(ResidentActionContent content);
    }
}
