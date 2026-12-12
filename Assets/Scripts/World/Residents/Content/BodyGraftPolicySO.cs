using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Graft Policy")]
    public sealed class BodyGraftPolicySO : ScriptableObject
    {
        [SerializeField] private BodyBiologySO[] compatibleBiologies = Array.Empty<BodyBiologySO>();
        [SerializeField, Min(0)] private double rejectionPerSecond = .001;
        [SerializeField, Min(0)] private double recoveryPerSecond = .001;
        [SerializeField, Range(.001f, .999f)] private double symptomThreshold = .5;
        [SerializeField, Min(0)] private double damagePerSecond = .001;
        internal BodyGraftRule Compile()
        {
            if (compatibleBiologies == null) throw new ArgumentException("Missing compatible biology list on " + name);
            var biologies = Array.ConvertAll(compatibleBiologies, biology => biology
                ? biology.Compile() : throw new ArgumentException("Missing compatible biology on " + name));
            return new BodyGraftRule(biologies, rejectionPerSecond, recoveryPerSecond, symptomThreshold, damagePerSecond);
        }
    }
}
