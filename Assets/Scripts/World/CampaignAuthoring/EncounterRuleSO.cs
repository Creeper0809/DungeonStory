using System;
using System.Collections.Generic;
using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Rule")]
    public sealed class EncounterRuleSO : ScriptableObject
    {
        [Serializable]
        private struct Option
        {
            [SerializeField, WorldContentIdentity] private string id;
            [SerializeField] private string label;
            [SerializeField] private EncounterActionSO action;
            internal EncounterOption Compile(EncounterCompilation context, string owner, int index)
            {
                if (!action) throw new ArgumentException($"Missing action at option {index} on {owner}.");
                return new EncounterOption(WorldContentKey.Require(id, owner + " option " + index), label, context.Action(action));
            }
        }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private EncounterConditionSO[] conditions = Array.Empty<EncounterConditionSO>();
        [SerializeField] private Option[] options = Array.Empty<Option>();
        [SerializeField] private string automaticChoice;
        internal string Id => WorldContentKey.Require(id, name);
        internal EncounterRule Compile(EncounterCompilation context)
        {
            if (conditions == null || options == null) throw new ArgumentException("Missing encounter conditions or options on " + name);
            var compiledConditions = new EncounterCondition[conditions.Length];
            var seen = new HashSet<EncounterConditionSO>();
            for (int i = 0; i < conditions.Length; i++)
            {
                var condition = conditions[i];
                if (!condition || !seen.Add(condition)) throw new ArgumentException($"Missing or repeated condition at {i} on {name}.");
                compiledConditions[i] = condition.Compile() ?? throw new ArgumentException("Condition compiled to null on " + name);
            }
            var compiledOptions = new EncounterOption[options.Length];
            for (int i = 0; i < options.Length; i++) compiledOptions[i] = options[i].Compile(context, name, i);
            return new EncounterRule(Id, compiledConditions, compiledOptions, automaticChoice);
        }
    }
}
