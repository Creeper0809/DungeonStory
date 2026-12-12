using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Pathogen")]
    public sealed class BodyPathogenSO : ScriptableObject
    {
        [SerializeField] private WoundIllnessSO illness;
        [SerializeField, Min(.000001f)] private double infectiousDose = 1;
        [SerializeField, Min(0)] private double doseClearancePerSecond = .01;
        [SerializeField, Min(0)] private double emissionPerSecond = .01;
        [SerializeField, Min(.000001f)] private double radiusCells = 1;
        [SerializeField, Range(0, 1)] private double recoveredImmunity = .8;
        [SerializeField, Min(0)] private double memoryDecayPerSecond = .0001;
        [SerializeField] private bool infectiousDuringIncubation;
        public string Id => IllnessId;
        internal string IllnessId => illness ? illness.Id : throw new ArgumentException("Missing pathogen illness on " + name);
        internal BodyPathogenRule Compile(HashSet<WoundIllnessSO> illnesses)
        {
            if (!illness || !illnesses.Contains(illness))
                throw new ArgumentException("Pathogen illness must be explicitly included in the body plan illness list: " + name);
            return new BodyPathogenRule(IllnessId, infectiousDose, doseClearancePerSecond, emissionPerSecond,
                radiusCells, recoveredImmunity, memoryDecayPerSecond, infectiousDuringIncubation);
        }
    }
}
