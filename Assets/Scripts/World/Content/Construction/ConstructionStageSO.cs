using System;
using DungeonStory.World.Construction;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Construction/Stage")]
    public sealed class ConstructionStageSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField, Min(.01f)] private float seconds = 1;
        [SerializeField] private ItemAmount[] materials = Array.Empty<ItemAmount>();
        [SerializeField] private ConstructionSkillSO[] requiredSkills = Array.Empty<ConstructionSkillSO>();
        public ConstructionStage Compile(Converter<WorldItemSO, string> itemId, Converter<ConstructionSkillSO, string> skillId) =>
            new ConstructionStage(WorldContentKey.Require(id, name), seconds, ItemAmount.CompileAll(materials, itemId),
                Array.ConvertAll(requiredSkills ?? throw new ArgumentException("Missing required skill list on " + name), skillId));
    }
}
