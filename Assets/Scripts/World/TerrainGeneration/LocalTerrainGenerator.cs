using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.TerrainGeneration
{
    public readonly struct TerrainStartFootprint
    {
        public int X { get; }
        public int Y { get; }
        public int Width { get; }
        public int Height { get; }
        public CellArea Area { get; }
        public bool CenterHorizontally { get; }
        public int DryLandMargin { get; }
        public TerrainStartFootprint(int x, int y, int width, int height, CellArea area = CellArea.Interior, bool centerHorizontally = false, int dryLandMargin = 0)
        {
            if (area != CellArea.Interior && area != CellArea.Exterior) throw new ArgumentException("Start area must be traversable.");
            if (dryLandMargin < 0) throw new ArgumentOutOfRangeException(nameof(dryLandMargin));
            X = x; Y = y; Width = width; Height = height; Area = area; CenterHorizontally = centerHorizontally; DryLandMargin = dryLandMargin;
        }
    }

    public sealed class LocalTerrainProfile
    {
        public int Surface { get; }
        public int Relief { get; }
        public int LakeWidth { get; }
        public int LakeHeight { get; }
        public int CapacityPerCell { get; }
        public int LakeCount { get; }
        public int SurfaceLakeCount { get; }
        public IReadOnlyList<ResourceSiteGenerationRule> Resources { get; }
        public LocalCaveProfile Caves { get; }
        public bool GuaranteeStartingLandmarks { get; }
        public LocalGenerationSettings Distribution { get; }
        public LocalTerrainProfile(int surface, int relief, int lakeWidth, int lakeHeight, int capacityPerCell,
            IReadOnlyList<ResourceSiteGenerationRule> resources, int lakeCount = 1,
            int surfaceLakeCount = 0, LocalCaveProfile caves = null, LocalGenerationSettings distribution = null,
            bool guaranteeStartingLandmarks = false)
        {
            if (surface < 5 || relief < 0 || lakeWidth < 2 || lakeHeight < 1 || capacityPerCell < 1 ||
                lakeCount < 0 || surfaceLakeCount < 0 || resources == null || guaranteeStartingLandmarks && distribution == null)
                throw new ArgumentException("Invalid local terrain profile.");
            Surface = surface; Relief = relief; LakeWidth = lakeWidth; LakeHeight = lakeHeight;
            CapacityPerCell = capacityPerCell;
            LakeCount = lakeCount;
            SurfaceLakeCount = surfaceLakeCount;
            Caves = caves; Distribution=distribution;
            GuaranteeStartingLandmarks = guaranteeStartingLandmarks;
            var copy = new ResourceSiteGenerationRule[resources.Count];
            var keys = new Dictionary<string, ResourceSiteGenerationRule>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            {
                var rule = resources[i];
                if (rule == null || !keys.TryAdd(rule.Key, rule)) throw new ArgumentException("Missing or duplicate resource generation rule.");
                if (rule.StartingPlacement != StartingResourcePlacement.None && !guaranteeStartingLandmarks)
                    throw new ArgumentException("Starting resource needs the starting landmarks profile: " + rule.Key);
                copy[i] = rule;
            }
            if (distribution != null) foreach (var value in distribution.ResourceFrequencies)
                if (!keys.TryGetValue(value.Key, out var rule) || rule.ExactCount.HasValue)
                    throw new ArgumentException("Resource frequency must reference a frequency rule: " + value.Key);
            Resources = Array.AsReadOnly(copy);
        }
    }

    public readonly struct GeneratedLakeCell
    {
        public CellCoord Cell { get; }
        public int Units { get; }
        public GeneratedLakeCell(CellCoord cell, int units) { Cell = cell; Units = units; }
    }

    public readonly struct GeneratedResourceSite
    {
        public string InstanceKey { get; }
        public string DefinitionKey { get; }
        public CellCoord Cell { get; }
        public string RuleKey { get; }
        public GeneratedResourceSite(string instanceKey, string definitionKey, CellCoord cell, string ruleKey)
        { InstanceKey = instanceKey; DefinitionKey = definitionKey; Cell = cell; RuleKey = ruleKey; }
    }

    public sealed class LocalTerrainResult
    {
        private readonly CellData[] cells;
        public int Width { get; }
        public int Height { get; }
        public CellCoord StartOffset { get; }
        public IReadOnlyList<GeneratedLakeCell> Lakes { get; }
        public IReadOnlyList<GeneratedResourceSite> Sites { get; }
        internal LocalTerrainResult(int width, int height, CellData[] cells, CellCoord offset,
            List<GeneratedLakeCell> lakes, GeneratedResourceSite[] sites)
        {
            Width = width; Height = height; this.cells = (CellData[])cells.Clone(); StartOffset = offset;
            Lakes = Array.AsReadOnly(lakes.ToArray()); Sites = Array.AsReadOnly((GeneratedResourceSite[])sites.Clone());
        }
        public CellData[] CopyCells() => (CellData[])cells.Clone();
    }

    public static class LocalTerrainGenerator
    {
        public static LocalTerrainResult Generate(int seed, string siteKey, int width, int height,
            LocalTerrainProfile profile, TerrainStartFootprint start)
        {
            if (profile == null || string.IsNullOrWhiteSpace(siteKey)) throw new ArgumentException("Missing terrain profile/site key.");
            if (start.X < 0 || start.Y < 0 || start.Width < 1 || start.Height < 1 || (long)start.X + start.Width > width ||
                (long)profile.Surface + Math.Max(profile.Relief, start.Height) > height ||
                profile.LakeCount > 0 && profile.LakeHeight + 3 >= profile.Surface ||
                profile.SurfaceLakeCount > 0 && profile.LakeHeight >= profile.Surface)
                throw new ArgumentException($"Terrain seed {seed}, site {siteKey}: insufficient space for start, lake and relief.");
            uint state = unchecked((uint)seed) ^ 2166136261u;
            foreach (char c in siteKey) state = unchecked((state ^ c) * 16777619u);
            int Next(int count) { state = unchecked(state * 1664525u + 1013904223u); return (int)(state % (uint)count); }
            // Small modulus draws on the LCG alternate parity. Use high bits for
            // independent orientation and distance choices in the starting area.
            int Position(int count) => (int)((long)Next(1 << 24) * count >> 24);
            int surface = profile.Surface;
            var offset = new CellCoord(start.CenterHorizontally ? (width - start.Width) / 2 - start.X : 0, surface - start.Y);
            start = new TerrainStartFootprint(start.X + offset.X, start.Y, start.Width, start.Height, start.Area, dryLandMargin: start.DryLandMargin);
            long landLeft = (long)start.X - start.DryLandMargin, landRight = (long)start.X + start.Width + start.DryLandMargin;
            CellCoord? pumpSite = null;
            foreach (var rule in profile.Resources)
            {
                if (rule.StartingPlacement != StartingResourcePlacement.NearSettlement) continue;
                // The source is under the leftmost column of its three-column shelf.
                // Include the existing dry border when reserving the required support.
                bool right = Position(2) == 1;
                int gap = Position(3);
                int x = right ? start.X + start.Width + gap : start.X - gap - 3;
                if (x < 0 || x + 3 > width) throw new ArgumentException("Insufficient room for the starting resource shelf.");
                pumpSite = new CellCoord(x, surface - 1);
                landLeft = Math.Min(landLeft, x + 1);
                landRight = Math.Max(landRight, x + 2);
                break;
            }
            if (landLeft < 0 || landRight > width)
                throw new ArgumentException($"Terrain seed {seed}, site {siteKey}: map width {width} cannot fit the starting footprint and dry-land margin {start.DryLandMargin}.");
            var protectedStart = new TerrainStartFootprint((int)landLeft, start.Y, (int)(landRight - landLeft), start.Height, start.Area);
            var cells = new CellData[checked(width * height)];
            int top = surface, target = surface, nextRiseOrFall = 0;
            bool uphill = true;
            var tops = new int[width];
            int startRight = start.X + start.Width;
            long springRight = landRight - 1;
            for (int x = 0; x < width; x++)
            {
                if (x >= landLeft - 1 && x <= springRight + 1)
                { top = surface; target = surface; uphill = true; nextRiseOrFall = 0; }
                // Keep a slope heading until its hill/valley target is reached. Independent +/-/0
                // steps spent too many columns clamped against the dry baseline or on one plateau.
                else if (profile.Relief > 0 && x >= nextRiseOrFall)
                {
                    if (top == target)
                    {
                        int lowerBand = (profile.Relief + 1) / 2;
                        target = uphill
                            ? surface + lowerBand + Next(profile.Relief - lowerBand + 1)
                            : surface + Next(lowerBand);
                        uphill = !uphill;
                    }
                    top += Math.Sign(target - top);
                    // Two-to-four-cell treads, with a little more room at a crest or valley.
                    nextRiseOrFall = x + 2 + Next(3) + (top == target ? 1 + Next(2) : 0);
                }
                tops[x] = top;
                for (int y = 0; y < height; y++) cells[y * width + x] = new CellData(TerrainKind.Ground, y < top ? CellArea.Blocked : CellArea.Exterior, isNaturalTerrain: y < top);
            }
            // Join both approaches to the protected starting platform with walkable one-cell steps.
            for (int x = (int)landLeft - 2; x >= 0; x--)
            {
                tops[x] = Math.Min(tops[x], tops[x + 1] + 1);
                for (int y = tops[x]; y < height; y++) cells[y * width + x] = new CellData(TerrainKind.Ground, CellArea.Exterior);
            }
            for (int y = surface; y < surface + start.Height; y++)
            for (int x = start.X; x < start.X + start.Width; x++) cells[y * width + x] = new CellData(TerrainKind.Ground, start.Area);
            void Shuffle<T>(List<T> values)
            {
                for (int i = values.Count - 1; i > 0; i--) { int other = Next(i + 1); var value = values[i]; values[i] = values[other]; values[other] = value; }
            }
            var lakes = new List<GeneratedLakeCell>();
            CellCoord entrance = default;
            if (profile.Distribution != null)
            {
                var layout = profile.GuaranteeStartingLandmarks
                    ? StartingLandmarkLayout.Choose(width, profile, start, protectedStart, Position) : default;
                NaturalLakeDistribution.CarveSurface(cells, width, height, tops, profile, protectedStart,
                    layout, lakes, profile.GuaranteeStartingLandmarks ? Position : Next);
                if (profile.GuaranteeStartingLandmarks)
                    entrance = StartingCave.Carve(cells, width, height, tops, profile, protectedStart, layout, Position);
                NaturalLakeDistribution.CarveUnderground(cells, width, tops, profile, lakes, Next);
            }
            else
            {
            // Reserve the shore approaches as well as the water. Relief bounds how many
            // one-cell steps can be needed to join the banks back to unchanged dry land.
            long surfaceLakeSpan = (long)profile.LakeWidth + 2 * (profile.Relief + 1L);
            long surfaceRegion = width - 1L - surfaceLakeSpan * profile.SurfaceLakeCount;
            if (profile.SurfaceLakeCount > 0 && surfaceRegion < springRight + 3)
                throw new ArgumentException($"Terrain seed {seed}: insufficient separate space for {profile.SurfaceLakeCount} surface lakes and their shores.");
            int undergroundRight = profile.SurfaceLakeCount == 0 ? width : (int)surfaceRegion;
            var lakeColumns = new List<int>();
            for (int x = (int)springRight + 3; x + profile.LakeWidth < undergroundRight; x += profile.LakeWidth + 2) lakeColumns.Add(x);
            if (lakeColumns.Count < profile.LakeCount)
                throw new ArgumentException($"Terrain seed {seed}: insufficient separated lake sites for requested underground count {profile.LakeCount} and surface count {profile.SurfaceLakeCount}.");
            Shuffle(lakeColumns);

            for (int lake = 0; lake < profile.LakeCount; lake++)
            {
                int lakeX = lakeColumns[lake], cover = surface;
                for (int x = lakeX - 1; x <= lakeX + profile.LakeWidth; x++) cover = Math.Min(cover, tops[x]);
                int lakeY = 1 + Next(cover - profile.LakeHeight - 2);
                if (profile.Caves != null)
                {
                    // Rounded reservoir floor with a vaulted dry chamber; the waterline stays level.
                    for (int x = lakeX; x < lakeX + profile.LakeWidth; x++)
                    {
                        int edge = Math.Min(x - lakeX + 1, lakeX + profile.LakeWidth - x);
                        int depth = Math.Min(profile.LakeHeight, edge);
                        int roof = Math.Min(cover - 1, lakeY + profile.LakeHeight + 1 + Math.Min(2, edge - 1));
                        for (int y = lakeY + profile.LakeHeight - depth; y < roof; y++)
                        {
                            cells[y * width + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
                            if (y < lakeY + profile.LakeHeight) lakes.Add(new GeneratedLakeCell(new CellCoord(x, y), profile.CapacityPerCell));
                        }
                    }
                    continue;
                }
                for (int y = lakeY; y < lakeY + profile.LakeHeight + 1; y++)
                for (int x = lakeX; x < lakeX + profile.LakeWidth; x++)
                {
                    cells[y * width + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
                    if (y < lakeY + profile.LakeHeight) lakes.Add(new GeneratedLakeCell(new CellCoord(x, y), profile.CapacityPerCell));
                }
            }
            for (int lake = 0; lake < profile.SurfaceLakeCount; lake++)
            {
                // Dry shores and the bowl occupy a separate region from underground lakes.
                int regionLeft = (int)(surfaceRegion + surfaceLakeSpan * lake);
                int lakeX = regionLeft + profile.Relief + 1;
                int waterline = tops[lakeX - 1];
                for (int x = lakeX; x <= lakeX + profile.LakeWidth; x++)
                    waterline = Math.Min(waterline, tops[x]);
                for (int x = regionLeft; x < regionLeft + surfaceLakeSpan; x++)
                {
                    bool wet = x >= lakeX && x < lakeX + profile.LakeWidth;
                    int depth = wet ? Math.Min(profile.LakeHeight, Math.Min(x - lakeX + 1, lakeX + profile.LakeWidth - x)) : 0;
                    int shoreDistance = x < lakeX ? lakeX - 1 - x : x - lakeX - profile.LakeWidth;
                    int bottom = wet ? waterline - depth : Math.Min(tops[x], waterline + shoreDistance);
                    tops[x] = bottom;
                    for (int y = bottom; y < height; y++)
                    {
                        cells[y * width + x] = new CellData(TerrainKind.Ground, CellArea.Exterior);
                        if (wet && y < waterline) lakes.Add(new GeneratedLakeCell(new CellCoord(x, y), profile.CapacityPerCell));
                    }
                }
            }
            }
            var caves=profile.Caves;
            if(caves!=null && profile.Distribution!=null)
            {
                int count=0;
                for(int x=1;x+caves.ChamberWidth+2<width;x+=caves.ChamberWidth+2)
                    if(Next(100)<LocalGenerationSettings.Chance(profile.Distribution.CaveFrequency))count++;
                caves=count==0?null:new LocalCaveProfile(count,caves.ChamberWidth,caves.PassageHeight,caves.SurfaceCover);
            }
            if(caves!=null) NaturalCaveCarver.Carve(cells,width,height,tops,caves,protectedStart,surface,lakes,Next,profile.Distribution!=null);
            var sites = ResourceSiteDistribution.Place(siteKey, cells, width, height, profile, start, entrance, pumpSite, Next);
            return new LocalTerrainResult(width, height, cells, offset, lakes, sites);
        }
    }
}
