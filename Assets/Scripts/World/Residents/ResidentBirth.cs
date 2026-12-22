using System;
using DungeonStory.World.Relationships;

namespace DungeonStory.World.Residents
{
    internal sealed class PregnancyLossEffects
    {
        internal MoodEffectDefinition Personal { get; }
        private readonly (int min, int max) dating, married;
        private readonly int fullAffinity;

        internal PregnancyLossEffects(MoodEffectDefinition personal, (int min, int max) dating,
            (int min, int max) married, int fullAffinity)
        {
            static bool Valid((int min, int max) range) => range.min >= 1 && range.min <= range.max && range.max <= 100;
            if (!Valid(dating) || !Valid(married) || fullAffinity < 1)
                throw new ArgumentException("Invalid partner grief range or affinity threshold.");
            Personal = personal;
            this.dating = dating;
            this.married = married;
            this.fullAffinity = fullAffinity;
        }

        internal MoodEffectDefinition ForFather(int affinity, bool confirmed)
        {
            var grief = ForPartner(PartnershipStage.Married, affinity);
            return confirmed
                ? new MoodEffectDefinition("father-pregnancy-loss", grief.Amount, Personal.Seconds, "내 아이를 잃은 슬픔")
                : new MoodEffectDefinition("possible-father-loss", grief.Amount * .5, Personal.Seconds, "내 아이였을지도 모른다는 슬픔");
        }

        internal MoodEffectDefinition ForDoubt(bool confirmed, int affinity)
        {
            var anger = ForPartner(PartnershipStage.Married, fullAffinity - Math.Clamp(affinity, 0, fullAffinity));
            return confirmed
                ? new MoodEffectDefinition("partner-betrayal", anger.Amount, Personal.Seconds, "외도에 대한 분노")
                : new MoodEffectDefinition("parentage-doubt", anger.Amount * .5, Personal.Seconds, "친부에 대한 의심");
        }

        internal MoodEffectDefinition ForPartner(PartnershipStage stage, int affinity)
        {
            var (range, label) = stage switch
            {
                PartnershipStage.Dating => (dating, "연인의 유산"),
                PartnershipStage.Married => (married, "배우자의 유산"),
                _ => throw new ArgumentOutOfRangeException(nameof(stage))
            };
            double closeness = Math.Clamp((double)affinity / fullAffinity, 0, 1);
            double points = Math.Round(range.min + (range.max - range.min) * closeness, MidpointRounding.AwayFromZero);
            return new MoodEffectDefinition("partner-pregnancy-loss", -points / 100, Personal.Seconds, label);
        }
    }

    public sealed partial class ResidentSystem
    {
        public bool TryReadParents(string child, out string parent, out string otherParent) =>
            relationships.TryReadParents(child, out parent, out otherParent);

        internal void OnPregnancyLost(string id, string pregnancyId, string other)
        {
            var story = EndFamilyNews(id, pregnancyId);
            if (routine == null || !profiles.ContainsKey(id)) return;
            var grief = routine.PregnancyLoss;
            string source = grief.Personal.Id + ":" + pregnancyId;
            if (!TryApplyMoodEffect(id, source, grief.Personal, out var reason))
                throw new InvalidOperationException(reason);

            // The current partner learns of the loss. Only prior evidence changes how they interpret it.
            if (TryReadPartnership(id, out string partner, out var stage))
            {
                int affinity = AffinityBetween(partner, id);
                var loss = grief.ForPartner(stage, affinity);
                var listener = story?.Listener(partner);
                bool confirmed = listener?.Confirmed == true && partner != other;
                if (confirmed) loss = new MoodEffectDefinition(loss.Id, loss.Amount * .5, loss.Seconds, loss.Label);
                React(partner, source, loss);
                bool betrayal = confirmed || listener?.Admitted == true;
                if (betrayal || listener?.Confirmed != true &&
                    (listener?.Belief == PregnancyBelief.ParentageRumor || SawAffair(partner, id)))
                    React(partner, source + ":trust", grief.ForDoubt(betrayal, affinity));
            }

            if (story == null) return;
            foreach (var pair in story.Listeners)
            {
                string who = pair.Key;
                if (who == partner || !profiles.ContainsKey(who)) continue;
                bool confirmed = pair.Value.Confirmed && who == other;
                if (confirmed || pair.Value.SuspectsSelf(who))
                    React(who, source, grief.ForFather(AffinityBetween(who, id), confirmed));
            }

            void React(string who, string cause, MoodEffectDefinition effect)
            {
                if (!TryApplyMoodEffect(who, cause, effect, out var failure))
                    throw new InvalidOperationException(failure);
                if (agents.TryGetValue(who, out var recipient))
                    RecordCharacterExperience(who, effect.Label, recipient.Worker.Cell);
            }
        }

        internal bool TryWelcomeNewborn(string child, string parent, string other)
        {
            if (advancing || !IsAlliedResident(parent) || !IsAlliedResident(other) || profiles.ContainsKey(child) ||
                !Enroll(child, false, origin: AptitudeOrigin.Birth)) return false;
            var infant = agents[child];
            relationships.RecordBirth(child, parent, other);
            var cell = infant.Worker.Cell;
            var story = ReadPregnancy?.Invoke(parent) is PregnancySnapshot pregnancy
                ? EndFamilyNews(parent, pregnancy.Id) : null;
            if (story != null)
            {
                births.Add(child, story);
                if (TryReadPartnership(parent, out var partner, out _))
                {
                    var known = story.Listener(partner) ?? new FamilyListener();
                    story.Listeners[partner] = known;
                    if (known.Belief == PregnancyBelief.PregnancyKnown && !known.Admitted && !SawAffair(partner, parent) &&
                        CompatibleParent?.Invoke(parent, partner) == true)
                    {
                        if (partner == other) known.Confirmed = true;
                        else
                        {
                            known.Assumes = true;
                            RecordHealthOutcome(partner, $"자녀 출생 · {child}", cell);
                        }
                    }
                }
            }
            RecordHealthOutcome(child, "출생", cell);
            RecordHealthOutcome(parent, $"자녀 출생 · {child}", cell);
            if (story == null || story.Heard(other) == PregnancyBelief.ParentageKnown)
                RecordHealthOutcome(other, $"자녀 출생 · {child}", cell);
            return true;
        }
    }
}
