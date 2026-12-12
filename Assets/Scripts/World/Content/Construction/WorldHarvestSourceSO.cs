using System;
using DungeonStory.World.Construction;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public enum HarvestGenerationGroup { Resource, Tree }

    [CreateAssetMenu(menuName = "DungeonStory/World/Harvest Source")]
    public sealed class WorldHarvestSourceSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        [SerializeField] private WorldItemSO item;
        [SerializeField, Min(1)] private int yieldUnits = 1;
        [SerializeField, Min(.01f)] private float workSeconds = 1;
        [SerializeField] private CharacterPerformanceSO workSpeed;
        [SerializeField] private WorldSymbolProfileSO appearance;
        [SerializeField] private bool excavatesTerrain;
        [SerializeField] private HarvestGenerationGroup generationGroup;
        public HarvestGenerationGroup GenerationGroup => generationGroup;
        public WorldSymbolProfileSO Appearance => appearance;
        public string Id => WorldContentKey.Require(id, name);
        public HarvestDefinition Create(Func<WorldItemSO, string> itemId, Func<CharacterPerformanceSO, string> speedId) =>
            new HarvestDefinition(Id, itemId(item), yieldUnits, workSeconds, workSpeed ? speedId(workSpeed) : null, excavatesTerrain);
    }
}
