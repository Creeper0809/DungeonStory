using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public interface IConstructionBlueprint
    {
        string Id { get; }
        BuildSpecification Construction { get; }
        Footprint ShapeAt(int rotation);
    }

    // The authoritative spatial owner may need to retry a completed construction commit.
    public interface ISpatialConstructionBlueprint : IConstructionBlueprint { }

    public interface IBuildLocationQueries
    {
        bool IsInterior(CellCoord cell);
        bool HasBuildConnection(FacilityNetworkLayout definition, CellCoord cell, int rotation, PortMedium medium);
    }

    public readonly struct BuildLocation
    {
        private readonly IBuildLocationQueries locationQueries;
        private readonly FacilityNetworkLayout definition;
        private readonly int rotation;
        public CellCoord Origin { get; }

        internal BuildLocation(IBuildLocationQueries locationQueries, FacilityNetworkLayout definition, CellCoord origin, int rotation)
        { this.locationQueries = locationQueries; this.definition = definition; Origin = origin; this.rotation = rotation; }

        public bool IsEnclosed
        {
            get
            {
                var shape = definition.ShapeAt(rotation);
                for (int i = 0; i < shape.Count; i++)
                {
                    var offset = shape.GetOffset(i);
                    var cell = new CellCoord(Origin.X + offset.X, Origin.Y + offset.Y);
                    if (!locationQueries.IsInterior(cell)) return false;
                }
                return true;
            }
        }

        public bool HasConnection(PortMedium medium) => locationQueries.HasBuildConnection(definition, Origin, rotation, medium);
    }

    public interface IBuildCondition
    {
        bool Allows(BuildLocation location, out string reason);
    }

    public sealed class IndoorBuildCondition : IBuildCondition
    {
        public bool Allows(BuildLocation location, out string reason)
        {
            bool inside = location.IsEnclosed;
            reason = inside ? null : "An enclosed room is required.";
            return inside;
        }
    }

    public sealed class ConnectedBuildCondition : IBuildCondition
    {
        private readonly PortMedium medium;
        public ConnectedBuildCondition(PortMedium medium)
        {
            if (!Enum.IsDefined(typeof(PortMedium), medium)) throw new ArgumentOutOfRangeException(nameof(medium));
            this.medium = medium;
        }
        public bool Allows(BuildLocation location, out string reason)
        {
            bool connected = location.HasConnection(medium);
            reason = connected ? null : "An adjacent compatible " + medium + " port is required.";
            return connected;
        }
    }

    [Serializable] public struct ConstructionMaterial
    {
        public string item;
        public int units;
        public ConstructionMaterial(string item, int units) { this.item = item; this.units = units; }
    }

    public sealed class ConstructionStage
    {
        private readonly Dictionary<string, int> quantities = new Dictionary<string, int>(StringComparer.Ordinal);
        public string Id { get; }
        internal double Seconds { get; }
        public IReadOnlyList<string> Items { get; }
        public IReadOnlyList<string> RequiredSkills { get; }

        public ConstructionStage(string id, double seconds, IReadOnlyList<ConstructionMaterial> materials,
            IReadOnlyList<string> requiredSkills = null)
        {
            if (string.IsNullOrWhiteSpace(id) || !double.IsFinite(seconds) || seconds <= 0 || materials == null)
                throw new ArgumentException("A construction stage needs an ID, a duration and a material list.");
            Id = id; Seconds = seconds;
            int count = materials.Count;
            var items = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                var material = materials[i];
                if (string.IsNullOrWhiteSpace(material.item) || material.units <= 0 || !quantities.TryAdd(material.item, material.units))
                    throw new ArgumentException("Invalid or duplicate stage material.");
                items.Add(material.item);
            }
            Items = items.AsReadOnly();
            RequiredSkills = requiredSkills == null ? Array.Empty<string>() : new BuilderQualifications(requiredSkills).Ids;
        }

        internal int Quantity(string item) => item != null && quantities.TryGetValue(item, out var n) ? n : 0;
        internal static int UnitsAt(int quantity, double fraction) => (int)Math.Floor(quantity * fraction);
        internal bool CanBeWorkedBy(BuilderQualifications builder)
        {
            for (int i = 0; i < RequiredSkills.Count; i++)
                if (builder == null || !builder.Includes(RequiredSkills[i])) return false;
            return true;
        }
    }

    public readonly struct BuildWorkCalculation
    {
        public string StageId { get; }
        public double BaseSeconds { get; }
        public double MaterialMultiplier { get; }
        public double Seconds { get; }
        internal BuildWorkCalculation(string stageId, double baseSeconds, double materialMultiplier, double seconds)
        { StageId = stageId; BaseSeconds = baseSeconds; MaterialMultiplier = materialMultiplier; Seconds = seconds; }
    }

    public sealed class BuildSpecification
    {
        private readonly Dictionary<string, int> amounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly ConstructionStage[] stages;
        private readonly double[] ends;
        private readonly IBuildCondition[] conditions;
        public IReadOnlyList<string> Items { get; }
        public double Seconds => ends[ends.Length - 1];
        public IReadOnlyList<BuildWorkCalculation> WorkCalculation { get; private set; }
        internal int Capacity { get; }
        public BuildSpecification(double seconds, IReadOnlyList<ConstructionMaterial> materials, params IBuildCondition[] conditions)
            : this(new[] { new ConstructionStage("build", seconds, materials) }, conditions)
        {
            if (materials.Count == 0) throw new ArgumentException("A build requires materials.");
        }

        public BuildSpecification(IReadOnlyList<ConstructionStage> stages, params IBuildCondition[] conditions)
        {
            if (stages == null || stages.Count == 0) throw new ArgumentException("A build requires at least one stage.");
            this.stages = new ConstructionStage[stages.Count];
            ends = new double[stages.Count];
            var stageIds = new HashSet<string>(StringComparer.Ordinal);
            var items = new List<string>();
            var workCalculation = new BuildWorkCalculation[stages.Count];
            double duration = 0;
            for (int i = 0; i < stages.Count; i++)
            {
                var stage = stages[i];
                if (stage == null || !stageIds.Add(stage.Id)) throw new ArgumentException("Missing or duplicate construction stage.");
                this.stages[i] = stage;
                workCalculation[i] = new BuildWorkCalculation(stage.Id, stage.Seconds, 1, stage.Seconds);
                ends[i] = duration + stage.Seconds;
                if (!double.IsFinite(ends[i]) || ends[i] <= duration) throw new ArgumentException("Invalid total construction duration.");
                duration = ends[i];
                foreach (string item in stage.Items)
                {
                    int quantity = stage.Quantity(item);
                    if (!amounts.ContainsKey(item)) items.Add(item);
                    amounts[item] = checked(Quantity(item) + quantity);
                    Capacity = checked(Capacity + quantity);
                }
            }
            Items = items.AsReadOnly();
            WorkCalculation = Array.AsReadOnly(workCalculation);
            this.conditions = conditions == null ? Array.Empty<IBuildCondition>() : (IBuildCondition[])conditions.Clone();
            if (Array.IndexOf(this.conditions, null) >= 0) throw new ArgumentException("Missing construction condition.");
        }

        public int Quantity(string item) => item != null && amounts.TryGetValue(item, out var amount) ? amount : 0;

        public BuildSpecification WithFrameMaterial(string source, int units, string replacement, double timeMultiplier)
        {
            if (string.IsNullOrWhiteSpace(source)) throw new ArgumentException("Missing frame material.", nameof(source));
            if (string.IsNullOrWhiteSpace(replacement)) throw new ArgumentException("Missing replacement material.", nameof(replacement));
            if (units <= 0 || units > Quantity(source)) throw new ArgumentOutOfRangeException(nameof(units));
            if (!double.IsFinite(timeMultiplier) || timeMultiplier <= 0) throw new ArgumentOutOfRangeException(nameof(timeMultiplier));
            if (source == replacement) return this;

            // The frame uses the first requested units across stages. Later uses of the same item stay fixed.
            var changed = (ConstructionStage[])stages.Clone();
            var calculations = new BuildWorkCalculation[stages.Length];
            for (int i = 0; i < calculations.Length; i++) calculations[i] = WorkCalculation[i];
            for (int i = 0; i < stages.Length && units > 0; i++)
            {
                var stage = stages[i];
                int take = Math.Min(units, stage.Quantity(source));
                if (take == 0) continue;
                var materials = new List<ConstructionMaterial>(stage.Items.Count + 1);
                foreach (string item in stage.Items)
                {
                    int count = stage.Quantity(item);
                    if (item == source) count -= take;
                    if (item == replacement) count = checked(count + take);
                    if (count > 0) materials.Add(new ConstructionMaterial(item, count));
                    if (item == source && stage.Quantity(replacement) == 0)
                        materials.Add(new ConstructionMaterial(replacement, take));
                }
                double seconds = stage.Seconds * timeMultiplier;
                changed[i] = new ConstructionStage(stage.Id, seconds, materials, stage.RequiredSkills);
                var previous = calculations[i];
                calculations[i] = new BuildWorkCalculation(stage.Id, previous.BaseSeconds, previous.MaterialMultiplier * timeMultiplier, seconds);
                units -= take;
            }
            return new BuildSpecification(changed, conditions) { WorkCalculation = Array.AsReadOnly(calculations) };
        }

        // Repair keeps the same stage/material rules, scaled to the damage present when ordered.
        public BuildSpecification ForFraction(double fraction)
        {
            if (!double.IsFinite(fraction) || fraction <= 0 || fraction > 1) throw new ArgumentOutOfRangeException(nameof(fraction));
            if (fraction == 1) return this;
            var scaled = new ConstructionStage[stages.Length];
            for (int i = 0; i < stages.Length; i++)
            {
                var stage = stages[i]; var materials = new ConstructionMaterial[stage.Items.Count];
                for (int j = 0; j < materials.Length; j++)
                    materials[j] = new ConstructionMaterial(stage.Items[j], (int)Math.Ceiling(stage.Quantity(stage.Items[j]) * fraction));
                scaled[i] = new ConstructionStage(stage.Id, stage.Seconds * fraction, materials, stage.RequiredSkills);
            }
            return new BuildSpecification(scaled);
        }
        public BuildSpecification WithPreparation(string phase, double seconds)
        {
            string identity = phase;
            for (int suffix = 1; Array.Exists(stages, stage => stage.Id == identity); suffix++) identity = phase + "/" + suffix;
            var combined = new ConstructionStage[stages.Length + 1];
            combined[0] = new ConstructionStage(identity, seconds, Array.Empty<ConstructionMaterial>());
            Array.Copy(stages, 0, combined, 1, stages.Length);
            return new BuildSpecification(combined);
        }
        public ConstructionStage StageAt(double elapsed) => stages[StageIndex(elapsed)];
        internal ConstructionStage StageAt(double elapsed, out double start, out double end)
        {
            int index = StageIndex(elapsed);
            start = index == 0 ? 0 : ends[index - 1];
            end = ends[index];
            return stages[index];
        }
        internal bool AtStageStart(double elapsed)
        {
            int index = StageIndex(elapsed);
            return elapsed == (index == 0 ? 0 : ends[index - 1]);
        }
        private int StageIndex(double elapsed)
        {
            if (!(elapsed >= 0 && elapsed <= Seconds)) throw new ArgumentOutOfRangeException(nameof(elapsed));
            if (stages.Length == 1) return 0;
            int i = Array.BinarySearch(ends, elapsed);
            return i < 0 ? ~i : Math.Min(i + 1, stages.Length - 1);
        }

        public int ConsumedAt(string item, double elapsed)
        {
            int consumed = 0;
            for (int i = 0; i < stages.Length; i++)
            {
                int quantity = stages[i].Quantity(item);
                if (elapsed < ends[i])
                {
                    double start = i == 0 ? 0 : ends[i - 1];
                    return consumed + ConstructionStage.UnitsAt(quantity, (elapsed - start) / (ends[i] - start));
                }
                consumed += quantity;
            }
            return consumed;
        }

        public bool Allows(IBuildLocationQueries locationQueries, CellCoord cell, FacilityNetworkLayout definition, int rotation, out string reason)
        {
            var location = new BuildLocation(locationQueries, definition, cell, rotation);
            foreach (var condition in conditions) if (!condition.Allows(location, out reason)) return false;
            reason = null;
            return true;
        }
    }
}
