using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Relation Condition")]
    public sealed class RelationEncounterConditionSO : EncounterConditionSO
    {
        [SerializeField] private FactionDisposition relation;
        internal override EncounterCondition Compile() => new RelationEncounterCondition(relation);
    }
}
