using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Settings")]
    public sealed class EncounterSettingsSO : ScriptableObject
    {
        [SerializeField] private CampaignRelationsSO relations;
        [SerializeField] private EncounterPartyPolicySO[] policies = Array.Empty<EncounterPartyPolicySO>();
        internal CampaignRelationsSO Relations => relations;
        internal IReadOnlyList<EncounterPartyPolicySO> Policies => policies;
    }
}
