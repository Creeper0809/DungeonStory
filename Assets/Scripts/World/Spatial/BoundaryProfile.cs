using System;

namespace DungeonStory.World.Spatial
{
    public readonly struct BoundaryTransmission : IEquatable<BoundaryTransmission>
    {
        public bool SeparatesRooms { get; }
        public bool TransmitsAir { get; }
        public bool TransmitsLiquid { get; }
        public double HeatConductance { get; }
        public float LightTransmission { get; }
        public BoundaryTransmission(bool separatesRooms,bool transmitsAir,bool transmitsLiquid,double heatConductance,float lightTransmission)
        {
            if(!double.IsFinite(heatConductance) || heatConductance<0 || !float.IsFinite(lightTransmission) || lightTransmission<0 || lightTransmission>1)
                throw new ArgumentException("Invalid boundary transmission.");
            SeparatesRooms=separatesRooms;TransmitsAir=transmitsAir;TransmitsLiquid=transmitsLiquid;
            HeatConductance=heatConductance;LightTransmission=lightTransmission;
        }
        public bool Equals(BoundaryTransmission other)=>SeparatesRooms==other.SeparatesRooms && TransmitsAir==other.TransmitsAir &&
            TransmitsLiquid==other.TransmitsLiquid && HeatConductance==other.HeatConductance && LightTransmission==other.LightTransmission;
        public override bool Equals(object other)=>other is BoundaryTransmission value && Equals(value);
        public override int GetHashCode()=>HashCode.Combine(SeparatesRooms,TransmitsAir,TransmitsLiquid,HeatConductance,LightTransmission);
    }

    // Shared immutable geometry and transport rules. The grid owns only each edge's live state.
    public sealed class BoundaryProfile : IEquatable<BoundaryProfile>
    {
        public string Id { get; }
        public BoundaryKind Kind { get; }
        public BoundaryAxis Axis { get; }
        public int OpeningHeight { get; }
        public bool ConnectsServices { get; }
        public BoundaryTransmission Closed { get; }
        public BoundaryTransmission Open { get; }
        private BoundaryProfile opening;
        public BoundaryProfile(string id,BoundaryKind kind,int openingHeight,BoundaryTransmission closed,BoundaryTransmission open,bool connectsServices=false,BoundaryAxis? axis=null)
            :this(id,kind,openingHeight,closed,open,connectsServices,false,axis) { }
        private BoundaryProfile(string id,BoundaryKind kind,int openingHeight,BoundaryTransmission closed,BoundaryTransmission open,bool connectsServices,bool legacy,BoundaryAxis? axis=null)
        {
            var actualAxis=axis ?? (kind==BoundaryKind.Floor || kind==BoundaryKind.Roof?BoundaryAxis.Horizontal:BoundaryAxis.Vertical);
            if(!legacy && string.IsNullOrWhiteSpace(id) || kind!=BoundaryKind.Open && kind!=BoundaryKind.Wall &&
                kind!=BoundaryKind.ClosedDoor && kind!=BoundaryKind.Floor && kind!=BoundaryKind.Roof ||
                (kind==BoundaryKind.ClosedDoor?openingHeight<1:kind==BoundaryKind.Open?openingHeight<0:openingHeight!=0) ||
                connectsServices && kind!=BoundaryKind.ClosedDoor ||
                !Enum.IsDefined(typeof(BoundaryAxis),actualAxis) ||
                kind!=BoundaryKind.Open && kind!=BoundaryKind.ClosedDoor && actualAxis!=(kind==BoundaryKind.Floor || kind==BoundaryKind.Roof?BoundaryAxis.Horizontal:BoundaryAxis.Vertical) ||
                actualAxis==BoundaryAxis.Horizontal && connectsServices)
                throw new ArgumentException("Invalid boundary profile: "+id);
            Id=id;Kind=kind;Axis=actualAxis;OpeningHeight=openingHeight;Closed=closed;Open=open;ConnectsServices=connectsServices;
        }
        public bool Equals(BoundaryProfile other)=>other!=null && Id==other.Id && Kind==other.Kind && Axis==other.Axis && OpeningHeight==other.OpeningHeight &&
            ConnectsServices==other.ConnectsServices && Closed.Equals(other.Closed) && Open.Equals(other.Open);
        public override bool Equals(object other)=>other is BoundaryProfile value && Equals(value);
        public override int GetHashCode()=>HashCode.Combine(Id,Kind,Axis,OpeningHeight,ConnectsServices,Closed,Open);
        internal bool Matches(BoundaryKind kind)=>Kind==(kind==BoundaryKind.OpenDoor?BoundaryKind.ClosedDoor:kind);
        internal BoundaryTransmission For(BoundaryKind kind)=>kind==BoundaryKind.OpenDoor?Open:Closed;

        // An opening preserves its source definition's aperture, with no door, permissions
        // or service partition. Construction keeps the original door separately for rebuilding.
        public BoundaryProfile AsOpening()
        {
            if (Kind == BoundaryKind.Open) return this;
            if (Kind != BoundaryKind.ClosedDoor) throw new InvalidOperationException("Only a doorway defines an aperture.");
            return opening ??= new BoundaryProfile(Id,BoundaryKind.Open,OpeningHeight,empty,empty,false,Id==null,Axis);
        }

        private static readonly BoundaryTransmission empty=new(false,true,true,.2,.12f);
        private static readonly BoundaryTransmission solid=new(true,false,false,.01,0);
        private static readonly BoundaryTransmission closedDoor=new(true,false,false,.04,.025f);
        private static readonly BoundaryTransmission openDoor=new(true,true,true,.2,.55f);
        private static readonly BoundaryProfile passage=new(null,BoundaryKind.Open,0,empty,empty,false,true);
        private static readonly BoundaryProfile wall=new(null,BoundaryKind.Wall,0,solid,solid,false,true);
        private static readonly BoundaryProfile floor=new(null,BoundaryKind.Floor,0,solid,solid,false,true);
        private static readonly BoundaryProfile roof=new(null,BoundaryKind.Roof,0,solid,solid,false,true);
        private static readonly BoundaryProfile door=new(null,BoundaryKind.ClosedDoor,CellBoundary.DoorOpeningHeightCells,closedDoor,openDoor,false,true);
        private static readonly BoundaryProfile serviceDoor=new(null,BoundaryKind.ClosedDoor,CellBoundary.DoorOpeningHeightCells,closedDoor,openDoor,true,true);
        internal static BoundaryProfile Legacy(BoundaryKind kind,bool connectsServices=false)=>kind switch
        {
            BoundaryKind.Open=>passage,BoundaryKind.Wall=>wall,BoundaryKind.Floor=>floor,BoundaryKind.Roof=>roof,
            BoundaryKind.ClosedDoor or BoundaryKind.OpenDoor=>connectsServices?serviceDoor:door,
            _=>throw new ArgumentOutOfRangeException(nameof(kind))
        };
        // Compatibility for direct construction definitions; authored content supplies a profile explicitly.
        public static BoundaryProfile Standard(string id,BoundaryKind kind,bool connectsServices=false)
        {
            var source=Legacy(kind,connectsServices);
            return new(id,source.Kind,source.OpeningHeight,source.Closed,source.Open,connectsServices);
        }
    }
}
