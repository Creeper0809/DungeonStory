using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Siege/Excavation")]
    public sealed class SiegeExcavationSO : SiegeActionSO
    {
        [SerializeField] private WorldHarvestSourceSO source;
        public override SiegeActionDefinition Compile(Func<WorldItemSO,string> item,Converter<ConstructionSkillSO,string> skill,Func<WorldItemSO,string> tool)
        {
            if(source==null)throw new ArgumentException("Missing siege excavation source on "+name);
            if(CompileRecovery(item)!=null)throw new ArgumentException("Terrain excavation does not create a recoverable temporary structure: "+name);
            return new SiegeExcavationDefinition(Id,Tool(tool),SecondsPerCell,HitPoints,CompileMaterials(item),source.Id);
        }
    }
}
