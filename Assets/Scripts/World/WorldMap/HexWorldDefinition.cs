using System;
using System.Collections.Generic;

namespace DungeonStory.World.WorldMap
{
    public readonly struct HexCoord : IEquatable<HexCoord>
    {
        public int Q { get; }
        public int R { get; }
        public HexCoord(int q, int r) { Q = q; R = r; }
        public int DistanceTo(HexCoord other)
        {
            long q = (long)Q - other.Q, r = (long)R - other.R;
            return checked((int)((Math.Abs(q) + Math.Abs(r) + Math.Abs(q + r)) / 2));
        }
        public HexCoord Neighbor(int direction)
        {
            switch (direction)
            {
                case 0: return new HexCoord(checked(Q + 1), R);
                case 1: return new HexCoord(checked(Q + 1), checked(R - 1));
                case 2: return new HexCoord(Q, checked(R - 1));
                case 3: return new HexCoord(checked(Q - 1), R);
                case 4: return new HexCoord(checked(Q - 1), checked(R + 1));
                case 5: return new HexCoord(Q, checked(R + 1));
                default: throw new ArgumentOutOfRangeException(nameof(direction));
            }
        }
        public bool Equals(HexCoord other) => Q == other.Q && R == other.R;
        public override bool Equals(object obj) => obj is HexCoord other && Equals(other);
        public override int GetHashCode() { unchecked { return Q * 397 ^ R; } }
        public static bool operator ==(HexCoord a, HexCoord b) => a.Equals(b);
        public static bool operator !=(HexCoord a, HexCoord b) => !a.Equals(b);
        public override string ToString() => $"({Q}, {R})";
    }

    public sealed class HexTerrain
    {
        public string Id { get; }
        public string Label { get; }
        public int Weight { get; }
        public double MoveCost { get; }
        public bool Passable { get; }
        public uint TintRGB { get; }
        public HexTerrain(string id, string label, int weight, double moveCost, bool passable, uint tintRGB)
        {
            HexValidation.Text(id, nameof(id)); HexValidation.Text(label, nameof(label));
            if (weight < 0) throw new ArgumentOutOfRangeException(nameof(weight));
            HexValidation.Positive(moveCost, nameof(moveCost));
            if (tintRGB > 0xffffff) throw new ArgumentOutOfRangeException(nameof(tintRGB));
            Id = id; Label = label; Weight = weight; MoveCost = moveCost; Passable = passable; TintRGB = tintRGB;
        }
    }

    public sealed class HexSiteRule
    {
        public string Id { get; }
        public string Label { get; }
        public int MinimumDistance { get; }
        public int MaximumDistance { get; }
        public bool PrimaryObjective { get; }
        public bool IsAttackTarget { get; }
        public string CountryId { get; }
        public string OwnerFactionId { get; }
        public bool AllowsCaravanOrigin { get; }
        public bool AllowsPatronHome { get; }
        public HexSiteRule(string id, string label, int minimumDistance, int maximumDistance, bool primaryObjective, bool attackTarget = true, string countryId = null,
            bool allowsCaravanOrigin = false, bool allowsPatronHome = false, string ownerFactionId = null)
        {
            HexValidation.Text(id, nameof(id)); HexValidation.Text(label, nameof(label));
            if (minimumDistance < 1 || maximumDistance < minimumDistance) throw new ArgumentOutOfRangeException(nameof(minimumDistance));
            if (countryId != null) HexValidation.Text(countryId, nameof(countryId));
            if (ownerFactionId != null) HexValidation.Text(ownerFactionId, nameof(ownerFactionId));
            if (primaryObjective && !attackTarget) throw new ArgumentException("A primary objective must be an attack target: " + id);
            CountryId = countryId;
            Id = id; Label = label; MinimumDistance = minimumDistance; MaximumDistance = maximumDistance; PrimaryObjective = primaryObjective; IsAttackTarget = attackTarget;
            AllowsCaravanOrigin = allowsCaravanOrigin; AllowsPatronHome = allowsPatronHome;
            OwnerFactionId = ownerFactionId;
        }
    }

    public sealed class HexWorldDefinition
    {
        public HexRegionArea Area { get; }
        public int Radius { get; }
        public int GoalRadius { get; }
        public double SecondsPerStep { get; }
        public string ConnectionTerrainId { get; }
        public IReadOnlyList<HexTerrain> Terrains { get; }
        public IReadOnlyList<HexSiteRule> Sites { get; }
        public IReadOnlyList<WorldCountryDefinition> Countries { get; }
        public HexWorldDefinition(int radius, int goalRadius, double secondsPerStep, string connectionTerrainId,
            IReadOnlyList<HexTerrain> terrains, IReadOnlyList<HexSiteRule> sites, IReadOnlyList<WorldCountryDefinition> countries = null)
            : this(HexRegionArea.Hexagon(radius), goalRadius, secondsPerStep, connectionTerrainId, terrains, sites, countries) { }

