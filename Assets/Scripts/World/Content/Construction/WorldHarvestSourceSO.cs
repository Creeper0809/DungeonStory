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
        [Header("지상 자원")]
        [SerializeField] private WorldHarvestSourceSO sharesOrderWith;
        [SerializeField] private string orderLabel;
        [SerializeField] private WorldHarvestSourceSO afterHarvest;
        [SerializeField, Min(0)] private int remainsUnits;
        [SerializeField] private WorldHarvestSourceSO growsInto;
        [SerializeField, Min(0)] private int matureUnits;
        [SerializeField, Min(0)] private float growthSeconds;
        [SerializeField, Min(0)] private float roamSeconds;
        [SerializeField] private bool requiresShore;
        [SerializeField] private bool swims;
        public bool Swims => swims;
        [Header("야생동물과 사냥")]
        [SerializeField] private WorldItemSO huntingTool, huntingAmmo;
        [SerializeField] private bool retaliates;
        [SerializeField, Min(0)] private float animalHealth, alertRange, animalEvasion, fleeSeconds, strikeDamage;
        [SerializeField] private string discovery;
        public void ValidateLinks(System.Collections.Generic.HashSet<WorldHarvestSourceSO> registered)
        {
            void Check(WorldHarvestSourceSO linked)
            {
                if (linked && (!registered.Contains(linked) || linked.excavatesTerrain))
                    throw new System.ArgumentException($"Invalid surface source reference on {name}: {linked.name}.");
            }
            Check(afterHarvest); Check(growsInto); Check(sharesOrderWith);
            if (sharesOrderWith && sharesOrderWith.sharesOrderWith)
                throw new System.ArgumentException($"Use the primary harvest order on {name}.");
        }
        public HarvestGenerationGroup GenerationGroup => generationGroup;
        public WorldSymbolProfileSO Appearance => appearance;
        public string Id => WorldContentKey.Require(id, name);
        public HarvestDefinition Create(Func<WorldItemSO, string> itemId, Func<CharacterPerformanceSO, string> speedId,
            Func<WorldItemSO, string> equipmentId)
        {
            if (!huntingTool && (animalHealth > 0 || huntingAmmo || retaliates))
                throw new ArgumentException($"Missing hunting tool on {name}.");
            var wildlife = huntingTool ? new WildlifeProfile(huntingAmmo ? equipmentId(huntingTool) : itemId(huntingTool), huntingAmmo ? itemId(huntingAmmo) : null,
                retaliates, animalHealth, alertRange, animalEvasion, fleeSeconds, strikeDamage) : null;
            var life = wildlife != null || afterHarvest || growsInto || roamSeconds != 0 || swims || requiresShore || !string.IsNullOrWhiteSpace(discovery) ||
                remainsUnits != 0 || matureUnits != 0 || growthSeconds != 0
                ? new HarvestLife(afterHarvest ? afterHarvest.Id : null, remainsUnits, growsInto ? growsInto.Id : null,
                    matureUnits, growthSeconds, roamSeconds, requiresShore, discovery, swims, wildlife) : null;
            return new HarvestDefinition(Id, itemId(item), yieldUnits, workSeconds, workSpeed ? speedId(workSpeed) : null,
                excavatesTerrain, sharesOrderWith ? sharesOrderWith.Id : Id, sharesOrderWith ? sharesOrderWith.orderLabel : orderLabel, life);
        }
    }
}
