using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Tunable trap")]
    public sealed class FacilityTrapSO : FacilityFeatureSO
    {
        [SerializeField] private TrapFrameSO frame;
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (!frame) throw new ArgumentException("Missing trap frame.");
            var payloads = new Dictionary<TrapPayloadSO, TrapPayloadDefinition>();
            TrapPayloadDefinition Compile(TrapPayloadSO source)
            {
                if (!source) throw new ArgumentException("Missing trap payload.");
                if (!payloads.TryGetValue(source, out var value))
                {
                    value = source.Compile(item => { relations.RegisteredItem(item); return true; }, tag => { relations.Tag(tag); return true; });
                    payloads.Add(source, value);
                }
                return value;
            }
            features.TrapFrame = frame.Compile(Compile, tag => { relations.Tag(tag); return true; });
        }
    }
}
