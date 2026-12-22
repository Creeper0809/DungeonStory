using System;
using System.Collections.Generic;
using System.Globalization;

namespace DungeonStory.World.Residents
{
    internal sealed class JournalKind
    {
        internal string Id { get; }
        internal bool Important { get; }
        internal double ExperienceIntensity { get; }
        internal string JournalFormat { get; }

        internal JournalKind(string id, bool important, string journalFormat, double experienceIntensity = 0)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Missing journal event ID.", nameof(id));
            if (!double.IsFinite(experienceIntensity) || experienceIntensity < 0)
                throw new ArgumentOutOfRangeException(nameof(experienceIntensity), "Experience intensity must be non-negative and finite: " + id);
            Id = id;
            Important = important;
            ExperienceIntensity = experienceIntensity;
            JournalFormat = CheckFormat(id, journalFormat, string.Empty, string.Empty, 1);
        }

        internal static string CheckFormat(string id, string format, params object[] arguments)
        {
            if (string.IsNullOrWhiteSpace(format)) throw new ArgumentException($"Missing text for {id}.");
            try { string.Format(CultureInfo.InvariantCulture, format, arguments); }
            catch (FormatException error) { throw new ArgumentException($"Invalid text format for {id}: {format}", error); }
            return format;
        }
    }

    internal sealed class RumorRule
    {
        internal string TopicId { get; }
        internal JournalKind Source { get; }
        internal bool IncludeLocalWitnesses { get; }
        internal int WitnessRadius { get; }
        internal float LifetimeSeconds { get; }
        internal int MaxHops { get; }
        internal int SelectionWeight { get; }
        internal string ClaimFormat { get; }
        internal uint Emoticon { get; }
        internal double WitnessIntensityScale { get; }

        internal RumorRule(string topicId, JournalKind source, bool includeLocalWitnesses, int witnessRadius,
            float lifetimeSeconds, int maxHops, int selectionWeight, string claimFormat, string emoticon, double witnessIntensityScale = 0)
        {
            if (string.IsNullOrWhiteSpace(topicId)) throw new ArgumentException("Missing rumor topic ID.", nameof(topicId));
            if (witnessRadius < 0 || !(lifetimeSeconds > 0) || !float.IsFinite(lifetimeSeconds) ||
                maxHops < 0 || selectionWeight < 1 ||
                !double.IsFinite(witnessIntensityScale) || witnessIntensityScale < 0 || witnessIntensityScale > 1)
                throw new ArgumentException($"Invalid witness range, relay limits, intensity scale or selection weight on topic {topicId}.");
            TopicId = topicId;
            Source = source ?? throw new ArgumentNullException(nameof(source));
            IncludeLocalWitnesses = includeLocalWitnesses;
            WitnessRadius = witnessRadius;
            LifetimeSeconds = lifetimeSeconds;
            MaxHops = maxHops;
            SelectionWeight = selectionWeight;
            WitnessIntensityScale = witnessIntensityScale;
            if (string.IsNullOrEmpty(emoticon) || !(emoticon.Length == 1 && !char.IsSurrogate(emoticon[0]) ||
                emoticon.Length == 2 && char.IsSurrogatePair(emoticon, 0)))
                throw new ArgumentException($"Choose one atlas character for rumor topic {topicId}.", nameof(emoticon));
            Emoticon = (uint)char.ConvertToUtf32(emoticon, 0);
            ClaimFormat = JournalKind.CheckFormat(topicId, claimFormat, string.Empty, string.Empty);
        }
    }

    internal sealed class FamilyDiscretionRules
    {
        private readonly int weakTrustAt, strongTrustAt, friendTrust;
        private readonly float personalityThreshold;
        private readonly int privacyCost, relationshipCost, relayCost, namingCost;

        internal FamilyDiscretionRules(int weakTrustAt, int strongTrustAt, int friendTrust, float personalityThreshold,
            int privacyCost, int relationshipCost, int relayCost, int namingCost)
        {
            if (weakTrustAt < 1 || strongTrustAt <= weakTrustAt || friendTrust < 1 || friendTrust > 2 ||
                !(personalityThreshold > 0 && personalityThreshold <= 1))
                throw new ArgumentException("Invalid family discretion trust or personality thresholds.");
            if (Points(privacyCost) != privacyCost || Points(relationshipCost) != relationshipCost ||
                Points(relayCost) != relayCost || Points(namingCost) != namingCost)
                throw new ArgumentException("Family disclosure costs must be between 0 and 2.");
            this.weakTrustAt = weakTrustAt;
            this.strongTrustAt = strongTrustAt;
            this.friendTrust = friendTrust;
            this.personalityThreshold = personalityThreshold;
            this.privacyCost = privacyCost;
            this.relationshipCost = relationshipCost;
            this.relayCost = relayCost;
            this.namingCost = namingCost;
        }

        private static int Points(int value) => Math.Clamp(value, 0, 2);

        internal int Trust(int affinity, int trustDelta = 0)
        {
            int initial = affinity >= strongTrustAt ? 2 : affinity >= weakTrustAt ? 1 : 0;
            return Points(initial + Math.Clamp(trustDelta, -2, 2));
        }

        internal Voice Speaker(CharacterProfile profile, in ResidentTraitLiveContext live) =>
            new Voice(this, Bias(profile.Traits.ReadPersonalityAxis("axis:bold", in live)),
                Bias(profile.Traits.ReadPersonalityAxis("axis:warm", in live)),
                Bias(profile.Traits.ReadPersonalityAxis("axis:talkative", in live)));

        private int Bias(double value) => value >= personalityThreshold ? 1 : value <= -personalityThreshold ? -1 : 0;

        // Each motive is absent, weak or strong. Only a strictly positive margin justifies disclosure.
        internal readonly struct Voice
        {
            private readonly FamilyDiscretionRules rules;
            private readonly int confrontation, concern, warm, talkative;

            internal Voice(FamilyDiscretionRules rules, int bold, int warm, int talkative)
            {
                this.rules = rules;
                this.warm = warm;
                this.talkative = talkative;
                confrontation = 1 - bold;
                concern = Points(rules.privacyCost + warm);
            }

            internal int Warn(int spouseTrust, int carrierTrust, int evidence) =>
                evidence <= 0 ? 0 : spouseTrust + evidence - carrierTrust - Points(concern + 2 - evidence);

            internal int Relay(int friendTrust, int evidence, int risk) =>
                friendTrust < rules.friendTrust || evidence <= 0 ? 0 :
                friendTrust + Points(evidence + talkative) - risk - concern - rules.relayCost;

            internal int Ask(int carrierTrust, int evidence) =>
                evidence <= 0 ? 0 : carrierTrust + evidence - confrontation - concern;

            internal int Confide(int friendTrust, int need, int risk) =>
                friendTrust < rules.friendTrust || need <= 0 ? 0 :
                friendTrust + Points(need + talkative) - risk - concern - 1;

            internal int Responsibility(int fatherTrust, int need, int risk) =>
                need <= 0 ? 0 : fatherTrust + need - risk - Points(confrontation + 1 - fatherTrust);

            internal int Admit(int spouseTrust, int guilt, int evidence) =>
                guilt <= 0 && evidence <= 0 ? 0 :
                guilt + Points(evidence + warm) - Points(rules.relationshipCost + 2 - spouseTrust) - confrontation;

            // An admission has already addressed guilt. Naming the other parent is a separate decision.
            internal int NameFather(int spouseTrust, int evidence, int risk) =>
                spouseTrust + evidence - risk - concern - rules.namingCost;
        }
    }

    internal sealed class ResidentJournalRules
    {
        internal JournalKind PairedPlay { get; }
        internal JournalKind FacilityUse { get; }
        internal JournalKind EquipmentChanged { get; }
        internal JournalKind DistressStarted { get; }
        internal JournalKind DistressRecovered { get; }
        internal JournalKind Plunder { get; }
        internal JournalKind CheckoutCompleted { get; }
        internal JournalKind ReplenishmentCompleted { get; }
        internal JournalKind HarvestCompleted { get; }
        internal JournalKind ShipmentDelivered { get; }
        internal JournalKind Expedition { get; }
        internal JournalKind TraitChanged { get; }
        internal JournalKind Recruited { get; }
        internal JournalKind AdmissionHistory { get; }
        internal JournalKind HealthHistory { get; }
        internal RumorRule PregnancyNews { get; }
        internal RumorRule ParentageNews { get; }
        internal FamilyDiscretionRules Discretion { get; }
        internal IReadOnlyList<RumorRule> Topics { get; }
        internal int MemoryLimit { get; }
        internal int ImportantLimit { get; }
        private readonly Dictionary<string, JournalKind> kinds = new Dictionary<string, JournalKind>(StringComparer.Ordinal);
        private readonly Dictionary<string, RumorRule> topicsById = new Dictionary<string, RumorRule>(StringComparer.Ordinal);
        private readonly Dictionary<JournalKind, IReadOnlyList<RumorRule>> topicsByEvent = new Dictionary<JournalKind, IReadOnlyList<RumorRule>>();

        internal JournalKind FindKind(string id) => id != null && kinds.TryGetValue(id, out var kind) ? kind : null;
        internal RumorRule FindTopic(string id) => id != null && topicsById.TryGetValue(id, out var topic) ? topic : null;
        internal IReadOnlyList<RumorRule> ForEvent(JournalKind kind) =>
            kind != null && topicsByEvent.TryGetValue(kind, out var attached) ? attached : Array.Empty<RumorRule>();

        internal ResidentJournalRules(IEnumerable<JournalKind> events, JournalKind pairedPlay, JournalKind facilityUse,
            JournalKind distressStarted, JournalKind distressRecovered, JournalKind plunder,
            IEnumerable<RumorRule> topics, int memoryLimit, int importantLimit, JournalKind checkoutCompleted,
            JournalKind replenishmentCompleted, FamilyDiscretionRules discretion, JournalKind traitChanged = null, JournalKind recruited = null,
            JournalKind admissionHistory = null, JournalKind harvestCompleted = null, JournalKind healthHistory = null, JournalKind shipmentDelivered = null, JournalKind expedition = null,
            JournalKind equipmentChanged = null, RumorRule pregnancyNews = null, RumorRule parentageNews = null)
        {
            if (memoryLimit < 1 || importantLimit < 1) throw new ArgumentException("Journal retention limits must be positive.");
            Discretion = discretion ?? throw new ArgumentNullException(nameof(discretion));
            PairedPlay = pairedPlay ?? throw new ArgumentNullException(nameof(pairedPlay));
            FacilityUse = facilityUse ?? throw new ArgumentNullException(nameof(facilityUse));
            DistressStarted = distressStarted ?? throw new ArgumentNullException(nameof(distressStarted));
            DistressRecovered = distressRecovered ?? throw new ArgumentNullException(nameof(distressRecovered));
            Plunder = plunder ?? throw new ArgumentNullException(nameof(plunder));
            CheckoutCompleted = checkoutCompleted;
            ReplenishmentCompleted = replenishmentCompleted;
            HarvestCompleted = harvestCompleted;
            ShipmentDelivered = shipmentDelivered;
            Expedition = expedition;
            EquipmentChanged = equipmentChanged;
            TraitChanged = traitChanged;
            Recruited = recruited;
            AdmissionHistory = admissionHistory;
            HealthHistory = healthHistory;
            PregnancyNews = pregnancyNews;
            ParentageNews = parentageNews;
            MemoryLimit = memoryLimit;
            ImportantLimit = importantLimit;
            foreach (var kind in events)
            {
                if (kinds.TryGetValue(kind.Id, out var previous) && previous != kind)
                    throw new ArgumentException($"Different journal events share the ID {kind.Id}.");
                kinds[kind.Id] = kind;
            }
            if (topics == null) throw new ArgumentNullException(nameof(topics));
            var groups = new Dictionary<JournalKind, List<RumorRule>>();
            var list = new List<RumorRule>();
            foreach (var topic in topics) Register(topic);
            if (PregnancyNews != null) Register(PregnancyNews, dedicated: true);
            if (ParentageNews != null) Register(ParentageNews, dedicated: true);
            foreach (var group in groups) topicsByEvent.Add(group.Key, group.Value.AsReadOnly());
            Topics = list.AsReadOnly();

            void Register(RumorRule topic, bool dedicated = false)
            {
                if (topic == null) throw new ArgumentException("Missing rumor topic.");
                if (!kinds.TryGetValue(topic.Source.Id, out var source) || source != topic.Source)
                    throw new ArgumentException($"Topic {topic.TopicId} uses an unbound journal event {topic.Source.Id}.");
                if (dedicated && groups.ContainsKey(source))
                    throw new ArgumentException($"Family topic {topic.TopicId} shares journal event {source.Id} with another topic.");
                if (!topicsById.TryAdd(topic.TopicId, topic)) throw new ArgumentException($"Duplicate rumor topic ID: {topic.TopicId}.");
                list.Add(topic);
                if (!groups.TryGetValue(source, out var group)) groups.Add(source, group = new List<RumorRule>());
                group.Add(topic);
            }
        }
    }
}
