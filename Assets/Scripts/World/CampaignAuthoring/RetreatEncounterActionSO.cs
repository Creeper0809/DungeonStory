using System;
using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Retreat Action")]
    public sealed class RetreatEncounterActionSO : EncounterActionSO
    {
        internal override IEncounterAction Compile(Func<string, IEncounterAction> resolver) => new RetreatEncounterAction(Id);
    }
}
