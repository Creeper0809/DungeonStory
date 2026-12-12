using System;
using DungeonStory.World.Construction;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Construction/Builder Profile")]
    public sealed class BuilderProfileSO : ScriptableObject
    {
        [SerializeField] private ConstructionSkillSO[] skills = Array.Empty<ConstructionSkillSO>();
        public BuilderQualifications CreateQualifications() => CreateQualifications(s =>
            s ? s.Id : throw new ArgumentException("Missing construction skill on " + name));
        public BuilderQualifications CreateQualifications(Converter<ConstructionSkillSO, string> resolveSkill) =>
            new BuilderQualifications(Array.ConvertAll(skills ?? throw new ArgumentException("Missing skill list on " + name), resolveSkill));
    }
}
