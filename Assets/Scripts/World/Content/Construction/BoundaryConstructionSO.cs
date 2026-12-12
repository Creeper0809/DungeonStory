using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Construction/Boundary")]
    public sealed class BoundaryConstructionSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private BoundaryKind kind;
        [SerializeField] private bool connectsServices;
        [Tooltip("For doors only: horizontal opens a supporting floor boundary.")]
        [SerializeField] private BoundaryAxis doorAxis;
        [SerializeField] private BoundaryPhysicsSO physics;
        [SerializeField, Min(1)] private double hitPoints = 100;
        [SerializeField] private ConstructionStageSO[] stages = Array.Empty<ConstructionStageSO>();

        public BoundaryConstructionDefinition Compile(Converter<WorldItemSO, string> itemId,
            Converter<ConstructionSkillSO, string> skillId)
        {
            if (stages == null || stages.Length == 0)
                throw new ArgumentException("Missing construction stages on " + name);
            if (!physics) throw new ArgumentException("Missing boundary physics on " + name);
            if (!double.IsFinite(hitPoints) || hitPoints < 1)
                throw new ArgumentException("Boundary hit points must be finite and at least one on " + name);
            var compiled = Array.ConvertAll(stages, stage => stage
                ? stage.Compile(itemId, skillId)
                : throw new ArgumentException("Missing construction stage on " + name));
            return new BoundaryConstructionDefinition(WorldContentKey.Require(id, name), displayName, kind,
                new BuildSpecification(compiled), connectsServices, physics.Compile(id, kind, connectsServices, kind==BoundaryKind.ClosedDoor?doorAxis:(BoundaryAxis?)null), hitPoints);
        }
    }
}
