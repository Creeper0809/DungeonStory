using System;
using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Pass Action")]
    public sealed class PassEncounterActionSO : EncounterActionSO
    {
        internal override IEncounterAction Compile(Func<string, IEncounterAction> resolver) => new PassEncounterAction(Id);
    }
}
