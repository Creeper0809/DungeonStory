using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Epidemiology
{
    public readonly struct TransmissionParticipant
    {
        public string CharacterId { get; }
        public string SiteId { get; }
        public CellCoord Position { get; }
        public bool CloseContactGroup { get; }

        public TransmissionParticipant(string characterId, string siteId, CellCoord position)
            : this(characterId, siteId, position, false) { }

        // Convoy members share sustained contact; their world-map hex is not a dungeon cell.
        public static TransmissionParticipant InCloseContactGroup(string characterId, string groupId) =>
            new(characterId, groupId, default, true);

        private TransmissionParticipant(string characterId, string siteId, CellCoord position, bool closeContactGroup)
        {
            if (string.IsNullOrWhiteSpace(characterId)) throw new ArgumentException("Character ID is required.", nameof(characterId));
            if (string.IsNullOrWhiteSpace(siteId)) throw new ArgumentException("Site ID is required.", nameof(siteId));
            CharacterId = characterId;
            SiteId = siteId;
            Position = position;
            CloseContactGroup = closeContactGroup;
        }
    }

    public readonly struct InfectiousSource
    {
        public string PathogenId { get; }
        public double EmissionPerGameSecond { get; }
        public double RadiusCells { get; }

        public InfectiousSource(string pathogenId, double emissionPerGameSecond, double radiusCells)
        {
            if (string.IsNullOrWhiteSpace(pathogenId)) throw new ArgumentException("Pathogen ID is required.", nameof(pathogenId));
            if (!IsPositiveFinite(emissionPerGameSecond)) throw new ArgumentOutOfRangeException(nameof(emissionPerGameSecond));
            if (!IsPositiveFinite(radiusCells)) throw new ArgumentOutOfRangeException(nameof(radiusCells));
            PathogenId = pathogenId;
            EmissionPerGameSecond = emissionPerGameSecond;
            RadiusCells = radiusCells;
        }

        private static bool IsPositiveFinite(double value) => value > 0 && !double.IsInfinity(value);
    }

    public interface ITransmissionWorld
    {
        // Lists are cleared by ContactTransmission. Implementations append values without retaining them.
        void CollectParticipants(List<TransmissionParticipant> destination);
        void CollectInfectiousSources(string characterId, List<InfectiousSource> destination);
        bool HasLineOfContact(TransmissionParticipant source, TransmissionParticipant target);
        bool TryApplyExposure(string sourceCharacterId, string targetCharacterId, string pathogenId, double dose);
    }

    /// <summary>
    /// Holds contacts sampled at the beginning of a window until its elapsed game time is applied.
    /// Movement and infectious changes inside that window are observed at the next sample.
    /// A long tick completes one window, without inventing intermediate position samples.
    /// </summary>
    public sealed class ContactTransmission
    {
        private readonly ITransmissionWorld world;
        private readonly double interval;
        private readonly double minimumBucketSize;
        private readonly List<TransmissionParticipant> participants = new List<TransmissionParticipant>();
        private readonly List<InfectiousSource> actorSources = new List<InfectiousSource>();
        private readonly List<Source> sources = new List<Source>();
        private readonly List<Contact> contacts = new List<Contact>();
        private readonly List<int> next = new List<int>();
        private readonly Dictionary<Bucket, int> heads = new Dictionary<Bucket, int>();
        private readonly HashSet<string> characterIds = new HashSet<string>(StringComparer.Ordinal);
        private double elapsed;
        private bool sampled;
        private bool ticking;

        public ContactTransmission(ITransmissionWorld world, double sampleIntervalGameSeconds = 1, double bucketSizeCells = 4)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            if (!(sampleIntervalGameSeconds > 0) || double.IsInfinity(sampleIntervalGameSeconds)) throw new ArgumentOutOfRangeException(nameof(sampleIntervalGameSeconds));
            if (!(bucketSizeCells > 0) || double.IsInfinity(bucketSizeCells)) throw new ArgumentOutOfRangeException(nameof(bucketSizeCells));
            interval = sampleIntervalGameSeconds;
            minimumBucketSize = bucketSizeCells;
        }

        public void Tick(double elapsedGameSeconds)
        {
            if (!(elapsedGameSeconds >= 0) || double.IsInfinity(elapsedGameSeconds)) throw new ArgumentOutOfRangeException(nameof(elapsedGameSeconds));
            if (elapsedGameSeconds == 0) return;
            if (ticking) throw new InvalidOperationException("Transmission ticks cannot be reentered.");
            ticking = true;
            try
            {
                if (double.IsInfinity(elapsed + elapsedGameSeconds)) throw new ArgumentOutOfRangeException(nameof(elapsedGameSeconds), "Accumulated contact time exceeds the supported range.");
                if (!sampled) { Sample(); sampled = true; }
                elapsed += elapsedGameSeconds;
                if (elapsed < interval) return;
                FlushContacts();
            }
            finally { ticking = false; }
        }

        /// <summary>Commits the accrued partial window before save or world teardown.</summary>
        public void Flush()
        {
            if (ticking) throw new InvalidOperationException("Transmission ticks cannot be reentered.");
            ticking = true;
            try { FlushContacts(); }
            finally { ticking = false; }
        }

        private void FlushContacts()
        {
            if (!sampled) return;
            for (int i = 0; i < contacts.Count; i++)
                if (double.IsInfinity(contacts[i].Rate * elapsed)) throw new InvalidOperationException("Contact dose exceeds the supported range.");
            double duration = elapsed;
            elapsed = 0;
            sampled = false;
            for (int i = 0; i < contacts.Count; i++)
            {
                Contact contact = contacts[i];
                world.TryApplyExposure(participants[contact.SourceIndex].CharacterId, participants[contact.TargetIndex].CharacterId,
                    contact.PathogenId, contact.Rate * duration);
            }
        }

        private void Sample()
        {
            participants.Clear(); sources.Clear(); contacts.Clear(); next.Clear(); heads.Clear(); characterIds.Clear();
            world.CollectParticipants(participants);
            double bucketSize = Math.Max(1, minimumBucketSize);
            for (int i = 0; i < participants.Count; i++)
            {
                TransmissionParticipant participant = participants[i];
                if (string.IsNullOrWhiteSpace(participant.CharacterId) || string.IsNullOrWhiteSpace(participant.SiteId)
                    || !characterIds.Add(participant.CharacterId)) throw new InvalidOperationException("Transmission participants require unique character IDs and a site.");
                actorSources.Clear();
                world.CollectInfectiousSources(participant.CharacterId, actorSources);
                for (int j = 0; j < actorSources.Count; j++)
                {
                    InfectiousSource source = actorSources[j];
                    if (string.IsNullOrWhiteSpace(source.PathogenId) || !(source.EmissionPerGameSecond > 0)
                        || double.IsInfinity(source.EmissionPerGameSecond) || !(source.RadiusCells > 0) || double.IsInfinity(source.RadiusCells))
                        throw new InvalidOperationException("Infectious source values must be valid.");
                    sources.Add(new Source(i, source));
                    bucketSize = Math.Max(bucketSize, source.RadiusCells);
                }
            }
            if (sources.Count == 0) return;
            for (int i = 0; i < participants.Count; i++)
            {
                Bucket key = GetBucket(participants[i], bucketSize);
                next.Add(heads.TryGetValue(key, out int previous) ? previous : -1);
                heads[key] = i;
            }
            for (int i = 0; i < sources.Count; i++)
            {
                Source source = sources[i];
                TransmissionParticipant origin = participants[source.Index];
                Bucket center = GetBucket(origin, bucketSize);
                double radiusSquared = source.Value.RadiusCells * source.Value.RadiusCells;
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    if (!heads.TryGetValue(new Bucket(origin.SiteId, center.X + x, center.Y + y), out int candidate)) continue;
                    for (; candidate >= 0; candidate = next[candidate])
                    {
                        if (candidate == source.Index) continue;
                        TransmissionParticipant target = participants[candidate];
                        double dx = (double)origin.Position.X - target.Position.X;
                        double dy = (double)origin.Position.Y - target.Position.Y;
                        if (origin.CloseContactGroup == target.CloseContactGroup &&
                            (origin.CloseContactGroup || dx * dx + dy * dy <= radiusSquared) && world.HasLineOfContact(origin, target))
                            contacts.Add(new Contact(source.Index, candidate, source.Value.PathogenId, source.Value.EmissionPerGameSecond));
                    }
                }
            }
        }

        private static Bucket GetBucket(TransmissionParticipant value, double size) =>
            new Bucket(value.SiteId, (long)Math.Floor(value.Position.X / size), (long)Math.Floor(value.Position.Y / size));

        private readonly struct Source
        {
            internal readonly int Index;
            internal readonly InfectiousSource Value;
            internal Source(int index, InfectiousSource value) { Index = index; Value = value; }
        }

        private readonly struct Contact
        {
            internal readonly int SourceIndex, TargetIndex;
            internal readonly string PathogenId;
            internal readonly double Rate;
            internal Contact(int source, int target, string pathogenId, double rate)
            { SourceIndex = source; TargetIndex = target; PathogenId = pathogenId; Rate = rate; }
        }

        private readonly struct Bucket : IEquatable<Bucket>
        {
            private readonly string site;
            internal readonly long X, Y;
            internal Bucket(string site, long x, long y) { this.site = site; X = x; Y = y; }
            public bool Equals(Bucket other) => X == other.X && Y == other.Y && StringComparer.Ordinal.Equals(site, other.site);
            public override bool Equals(object obj) => obj is Bucket other && Equals(other);
            public override int GetHashCode() => unchecked(((StringComparer.Ordinal.GetHashCode(site) * 397) ^ X.GetHashCode()) * 397 ^ Y.GetHashCode());
        }
    }
}
