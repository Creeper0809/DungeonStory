using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Status")]
    public sealed class CombatStatusSO : ScriptableObject
    {
        [SerializeField] private WorldTagSO tag;
        [SerializeField] private string displayName;
        [SerializeField] private double maximum=1, seconds=1, decayPerSecond, interval;
        [SerializeField] private StatusStacking stacking;
        [SerializeField] private StatusDuration duration;
        [SerializeField] private bool blocksActions;
        [SerializeField] private Modifier[] modifiers=Array.Empty<Modifier>();
        [Serializable] private struct Modifier
        {
            [SerializeField] private CombatFactor factor;
            [SerializeField] private double perUnit, minimum, maximum;
            internal CombatStatusModifier Compile()=>new(factor,perUnit,minimum,maximum);
        }
        public WorldTagSO Tag=>tag;
        public CombatStatusDefinition Compile(Func<WorldTagSO,string> resolveTag)
        {
            if(resolveTag==null)throw new ArgumentNullException(nameof(resolveTag));
            if(tag==null || modifiers==null)throw new ArgumentException("Missing status tag or modifiers on "+name);
            var compiled=new CombatStatusModifier[modifiers.Length];
            for(int i=0;i<compiled.Length;i++)compiled[i]=modifiers[i].Compile();
            return new CombatStatusDefinition(resolveTag(tag),displayName,maximum,seconds,decayPerSecond,interval,stacking,duration,blocksActions,compiled);
        }
    }
}
