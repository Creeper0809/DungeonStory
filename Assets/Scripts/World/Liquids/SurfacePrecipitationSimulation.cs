using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Liquids
{
    public interface ISurfacePrecipitationQuery
    {
        long Revision { get; }
        IReadOnlyList<CellCoord> SnowCells { get; }
        IReadOnlyList<CellCoord> IceCells { get; }
        string FluidKind { get; }
        double SnowWaterEquivalentAt(CellCoord cell);
        float SnowDepthAt(CellCoord cell);
        double IceWaterEquivalentAt(CellCoord cell);
        double IceCoverageAt(CellCoord cell);
        double IcePollutionMassAt(CellCoord cell);
        double RetainedPollutionMass { get; }
        // Surface water credit: rejected/fractional rain and the final fractional snowmelt.
        double RetainedRainUnits { get; }
        double OverflowUnits { get; }
    }

    // All stored quantities are water-equivalent liquid units, including fractional input.
    public sealed class SurfacePrecipitationSimulation
    {
        private readonly WorldGrid grid;
        private readonly ILiquidTransfer water;
        private readonly Dictionary<CellCoord, Amount> amounts = new Dictionary<CellCoord, Amount>();
        private readonly List<CellCoord> active = new List<CellCoord>();
        private readonly List<CellCoord> snowCells = new List<CellCoord>();
        private readonly List<CellCoord> iceCells = new List<CellCoord>();
        private readonly int[] surfaces;
        private long topology = -1, revision;
        private double overflow;
        public SurfacePrecipitationDefinition Definition { get; }
        public ISurfacePrecipitationQuery Query { get; }
        private struct Amount { internal double snow, rain, melt, ice,icePollution,rainPollution,freezeWork,drainWork; }
        public SurfacePrecipitationSimulation(WorldGrid grid, ILiquidTransfer water, SurfacePrecipitationDefinition definition)
        {
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            this.water = water ?? throw new ArgumentNullException(nameof(water));
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            if (!water.TryReadMaterial(definition.FluidKind, out _))
                throw new ArgumentException("Precipitation requires a registered liquid kind.", nameof(definition));
            surfaces = new int[grid.Width]; Query = new Reader(this);
        }
        private bool Supports(int x, int y) => !grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)).TransmitsLiquid ||
            y > 0 && grid.TryGetCell(new CellCoord(x, y - 1), out var below) && below.Area == CellArea.Blocked;
        private bool CanDrainNaturally(CellCoord cell)
        {
            if (!grid.TryGetCell(cell, out var data) || data.Area != CellArea.Exterior) return false;
            bool openEdge = (cell.X == 0 && grid.GetBoundary(new BoundaryCoord(0, cell.Y, BoundaryAxis.Vertical)).TransmitsLiquid) ||
                (cell.X == grid.Width - 1 && grid.GetBoundary(new BoundaryCoord(grid.Width, cell.Y, BoundaryAxis.Vertical)).TransmitsLiquid);
            if (openEdge) return true;
            // Permeable unpaved natural terrain absorbs surface rainwater; built roofs/floors and indoor basins never drain here.
            if (!grid.GetBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal)).TransmitsLiquid) return false;
            return cell.Y > 0 && grid.TryGetCell(new CellCoord(cell.X, cell.Y - 1), out var below) &&
                below.Area == CellArea.Blocked && below.IsNaturalTerrain;
        }
        private int Landing(int x, int start)
        {
            for (int y = start; y >= 0; y--)
            {
                if (grid.TryGetCell(new CellCoord(x, y), out var cell) && cell.Area == CellArea.Blocked) return -1;
                if (Supports(x, y)) return y;
            }
            return -1;
        }
        private void RefreshTopology()
        {
            if (topology == grid.Revision) return;
            for (int x = 0; x < grid.Width; x++)
                surfaces[x] = grid.GetBoundary(new BoundaryCoord(x, grid.Height, BoundaryAxis.Horizontal)).TransmitsLiquid
                    ? Landing(x, grid.Height - 1) : -1;
            bool snowMoved = false;
            active.Clear(); active.AddRange(amounts.Keys);
            foreach (var cell in active)
            {
                int y = Landing(cell.X, cell.Y);
                // A newly built solid may enclose existing snow; preserve it until space is available.
                if (y < 0 || y == cell.Y) continue;
                var destination = new CellCoord(cell.X, y); var source = amounts[cell];
                snowMoved |= source.snow > 0;
                amounts.TryGetValue(destination, out var target);
                target.snow += source.snow; target.rain += source.rain; target.melt += source.melt;
                target.ice+=source.ice;target.icePollution+=source.icePollution;target.rainPollution+=source.rainPollution;
                amounts[destination] = target; amounts.Remove(cell);
            }
            topology = grid.Revision; revision++;
            if (snowMoved) RefreshSnowCells();
            RefreshIceCells();
        }
        public bool CanFreezeSurface(CellCoord cell,double maximumUnits)
        {
            if(!Definition.FreezingEnabled || !grid.Contains(cell) || !Supports(cell.X,cell.Y) || !grid.TryGetCell(cell,out var data) ||
                data.Area==CellArea.Blocked || !double.IsFinite(maximumUnits) || maximumUnits<=0)return false;
            amounts.TryGetValue(cell,out var value);
            double allowance=Math.Min(maximumUnits,Math.Max(0,Definition.MaximumSurfaceIceUnits-value.ice));
            return Math.Min(value.rain,allowance)>0 || allowance>=1 && water.FluidAt(cell)==Definition.FluidKind && water.UnitsAt(cell)>0;
        }
        public bool TryFreezeSurface(CellCoord cell,double maximumUnits)
            =>TryFreezeSurface(cell,maximumUnits,true);
        private bool TryFreezeSurface(CellCoord cell,double maximumUnits,bool refreshIndex)
        {
            if(!CanFreezeSurface(cell,maximumUnits))return false;
            RefreshTopology();amounts.TryGetValue(cell,out var value);
            double allowance=Math.Min(maximumUnits,Math.Max(0,Definition.MaximumSurfaceIceUnits-value.ice));
            double retained=Math.Min(value.rain,allowance);
            if(retained>0)
            {
                double mass=value.rainPollution*(retained/value.rain);
                value.rain-=retained;value.rainPollution=Math.Max(0,value.rainPollution-mass);if(value.rain==0)value.rainPollution=0;
                value.ice+=retained;value.icePollution+=mass;allowance-=retained;
            }
            int units=(int)Math.Min(int.MaxValue,Math.Min(water.UnitsAt(cell),Math.Floor(allowance)));
            bool withdrawn=false;
            if(units>0 && water.FluidAt(cell)==Definition.FluidKind)
            {
                if(water is ILiquidPollutionTransfer polluted)
                    withdrawn=polluted.TryWithdraw(cell,Definition.FluidKind,units,mass=>{value.ice+=units;value.icePollution+=mass;return true;});
                else withdrawn=water.TryWithdraw(cell,Definition.FluidKind,units,()=>{value.ice+=units;return true;});
            }
            if(retained==0 && !withdrawn)return false;
            amounts[cell]=value;revision++;if(refreshIndex)RefreshIceCells();return true;
        }
        public void Advance(double gameSeconds, WeatherReading weather, Func<CellCoord, float> temperature)
        {
            if (!double.IsFinite(gameSeconds) || gameSeconds < 0) throw new ArgumentOutOfRangeException(nameof(gameSeconds));
            if (temperature == null) throw new ArgumentNullException(nameof(temperature));
            if (!float.IsFinite(weather.PrecipitationIntensity) || weather.PrecipitationIntensity < 0 || weather.PrecipitationIntensity > 1 ||
                weather.Kind != WeatherKind.Clear && weather.Kind != WeatherKind.Rain && weather.Kind != WeatherKind.Snow)
                throw new ArgumentException("Invalid weather.", nameof(weather));
            RefreshTopology(); if (gameSeconds == 0) return;
            double rain = weather.Kind == WeatherKind.Rain ? gameSeconds * weather.PrecipitationIntensity * Definition.RainUnitsPerSecond : 0;
            double snow = weather.Kind == WeatherKind.Snow ? gameSeconds * weather.PrecipitationIntensity * Definition.SnowUnitsPerSecond : 0;
            if (!double.IsFinite(rain + snow)) throw new ArgumentOutOfRangeException(nameof(gameSeconds));
            if (rain + snow == 0 && amounts.Count == 0 &&
                ((!Definition.FreezingEnabled && Definition.NaturalDrainageUnitsPerSecond <= 0) || water.OccupiedCells.Count == 0)) return;
            bool changed = rain + snow > 0, snowMembershipChanged = false,iceChanged=false;
            if (rain + snow > 0)
                for (int x = 0; x < grid.Width; x++)
                {
                    if (surfaces[x] < 0) { overflow += rain + snow; continue; }
                    var cell = new CellCoord(x, surfaces[x]); amounts.TryGetValue(cell, out var value);
                    snowMembershipChanged |= snow > 0 && value.snow == 0;
                    value.rain += rain; value.snow += snow; amounts[cell] = value;
                }
            active.Clear(); active.AddRange(amounts.Keys);
            if(Definition.FreezingEnabled || Definition.NaturalDrainageUnitsPerSecond > 0)foreach(var cell in water.OccupiedCells)
                if(!amounts.ContainsKey(cell) && ((Definition.FreezingEnabled && Supports(cell.X,cell.Y)) ||
                    (Definition.NaturalDrainageUnitsPerSecond > 0 && water.FluidAt(cell)==Definition.FluidKind && CanDrainNaturally(cell))))active.Add(cell);
            foreach (var cell in active)
            {
                amounts.TryGetValue(cell,out var value);
                var before = value;
                float degrees = temperature(cell);
                if (!float.IsFinite(degrees)) throw new ArgumentException("Surface temperature is not finite.", nameof(temperature));
                if(Definition.FreezingEnabled && degrees<=Definition.FreezeTemperature)
                {
                    value.freezeWork=Math.Min(Definition.MaximumSurfaceIceUnits,value.freezeWork+gameSeconds*Definition.FreezeUnitsPerSecond);amounts[cell]=value;
                    double iceBefore=value.ice;
                    TryFreezeSurface(cell,value.freezeWork,false);amounts.TryGetValue(cell,out value);
                    value.freezeWork=Math.Max(0,value.freezeWork-(value.ice-iceBefore));
                }
                else value.freezeWork=0;
                if(degrees>Definition.MeltTemperature && value.ice>0)
                {
                    double thaw=Math.Min(value.ice,gameSeconds*Definition.MeltUnitsPerSecond);
                    double mass=value.icePollution*(thaw/value.ice);
                    value.ice-=thaw;value.icePollution=Math.Max(0,value.icePollution-mass);value.rain+=thaw;value.rainPollution+=mass;
                    if(value.ice==0)value.icePollution=0;
                }
                double available = degrees > Definition.MeltTemperature
                    ? Math.Min(value.snow, value.melt + gameSeconds * Definition.MeltUnitsPerSecond) : 0;
                int melted = Deposit(cell, available);
                value.snow = Math.Max(0, value.snow - melted);
                double remainingAllowance = Math.Max(0, available - melted);
                // Liquid transfer uses whole units. Preserve the final sub-unit melt as surface
                // water credit so it can combine with later rain/melt instead of remaining snow.
                if (degrees > Definition.MeltTemperature && value.snow > 0 && value.snow < 1 &&
                    remainingAllowance >= value.snow)
                {
                    value.rain += value.snow;
                    value.snow = 0;
                }
                value.melt = degrees > Definition.MeltTemperature ? Math.Min(value.snow, remainingAllowance) : 0;
                if (Definition.NaturalDrainageUnitsPerSecond > 0 && degrees > Definition.MeltTemperature && CanDrainNaturally(cell))
                {
                    double drainBudget = gameSeconds * Definition.NaturalDrainageUnitsPerSecond;
                    if (value.rain > 0 && drainBudget > 0)
                    {
                        double absorbed = Math.Min(value.rain, drainBudget);
                        double mass = value.rainPollution * (absorbed / value.rain);
                        value.rain = Math.Max(0, value.rain - absorbed);
                        value.rainPollution = value.rain == 0 ? 0 : Math.Max(0, value.rainPollution - mass);
                        drainBudget -= absorbed;
                    }
                    if (water.FluidAt(cell) == Definition.FluidKind && water.UnitsAt(cell) > 0)
                    {
                        value.drainWork += drainBudget;
                        int drainUnits = (int)Math.Min(int.MaxValue, Math.Min(water.UnitsAt(cell), Math.Floor(value.drainWork + 1e-10)));
                        if (drainUnits > 0)
                        {
                            bool drained = water is ILiquidPollutionTransfer polluted
                                ? polluted.TryWithdraw(cell, Definition.FluidKind, drainUnits, _ => true)
                                : water.TryWithdraw(cell, Definition.FluidKind, drainUnits, () => true);
                            if (drained) { value.drainWork = Math.Max(0, value.drainWork - drainUnits); changed = true; }
                        }
                        if (water.UnitsAt(cell) == 0) value.drainWork = 0;
                    }
                    else value.drainWork = 0;
                }
                else value.drainWork = 0;
                int deposited=Deposit(cell,value.rain,value.rain>0?value.rainPollution/value.rain:0);
                if(deposited>0){value.rainPollution=Math.Max(0,value.rainPollution*(1-deposited/value.rain));value.rain=Math.Max(0,value.rain-deposited);if(value.rain==0)value.rainPollution=0;}
                changed |= value.snow != before.snow || value.rain != before.rain || value.ice!=before.ice;
                iceChanged|=value.ice!=before.ice;
                snowMembershipChanged |= before.snow > 0 && value.snow == 0;
                if (value.snow == 0 && value.rain == 0 && value.ice==0 && (value.freezeWork==0 || water.UnitsAt(cell)==0) &&
                    (value.drainWork==0 || water.UnitsAt(cell)==0)) amounts.Remove(cell);
                else amounts[cell] = value;
            }
            if (changed)revision++;
            if(iceChanged)RefreshIceCells();
            if (snowMembershipChanged) RefreshSnowCells();
        }
        private int Deposit(CellCoord cell, double offered,double pollutionPerUnit=0)
        {
            int total = 0;
            for (int y = cell.Y; offered >= 1 - 1e-10 && y < grid.Height; y++)
            {
                if (y > cell.Y && !grid.GetBoundary(new BoundaryCoord(cell.X, y, BoundaryAxis.Horizontal)).TransmitsLiquid) break;
                var destination = new CellCoord(cell.X, y);
                if (!grid.TryGetCell(destination, out var data) || data.Area == CellArea.Blocked) break;
                int units = (int)Math.Min(Math.Min(Math.Floor(offered + 1e-10), int.MaxValue - total), water.DepositCapacity(destination, Definition.FluidKind));
                bool accepted=units>0 && (water is ILiquidPollutionTransfer polluted
                    ? polluted.TryDeposit(destination,Definition.FluidKind,units,pollutionPerUnit*units)
                    : pollutionPerUnit==0 && water.TryDeposit(destination,Definition.FluidKind,units));
                if (accepted) { total += units; offered -= units; }
                if (total == int.MaxValue) break;
            }
            return total;
        }
        private void RefreshSnowCells()
        {
            snowCells.Clear(); foreach (var entry in amounts) if (entry.Value.snow > 0) snowCells.Add(entry.Key);
            snowCells.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        }
        private void RefreshIceCells()
        {
            iceCells.Clear();foreach(var entry in amounts)if(entry.Value.ice>0)iceCells.Add(entry.Key);
            iceCells.Sort((a,b)=>a.Y!=b.Y?a.Y.CompareTo(b.Y):a.X.CompareTo(b.X));
        }
        [Serializable] private sealed class Saved
        { public int version, width, height; public double overflow; public Entry[] cells; }
        [Serializable] private sealed class Entry
        { public int x, y; public double snow, rain, melt,ice,icePollution,rainPollution; }
        public string CaptureCheckpoint()
        {
            var entries = new List<Entry>();
            foreach (var pair in amounts) if(pair.Value.snow+pair.Value.rain+pair.Value.ice>0)entries.Add(new Entry { x = pair.Key.X, y = pair.Key.Y,
                snow = pair.Value.snow, rain = pair.Value.rain, melt = pair.Value.melt,ice=pair.Value.ice,icePollution=pair.Value.icePollution,rainPollution=pair.Value.rainPollution });
            entries.Sort((a,b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
            return JsonUtility.ToJson(new Saved { version = 2, width = grid.Width, height = grid.Height, overflow = overflow, cells = entries.ToArray() });
        }
        public void RestoreCheckpoint(string checkpoint)
        {
            Saved saved;
            try { saved = JsonUtility.FromJson<Saved>(checkpoint); }
            catch (Exception error) { throw new ArgumentException("Malformed precipitation checkpoint.", nameof(checkpoint), error); }
            if (saved == null || saved.version != 1 && saved.version!=2 || saved.width != grid.Width || saved.height != grid.Height ||
                !double.IsFinite(saved.overflow) || saved.overflow < 0 || saved.cells == null || saved.cells.Length > grid.CellCount)
                throw new ArgumentException("Invalid precipitation checkpoint.", nameof(checkpoint));
            var staged = new Dictionary<CellCoord, Amount>();
            foreach (var entry in saved.cells)
            {
                if (entry == null) throw new ArgumentException("Null precipitation cell.", nameof(checkpoint));
                var cell = new CellCoord(entry.x, entry.y);
                if (!grid.Contains(cell) || !double.IsFinite(entry.snow) || entry.snow < 0 ||
                    !double.IsFinite(entry.rain) || entry.rain < 0 || !double.IsFinite(entry.melt) || entry.melt < 0 ||
                    !double.IsFinite(entry.ice)||entry.ice<0||!double.IsFinite(entry.icePollution)||entry.icePollution<0||!double.IsFinite(entry.rainPollution)||entry.rainPollution<0||
                    entry.ice==0 && entry.icePollution!=0 || entry.rain==0 && entry.rainPollution!=0 || !Definition.FreezingEnabled && entry.ice>0 ||
                    saved.version==1 && (entry.ice!=0||entry.icePollution!=0||entry.rainPollution!=0) ||
                    entry.melt > entry.snow || entry.snow + entry.rain+entry.ice <= 0 || !double.IsFinite(entry.snow + entry.rain+entry.ice) || staged.ContainsKey(cell))
                    throw new ArgumentException("Invalid precipitation cell.", nameof(checkpoint));
                staged.Add(cell, new Amount { snow = entry.snow, rain = entry.rain, melt = entry.melt,ice=entry.ice,icePollution=entry.icePollution,rainPollution=entry.rainPollution });
            }
            amounts.Clear(); foreach (var pair in staged) amounts.Add(pair.Key, pair.Value);
            overflow = saved.overflow; topology = -1; revision++; RefreshSnowCells();RefreshIceCells();
        }
        private sealed class Reader : ISurfacePrecipitationQuery
        {
            private readonly SurfacePrecipitationSimulation owner;
            public Reader(SurfacePrecipitationSimulation owner) { this.owner = owner; SnowCells = owner.snowCells.AsReadOnly();IceCells=owner.iceCells.AsReadOnly(); }
            public long Revision => owner.revision;
            public IReadOnlyList<CellCoord> SnowCells { get; }
            public IReadOnlyList<CellCoord> IceCells { get; }
            public string FluidKind=>owner.Definition.FluidKind;
            public double SnowWaterEquivalentAt(CellCoord cell) => owner.amounts.TryGetValue(cell, out var value) ? value.snow : 0;
            public float SnowDepthAt(CellCoord cell) => (float)(SnowWaterEquivalentAt(cell) / owner.water.CapacityPerCell * owner.Definition.SnowThicknessRatio);
            public double IceWaterEquivalentAt(CellCoord cell)=>owner.amounts.TryGetValue(cell,out var value)?value.ice:0;
            public double IceCoverageAt(CellCoord cell)=>Math.Min(1,IceWaterEquivalentAt(cell)/owner.Definition.MaximumSurfaceIceUnits);
            public double IcePollutionMassAt(CellCoord cell)=>owner.amounts.TryGetValue(cell,out var value)?value.icePollution:0;
            public double RetainedPollutionMass{get{double total=0;foreach(var value in owner.amounts.Values)total+=value.icePollution+value.rainPollution;return total;}}
            public double RetainedRainUnits { get { double total = 0; foreach (var value in owner.amounts.Values) total += value.rain; return total; } }
            public double OverflowUnits => owner.overflow;
        }
    }
}

