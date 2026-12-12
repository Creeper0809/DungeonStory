using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Medication")]
    public sealed class BodyMedicationSO : ScriptableObject
    {
        [Serializable] private struct Ingredient
        {
            public BodySubstanceSO substance;
            [Min(.000001f)] public double amount;
        }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private WorldItemSO item;
        [SerializeField] private bool oral = true;
        [SerializeField] private Ingredient[] ingredients = Array.Empty<Ingredient>();
        public string Id => WorldContentKey.Require(id, name);
        public WorldItemSO Item => item;
        internal BodyMedicationRule Compile(HashSet<BodySubstanceSO> substances, Predicate<WorldItemSO> registeredItem)
        {
            if (!item || registeredItem == null || !registeredItem(item))
                throw new ArgumentException("Medication requires a registered item: " + name);
            if (ingredients == null) throw new ArgumentException("Missing ingredients on " + name);
            var doses = Array.ConvertAll(ingredients, ingredient =>
            {
                if (!ingredient.substance || !substances.Contains(ingredient.substance))
                    throw new ArgumentException("Medication ingredient is not registered in the health profile: " + name);
                return new BodySubstanceDose(ingredient.substance.Id, ingredient.amount);
            });
            return new BodyMedicationRule(Id, label, item.Id, oral, doses);
        }
    }
}
