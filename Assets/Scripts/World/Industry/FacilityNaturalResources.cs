using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Liquids;
namespace DungeonStory.World.Industry
{
    public sealed class FacilityExtractionDefinition
    {
        public string SiteDefinition { get; }
        public string ResourceKind { get; }
        public CellCoord SourceOffset { get; }
        public FacilityExtractionDefinition(string siteDefinition,string resourceKind,CellCoord sourceOffset)
        {
            if(string.IsNullOrWhiteSpace(siteDefinition)||string.IsNullOrWhiteSpace(resourceKind))throw new ArgumentException("Invalid extraction definition.");
            SiteDefinition=siteDefinition;ResourceKind=resourceKind;SourceOffset=sourceOffset;
        }
    }
    public enum FacilityLiquidSource { Terrain, Tank, ResourceSite }
    public sealed class FacilityLiquidTransferDefinition
    {
        public string FluidKind { get; }
        public CellCoord SourceOffset { get; }
        public CellCoord OutletOffset { get; }
        public double UnitsPerSecond { get; }
        public bool TerrainOutlet { get; }
        public string Origin { get; }
        public string Quality { get; }
        public FacilityLiquidSource Source { get; }
        public string SiteDefinition { get; }
        public FacilityLiquidTransferDefinition(string fluidKind,CellCoord sourceOffset,CellCoord outletOffset,double unitsPerSecond,bool terrainOutlet=false,string origin=null,string quality=null,FacilityLiquidSource source=FacilityLiquidSource.Terrain,string siteDefinition=null)
        {
            if(string.IsNullOrWhiteSpace(fluidKind)||!double.IsFinite(unitsPerSecond)||unitsPerSecond<=0)throw new ArgumentException("Invalid liquid transfer definition.");
            if (source != FacilityLiquidSource.Terrain && source != FacilityLiquidSource.Tank && source != FacilityLiquidSource.ResourceSite || source == FacilityLiquidSource.Tank && !terrainOutlet)
                throw new ArgumentException("Tank transfer requires a terrain outlet.");
            FluidKind=fluidKind;SourceOffset=sourceOffset;OutletOffset=outletOffset;UnitsPerSecond=unitsPerSecond;TerrainOutlet=terrainOutlet;Origin=origin;Quality=quality;
            if (source == FacilityLiquidSource.ResourceSite && (terrainOutlet || string.IsNullOrWhiteSpace(siteDefinition)) ||
                source != FacilityLiquidSource.ResourceSite && siteDefinition != null)
                throw new ArgumentException("A groundwater pump requires a typed source and tank outlet.");
            Source=source;SiteDefinition=siteDefinition;
        }
    }
    public sealed partial class FacilitySimulation
    {
        public void BindWaterBank(Predicate<CellCoord> isBank) => Facilities.BindWaterBank(isBank);
        public void BindNaturalResources(IResourceExtraction extraction,ILiquidTransfer liquids)=>Facilities.BindNaturalResources(extraction,liquids);
    }
    public sealed partial class FacilitySystem
    {
        private readonly List<ResourceExtractionRequest> extractionRequests=new();
        private readonly List<FacilityNode> extractionConsumers=new();
        private double[] extractionGrants=Array.Empty<double>();
        private IResourceExtraction naturalResources;
        private ILiquidTransfer terrainLiquids;
        private Predicate<CellCoord> waterBank;
        internal void BindWaterBank(Predicate<CellCoord> isBank)
        {
            if (waterBank != null) throw new InvalidOperationException("Water-bank query already bound.");
            waterBank = isBank ?? throw new ArgumentNullException(nameof(isBank));
        }
        public bool TryReadProductionBank(string facility, out CellCoord stand, out string assignedWorker)
        {
            stand = default;
            assignedWorker = null;
            if (facility == null || !TryGet(facility, out var node) || !node.Definition.RequiresWaterBank ||
                !node.TryGetWaterBank(out stand)) return false;
            assignedWorker = node.ProductionWorker;
            return true;
        }

