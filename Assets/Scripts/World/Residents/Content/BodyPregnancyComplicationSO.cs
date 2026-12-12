using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Pregnancy Complication")]
    public sealed class BodyPregnancyComplicationSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private WoundIllnessSO illness;
        [SerializeField] private BodyPregnancyStressSO[] stresses = Array.Empty<BodyPregnancyStressSO>();
        [SerializeField, Range(0, 1)] private double fromProgress;
        [SerializeField, Min(.000001f)] private double accumulationPerSecond = .001;
        [SerializeField, Min(0)] private double recoveryPerSecond = .001;
        [SerializeField, Range(.001f, .999f)] private double onset = .5;
        [SerializeField, Min(0)] private double fetalLossPerSecond;
        [SerializeField, Min(0)] private double bloodLossPerSecond;
        [SerializeField, Range(.001f, 1)] private double emergencyThreshold = .9;
        [SerializeField, Range(.001f, 1)] private double viableProgress = .8;
        public string Id => WorldContentKey.Require(id, name);

        internal BodyPregnancyComplicationRule Compile(Dictionary<BodyCapacitySO, int> columns,
            HashSet<WoundIllnessSO> illnesses, HashSet<BodySubstanceSO> substances)
        {
            if (!illness || !illnesses.Contains(illness))
                throw new ArgumentException("Pregnancy complication illness must be registered in the body plan: " + name);
            if (stresses == null) throw new ArgumentException("Missing pregnancy stresses on " + name);
            var seen = new HashSet<BodyPregnancyStressSO>();
            var compiled = Array.ConvertAll(stresses, stress =>
            {
                if (!stress || !seen.Add(stress)) throw new ArgumentException("Missing or repeated pregnancy stress on " + name);
                return stress.Compile(columns, illnesses, substances);
            });
            return new BodyPregnancyComplicationRule(Id, label, illness.Id, compiled, fromProgress,
                accumulationPerSecond, recoveryPerSecond, onset, fetalLossPerSecond, bloodLossPerSecond,
                emergencyThreshold, viableProgress);
        }
    }
}
