using DungeonStory.World.Industry;
using UnityEngine;
using System;
using DungeonStory.World.Construction;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Durability")]
    public sealed class FacilityDurabilitySO : FacilityFeatureSO
    {
        [SerializeField, Min(.001f)] private double capacity = 100;
        [SerializeField, Min(0)] private double fireDamagePerFuel = 1;
        [SerializeField] private ConstructionStageSO[] repairStages = Array.Empty<ConstructionStageSO>();
        [SerializeField, Min(.01f)] private double demolitionSeconds = 1;

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (repairStages == null) throw new ArgumentException("Missing repair stage list: " + name);
            var repair = repairStages.Length == 0 ? null : new BuildSpecification(Array.ConvertAll(repairStages,
                stage => stage != null ? stage.Compile(relations.Item, relations.Skill) : throw new ArgumentException("Missing repair stage: " + name)));
            features.Durability = new FacilityDurabilityDefinition(capacity, fireDamagePerFuel, repair, demolitionSeconds);
        }
    }
}