        internal bool TryGetWaterBank(FacilityDefinition definition, CellCoord origin, int rotation, out CellCoord stand)
        {
            if (waterBank == null) throw new InvalidOperationException("Water-bank query is not bound.");
            var shape = definition.ShapeAt(rotation);
            stand = default;
            bool found = false;
            for (int i = 0; i < shape.Count; i++)
            {
                var offset = shape.GetOffset(i);
                var cell = new CellCoord(origin.X + offset.X, origin.Y + offset.Y);
                if (found && (cell.Y > stand.Y || cell.Y == stand.Y && cell.X >= stand.X)) continue;
                if (!waterBank(cell)) continue;
                stand = cell;
                found = true;
            }
            return found;
        }
        internal void BindNaturalResources(IResourceExtraction extraction,ILiquidTransfer liquids)
        {
            if(naturalResources!=null||terrainLiquids!=null)throw new InvalidOperationException("Natural resources already bound.");
            naturalResources=extraction??throw new ArgumentNullException(nameof(extraction));
            terrainLiquids=liquids??throw new ArgumentNullException(nameof(liquids));
        }
        private void PrepareNaturalResources(double seconds)
        {
            extractionRequests.Clear();extractionConsumers.Clear();
            if(seconds==0)return;
            foreach(var node in processors)
            {
                node.ExtractionUnits=0;
                var feature=node.Definition.Extraction;
                if (feature == null && node.Definition.LiquidTransfer is { Source: FacilityLiquidSource.ResourceSite } pump)
                {
                    if (naturalResources == null) throw new InvalidOperationException("Resource extraction is not bound.");
                    var inlet = node.Definition.WorldCell(node.Cell,node.Rotation,pump.SourceOffset);
                    if (naturalResources.TryFind(inlet,pump.SiteDefinition,out var waterSite))
                    {
                        double needed = node.PrepareGroundwater(seconds);
                        if (needed > 0) { extractionRequests.Add(new ResourceExtractionRequest(waterSite,node.Id,needed));extractionConsumers.Add(node); }
                    }
                }
                if(feature==null)continue;
                if(naturalResources==null)throw new InvalidOperationException("Resource extraction is not bound.");
                var cell=node.Definition.WorldCell(node.Cell,node.Rotation,feature.SourceOffset);
                if(!naturalResources.TryFind(cell,feature.SiteDefinition,out var site))continue;
                double demand=node.PrepareExtraction(seconds);
                if(demand<=0)continue;
                extractionRequests.Add(new ResourceExtractionRequest(site,node.Id,demand));extractionConsumers.Add(node);
            }
            if(naturalResources==null)return;
            if(extractionGrants.Length<extractionRequests.Count)Array.Resize(ref extractionGrants,Math.Max(4,extractionRequests.Count*2));
            naturalResources.Allocate(seconds,extractionRequests,extractionGrants.AsSpan(0,extractionRequests.Count));
            for(int i=0;i<extractionRequests.Count;i++)extractionConsumers[i].ApplyExtractionGrant(extractionGrants[i]);
        }
        internal ILiquidTransfer TerrainLiquids=>terrainLiquids;
        public bool TrySetDrainageLevels(string id, double startDepth, double stopDepth)
        {
            if (!TryGet(id, out var node) || !node.TrySetDrainageLevels(startDepth, stopDepth)) return false;
            OperationChanged(); return true;
        }
    }
    internal sealed partial class FacilityNode
    {
        internal bool TryGetWaterBank(out CellCoord stand) => owner.TryGetWaterBank(Definition, Cell, Rotation, out stand);
        internal bool HasProductionWater => !Definition.RequiresWaterBank || TryGetWaterBank(out _);
        private Func<bool> pumpReceiverCommit;
        private Func<double, bool> pollutedPumpCommit, pollutedDischargeCommit;
        private readonly DrainageController drainage;
        private int pendingPumpOfferUnits;
        private bool CommitPollutedDischarge(double mass)
        {
            var f = Definition.LiquidTransfer;
            if (owner.TerrainLiquids is ILiquidPollutionTransfer polluted)
                return polluted.TryDeposit(Definition.WorldCell(Cell, Rotation, f.OutletOffset), f.FluidKind, pendingPumpOfferUnits, mass);
            return mass == 0 && CommitTerrainDischarge();
        }
        private bool CommitPollutedPump(double mass)
        {
            var f = Definition.LiquidTransfer;
            return TryFillFluid(f.FluidKind, pendingPumpOfferUnits, f.Origin, f.Quality, mass);
        }
        private bool CommitTerrainDischarge()
        {
            var transfer = Definition.LiquidTransfer;
            return owner.TerrainLiquids.TryDeposit(Definition.WorldCell(Cell, Rotation, transfer.OutletOffset), transfer.FluidKind, pendingPumpOfferUnits);
        }
        internal DrainageControlView? Drainage
        {
            get
            {
                if (drainage == null) return null;
                var source = Definition.WorldCell(Cell, Rotation, Definition.LiquidTransfer.SourceOffset);
                var liquid = owner.TerrainLiquids;
                return new DrainageControlView(drainage, source, liquid == null ? 0 : (double)liquid.UnitsAt(source) / liquid.CapacityPerCell, (float)WorkPowerFraction);
            }
        }
        internal bool TrySetDrainageLevels(double start, double stop) => drainage?.TryConfigure(start, stop) == true;
        internal void RestoreDrainage(bool present, double start, double stop, bool calling, int version)
        {
            if (version < 95) return;
            if (present != (drainage != null) || !present && (start != 0 || stop != 0 || calling))
                throw new ArgumentException("Saved drainage control differs from facility: " + Id);
            if (present) drainage.Restore(start, stop, calling);
        }
        private bool CommitPumpOffer()
        {
            var f=Definition.LiquidTransfer;
            return pendingPumpOfferUnits>0 && TryFillFluid(f.FluidKind,pendingPumpOfferUnits,f.Origin,f.Quality);
        }
        internal double ExtractionUnits;
        internal double PumpRemainder { get; private set; }
        internal void RestorePumpRemainder(double value)
        {
            if(!double.IsFinite(value)||value<0||value>=1||Definition.LiquidTransfer==null&&value!=0)throw new ArgumentException("Invalid pump conversion remainder.");
            PumpRemainder=value;
        }
        internal double PrepareGroundwater(double seconds)
        {
            if (!Operational || WorkPowerFraction <= 0 || seconds <= 0) return 0;
            return Math.Min(Math.Max(0,Definition.FluidCapacity-FluidUnits),Definition.LiquidTransfer.UnitsPerSecond*seconds*WorkPowerFraction);
        }
        internal double PrepareExtraction(double seconds)
        {
            production?.ReconsiderWorker();
            return Operational&&WorkPowerFraction>0&&production!=null?production.PrepareExtraction(seconds*WorkPowerFraction):0;
        }
        internal void ApplyExtractionGrant(double units)=>ExtractionUnits=units;
        internal bool SupportsStaffedIntake(FacilityRecipe recipe) => Definition.RequiresProductionResident &&
            Definition.LiquidTransfer is { TerrainOutlet: false } transfer && recipe != null && recipe.Fluid == transfer.FluidKind;
        internal int AvailableIntakeFluid(string kind, int maximum)
        {
            int low = 0, high = Math.Min(FluidUnits, maximum);
            while (low < high)
            {
                int middle = low + (high - low + 1) / 2;
                if (exchange.Availability(default, default, kind, middle) == DungeonStory.World.Inventory.StockExchangeAvailability.Ready) low = middle;
                else high = middle - 1;
            }
            return low;
        }
        internal bool CanSupplyIntake(FacilityRecipe recipe)
        {
            if (!SupportsStaffedIntake(recipe)) return false;
            var transfer = Definition.LiquidTransfer;
            int needed = Math.Max(0, recipe.FluidUnits - AvailableIntakeFluid(recipe.Fluid, recipe.FluidUnits));
            if (needed == 0) return true;
            if (owner.TerrainLiquids is not { } liquid) return false;
            var source = Definition.WorldCell(Cell, Rotation, transfer.SourceOffset);
            int available = liquid.FluidAt(source) == recipe.Fluid ? liquid.UnitsAt(source) : 0;
            return (drainage?.ReadAvailable(available, liquid.CapacityPerCell) ?? available) >= needed;
        }
        private double ProcessLiquidTransfer(double seconds)
        {
            var f=Definition.LiquidTransfer;
            if(f==null)return 0;
            // A resource-site pump fills from its own site; only terrain and tank transfers touch terrain liquid.
            bool fromSite = f.Source == FacilityLiquidSource.ResourceSite;
            var liquid = fromSite ? null : owner.TerrainLiquids ?? throw new InvalidOperationException("Terrain liquid transfer is not bound.");
            var source=Definition.WorldCell(Cell,Rotation,f.SourceOffset);
            var outlet=Definition.WorldCell(Cell,Rotation,f.OutletOffset);
            int available = fromSite ? int.MaxValue : f.Source == FacilityLiquidSource.Tank ? AvailableIntakeFluid(f.FluidKind, FluidUnits) :
                liquid.FluidAt(source) == f.FluidKind ? liquid.UnitsAt(source) : 0;
            if (drainage != null && !fromSite) available = drainage.Available(available, liquid.CapacityPerCell);
            if(!Operational||WorkPowerFraction<=0||seconds<=0){PumpRemainder=0;return 0;}
            int capacity=f.TerrainOutlet?liquid.DepositCapacity(outlet, f.FluidKind):Math.Max(0,Definition.FluidCapacity-FluidUnits);
            if (Definition.RequiresProductionResident && f.Source == FacilityLiquidSource.Terrain && !f.TerrainOutlet)
            {
                production?.ReconsiderWorker();
                capacity = Math.Min(capacity, production?.IntakeDemand ?? 0);
            }
            if(capacity<=0||available<=0){PumpRemainder=0;return 0;}
            double offer=(f.Source == FacilityLiquidSource.ResourceSite ? ExtractionUnits : f.UnitsPerSecond*seconds*WorkPowerFraction)+PumpRemainder;
            int units=(int)Math.Min(Math.Min(capacity,available),Math.Floor(offer));
            PumpRemainder=offer>=Math.Min(capacity,available)?0:offer-Math.Floor(offer);
            if(units<=0)return 0;
            bool accepted;
            if (f.Source == FacilityLiquidSource.ResourceSite)
            {
                accepted=TryFillFluid(f.FluidKind,units,f.Origin,f.Quality);
                if (accepted) owner.OperationChanged();
            }
            else if(f.TerrainOutlet && f.Source == FacilityLiquidSource.Terrain)accepted=liquid.TryMove(source,outlet,units);
            else
            {
                if(pendingPumpOfferUnits!=0)throw new InvalidOperationException("Reentrant pump receiver transaction.");
                pendingPumpOfferUnits=units;
                try
                {
                    accepted=f.Source == FacilityLiquidSource.Tank
                        ? fluids.TryDrainIf(f.FluidKind, units, pollutedDischargeCommit ??= CommitPollutedDischarge)
                        : liquid is ILiquidPollutionTransfer polluted
                            ? polluted.TryWithdraw(source, f.FluidKind, units, pollutedPumpCommit ??= CommitPollutedPump)
                            : liquid.TryWithdraw(source, f.FluidKind, units,pumpReceiverCommit??=CommitPumpOffer);
                    if (accepted) owner.OperationChanged();
                }
                finally {pendingPumpOfferUnits=0;}
            }
            if(!accepted){PumpRemainder=0;return 0;}
            if (drainage != null && !fromSite) drainage.Available(liquid.UnitsAt(source), liquid.CapacityPerCell);
            return Math.Min(seconds,units/f.UnitsPerSecond);
        }
    }
}
