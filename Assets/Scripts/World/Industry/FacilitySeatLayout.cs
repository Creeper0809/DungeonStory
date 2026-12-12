using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    // Logical service destinations are independent of the furniture's visual height.
    internal sealed class FacilitySeatLayout
    {
        private readonly CellCoord[][] cells = new CellCoord[4][];
        private readonly float[][] offsets = new float[4][];

        internal FacilitySeatLayout(string id, FacilityNetworkLayout network, int count,
            IReadOnlyList<CellCoord> authored)
        {
            if (authored != null && authored.Count != count)
                throw new ArgumentException("Seat cell count must match the seat count: " + id);
            if (authored != null)
                for (int i = 0; i < authored.Count; i++)
                    if (!Contains(network.ShapeAt(0), authored[i]))
                        throw new ArgumentException("Seat cell outside facility footprint: " + id);

            for (int rotation = 0; rotation < cells.Length; rotation++)
            {
                cells[rotation] = new CellCoord[count];
                offsets[rotation] = new float[count];
                if (count == 0) continue;
                if (authored == null)
                {
                    var contour = LowerContour(network.ShapeAt(rotation));
                    for (int slot = 0; slot < count; slot++)
                    {
                        double position = (slot + .5) * contour.Count / count;
                        int rank = Math.Min(contour.Count - 1, (int)position);
                        cells[rotation][slot] = contour[rank];
                        offsets[rotation][slot] = (float)(position - rank - .5);
                    }
                }
                else
                {
                    var totals = new Dictionary<CellCoord, int>();
                    var assigned = new Dictionary<CellCoord, int>();
                    for (int slot = 0; slot < count; slot++)
                    {
                        var cell = network.WorldCell(default, rotation, authored[slot]);
                        cells[rotation][slot] = cell;
                        totals.TryGetValue(cell, out int total);
                        totals[cell] = total + 1;
                    }
                    for (int slot = 0; slot < count; slot++)
                    {
                        var cell = cells[rotation][slot];
                        assigned.TryGetValue(cell, out int rank);
                        // Actors stay upright when the furniture footprint is rotated.
                        offsets[rotation][slot] = (rank + .5f) / totals[cell] - .5f;
                        assigned[cell] = rank + 1;
                    }
                }
            }
        }

        internal bool TryRead(CellCoord origin, int rotation, int slot, out CellCoord cell, out float offsetX)
        {
            cell = default; offsetX = 0;
            if ((uint)rotation >= cells.Length) throw new ArgumentOutOfRangeException(nameof(rotation));
            if ((uint)slot >= (uint)cells[rotation].Length) return false;
            var local = cells[rotation][slot];
            cell = new CellCoord(checked(origin.X + local.X), checked(origin.Y + local.Y));
            offsetX = offsets[rotation][slot];
            return true;
        }

        private static List<CellCoord> LowerContour(Footprint shape)
        {
            var bottom = new SortedDictionary<int, int>();
            for (int i = 0; i < shape.Count; i++)
            {
                var cell = shape.GetOffset(i);
                if (!bottom.TryGetValue(cell.X, out int y) || cell.Y < y) bottom[cell.X] = cell.Y;
            }
            var result = new List<CellCoord>(bottom.Count);
            foreach (var pair in bottom) result.Add(new CellCoord(pair.Key, pair.Value));
            return result;
        }

        private static bool Contains(Footprint shape, CellCoord cell)
        {
            for (int i = 0; i < shape.Count; i++) if (shape.GetOffset(i) == cell) return true;
            return false;
        }
    }
}
