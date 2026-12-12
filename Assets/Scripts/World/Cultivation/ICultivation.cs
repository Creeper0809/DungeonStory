using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Cultivation
{
    public enum CultivationJob { None, Sow, Water, Harvest }
    public enum CultivationStatus { Unplanned, Growing, AwaitingWorker, Travelling, Working, MissingInputs, MissingFluid, NoOutputSpace, Unavailable }

    public interface ICultivation
    {
        IReadOnlyList<CultivationSiteDefinition> Definitions { get; }
        long VisualRevision { get; }
        bool CanGrow(string crop, out string reason);
        bool TrySelectCrop(string facility, string slot, string crop, out string reason, bool repeat = true);
        bool TrySelectCrops(string facility, IReadOnlyList<string> slots, string crop, out string reason, bool repeat = true);
        bool TryClearPlant(string facility, string slot, out string reason);
        bool TryRead(string facility, string slot, out CultivationPlotView plot);
    }

    // The facility supplies inputs. A non-null groundOutput routes the harvested output to that cell.
    public interface ICultivationResources
    {
        bool TryLocate(string facility, string definition, CellCoord localSlot, out WorkplaceApproach location);
        bool TryReserve(string facility, string owner, StockLoad inputs, StockLoad outputs, string fluid, int fluidUnits, out IStockOperation reservation, CellCoord? groundOutput = null);
        bool TrySetTargets(string facility, IReadOnlyList<InventoryStack> targets);
        StockExchangeAvailability Availability(string facility, StockLoad inputs, StockLoad outputs, string fluid, int fluidUnits, CellCoord? groundOutput = null);
    }

    public readonly struct CultivationPlotView
    {
        public string Facility { get; }
        public string Slot { get; }
        public string SelectedCrop { get; }
        public string GrowingCrop { get; }
        public string Stage { get; }
        public double Growth { get; }
        public double Moisture { get; }
        public double Damage { get; }
        public double RipeAge { get; }
        public long Harvests { get; }
        public CultivationJob Job { get; }
        public double Work { get; }
        public string Worker { get; }
        public CellCoord Cell { get; }
        public bool Repeat { get; }
        public CultivationStatus Status { get; }
        internal CultivationPlotView(CultivationPlot p, CultivationStatus status)
        {
            Facility = p.Facility; Slot = p.Slot.Key; SelectedCrop = p.Selected?.Id; GrowingCrop = p.Crop?.Id;
            Stage = p.Crop == null ? null : p.Stage == p.Crop.Stages.Count ? CropDefinition.RipeStage : p.Crop.Stages[p.Stage].Key;
            Growth = p.Growth; Moisture = p.Moisture; Damage = p.Damage; RipeAge = p.RipeAge; Harvests = p.Harvests;
            Job = p.Job; Work = p.Work; Worker = p.Worker; Cell = p.Location.Origin;
            Repeat = !p.Once; Status = status;
        }
    }

    [Serializable]
    public sealed class SavedCultivationPlot
    {
        public string facility, slot, selected, crop, stage, worker;
        public double growth, moisture, ripeAge, work;
        public int damage;
        public long harvests, workSequence;
        public CultivationJob job;
        public bool once;
    }

    [Serializable]
    public sealed class CultivationCheckpoint
    {
        public SavedCultivationPlot[] plots = Array.Empty<SavedCultivationPlot>();
    }
}
