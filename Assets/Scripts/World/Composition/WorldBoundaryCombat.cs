using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    internal sealed class WorldBoundaryCombat : IRaidBoundaryAccess
    {
        private readonly ConstructionSystem construction;
        private readonly DoorPassages doors;
        private readonly Grid grid;
        internal WorldBoundaryCombat(ConstructionSystem construction,DoorPassages doors,Grid grid)
        {this.construction=construction;this.doors=doors;this.grid=grid;}
        public long Revision=>construction.BoundaryIntegrityRevision;
        public bool TryReadHealth(BoundaryCoord edge,out double health)
        {
            bool found=construction.TryReadBoundaryIntegrity(edge,out var value);
            health=found?value.Health:0;return found;
        }
        public bool CanBreak(BoundaryCoord edge)=>construction.CanBreakBoundary(edge,out _);
        public bool TryDamage(BoundaryCoord edge,double damage,out bool destroyed)=>construction.TryDamageBoundary(edge,damage,out destroyed,out _);
        public bool TryOpen(BoundaryCoord edge,TraversalPolicy policy)=>policy!=null && policy.CanOpenDoors &&
            policy.CanPass(grid.GetBoundary(edge)) && doors.TryOpen(edge);
    }
}
