using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Facility Features/Immersion Condition")]
    public sealed class FacilityImmersionConditionSO:FacilityFeatureSO
    {
        [SerializeField] private Vector2Int localCell;
        [SerializeField,Range(0,1)] private float maximumDepth=.1f;
        [SerializeField,Range(0,1)] private float resumeDepth=.05f;
        internal override void Apply(FacilityFeatures f,ContentRelations relations)
        {f.RequireSingle(this);f.Immersion=new FacilityImmersionDefinition(new CellCoord(localCell.x,localCell.y),maximumDepth,resumeDepth);}
    }
}
