using ConstructionSite = DungeonStory.World.Construction.ConstructionSite<DungeonStory.World.Construction.IConstructionBlueprint>;
using DungeonStory.World.Inventory;
using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public readonly struct ConstructionSiteSnapshot
    {
        public string Id { get; }
        public CellCoord Cell { get; }
        public IConstructionBlueprint Definition { get; }
        public BoundaryCoord? Boundary { get; }
        public int Rotation { get; }
        public bool IsCancelled { get; }
        public ConstructionProjectKind Kind { get; }
        private readonly BuildSpecification specification;
        public double WorkDone { get; }
        public double WorkRequired => specification?.Seconds ?? 0;
        public ConstructionStage CurrentStage => specification.StageAt(WorkDone);
        public InventorySnapshot Delivered { get; }
        public IReadOnlyList<string> MaterialItems => specification.Items;

        internal ConstructionSiteSnapshot(ConstructionSite site, BoundaryCoord? boundary = null)
        {
            Id = site.Id; Cell = site.Cell; Definition = site.Definition; Rotation = site.Rotation;
            IsCancelled = site.IsCancelled; WorkDone = site.WorkDone; Delivered = site.Delivered;
            Kind = site.Kind; specification = site.Specification; Boundary = boundary;
        }
        public int Consumed(string item) => specification.ConsumedAt(item, WorkDone);
        public int RemainingNeed(string item)
        {
            if (Definition == null || IsCancelled || item == null) return 0;
            return specification.Quantity(item) - Consumed(item) - Delivered.Count(item);
        }
    }

    public readonly struct ConstructionSupplySnapshot
    {
        public string Id { get; }
        public CellCoord Cell { get; }
        public bool IsStockpile { get; }
        public InventorySnapshot Inventory { get; }

        internal ConstructionSupplySnapshot(ConstructionSupply supply)
        { Id = supply.Id; Cell = supply.Cell; IsStockpile = supply.IsStockpile; Inventory = supply.Inventory; }
    }

    public readonly struct GroundNodeSnapshot
    {
        public CellCoord Cell { get; }
        public string DefinitionId { get; }
        public bool ExcavatesTerrain { get; }
        public string Item { get; }
        public int Units { get; }
        public int OrderedUnits { get; }
        internal double PartialYield { get; }
        public string OrderGroup { get; }
        public bool Roams { get; }
        public WildlifeSnapshot Wildlife { get; }
        public bool Swims { get; }
        public double SwimDuration { get; }
        public int PreviousHeading { get; }
        public CellCoord PreviousCell { get; }
        public double MovedAt { get; }
        public double GrowthRemaining { get; }
        internal GroundNodeSnapshot(IHarvestNode node)
        {
            Wildlife = new WildlifeSnapshot(node.Wild);
            OrderGroup = node.Definition.OrderGroup;
            Roams = node.Definition.Life?.RoamSeconds > 0;
            SwimDuration = node.SwimDuration;
            PreviousHeading = node.PreviousHeading;
            Swims = node.Definition.Life?.Swims == true;
            PreviousCell = node.PreviousCell; MovedAt = node.MovedAt;
            GrowthRemaining = Math.Max(0, (node.Definition.Life?.GrowthSeconds ?? 0) - node.GrowthElapsed);
            Cell = node.Cell; DefinitionId = node.Definition.Id; Item = node.Item; Units = node.Units; OrderedUnits = node.OrderedUnits; PartialYield = node.PartialYield; ExcavatesTerrain = node.Definition.ExcavatesTerrain; }
    }
}
