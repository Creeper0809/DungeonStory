using System;
using System.Collections.Generic;
using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Trade Action")]
    public sealed class TradeEncounterActionSO : EncounterActionSO
    {
        internal override IEncounterAction Compile(Func<string, IEncounterAction> resolver)
        {
            var action = resolver?.Invoke(Id);
            return action != null && action.Id == Id ? action : throw new ArgumentException("Missing field trade handler on " + name);
        }
    }
    public static partial class CampaignContentCompiler
    {
        public static string[] CompileTradeActions(IReadOnlyList<TradeEncounterActionSO> actions)
        {
            if (actions == null) throw new ArgumentNullException(nameof(actions));
            var result = new string[actions.Count]; var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < result.Length; i++)
            { if (!actions[i] || !seen.Add(actions[i].Id)) throw new ArgumentException("Missing or duplicate trade action."); result[i] = actions[i].Id; }
            return result;
        }
    }
}
