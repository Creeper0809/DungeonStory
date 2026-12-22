using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public enum PregnancyBelief { Unknown, PregnancyKnown, AssumesParent, ParentageRumor, ParentageKnown }

    public readonly struct PregnancyKnowledgeSnapshot
    {
        public PregnancyBelief Belief { get; }
        public string ReportedParent { get; }
        public bool WitnessedAffair { get; }
        public string FirstWitness { get; }
        public string LastSpeaker { get; }
        public bool Asked { get; }
        public bool AffairAdmitted { get; }
        public bool Confided { get; }
        public bool IsSelfClaim { get; }
        public int CandidateCount { get; }

        internal PregnancyKnowledgeSnapshot(PregnancyBelief belief, string reported, bool witnessed, string witness,
            string speaker, int candidates, bool self, bool asked, bool admitted, bool confided)
        {
            Belief = belief; ReportedParent = reported; WitnessedAffair = witnessed;
            FirstWitness = witness; LastSpeaker = speaker; CandidateCount = candidates;
            IsSelfClaim = self; Asked = asked; AffairAdmitted = admitted; Confided = confided;
        }
    }

    public sealed partial class ResidentSystem
    {
        // A remembered encounter never asserts an affair or identifies a biological parent.
        private readonly struct Encounter
        {
            internal readonly string Observer, First, Second;
            internal readonly double Time;
            internal Encounter(string observer, string first, string second, double time)
            { Observer = observer; First = first; Second = second; Time = time; }
        }

        private readonly struct FamilyClaim
        {
            internal readonly string Candidate, Origin, Speaker;
            internal readonly double Time;
            internal readonly int Hops;
            internal FamilyClaim(string candidate, string origin, double time, string speaker = null, int hops = 0)
            { Candidate = candidate; Origin = origin; Time = time; Speaker = speaker; Hops = hops; }
        }

        private sealed class FamilyListener
        {
            internal readonly List<FamilyClaim> Claims = new();
            internal double Earliest, Latest, ConfirmedAt;
            internal bool Confirmed, Admitted, Confided, LeakKnown;
            internal bool Asked => QuestionEvidence > 0;
            internal int QuestionEvidence;
            internal bool Assumes;
            internal bool Has(string candidate)
            {
                foreach (var claim in Claims) if (claim.Candidate == candidate) return true;
                return false;
            }
            internal bool SuspectsSelf(string id) => !Confirmed && Has(id);
            internal int Evidence => Claims.Count == 0 ? 0 : Claims[0].Hops == 0 ? 2 : 1;
            internal PregnancyBelief Belief => Confirmed ? PregnancyBelief.ParentageKnown :
                Claims.Count > 0 ? PregnancyBelief.ParentageRumor :
                Assumes ? PregnancyBelief.AssumesParent : PregnancyBelief.PregnancyKnown;

            // Keep distinct candidates. A direct observation can replace hearsay, never the reverse.
            internal void Consider(FamilyClaim claim)
            {
                if (Confirmed) return;
                for (int i = 0; i < Claims.Count; i++)
                {
                    if (Claims[i].Candidate != claim.Candidate) continue;
                    if (claim.Hops != 0 || Claims[i].Hops == 0) return;
                    Claims.RemoveAt(i);
                    break;
                }
                int at = 0;
                while (at < Claims.Count && Claims[at].Hops <= claim.Hops) at++;
                Claims.Insert(at, claim);
            }
        }

        private sealed class FamilyNews
        {
            internal readonly string Id, Carrier;
            internal long NewsFact;
            internal bool SpokeToPartner;
            internal readonly Dictionary<string, FamilyListener> Listeners = new(StringComparer.Ordinal);
            internal FamilyNews(string id, string carrier) { Id = id; Carrier = carrier; }
            internal FamilyListener Listener(string observer) => Listeners.TryGetValue(observer, out var known) ? known : null;
            internal PregnancyBelief Heard(string observer) => Listener(observer)?.Belief ?? PregnancyBelief.Unknown;
        }

        internal Func<string, string, bool> CompatibleParent { private get; set; }
        internal Func<string, PregnancySnapshot?> ReadPregnancy { private get; set; }
        private readonly Dictionary<string, FamilyNews> pregnancies = new(StringComparer.Ordinal);
        private readonly Dictionary<string, FamilyNews> births = new(StringComparer.Ordinal);
        private readonly List<Encounter> encounters = new();
        private readonly HashSet<(string witness, string partner, string lover)> witnessedAffairs = new();
        private readonly Dictionary<(string owner, string confidant), int> confidences = new();

        private double lastJournalStep;

        private bool SawAffair(string observer, string carrier)
        {
            foreach (var witness in witnessedAffairs)
                if (witness.witness == observer && witness.partner == carrier) return true;
            return false;
        }

        public bool TryReadPregnancyKnowledge(string carrier, string observer, out PregnancyKnowledgeSnapshot view)
        {
            view = default;
            if (string.IsNullOrEmpty(carrier) || string.IsNullOrEmpty(observer) || !profiles.ContainsKey(observer) ||
                ReadPregnancy?.Invoke(carrier) is not PregnancySnapshot current) return false;
            bool self = observer == carrier;
            var known = pregnancies.TryGetValue(carrier, out var story) && story.Id == current.Id ? story.Listener(observer) : null;
            var belief = self ? PregnancyBelief.ParentageKnown : known?.Belief ?? PregnancyBelief.Unknown;
            bool witnessed = SawAffair(observer, carrier);
            if (!self && !witnessed && known != null)
                foreach (var candidate in known.Claims)
                    if (candidate.Hops == 0 && candidate.Candidate != observer) { witnessed = true; break; }
            if (belief == PregnancyBelief.PregnancyKnown && !witnessed && !known.Admitted &&
                TryReadPartnership(carrier, out var partner, out _) && partner == observer &&
                CompatibleParent?.Invoke(carrier, observer) == true) belief = PregnancyBelief.AssumesParent;
            bool confirmed = belief == PregnancyBelief.ParentageKnown;
            var claim = belief == PregnancyBelief.ParentageRumor ? known.Claims[0] : default;
            string reported = confirmed ? current.OtherParent : belief == PregnancyBelief.AssumesParent ? observer : claim.Candidate;
            view = new PregnancyKnowledgeSnapshot(belief, reported, witnessed, confirmed ? carrier : claim.Origin,
                confirmed && !self ? carrier : claim.Speaker, confirmed ? 1 : known?.Claims.Count ?? 0,
                known?.SuspectsSelf(observer) == true, known?.Asked == true, known?.Admitted == true, known?.Confided == true);
            return true;
        }

        public bool TryReadParentageBelief(string child, string observer, out PregnancyBelief belief)
        {
            belief = PregnancyBelief.Unknown;
            if (string.IsNullOrEmpty(child) || string.IsNullOrEmpty(observer) || !profiles.ContainsKey(observer) ||
                !TryReadParents(child, out var parent, out var other)) return false;
            if (observer == parent) belief = PregnancyBelief.ParentageKnown;
            else if (births.TryGetValue(child, out var story)) belief = story.Heard(observer);
            else if (observer == other) belief = PregnancyBelief.ParentageKnown;
            return true;
        }

        private void StartFamilyNews(string first, string second)
        {
            if (ReadPregnancy?.Invoke(first) is PregnancySnapshot a) SeedFamilyNews(first, a);
            else if (ReadPregnancy?.Invoke(second) is PregnancySnapshot b) SeedFamilyNews(second, b);
        }

        private void SeedFamilyNews(string carrier, PregnancySnapshot pregnancy)
        {
            if (routine?.Journal?.PregnancyNews is not RumorRule rule || FindJournal(carrier) is not ResidentJournal journal) return;
            var story = new FamilyNews(pregnancy.Id, carrier);
            pregnancies.Add(carrier, story);
            var fact = new ResidentFact(checked(++lastEventId), rule.Source, journalTime, carrier,
                "임신", LocateCharacter?.Invoke(carrier) ?? default, 0);
            if (journal.Learn(new RumorMemory(fact, rule, carrier, null, journalTime, 0))) story.NewsFact = fact.Id;
        }

        private bool CurrentFamilyTopic(in RumorMemory memory) =>
            memory.Rule != routine.Journal.PregnancyNews ||
            pregnancies.TryGetValue(memory.Fact.Subject, out var story) && memory.Fact.Id == story.NewsFact;

        private void RememberEncounter(string observer, string first, string second)
        {
            if (routine?.Journal?.ParentageNews is not RumorRule rule) return;
            for (int i = encounters.Count - 1; i >= 0; i--)
            {
                var old = encounters[i];
                if (journalTime - old.Time >= rule.LifetimeSeconds) encounters.RemoveAt(i);
                else if (old.Observer == observer && old.Time == journalTime && old.First == first && old.Second == second) return;
            }
            var entry = new Encounter(observer, first, second, journalTime);
            encounters.Add(entry);
            if (observer != first && observer != second && agents.TryGetValue(observer, out var witness))
                RecordCharacterExperience(observer, "두 사람이 함께 잠든 모습을 봄", witness.Worker.Cell);
            if (pregnancies.TryGetValue(first, out var a)) Infer(a, entry);
            if (pregnancies.TryGetValue(second, out var b)) Infer(b, entry);
        }

        private void Infer(FamilyNews story, Encounter entry)
        {
            var person = story.Listener(entry.Observer);
            if (person == null || person.Confirmed || entry.Time < person.Earliest || entry.Time > person.Latest) return;
            string suspect = story.Carrier == entry.First ? entry.Second : story.Carrier == entry.Second ? entry.First : null;
            if (suspect == null || journalTime - entry.Time >= routine.Journal.ParentageNews.LifetimeSeconds ||
                CompatibleParent?.Invoke(story.Carrier, suspect) != true) return;
            person.Consider(new FamilyClaim(suspect, entry.Observer, journalTime));
        }

        private void NoticePregnancy(string observer, string carrier)
        {
            if (!pregnancies.TryGetValue(carrier, out var story) || observer == carrier || story.Listeners.ContainsKey(observer)) return;
            if (FindJournal(carrier)?.TryFindRumor(story.NewsFact, journalTime, out var memory) == true)
                FindJournal(observer)?.Learn(new RumorMemory(memory.Fact, memory.Rule, observer, null, journalTime, 0));
            LearnPregnancy(story, observer, null);
        }

        private void LearnPregnancy(FamilyNews story, string observer, FamilyListener source)
        {
            if (story.Listeners.ContainsKey(observer) || observer == story.Carrier) return;
            var heard = new FamilyListener();
            if (source != null)
            {
                heard.Earliest = source.Earliest;
                heard.Latest = source.Latest;
            }
            else
            {
                if (ReadPregnancy(story.Carrier) is not PregnancySnapshot pregnancy || pregnancy.Id != story.Id) return;
                // Only the stage is observed. Don't use the actual conception instant.
                double third = pregnancy.DurationSeconds / 3;
                int phase = Math.Min(2, pregnancy.Phase);
                // Physiology can announce a stage just before the journal advances this step.
                heard.Earliest = journalTime - (phase + 1) * third;
                heard.Latest = journalTime - Math.Max(0, phase * third - lastJournalStep);
            }
            story.Listeners.Add(observer, heard);
            foreach (var entry in encounters)
                if (entry.Observer == observer) Infer(story, entry);
        }

        private FamilyNews EndFamilyNews(string carrier, string pregnancy)
        {
            if (!pregnancies.TryGetValue(carrier, out var story) || pregnancy != story.Id) return null;
            pregnancies.Remove(carrier);
            FindJournal(carrier)?.RetireFamilyTopics(carrier);
            foreach (var pair in story.Listeners)
            {
                FindJournal(pair.Key)?.RetireFamilyTopics(carrier);
                if ((pair.Value.Confided || pair.Value.Confirmed) && !pair.Value.LeakKnown) UpdateConfidence(carrier, pair.Key, 1);
            }
            for (int i = encounters.Count - 1; i >= 0; i--)
                if (encounters[i].First == carrier || encounters[i].Second == carrier) encounters.RemoveAt(i);
            story.NewsFact = 0;
            return story;
        }
    }
}
