using System;
using DungeonStory.World.Runes;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Runes/Engraving policy")]
    public sealed class RuneEngravingPolicySO : ScriptableObject
    {
        [SerializeField] private WorldItemSO deepMineral;
        [SerializeField] private int inputCount = 3, mineralUnits = 1;
        [SerializeField] private double tagMatchWeightBonus = 2, legendaryBaseChance = .05;
        [SerializeField, Min(3)] private int minimumDungeonCoreLevel = 3;
        [SerializeField] private int reengraveCost = 1, corruptCost = 1;
        [SerializeField] private double jackpotWeight = 1, crackWeight = 2, rerollWeight = 7;
        [SerializeField] private double successWeight = 5, curseWeight = 3, shatterWeight = 2;
        [SerializeField] private int maxRelayHops = 3;
        [SerializeField] private double defaultOnHitCooldownSeconds = .5, crackedSlotInstability = .1;

        public RuneEngravingPolicy Compile(Func<WorldItemSO, string> resolveItem)
        {
            if (minimumDungeonCoreLevel < 3) throw new ArgumentException("Invalid core level on " + name);
            var catalyst = new RuneCatalystPolicy(inputCount, RuneRelations.Require(deepMineral, resolveItem, name),
                mineralUnits, tagMatchWeightBonus, legendaryBaseChance);
            return new RuneEngravingPolicy(catalyst, minimumDungeonCoreLevel, reengraveCost, corruptCost,
                jackpotWeight, crackWeight, rerollWeight, successWeight, curseWeight, shatterWeight,
                maxRelayHops, defaultOnHitCooldownSeconds, crackedSlotInstability);
        }
    }
}
