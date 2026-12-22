using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    internal sealed class ResidentConversation
    {
        internal readonly ResidentAgent Speaker, Listener;
        internal readonly RumorMemory Topic;
        internal readonly ResidentSystem.FamilyExchange PrivateTopic;
        internal double Elapsed;
        private string description;
        internal string Description => description ??= PrivateTopic?.Description ?? Topic.Describe();
        internal ResidentConversation(ResidentAgent speaker, ResidentAgent listener, ResidentSystem.FamilyExchange topic)
        { Speaker = speaker; Listener = listener; PrivateTopic = topic; }
        internal ResidentConversation(ResidentAgent speaker, ResidentAgent listener, RumorMemory topic)
        { Speaker = speaker; Listener = listener; Topic = topic; }
    }

    public sealed partial class ResidentSystem
    {
        private long lastEventId, witnessCandidates, completedConversations, transfers, duplicateSkips, plunderWitnesses, plunderTransfers;
        private double journalTime;
        private readonly List<string> speakers = new();
        public IReadOnlyList<string> ConversationSpeakerIds { get; }
        public (long WitnessCandidates, long CompletedConversations, long Transfers, long DuplicateSkips,
            long PlunderWitnesses, long PlunderTransfers) JournalMetrics =>
            (witnessCandidates, completedConversations, transfers, duplicateSkips, plunderWitnesses, plunderTransfers);

        public IReadOnlyList<ResidentJournalEntryView> GetRecentActivity(string residentId) =>
            FindJournal(residentId)?.ReadActivity() ?? Array.Empty<ResidentJournalEntryView>();
        public IReadOnlyList<ResidentRumorView> GetRumors(string residentId) =>
            FindJournal(residentId)?.ReadRumors(journalTime) ?? Array.Empty<ResidentRumorView>();
        private ResidentJournal FindJournal(string id) =>
            id != null && profiles.TryGetValue(id, out var profile) ? profile.Journal : null;

        public bool TryGetConversation(string residentId, out string partnerId, out string description) =>
            TryGetConversation(residentId, out partnerId, out description, out _);

        public bool TryGetConversation(string residentId, out string partnerId, out string description, out uint emoticon)
        {
            partnerId = null; description = null; emoticon = 0;
            if (residentId == null || !agents.TryGetValue(residentId, out var actor)) return false;
            var talk = actor.Play?.Conversation;
            if (talk == null) return false;
            partnerId = (actor == talk.Speaker ? talk.Listener : talk.Speaker).Id;
            description = talk.Description;
            emoticon = talk.PrivateTopic?.Emoticon ?? talk.Topic.Rule.Emoticon;
            return true;
        }
        internal void RecordConsumption(ResidentAgent actor, JournalKind kind, string detail) =>
            Publish(kind, actor.Id, detail, actor.Worker.Cell, actor);
        internal void RecordFacilityVisit(ResidentAgent actor) =>
            Publish(routine.Journal?.FacilityUse, actor.Id, actor.Target, actor.Worker.Cell, actor);
        internal void RecordStationUse(string resident, string detail, int units = 0)
        {
            if (agents.TryGetValue(resident, out var actor) || dormant.TryGetValue(resident, out actor))
                Publish(routine.Journal?.FacilityUse, actor.Id, detail, actor.Worker.Cell, actor, amount: units);
        }
        internal void RecordSale(string cashier, string customer, int amount)
        {
            if (agents.TryGetValue(cashier, out var actor) || dormant.TryGetValue(cashier, out actor))
                Publish(routine.Journal?.CheckoutCompleted, actor.Id, customer, actor.Worker.Cell, actor, amount: amount, person: customer);
        }
        internal void RecordReplenishment(string residentId, string destinationId, string item, int units)
        {
            RecordHandover(routine?.Journal?.ReplenishmentCompleted, residentId, destinationId, item, units);
        }
        internal void RecordShipmentDelivery(string residentId, string destinationId, string item, int units) =>
            RecordHandover(routine?.Journal?.ShipmentDelivered, residentId, destinationId, item, units);

        private void RecordHandover(JournalKind kind, string residentId, string destinationId, string item, int units)
        {
            if (kind == null || units <= 0) return;
            if (agents.TryGetValue(residentId, out var actor) || dormant.TryGetValue(residentId, out actor))
                Publish(kind, actor.Id, destinationId + " / " + item, actor.Worker.Cell, actor, amount: units);
        }
        internal void RecordExpeditionOutcome(string id, string detail, (string site, CellCoord cell)? field)
        {
            if (id == null || string.IsNullOrWhiteSpace(detail)) return;
            if (agents.TryGetValue(id, out var actor) || expedition.TryGetValue(id, out actor))
                Publish(routine?.Journal?.Expedition, id, detail, field?.cell ?? actor.Worker.Cell, personal: actor.Journal, site: field?.site, localWitnesses: false);
            else if (profiles.TryGetValue(id, out var profile))
                Publish(routine?.Journal?.Expedition, id, detail, field?.cell ?? default, personal: profile.Journal, site: field?.site, localWitnesses: false);
        }

        internal void RecordHarvest(string residentId, string item, int units, CellCoord cell)
        {
            var kind = routine?.Journal?.HarvestCompleted;
            if (kind == null || units <= 0) return;
            if (agents.TryGetValue(residentId, out var actor) || dormant.TryGetValue(residentId, out actor))
                Publish(kind, residentId, item, cell, actor, amount: units);
        }

        private void Publish(JournalKind kind, string subject, string detail, CellCoord cell,
            ResidentAgent first = null, ResidentAgent second = null, int amount = 0, ResidentJournal personal = null, string site = null, string person = null, bool localWitnesses = true)
        {
            if (kind == null || routine.Journal == null) return;
            var fact = new ResidentFact(checked(++lastEventId), kind, journalTime, subject, detail, cell, amount, site, person ?? second?.Id);
            personal?.Record(fact);
            first?.Journal.Record(fact);
            second?.Journal.Record(fact);
            ObserveJournalForAcquiredTraits(kind, subject, cell, first, second);
            var topics = routine.Journal.ForEvent(kind);
            int maximumRadius = -1;
            for (int i = 0; i < topics.Count; i++)
            {
                var rule = topics[i];
                if (personal != null)
                    personal.Learn(new RumorMemory(fact, rule, subject, null, journalTime, 0));
                LearnWitness(first, fact, rule);
                LearnWitness(second, fact, rule);
                if (localWitnesses && site == null && rule.IncludeLocalWitnesses) maximumRadius = Math.Max(maximumRadius, rule.WitnessRadius);
            }
            if (maximumRadius < 0) return;
            // Geometry is shared by all claims about this occurrence; admission remains topic-specific.
            foreach (var actor in order)
            {
                if (actor == first || actor == second) continue;
                var position = actor.Worker.Cell;
                long distance = WitnessDistance(position, cell);
                if (distance > maximumRadius) continue;
                bool visible = grid.HasLineOfSight(position, cell);
                for (int i = 0; i < topics.Count; i++)
                {
                    var rule = topics[i];
                    if (!rule.IncludeLocalWitnesses || distance > rule.WitnessRadius) continue;
                    witnessCandidates++;
                    if (visible) LearnWitness(actor, fact, rule);
                }
            }
        }

        private void LearnWitness(ResidentAgent actor, ResidentFact fact, RumorRule rule)
        {
            if (actor?.Journal == null) return;
            if (actor.Journal.Learn(new RumorMemory(fact, rule, actor.Id, null, journalTime, 0)) &&
                fact.Kind == routine.Journal.Plunder) plunderWitnesses++;
        }

        private static long WitnessDistance(CellCoord from, CellCoord to) =>
            Math.Abs((long)from.X - to.X) + Math.Abs((long)from.Y - to.Y);

        private bool CanWitnessPosition(CellCoord from, CellCoord to, int radius, out bool withinRange)
        {
            withinRange = WitnessDistance(from, to) <= radius;
            return withinRange && grid.HasLineOfSight(from, to);
        }
        internal bool BeginConversation(ResidentPlaySession pair)
        {
            var first = pair.Leader;
            var second = first.Partner;
            if (first.Journal == null || second == null || first.Worker.Cell != second.Worker.Cell) return false;
            if (pregnancies.Count > 0) ObserveVisiblePregnancy(first, second);
            RumorMemory best = default;
            first.Journal.ConsiderTopics(second.Journal, journalTime, ref best, ref duplicateSkips);
            var fromFirst = best;
            second.Journal.ConsiderTopics(first.Journal, journalTime, ref best, ref duplicateSkips);
            ResidentConversation talk = PickFamilyConversation(first, second, best.Rule);
            if (talk == null && best.Rule == null) return false;
            talk ??= best.Fact == fromFirst.Fact && best.Rule == fromFirst.Rule ?
                new ResidentConversation(first, second, best) : new ResidentConversation(second, first, best);
            pair.Conversation = talk;
            speakers.Add(talk.Speaker.Id);
            talk.Speaker.Phase = "Speaking"; talk.Listener.Phase = "Listening";
            return true;
        }
        internal bool AdvanceConversation(ResidentPlaySession pair, double seconds)
        {
            var talk = pair.Conversation;
            if (talk == null || talk.Speaker.Worker.Cell != talk.Listener.Worker.Cell ||
                talk.Speaker.Worker.Paused || talk.Listener.Worker.Paused ||
                talk.Speaker.Mood.Fixation != null || talk.Listener.Mood.Fixation != null) return false;
            if (talk.PrivateTopic != null)
            {
                if (!CanFinishExchange(talk)) return false;
            }
            else if (!talk.Topic.Alive(journalTime) || !CurrentFamilyTopic(talk.Topic)) return false;
            talk.Elapsed += seconds;
            if (talk.Elapsed + 1e-9 < 1) return true;
            completedConversations++;
            if (talk.PrivateTopic != null)
            {
                if (FinishExchange(talk)) transfers++;
                return false;
            }
            var received = talk.Topic.Retell(talk.Speaker.Id, journalTime);
            if (talk.Listener.Journal.Learn(received))
            {
                if (received.Rule == routine.Journal.PregnancyNews)
                {
                    var story = pregnancies[received.Fact.Subject];
                    LearnPregnancy(story, talk.Listener.Id, story.Listener(talk.Speaker.Id));
                    if (talk.Speaker.Id == story.Carrier && TryReadPartnership(story.Carrier, out var mate, out _) &&
                        talk.Listener.Id == mate) story.SpokeToPartner = true;
                }
                transfers++;
                if (talk.Topic.Fact.Kind == routine.Journal.Plunder) plunderTransfers++;
            }
            return false;
        }
        internal void EndConversation(ResidentPlaySession pair)
        {
            if (pair.Conversation == null) return;
            speakers.Remove(pair.Conversation.Speaker.Id);
            pair.Conversation = null;
        }
    }
}
