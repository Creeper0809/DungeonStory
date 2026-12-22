using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Liquids
{
    public readonly struct LiquidReactionProfile : IEquatable<LiquidReactionProfile>
    {
        public static readonly LiquidReactionProfile None = default;

        // 1. Actor contact status (depth-gated so shallow walking doesn't soak head-to-toe)
        public string ContactStatusId { get; }
        public float ContactMinDepthPercent { get; }
        public float ContactRatePerSecond { get; }
        public float ContactMaxAmount { get; }
        public float LandingSplashAmount { get; }

        // 3. Flammable pool fire
        public bool IsFlammable { get; }
        public float AutoIgnitionTemperature { get; }
        public float BurnUnitsPerSecond { get; }
        public float BurnHeatPerUnit { get; }
        public string BurnGasChannel { get; }
        public float BurnGasPerUnit { get; }
        public float BurnContactDamagePerSecond { get; }

        // 4. Fire extinguishing & boiling/evaporation
        public bool ExtinguishesFire { get; }
        public float ExtinguishPowerPerSecond { get; }
        public float BoilingPoint { get; }
        public float BoilUnitsPerSecond { get; }
        public string VaporChannel { get; }
        public float VaporPerLiquidUnit { get; }

        // 5. Electrical conductivity across connected liquid cells
        public float ElectricalConductivity { get; }
        public int MaxConductionRange { get; }
        public float ConductionDamageMultiplier { get; }

        // 6. Corrosiveness against facilities, boundaries, and worn armor
        public float CorrosionDamagePerSecond { get; }
        public float ArmorCorrosionPerSecond { get; }

        public bool HasContactStatus => !string.IsNullOrWhiteSpace(ContactStatusId) && ContactRatePerSecond > 0f && ContactMaxAmount > 0f;
        public bool HasLandingSplash => !string.IsNullOrWhiteSpace(ContactStatusId) && LandingSplashAmount > 0f;
        public bool CanBoil => !string.IsNullOrWhiteSpace(VaporChannel) && BoilUnitsPerSecond > 0f && VaporPerLiquidUnit > 0f && BoilingPoint > -273f;
        public bool IsConductive => ElectricalConductivity > 0f && MaxConductionRange > 0;
        public bool IsCorrosive => CorrosionDamagePerSecond > 0f || ArmorCorrosionPerSecond > 0f;

        public LiquidReactionProfile(
            string contactStatusId = null,
            float contactMinDepthPercent = 45f,
            float contactRatePerSecond = 0f,
            float contactMaxAmount = 3f,
            float landingSplashAmount = 0f,
            bool isFlammable = false,
            float autoIgnitionTemperature = 220f,
            float burnUnitsPerSecond = 0f,
            float burnHeatPerUnit = 0f,
            string burnGasChannel = null,
            float burnGasPerUnit = 0f,
            float burnContactDamagePerSecond = 0f,
            bool extinguishesFire = false,
            float extinguishPowerPerSecond = 0f,
            float boilingPoint = -300f,
            float boilUnitsPerSecond = 0f,
            string vaporChannel = null,
            float vaporPerLiquidUnit = 0f,
            float electricalConductivity = 0f,
            int maxConductionRange = 0,
            float conductionDamageMultiplier = 1f,
            float corrosionDamagePerSecond = 0f,
            float armorCorrosionPerSecond = 0f)
        {
            static void CheckNonNeg(float v, string label)
            {
                if (!float.IsFinite(v) || v < 0f) throw new ArgumentException("Invalid liquid reaction value: " + label);
            }
            CheckNonNeg(contactMinDepthPercent, nameof(contactMinDepthPercent));
            if (contactMinDepthPercent > 100f) throw new ArgumentException("Contact min depth exceeds 100%.");
            CheckNonNeg(contactRatePerSecond, nameof(contactRatePerSecond));
            CheckNonNeg(contactMaxAmount, nameof(contactMaxAmount));
            CheckNonNeg(landingSplashAmount, nameof(landingSplashAmount));
            if (!float.IsFinite(autoIgnitionTemperature) || !float.IsFinite(boilingPoint))
                throw new ArgumentException("Invalid liquid reaction temperature.");
            CheckNonNeg(burnUnitsPerSecond, nameof(burnUnitsPerSecond));
            CheckNonNeg(burnHeatPerUnit, nameof(burnHeatPerUnit));
            CheckNonNeg(burnGasPerUnit, nameof(burnGasPerUnit));
            CheckNonNeg(burnContactDamagePerSecond, nameof(burnContactDamagePerSecond));
            CheckNonNeg(extinguishPowerPerSecond, nameof(extinguishPowerPerSecond));
            CheckNonNeg(boilUnitsPerSecond, nameof(boilUnitsPerSecond));
            CheckNonNeg(vaporPerLiquidUnit, nameof(vaporPerLiquidUnit));
            CheckNonNeg(electricalConductivity, nameof(electricalConductivity));
            if (maxConductionRange < 0) throw new ArgumentException("Negative conduction range.");
            CheckNonNeg(conductionDamageMultiplier, nameof(conductionDamageMultiplier));
            CheckNonNeg(corrosionDamagePerSecond, nameof(corrosionDamagePerSecond));
            CheckNonNeg(armorCorrosionPerSecond, nameof(armorCorrosionPerSecond));

            ContactStatusId = string.IsNullOrWhiteSpace(contactStatusId) ? null : contactStatusId;
            ContactMinDepthPercent = contactMinDepthPercent;
            ContactRatePerSecond = contactRatePerSecond;
            ContactMaxAmount = contactMaxAmount;
            LandingSplashAmount = landingSplashAmount;
            IsFlammable = isFlammable && burnUnitsPerSecond > 0f;
            AutoIgnitionTemperature = autoIgnitionTemperature;
            BurnUnitsPerSecond = IsFlammable ? burnUnitsPerSecond : 0f;
            BurnHeatPerUnit = IsFlammable ? burnHeatPerUnit : 0f;
            BurnGasChannel = IsFlammable && !string.IsNullOrWhiteSpace(burnGasChannel) ? burnGasChannel : null;
            BurnGasPerUnit = BurnGasChannel != null ? burnGasPerUnit : 0f;
            BurnContactDamagePerSecond = IsFlammable ? burnContactDamagePerSecond : 0f;
            ExtinguishesFire = extinguishesFire && extinguishPowerPerSecond > 0f;
            ExtinguishPowerPerSecond = ExtinguishesFire ? extinguishPowerPerSecond : 0f;
            BoilingPoint = boilingPoint;
            BoilUnitsPerSecond = boilUnitsPerSecond;
            VaporChannel = string.IsNullOrWhiteSpace(vaporChannel) ? null : vaporChannel;
            VaporPerLiquidUnit = VaporChannel != null ? vaporPerLiquidUnit : 0f;
            ElectricalConductivity = electricalConductivity;
            MaxConductionRange = maxConductionRange;
            ConductionDamageMultiplier = conductionDamageMultiplier;
            CorrosionDamagePerSecond = corrosionDamagePerSecond;
            ArmorCorrosionPerSecond = armorCorrosionPerSecond;
        }

        public bool Equals(LiquidReactionProfile other) =>
            string.Equals(ContactStatusId, other.ContactStatusId, StringComparison.Ordinal)
            && ContactMinDepthPercent == other.ContactMinDepthPercent
            && ContactRatePerSecond == other.ContactRatePerSecond
            && ContactMaxAmount == other.ContactMaxAmount
            && LandingSplashAmount == other.LandingSplashAmount
            && IsFlammable == other.IsFlammable
            && AutoIgnitionTemperature == other.AutoIgnitionTemperature
            && BurnUnitsPerSecond == other.BurnUnitsPerSecond
            && BurnHeatPerUnit == other.BurnHeatPerUnit
            && string.Equals(BurnGasChannel, other.BurnGasChannel, StringComparison.Ordinal)
            && BurnGasPerUnit == other.BurnGasPerUnit
            && BurnContactDamagePerSecond == other.BurnContactDamagePerSecond
            && ExtinguishesFire == other.ExtinguishesFire
            && ExtinguishPowerPerSecond == other.ExtinguishPowerPerSecond
            && BoilingPoint == other.BoilingPoint
            && BoilUnitsPerSecond == other.BoilUnitsPerSecond
            && string.Equals(VaporChannel, other.VaporChannel, StringComparison.Ordinal)
            && VaporPerLiquidUnit == other.VaporPerLiquidUnit
            && ElectricalConductivity == other.ElectricalConductivity
            && MaxConductionRange == other.MaxConductionRange
            && ConductionDamageMultiplier == other.ConductionDamageMultiplier
            && CorrosionDamagePerSecond == other.CorrosionDamagePerSecond
            && ArmorCorrosionPerSecond == other.ArmorCorrosionPerSecond;

        public override bool Equals(object obj) => obj is LiquidReactionProfile other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(ContactStatusId, IsFlammable, ExtinguishesFire, BoilingPoint, ElectricalConductivity, CorrosionDamagePerSecond);
    }

    public sealed class LiquidMaterialDefinition
    {
        public string FluidKind { get; }
        public double Density { get; }
        public LiquidReactionProfile Reactions { get; }
        public LiquidMaterialDefinition(string fluidKind, double density, LiquidReactionProfile reactions = default)
        {
            if (string.IsNullOrWhiteSpace(fluidKind) || !double.IsFinite(density) || density <= 0)
                throw new ArgumentException("Invalid liquid material definition.");
            FluidKind = fluidKind; Density = density; Reactions = reactions;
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
