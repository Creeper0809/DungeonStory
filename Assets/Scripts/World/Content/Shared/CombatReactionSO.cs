using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Reaction")]
    public sealed class CombatReactionSO : ScriptableObject
    {
        [SerializeField,WorldContentIdentity] private string id;
        [SerializeField] private CombatEventKind eventKind;
        [SerializeField] private WorldTagSO eventTag;
        [SerializeField] private int priority;
        [SerializeField] private CombatConditionSO[] conditions=Array.Empty<CombatConditionSO>();
        [SerializeField] private Cost[] costs=Array.Empty<Cost>();
        [SerializeField] private EnvironmentCost[] environmentCosts=Array.Empty<EnvironmentCost>();
        [SerializeField] private CombatEffectSO[] effects=Array.Empty<CombatEffectSO>();
        [SerializeField] private double radius;
        [SerializeField] private int maximumTargets=1;
        [SerializeField] private bool hostileOnly=true;
        [SerializeField] private bool stopsEvent;
        [SerializeField] private bool skipUnavailableAreaTargets;
        [SerializeField] private CombatReactionVisualCue visualCue;
        [Serializable] private struct Cost
        {
            [SerializeField] private CombatStatusSO status;
            [SerializeField] private double amount;
            [SerializeField] private bool consumeAll;
            internal CombatStatusCost Compile(Func<CombatStatusSO,string> resolve)
            {
                if(status==null)throw new ArgumentException("Missing reaction cost status.");
                return new CombatStatusCost(resolve(status),amount,consumeAll);
            }
        }
        [Serializable] private struct EnvironmentCost
        {
            [SerializeField] private EnvironmentChannelSO channel;
            [SerializeField,Min(0)] private float amount;
            internal CombatEnvironmentCost Compile(Func<EnvironmentChannelSO,string> resolve)
            {
                if (channel == null || !channel.IsGas) throw new ArgumentException("Reaction consumption requires a registered gas channel.");
                return new CombatEnvironmentCost(resolve(channel), amount);
            }
        }
        public CombatReactionDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel)
        {
            if(resolveStatus==null || resolveTag==null || resolveChannel==null)throw new ArgumentNullException("Combat content resolver");
            if(conditions==null || costs==null || effects==null || environmentCosts==null)throw new ArgumentException("Missing reaction arrays on "+name);
            var compiledConditions=new CombatCondition[conditions.Length];
            for(int i=0;i<conditions.Length;i++)
            {
                if(conditions[i]==null)throw new ArgumentException("Missing reaction condition on "+name);
                compiledConditions[i]=conditions[i].Compile(resolveStatus,resolveTag,resolveChannel);
            }
            var compiledCosts=new CombatStatusCost[costs.Length];
            for(int i=0;i<costs.Length;i++)compiledCosts[i]=costs[i].Compile(resolveStatus);
            var compiledEnvironment=new CombatEnvironmentCost[environmentCosts.Length];
            for(int i=0;i<environmentCosts.Length;i++)compiledEnvironment[i]=environmentCosts[i].Compile(resolveChannel);
            var compiledEffects=new CombatEffectDefinition[effects.Length];
            for(int i=0;i<effects.Length;i++)
            {
                if(effects[i]==null)throw new ArgumentException("Missing reaction effect on "+name);
                compiledEffects[i]=effects[i].Compile(resolveStatus,resolveTag,resolveChannel);
            }
            return new CombatReactionDefinition(WorldContentKey.Require(id,name),eventKind,eventTag==null?null:resolveTag(eventTag),priority,
                compiledConditions,compiledCosts,compiledEffects,radius,maximumTargets,hostileOnly,compiledEnvironment,
                stopsEvent,skipUnavailableAreaTargets,visualCue);
        }
    }
}