        public HexWorldDefinition(HexRegionArea area, int goalRadius, double secondsPerStep, string connectionTerrainId,
            IReadOnlyList<HexTerrain> terrains, IReadOnlyList<HexSiteRule> sites, IReadOnlyList<WorldCountryDefinition> countries = null)
        {
            int radius = area.Radius;
            HexValidation.Shape(radius, goalRadius, secondsPerStep);
            HexValidation.Text(connectionTerrainId, nameof(connectionTerrainId));
            if (terrains == null || sites == null) throw new ArgumentNullException(terrains == null ? nameof(terrains) : nameof(sites));
            var terrainCopy = new HexTerrain[terrains.Count]; var ids = new HashSet<string>(StringComparer.Ordinal);
            long weight = 0; bool connection = false;
            for (int i = 0; i < terrainCopy.Length; i++)
            {
                var t = terrains[i] ?? throw new ArgumentException("Null terrain.");
                if (!ids.Add(t.Id)) throw new ArgumentException("Duplicate terrain: " + t.Id);
                HexValidation.Positive(t.MoveCost * secondsPerStep, "terrain step duration");
                weight += t.Weight; connection |= t.Id == connectionTerrainId && t.Passable; terrainCopy[i] = t;
            }
            if (weight == 0 || !connection) throw new ArgumentException("Positive terrain weight and a passable connection terrain are required.");
            var countryCopy = new WorldCountryDefinition[countries?.Count ?? 0];
            var countryIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < countryCopy.Length; i++)
            {
                var country = countries[i] ?? throw new ArgumentException("Null country.");
                if (!countryIds.Add(country.Id)) throw new ArgumentException("Duplicate country: " + country.Id);
                countryCopy[i] = country;
            }
            var siteCopy = new HexSiteRule[sites.Count]; ids.Clear();
            for (int i = 0; i < siteCopy.Length; i++)
            {
                var s = sites[i] ?? throw new ArgumentException("Null site rule.");
                if (s.CountryId != null && !countryIds.Contains(s.CountryId)) throw new ArgumentException("Unknown site country: " + s.CountryId);
                if (!ids.Add(s.Id)) throw new ArgumentException("Duplicate site: " + s.Id);
                if (s.MinimumDistance > (s.IsAttackTarget ? goalRadius : radius)) throw new ArgumentException("Site annulus does not intersect goal radius: " + s.Id);
                siteCopy[i] = s;
            }
            Area = area; Radius = radius; GoalRadius = goalRadius; SecondsPerStep = secondsPerStep; ConnectionTerrainId = connectionTerrainId;
            Countries = Array.AsReadOnly(countryCopy);
            Terrains = Array.AsReadOnly(terrainCopy); Sites = Array.AsReadOnly(siteCopy);
        }
    }

    public readonly struct HexCell
    {
        public HexCoord Cell { get; }
        public HexTerrain Terrain { get; }
        public HexCell(HexCoord cell, HexTerrain terrain) { Cell = cell; Terrain = terrain ?? throw new ArgumentNullException(nameof(terrain)); }
    }
    public readonly struct HexSite
    {
        public string Id { get; }
        public string Label { get; }
        public HexCoord Cell { get; }
        public bool IsPrimary { get; }
        public string CountryId { get; }
        public string OwnerFactionId { get; }
        public bool IsAttackTarget { get; }
        public bool AllowsCaravanOrigin { get; }
        public bool AllowsPatronHome { get; }
        public HexSite(string id, string label, HexCoord cell, bool isPrimary, string countryId = null, bool attackTarget = true,
            bool allowsCaravanOrigin = false, bool allowsPatronHome = false, string ownerFactionId = null)
        {
            if (isPrimary && !attackTarget) throw new ArgumentException("A primary objective must be an attack target: " + id);
            Id = id; Label = label; Cell = cell; IsPrimary = isPrimary; CountryId = countryId; IsAttackTarget = attackTarget;
            AllowsCaravanOrigin = allowsCaravanOrigin; AllowsPatronHome = allowsPatronHome;
            OwnerFactionId = ownerFactionId;
        }
    }
    internal static class HexValidation
    {
        internal static void Text(string value, string name) { if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Nonempty text required.", name); }
        internal static void Positive(double value, string name) { if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0) throw new ArgumentOutOfRangeException(name); }
        internal static void Shape(int radius, int goalRadius, double seconds)
        {
            if (radius < 1 || radius > Math.Sqrt(int.MaxValue / 3d) || 1L + 3L * radius * (radius + 1L) > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(radius));
            if (goalRadius < 1 || goalRadius > radius) throw new ArgumentOutOfRangeException(nameof(goalRadius));
            Positive(seconds, nameof(seconds));
        }
    }
}
