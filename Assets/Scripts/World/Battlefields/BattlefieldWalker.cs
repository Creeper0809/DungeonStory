using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Battlefields
{
    // Route and interpolation belong to the active battlefield, never to the character's body.
    public sealed class BattlefieldWalker
    {
        private IReadOnlyList<CellCoord> route;
        private CellCoord goal;
        private int next;
        private double elapsed;
        public CellCoord Cell { get; private set; }
        public bool Waiting { get; private set; }
        public BattlefieldWalker(CellCoord cell) { Cell = cell; }
        public bool TryForceStep(BattlefieldMap map, CellCoord target)
        {
            if (!map.CanStep(Cell, target)) return false;
            Cell = target; route = null; next = 0; elapsed = 0; Waiting = false; return true;
        }
        public void Advance(BattlefieldMap map, CellCoord target, double seconds, double walking, double secondsPerCell,
            Predicate<CellCoord> avoid = null, Predicate<CellCoord> stopAfterStep = null, Action<CellCoord, CellCoord> crossed = null)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (!double.IsFinite(seconds) || seconds < 0 || !double.IsFinite(walking) || walking < 0 ||
                !double.IsFinite(secondsPerCell) || secondsPerCell <= 0)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            Waiting = false;
            if (route == null || goal != target || next < route.Count && !map.CanStep(Cell, route[next]))
            {
                route = map.Route(Cell, target) ?? throw new InvalidOperationException($"No battlefield route: {Cell} to {target}");
                goal = target; next = 0; elapsed = 0;
            }
            if (next == route.Count || walking == 0) return;
            elapsed += seconds * walking;
            while (next < route.Count)
            {
                var step = route[next];
                if (avoid?.Invoke(step) == true) { Waiting = true; elapsed = 0; return; }
                double duration = map.StepDuration(Cell, step, secondsPerCell);
                if (elapsed < duration) return;
                elapsed -= duration;
                var from = Cell; Cell = step; next++; crossed?.Invoke(from, step);
                if (stopAfterStep?.Invoke(Cell) == true) { elapsed = 0; return; }
            }
            elapsed = 0;
        }
    }
}
