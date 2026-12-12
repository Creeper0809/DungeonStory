using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Restaurant Kitchen")]
    public sealed class FacilityKitchenSO : FacilityFeatureSO
    {
        [Serializable] private struct ServingTarget
        {
            public DiningMenuSO menu;
            [Min(0)] public int portions;
        }

        [Tooltip("Menus cooked for each order.")]
        [SerializeField] private DiningMenuSO[] menus = Array.Empty<DiningMenuSO>();
        [Tooltip("Menus and how many prepared portions to keep at the counter. Zero cooks to order.")]
        [SerializeField] private ServingTarget[] servingTargets = Array.Empty<ServingTarget>();
        [Tooltip("Cook recipes here. Disable for a serving counter that receives prepared dishes through hauling.")]
        [SerializeField] private bool preparesFood = true;

        internal override bool UsesRecipe(FacilityRecipeSO recipe)
        {
            foreach (var menu in menus ?? Array.Empty<DiningMenuSO>())
                if (menu != null && menu.UsesRecipe(recipe)) return true;
            foreach (var target in servingTargets ?? Array.Empty<ServingTarget>())
                if (target.menu != null && target.menu.UsesRecipe(recipe)) return true;
            return false;
        }
        internal override void ValidateAssembly(ISet<FacilityFeatureSO> features)
        {
            foreach (var menu in menus ?? Array.Empty<DiningMenuSO>()) if (menu) menu.ValidateAssembly(features);
            foreach (var target in servingTargets ?? Array.Empty<ServingTarget>()) if (target.menu) target.menu.ValidateAssembly(features);
        }

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            var recipes = new List<(DiningMenu, FacilityRecipe)>();
            foreach (var menu in menus ?? Array.Empty<DiningMenuSO>()) Add(menu, 0);
            foreach (var target in servingTargets ?? Array.Empty<ServingTarget>()) Add(target.menu, target.portions);
            if (recipes.Count == 0) throw new ArgumentException("Missing menus on kitchen " + name);
            features.Kitchen = new KitchenRecipes(recipes.ToArray(), preparesFood);

            void Add(DiningMenuSO menu, int target)
            {
                if (menu == null || target < 0) throw new ArgumentException("Invalid kitchen menu or serving target on " + name);
                recipes.Add(menu.Compile(relations, target));
            }
        }
    }
}
