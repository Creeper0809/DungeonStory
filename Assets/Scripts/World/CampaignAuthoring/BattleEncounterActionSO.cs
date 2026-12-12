using System;
using System.Collections.Generic;
using DungeonStory.World.Battlefields;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Battle Action")]
    public sealed class BattleEncounterActionSO : EncounterActionSO
    {
        [SerializeField] private FieldBattleProfileSO field;
        internal FieldBattleProfileSO Field => field;
        internal FieldBattleDefinition CompileField() => field ? field.Compile() : throw new ArgumentException("Missing battlefield on " + name);
        internal override Encounters.IEncounterAction Compile(Func<string, Encounters.IEncounterAction> resolver)
        {
            var result = resolver?.Invoke(Id);
            if (result == null || result.Id != Id) throw new ArgumentException("Missing field battle handler on " + name);
            return result;
        }
    }
}
