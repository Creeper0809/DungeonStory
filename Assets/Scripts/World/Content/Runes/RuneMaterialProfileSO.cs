using System;
using System.Collections.Generic;
using DungeonStory.World.Runes;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Runes/Material profile")]
    public sealed class RuneMaterialProfileSO : ScriptableObject
    {
        [SerializeField] private WorldItemSO item;
        [SerializeField] private WorldTagSO[] materialTags = Array.Empty<WorldTagSO>();
        [SerializeField] private WorldTagSO[] reactivePairTags = Array.Empty<WorldTagSO>();
        [SerializeField] private CombatStatusSO primaryKeyword;
        [SerializeField] private double instabilityBonus = .25, bonusPower;
        [SerializeField] private bool isNonLethal, isFluid;

        public MaterialItemDescriptor Compile(Func<WorldItemSO, string> resolveItem,
            Func<WorldTagSO, string> resolveTag, Func<CombatStatusSO, string> resolveStatus)
        {
            string id = RuneRelations.Require(item, resolveItem, name);
            var original = item.Compile(tag => RuneRelations.Require(tag, resolveTag, id) == tag.Key);
            var tags = new List<string>(original.tags);
            foreach (var tag in RuneRelations.Tags(materialTags, resolveTag, id))
                if (!tags.Contains(tag)) tags.Add(tag);
            return new MaterialItemDescriptor(id, item.DisplayName, original.unitMassGrams, tags,
                RuneRelations.Tags(reactivePairTags, resolveTag, id), instabilityBonus,
                primaryKeyword ? RuneRelations.Require(primaryKeyword, resolveStatus, id) : null,
                bonusPower, isNonLethal, isFluid);
        }
    }
}
