using System;
using System.Collections.Generic;
using DungeonStory.World.Battlefields;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public readonly struct FieldBattleBinding
    {
        public string Action { get; }
        public FieldBattleDefinition Definition { get; }
        internal FieldBattleBinding(string action, FieldBattleDefinition definition) { Action = action; Definition = definition; }
    }
    public static partial class CampaignContentCompiler
    {
        public static FieldBattleBinding[] CompileFieldBattles(IReadOnlyList<BattleEncounterActionSO> actions)
        {
            if (actions == null) throw new ArgumentNullException(nameof(actions));
            var values = new FieldBattleBinding[actions.Count]; var ids = new HashSet<string>(StringComparer.Ordinal);
            var compiled = new Dictionary<FieldBattleProfileSO, FieldBattleDefinition>();
            for (int i = 0; i < values.Length; i++)
            {
                var action = actions[i];
                if (!action || !ids.Add(action.Id)) throw new ArgumentException("Missing or duplicate field battle action.");
                if (!action.Field) throw new ArgumentException("Missing field battle profile on " + action.name);
                if (!compiled.TryGetValue(action.Field, out var field)) compiled.Add(action.Field, field = action.CompileField());
                values[i] = new FieldBattleBinding(action.Id, field);
            }
            return values;
        }
    }
}
