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
            JournalKind replenishmentCompleted, JournalKind traitChanged = null, JournalKind recruited = null,
            JournalKind admissionHistory = null, JournalKind harvestCompleted = null, JournalKind healthHistory = null, JournalKind shipmentDelivered = null, JournalKind expedition = null,
            JournalKind equipmentChanged = null)
        {
            if (memoryLimit < 1 || importantLimit < 1) throw new ArgumentException("Journal retention limits must be positive.");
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
            foreach (var topic in topics)
            {
                if (topic == null) throw new ArgumentException("Missing rumor topic.");
                if (!kinds.TryGetValue(topic.Source.Id, out var source) || source != topic.Source)
                    throw new ArgumentException($"Topic {topic.TopicId} uses an unbound journal event {topic.Source.Id}.");
                if (!topicsById.TryAdd(topic.TopicId, topic)) throw new ArgumentException($"Duplicate rumor topic ID: {topic.TopicId}.");
                list.Add(topic);
                if (!groups.TryGetValue(source, out var group)) groups.Add(source, group = new List<RumorRule>());
                group.Add(topic);
            }
            foreach (var group in groups) topicsByEvent.Add(group.Key, group.Value.AsReadOnly());
            Topics = list.AsReadOnly();
        }
    }
}
