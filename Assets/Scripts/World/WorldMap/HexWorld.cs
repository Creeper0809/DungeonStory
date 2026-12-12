using System;
using System.Collections.Generic;

namespace DungeonStory.World.WorldMap
{
    public sealed class HexWorld
    {
        private readonly HexCell[] cells;
        private readonly HexSite[] sites;
        private readonly HexTerrain[] terrains;
        private readonly HexSiteRule[] rules;
        private readonly WorldCountryDefinition[] countries;
        private readonly Dictionary<string, WorldCountryDefinition> countryById;
        private readonly Dictionary<HexCoord, int> cellIndices;
        private readonly Dictionary<string, int> siteIndices;
        public HexRegionArea Area { get; }
        public int Radius { get; }
        public int GoalRadius { get; }
        public int Seed { get; }
        public double SecondsPerStep { get; }
        public HexCoord Home { get; }
        public IReadOnlyList<HexCell> Cells { get; }
        public IReadOnlyList<HexSite> Sites { get; }
        public IReadOnlyList<WorldCountryDefinition> Countries { get; }

        private HexWorld(HexRegionArea area, int goalRadius, int seed, double seconds, HexTerrain[] terrainValues,
            HexCell[] cellValues, HexSite[] siteValues, HexSiteRule[] siteRules, WorldCountryDefinition[] countryValues, HexCoord home)
        {
            Area = area; Radius = area.Radius; GoalRadius = goalRadius; Seed = seed; SecondsPerStep = seconds; Home = home;
            countries = countryValues;
            countryById = new Dictionary<string, WorldCountryDefinition>(StringComparer.Ordinal);
            foreach (var country in countries) countryById.Add(country.Id, country);
            Countries = Array.AsReadOnly(countries);
            terrains = terrainValues; cells = cellValues; sites = siteValues; rules = siteRules;
            cellIndices = IndexCells(cells); siteIndices = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < sites.Length; i++)
            {
                siteIndices.Add(sites[i].Id, i);
            }
            Cells = Array.AsReadOnly(cells); Sites = Array.AsReadOnly(sites);
        }

