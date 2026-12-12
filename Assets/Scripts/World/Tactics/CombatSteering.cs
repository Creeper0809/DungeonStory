using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Tactics
{
    public static class CombatSteering
    {
        // A temporary order supplies a destination; movement and task ownership stay with the caller.
        public static CellCoord Choose(CombatControl control, CellCoord threat, CellCoord current, NavigationService navigation, TraversalPolicy policy)
        {
            if (navigation == null || policy == null) throw new ArgumentNullException(navigation == null ? nameof(navigation) : nameof(policy));
            if (control != CombatControl.Flee) throw new ArgumentException("Unknown combat steering operation.");
            double Distance(CellCoord cell)
            { double x = cell.X - threat.X, y = cell.Y - threat.Y; return x*x+y*y; }
            double here = Distance(current);
            var path = navigation.FindNearest(current, policy, cell => cell != current && Distance(cell) > here, out var destination);
            return path.Status == PathStatus.Success ? destination : current;
        }
    }
}
