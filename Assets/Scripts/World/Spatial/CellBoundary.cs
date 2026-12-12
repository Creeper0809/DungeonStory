using System;
using System.Collections.Generic;

namespace DungeonStory.World.Spatial
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public enum BoundaryAxis : byte { Vertical, Horizontal }
    public enum BoundaryKind : byte { Open, Wall, ClosedDoor, OpenDoor, Floor, Roof }
    public readonly struct BoundaryCoord : IEquatable<BoundaryCoord>
    {
        public int X { get; }
        public int Y { get; }
        public BoundaryAxis Axis { get; }
        public BoundaryCoord(int x, int y, BoundaryAxis axis) { X = x; Y = y; Axis = axis; }
        public bool Equals(BoundaryCoord other) => X == other.X && Y == other.Y && Axis == other.Axis;
        public override bool Equals(object obj) => obj is BoundaryCoord other && Equals(other);
        public override int GetHashCode() => unchecked((X * 397 ^ Y) * 31 ^ (int)Axis);
        public bool IntersectsBody(double x,double y,int standingHeight)
        {
            if(!double.IsFinite(x) || !double.IsFinite(y) || standingHeight<1 || Axis!=BoundaryAxis.Vertical && Axis!=BoundaryAxis.Horizontal)throw new ArgumentException("Invalid traversal body.");
            return Axis==BoundaryAxis.Vertical?x<X && X<x+1 && Y+1>y && Y<y+standingHeight:
                X+1>x && X<x+1 && y<Y && Y<y+standingHeight;
        }
        public bool IntersectsBodyMovement(CellCoord from,CellCoord to,int standingHeight)
        {
            if(standingHeight<1 || Axis!=BoundaryAxis.Vertical && Axis!=BoundaryAxis.Horizontal)throw new ArgumentException("Invalid traversal body.");
            int left=Math.Min(from.X,to.X),right=Math.Max(from.X,to.X)+1;
            int bottom=Math.Min(from.Y,to.Y),top=Math.Max(from.Y,to.Y)+standingHeight;
            return Axis==BoundaryAxis.Vertical?left<X && X<right && Y+1>bottom && Y<top:
                X+1>left && X<right && bottom<Y && Y<top;
        }
    }
    // Only newly solid edges can trap a body. Single closures need no list.
    public readonly struct BoundaryBodyQuery
    {
        private readonly BoundaryCoord? first;
        private readonly List<BoundaryCoord> rest;
        public bool IsEmpty => !first.HasValue;
        public BoundaryBodyQuery(BoundaryCoord edge) { first = edge; rest = null; }

        public BoundaryBodyQuery(Grid grid, IReadOnlyList<BoundaryEdit> edits)
        {
            first = null;
            rest = null;
            if (edits == null) return;
            for (int i = 0; i < edits.Count; i++)
            {
                var edit = edits[i];
                if (!grid.ContainsBoundary(edit.Edge) || !edit.Value.IsSolid || grid.GetBoundary(edit.Edge).IsSolid) continue;
                if (!first.HasValue) first = edit.Edge;
                else
                {
                    rest ??= new List<BoundaryCoord>(edits.Count - 1);
                    rest.Add(edit.Edge);
                }
            }
            rest?.Sort((a, b) => a.X.CompareTo(b.X));
        }

        // Include horizontal edges that extend one cell to the right. The edge owns the exact test.
        private int FirstCandidate(double left)
        {
            int low = 0, high = rest.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (rest[mid].X + 1 <= left) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        public bool IntersectsBody(double x, double y, int standingHeight)
        {
            if (first?.IntersectsBody(x, y, standingHeight) == true) return true;
            if (rest == null) return false;
            for (int i = FirstCandidate(x); i < rest.Count && rest[i].X < x + 1; i++)
                if (rest[i].IntersectsBody(x, y, standingHeight)) return true;
            return false;
        }

        public bool IntersectsBodyMovement(CellCoord from, CellCoord to, int standingHeight)
        {
            if (first?.IntersectsBodyMovement(from, to, standingHeight) == true) return true;
            if (rest == null) return false;
            int right = Math.Max(from.X, to.X) + 1;
            for (int i = FirstCandidate(Math.Min(from.X, to.X)); i < rest.Count && rest[i].X < right; i++)
                if (rest[i].IntersectsBodyMovement(from, to, standingHeight)) return true;
            return false;
        }
    }
    [Flags]
    public enum BoundaryImpact { None = 0, Rooms = 1, Heat = 2, Air = 4, Light = 8, Liquid = 16, All = Rooms | Heat | Air | Light | Liquid }
    public readonly struct BoundaryEdit
    {
        public BoundaryCoord Edge { get; }
        public CellBoundary Value { get; }
        public BoundaryEdit(BoundaryCoord edge, CellBoundary value) { Edge = edge; Value = value; }
    }
    public readonly struct BoundaryDelta
    {
        public BoundaryCoord Edge { get; }
        public CellBoundary Before { get; }
        public CellBoundary After { get; }
        internal BoundaryImpact Impact => (Before.SeparatesRooms != After.SeparatesRooms ? BoundaryImpact.Rooms : 0)
            | (Before.HeatConductance != After.HeatConductance ? BoundaryImpact.Heat : 0)
            | (Before.TransmitsHeatAndAir != After.TransmitsHeatAndAir ? BoundaryImpact.Air : 0)
            | (Before.LightTransmission != After.LightTransmission || Before.IsSolid != After.IsSolid ? BoundaryImpact.Light : 0)
            | (Before.TransmitsLiquid != After.TransmitsLiquid ? BoundaryImpact.Liquid : 0);
        internal BoundaryDelta(BoundaryCoord edge, CellBoundary before, CellBoundary after) { Edge = edge; Before = before; After = after; }
    }
    public readonly struct CellBoundary : IEquatable<CellBoundary>
    {
        // One door marker at walking height owns this opening; upper wall cells
        // remain structural room/environment seals rather than separate doors.
        public const int DoorOpeningHeightCells = 2;
        public BoundaryKind Kind { get; }
        public uint RequiredAccess { get; }
        private readonly BoundaryProfile profile;
        public BoundaryProfile Profile => profile ?? BoundaryProfile.Legacy(Kind);
        public int OpeningHeight => Profile.OpeningHeight;
        public bool ConnectsServices => Profile.ConnectsServices;
        private readonly DoorAdmission admission;
        public DoorAdmission Admission => admission ?? DoorAdmission.Everyone;
        public bool Equals(CellBoundary other) => Kind == other.Kind && RequiredAccess == other.RequiredAccess &&
            Profile.Equals(other.Profile) && Admission.Equals(other.Admission);
        public override bool Equals(object other) => other is CellBoundary boundary && Equals(boundary);
        public override int GetHashCode() => HashCode.Combine(Kind, RequiredAccess, Profile, Admission);
        public CellBoundary WithAdmission(DoorAdmission value) => new(Kind, RequiredAccess, value, ConnectsServices, Profile);
        public CellBoundary WithProfile(BoundaryProfile value) => new(Kind, RequiredAccess, Admission, value?.ConnectsServices ?? false, value ?? throw new ArgumentNullException(nameof(value)));
        public CellBoundary WithDoorOpen(bool open)
        {
            if (Kind != BoundaryKind.ClosedDoor && Kind != BoundaryKind.OpenDoor)
                throw new InvalidOperationException("Only doors can be opened or closed.");
            return new CellBoundary(open ? BoundaryKind.OpenDoor : BoundaryKind.ClosedDoor, RequiredAccess, Admission, ConnectsServices, Profile);
        }
        public bool IsSolid => Kind == BoundaryKind.Wall || Kind == BoundaryKind.ClosedDoor
            || Kind == BoundaryKind.Floor || Kind == BoundaryKind.Roof;
        public bool SupportsAttachment => Kind == BoundaryKind.Wall || Kind == BoundaryKind.Floor || Kind == BoundaryKind.Roof
            || Kind == BoundaryKind.ClosedDoor && Profile.Axis == BoundaryAxis.Horizontal;
        public bool CanOpen => Profile.Kind == BoundaryKind.ClosedDoor && (Kind == BoundaryKind.ClosedDoor || Kind == BoundaryKind.OpenDoor);
        public bool SeparatesRooms => Profile.For(Kind).SeparatesRooms;
        public bool TransmitsLiquid => Profile.For(Kind).TransmitsLiquid;
        internal bool TransmitsHeatAndAir => Profile.For(Kind).TransmitsAir;
        internal double HeatConductance => Profile.For(Kind).HeatConductance;
        internal float LightTransmission => Profile.For(Kind).LightTransmission;
        public CellBoundary(BoundaryKind kind, uint requiredAccess = 0, DoorAdmission admission = null, bool connectsServices = false,BoundaryProfile profile=null)
        {
            if (!Enum.IsDefined(typeof(BoundaryKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            if (requiredAccess != 0 && kind != BoundaryKind.OpenDoor && kind != BoundaryKind.ClosedDoor)
                throw new ArgumentException("Only doors have access requirements.", nameof(requiredAccess));
            if (admission != null && admission.Mode != DoorAdmissionMode.Everyone && kind != BoundaryKind.OpenDoor && kind != BoundaryKind.ClosedDoor)
                throw new ArgumentException("Only doors have admission rules.", nameof(admission));
            if (connectsServices && kind != BoundaryKind.OpenDoor && kind != BoundaryKind.ClosedDoor)
                throw new ArgumentException("Only a door can connect service areas.", nameof(connectsServices));
            if(profile?.Axis==BoundaryAxis.Horizontal && (requiredAccess!=0 || admission!=null && admission.Mode!=DoorAdmissionMode.Everyone || connectsServices))
                throw new ArgumentException("Horizontal openings do not have walking admission metadata.");
            if(profile!=null && (!profile.Matches(kind) || profile.ConnectsServices!=connectsServices))
                throw new ArgumentException("Boundary kind or services differ from its profile.",nameof(profile));
            this.admission = admission;
            Kind = kind;
            RequiredAccess = requiredAccess;
            this.profile=profile ?? BoundaryProfile.Legacy(kind,connectsServices);
        }
    }
}
