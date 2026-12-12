using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Siege/Plank deck")]
    public sealed class SiegePlankSO : SiegeActionSO
    {
        [SerializeField] private BoundaryConstructionSO deck;
        public override SiegeActionDefinition Compile(Func<WorldItemSO,string> item,Converter<ConstructionSkillSO,string> skill,Func<WorldItemSO,string> tool)
        {
            if(deck==null)throw new ArgumentException("Missing siege deck boundary on "+name);
            var boundary=deck.Compile(value=>item(value),skill);
            return new SiegeDeckDefinition(Id,Tool(tool),MaximumLength,SecondsPerCell,boundary.HitPoints,CompileMaterials(item),boundary.Profile,CompileRecovery(item));
        }
    }
}
