using System;
using DungeonStory.World.Runes;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Runes/Rune")]
    public sealed class RuneDefinitionSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private RuneCategory category;
        [SerializeField] private RuneTier tier;
        [SerializeField] private RunePreTriggerEffect preTriggerEffect;
        [SerializeField] private RunePostTriggerEffect postTriggerEffect;
        [SerializeField] private bool acceptsMaterialItem, materialOptional;
        [SerializeField, Min(0)] private int baseMaterialUnits = 1;
        [SerializeField] private WorldTagSO[] requiredMaterialTags = Array.Empty<WorldTagSO>();
        [SerializeField] private WorldTagSO[] catalystTags = Array.Empty<WorldTagSO>();
        [SerializeField] private CombatStatusSO statusKeyword;
        [SerializeField] private double outputCost = 1;
        [SerializeField] private long massBudgetGrams;
        [SerializeField] private double cooldownMultiplier = 1, instabilityContribution, powerMultiplier = 1, rangeMultiplier = 1;
        [SerializeField] private int accumulations = 3, splitCount = 2;
        [SerializeField, Min(1)] private int chainTargets = 3, bounceCount = 3;
        [SerializeField, Min(2)] private int burstCount = 3;
        [SerializeField, Min(0.01f)] private double burstIntervalSeconds = 0.15;
        [SerializeField] private double delaySeconds = .5, costMultiplier = .5, healthCost = 1, fearCost = 1;

        public string Id => WorldContentKey.Require(id, name);

        public RuneDefinition Compile(Func<WorldTagSO, string> resolveTag, Func<CombatStatusSO, string> resolveStatus) =>
            new(Id, displayName, category, tier, postTriggerEffect, preTriggerEffect, acceptsMaterialItem,
                RuneRelations.Tags(requiredMaterialTags, resolveTag, Id), acceptsMaterialItem ? baseMaterialUnits : 0,
                outputCost, massBudgetGrams, cooldownMultiplier, instabilityContribution, powerMultiplier, rangeMultiplier,
                statusKeyword ? RuneRelations.Require(statusKeyword, resolveStatus, Id) : null,
                RuneRelations.Tags(catalystTags, resolveTag, Id), accumulations, splitCount, delaySeconds,
                costMultiplier, healthCost, fearCost, materialOptional, chainTargets, bounceCount,
                burstCount, burstIntervalSeconds);
    }
}
