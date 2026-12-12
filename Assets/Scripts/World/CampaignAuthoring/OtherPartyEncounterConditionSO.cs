using System;
using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Other Party Condition")]
    public sealed class OtherPartyEncounterConditionSO : EncounterConditionSO
    {
        [SerializeField] private TravelPartySO other;
        internal override EncounterCondition Compile() => other ? new OtherPartyEncounterCondition(other.Id) : throw new ArgumentException("Missing other party on " + name);
    }
}
