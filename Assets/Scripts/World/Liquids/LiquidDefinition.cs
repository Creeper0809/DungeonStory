using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Liquids
{
    public sealed class LiquidMaterialDefinition
    {
        public string FluidKind { get; }
        public double Density { get; }
        public LiquidMaterialDefinition(string fluidKind, double density)
        {
            if (string.IsNullOrWhiteSpace(fluidKind) || !double.IsFinite(density) || density <= 0)
                throw new ArgumentException("Invalid liquid material definition.");
            FluidKind = fluidKind; Density = density;
        }
    }
    public sealed class LiquidDefinition
    {
        public IReadOnlyList<LiquidMaterialDefinition> Materials { get; }
        public int CapacityPerCell { get; }
        public double FlowUnitsPerSecond { get; }
        public double StepSeconds { get; }
        public LiquidDefinition(string fluidKind, int capacityPerCell = 1000,
            double flowUnitsPerSecond = 1000, double stepSeconds = .1)
            : this(new[] { new LiquidMaterialDefinition(fluidKind, 1) }, capacityPerCell, flowUnitsPerSecond, stepSeconds) { }
        public LiquidDefinition(IReadOnlyList<LiquidMaterialDefinition> materials, int capacityPerCell = 1000,
            double flowUnitsPerSecond = 1000, double stepSeconds = .1)
        {
            if (materials == null || capacityPerCell <= 0 || !double.IsFinite(flowUnitsPerSecond) || flowUnitsPerSecond <= 0 ||
                !double.IsFinite(stepSeconds) || stepSeconds <= 0 || stepSeconds * flowUnitsPerSecond < 1)
                throw new ArgumentException("Invalid liquid definition.");
            var copy = new LiquidMaterialDefinition[materials.Count]; var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            {
                var material = materials[i];
                if (material == null || !ids.Add(material.FluidKind)) throw new ArgumentException("Missing or duplicate liquid material.");
                copy[i] = material;
            }
            Materials = Array.AsReadOnly(copy); CapacityPerCell = capacityPerCell;
            FlowUnitsPerSecond = flowUnitsPerSecond; StepSeconds = stepSeconds;
        }
    }
    public readonly struct LiquidCellVolume
    {
        public CellCoord Cell { get; }
        public string FluidKind { get; }
        public int Units { get; }
        public LiquidCellVolume(CellCoord cell, string fluidKind, int units)
        { Cell = cell; FluidKind = fluidKind; Units = units; }
    }
}
