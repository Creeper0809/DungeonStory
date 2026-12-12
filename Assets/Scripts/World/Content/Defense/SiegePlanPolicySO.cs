using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Siege/Planning policy")]
    public sealed class SiegePlanPolicySO : ScriptableObject
    {
        [SerializeField] private SiegeActionSO[] actions=Array.Empty<SiegeActionSO>();
        [SerializeField,Min(.01f)] private double travelWeight=1;
        [SerializeField,Min(0)] private double workWeight=1,materialWeight=1;
        [SerializeField] private bool preferOpenRoutes=true;
        [SerializeField] private bool acceptExternalSupplies,supplyOtherSites;
        [SerializeField] private SiegeFailureAction[] failureActions={SiegeFailureAction.AttackKnownTargetAtRange,SiegeFailureAction.WaitForChange};
        public SiegePlanPolicyDefinition Compile(Func<WorldItemSO,string> item,Converter<ConstructionSkillSO,string> skill,Func<WorldItemSO,string> tool)
        {
            if(actions==null||failureActions==null)throw new ArgumentException("Missing siege actions or failure policy on "+name);
            var values=Array.ConvertAll(actions,value=>value!=null?value.Compile(item,skill,tool):throw new ArgumentException("Missing siege action on "+name));
            return new SiegePlanPolicyDefinition(values,travelWeight,workWeight,materialWeight,preferOpenRoutes,failureActions,acceptExternalSupplies,supplyOtherSites);
        }
    }
}
