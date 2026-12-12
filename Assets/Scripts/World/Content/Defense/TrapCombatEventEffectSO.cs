using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Trap Effects/Combat reaction")]
    public sealed class TrapCombatEventEffectSO : TrapEffectSO
    {
        [SerializeField] private WorldTagSO eventTag;
        [SerializeField, Min(0)] private double amount = 1, outputCost = 1;
        [SerializeField] private Vector2 direction = Vector2.right;
        public override TrapEffectDefinition Compile() => eventTag
            ? TrapEffectDefinition.CombatEvent(eventTag.Key, amount, outputCost, direction.x, direction.y)
            : throw new ArgumentException("Missing combat event tag on " + name);
    }
}
