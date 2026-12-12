using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed class DrainageControlDefinition
    {
        public double StartDepth { get; }
        public double StopDepth { get; }
        public DrainageControlDefinition(double startDepth, double stopDepth)
        {
            if (!Accepts(startDepth, stopDepth)) throw new ArgumentException("Drainage requires 0 <= stop < start <= 1.");
            StartDepth = startDepth; StopDepth = stopDepth;
        }
        internal static bool Accepts(double start, double stop) =>
            double.IsFinite(start) && double.IsFinite(stop) && stop >= 0 && start <= 1 && stop < start;
    }

    public readonly struct DrainageControlView
    {
        public double StartDepth { get; }
        public double StopDepth { get; }
        public double Depth { get; }
        public bool Calling { get; }
        public float PowerFraction { get; }
        public CellCoord Source { get; }
        internal DrainageControlView(DrainageController controller, CellCoord source, double depth, float power)
        {
            StartDepth = controller.StartDepth; StopDepth = controller.StopDepth;
            Calling = controller.Calling; Source = source; Depth = depth; PowerFraction = power;
        }
    }

    // Owns only the level switch. Terrain and tank volumes remain in their original owners.
    internal sealed class DrainageController
    {
        internal double StartDepth { get; private set; }
        internal double StopDepth { get; private set; }
        internal bool Calling { get; private set; }
        internal DrainageController(DrainageControlDefinition definition)
        { StartDepth = definition.StartDepth; StopDepth = definition.StopDepth; }

        internal bool TryConfigure(double start, double stop)
        {
            if (!DrainageControlDefinition.Accepts(start, stop)) return false;
            StartDepth = start; StopDepth = stop; return true;
        }
        internal int Available(int units, int capacity)
        {
            int result = InspectAvailable(units, capacity, out bool calling);
            Calling = calling; return result;
        }
        internal int ReadAvailable(int units, int capacity) => InspectAvailable(units, capacity, out _);
        private int InspectAvailable(int units, int capacity, out bool calling)
        {
            // Compare integer volumes, avoiding float rounding at an exact switching threshold.
            int stop = (int)Math.Ceiling(StopDepth * capacity);
            calling = units > stop && (Calling || units >= Math.Ceiling(StartDepth * capacity));
            return calling ? units - stop : 0;
        }
        internal void Restore(double start, double stop, bool calling)
        {
            if (!TryConfigure(start, stop)) throw new ArgumentException("Invalid saved drainage levels.");
            Calling = calling;
        }
    }
}
