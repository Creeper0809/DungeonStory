using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Cultivation
{
    // One slot owns both its living plant and the current agricultural operation.
    internal sealed class CultivationPlot
    {
        internal readonly string Facility;
        internal readonly CultivationSiteDefinition Site;
        internal readonly CultivationSlot Slot;
        internal readonly string[] Addresses;
        internal WorkplaceApproach Location;
        internal CropDefinition Selected, Crop;
        internal int Stage;
        internal double Growth, Moisture, RipeAge, Work, Damage;
        internal long Harvests;
        private long workSequence;
        internal long WorkSequence
        {
            get => workSequence;
            set
            {
                if (workSequence == value) return;
                workSequence = value;
                WorkKey = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        internal string WorkKey { get; private set; } = "0";
        internal CultivationJob Job;
        internal string Worker;
        internal bool Present;
        internal bool Once;
        internal LinkedListNode<CultivationPlot> Candidate;
        private IStockOperation reservation;
        internal bool HasInputs => reservation?.State == StockReservationState.Held;
        private CellCoord? GroundOutput => Job == CultivationJob.Harvest && Site.HarvestOnGround ? Location.Origin : null;

        internal CultivationPlot(string facility, CultivationSiteDefinition site, CultivationSlot slot)
        {
            Facility = facility; Site = site; Slot = slot;
            string prefix = "cultivation:" + facility.Length + ":" + facility + ":" + slot.Key.Length + ":" + slot.Key + ":";
            Addresses = new[] { null, prefix + "sow", prefix + "water", prefix + "harvest" };
        }
        internal string Address => Job == CultivationJob.None ? null : Addresses[(int)Job];
        internal CropDefinition WorkingCrop => Job == CultivationJob.Sow ? Selected : Crop;
        internal double RequiredWork => Job switch
        { CultivationJob.Sow => Selected.SowWork, CultivationJob.Water => Crop.WaterWork, CultivationJob.Harvest => Crop.HarvestWork, _ => 0 };

        internal CultivationJob NeededJob => Crop == null ? Selected == null ? CultivationJob.None : CultivationJob.Sow :
            Stage == Crop.Stages.Count ? CultivationJob.Harvest : Moisture <= Crop.WaterThreshold ? CultivationJob.Water : CultivationJob.None;

        internal void Release()
        {
            var state = reservation?.State ?? StockReservationState.Closed;
            if ((state == StockReservationState.Held || state == StockReservationState.Expired) && !reservation.Release())
                throw new InvalidOperationException("Cannot release crop input/output reservation: " + Facility + "/" + Slot.Key);
            reservation = default; Worker = null; Present = false;
        }
        internal void Reconcile()
        {
            var next = NeededJob;
            if (Job == next) return;
            Release(); WorkSequence = checked(WorkSequence + 1); Job = next; Work = 0;
        }
        internal bool Reserve(ICultivationResources resources)
        {
            if (HasInputs) return true;
            if (Job == CultivationJob.None) return false;
            if (Job == CultivationJob.Sow && WorkingCrop.Seeds.Count == 0) return true;
            Request(out var inputs, out var outputs, out var fluid, out int fluidUnits);
            return resources.TryReserve(Facility, Address, inputs, outputs, fluid, fluidUnits, out reservation, GroundOutput);
        }
        private void Request(out StockLoad inputs, out StockLoad outputs, out string fluid, out int fluidUnits)
        {
            var crop = WorkingCrop;
            inputs = outputs = default; fluid = null; fluidUnits = 0;
            if (Job == CultivationJob.Sow) inputs = crop.SeedLoad;
            if (Job == CultivationJob.Harvest) outputs = crop.HarvestLoad;
            if (Job == CultivationJob.Water)
            {
                if (Site.UsesPipeWater) { fluid = crop.PipeWater; fluidUnits = crop.WaterUnits; }
                else inputs = crop.WaterLoad;
            }
        }
        internal CultivationStatus Status(ICultivationResources resources)
        {
            if (Worker != null) return Present ? CultivationStatus.Working : CultivationStatus.Travelling;
            if (Job == CultivationJob.None) return Crop == null ? CultivationStatus.Unplanned : CultivationStatus.Growing;
            if (Job == CultivationJob.Sow && WorkingCrop.Seeds.Count == 0) return CultivationStatus.AwaitingWorker;
            Request(out var inputs, out var outputs, out var fluid, out int fluidUnits);
            return resources.Availability(Facility, inputs, outputs, fluid, fluidUnits, GroundOutput) switch
            {
                StockExchangeAvailability.Ready => CultivationStatus.AwaitingWorker,
                StockExchangeAvailability.MissingInput => CultivationStatus.MissingInputs,
                StockExchangeAvailability.MissingFluid => CultivationStatus.MissingFluid,
                StockExchangeAvailability.NoSpace => CultivationStatus.NoOutputSpace,
                _ => CultivationStatus.Unavailable
            };
        }
        internal bool InputsValid => Job == CultivationJob.Sow && Selected.Seeds.Count == 0 || HasInputs;

        internal bool Finish()
        {
            if (!InputsValid || HasInputs && !reservation.Consume()) return false;
            reservation = default;
            WorkSequence = checked(WorkSequence + 1);
            switch (Job)
            {
                case CultivationJob.Sow:
                    Crop = Selected; Stage = 0; Growth = 0; RipeAge = 0; Damage = 0;
                    if (Once) Selected = null;
                    break;
                case CultivationJob.Water:
                    Moisture = Math.Min(1, Moisture + Crop.WaterGain);
                    break;
                case CultivationJob.Harvest:
                    Harvests = checked(Harvests + 1);
                    if (Crop.RegrowStage == null) { Crop = null; Stage = 0; Damage = 0; }
                    else Stage = Crop.StageIndex(Crop.RegrowStage);
                    Growth = 0; RipeAge = 0;
                    break;
            }
            Worker = null; Present = false; Job = CultivationJob.None; Work = 0;
            Reconcile(); return true;
        }
        internal void AdvanceGrowth(double seconds, ICultivationConditions conditions)
        {
            if (Crop == null) return;
            double rainRate = conditions.ReadOutdoorRainUnitsPerSecond(Location.Origin, Crop.PipeWater);
            if (!double.IsFinite(rainRate) || rainRate < 0)
                throw new InvalidOperationException("Invalid outdoor rain watering rate at " + Location.Origin);
            if (rainRate > 0)
                Moisture = Math.Min(1, Moisture + rainRate * seconds * (Crop.WaterGain / Crop.WaterUnits));
            Moisture = Math.Max(0, Moisture - Crop.WaterLossPerSecond * seconds);
            var effect = Crop.EvaluateGrowth(Moisture, Location.Origin, conditions);
            double demand = effect.WaterLoss * seconds;
            double supplied = demand > 0 ? Math.Min(1, Moisture / demand) : 1;
            Moisture = Math.Max(0, Moisture - demand);
            Damage = Math.Clamp(Damage + effect.Stress * seconds, 0, 1);
            if (Damage >= 1) { Clear(); return; }
            if (Stage == Crop.Stages.Count)
            {
                RipeAge += seconds;
                if (RipeAge >= Crop.RipeSeconds)
                {
                    Clear(); return;
                }
                Reconcile(); return;
            }
            double progress = seconds * effect.Growth * supplied * (1 - Damage);
            while (progress > 0 && Stage < Crop.Stages.Count)
            {
                double accepted = Math.Min(progress, Crop.Stages[Stage].Seconds - Growth);
                Growth += accepted; progress -= accepted;
                if (Growth < Crop.Stages[Stage].Seconds) break;
                Stage++; Growth = 0;
            }
            Reconcile();
        }
        internal void Clear()
        { Release(); Crop = null; Stage = 0; Growth = 0; RipeAge = 0; Damage = 0; Job = CultivationJob.None; Work = 0; Reconcile(); }
    }
}
