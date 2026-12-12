using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public readonly struct DungeonAccessView
    {
        public int CoreCount { get; }
        public int ConnectedCoreCount { get; }
        public bool IsBlocked=>CoreCount>0 && ConnectedCoreCount==0;
        public long Revision { get; }
        internal DungeonAccessView(int cores,int connected,long revision)
        {CoreCount=cores;ConnectedCoreCount=connected;Revision=revision;}
    }

    // Structural access is a derived query. Door permissions still govern real visitors;
    // a closed door counts as a possible opening without actually opening it here.
    internal sealed class WorldDungeonAccess : IBoundaryPassagePlan
    {
        private readonly Grid grid;
        private readonly NavigationService navigation;
        private readonly FacilitySystem facilities;
        private TraversalPolicy policy;
        private bool dirty=true;
        private long links=-1,revision;
        private DungeonAccessView current;
        internal WorldDungeonAccess(Grid grid,NavigationService navigation,FacilitySystem facilities,TraversalPolicy walking)
        {
            this.grid=grid;this.navigation=navigation;this.facilities=facilities;
            ConfigureTraversal(walking);
        }
        internal void ConfigureTraversal(TraversalPolicy walking)
        {
            policy=new TraversalPolicy(canOpenDoors:false,canSwim:walking.CanSwim,allowedKinds:walking.AllowedKinds,
                canStepLedges:walking.CanStepLedges,minimumLedgeWalking:walking.MinimumLedgeWalking,
                swimmingBodyDepth:walking.SwimmingBodyDepth,standingHeightCells:walking.StandingHeightCells);
            dirty=true;
        }
        public bool TryRead(BoundaryCoord edge,out CellBoundary opened,out long extraCost)
        {
            var boundary=grid.GetBoundary(edge);opened=default;extraCost=0;
            if(boundary.Kind!=BoundaryKind.ClosedDoor && boundary.Kind!=BoundaryKind.OpenDoor)return false;
            opened=new CellBoundary(BoundaryKind.Open,profile:boundary.Profile.AsOpening());return true;
        }
        internal void OnChanged(GridChange change)
        {
            if(change.Kind!=GridChangeKind.Boundary){dirty=true;return;}
            foreach(var delta in change.Boundaries)
            {
                static BoundaryKind PassageKind(CellBoundary b)=>b.Kind==BoundaryKind.ClosedDoor || b.Kind==BoundaryKind.OpenDoor?BoundaryKind.OpenDoor:b.Kind;
                if(PassageKind(delta.Before)==PassageKind(delta.After) && delta.Before.OpeningHeight==delta.After.OpeningHeight)continue;
                dirty=true;return;
            }
        }
        internal DungeonAccessView Read()
        {
            if(!dirty && links==navigation.Revision)return current;
            int cores=0,connected=0;
            foreach(var facility in facilities.Snapshots)
            {
                if(facility.Definition.CoreCapacity<=0)continue;
                cores++;
                if(Connected(new WorkArea(facility.Cell,facility.Definition.ShapeAt(facility.Rotation))))connected++;
            }
            current=new DungeonAccessView(cores,connected,++revision);dirty=false;links=navigation.Revision;return current;
        }
        private bool Connected(WorkArea area)
        {
            for(int side=0;side<2;side++)
            for(int y=0;y<grid.Height;y++)
            {
                var entry=new CellCoord(side==0?0:grid.Width-1,y);
                if(!navigation.TryPlanEntrance(entry,policy,this,out _,out _))continue;
                for(int face=0;face<area.StandCount;face++)
                {
                    var stand=area.Stand(face);
                    if(!area.AccessibleFrom(navigation,policy,face,stand))continue;
                    if(navigation.FindPath(entry,stand,policy).Status==PathStatus.Success ||
                        navigation.TryPlanBoundaryPassage(entry,stand,policy,this,out _))return true;
                }
            }
            return false;
        }
    }
}
