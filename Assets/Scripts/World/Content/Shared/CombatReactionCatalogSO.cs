using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Reaction catalog")]
    public sealed class CombatReactionCatalogSO : ScriptableObject
    {
        [SerializeField] private CombatStatusSO[] statuses=Array.Empty<CombatStatusSO>();
        [SerializeField] private CombatReactionSO[] reactions=Array.Empty<CombatReactionSO>();
        public void Compile(Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel,
            out CombatStatusDefinition[] statusDefinitions, out CombatReactionDefinition[] reactionDefinitions)
        {
            if(resolveTag==null)throw new ArgumentNullException(nameof(resolveTag));
            if(resolveChannel==null)throw new ArgumentNullException(nameof(resolveChannel));
            if(statuses==null || reactions==null)throw new ArgumentException("Missing combat catalog arrays on "+name);
            var registered=new Dictionary<CombatStatusSO,string>();
            var statusIds=new HashSet<string>(StringComparer.Ordinal);
            var compiledStatuses=new CombatStatusDefinition[statuses.Length];
            for(int i=0;i<statuses.Length;i++)
            {
                var status=statuses[i];
                if(status==null || registered.ContainsKey(status))throw new ArgumentException("Missing or repeated combat status on "+name);
                var definition=status.Compile(resolveTag);
                if(!statusIds.Add(definition.Id))throw new ArgumentException("Repeated combat status tag: "+definition.Id);
                registered.Add(status,definition.Id);compiledStatuses[i]=definition;
            }
            string ResolveStatus(CombatStatusSO status)
            {
                if(status==null || !registered.TryGetValue(status,out var key))
                    throw new ArgumentException("Unregistered combat status reference in "+name+": "+(status==null?"<missing>":status.name));
                return key;
            }
            var compiledReactions=new CombatReactionDefinition[reactions.Length];
            var reactionIds=new HashSet<string>(StringComparer.Ordinal);
            for(int i=0;i<reactions.Length;i++)
            {
                if(reactions[i]==null)throw new ArgumentException("Missing combat reaction on "+name);
                var definition=reactions[i].Compile(ResolveStatus,resolveTag,resolveChannel);
                if(!reactionIds.Add(definition.Id))throw new ArgumentException("Repeated combat reaction: "+definition.Id);
                compiledReactions[i]=definition;
            }
            statusDefinitions=compiledStatuses;reactionDefinitions=compiledReactions;
        }
    }
}
