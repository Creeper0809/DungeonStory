using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Dining Menu")]
    public sealed class DiningMenuSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private FacilityRecipeSO recipe;
        [SerializeField, Min(0)] private int price = 1;
        [SerializeField, Min(.01f)] private float eatSeconds = 1;

        internal bool UsesRecipe(FacilityRecipeSO candidate) => recipe == candidate;
        internal void ValidateAssembly(System.Collections.Generic.ISet<FacilityFeatureSO> features) => recipe.ValidateAssembly(features);

        internal (DiningMenu menu, FacilityRecipe recipe) Compile(ContentRelations relations, int buffetTarget)
        {
            string key = WorldContentKey.Require(id, name);
            if (recipe == null) throw new ArgumentException("Missing recipe on dining menu " + key);
            var cooked = recipe.Compile(relations);
            if (cooked.OutputCount != 1 || cooked.Fluids?.Outputs.Count > 0)
                throw new ArgumentException("A dining menu requires one plated serving: " + key);
            return (new DiningMenu(key, cooked.Outputs[0].item, price, cooked.Seconds, eatSeconds, buffetTarget), cooked);
        }
    }
}
