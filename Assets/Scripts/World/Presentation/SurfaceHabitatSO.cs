using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Surface Habitat")]
    public sealed class SurfaceHabitatSO : ScriptableObject
    {
        private enum Habitat { Bank, Grove, Understory, Meadow, Hillside, Landmark, Wildlife, Water }
        [Serializable] private struct Patch
        {
            public Habitat habitat;
            public WorldHarvestSourceSO[] sources;
            [Min(1)] public int per128, minimumUnits, maximumUnits, separation;
        }
        [SerializeField, Min(1)] private int groveSpan = 23;
        [SerializeField, Min(1)] private int groveRadius = 6;
        [SerializeField] private Patch[] patches = Array.Empty<Patch>();

        internal void Populate(GridWorld world, int seed, int start, int width, int datum, int trees, int resources)
        {
            var random = new System.Random(unchecked(seed ^ 0x47524F56));
            var ground = world.Construction.Ground;
            int size = world.Grid.Width;
            var available = new List<CellCoord>(size);
            var grove = new float[size];
            var heights = new int[size];
            var planted = new bool[size];
            var occupied = new bool[size];
            var clearance = new bool[size];
            int last = start + width - 1;
            for (int x = 0; x < size; x++)
            {
                if (!DemoScenarioSO.TrySurface(world, x, datum, out var cell)) continue;
                heights[x] = cell.Y;
                if (x > 0 && x < size - 1 && (x < start || x > last)) available.Add(cell);
            }
            bool HasClearFlatSpan(int centerX, int y, int leftClear, int rightClear)
            {
                if (leftClear <= 0 && rightClear <= 0) return true;
                for (int dx = -leftClear; dx <= rightClear; dx++)
                {
                    int nx = centerX + dx;
                    if (nx <= 0 || nx >= size - 1) return false;
                    if (heights[nx] != y) return false;
                    if (occupied[nx] || clearance[nx]) return false;
                    if (nx >= start && nx <= last) return false;
                }
                return true;
            }
            if (groveSpan < 1 || groveRadius < 1) throw new InvalidOperationException("Invalid grove dimensions.");
            void Cluster(int centre)
            {
                int radius = random.Next(Math.Max(2, groveRadius - 2), groveRadius + 3);
                for (int x = Math.Max(0, centre - radius); x <= Math.Min(size - 1, centre + radius); x++)
                    grove[x] = Math.Max(grove[x], 1f - (float)Math.Abs(x - centre) / (radius + 1));
            }
            for (int x = random.Next(groveSpan); x < size; x += random.Next(Math.Max(1, groveSpan / 2), groveSpan + 1))
                Cluster(x);
            Cluster(random.Next(2) == 0 ? start - random.Next(5, 11) : last + random.Next(5, 11));

            bool TryWaterNextTo(CellCoord bank, out CellCoord water)
            {
                for (int dy = 0; dy >= -2; --dy)
                    for (int dx = -1; dx <= 1; dx += 2)
                    {
                        var candidate = new CellCoord(bank.X + dx, bank.Y + dy);
                        if (ground.IsSwimmingWater(candidate) && !ground.TryReadNode(candidate, out _) &&
                            world.Grid.GetPlacements(candidate).Count == 0)
                        { water = candidate; return true; }
                    }
                water = default;
                return false;
            }

            // Selecting a water habitat also leaves its bank open for the first shore building.
            foreach (var patch in patches)
            {
                if (patch.sources == null || patch.sources.Length == 0 || !patch.sources[0] ||
                    patch.per128 < 1 || patch.minimumUnits < 1 || patch.maximumUnits < patch.minimumUnits || patch.separation < 1)
                    throw new InvalidOperationException($"Invalid surface patch {patch.habitat} in {name}.");
                var group = patch.sources[0].GenerationGroup;
                foreach (var source in patch.sources)
                    if (!source || source.GenerationGroup != group || source.Swims != (patch.habitat == Habitat.Water))
                        throw new InvalidOperationException($"Mixed or missing source in {name} / {patch.habitat}.");
                int percent = group == HarvestGenerationGroup.Tree ? trees : resources;
                int target = (int)(((long)patch.per128 * size * percent + random.Next(12800)) / 12800);
                var placed = new List<int>();
                for (int i = 0; i < target; i++)
                {
                    var source = patch.sources[random.Next(patch.sources.Length)];
                    int leftClear = patch.habitat is Habitat.Water or Habitat.Wildlife or Habitat.Bank || !source.Appearance
                        ? 0 : source.Appearance.GroundLeftClearanceCells;
                    int rightClear = patch.habitat is Habitat.Water or Habitat.Wildlife or Habitat.Bank || !source.Appearance
                        ? 0 : source.Appearance.GroundRightClearanceCells;
                    if (patch.habitat == Habitat.Landmark)
                    {
                        if (leftClear < 1) leftClear = 1;
                        if (rightClear < 1) rightClear = 1;
                    }
                    int best = -1;
                    CellCoord chosen = default;
                    double score = double.NegativeInfinity;
                    for (int j = 0; j < available.Count; j++)
                    {
                        var cell = available[j];
                        int x = cell.X;
                        if (clearance[x] || occupied[x]) continue;
                        if (!HasClearFlatSpan(x, cell.Y, leftClear, rightClear)) continue;
                        bool adjacent = false;
                        foreach (int other in placed)
                            if (Math.Abs(other - x) < patch.separation) { adjacent = true; break; }
                        if (adjacent) continue;
                        int distance = x < start ? start - x : x - last;
                        bool slope = heights[x - 1] != cell.Y || heights[x + 1] != cell.Y;
                        double weight = random.NextDouble();
                        var spawn = cell;
                        switch (patch.habitat)
                        {
                            case Habitat.Water:
                                if (!ground.IsBank(cell) || !TryWaterNextTo(cell, out spawn)) continue;
                                break;
                            case Habitat.Bank:
                                if (!ground.IsBank(cell)) continue;
                                break;
                            case Habitat.Grove:
                                if (distance <= 2 || heights[x - 1] == 0 || heights[x + 1] == 0) continue;
                                if (slope) weight -= .6;
                                weight += grove[x] * 2 + (i < 2 ? 1.5 / (1 + Math.Abs(distance - 7) * .25) : 0);
                                break;
                            case Habitat.Understory:
                                for (int dx = 1; dx <= 3; dx++)
                                    if (x >= dx && planted[x - dx] || x + dx < size && planted[x + dx])
                                    { weight += .85; break; }
                                break;
                            case Habitat.Meadow: weight -= grove[x] * .65; break;
                            case Habitat.Hillside:
                                if (heights[x - 1] == 0 || heights[x + 1] == 0) continue;
                                if (slope) weight += .8;
                                break;
                            case Habitat.Landmark:
                                if (distance < 9 || slope) continue;
                                weight += Math.Min(1, distance / 30f);
                                break;
                            case Habitat.Wildlife:
                                if (distance < 4 || slope) continue;
                                break;
                        }
                        if (weight > score) { best = j; score = weight; chosen = spawn; }
                    }
                    if (best < 0) break;
                    var at = chosen;
                    if (!ground.TryAddNode(at, source.Id, random.Next(patch.minimumUnits, patch.maximumUnits + 1)))
                        throw new InvalidOperationException($"Cannot place {source.name} at {at}.");
                    available.RemoveAt(best);
                    placed.Add(at.X);
                    if (patch.habitat != Habitat.Water && patch.habitat != Habitat.Wildlife)
                    {
                        occupied[at.X] = true;
                        for (int dx = -leftClear; dx <= rightClear; dx++)
                        {
                            int nx = at.X + dx;
                            if (nx > 0 && nx < size - 1) clearance[nx] = true;
                        }
                    }
                    if (patch.habitat == Habitat.Grove) planted[at.X] = true;
                }
            }
        }
    }
}
