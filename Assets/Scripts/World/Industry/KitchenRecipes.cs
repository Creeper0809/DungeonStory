using System;
using System.Collections.Generic;

namespace DungeonStory.World.Industry
{
    internal sealed class KitchenRecipes
    {
        private readonly Dictionary<string, (DiningMenu menu, FacilityRecipe recipe)> recipes = new(StringComparer.Ordinal);
        internal IReadOnlyList<DiningMenu> Menus { get; }
        internal int BuffetTarget { get; }
        internal bool PreparesFood { get; }
        internal KitchenRecipes((DiningMenu menu, FacilityRecipe recipe)[] entries, bool preparesFood = true)
        {
            PreparesFood = preparesFood;
            var menus = new List<DiningMenu>(entries.Length);
            foreach (var entry in entries)
            {
                if (!recipes.TryAdd(entry.menu.Id, entry)) throw new ArgumentException("Duplicate dining menu: " + entry.menu.Id);
                BuffetTarget = Math.Max(BuffetTarget, entry.menu.BuffetTarget);
                menus.Add(entry.menu);
            }
            Menus = menus.AsReadOnly();
            if (!preparesFood && BuffetTarget == 0) throw new ArgumentException("A prepared-food counter needs serving targets.");
        }

        internal bool ContainsRecipe(string key)
        {
            foreach (var entry in recipes.Values) if (entry.recipe.Key == key) return true;
            return false;
        }

        internal FacilityRecipe Find(string id) => id != null && recipes.TryGetValue(id, out var entry) ? entry.recipe : null;
        internal bool TryFindBuffet(string id, out (DiningMenu menu, FacilityRecipe recipe) entry)
        {
            entry = default;
            return BuffetTarget > 0 && id != null && recipes.TryGetValue(id, out entry);
        }
        internal Predicate<string> FluidFilter()
        {
            if (!PreparesFood) return null;
            var kinds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in recipes.Values)
            {
                if (entry.recipe.Fluid != null) kinds.Add(entry.recipe.Fluid);
                if (entry.recipe.Fluids != null) foreach (var row in entry.recipe.Fluids.Inputs)
                    if (row.Reservoir == Inventory.FluidExchange.PrimaryReservoir) kinds.Add(row.Kind);
            }
            return kinds.Count == 0 ? null : kinds.Contains;
        }

        internal void ValidateStorage(FacilityDefinition definition)
        {
            int space = definition.Capacity;
            var panItems = new HashSet<string>(StringComparer.Ordinal);
            foreach (var menu in Menus)
            {
                var recipe = recipes[menu.Id].recipe;
                if (recipe.Treatment != null) throw new ArgumentException("Fluid treatment requires a tank production recipe, not a dining menu: " + menu.Id);
                if (PreparesFood)
                {
                    if (recipe.Fluid != null && definition.FluidIntake?.AllowsKind(recipe.Fluid) == false)
                        throw new ArgumentException("Kitchen intake rejects menu fluid: " + menu.Id);
                    definition.ValidateFluidStorage(recipe);
                    recipe.ValidateStorage("Kitchen menu " + menu.Id, definition.Capacity, definition.AllowsItem,
                        storesProducts: false, fluidCapacity: definition.FluidCapacity);
                }
                if (BuffetTarget == 0) continue;
                if (menu.BuffetTarget <= 0 || menu.BuffetTarget > space || !definition.AllowsItem(menu.Item) || !panItems.Add(menu.Item))
                    throw new ArgumentException("Buffet menus need a distinct accepted dish and a positive target within pantry capacity: " + menu.Id);
                foreach (var row in recipe.Inputs)
                    if (row.item == menu.Item) throw new ArgumentException("A buffet recipe cannot consume its own prepared dish: " + menu.Id);
                space -= menu.BuffetTarget;
            }
        }

    }
}
