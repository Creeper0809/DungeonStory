using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.TerrainGeneration
{
    internal static class ResourceSiteDistribution
    {
        internal static GeneratedResourceSite[] Place(string siteKey, CellData[] cells, int width, int height,
            LocalTerrainProfile profile, TerrainStartFootprint start, CellCoord entrance, CellCoord? pumpSite, Func<int, int> next)
        {
            var sites = new List<GeneratedResourceSite>();
            // Reserve authored sites before sampling so a random patch cannot take a required site.
            foreach (var rule in profile.Resources)
            {
                if (rule.StartingPlacement == StartingResourcePlacement.None ||
                    rule.StartingPlacement == StartingResourcePlacement.CaveEntrance &&
                    profile.Distribution.FrequencyFor(rule) == GenerationFrequency.None) continue;
                var cell = rule.StartingPlacement == StartingResourcePlacement.CaveEntrance
                    ? entrance : pumpSite.Value;
                // The reserved shelf deliberately replaces the random patch's burial depth.
                if (cell.X < rule.EdgeMargin || cell.X >= width - rule.EdgeMargin || cell.Y < rule.MinimumY ||
                    cells[cell.Y * width + cell.X].Area != CellArea.Blocked ||
                    cells[(cell.Y + 1) * width + cell.X].Area == CellArea.Blocked ||
                    !Spaced(cell, rule.MinimumSpacing))
                    throw new ArgumentException("Cannot place required starting resource: " + rule.Key);
                Add(rule, cell, 0);
            }
            foreach (var rule in profile.Resources)
            {
                int count = 0;
                var patches = rule.ExactCount.HasValue ? null : new HashSet<CellCoord>();
                CellCoord Patch(CellCoord cell) => new CellCoord(cell.X / rule.PatchWidth, cell.Y / rule.PatchHeight);
                foreach (var reserved in sites)
                    if (reserved.RuleKey == rule.Key) { patches.Add(Patch(reserved.Cell)); count++; }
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
                var frequency = profile.Distribution?.FrequencyFor(rule) ?? rule.Frequency;
                foreach (var cell in candidates)
                {
                    if (rule.ExactCount.HasValue && count == rule.ExactCount.Value) break;
                    // A patch gets one attempt, including a failed chance or spacing check.
                    if (patches != null && (!patches.Add(Patch(cell)) ||
                        next(100) >= LocalGenerationSettings.Chance(frequency))) continue;
                    if (Spaced(cell, rule.MinimumSpacing)) Add(rule, cell, count++);
                }
                if (rule.ExactCount.HasValue && count != rule.ExactCount.Value)
                    throw new ArgumentException("Insufficient spaced resource sites for rule " + rule.Key + ": requested " + rule.ExactCount.Value + ", placed " + count + ".");
            }
            return sites.ToArray();

            bool Spaced(CellCoord cell, int spacing)
            {
                foreach (var existing in sites)
                    if (Math.Abs((long)existing.Cell.X - cell.X) + Math.Abs((long)existing.Cell.Y - cell.Y) < spacing)
                        return false;
                return true;
            }

            void Add(ResourceSiteGenerationRule rule, CellCoord cell, int index)
            {
                string key = siteKey + "/resource/" + rule.Key.Length.ToString(CultureInfo.InvariantCulture) + ":" +
                    rule.Key + "/" + index.ToString(CultureInfo.InvariantCulture);
                sites.Add(new GeneratedResourceSite(key, rule.DefinitionId, cell, rule.Key));
            }
        }
    }
}
