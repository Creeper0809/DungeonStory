using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Cultivation
{
    public interface ICultivationConditions
    {
        bool TryRead(string channel, CellCoord cell, out double value);
        double ReadOutdoorRainUnitsPerSecond(CellCoord cell, string fluidKind) => 0;
    }

    public enum CropGrowthEffect { Growth, WaterLoss, Stress }

    internal readonly struct CropGrowthEvaluation
    {
        internal readonly double Growth, WaterLoss, Stress;
        internal CropGrowthEvaluation(double growth, double waterLoss, double stress)
        { Growth = growth; WaterLoss = waterLoss; Stress = stress; }
        internal static CropGrowthEvaluation From(CropGrowthEffect effect, double value) => effect switch
        {
            CropGrowthEffect.Growth => new CropGrowthEvaluation(value, 0, 0),
            CropGrowthEffect.WaterLoss => new CropGrowthEvaluation(1, value, 0),
            CropGrowthEffect.Stress => new CropGrowthEvaluation(1, 0, value),
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        internal static bool Valid(CropGrowthEffect effect, double value) =>
            (effect == CropGrowthEffect.Growth || effect == CropGrowthEffect.WaterLoss || effect == CropGrowthEffect.Stress) &&
            double.IsFinite(value) && (effect == CropGrowthEffect.Stress || value >= 0);
    }

    public abstract class CropGrowthRule
    {
        internal abstract CropGrowthEvaluation Evaluate(double moisture, CellCoord cell, ICultivationConditions conditions);
    }

    public sealed class ChannelGrowthRule : CropGrowthRule
    {
        private readonly string channel;
        private readonly (double value, double scale)[] points;
        private readonly CropGrowthEffect effect;
        public ChannelGrowthRule(string channel, IReadOnlyList<(double value, double scale)> points, CropGrowthEffect effect = CropGrowthEffect.Growth)
        {
            if (string.IsNullOrWhiteSpace(channel) || points == null || points.Count < 2 || !CropGrowthEvaluation.Valid(effect, 0))
                throw new ArgumentException("A growth curve needs a valid effect, channel and two points.");
            this.channel = channel; this.effect = effect; this.points = new (double, double)[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                var point = points[i];
                if (!double.IsFinite(point.value) || !CropGrowthEvaluation.Valid(effect, point.scale) ||
                    i > 0 && point.value <= points[i - 1].value) throw new ArgumentException("Crop curve points must increase and produce a valid effect.");
                this.points[i] = point;
            }
        }
        internal override CropGrowthEvaluation Evaluate(double moisture, CellCoord cell, ICultivationConditions conditions) =>
            CropGrowthEvaluation.From(effect, Read(cell, conditions));
        private double Read(CellCoord cell, ICultivationConditions conditions)
        {
            if (!conditions.TryRead(channel, cell, out double value) || !double.IsFinite(value))
                throw new InvalidOperationException("Missing crop environment channel " + channel + " at " + cell);
            if (value <= points[0].value) return points[0].scale;
            for (int i = 1; i < points.Length; i++)
            {
                var a = points[i - 1]; var b = points[i];
                if (value <= b.value) return a.scale + (b.scale - a.scale) * (value - a.value) / (b.value - a.value);
            }
            return points[points.Length - 1].scale;
        }
    }

    public sealed class MoistureGrowthRule : CropGrowthRule
    {
        private readonly double minimum, optimum;
        private readonly CropGrowthEffect effect;
        private readonly bool invert;
        private readonly double strength;
        public MoistureGrowthRule(double minimum, double optimum, CropGrowthEffect effect = CropGrowthEffect.Growth, bool invert = false, double strength = 1)
        {
            if (!double.IsFinite(minimum) || !double.IsFinite(optimum) || minimum < 0 || optimum <= minimum || optimum > 1)
                throw new ArgumentException("Invalid moisture response.");
            if (!CropGrowthEvaluation.Valid(effect, strength)) throw new ArgumentException("Invalid moisture effect or strength.");
            this.minimum = minimum; this.optimum = optimum; this.effect = effect; this.invert = invert; this.strength = strength;
        }
        internal override CropGrowthEvaluation Evaluate(double moisture, CellCoord cell, ICultivationConditions conditions)
        {
            double response = Math.Clamp((moisture - minimum) / (optimum - minimum), 0, 1);
            return CropGrowthEvaluation.From(effect, (invert ? 1 - response : response) * strength);
        }
    }

    public readonly struct CropStage
    {
        public string Key { get; }
        public double Seconds { get; }
        public CropStage(string key, double seconds)
        {
            if (string.IsNullOrWhiteSpace(key) || !double.IsFinite(seconds) || seconds <= 0) throw new ArgumentException("Invalid crop stage.");
            Key = key; Seconds = seconds;
        }
    }

    public sealed class CropDefinition
    {
        public const string RipeStage = "ripe";
        public string Id { get; }
        public string Label { get; }
        public string RequiredResearch { get; }
        public string ResearchLabel { get; }
        public IReadOnlyList<InventoryStack> Seeds { get; }
        public IReadOnlyList<InventoryStack> Harvest { get; }
        public IReadOnlyList<CropStage> Stages { get; }
        public string WaterItem { get; }
        public string PipeWater { get; }
        public int WaterUnits { get; }
        public double WaterGain { get; }
        public double WaterThreshold { get; }
        public double WaterLossPerSecond { get; }
        public double SowWork { get; }
        public double WaterWork { get; }
        public double HarvestWork { get; }
        public double RipeSeconds { get; }
        public string RegrowStage { get; }
        public string WorkFormula { get; }
        private readonly CropGrowthRule[] rules;
        internal readonly StockLoad SeedLoad, HarvestLoad, WaterLoad;

        public CropDefinition(string id, string label, IReadOnlyList<InventoryStack> seeds, IReadOnlyList<InventoryStack> harvest,
            IReadOnlyList<CropStage> stages, IReadOnlyList<CropGrowthRule> rules, string waterItem, int waterUnits,
            double waterGain, double waterThreshold, double waterLossPerSecond, double sowWork, double waterWork,
            double harvestWork, double ripeSeconds, string regrowStage = null, string workFormula = null, string requiredResearch = null, string researchLabel = null, string pipeWater = null)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || stages == null || stages.Count == 0 ||
                rules == null || string.IsNullOrWhiteSpace(waterItem) || waterUnits <= 0 ||
                !ValidPositive(waterGain) || waterGain > 1 || !double.IsFinite(waterThreshold) || waterThreshold < 0 || waterThreshold >= 1 ||
                !double.IsFinite(waterLossPerSecond) || waterLossPerSecond < 0 || !ValidPositive(sowWork) || !ValidPositive(waterWork) ||
                !ValidPositive(harvestWork) || !ValidPositive(ripeSeconds)) throw new ArgumentException("Invalid crop " + id);
            if (requiredResearch != null && string.IsNullOrWhiteSpace(requiredResearch)) throw new ArgumentException("Invalid crop research requirement: " + id);
            if (pipeWater != null && string.IsNullOrWhiteSpace(pipeWater)) throw new ArgumentException("Invalid crop pipe water: " + id);
            PipeWater = pipeWater ?? waterItem;
            RequiredResearch = requiredResearch; ResearchLabel = researchLabel ?? requiredResearch;
            Id = id; Label = label; Seeds = CopyRows(seeds); Harvest = CopyRows(harvest);
            if (Harvest.Count == 0) throw new ArgumentException("A crop requires harvest outputs: " + id);
            SeedLoad = StockLoad.FromRequirements(Seeds, r => (r.Item, r.Count));
            HarvestLoad = StockLoad.FromRequirements(Harvest, r => (r.Item, r.Count));
            WaterLoad = StockLoad.FromRequirements(new[] { new InventoryStack(waterItem, waterUnits) }, r => (r.Item, r.Count));
            var keys = new HashSet<string>(StringComparer.Ordinal); var copiedStages = new CropStage[stages.Count];
            for (int i = 0; i < stages.Count; i++)
            {
                if (stages[i].Key == null || stages[i].Key == RipeStage || !ValidPositive(stages[i].Seconds) || !keys.Add(stages[i].Key)) throw new ArgumentException("Invalid, reserved or repeated crop stage: " + id);
                copiedStages[i] = stages[i];
            }
            if (regrowStage != null && !keys.Contains(regrowStage)) throw new ArgumentException("Missing regrowth stage: " + id);
            Stages = Array.AsReadOnly(copiedStages); this.rules = new CropGrowthRule[rules.Count];
            for (int i = 0; i < rules.Count; i++) this.rules[i] = rules[i] ?? throw new ArgumentException("Missing growth rule: " + id);
            WaterItem = waterItem; WaterUnits = waterUnits; WaterGain = waterGain; WaterThreshold = waterThreshold;
            WaterLossPerSecond = waterLossPerSecond; SowWork = sowWork; WaterWork = waterWork; HarvestWork = harvestWork;
            RipeSeconds = ripeSeconds; RegrowStage = regrowStage; WorkFormula = workFormula;
        }
        private static bool ValidPositive(double value) => double.IsFinite(value) && value > 0;
        private static IReadOnlyList<InventoryStack> CopyRows(IReadOnlyList<InventoryStack> rows)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            var result = new InventoryStack[rows.Count]; var items = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < result.Length; i++)
            {
                var row = rows[i];
                if (string.IsNullOrWhiteSpace(row.Item) || row.Count <= 0 || !items.Add(row.Item)) throw new ArgumentException("Invalid crop materials.");
                result[i] = row;
            }
            return Array.AsReadOnly(result);
        }
        internal CropGrowthEvaluation EvaluateGrowth(double moisture, CellCoord cell, ICultivationConditions conditions)
        {
            double growth = 1, water = 0, stress = 0;
            foreach (var rule in rules)
            {
                var result = rule.Evaluate(moisture, cell, conditions);
                growth *= result.Growth; water += result.WaterLoss; stress += result.Stress;
            }
            if (!double.IsFinite(growth) || !double.IsFinite(water) || !double.IsFinite(stress))
                throw new InvalidOperationException("Crop growth effects exceed their numeric range: " + Id);
            return new CropGrowthEvaluation(growth, water, stress);
        }
        internal int StageIndex(string key)
        { for (int i = 0; i < Stages.Count; i++) if (Stages[i].Key == key) return i; return -1; }
    }

    public sealed class CultivationSlot
    {
        public string Key { get; }
        public CellCoord Offset { get; }
        public IReadOnlyList<CropDefinition> Crops { get; }
        public CultivationSlot(string key, CellCoord offset, IReadOnlyList<CropDefinition> crops)
        {
            if (string.IsNullOrWhiteSpace(key) || offset.X < 0 || offset.Y < 0 || crops == null || crops.Count == 0)
                throw new ArgumentException("Invalid cultivation slot.");
            Key = key; Offset = offset;
            var copy = new CropDefinition[crops.Count]; var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            {
                copy[i] = crops[i] ?? throw new ArgumentException("Missing allowed crop.");
                if (!ids.Add(copy[i].Id)) throw new ArgumentException("Repeated allowed crop.");
            }
            Crops = Array.AsReadOnly(copy);
        }
        internal CropDefinition Find(string id)
        { foreach (var crop in Crops) if (crop.Id == id) return crop; return null; }
    }

    public sealed class CultivationSiteDefinition
    {
        public string FacilityDefinition { get; }
        public IReadOnlyList<CultivationSlot> Slots { get; }
        public bool UsesPipeWater { get; }
        public bool AutomaticWatering { get; }
        public bool HarvestOnGround { get; }
        public CultivationSiteDefinition(string facilityDefinition, IReadOnlyList<CultivationSlot> slots, bool usesPipeWater = false, bool automaticWatering = false, bool harvestOnGround = false)
        {
            if (string.IsNullOrWhiteSpace(facilityDefinition) || slots == null || slots.Count == 0 || automaticWatering && !usesPipeWater)
                throw new ArgumentException("Invalid cultivation site.");
            FacilityDefinition = facilityDefinition; UsesPipeWater = usesPipeWater; AutomaticWatering = automaticWatering; HarvestOnGround = harvestOnGround;
            var copy = new CultivationSlot[slots.Count]; var keys = new HashSet<string>(StringComparer.Ordinal); var cells = new HashSet<CellCoord>();
            for (int i = 0; i < copy.Length; i++)
            {
                copy[i] = slots[i] ?? throw new ArgumentException("Missing cultivation slot.");
                if (!keys.Add(copy[i].Key) || !cells.Add(copy[i].Offset)) throw new ArgumentException("Repeated cultivation slot.");
            }
            Slots = Array.AsReadOnly(copy);
        }
    }
}
