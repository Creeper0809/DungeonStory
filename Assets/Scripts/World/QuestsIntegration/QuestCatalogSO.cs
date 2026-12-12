using System;
using System.Collections.Generic;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Catalog")]
    public sealed class QuestCatalogSO : ScriptableObject
    {
        [SerializeField] private QuestDefinitionSO[] quests = Array.Empty<QuestDefinitionSO>();
        public IReadOnlyList<QuestDefinitionSO> Definitions => Array.AsReadOnly(quests);
    }
}
