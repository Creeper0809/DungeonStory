using System;
using DungeonStory.World.Industry;
using UnityEngine;
using UnityEngine.Serialization;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Turret")]
    public sealed class FacilityTurretSO : FacilityFeatureSO
    {
        [SerializeField] private DefenseAreaSO area;
        [SerializeField] private DefenseTriggerSO trigger;
        [SerializeField] private DefenseTargetSO target;
        [SerializeField] private DefenseAttackSO attack;
#if UNITY_EDITOR
        [FormerlySerializedAs("sensor"), SerializeField, HideInInspector] private DefenseSensorSO legacySensor;
#endif

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (!area || !trigger || !target || !attack)
                throw new ArgumentException($"Assign an area, trigger, target and attack to {name}.");
            features.Weapon = attack.Compile(area, trigger, target);
        }
    }
}
