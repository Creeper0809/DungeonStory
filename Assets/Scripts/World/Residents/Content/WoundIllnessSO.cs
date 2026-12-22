using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Illness")]
    public sealed class WoundIllnessSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private BodyCapacitySO affectedCapacity;
        [SerializeField] private CharacterPerformanceSO recoveryPerformance;
        [SerializeField] private IllnessTriggerSO trigger;
        [SerializeField, Range(0, .99f)] private float capacityFactor = .85f;
        public string Id => WorldContentKey.Require(id, name);
        public string Label => label;

        internal WoundIllnessRule Compile(Dictionary<BodyCapacitySO,int> columns,
            Predicate<CharacterPerformanceSO> registeredPerformance, Predicate<EnvironmentChannelSO> registeredGas, Predicate<WorldItemSO> registeredItem = null)
        {
            if (!affectedCapacity || !columns.ContainsKey(affectedCapacity))
                throw new ArgumentException($"Illness {name} targets an unsupported capacity.");
            if (recoveryPerformance && (registeredPerformance == null || !registeredPerformance(recoveryPerformance) || recoveryPerformance.RequiresSkillContext))
                throw new ArgumentException($"Illness {name} requires a registered patient formula with fixed inputs.");
            string formula = recoveryPerformance ? recoveryPerformance.Id : null;
            if (!trigger) throw new ArgumentException($"Illness '{Id}' on '{name}' has no trigger.");
            trigger.ValidateItems(registeredItem);
            return trigger.Bind(Id, label, affectedCapacity.Id, capacityFactor, formula, registeredGas);
        }
    }
}
