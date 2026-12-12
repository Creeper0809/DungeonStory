using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public enum PortMedium { Power, Pipe, Belt }

    // Port positions are authored in footprint-local coordinates and rotate with the occupied cells.
    public sealed class FacilityNetworkLayout
    {
        public int Generation { get; }
        public int Demand { get; }
        internal int PowerPriority { get; }
        private readonly CellCoord[] localPorts;
        public CellCoord PortCell(CellCoord origin, int rotation, PortMedium medium, int side)
            => WorldCell(origin, rotation, localPorts[(int)medium * 4 + side]);

        public CellCoord WorldCell(CellCoord origin, int rotation, CellCoord offset)
        {
            var point = WorldPoint(origin, rotation, offset.X, offset.Y);
            return new CellCoord(checked((int)point.x), checked((int)point.y));
        }
        public (double x, double y) WorldPoint(CellCoord origin, int rotation, double x, double y)
        {
            if ((uint)rotation >= shapes.Length) throw new ArgumentOutOfRangeException(nameof(rotation));
            for (int turn = 0; turn < rotation; turn++) (x, y) = (shapes[turn].MaxY - y, x);
            return (origin.X + x, origin.Y + y);
        }
        private readonly Footprint[] shapes = new Footprint[4];
        public Footprint ShapeAt(int rotation) => shapes[rotation];
        private readonly int power, fluidIn, fluidOut, beltIn, beltOut;

        public FacilityNetworkLayout(string id, Footprint shape, int power, int fluidIn, int fluidOut,
            int beltIn, int beltOut, CellCoord[] portCells, int generation, int demand, int powerPriority)
        {
            if (shape == null) throw new ArgumentNullException(nameof(shape));
            if (((power | fluidIn | fluidOut | beltIn | beltOut) & ~15) != 0)
                throw new ArgumentException("Invalid network port direction: " + id);
            if (generation < 0 || demand < 0 || powerPriority < 0)
                throw new ArgumentException("Invalid power definition: " + id);
            this.power = power;
            this.fluidIn = fluidIn;
            this.fluidOut = fluidOut;
            this.beltIn = beltIn;
            this.beltOut = beltOut;
            Generation = generation;
            Demand = demand;
            PowerPriority = powerPriority;
            if (portCells != null && portCells.Length != 12) throw new ArgumentException("Expected one port position per medium and direction.");
            localPorts = new CellCoord[12];
            for (int i = 0; i < 12; i++)
            {
                var selected = shape.GetOffset(0);
                bool found = portCells == null;
                for (int j = 0; j < shape.Count; j++)
                {
                    var cell = shape.GetOffset(j);
                    if (portCells != null) { if (cell == portCells[i]) { selected = cell; found = true; break; } }
                    else if (((i % 4 == 0 && cell.X > selected.X) || (i % 4 == 1 && cell.Y > selected.Y) ||
                        (i % 4 == 2 && cell.X < selected.X) || (i % 4 == 3 && cell.Y < selected.Y))) selected = cell;
                }
                if (!found) throw new ArgumentException("Port outside facility footprint: " + id);
                localPorts[i] = selected;
            }
            shapes[0] = shape;
            for (int rotation = 1; rotation < shapes.Length; rotation++)
            {
                var previous = shapes[rotation - 1];
                if (previous.MaxX == 0 && previous.MaxY == 0) { shapes[rotation] = previous; continue; }
                var offsets = new CellCoord[previous.Count];
                for (int i = 0; i < offsets.Length; i++)
                {
                    offsets[i] = WorldCell(default, rotation, shape.GetOffset(i));
                }
                shapes[rotation] = new Footprint(offsets, shape.Layer, shape.Support, shape.ProvidesSupport, shape.BlocksMovement);
            }
        }

        public bool HasPowerPort => power != 0;
        public int Ports(PortMedium medium, bool output)
        {
            switch (medium)
            {
                case PortMedium.Power: return power;
                case PortMedium.Pipe: return output ? fluidOut : fluidIn;
                case PortMedium.Belt: return output ? beltOut : beltIn;
                default: throw new ArgumentOutOfRangeException(nameof(medium));
            }
        }
    }
}
