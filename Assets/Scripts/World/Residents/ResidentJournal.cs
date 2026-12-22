using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public readonly struct ResidentJournalEntryView
    {
        public long EventId { get; }
        public string KindId { get; }
        private readonly ResidentFact fact;
        public string Description => Format(fact?.Subject);
        public string DescribeForDisplay(string actor, string name) =>
            Format(fact?.Subject == actor ? name : fact?.Subject);
        private string Format(string subject) => fact == null ? null :
            string.Format(CultureInfo.InvariantCulture, fact.Kind.JournalFormat, subject, fact.Detail, fact.Amount);
        public int Count { get; }
        internal ResidentJournalEntryView(ActivityRecord record)
        {
            fact = record.Fact;
            EventId = fact.Id; KindId = fact.Kind.Id; Count = record.Count;
        }
    }

    public readonly struct ResidentRumorView
    {
        public long EventId { get; }
        public string TopicId { get; }
        public string Description { get; }
        public bool IsDirect { get; }
        public string OriginResidentId { get; }
        public string LastSpeakerId { get; }
        internal double LearnedAt { get; }
        public bool Concerns(string resident) => resident != null && (carrier == resident || other == resident);
        private readonly string familyFormat, carrier, other;
        public string DescribeForDisplay(Func<string, string> displayName) => familyFormat == null ? Description :
            string.Format(CultureInfo.InvariantCulture, familyFormat, displayName(carrier), other == null ? "" : displayName(other));

        internal ResidentRumorView(RumorMemory memory, bool family)
        {
            EventId = memory.Fact.Id; TopicId = memory.Rule.TopicId;
            Description = memory.Describe(); IsDirect = memory.Hops == 0;
            familyFormat = family ? memory.Rule.ClaimFormat : null;
            carrier = memory.Fact.Subject;
            other = memory.Fact.Person;
            OriginResidentId = memory.Origin; LastSpeakerId = memory.Speaker; LearnedAt = memory.LearnedAt;
        }
    }

    internal sealed class ResidentFact
    {
        internal readonly long Id;
        internal readonly JournalKind Kind;
        internal readonly double Time;
        internal readonly string Subject, Detail, Site, Person;
        internal readonly int Amount;
        internal readonly CellCoord Cell;
        internal ResidentFact(long id, JournalKind kind, double time, string subject, string detail, CellCoord cell, int amount, string site = null, string person = null)
        { Person = person; Site = site; Id = id; Kind = kind; Time = time; Subject = subject; Detail = detail; Cell = cell; Amount = amount; }
    }

    internal readonly struct ActivityRecord
    {
        internal readonly ResidentFact Fact;
        internal readonly int Count;
        internal ActivityRecord(ResidentFact fact, int count = 1) { Fact = fact; Count = count; }
    }

    internal readonly struct RumorMemory
    {
        internal readonly ResidentFact Fact;
        internal readonly RumorRule Rule;
        internal readonly string Origin, Speaker;
        internal readonly double LearnedAt;
        internal readonly int Hops;
        internal RumorMemory(ResidentFact fact, RumorRule rule, string origin, string speaker, double learnedAt, int hops)
        { Fact = fact; Rule = rule; Origin = origin; Speaker = speaker; LearnedAt = learnedAt; Hops = hops; }
        internal bool Alive(double now) => now - Fact.Time < Rule.LifetimeSeconds;
        internal string Describe() => string.Format(CultureInfo.InvariantCulture, Rule.ClaimFormat, Fact.Subject, Fact.Detail);
        internal RumorMemory Retell(string speaker, double now) => new(Fact, Rule, Origin, speaker, now, Hops + 1);
    }

    // Owned by one resident. History eviction never removes another resident's source or claim.
    internal sealed partial class ResidentJournal
    {
        private const int RecentLimit = 20;
        private readonly ResidentJournalRules rules;
        private readonly Queue<ActivityRecord> recent = new(RecentLimit);
        private readonly List<ActivityRecord> important = new();
        private readonly List<RumorMemory> memories = new();
        private IReadOnlyList<ResidentJournalEntryView> activityView;
        private IReadOnlyList<ResidentRumorView> rumorView;
        private double nextExpiry;
        internal ResidentJournal(ResidentJournalRules rules) { this.rules = rules; }

        // Purely derived from stored journal and direct witness records; no extra save state needed.
        internal double ReadExperienceIntensity(double now)
        {
            double raw = 0;
            for (int i = 0; i < important.Count; i++)
            {
                var record = important[i];
                double weight = record.Fact.Kind.ExperienceIntensity;
                if (weight > 0) raw += weight * (1.0 + Math.Log(Math.Max(1, record.Count), 2.0));
            }
            foreach (var record in recent)
            {
                double weight = record.Fact.Kind.ExperienceIntensity;
                if (weight > 0) raw += weight * (1.0 + Math.Log(Math.Max(1, record.Count), 2.0));
            }
            for (int i = 0; i < memories.Count; i++)
            {
                var memory = memories[i];
                // Only direct eyewitnesses (Hops == 0) gain witness intensity; hearsay never inflates it.
                if (memory.Hops != 0 || !memory.Alive(now)) continue;
                double scale = memory.Rule.WitnessIntensityScale;
                double weight = memory.Fact.Kind.ExperienceIntensity;
                if (scale <= 0 || weight <= 0 || HasDirectRecord(memory.Fact.Id)) continue;
                raw += weight * scale;
            }
            return raw <= 0 ? 0 : 1.0 - Math.Exp(-raw);
        }

        private bool HasDirectRecord(long eventId)
        {
            for (int i = 0; i < important.Count; i++)
                if (important[i].Fact.Id == eventId) return true;
            foreach (var record in recent)
                if (record.Fact.Id == eventId) return true;
            return false;
        }
        internal bool KeepsPersonalHistory(double now)
        {
            if (important.Count > 0 || recent.Count > 0) return true;
            foreach (var memory in memories)
                if (memory.Alive(now)) return true;
            return false;
        }

        internal bool RemembersGuest(string id, double now)
        {
            foreach (var memory in memories)
                if (memory.Alive(now) && (memory.Origin == id || memory.Speaker == id ||
                    memory.Fact.Subject == id || memory.Fact.Person == id)) return true;
            foreach (var entry in important)
                if (entry.Fact.Subject == id || entry.Fact.Person == id) return true;
            return false;
        }

        internal void Record(ResidentFact fact)
        {
            activityView = null;
            if (!fact.Kind.Important)
            {
                if (recent.Count == RecentLimit) recent.Dequeue();
                recent.Enqueue(new ActivityRecord(fact));
                return;
            }
            RecordImportant(new ActivityRecord(fact));
        }

        private void RecordImportant(ActivityRecord record)
        {
            activityView = null;
            int count = record.Count;
            var fact = record.Fact;
            if (important.Count == rules.ImportantLimit)
            {
                int index = 0;
                for (int i = 0; i < important.Count; i++)
                {
                    var earlier = important[i];
                    if (earlier.Fact.Kind != fact.Kind || earlier.Fact.Subject != fact.Subject ||
                        earlier.Fact.Detail != fact.Detail || earlier.Fact.Site != fact.Site || earlier.Fact.Person != fact.Person) continue;
                    index = i;
                    count = (int)Math.Min(int.MaxValue, (long)earlier.Count + record.Count);
                    break;
                }
                important.RemoveAt(index);
            }
            important.Add(new ActivityRecord(fact, count));
        }

        internal bool TryFindRumor(long fact, double now, out RumorMemory memory)
        {
            foreach (var entry in memories)
                if (entry.Fact.Id == fact && entry.Alive(now)) { memory = entry; return true; }
            memory = default;
            return false;
        }

        internal void RetireFamilyTopics(string carrier, bool onlyClaims = false)
        {
            for (int i = memories.Count - 1; i >= 0; i--)
                if (memories[i].Fact.Subject == carrier && (memories[i].Rule == rules.ParentageNews ||
                    !onlyClaims && memories[i].Rule == rules.PregnancyNews))
                {
                    memories.RemoveAt(i);
                    rumorView = null;
                }
        }

        private int Find(in RumorMemory memory)
        {
            for (int i = 0; i < memories.Count; i++)
                if (memories[i].Fact == memory.Fact && memories[i].Rule == memory.Rule) return i;
            return -1;
        }
        internal bool CanLearn(in RumorMemory memory, double now, ref long duplicateSkips)
        {
            int known = Find(memory);
            if (known >= 0)
            {
                duplicateSkips++;
                return false;
            }
            if (memories.Count < rules.MemoryLimit) return true;
            int live = 0;
            foreach (var stored in memories)
                if (stored.Alive(now) && ++live >= rules.MemoryLimit) return false;
            return true;
        }
        internal bool Learn(in RumorMemory memory)
        {
            int index = Find(memory);
            if (index >= 0)
            {
                if (memory.Hops != 0 || memories[index].Hops == 0) return false;
                memories[index] = memory;
                rumorView = null;
                return true;
            }
            if (memories.Count >= rules.MemoryLimit)
            {
                for (int i = memories.Count - 1; i >= 0; i--)
                    if (!memories[i].Alive(memory.LearnedAt)) memories.RemoveAt(i);
                if (memories.Count >= rules.MemoryLimit) return false;
            }
            memories.Add(memory);
            rumorView = null;
            return true;
        }
        internal void ConsiderTopics(ResidentJournal listener, double now, ref RumorMemory best, ref long skips)
        {
            foreach (var candidate in memories)
            {
                // Identifying someone always requires a new private decision, even for old memories.
                if (candidate.Rule == rules.ParentageNews) continue;
                if (candidate.Hops >= candidate.Rule.MaxHops || !candidate.Alive(now) ||
                    !listener.CanLearn(candidate, now, ref skips)) continue;
                if (best.Rule == null || candidate.Rule.SelectionWeight > best.Rule.SelectionWeight ||
                    candidate.Rule.SelectionWeight == best.Rule.SelectionWeight && candidate.Fact.Id > best.Fact.Id)
                    best = candidate;
            }
        }
        internal IReadOnlyList<ResidentJournalEntryView> ReadActivity()
        {
            if (activityView != null) return activityView;
            if (recent.Count + important.Count == 0) return Array.Empty<ResidentJournalEntryView>();
            var result = new List<ResidentJournalEntryView>(recent.Count + important.Count);
            foreach (var item in recent) result.Add(new ResidentJournalEntryView(item));
            foreach (var item in important) result.Add(new ResidentJournalEntryView(item));
            result.Sort((a, b) => b.EventId.CompareTo(a.EventId));
            return activityView = result.AsReadOnly();
        }
        internal IReadOnlyList<ResidentRumorView> ReadRumors(double now)
        {
            if (memories.Count == 0) return Array.Empty<ResidentRumorView>();
            if (rumorView != null && now < nextExpiry) return rumorView;
            nextExpiry = double.PositiveInfinity;
            var result = new List<ResidentRumorView>(memories.Count);
            foreach (var memory in memories)
            {
                if (!memory.Alive(now)) continue;
                result.Add(new ResidentRumorView(memory, memory.Rule == rules.PregnancyNews || memory.Rule == rules.ParentageNews));
                nextExpiry = Math.Min(nextExpiry, memory.Fact.Time + memory.Rule.LifetimeSeconds);
            }
            result.Sort((a,b) => b.LearnedAt.CompareTo(a.LearnedAt));
            return rumorView = result.AsReadOnly();
        }
    }
}
