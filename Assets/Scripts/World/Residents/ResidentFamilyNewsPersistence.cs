using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    [Serializable] public sealed class SavedFamilyNews
    {
        public string carrier, pregnancy, child;
        public int knowledgeVersion;
        public bool spokeToPartner;
        public long newsFact, parentageFact;
        public SavedFamilyObserver[] listeners;
    }

    [Serializable] public sealed class SavedFamilyObserver
    {
        public string observer;
        public PregnancyBelief belief;
        public double earliest, latest, confirmedAt;
        public bool admitted, confided, leakKnown;
        public int questionEvidence;
        public SavedFamilyClaim[] claims;
    }

    [Serializable] public sealed class SavedFamilyClaim
    {
        public string candidate, origin, speaker;
        public double time;
        public int hops;
    }

    [Serializable] public sealed class SavedFamilyEncounter
    {
        public string observer, first, second;
        public double time;
    }

    [Serializable] public sealed class SavedFamilyConfidence
    {
        public string owner, confidant;
        public int change;
    }

    [Serializable] public sealed class SavedAffairWitness
    {
        public string witness, partner, lover;
    }

    public sealed partial class ResidentCheckpoint
    {
        public SavedFamilyNews[] familyNews;
        public SavedAffairWitness[] witnessedAffairs;
        public SavedFamilyEncounter[] familyEncounters;
        public SavedFamilyConfidence[] familyConfidence;
    }

    public sealed partial class ResidentSystem
    {
        private void CaptureFamilyNews(ResidentCheckpoint saved)
        {
            if (witnessedAffairs.Count > 0)
            {
                saved.witnessedAffairs = new SavedAffairWitness[witnessedAffairs.Count];
                int i = 0;
                foreach (var item in witnessedAffairs)
                    saved.witnessedAffairs[i++] = new SavedAffairWitness { witness = item.witness, partner = item.partner, lover = item.lover };
            }
            if (confidences.Count > 0)
            {
                saved.familyConfidence = new SavedFamilyConfidence[confidences.Count];
                int i = 0;
                foreach (var pair in confidences)
                    saved.familyConfidence[i++] = new SavedFamilyConfidence
                        { owner = pair.Key.owner, confidant = pair.Key.confidant, change = pair.Value };
            }
            if (encounters.Count > 0)
            {
                var recent = new List<SavedFamilyEncounter>();
                foreach (var entry in encounters)
                    if (journalTime - entry.Time < routine.Journal.ParentageNews.LifetimeSeconds)
                        recent.Add(new SavedFamilyEncounter { observer = entry.Observer, first = entry.First,
                            second = entry.Second, time = entry.Time });
                saved.familyEncounters = recent.ToArray();
            }
            if (pregnancies.Count + births.Count == 0) return;
            var rows = new List<SavedFamilyNews>(pregnancies.Count + births.Count);
            foreach (var item in pregnancies) Write(item.Key, null, item.Value);
            foreach (var item in births) Write(null, item.Key, item.Value);
            saved.familyNews = rows.ToArray();

            void Write(string carrier, string child, FamilyNews story)
            {
                var listeners = new SavedFamilyObserver[story.Listeners.Count];
                int i = 0;
                foreach (var entry in story.Listeners)
                {
                    var value = entry.Value;
                    var claims = new SavedFamilyClaim[value.Claims.Count];
                    for (int j = 0; j < claims.Length; j++)
                    {
                        var claim = value.Claims[j];
                        claims[j] = new SavedFamilyClaim { candidate = claim.Candidate, origin = claim.Origin,
                            speaker = claim.Speaker, hops = claim.Hops, time = claim.Time };
                    }
                    listeners[i++] = new SavedFamilyObserver { observer = entry.Key, belief = value.Belief,
                        earliest = value.Earliest, latest = value.Latest, confirmedAt = value.ConfirmedAt,
                        questionEvidence = value.QuestionEvidence, admitted = value.Admitted, confided = value.Confided,
                        leakKnown = value.LeakKnown, claims = claims };
                }
                rows.Add(new SavedFamilyNews { carrier = carrier, pregnancy = child == null ? story.Id : null, child = child,
                    knowledgeVersion = 1, newsFact = story.NewsFact, spokeToPartner = story.SpokeToPartner, listeners = listeners });
            }
        }

        private void RestoreFamilyNews(ResidentCheckpoint saved)
        {
            bool Known(string id) => !string.IsNullOrEmpty(id) && profiles.ContainsKey(id);
            bool Past(double time) => time >= 0 && time <= journalTime;
            foreach (var row in saved.witnessedAffairs ?? Array.Empty<SavedAffairWitness>())
                if (row == null || !Known(row.witness) || !Known(row.partner) || !Known(row.lover) ||
                    row.partner == row.lover || row.witness == row.partner || row.witness == row.lover ||
                    !relationships.ReadIntimacy(row.partner, row.lover).HasAffair ||
                    !witnessedAffairs.Add((row.witness, row.partner, row.lover)))
                    throw new ArgumentException("Invalid witness of an affair.");
            foreach (var row in saved.familyConfidence ?? Array.Empty<SavedFamilyConfidence>())
                if (row == null || !Known(row.owner) || !Known(row.confidant) || row.owner == row.confidant ||
                    row.change is < -2 or 0 or > 2 || !confidences.TryAdd((row.owner, row.confidant), row.change))
                    throw new ArgumentException("Invalid confidence between residents.");
            var unique = new HashSet<Encounter>();
            foreach (var row in saved.familyEncounters ?? Array.Empty<SavedFamilyEncounter>())
            {
                if (row == null || !Known(row.observer) || !Known(row.first) || !Known(row.second) ||
                    row.first == row.second || !Past(row.time) || routine?.Journal?.ParentageNews == null)
                    throw new ArgumentException("Invalid shared-bed observation.");
                var encounter = new Encounter(row.observer, row.first, row.second, row.time);
                if (!unique.Add(encounter)) throw new ArgumentException("Repeated shared-bed observation.");
                if (journalTime - row.time < routine.Journal.ParentageNews.LifetimeSeconds) encounters.Add(encounter);
            }
            var retired = new Dictionary<long, string>();
            foreach (var row in saved.familyNews ?? Array.Empty<SavedFamilyNews>())
            {
                if (row?.listeners == null || row.knowledgeVersion is < 0 or > 1)
                    throw new ArgumentException("Invalid family knowledge.");
                bool legacy = row.knowledgeVersion == 0;
                string carrier = row.carrier, other;
                bool born = !string.IsNullOrEmpty(row.child);
                if (born)
                {
                    if (!string.IsNullOrEmpty(row.pregnancy) || !string.IsNullOrEmpty(carrier) || row.newsFact != 0 ||
                        row.parentageFact != 0 || !TryReadParents(row.child, out carrier, out other))
                        throw new ArgumentException("Invalid parentage knowledge for " + row.child);
                }
                else
                {
                    if (!Known(carrier) || ReadPregnancy?.Invoke(carrier) is not PregnancySnapshot actual ||
                        actual.Id != row.pregnancy || row.newsFact < 0 || row.newsFact > lastEventId ||
                        row.parentageFact < 0 || row.parentageFact > lastEventId ||
                        row.parentageFact > 0 && (!legacy || row.newsFact == 0 || row.parentageFact <= row.newsFact))
                        throw new ArgumentException("Invalid pregnancy news for " + carrier);
                    other = actual.OtherParent;
                    if (row.parentageFact > 0) retired.Add(row.parentageFact, carrier);
                }
                var story = new FamilyNews(row.pregnancy, carrier) { NewsFact = row.newsFact, SpokeToPartner = row.spokeToPartner };
                if (!(born ? births.TryAdd(row.child, story) : pregnancies.TryAdd(carrier, story)))
                    throw new ArgumentException("Duplicate family knowledge for " + carrier);
                foreach (var item in row.listeners)
                {
                    if (item == null || !Known(item.observer) || item.observer == carrier ||
                        item.belief <= PregnancyBelief.Unknown || item.belief > PregnancyBelief.ParentageKnown ||
                        !born && item.belief == PregnancyBelief.AssumesParent ||
                        legacy && !born && (row.newsFact == 0 || item.belief >= PregnancyBelief.ParentageRumor && row.parentageFact == 0) ||
                        !double.IsFinite(item.earliest) || !(item.earliest <= item.latest && item.latest <= journalTime) ||
                        !Past(item.confirmedAt) || item.questionEvidence is < 0 or > 2)
                        throw new ArgumentException("Invalid family knowledge for " + carrier);
                    var listener = new FamilyListener { Earliest = item.earliest, Latest = item.latest, ConfirmedAt = item.confirmedAt,
                        QuestionEvidence = item.questionEvidence, Admitted = item.admitted, Confided = item.confided,
                        LeakKnown = item.leakKnown, Confirmed = item.belief == PregnancyBelief.ParentageKnown,
                        Assumes = item.belief == PregnancyBelief.AssumesParent };
                    if (legacy)
                    {
                        // The old game always named the biological parent. An expired report has no surviving source.
                        listener.Earliest = listener.Latest = -1;
                        if (item.belief == PregnancyBelief.ParentageRumor)
                        {
                            if (FindJournal(item.observer)?.TryFindRumor(row.parentageFact, journalTime, out var old) == true)
                                listener.Consider(new FamilyClaim(other, old.Origin, old.Fact.Time, old.Speaker, old.Hops));
                            else listener.Consider(new FamilyClaim(other, null, 0, null, 1));
                        }
                    }
                    else foreach (var c in item.claims ?? Array.Empty<SavedFamilyClaim>())
                    {
                        if (c == null || !Known(c.candidate) || c.candidate == carrier || !Past(c.time) ||
                            listener.Confirmed || listener.Has(c.candidate) || c.hops < 0 ||
                            (c.hops == 0 ? c.origin != item.observer || !string.IsNullOrEmpty(c.speaker) :
                             string.IsNullOrEmpty(c.origin) ? c.time != 0 || !string.IsNullOrEmpty(c.speaker) || c.hops != 1 :
                             !Known(c.origin) || !Known(c.speaker) || c.speaker == item.observer || c.origin == item.observer ||
                             c.hops == 1 && c.speaker != c.origin))
                            throw new ArgumentException("Invalid suspected parent or source for " + item.observer);
                        listener.Consider(new FamilyClaim(c.candidate, c.origin, c.time, c.speaker, c.hops));
                    }
                    if (listener.Belief != item.belief || !story.Listeners.TryAdd(item.observer, listener))
                        throw new ArgumentException("Invalid family knowledge for " + item.observer);
                }
                if (row.parentageFact > 0)
                {
                    FindJournal(carrier)?.RetireFamilyTopics(carrier, onlyClaims: true);
                    foreach (string id in story.Listeners.Keys) FindJournal(id)?.RetireFamilyTopics(carrier, onlyClaims: true);
                }
            }
            if (routine?.Journal?.PregnancyNews == null || ReadPregnancy == null) return;
            foreach (var fact in saved.facts ?? Array.Empty<SavedResidentFact>())
            {
                bool parentage = fact.kind == routine.Journal.ParentageNews?.Source.Id;
                if (!parentage && fact.kind != routine.Journal.PregnancyNews.Source.Id) continue;
                if (!Known(fact.subject) || !pregnancies.TryGetValue(fact.subject, out var story) ||
                    (parentage ? fact.person != fact.detail || !ValidReport(fact, story) : story.NewsFact != fact.id))
                    throw new ArgumentException("Invalid family rumor about " + fact.subject);
            }
            foreach (var actor in saved.actors)
                if (!pregnancies.ContainsKey(actor.id) && ReadPregnancy(actor.id) is PregnancySnapshot actual)
                    SeedFamilyNews(actor.id, actual);

            bool ValidReport(SavedResidentFact fact, FamilyNews story)
            {
                if (retired.TryGetValue(fact.id, out var oldCarrier))
                    return story.Carrier == oldCarrier && fact.person == ReadPregnancy(oldCarrier)?.OtherParent;
                foreach (var pair in story.Listeners)
                    if (pair.Value.Has(fact.person) &&
                        FindJournal(pair.Key)?.TryFindRumor(fact.id, journalTime, out _) == true) return true;
                return false;
            }
        }
    }
}
