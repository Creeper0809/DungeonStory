using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Siege/Climbing rope")]
    public sealed class SiegeClimbSO : SiegeActionSO
    {
        [SerializeField,Min(1)] private int traversalCentisecondsPerCell=100;
        public override SiegeActionDefinition Compile(Func<WorldItemSO,string> item,Converter<ConstructionSkillSO,string> skill,Func<WorldItemSO,string> tool)=>
            new SiegeClimbDefinition(Id,Tool(tool),MaximumLength,SecondsPerCell,HitPoints,CompileMaterials(item),traversalCentisecondsPerCell,CompileRecovery(item));
    }
}
