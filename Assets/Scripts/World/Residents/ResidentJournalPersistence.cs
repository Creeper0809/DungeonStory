using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    [Serializable] public sealed class SavedResidentFact
    {
        public long id;
        public double time;
        public string kind, subject, detail, site, person;
        public bool personReferencesRecorded;
        public int x, y, amount;
    }
    [Serializable] public sealed class SavedActivityRecord
    {
        public long fact;
        public int count;
        public bool important;
    }
    [Serializable] public sealed class SavedRumorMemory
    {
        public long fact;
        public string topic, origin, speaker;
        public double learnedAt;
        public int hops;
    }

    internal sealed partial class ResidentJournal
    {
        internal void Capture(SavedCharacterMemory row, Dictionary<long, SavedResidentFact> facts, double now)
        {
            row.history = new SavedActivityRecord[recent.Count + important.Count];
            int index = 0;
            foreach (var item in recent) WriteRecord(item, false);
            foreach (var item in important) WriteRecord(item, true);
            var live = new List<SavedRumorMemory>(memories.Count);
            foreach (var memory in memories)
            {
                if (!memory.Alive(now)) continue;
                Include(memory.Fact);
                live.Add(new SavedRumorMemory { fact = memory.Fact.Id, topic = memory.Rule.TopicId,
                    origin = memory.Origin, speaker = memory.Speaker, hops = memory.Hops, learnedAt = memory.LearnedAt });
            }
            row.memories = live.ToArray();

            void WriteRecord(ActivityRecord record, bool retainedAsImportant)
            {
                Include(record.Fact);
                row.history[index++] = new SavedActivityRecord { fact = record.Fact.Id, count = record.Count, important = retainedAsImportant };
            }
            void Include(ResidentFact fact)
            {
                if (facts.ContainsKey(fact.Id)) return;
                facts.Add(fact.Id, new SavedResidentFact { id = fact.Id, time = fact.Time, kind = fact.Kind.Id,
                    subject = fact.Subject, detail = fact.Detail, site = fact.Site, person = fact.Person, personReferencesRecorded = true, amount = fact.Amount, x = fact.Cell.X, y = fact.Cell.Y });
            }
        }

        internal void Restore(SavedCharacterMemory row, Dictionary<long, ResidentFact> facts, double now, Predicate<string> hasResident)
        {
            long lastRecent = 0, lastImportant = 0;
            var recorded = new HashSet<long>();
            foreach (var value in row.history ?? Array.Empty<SavedActivityRecord>())
            {
                if (value == null || !facts.TryGetValue(value.fact, out var fact) || value.count < 1 || !recorded.Add(value.fact))
                    throw new ArgumentException("Invalid journal event on " + row.id);
                var record = new ActivityRecord(fact, value.count);
                if (value.important)
                {
                    if (fact.Id <= lastImportant)
                        throw new ArgumentException("Invalid important event sequence on " + row.id);
                    RecordImportant(record); lastImportant = fact.Id;
                }
                else
                {
                    if (recent.Count >= RecentLimit || fact.Id <= lastRecent || value.count != 1)
                        throw new ArgumentException("Invalid routine event sequence on " + row.id);
                    recent.Enqueue(record); lastRecent = fact.Id;
                }
            }
            var known = new HashSet<(long, RumorRule)>();
            foreach (var value in row.memories ?? Array.Empty<SavedRumorMemory>())
            {
                var rule = rules.FindTopic(value?.topic);
                if (rule == null || !facts.TryGetValue(value.fact, out var fact) || fact.Kind != rule.Source ||
                    !(value.learnedAt >= fact.Time && value.learnedAt <= now) ||
                    !hasResident(value.origin) || value.hops < 0 ||
                    (value.hops == 0 ? value.origin != row.id || !string.IsNullOrEmpty(value.speaker) :
                     value.origin == row.id || !hasResident(value.speaker) || value.speaker == row.id ||
                     value.hops == 1 && value.speaker != value.origin))
                    throw new ArgumentException("Invalid rumor or source on " + row.id);
                var memory = new RumorMemory(fact, rule, value.origin, value.hops == 0 ? null : value.speaker, value.learnedAt, value.hops);
                if (!memory.Alive(now)) continue;
                // The author can lower the admission or retelling limit between saves.
                // Existing residents keep what they already heard until that claim expires.
                if (!known.Add((fact.Id, rule)))
                    throw new ArgumentException("Duplicate rumor on " + row.id);
                memories.Add(memory);
            }
        }
    }

    public sealed partial class ResidentSystem
    {
        private void RestoreJournals(ResidentCheckpoint checkpoint, int version)
        {
            if (checkpoint.lastEventId < 0 || checkpoint.lastEventId == long.MaxValue ||
                !double.IsFinite(checkpoint.journalTime) || checkpoint.journalTime < 0)
                throw new ArgumentException("Invalid journal event sequence or time.");
            lastEventId = checkpoint.lastEventId;
            journalTime = checkpoint.journalTime;
            var facts = new Dictionary<long, ResidentFact>();
            foreach (var row in checkpoint.facts ?? Array.Empty<SavedResidentFact>())
            {
                var kind = routine.Journal?.FindKind(row?.kind);
                if (kind == null || row.id <= 0 || row.id > lastEventId || !(row.time >= 0 && row.time <= journalTime) ||
                    string.IsNullOrWhiteSpace(row.subject) || string.IsNullOrWhiteSpace(row.detail) || row.amount < 0 ||
                    (string.IsNullOrEmpty(row.site) ? !grid.Contains(new CellCoord(row.x, row.y)) : row.x < 0 || row.y < 0) || !facts.TryAdd(row.id,
                        new ResidentFact(row.id, kind, row.time, row.subject, row.detail, new CellCoord(row.x, row.y), row.amount, row.site,
                            row.personReferencesRecorded ? (string.IsNullOrEmpty(row.person) ? null : row.person) :
                            kind == routine.Journal.CheckoutCompleted ? row.detail : null)))
                    throw new ArgumentException("Invalid resident journal fact.");
            }
            foreach (var row in checkpoint.actors)
                RestoreMemory(row);
            if (version >= 25)
                foreach (var visitor in checkpoint.visitors) RestoreMemory(visitor);
            void RestoreMemory(SavedCharacterMemory row)
            {
                var journal = FindJournal(row.id);
                if (journal == null && (row.history?.Length > 0 || row.memories?.Length > 0))
                    throw new ArgumentException("Missing journal definition on " + row.id);
                journal?.Restore(row, facts, journalTime, HasResident);
            }
            bool HasResident(string id) => id != null && profiles.ContainsKey(id);
        }
    }
}
