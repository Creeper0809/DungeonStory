using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.TerrainGeneration
{
    internal static class ResourceSiteDistribution
    {
        internal static GeneratedResourceSite[] Place(string siteKey, CellData[] cells, int width, int height,
            LocalTerrainProfile profile, TerrainStartFootprint start, Func<int, int> next)
        {
            var sites = new List<GeneratedResourceSite>();
            foreach (var rule in profile.Resources)
            {
                var candidates = new List<CellCoord>();
                for (int y = rule.MinimumY; y < profile.Surface - rule.SurfaceClearance; y++)
                for (int x = rule.EdgeMargin; x < width - rule.EdgeMargin; x++)
                    if (rule.AcceptsColumn(x, start) && cells[y * width + x].Area == CellArea.Blocked)
                        candidates.Add(new CellCoord(x, y));
                for (int i = candidates.Count - 1; i > 0; i--)
                { int other = next(i + 1); (candidates[i], candidates[other]) = (candidates[other], candidates[i]); }
                if (rule.PreferExposedCaveFloor)
                {
                    bool Exposed(CellCoord cell) => cell.Y + 2 < height && cells[(cell.Y + 1) * width + cell.X].IsNaturalCavity && cells[(cell.Y + 2) * width + cell.X].IsNaturalCavity;
                    var floors = candidates.FindAll(Exposed);
                    candidates.RemoveAll(Exposed); candidates.InsertRange(0, floors);
                }
                int count = 0;
                var patches = rule.ExactCount.HasValue ? null : new HashSet<CellCoord>();
                var frequency = profile.Distribution?.FrequencyFor(rule) ?? rule.Frequency;
                foreach (var cell in candidates)
                {
                    if (rule.ExactCount.HasValue && count == rule.ExactCount.Value) break;
                    // A patch gets one attempt, including a failed chance or spacing check.
                    if (patches != null && (!patches.Add(new CellCoord(cell.X / rule.PatchWidth, cell.Y / rule.PatchHeight)) ||
                        next(100) >= LocalGenerationSettings.Chance(frequency))) continue;
                    bool spaced = true;
                    foreach (var existing in sites)
                        if (Math.Abs((long)existing.Cell.X - cell.X) + Math.Abs((long)existing.Cell.Y - cell.Y) < rule.MinimumSpacing)
                        { spaced = false; break; }
                    if (!spaced) continue;
                    string key = siteKey + "/resource/" + rule.Key.Length.ToString(CultureInfo.InvariantCulture) + ":" + rule.Key + "/" + count.ToString(CultureInfo.InvariantCulture);
                    sites.Add(new GeneratedResourceSite(key, rule.DefinitionId, cell, rule.Key)); count++;
                }
                if (rule.ExactCount.HasValue && count != rule.ExactCount.Value)
                    throw new ArgumentException("Insufficient spaced resource sites for rule " + rule.Key + ": requested " + rule.ExactCount.Value + ", placed " + count + ".");
            }
            return sites.ToArray();
        }
    }
}
