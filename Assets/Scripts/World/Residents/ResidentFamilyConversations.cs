using System;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        // The order breaks ties in favour of narrower disclosure.
        internal enum FamilyAction { Ask, Confide, Admit, Warn, Relay, NameParent, Responsibility }

        internal sealed class FamilyExchange
        {
            internal readonly string Carrier, Pregnancy, Candidate, Origin;
            internal readonly FamilyAction Action;
            internal readonly uint Emoticon;
            internal readonly int Score, Hops;
            internal readonly double Time;

            internal FamilyExchange(string carrier, string pregnancy, FamilyAction action, uint emoticon, int score,
                string candidate, string origin, int hops, double time)
            {
                Carrier = carrier; Pregnancy = pregnancy; Action = action; Emoticon = emoticon; Score = score;
                Candidate = candidate; Origin = origin; Hops = hops; Time = time;
            }

            internal string Description => Action switch
            {
                FamilyAction.Ask => "친부에 대해 물어보는 중",
                FamilyAction.Confide => "임신에 관한 고민을 털어놓는 중",
                FamilyAction.Admit => "외도를 인정하는 중",
                FamilyAction.Warn => "배우자에게 의심을 전하는 중",
                FamilyAction.Relay => "친부에 관한 소문을 전하는 중",
                FamilyAction.NameParent => "친부를 밝히는 중",
                FamilyAction.Responsibility => "아이를 함께 돌볼 방법을 의논하는 중",
                _ => throw new ArgumentOutOfRangeException()
            };
        }

        private int TrustIn(string owner, string confidant)
        {
            confidences.TryGetValue((owner, confidant), out int change);
            return routine.Journal.Discretion.Trust(AffinityBetween(owner, confidant), change);
        }

        private void UpdateConfidence(string owner, string confidant, int amount)
        {
            var key = (owner, confidant);
            confidences.TryGetValue(key, out int previous);
            int changed = Math.Clamp(previous + amount, -2, 2);
            if (changed == 0) confidences.Remove(key);
            else confidences[key] = changed;
        }

        private ResidentConversation PickFamilyConversation(ResidentAgent first, ResidentAgent second, RumorRule ordinary)
        {
            if (pregnancies.Count == 0 || routine.Journal.ParentageNews is not RumorRule rule ||
                ordinary != null && ordinary.SelectionWeight >= rule.SelectionWeight) return null;
            ResidentConversation best = null;
            foreach (var story in pregnancies.Values)
            {
                if ((first.Id != story.Carrier && story.Listener(first.Id) == null) ||
                    (second.Id != story.Carrier && story.Listener(second.Id) == null)) continue;
                if (!CanSpeakPrivately(first, second)) return null;
                Consider(story, first, second);
                Consider(story, second, first);
            }
            return best;

            void Consider(FamilyNews story, ResidentAgent speaker, ResidentAgent listener)
            {
                string from = speaker.Id, to = listener.Id;
                string carrier = story.Carrier;
                TryReadPartnership(carrier, out string partner, out _);
                var target = story.Listener(to);
                var source = story.Listener(from);
                var voice = routine.Journal.Discretion.Speaker(profiles[from], BuildLiveContext(from));
                int trust = TrustIn(from, to);
                if (from == carrier)
                {
                    if (target.Confirmed || ReadPregnancy(carrier) is not PregnancySnapshot actual) return;
                    int evidence = target.QuestionEvidence;
                    int risk = target.LeakKnown ? 2 : 0;
                    int need = actual.FetalHealth < .75 || actual.Phase >= 2 ? 2 : actual.Phase;
                    if (to == partner)
                    {
                        if (partner == actual.OtherParent)
                        {
                            if (evidence > 0) Offer(FamilyAction.NameParent, voice.NameFather(trust, evidence, risk));
                            return;
                        }
                        int guilt = (story.SpokeToPartner ? 1 : 0) + (evidence > 0 ? 1 : 0);
                        if (!target.Admitted) Offer(FamilyAction.Admit, voice.Admit(trust, guilt, evidence));
                        else Offer(FamilyAction.NameParent, voice.NameFather(trust, evidence, risk));
                    }
                    else if (to == actual.OtherParent)
                    {
                        // Knowledge of a risk must come from a conversation the carrier experienced.
                        if (partner != null && story.Listener(partner)?.Asked == true) risk = Math.Max(risk, 1);
                        Offer(FamilyAction.Responsibility, voice.Responsibility(trust, need, risk));
                    }
                    else if (!target.Confided)
                        Offer(FamilyAction.Confide, voice.Confide(trust, need, risk));
                    return;
                }

                if (to == carrier)
                {
                    if (!source.Confirmed && source.Evidence > source.QuestionEvidence)
                        Offer(FamilyAction.Ask, voice.Ask(trust, source.Evidence), source.Claims[0]);
                    return;
                }

                if (target.Confirmed) return;
                int loyalty = TrustIn(from, carrier);
                if (source.Confirmed)
                {
                    // Listeners can repeat the confession as hearsay only.
                    if (source.ConfirmedAt > 0 && ReadPregnancy(carrier) is PregnancySnapshot known && known.OtherParent != partner)
                        Tell(new FamilyClaim(known.OtherParent, carrier, source.ConfirmedAt, carrier, 1));
                }
                else
                    foreach (var claim in source.Claims) Tell(claim);

                void Tell(FamilyClaim claim)
                {
                    if (string.IsNullOrEmpty(claim.Origin) || claim.Hops >= rule.MaxHops || journalTime - claim.Time >= rule.LifetimeSeconds ||
                        claim.Origin == to || claim.Speaker == to || target.Has(claim.Candidate)) return;
                    int strength = claim.Hops == 0 || source.Confirmed ? 2 : 1;
                    if (to == partner)
                        Offer(FamilyAction.Warn, voice.Warn(trust, loyalty, strength), claim);
                    else
                        Offer(FamilyAction.Relay, voice.Relay(trust, strength, loyalty), claim);
                }

                void Offer(FamilyAction action, int score, FamilyClaim claim = default)
                {
                    if (score <= 0) return;
                    if (best?.PrivateTopic is FamilyExchange current)
                    {
                        if (score < current.Score || score == current.Score && (action > current.Action ||
                            action == current.Action && string.CompareOrdinal(carrier, current.Carrier) >= 0)) return;
                    }
                    var choice = new FamilyExchange(carrier, story.Id, action, rule.Emoticon, score,
                        claim.Candidate, claim.Origin, claim.Hops, claim.Time);
                    best = new ResidentConversation(speaker, listener, choice);
                }
            }
        }

        private bool CanFinishExchange(ResidentConversation talk)
        {
            var selection = talk.PrivateTopic;
            return pregnancies.TryGetValue(selection.Carrier, out var story) && story.Id == selection.Pregnancy &&
                (selection.Action is not (FamilyAction.Warn or FamilyAction.Relay) ||
                 journalTime - selection.Time < routine.Journal.ParentageNews.LifetimeSeconds) &&
                CanSpeakPrivately(talk.Speaker, talk.Listener);
        }

        private bool FinishExchange(ResidentConversation talk)
        {
            var topic = talk.PrivateTopic;
            string carrier = topic.Carrier, from = talk.Speaker.Id, to = talk.Listener.Id;
            var story = pregnancies[carrier];
            var target = story.Listener(to);
            string told, heard;
            switch (topic.Action)
            {
                case FamilyAction.Ask:
                    var questioner = story.Listener(from);
                    questioner.QuestionEvidence = questioner.Evidence;
                    if (topic.Hops > 0 && topic.Origin == carrier && questioner.Claims[0].Speaker is string speaker &&
                        story.Listener(speaker) is FamilyListener informant && informant.Confirmed && !informant.LeakKnown)
                    {
                        informant.LeakKnown = true;
                        UpdateConfidence(carrier, speaker, -1);
                    }
                    told = "친부에 대해 물어봄"; heard = "친부에 대한 질문을 받음";
                    break;
                case FamilyAction.Confide:
                    target.Confided = true;
                    told = "임신에 관한 고민을 털어놓음"; heard = "임신에 관한 고민을 들어 줌";
                    break;
                case FamilyAction.Admit:
                    target.Admitted = true;
                    told = "외도를 인정함"; heard = "외도 사실을 직접 들음";
                    break;
                case FamilyAction.Responsibility:
                case FamilyAction.NameParent:
                    target.Confirmed = true;
                    target.ConfirmedAt = journalTime;
                    target.Claims.Clear();
                    talk.Listener.Journal.RetireFamilyTopics(carrier, onlyClaims: true);
                    told = topic.Action == FamilyAction.NameParent ? "친부를 밝힘" : "아이를 함께 돌보자고 말함";
                    heard = "친부가 누구인지 직접 들음";
                    break;
                case FamilyAction.Warn:
                case FamilyAction.Relay:
                    var rule = routine.Journal.ParentageNews;
                    var fact = new ResidentFact(checked(lastEventId + 1), rule.Source, topic.Time, carrier,
                        topic.Candidate, talk.Speaker.Worker.Cell, 0, person: topic.Candidate);
                    var report = new RumorMemory(fact, rule, topic.Origin, from, journalTime, topic.Hops + 1);
                    if (!talk.Listener.Journal.Learn(report)) return false;
                    lastEventId = fact.Id;
                    target.Consider(new FamilyClaim(topic.Candidate, topic.Origin, topic.Time, from, report.Hops));
                    told = "친부에 관한 의심을 전함"; heard = "친부에 관한 소문을 들음";
                    break;
                default: throw new ArgumentOutOfRangeException();
            }
            RecordCharacterExperience(from, told, talk.Speaker.Worker.Cell);
            RecordCharacterExperience(to, heard, talk.Listener.Worker.Cell);
            return true;
        }
    }
}
