using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        // One posture query for breathing, hazard response and rendering. No saved swimming flag.
        public bool TryReadSwimming(string actor, CellCoord cell, out float waterline, out float bodyDepth)
        {
            waterline = bodyDepth = 0;
            if (liquids == null || !Navigation.TryGetSwimmingSurface(cell, out waterline)) return false;
            TraversalPolicy policy;
            if (!Construction.Workforce.TryReadTraversalPolicy(actor, out policy) &&
                !Shops.TryReadTraversalPolicy(actor, out policy) && !Defense.TryReadTraversalPolicy(actor, out policy)) return false;
            if (!policy.CanSwim || (policy.AllowedKinds & TraversalKind.Swim) == 0 || !Navigation.CanOccupy(cell, policy)) return false;
            bodyDepth = policy.SwimmingBodyDepth;
            return true;
        }
        private float ReadImmersionPosture(WorldActor actor)
        {
            if (TryReadSwimming(actor.Id, actor.Cell, out _, out float depth)) return depth;
            // A fully submerged lower cell has no breathing space, even if its local fill is shallow.
            var above = new CellCoord(actor.Cell.X, actor.Cell.Y + 1);
            float depthHere=liquids.Query.DepthAt(actor.Cell);
            var ceiling=Grid.GetBoundary(new BoundaryCoord(actor.Cell.X,actor.Cell.Y+1,BoundaryAxis.Horizontal));
            bool connected=ceiling.Kind==BoundaryKind.Open || ceiling.Kind==BoundaryKind.OpenDoor;
            return depthHere>0 && connected && liquids.Query.DepthAt(above)>0 ? 1 : depthHere;
        }
        private sealed class ResidentSwimmingAccess : IResidentSwimming
        {
            private readonly GridWorld world;
            internal ResidentSwimmingAccess(GridWorld world) => this.world = world;
            public bool CanSwimAt(string actor, CellCoord cell) => world.TryReadSwimming(actor, cell, out _, out _);
            public bool CanPlayAt(string actor, CellCoord cell, IReadOnlyList<string> allowedLiquids)
            {
                if (allowedLiquids == null || !CanSwimAt(actor, cell)) return false;
                string fluid = world.liquids.Query.FluidAt(cell);
                foreach (string allowed in allowedLiquids) if (allowed == fluid) return true;
                return false;
            }
            public bool TryFindPlayWater(string actor, CellCoord origin, int radius, IReadOnlyList<string> allowedLiquids, out CellCoord water, out CellCoord exit)
            {
                water = exit = default;
                if (world.liquids == null || !world.Construction.Workforce.TryReadTraversalPolicy(actor, out var policy) || !policy.CanSwim) return false;
                CellCoord foundExit = default;
                bool Accept(CellCoord cell)
                {
                    if (Math.Abs(cell.X-origin.X)+Math.Abs(cell.Y-origin.Y)>radius || !CanPlayAt(actor,cell,allowedLiquids)) return false;
                    // Stay next to a usable dry exit; leisure does not seek remote/deep cave water.
                    for (int x=-1;x<=1;x+=2) for(int y=-1;y<=1;y++)
                    {
                        var bank=new CellCoord(cell.X+x,cell.Y+y);
                        if(!world.Grid.Contains(bank) || world.liquids.Query.DepthAt(bank)>0 || !world.Navigation.CanOccupy(bank,policy)) continue;
                        var step=new TraversalStep(cell,bank,swimming:true);
                        if(!world.Navigation.TryGetStepDuration(step,policy,out _)) continue;
                        foundExit=bank; return true;
                    }
                    return false;
                }
                var path=world.Navigation.FindNearest(origin,policy,Accept,out water);
                if(path.Status!=PathStatus.Success)return false;
                exit=foundExit;return true;
            }
        }
    }
}
