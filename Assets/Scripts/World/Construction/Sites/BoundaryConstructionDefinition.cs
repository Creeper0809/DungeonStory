using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public sealed class BoundaryConstructionDefinition : IConstructionBlueprint
    {
        private static readonly Footprint shape = new(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure);
        public string Id { get; }
        public string DisplayName { get; }
        public BoundaryKind Kind { get; }
        public bool ConnectsServices { get; }
        public BoundaryProfile Profile { get; }
        public double HitPoints { get; }
        public BoundaryAxis Axis => Profile.Axis;
        public BuildSpecification Construction { get; }
        public BoundaryConstructionDefinition(string id, string displayName, BoundaryKind kind, BuildSpecification construction, bool connectsServices = false,BoundaryProfile profile=null,double hitPoints=100)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(displayName) ||
                kind != BoundaryKind.Wall && kind != BoundaryKind.Floor && kind != BoundaryKind.Roof && kind != BoundaryKind.ClosedDoor ||
                connectsServices && kind != BoundaryKind.ClosedDoor || !double.IsFinite(hitPoints) || hitPoints<1)
                throw new ArgumentException("Invalid boundary construction definition.");
            Id = id; DisplayName = displayName; Kind = kind; ConnectsServices = connectsServices;
            HitPoints=hitPoints;
            Profile=profile ?? BoundaryProfile.Standard(id,kind,connectsServices);
            if(Profile.Id!=id || Profile.Kind!=kind || Profile.ConnectsServices!=connectsServices)
                throw new ArgumentException("Boundary construction profile differs from its definition.");
            Construction = construction ?? throw new ArgumentNullException(nameof(construction));
        }
        public Footprint ShapeAt(int rotation) => rotation == 0 ? shape : throw new ArgumentOutOfRangeException(nameof(rotation));
    }
}
