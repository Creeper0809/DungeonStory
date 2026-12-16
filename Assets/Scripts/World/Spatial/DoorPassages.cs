using System;
using System.Collections.Generic;
namespace DungeonStory.World.Spatial
{
    // Physical door state stays in Grid. Only the idle closing delay is transient.
    public sealed class DoorPassages
    {
        private readonly Grid grid;
        private readonly Func<BoundaryCoord, CellBoundary, bool> change;
        private readonly Dictionary<BoundaryCoord,double> idle = new();
        private readonly HashSet<BoundaryCoord> occupied = new();
        private readonly List<BoundaryCoord> pending = new();
        private readonly double closeDelay;
        public bool HasOpenDoors => idle.Count != 0;
        public DoorPassages(Grid grid, Func<BoundaryCoord,CellBoundary,bool> change, double closeDelay = 1)
        {
            this.grid=grid ?? throw new ArgumentNullException(nameof(grid));
            this.change=change ?? throw new ArgumentNullException(nameof(change));
            if(!double.IsFinite(closeDelay)||closeDelay<=0)throw new ArgumentOutOfRangeException(nameof(closeDelay));
            this.closeDelay=closeDelay;
            for(int y=0;y<grid.Height;y++)for(int x=0;x<=grid.Width;x++)
            {
                var edge=new BoundaryCoord(x,y,BoundaryAxis.Vertical);
                if(grid.GetBoundary(edge).Kind==BoundaryKind.OpenDoor)idle.Add(edge,0);
            }
        }
        public void OnChanged(GridChange update)
        {
            foreach(var delta in update.Boundaries)
                if(delta.Edge.Axis==BoundaryAxis.Vertical && delta.After.Kind==BoundaryKind.OpenDoor)idle[delta.Edge]=0;
                else idle.Remove(delta.Edge);
        }
        public bool TryOpen(BoundaryCoord edge)
        {
            if(edge.Axis!=BoundaryAxis.Vertical)return false;
            var door=grid.GetBoundary(edge);
            return door.Kind==BoundaryKind.OpenDoor || door.Kind==BoundaryKind.ClosedDoor && change(edge,door.WithDoorOpen(true));
        }
        public bool TryClose(BoundaryCoord edge)
        {
            if(edge.Axis!=BoundaryAxis.Vertical)return false;
            var door=grid.GetBoundary(edge);
            if(door.Kind!=BoundaryKind.OpenDoor)return false;
            if(!change(edge,door.WithDoorOpen(false)))return false;
            idle.Remove(edge);
            return true;
        }
        public void ObserveTraversal(CellCoord from, CellCoord to)
        {
            if(from.Y==to.Y && Math.Abs((long)from.X-to.X)==1)
                occupied.Add(new BoundaryCoord(Math.Max(from.X,to.X),from.Y,BoundaryAxis.Vertical));
        }
        public void ObservePosition(float x,float y)
        {
            int column=(int)Math.Round(x),row=(int)Math.Floor(y);
            if(Math.Abs(x-column)<.45f)occupied.Add(new BoundaryCoord(column,row,BoundaryAxis.Vertical));
        }
        public void Advance(double seconds)
        {
            if(!double.IsFinite(seconds)||seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            pending.Clear();
            foreach(var pair in idle)pending.Add(pair.Key);
            foreach(var edge in pending)
            {
                if(!idle.TryGetValue(edge,out double elapsed))continue;
                if(occupied.Contains(edge)){idle[edge]=0;continue;}
                elapsed+=seconds;idle[edge]=elapsed;
                if(elapsed>=closeDelay)
                {
                    var door=grid.GetBoundary(edge);
                    if(door.Kind!=BoundaryKind.OpenDoor){idle.Remove(edge);continue;}
                    if(!change(edge,door.WithDoorOpen(false)))
                        throw new InvalidOperationException($"Cannot close unused door at {edge.X},{edge.Y}.");
                    idle.Remove(edge);
                }
            }
            occupied.Clear();
        }
    }
}
