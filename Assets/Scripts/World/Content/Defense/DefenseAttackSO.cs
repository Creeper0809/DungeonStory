using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Attack")]
    public sealed class DefenseAttackSO : ScriptableObject
    {
        [Tooltip("Seconds between repeated attacks while the area is occupied. Entry triggers fire on each crossing.")]
        [SerializeField, Min(.01f)] private double shotInterval = 1;
        [Tooltip("Normalized injury applied to the character body per hit; must be greater than zero.")]
        [SerializeField, Range(0, 1)] private double injuryFraction = .5;
        [Tooltip("Damage targets within this many cells of the impact. Zero hits the selected target only.")]
        [SerializeField, Min(0)] private float splashRadius;

        public DefenseWeapon Compile(DefenseAreaSO area, DefenseTriggerSO trigger, DefenseTargetSO target)
        {
            if (!area || !trigger || !target)
                throw new ArgumentException($"Assign an area, trigger and target for {name}.");
            return new DefenseWeapon(area.Compile(), trigger.Compile(), target.Compile(), shotInterval, injuryFraction, splashRadius);
        }
    }
}