        public static HexWorld Generate(HexWorldDefinition definition, int seed)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            var countryValues = new WorldCountryDefinition[definition.Countries.Count];
            for (int i = 0; i < countryValues.Length; i++) countryValues[i] = definition.Countries[i];
            var coords = definition.Area.Coordinates();
            var random = new SeededRandom(seed);
            var terrainValues = new HexTerrain[definition.Terrains.Count];
            long totalWeight = 0; HexTerrain connection = null;
            for (int i = 0; i < terrainValues.Length; i++)
            {
                terrainValues[i] = definition.Terrains[i]; totalWeight += terrainValues[i].Weight;
                if (terrainValues[i].Id == definition.ConnectionTerrainId) connection = terrainValues[i];
            }
            var values = new HexCell[coords.Length];
            for (int i = 0; i < coords.Length; i++)
            {
                long choice = random.Below(totalWeight);
                foreach (var terrain in terrainValues)
                {
                    choice -= terrain.Weight;
                    if (choice < 0) { values[i] = new HexCell(coords[i], terrain); break; }
                }
            }
            var ruleValues = new HexSiteRule[definition.Sites.Count];
            var candidates = new int[ruleValues.Length][];
            var shuffled = new int[coords.Length];
            for (int i = 0; i < shuffled.Length; i++) shuffled[i] = i;
            for (int i = shuffled.Length - 1; i > 0; i--)
            {
                int j = (int)random.Below(i + 1L); int value = shuffled[i]; shuffled[i] = shuffled[j]; shuffled[j] = value;
            }
            var home = new HexCoord(0, 0);
            for (int i = 0; i < ruleValues.Length; i++)
            {
                var rule = definition.Sites[i]; ruleValues[i] = rule; var eligible = new List<int>();
                foreach (int index in shuffled)
                {
                    int distance = home.DistanceTo(coords[index]);
                    if (distance >= rule.MinimumDistance && distance <= rule.MaximumDistance && distance <= (rule.IsAttackTarget ? definition.GoalRadius : definition.Radius)) eligible.Add(index);
                }
                candidates[i] = eligible.ToArray();
            }
            // Augmenting paths find a complete assignment whenever one exists, including overlapping annuli.
            var owners = new int[coords.Length]; var assigned = new int[ruleValues.Length];
            for (int i = 0; i < owners.Length; i++) owners[i] = -1;
            for (int i = 0; i < ruleValues.Length; i++)
                if (!Assign(i, candidates, owners, assigned, new bool[coords.Length]))
                    throw new ArgumentException("Site annuli cannot accommodate distinct required sites: " + ruleValues[i].Id, nameof(definition));
            var siteValues = new HexSite[ruleValues.Length];
            for (int i = 0; i < siteValues.Length; i++)
                siteValues[i] = new HexSite(ruleValues[i].Id, ruleValues[i].Label, coords[assigned[i]], ruleValues[i].PrimaryObjective, ruleValues[i].CountryId, ruleValues[i].IsAttackTarget,
                    ruleValues[i].AllowsCaravanOrigin, ruleValues[i].AllowsPatronHome, ruleValues[i].OwnerFactionId);
            var indices = IndexCells(values);
            int homeIndex = indices[home];
            if (!values[homeIndex].Terrain.Passable) values[homeIndex] = new HexCell(home, connection);
            foreach (var site in siteValues)
            {
                // Lexicographic objective: fewest blocked cells converted, then shortest corridor.
                if (!Search(values, indices, home, site.Cell, true, out var corridor)) throw new InvalidOperationException("Region geometry is disconnected.");
                foreach (var coord in corridor)
                {
                    int index = indices[coord];
                    if (!values[index].Terrain.Passable) values[index] = new HexCell(coord, connection);
                }
            }
            return new HexWorld(definition.Area, definition.GoalRadius, seed, definition.SecondsPerStep,
                terrainValues, values, siteValues, ruleValues, countryValues, home);
        }

        public bool CanSettleAt(HexCoord home, out string reason)
        {
            if (!cellIndices.TryGetValue(home, out int index)) { reason = "Settlement is outside the region."; return false; }
            if (!cells[index].Terrain.Passable) { reason = "Settlement terrain is impassable."; return false; }
            for (int i = 0; i < sites.Length; i++)
            {
                if (sites[i].Cell == home) { reason = "Settlement cell is occupied by site: " + sites[i].Id; return false; }
                int distance = home.DistanceTo(sites[i].Cell);
                if (distance < rules[i].MinimumDistance || distance > rules[i].MaximumDistance ||
                    distance > (rules[i].IsAttackTarget ? GoalRadius : Radius))
                { reason = "Settlement violates site distance: " + sites[i].Id; return false; }
            }
            var reachable = Reachable(cells, cellIndices, home);
            foreach (var site in sites)
                if (!reachable[cellIndices[site.Cell]]) { reason = "Settlement cannot reach site: " + site.Id; return false; }
            reason = null;
            return true;
        }

        public bool TryWithHome(HexCoord home, out HexWorld settled, out string reason)
        {
            settled = null;
            if (!CanSettleAt(home, out reason)) return false;
            settled = new HexWorld(Area, GoalRadius, Seed, SecondsPerStep,
                terrains, cells, sites, rules, countries, home);
            return true;
        }

        public bool TryGetCountry(string id, out WorldCountryDefinition value)
        {
            value = null;
            return id != null && countryById.TryGetValue(id, out value);
        }
        public bool TryGetCell(HexCoord cell, out HexCell value)
        {
            if (cellIndices.TryGetValue(cell, out int index)) { value = cells[index]; return true; }
            value = default; return false;
        }
        public bool TryGetSite(string id, out HexSite value)
        {
            if (id != null && siteIndices.TryGetValue(id, out int index)) { value = sites[index]; return true; }
            value = default; return false;
        }
        public bool TryFindPath(HexCoord from, HexCoord to, out IReadOnlyList<HexCoord> path)
        {
            if (Search(cells, cellIndices, from, to, false, out var result)) { path = Array.AsReadOnly(result); return true; }
            path = Array.AsReadOnly(Array.Empty<HexCoord>()); return false;
        }
        public double StepSeconds(HexCoord from, HexCoord to)
        {
            if (from.DistanceTo(to) != 1 || !TryGetCell(from, out var source) || !source.Terrain.Passable ||
                !TryGetCell(to, out var target) || !target.Terrain.Passable)
                throw new ArgumentException("A travel step requires adjacent passable cells inside the region.");
            return SecondsPerStep * target.Terrain.MoveCost;
        }

        public HexWorldCheckpoint Capture()
        {
            var result = new HexWorldCheckpoint { HomeQ = Home.Q, HomeR = Home.R, Radius = Radius, GoalRadius = GoalRadius, Seed = Seed, SecondsPerStep = SecondsPerStep,
                HalfColumns = Area.HalfColumns, HalfRows = Area.HalfRows,
                Countries = new WorldCountryRow[countries.Length], Terrains = new HexTerrainRow[terrains.Length], Cells = new HexCellRow[cells.Length], Sites = new HexSiteRow[sites.Length] };
            for (int i = 0; i < countries.Length; i++)
            {
                var c = countries[i]; result.Countries[i] = new WorldCountryRow { Id = c.Id, Label = c.Label, FactionId = c.FactionId, TintRGB = c.TintRGB };
            }
            for (int i = 0; i < terrains.Length; i++)
            {
                var t = terrains[i]; result.Terrains[i] = new HexTerrainRow { Id = t.Id, Label = t.Label, Weight = t.Weight,
                    MoveCost = t.MoveCost, Passable = t.Passable, TintRGB = t.TintRGB };
            }
            for (int i = 0; i < cells.Length; i++) result.Cells[i] = new HexCellRow { Q = cells[i].Cell.Q, R = cells[i].Cell.R, TerrainId = cells[i].Terrain.Id };
            for (int i = 0; i < sites.Length; i++) result.Sites[i] = new HexSiteRow { Id = sites[i].Id, Label = sites[i].Label,
                CountryId = sites[i].CountryId, OwnerFactionId = sites[i].OwnerFactionId, Q = sites[i].Cell.Q, R = sites[i].Cell.R, IsPrimary = sites[i].IsPrimary,
                IsAttackTarget = rules[i].IsAttackTarget, AllowsCaravanOrigin = rules[i].AllowsCaravanOrigin, AllowsPatronHome = rules[i].AllowsPatronHome,
                MinimumDistance = rules[i].MinimumDistance, MaximumDistance = rules[i].MaximumDistance };
            return result;
        }

        public static HexWorld Restore(HexWorldCheckpoint checkpoint)
        {
            if (checkpoint == null) throw new ArgumentNullException(nameof(checkpoint));
            if (checkpoint.Version != 4) throw new ArgumentException("Unsupported hex region checkpoint version.");
            HexValidation.Shape(checkpoint.Radius, checkpoint.GoalRadius, checkpoint.SecondsPerStep);
            var area = checkpoint.HalfColumns == 0 && checkpoint.HalfRows == 0
                ? HexRegionArea.Hexagon(checkpoint.Radius)
                : HexRegionArea.Rectangle(checkpoint.HalfColumns, checkpoint.HalfRows);
            if (area.Radius != checkpoint.Radius) throw new ArgumentException("Saved region dimensions disagree with its radius.");
            if (checkpoint.Terrains == null || checkpoint.Cells == null || checkpoint.Sites == null) throw new ArgumentException("Missing region rows.");
            var countryValues = new WorldCountryDefinition[checkpoint.Countries?.Length ?? 0];
            var countryIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < countryValues.Length; i++)
            {
                var row = checkpoint.Countries[i] ?? throw new ArgumentException("Null saved country.");
                var country = new WorldCountryDefinition(row.Id, row.Label, row.FactionId, row.TintRGB);
                if (!countryIds.Add(country.Id)) throw new ArgumentException("Duplicate saved country: " + country.Id);
                countryValues[i] = country;
            }
            var terrainValues = new HexTerrain[checkpoint.Terrains.Length];
            var byId = new Dictionary<string, HexTerrain>(StringComparer.Ordinal);
            for (int i = 0; i < terrainValues.Length; i++)
            {
                var row = checkpoint.Terrains[i] ?? throw new ArgumentException("Null terrain row.");
                var t = new HexTerrain(row.Id, row.Label, row.Weight, row.MoveCost, row.Passable, row.TintRGB);
                HexValidation.Positive(t.MoveCost * checkpoint.SecondsPerStep, "terrain step duration");
                if (byId.ContainsKey(t.Id)) throw new ArgumentException("Duplicate saved terrain: " + t.Id);
                byId.Add(t.Id, t); terrainValues[i] = t;
            }
            long expected = area.CellCount;
            if (checkpoint.Cells.LongLength != expected) throw new ArgumentException("Incomplete region cells.");
            var values = new HexCell[checkpoint.Cells.Length]; var occupied = new HashSet<HexCoord>();
            var home = new HexCoord(checkpoint.HomeQ, checkpoint.HomeR);
            for (int i = 0; i < values.Length; i++)
            {
                var row = checkpoint.Cells[i] ?? throw new ArgumentException("Null cell row."); var coord = new HexCoord(row.Q, row.R);
                if (!area.Contains(coord) || !occupied.Add(coord)) throw new ArgumentException("Duplicate or out-of-region cell.");
                if (row.TerrainId == null || !byId.TryGetValue(row.TerrainId, out var terrain)) throw new ArgumentException("Unknown saved terrain: " + row.TerrainId);
                values[i] = new HexCell(coord, terrain);
            }
            var indices = IndexCells(values);
            if (!indices.TryGetValue(home, out int homeIndex) || !values[homeIndex].Terrain.Passable) throw new ArgumentException("Home must be passable.");
            var siteValues = new HexSite[checkpoint.Sites.Length]; var ruleValues = new HexSiteRule[siteValues.Length];
            var ids = new HashSet<string>(StringComparer.Ordinal); occupied.Clear();
            var reachable = Reachable(values, indices, home);
            for (int i = 0; i < siteValues.Length; i++)
            {
                var row = checkpoint.Sites[i] ?? throw new ArgumentException("Null site row.");
                string countryId = string.IsNullOrEmpty(row.CountryId) ? null : row.CountryId;
                string ownerFactionId = string.IsNullOrEmpty(row.OwnerFactionId) ? null : row.OwnerFactionId;
                var rule = new HexSiteRule(row.Id, row.Label, row.MinimumDistance, row.MaximumDistance, row.IsPrimary, row.IsAttackTarget, countryId,
                    row.AllowsCaravanOrigin, row.AllowsPatronHome, ownerFactionId);
                if (rule.CountryId != null && !countryIds.Contains(rule.CountryId)) throw new ArgumentException("Unknown saved site country: " + rule.CountryId);
                var coord = new HexCoord(row.Q, row.R);
                if (!area.Contains(coord)) throw new ArgumentException("Site outside region: " + row.Id);
                int distance = home.DistanceTo(coord);
                if (!ids.Add(row.Id) || !occupied.Add(coord) || distance < rule.MinimumDistance || distance > rule.MaximumDistance ||
                    distance > (rule.IsAttackTarget ? checkpoint.GoalRadius : checkpoint.Radius) || !indices.TryGetValue(coord, out int index) || !reachable[index])
                    throw new ArgumentException("Invalid, duplicate or unreachable required site: " + row.Id);
                ruleValues[i] = rule; siteValues[i] = new HexSite(row.Id, row.Label, coord, row.IsPrimary, countryId, rule.IsAttackTarget,
                    rule.AllowsCaravanOrigin, rule.AllowsPatronHome, rule.OwnerFactionId);
            }
            return new HexWorld(area, checkpoint.GoalRadius, checkpoint.Seed, checkpoint.SecondsPerStep,
                terrainValues, values, siteValues, ruleValues, countryValues, home);
        }

        private static Dictionary<HexCoord, int> IndexCells(HexCell[] values)
        {
            var result = new Dictionary<HexCoord, int>(values.Length);
            for (int i = 0; i < values.Length; i++) result.Add(values[i].Cell, i);
            return result;
        }
        private static bool Assign(int site, int[][] candidates, int[] owners, int[] assigned, bool[] visited)
        {
            foreach (int cell in candidates[site])
            {
                if (visited[cell]) continue; visited[cell] = true;
                if (owners[cell] < 0 || Assign(owners[cell], candidates, owners, assigned, visited))
                { owners[cell] = site; assigned[site] = cell; return true; }
            }
            return false;
        }
        private static bool[] Reachable(HexCell[] values, Dictionary<HexCoord, int> indices, HexCoord home)
        {
            var result = new bool[values.Length]; var queue = new Queue<int>(); int start = indices[home]; result[start] = true; queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                for (int d = 0; d < 6; d++)
                    if (indices.TryGetValue(values[index].Cell.Neighbor(d), out int next) && !result[next] && values[next].Terrain.Passable)
                    { result[next] = true; queue.Enqueue(next); }
            }
            return result;
        }
        private static bool Search(HexCell[] values, Dictionary<HexCoord, int> indices, HexCoord from, HexCoord to, bool corridor, out HexCoord[] path)
        {
            path = null;
            if (!indices.TryGetValue(from, out int start) || !indices.TryGetValue(to, out int goal) ||
                (!corridor && (!values[start].Terrain.Passable || !values[goal].Terrain.Passable))) return false;
            var costs = new double[values.Length]; var previous = new int[values.Length];
            for (int i = 0; i < costs.Length; i++) { costs[i] = double.PositiveInfinity; previous[i] = -1; }
            var frontier = new SortedSet<SearchEntry>(SearchEntryComparer.Instance);
            costs[start] = 0; frontier.Add(new SearchEntry(0, start));
            while (frontier.Count > 0)
            {
                var entry = frontier.Min; frontier.Remove(entry);
                if (entry.Cost != costs[entry.Index]) continue;
                if (entry.Index == goal)
                {
                    var result = new List<HexCoord>();
                    for (int index = goal; index >= 0; index = previous[index]) result.Add(values[index].Cell);
                    result.Reverse(); path = result.ToArray(); return true;
                }
                for (int d = 0; d < 6; d++)
                {
                    if (!indices.TryGetValue(values[entry.Index].Cell.Neighbor(d), out int next)) continue;
                    var terrain = values[next].Terrain;
                    if (!corridor && !terrain.Passable) continue;
                    double step = corridor ? 1d + (terrain.Passable ? 0d : values.Length + 1d) : terrain.MoveCost;
                    double cost = entry.Cost + step;
                    if (cost >= costs[next]) continue;
                    costs[next] = cost; previous[next] = entry.Index; frontier.Add(new SearchEntry(cost, next));
                }
            }
            return false;
        }
        private readonly struct SearchEntry
        {
            internal readonly double Cost;
            internal readonly int Index;
            internal SearchEntry(double cost, int index) { Cost = cost; Index = index; }
        }
        private sealed class SearchEntryComparer : IComparer<SearchEntry>
        {
            internal static readonly SearchEntryComparer Instance = new SearchEntryComparer();
            public int Compare(SearchEntry a, SearchEntry b) { int cost = a.Cost.CompareTo(b.Cost); return cost != 0 ? cost : a.Index.CompareTo(b.Index); }
        }
        private sealed class SeededRandom
        {
            private uint state;
            internal SeededRandom(int seed) { state = unchecked((uint)seed) ^ 0x9e3779b9u; if (state == 0) state = 1; }
            private uint Next() { uint x = state; x ^= x << 13; x ^= x >> 17; x ^= x << 5; state = x; return x; }
            internal long Below(long exclusive)
            {
                // Two fixed draws also support summed weights larger than Int32.MaxValue.
                ulong bits = ((ulong)Next() << 32) | Next(); return (long)(bits % (ulong)exclusive);
            }
        }
    }
}
