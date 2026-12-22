using System;
using DungeonStory.World.Environment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Environment Channel")]
    public sealed class EnvironmentChannelSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [Tooltip("Enable to register a gas with the world's diffusion system. Leave clear for an existing input channel.")]
        [SerializeField] private bool registerGas;
        [SerializeField] private string displayName;
        [SerializeField, Range(0, 1)] private float diffusion = .25f;
        [SerializeField, Min(0)] private float airQualityPenalty = 1;
        [SerializeField, Min(0)] private float halfLifeSeconds = GasDefinition.DefaultHalfLifeSeconds;
        [SerializeField] private Color overlay = Color.gray;
        [Header("Combustion / Dust Explosion (Optional)")]
        [Tooltip("Minimum concentration (> 0) required for ignition & chain deflagration. Leave 0 for non-combustible gases.")]
        [SerializeField, Range(0, 100)] private float lowerExplosiveLimit;
        [SerializeField, Min(0)] private float blastDamagePerConcentration = 0.75f;
        [SerializeField, Min(0)] private float burnSeconds = 6f;
        [SerializeField, Min(0)] private float burnPotency = 1.2f;
        [SerializeField, Min(0)] private float boundaryDamagePerConcentration = 1.8f;
        [Tooltip("Overpressure knockback impulse in kg*cell/s per unit gas concentration.")]
        [SerializeField, Min(0)] private float impulseStrength = 14f;
        [SerializeField, Min(0)] private float heatPerConcentration = 2.4f;
        [SerializeField] private EnvironmentChannelSO smokeByproduct;
        [SerializeField, Min(0)] private float smokePerConcentration = 0.85f;
        [SerializeField, Min(0)] private float secondaryFireExposure = 1.5f;
        [Header("Actor Status Contact (Optional)")]
        [SerializeField] private WorldTagSO contactStatusTag;
        [SerializeField, Range(0, 100)] private float contactThreshold;
        [SerializeField, Min(0)] private float contactRatePerSecond;
        [SerializeField, Min(0)] private float contactMaxAmount = 3f;
        [Header("Low-Temperature Condensation -> Floor Liquid (Optional)")]
        [SerializeField] private WorldItemSO condensationLiquid;
        [SerializeField] private float condensationBelowTemperature = 10f;
        [SerializeField, Range(0, 100)] private float condensationThreshold;
        [SerializeField, Min(0)] private float condensationGasPerSecond;
        [SerializeField, Min(0)] private float condensationLiquidUnitsPerGas;
        public string Id => WorldContentKey.Require(id, name);
        public bool IsGas => registerGas;
        public GasDefinition CreateGas() => registerGas
            ? new GasDefinition(Id, diffusion, airQualityPenalty, displayName, (Color32)overlay, halfLifeSeconds,
                lowerExplosiveLimit > 0f
                    ? new GasCombustionDefinition(lowerExplosiveLimit, blastDamagePerConcentration, burnSeconds, burnPotency,
                        boundaryDamagePerConcentration, impulseStrength, heatPerConcentration,
                        smokeByproduct != null ? smokeByproduct.Id : null, smokePerConcentration, secondaryFireExposure)
                    : GasCombustionDefinition.None,
                contactStatusTag != null && contactThreshold > 0f && contactRatePerSecond > 0f && contactMaxAmount > 0f
                    ? new GasContactDefinition(contactStatusTag.Key, contactThreshold, contactRatePerSecond, contactMaxAmount)
                    : GasContactDefinition.None,
                condensationLiquid != null && condensationThreshold > 0f && condensationGasPerSecond > 0f && condensationLiquidUnitsPerGas > 0f
                    ? new GasCondensationDefinition(condensationBelowTemperature, condensationLiquid.Id,
                        condensationThreshold, condensationGasPerSecond, condensationLiquidUnitsPerGas)
                    : GasCondensationDefinition.None)
            : null;
    }
}
