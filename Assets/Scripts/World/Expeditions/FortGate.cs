using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Expeditions
{
    public readonly struct FortGateSummary
    {
        public int TotalCount { get; }
        public int OpenCount { get; }
        public bool AnyOpen => OpenCount > 0;
        public bool AllOpen => TotalCount > 0 && OpenCount == TotalCount;
        internal FortGateSummary(int total, int open) { TotalCount = total; OpenCount = open; }
    }

    public sealed class FortGate
    {
        public string Id { get; }
        public CellCoord Outside { get; }
        public CellCoord Inside { get; }
        public CellCoord Lever { get; }
        public BoundaryCoord Edge { get; }

        public FortGate(string id, CellCoord outside, CellCoord inside, CellCoord lever)
        {
            if (string.IsNullOrWhiteSpace(id) || outside.Y != inside.Y || Math.Abs((long)outside.X - inside.X) != 1)
                throw new ArgumentException("Invalid fortress gate: " + id);
            Id = id;
            Outside = outside;
            Inside = inside;
            Lever = lever;
            Edge = new BoundaryCoord(Math.Max(outside.X, inside.X), inside.Y, BoundaryAxis.Vertical);
        }
    }
}
