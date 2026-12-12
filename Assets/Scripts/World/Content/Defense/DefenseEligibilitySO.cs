using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Eligibility")]
    public sealed class DefenseEligibilitySO : ScriptableObject
    {
        private enum Policy { Hostile, Unauthorized, Any }
        [SerializeField] private Policy policy;
        public DefenseEligibility Compile() => policy switch
        {
            Policy.Hostile => DefenseEligibility.Hostile,
            Policy.Unauthorized => DefenseEligibility.Unauthorized,
            Policy.Any => DefenseEligibility.Any,
            _ => throw new ArgumentException("Invalid defense eligibility: " + name)
        };
    }
}
