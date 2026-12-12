using System;
using DungeonStory.World.Combat;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Ammunition")]
    public sealed class AmmunitionSpecSO : ScriptableObject
    {
        [Serializable] private struct RangeDamage
        {
            [SerializeField] private WeaponRangeBand band;
            [SerializeField] private double multiplier;
            internal RangeDamage(WeaponRangeBand band, double multiplier) { this.band = band; this.multiplier = multiplier; }
            internal WeaponRangeDamage Compile() => new(band, multiplier);
        }
        [SerializeField] private WorldItemSO item;
        [SerializeField] private WorldTagSO impactTag;
        [SerializeField] private AmmunitionEffects effects;
        [SerializeField] private double damage = 1, penetration = 1, suppression = 1;
        [SerializeField] private double potency, duration, airborneExposure;
        [SerializeField] private EnvironmentChannelSO airborneGas;
        [SerializeField] private bool nonlethal;
        [Header("Effect parameters (enabled by Effects)")]
        [SerializeField] private double constructDamage = 1.35;
        [SerializeField] private RangeDamage[] scatterDamage =
        {
            new(WeaponRangeBand.Contact, 1.35), new(WeaponRangeBand.Near, 1.25),
            new(WeaponRangeBand.Medium, .8), new(WeaponRangeBand.Long, .45), new(WeaponRangeBand.OutOfRange, .45)
        };
        internal void ValidateGasReferences(Predicate<EnvironmentChannelSO> registeredGas)
        {
            if (airborneExposure > 0 && (!airborneGas || !airborneGas.IsGas || registeredGas != null && !registeredGas(airborneGas)))
                throw new ArgumentException("Missing or unregistered ammunition gas on " + name);
        }
        public AmmunitionSpec Compile()
        {
            if (item == null) throw new ArgumentException("Missing ammunition item on " + name);
            ValidateGasReferences(null);
            if (scatterDamage == null) throw new ArgumentException("Missing scatter damage scaling on " + name);
            var scatter = new WeaponRangeDamage[scatterDamage.Length];
            for (int i = 0; i < scatter.Length; i++) scatter[i] = scatterDamage[i].Compile();
            return new AmmunitionSpec(item.Id, effects, damage, penetration, suppression, potency, duration, nonlethal,
                airborneExposure, airborneGas ? airborneGas.Id : null, new WeaponRangeScaling(scatter), constructDamage, impactTag ? impactTag.Key : null);
        }
    }
}
