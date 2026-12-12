using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    public abstract class SiegeActionSO : ScriptableObject
    {
        [SerializeField,WorldContentIdentity] private string id;
        [SerializeField] private WorldItemSO requiredTool;
        [SerializeField,Min(1)] private int maximumLength=4;
        [SerializeField,Min(.01f)] private double secondsPerCell=5;
        [SerializeField,Min(1)] private double hitPoints=100;
        [SerializeField] private Material[] materials=Array.Empty<Material>();
        [SerializeField] private Material[] recoveryMaterials=Array.Empty<Material>();
        [SerializeField,Min(.01f)] private double recoverySecondsPerCell=2;
        [Serializable] private struct Material
        {
            [SerializeField] private WorldItemSO item;
            [SerializeField,Min(1)] private int unitsPerCell;
            internal SiegeMaterial Compile(Func<WorldItemSO,string> resolve)
            {if(item==null)throw new ArgumentException("Missing siege material.");return new SiegeMaterial(resolve(item),unitsPerCell);}
        }
        protected string Id=>WorldContentKey.Require(id,name);
        protected int MaximumLength=>maximumLength;
        protected double SecondsPerCell=>secondsPerCell;
        protected double HitPoints=>hitPoints;
        protected string Tool(Func<WorldItemSO,string> resolve)=>requiredTool==null?null:resolve(requiredTool);
        protected SiegeMaterial[] CompileMaterials(Func<WorldItemSO,string> resolve)
        {
            if(resolve==null)throw new ArgumentNullException(nameof(resolve));
            if(materials==null)throw new ArgumentException("Missing siege material list on "+name);
            return Array.ConvertAll(materials,value=>value.Compile(resolve));
        }
        protected SiegeRecoveryDefinition CompileRecovery(Func<WorldItemSO,string> resolve)
        {
            if(recoveryMaterials==null)throw new ArgumentException("Missing recovery material list on "+name);
            return recoveryMaterials.Length==0?null:new SiegeRecoveryDefinition(recoverySecondsPerCell,Array.ConvertAll(recoveryMaterials,value=>value.Compile(resolve)));
        }
        public abstract SiegeActionDefinition Compile(Func<WorldItemSO,string> item,Converter<ConstructionSkillSO,string> skill,Func<WorldItemSO,string> tool);
    }
}
