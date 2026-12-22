using System;
using DungeonStory.World.Liquids;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Liquid Material")]
    public sealed class WorldLiquidSO : ScriptableObject
    {
        [SerializeField] private WorldItemSO fluid;
        [SerializeField, Min(.000001f)] private double density = 1;

        [Header("Actor Status Contact (Depth-Gated)")]
        [SerializeField] private WorldTagSO contactStatusTag;
        [SerializeField, Range(0, 100)] private float contactMinDepthPercent = 45f;
        [SerializeField, Min(0)] private float contactRatePerSecond;
        [SerializeField, Min(0)] private float contactMaxAmount = 3f;
        [SerializeField, Min(0)] private float landingSplashAmount;

        [Header("Flammable Pool Fire (Optional)")]
        [SerializeField] private bool isFlammable;
        [SerializeField] private float autoIgnitionTemperature = 220f;
        [SerializeField, Min(0)] private float burnUnitsPerSecond;
        [SerializeField, Min(0)] private float burnHeatPerUnit;
        [SerializeField] private EnvironmentChannelSO burnGasChannel;
        [SerializeField, Min(0)] private float burnGasPerUnit;
        [SerializeField, Min(0)] private float burnContactDamagePerSecond;

        [Header("Extinguish & Boil / Vaporize (Optional)")]
        [SerializeField] private bool extinguishesFire;
        [SerializeField, Min(0)] private float extinguishPowerPerSecond;
        [SerializeField] private float boilingPoint = -300f;
        [SerializeField, Min(0)] private float boilUnitsPerSecond;
        [SerializeField] private EnvironmentChannelSO vaporChannel;
        [SerializeField, Min(0)] private float vaporPerLiquidUnit;

        [Header("Electrical Conduction (Optional)")]
        [SerializeField, Min(0)] private float electricalConductivity;
        [SerializeField, Min(0)] private int maxConductionRange;
        [SerializeField, Min(0)] private float conductionDamageMultiplier = 1f;

        [Header("Corrosiveness (Optional)")]
        [SerializeField, Min(0)] private float corrosionDamagePerSecond;
        [SerializeField, Min(0)] private float armorCorrosionPerSecond;

        public WorldItemSO Fluid => fluid;

        internal LiquidMaterialDefinition Compile(Converter<WorldItemSO, string> resolve)
        {
            if (!fluid || resolve == null || !double.IsFinite(density) || density <= 0)
                throw new ArgumentException("Liquid material requires a registered fluid and positive finite density: " + name);
            string id = resolve(fluid);
            if (string.IsNullOrWhiteSpace(id) || id != fluid.Id)
                throw new ArgumentException("Liquid material resolver returned a different fluid identity: " + name);
            var reactions = new LiquidReactionProfile(
                contactStatusId: contactStatusTag != null ? contactStatusTag.Key : null,
                contactMinDepthPercent: contactMinDepthPercent,
                contactRatePerSecond: contactRatePerSecond,
                contactMaxAmount: contactMaxAmount,
                landingSplashAmount: landingSplashAmount,
                isFlammable: isFlammable,
                autoIgnitionTemperature: autoIgnitionTemperature,
                burnUnitsPerSecond: burnUnitsPerSecond,
                burnHeatPerUnit: burnHeatPerUnit,
                burnGasChannel: burnGasChannel != null ? burnGasChannel.Id : null,
                burnGasPerUnit: burnGasPerUnit,
                burnContactDamagePerSecond: burnContactDamagePerSecond,
                extinguishesFire: extinguishesFire,
                extinguishPowerPerSecond: extinguishPowerPerSecond,
                boilingPoint: boilingPoint,
                boilUnitsPerSecond: boilUnitsPerSecond,
                vaporChannel: vaporChannel != null ? vaporChannel.Id : null,
                vaporPerLiquidUnit: vaporPerLiquidUnit,
                electricalConductivity: electricalConductivity,
                maxConductionRange: maxConductionRange,
                conductionDamageMultiplier: conductionDamageMultiplier,
                corrosionDamagePerSecond: corrosionDamagePerSecond,
                armorCorrosionPerSecond: armorCorrosionPerSecond);
            return new LiquidMaterialDefinition(id, density, reactions);
        }
    }
}
