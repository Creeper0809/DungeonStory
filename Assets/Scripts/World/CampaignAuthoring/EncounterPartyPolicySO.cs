using System;
using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Party Policy")]
    public sealed class EncounterPartyPolicySO : ScriptableObject
    {
        [SerializeField] private TravelPartySO party;
        [SerializeField] private EncounterVisibilitySO visibility;
        [SerializeField] private EncounterRuleSO[] rules = Array.Empty<EncounterRuleSO>();
        internal TravelPartySO Party => party;
        internal EncounterPartyPolicy Compile(EncounterCompilation context)
        {
            if (!party || !visibility || rules == null) throw new ArgumentException("Missing party, visibility or rules on " + name);
            var compiled = new EncounterRule[rules.Length];
            for (int i = 0; i < rules.Length; i++)
            {
                if (!rules[i]) throw new ArgumentException($"Missing encounter rule at {i} on {name}.");
                compiled[i] = context.Rule(rules[i]);
            }
            return new EncounterPartyPolicy(party.Id, visibility.Compile(), compiled);
        }
    }
}
