using System;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed class BoundaryBreachDefinition
    {
        internal bool Doors { get; }
        internal bool Walls { get; }
        internal double Damage { get; }
        internal double Interval { get; }
        public BoundaryBreachDefinition(bool doors,bool walls,double damage,double interval)
        {
            if(!double.IsFinite(damage) || damage<=0 || !double.IsFinite(interval) || interval<=0)
                throw new ArgumentException("Invalid boundary attack.");
            Doors=doors;Walls=walls;Damage=damage;Interval=interval;
        }
    }

    public interface IRaidBoundaryAccess
    {
        long Revision {get;}
        bool TryReadHealth(BoundaryCoord edge,out double health);
        bool CanBreak(BoundaryCoord edge);
        bool TryDamage(BoundaryCoord edge,double damage,out bool destroyed);
        bool TryOpen(BoundaryCoord edge,TraversalPolicy policy);
    }
}
