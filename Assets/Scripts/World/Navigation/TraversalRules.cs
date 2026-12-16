using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Navigation
{
    // World-side rules shared by path search, spawn checks and actual movement.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(TryReadTravelTimeFromOccupied), nameof(TryGetRouteCost))]
    internal sealed class TraversalRules
    {
        private readonly WorldGrid grid;
        private readonly EnvironmentQuery environment;
        private ITraversalMedium medium;
        internal Func<BoundaryCoord, bool> StairOpening { get; set; }
        internal Func<CellCoord, bool> SlopeSupport { get; set; }
        internal Func<CellCoord, CellCoord, bool> SlopeBetween { get; set; }
        internal LedgeMotionDefinition LedgeMotion { get; set; }=LedgeMotionDefinition.Default;
        internal long LedgeCost(TraversalPolicy policy)=>Math.Max(1,(long)Math.Ceiling(policy.WalkCost*LedgeMotion.DurationMultiplier));
        internal static long SlopeCost(TraversalPolicy policy) => (long)Math.Ceiling(policy.WalkCost * 1.4142135623730951);
        internal long MediumRevision => medium?.TraversalRevision ?? -1;
        internal void BindMedium(ITraversalMedium value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (medium != null && !ReferenceEquals(medium, value)) throw new InvalidOperationException("A traversal medium is already bound.");
            medium = value;
        }
        internal bool IsDeep(CellCoord cell) => grid.Contains(cell) && Surface(cell) == Standing.DeepWater;
        // A swimmer occupies the uppermost wet cell, with breathing space above it.
        internal bool TryGetSwimmingSurface(CellCoord cell, out float waterline)
        {
            waterline = 0;
            if (!grid.Contains(cell) || !IsOpenCell(cell)) return false;
            float depth = Depth(cell);
            if (depth <= 0) return false;
            var above = new CellCoord(cell.X, cell.Y + 1);
            var ceiling = grid.GetBoundary(new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal));
            if (ceiling.Kind != BoundaryKind.Open && ceiling.Kind != BoundaryKind.OpenDoor) return false;
            if (grid.Contains(above) && (!IsOpenCell(above) || Depth(above) > 0)) return false;
            if (depth < .65f)
            {
                var below = new CellCoord(cell.X, cell.Y - 1);
                var floor = grid.GetBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal));
                if (!grid.Contains(below) || !IsOpenCell(below) || Depth(below) < .65f ||
                    floor.Kind != BoundaryKind.Open && floor.Kind != BoundaryKind.OpenDoor) return false;
            }
            waterline = depth;
            return true;
        }
        private float Depth(CellCoord cell)
        {
            if (medium != null)
            {
                float value = medium.DepthAt(cell);
                if (!float.IsFinite(value) || value < 0 || value > 1) throw new InvalidOperationException("Invalid traversal medium depth.");
                return value;
            }
            grid.TryGetCell(cell, out var data);
            return data.Terrain == TerrainKind.DeepWater ? 1 : data.Terrain == TerrainKind.ShallowWater ? .3f : 0;
        }
        private Standing Surface(CellCoord cell)
        {
            if (medium != null)
            {
                float depth = medium.DepthAt(cell);
                if (!float.IsFinite(depth) || depth < 0) throw new InvalidOperationException("Invalid traversal medium depth.");
                return depth >= .65f ? Standing.DeepWater : depth >= ITraversalMedium.WadingDepthPercent * .01f ? Standing.ShallowWater : Standing.Ground;
            }
            grid.TryGetCell(cell, out var data);
            return data.Terrain == TerrainKind.DeepWater ? Standing.DeepWater : data.Terrain == TerrainKind.ShallowWater ? Standing.ShallowWater : Standing.Ground;
        }
        internal bool CanDepart(CellCoord cell, TraversalPolicy policy) => CanOccupy(cell, policy) ||
            medium != null && IsDeep(cell) && ReadStanding(cell) == Standing.Ground && HasBodyClearance(cell, policy) ||
            CanFallToSupport(cell, new CellCoord(cell.X, cell.Y - 1), policy);

        internal bool CanFallToSupport(CellCoord from, CellCoord to, TraversalPolicy policy) =>
            from.X == to.X && (long)from.Y - to.Y == 1 && grid.Contains(from) && grid.Contains(to) &&
            !CanOccupy(from, policy) && ReadStanding(from) == Standing.Unsupported &&
            HasBodyClearance(from, policy) && CanOccupy(to, policy) &&
            OpenForLedge(new BoundaryCoord(from.X, from.Y, BoundaryAxis.Horizontal), policy);

        private enum Standing : byte { Unknown, Blocked, Ground, ShallowWater, DeepWater, Unsupported }
        private readonly Standing[] standing;
        private long standingRevision = -1;

        internal TraversalRules(WorldGrid grid, EnvironmentQuery environment)
        {
            this.grid = grid;
            this.environment = environment;
            standing = new Standing[grid.CellCount];
        }

        internal bool CanOccupy(CellCoord cell, TraversalPolicy policy) => CanOccupy(cell, policy, out _);

        private bool CanOccupy(CellCoord cell, TraversalPolicy policy, out Standing state,bool assumeSupport=false)
        {
            state = Standing.Blocked;
            if (!grid.Contains(cell)) return false;
            if (standingRevision != grid.StandingRevision)
            {
                Array.Clear(standing, 0, standing.Length);
                standingRevision = grid.StandingRevision;
            }
            int i = cell.Y * grid.Width + cell.X;
            state = standing[i];
            if (state == Standing.Unknown) standing[i] = state = ReadStanding(cell);
            if (state == Standing.Blocked || !HasBodyClearance(cell, policy)) return false;
            var surface = Surface(cell);
            if (TryGetSwimmingSurface(cell, out _))
            {
                state = Standing.DeepWater;
                return policy.CanSwim;
            }
            if (state == Standing.Unsupported && !assumeSupport && SlopeSupport?.Invoke(cell) != true || surface == Standing.DeepWater) return false;
            // A wet cell below another wet cell is submerged, even when its own fill is shallow.
            var above = new CellCoord(cell.X, cell.Y + 1);
            if (surface != Standing.Ground && grid.Contains(above) && Depth(above) > 0)
            {
                var ceiling=grid.GetBoundary(new BoundaryCoord(cell.X,cell.Y+1,BoundaryAxis.Horizontal));
                if(ceiling.Kind==BoundaryKind.Open || ceiling.Kind==BoundaryKind.OpenDoor)return false;
            }
            state = surface;
            return true;
        }

        // Structural support is shared by walkers. Environmental entry limits still use live values.
        private Standing ReadStanding(CellCoord cell)
        {
            grid.TryGetCell(cell, out var data);
            if (data.Area == CellArea.Blocked) return Standing.Blocked;
            var placements = grid.GetPlacements(cell);
            for (int i = 0; i < placements.Count; i++)
                if (placements[i].Footprint.BlocksMovement) return Standing.Blocked;
            return HasGroundSupport(cell) ? Standing.Ground : Standing.Unsupported;
        }

        internal bool HasGroundSupport(CellCoord cell)
        {
            if (grid.GetBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal)).SupportsAttachment || grid.HasNaturalSupport(cell))
                return true;
            if (cell.Y > 0)
            {
                var below = grid.GetPlacements(new CellCoord(cell.X, cell.Y - 1));
                for (int i = 0; i < below.Count; i++)
                    if (below[i].Footprint.ProvidesSupport) return true;
            }
            return false;
        }

        private bool IsOpenCell(CellCoord cell)
        {
            if (!grid.TryGetCell(cell, out var data) || data.Area == CellArea.Blocked) return false;
            var placements = grid.GetPlacements(cell);
            for (int i = 0; i < placements.Count; i++) if (placements[i].Footprint.BlocksMovement) return false;
            return true;
        }

        // The head may extend into open sky, but cannot cross the map's top boundary.
        internal bool HasBodyClearance(CellCoord cell, TraversalPolicy policy,TraversalLink proposedOpening=null)
        {
            if (!grid.Contains(cell) || !IsOpenCell(cell)) return false;
            for (int h = 1; h < policy.StandingHeightCells; h++)
            {
                long y = (long)cell.Y + h;
                if (y > grid.Height) return true;
                var ceiling = grid.GetBoundary(new BoundaryCoord(cell.X, (int)y, BoundaryAxis.Horizontal));
                if (ceiling.Kind != BoundaryKind.Open && ceiling.Kind != BoundaryKind.OpenDoor &&
                    !(ceiling.Kind == BoundaryKind.Floor && HasStairOpening(new BoundaryCoord(cell.X, (int)y, BoundaryAxis.Horizontal),proposedOpening))) return false;
                if (y == grid.Height) return true;
                if (!IsOpenCell(new CellCoord(cell.X, (int)y))) return false;
            }
            return true;
        }

        internal bool CanEnterFromOutside(CellCoord cell, TraversalPolicy policy)
        {
            if ((cell.X != 0 && cell.X != grid.Width - 1) || !CanOccupy(cell, policy)) return false;
            int x = cell.X == 0 ? 0 : grid.Width;
            return CanCrossBody(x, cell.Y, policy, false);
        }

        internal bool CanFitForcedBody(double x,double y,TraversalPolicy policy)
        {
            int column=(int)Math.Floor(x+.5),row=(int)Math.Floor(y);
            if(!HasBodyClearance(new CellCoord(column,row),policy))return false;
            if(y-row<=1e-8)return true;
            long head=(long)row+policy.StandingHeightCells;
            if(head>grid.Height)return true;
            var edge=new BoundaryCoord(column,(int)head,BoundaryAxis.Horizontal);
            var ceiling=grid.GetBoundary(edge);
            if(ceiling.Kind!=BoundaryKind.Open && ceiling.Kind!=BoundaryKind.OpenDoor &&
                !(ceiling.Kind==BoundaryKind.Floor && StairOpening?.Invoke(edge)==true))return false;
            return head==grid.Height || IsOpenCell(new CellCoord(column,(int)head));
        }
        private bool ForcedVerticalOpening(int x,int y)
        {
            var boundary=grid.GetBoundary(new BoundaryCoord(x,y,BoundaryAxis.Vertical));
            if(boundary.Kind==BoundaryKind.Open || boundary.Kind==BoundaryKind.OpenDoor)return true;
            if(boundary.Kind!=BoundaryKind.Wall)return false;
            for(int offset=1;offset<grid.OpeningHeightUpperBound && y>=offset;offset++)
            {
                var below=grid.GetBoundary(new BoundaryCoord(x,y-offset,BoundaryAxis.Vertical));
                if(below.Kind==BoundaryKind.OpenDoor || below.Kind==BoundaryKind.Open && below.OpeningHeight>0)return offset<below.OpeningHeight;
                if(below.Kind!=BoundaryKind.Wall)break;
            }
            return false;
        }
        internal bool CanSweepForcedHorizontal(double fromX,double toX,double footY,TraversalPolicy policy)
        {
            if(!CanFitForcedBody(toX,footY,policy))return false;
            int from=(int)Math.Floor(fromX+.5),to=(int)Math.Floor(toX+.5),row=(int)Math.Floor(footY);
            int height=policy.StandingHeightCells+(footY-row>1e-8?1:0);
            for(int column=Math.Min(from,to)+1;column<=Math.Max(from,to);column++)
                for(int h=0;h<height && row+h<grid.Height;h++)if(!ForcedVerticalOpening(column,row+h))return false;
            return true;
        }
        internal bool IsInsideForcedMedium(double x,double y)
        {
            var cell=new CellCoord((int)Math.Floor(x+.5),(int)Math.Floor(y));
            return grid.Contains(cell) && Depth(cell)>0 && y<cell.Y+Depth(cell)-1e-8;
        }
        internal bool TryReadForcedWaterLanding(double x,double fromY,double toY,out double surface,out double depth)
        {
            surface=depth=0;
            int column=(int)Math.Floor(x+.5),top=Math.Min(grid.Height-1,(int)Math.Floor(fromY)+1),bottom=Math.Max(0,(int)Math.Floor(toY)-1);
            for(int row=top;row>=bottom;row--)
            {
                var cell=new CellCoord(column,row);
                if(!grid.Contains(cell)||!IsOpenCell(cell))continue;
                double fill=Depth(cell);if(fill<=0)continue;
                var above=new CellCoord(column,row+1);
                var ceiling=grid.GetBoundary(new BoundaryCoord(column,row+1,BoundaryAxis.Horizontal));
                if(grid.Contains(above) && IsOpenCell(above) && Depth(above)>0 && (ceiling.Kind==BoundaryKind.Open||ceiling.Kind==BoundaryKind.OpenDoor))continue;
                double line=row+fill;
                if(line>fromY+1e-8 || line<toY-1e-8)continue;
                surface=line;depth=fill;
                for(int below=row-1;below>=0;below--)
                {
                    var edge=grid.GetBoundary(new BoundaryCoord(column,below+1,BoundaryAxis.Horizontal));
                    var lower=new CellCoord(column,below);
                    if(edge.Kind!=BoundaryKind.Open && edge.Kind!=BoundaryKind.OpenDoor || !IsOpenCell(lower) || Depth(lower)<=0)break;
                    depth+=Depth(lower);
                }
                return true;
            }
            return false;
        }
        internal bool HasMotionSupport(CellCoord cell,TraversalPolicy policy) => grid.Contains(cell) &&
            (HasGroundSupport(cell) || SlopeSupport?.Invoke(cell)==true || policy.CanSwim && TryGetSwimmingSurface(cell,out _));
        internal bool CanCrossForcedMotion(CellCoord from,CellCoord to,TraversalPolicy policy)
        {
            if(!HasBodyClearance(to,policy))return false;
            if(from.Y==to.Y && Math.Abs(from.X-to.X)==1)
            {
                int boundaryX=Math.Max(from.X,to.X);
                var foot=grid.GetBoundary(new BoundaryCoord(boundaryX,from.Y,BoundaryAxis.Vertical));
                if(foot.Kind!=BoundaryKind.Open && foot.Kind!=BoundaryKind.OpenDoor)return false;
                return CanCrossBody(boundaryX,from.Y,policy,false,ignoreAdmission:true);
            }
            if(from.X!=to.X || Math.Abs(from.Y-to.Y)!=1)return false;
            int edgeY=to.Y>from.Y?to.Y+policy.StandingHeightCells-1:from.Y;
            var edge=new BoundaryCoord(from.X,edgeY,BoundaryAxis.Horizontal);
            var boundary=grid.GetBoundary(edge);
            return boundary.Kind==BoundaryKind.Open || boundary.Kind==BoundaryKind.OpenDoor ||
                boundary.Kind==BoundaryKind.Floor && StairOpening?.Invoke(edge)==true;
        }

        private bool CanCrossBody(int x, int y, TraversalPolicy policy, bool ledge,bool ignoreAdmission=false)
        {
            var foot = grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical));
            bool doorway = !ledge && foot.OpeningHeight>0;
            for (int h = 0; h < policy.StandingHeightCells && (long)y + h < grid.Height; h++)
            {
                var edge = new BoundaryCoord(x, y + h, BoundaryAxis.Vertical);
                var boundary = grid.GetBoundary(edge);
                // A foot-level door owns its authored opening. Upper wall cells
                // remain the room and environment seal.
                // A separate upper door, higher wall or low ceiling remains an obstruction.
                if (doorway && h > 0 && h < foot.OpeningHeight && boundary.Kind == BoundaryKind.Wall) continue;
                if (!ignoreAdmission && !policy.CanPass(boundary) ||
                    boundary.Kind != BoundaryKind.Open && boundary.Kind != BoundaryKind.OpenDoor &&
                    (ledge || h != 0 || boundary.Kind != BoundaryKind.ClosedDoor || !policy.CanOpenDoors)) return false;
            }
            return true;
        }

        // Exposure limits apply to entry. A resident already exposed may leave through an allowed step.
        internal bool AllowsEnvironment(CellCoord cell, TraversalPolicy policy)
        {
            foreach (var limit in policy.EnvironmentLimits)
                if (!limit.Allows(environment, cell)) return false;
            return true;
        }

        // Planning only: all cell, support, ceiling and environment checks remain physical.
        // Only the vertical boundaries of a flat walking crossing may be replaced.
        internal bool TryReadPassageTravelTime(TraversalStep step, TraversalPolicy policy, IBoundaryPassagePlan plan,
            out long centiseconds, out BoundaryCoord? obstacle)
        {
            centiseconds = 0; obstacle = null;
            if (plan == null || step.Link != null || step.Kind != TraversalKind.Walk ||
                step.From.Y != step.To.Y || Math.Abs((long)step.From.X - step.To.X) != 1 ||
                (policy.AllowedKinds & TraversalKind.Walk) == 0 || !CanOccupy(step.From, policy) ||
                !CanOccupy(step.To, policy, out var surface) || surface == Standing.DeepWater ||
                !policy.EnvironmentLimits.IsEmpty && !AllowsEnvironment(step.To, policy)) return false;

            if (!TryPlanBodyCrossing(step.WalkBoundary.X, step.From.Y, policy, plan,
                out var foot, out obstacle, out long additional) || !obstacle.HasValue) return false;
            int multiplier = surface == Standing.Ground ? 1 : surface == Standing.ShallowWater ? 2 : 3;
            long walking = (long)policy.WalkCost * multiplier + (foot.Kind == BoundaryKind.ClosedDoor ? policy.DoorCost : 0);
            if (additional > long.MaxValue - walking) throw new OverflowException("Boundary passage cost exceeds Int64.");
            centiseconds = walking + additional;
            return true;
        }

        internal bool TryReadSupportedWalk(TraversalStep step,TraversalPolicy policy,out long cost)
        {
            cost=0;
            return step.Link==null&&step.Kind==TraversalKind.Walk&&step.From.Y==step.To.Y&&Math.Abs(step.From.X-step.To.X)==1&&
                CanOccupy(step.From,policy,out _,true)&&TryReadTravelTimeFromOccupied(step,policy,out long travel,true)&&TryGetRouteCost(step.To,policy,travel,out cost);
        }
        internal bool TryReadTerrainPassage(TraversalStep step,TraversalPolicy policy,ITerrainPassagePlan plan,out long cost,out CellCoord? obstacle)
        {
            cost=0;obstacle=null;
            if(plan==null||step.Link!=null||step.Kind!=TraversalKind.Walk||step.From.Y!=step.To.Y||Math.Abs(step.From.X-step.To.X)!=1||
                (policy.AllowedKinds&TraversalKind.Walk)==0||!grid.Contains(step.From)||!grid.Contains(step.To)||
                !HasGroundSupport(step.From)||!HasGroundSupport(step.To)||Surface(step.To)==Standing.DeepWater||
                !AllowsEnvironment(step.To,policy)||!CanCrossBody(step.WalkBoundary.X,step.From.Y,policy,false))return false;
            long work=0;CellCoord? firstObstacle=null;
            if(!Clear(step.From,false)||!Clear(step.To,true)||!firstObstacle.HasValue)return false;
            obstacle=firstObstacle;
            var door=grid.GetBoundary(step.WalkBoundary);
            int multiplier=Surface(step.To)==Standing.ShallowWater?2:1;
            long walking=(long)policy.WalkCost*multiplier+(door.Kind==BoundaryKind.ClosedDoor?policy.DoorCost:0);
            if(work>long.MaxValue-walking)throw new OverflowException("Terrain passage cost overflow.");
            return TryGetRouteCost(step.To,policy,work+walking,out cost);
            bool Clear(CellCoord foot,bool charge)
            {
                for(int h=0;h<policy.StandingHeightCells&&foot.Y+h<grid.Height;h++)
                {
                    var cell=new CellCoord(foot.X,foot.Y+h);
                    if(!grid.TryGetCell(cell,out var data))return false;
                    if(h>0&&!OpenForLedge(new BoundaryCoord(foot.X,foot.Y+h,BoundaryAxis.Horizontal),policy))return false;
                    if(data.Area==CellArea.Blocked)
                    {
                        if(!plan.TryRead(cell,out var excavated,out long extra)||excavated.Area!=CellArea.Interior||excavated.Terrain!=TerrainKind.Ground||extra<0)return false;
                        if(charge){if(work>long.MaxValue-extra)throw new OverflowException("Terrain passage cost overflow.");work+=extra;firstObstacle??=cell;}
                    }
                    var placements=grid.GetPlacements(cell);for(int i=0;i<placements.Count;i++)if(placements[i].Footprint.BlocksMovement)return false;
                }
                return true;
            }
        }

        // Shared by in-map passage planning and exterior approach planning.
        // The caller checks occupancy and environment; this only previews crossed vertical edges.
        internal bool TryPlanBodyCrossing(int x, int y, TraversalPolicy policy, IBoundaryPassagePlan plan,
            out CellBoundary foot, out BoundaryCoord? obstacle, out long additional)
        {
            foot = grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical));
            obstacle = null; additional = 0;
            for (int h = 0; h < policy.StandingHeightCells && (long)y + h < grid.Height; h++)
            {
                var edge = new BoundaryCoord(x, y + h, BoundaryAxis.Vertical);
                var boundary = grid.GetBoundary(edge);
                if (h > 0 && h < foot.OpeningHeight && boundary.Kind == BoundaryKind.Wall) continue;
                bool passable = policy.CanPass(boundary) && (boundary.Kind == BoundaryKind.Open ||
                    boundary.Kind == BoundaryKind.OpenDoor || h == 0 && boundary.Kind == BoundaryKind.ClosedDoor && policy.CanOpenDoors);
                if (passable) continue;
                if (boundary.Kind != BoundaryKind.Wall && boundary.Kind != BoundaryKind.ClosedDoor &&
                    boundary.Kind != BoundaryKind.OpenDoor) return false;
                if (!plan.TryRead(edge, out var opened, out long extraCost)) return false;
                if (extraCost < 0 || opened.Kind != BoundaryKind.Open || !policy.CanPass(opened))
                    throw new ArgumentException("A boundary passage preview must supply an open passage and nonnegative cost.", nameof(plan));
                if (additional > long.MaxValue - extraCost) throw new OverflowException("Boundary passage cost exceeds Int64.");
                additional += extraCost;
                obstacle ??= edge;
                if (h == 0) foot = opened;
            }
            return true;
        }

        // Read the physical travel time from the same terrain and door used to admit the step.
        internal bool TryReadTravelTimeFromOccupied(TraversalStep step, TraversalPolicy policy, out long centiseconds,bool assumeSupport=false)
        {
            centiseconds = 0;
            if ((policy.AllowedKinds & step.Kind) == 0 || !CanOccupy(step.To, policy, out var surface,assumeSupport))
                return false;

            if (!policy.EnvironmentLimits.IsEmpty && !AllowsEnvironment(step.To, policy)) return false;

            if (step.IsFall)
            {
                if (!CanFallToSupport(step.From, step.To, policy)) return false;
                centiseconds = 50;
                return true;
            }

            if (step.Link != null)
            {
                var link = step.Link;
                if (link.Kind == TraversalKind.Stairs && !CanUseStair(link, policy)) return false;
                if (link.IsSlope && (!CanUseSlope(link, policy) || surface == Standing.DeepWater)) return false;
                centiseconds = link.IsSlope ? SlopeCost(policy) : link.Cost;
                return (policy.Access & link.RequiredAccess) == link.RequiredAccess
                    && ((step.From == link.From && step.To == link.To) || (link.Bidirectional && step.From == link.To && step.To == link.From));
            }
            if (step.Kind == TraversalKind.Swim)
            {
                bool fromWater = TryGetSwimmingSurface(step.From, out _);
                bool toWater = TryGetSwimmingSurface(step.To, out _);
                long dx = Math.Abs((long)step.From.X - step.To.X), dy = Math.Abs((long)step.From.Y - step.To.Y);
                if (!policy.CanSwim || dx != 1 || dy > 1 || !fromWater && !toWater ||
                    !CanOccupy(step.From, policy)) return false;
                if (dy == 0)
                {
                    if (!CanCrossBody(step.WalkBoundary.X, step.From.Y, policy, true)) return false;
                }
                else
                {
                    var upper = step.From.Y > step.To.Y ? step.From : step.To;
                    var lower = step.From.Y < step.To.Y ? step.From : step.To;
                    var clearance = new CellCoord(lower.X, upper.Y);
                    if (!HasBodyClearance(clearance, policy) || Depth(clearance) > 0 ||
                        !CanCrossBody(Math.Max(upper.X, lower.X), upper.Y, policy, true) ||
                        !OpenForLedge(new BoundaryCoord(lower.X, upper.Y, BoundaryAxis.Horizontal), policy) ||
                        !policy.EnvironmentLimits.IsEmpty && !AllowsEnvironment(clearance, policy)) return false;
                }
                centiseconds = 3L * policy.WalkCost;
                return true;
            }
            if (surface == Standing.DeepWater) return false;
            if (step.IsLedge)
            {
                if (SlopeBetween?.Invoke(step.From, step.To) == true) return false;
                if (!policy.CanStepLedges) return false;
                var upper = step.From.Y > step.To.Y ? step.From : step.To;
                var lower = step.From.Y < step.To.Y ? step.From : step.To;
                var clearance = new CellCoord(lower.X, upper.Y);
                if (!HasBodyClearance(clearance, policy) || !grid.TryGetCell(clearance, out var air) || air.Area == CellArea.Blocked ||
                    Surface(clearance) != Standing.Ground ||
                    !(surface == Standing.Ground || surface == Standing.ShallowWater) ||
                    !(Surface(step.From) == Standing.Ground || Surface(step.From) == Standing.ShallowWater || medium != null && IsDeep(step.From)) ||
                    ReadStanding(step.From) != Standing.Ground || !CanDepart(step.From, policy)) return false;
                var obstacles = grid.GetPlacements(clearance);
                for (int i = 0; i < obstacles.Count; i++) if (obstacles[i].Footprint.BlocksMovement) return false;
                if (!CanCrossBody(Math.Max(upper.X, lower.X), upper.Y, policy, true) ||
                    !OpenForLedge(new BoundaryCoord(lower.X, upper.Y, BoundaryAxis.Horizontal), policy) ||
                    !policy.EnvironmentLimits.IsEmpty && !AllowsEnvironment(clearance, policy)) return false;
                // A ledge hop spans one horizontal cell. Stretching it to two walking
                // steps made the shared ballistic arc hang in the air.
                centiseconds = LedgeCost(policy);
                return true;
            }
            if (step.From.Y != step.To.Y || Math.Abs((long)step.From.X - step.To.X) != 1) return false;
            if (!CanCrossBody(step.WalkBoundary.X, step.From.Y, policy, false)) return false;
            var door = grid.GetBoundary(step.WalkBoundary);
            if (!policy.CanPass(door)) return false;
            var kind = door.Kind;
            if (kind != BoundaryKind.Open && kind != BoundaryKind.OpenDoor && !(kind == BoundaryKind.ClosedDoor && policy.CanOpenDoors)) return false;
            int multiplier = surface == Standing.Ground ? 1 : surface == Standing.ShallowWater ? 2 : 3;
            centiseconds = (long)policy.WalkCost * multiplier + (kind == BoundaryKind.ClosedDoor ? policy.DoorCost : 0);
            return true;
        }

        private bool HasStairOpening(BoundaryCoord edge,TraversalLink proposed=null)
        {
            if(StairOpening?.Invoke(edge)==true)return true;
            if(proposed==null || proposed.Kind!=TraversalKind.Stairs || edge.Axis!=BoundaryAxis.Horizontal ||
                edge.Y<=Math.Min(proposed.From.Y,proposed.To.Y) || edge.Y>Math.Max(proposed.From.Y,proposed.To.Y))return false;
            long start=(long)proposed.StairColumnAt(edge.Y)-(proposed.OpeningWidth-1)/2;
            return edge.X>=start && edge.X<start+proposed.OpeningWidth;
        }
        internal bool CanPlanStairLink(TraversalLink link,TraversalPolicy policy) => link!=null && policy!=null &&
            link.Kind==TraversalKind.Stairs && (policy.AllowedKinds&TraversalKind.Stairs)!=0 &&
            HasMotionSupport(link.From,policy) && HasMotionSupport(link.To,policy) &&
            HasBodyClearance(link.From,policy,link) && HasBodyClearance(link.To,policy,link) &&
            AllowsEnvironment(link.From,policy) && AllowsEnvironment(link.To,policy) && CanUseStair(link,policy,link);
        private bool CanUseStair(TraversalLink link, TraversalPolicy policy,TraversalLink proposedOpening=null)
        {
            int bottom = Math.Min(link.From.Y, link.To.Y), top = Math.Max(link.From.Y, link.To.Y);
            if (bottom == top) return false;
            for (int y = bottom; y <= top; y++)
            {
                int x = link.StairColumnAt(y);
                if (!HasBodyClearance(new CellCoord(x, y), policy,proposedOpening)) return false;
                if (y == bottom) continue;
                var crossing = new BoundaryCoord(x, y, BoundaryAxis.Horizontal);
                var floor = grid.GetBoundary(crossing);
                if (!policy.CanPass(floor) ||
                    floor.Kind != BoundaryKind.Open && floor.Kind != BoundaryKind.OpenDoor &&
                    !(floor.Kind == BoundaryKind.Floor && HasStairOpening(crossing,proposedOpening))) return false;
                int previous = link.StairColumnAt(y - 1);
                for (int column = Math.Min(previous, x); column <= Math.Max(previous, x); column++)
                {
                    if (!HasBodyClearance(new CellCoord(column, y), policy,proposedOpening)) return false;
                    // The lower part of the swept step must not pass through terrain
                    // while a long diagonal flight changes several columns at once.
                    if (column != previous && column != x && !IsOpenCell(new CellCoord(column, y - 1))) return false;
                }
                // Check the entire horizontal sweep of diagonal flights, including walls.
                for (int column = Math.Min(previous, x); column < Math.Max(previous, x); column++)
                    for (int h = 0; h < policy.StandingHeightCells && y + h < grid.Height; h++)
                        if (!OpenForLedge(new BoundaryCoord(column + 1, y + h, BoundaryAxis.Vertical), policy)) return false;
            }
            return true;
        }

        private bool CanUseSlope(TraversalLink link, TraversalPolicy policy)
        {
            var upper = link.From.Y > link.To.Y ? link.From : link.To;
            var lower = link.From.Y < link.To.Y ? link.From : link.To;
            var clearance = new CellCoord(lower.X, upper.Y);
            return CanOccupy(lower, policy) && CanOccupy(upper, policy) &&
                HasBodyClearance(clearance, policy) && Surface(clearance) == Standing.Ground &&
                CanCrossBody(Math.Max(upper.X, lower.X), upper.Y, policy, true) &&
                OpenForLedge(new BoundaryCoord(lower.X, upper.Y, BoundaryAxis.Horizontal), policy) &&
                (policy.EnvironmentLimits.IsEmpty || AllowsEnvironment(clearance, policy));
        }

        private bool OpenForLedge(BoundaryCoord edge, TraversalPolicy policy)
        {
            var boundary = grid.GetBoundary(edge);
            return (boundary.Kind == BoundaryKind.Open || boundary.Kind == BoundaryKind.OpenDoor ||
                    (boundary.Kind == BoundaryKind.ClosedDoor && policy.CanOpenDoors)) &&
                policy.CanPass(boundary);
        }

        internal bool TryGetRouteCost(CellCoord destination, TraversalPolicy policy, long travelTime, out long cost)
        {
            cost = travelTime;
            long additional = policy.AdditionalCost?.ReadCost(destination) ?? 0;
            if (additional < 0) throw new InvalidOperationException("Requester traversal cost must be nonnegative.");
            if (cost > long.MaxValue - additional) return false;
            cost += additional;
            foreach (var band in policy.EnvironmentCosts)
            {
                if (!band.TryGetCost(environment, destination, out long penalty) || cost > long.MaxValue - penalty)
                { cost = 0; return false; }
                cost += penalty;
            }
            return true;
        }
    }
}
