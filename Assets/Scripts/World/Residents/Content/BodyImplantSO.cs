using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Implant")]
    public sealed class BodyImplantSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private bool replacesMissing;
        [SerializeField] private BodyCapacitySO capacity;
        [SerializeField, Min(.01f)] private float outputFactor = 1;
        [SerializeField] private BodyGraftPolicySO graftPolicy;
        [SerializeField] private ImplantActivationSO activation;
        public string ExposureProfileId => activation ? activation.ExposureProfileId : null;
        public string Label => label;
        public string Id => WorldContentKey.Require(id, name);

        internal BodyImplantRule Compile(string[] compatibleSlots, Dictionary<BodyCapacitySO,int> columns)
        {
            if (!capacity || !columns.ContainsKey(capacity)) throw new ArgumentException($"Implant {name} targets an unsupported capacity.");
            return new BodyImplantRule(Id, label, compatibleSlots, replacesMissing, capacity.Id, outputFactor, graftPolicy ? graftPolicy.Compile() : null, activation ? activation.Compile(columns) : null);
        }
    }
}
