using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Hygiene")]
    public sealed class ResidentHygieneProfileSO : ScriptableObject
    {
        [SerializeField, Min(1)] private double daySeconds = 600;
        [SerializeField, Range(0, 1)] private double dailySoil = .3;
        [SerializeField, Range(0, 1)] private double roughWashResidualSoil = .25;
        [SerializeField, Range(0, 1)] private double freshBelow = .08, dustAt = .45, foulAt = .8;
        [SerializeField, Min(1)] private int toiletRadius = 8, preparationRadius = 12;
        [SerializeField] private string[] sensitiveDuties = { ResidentWorkKinds.Cooking };
        [Tooltip("Toilet, refuse, carcass, raw meat, combat, hot work, excavation.")]
        [SerializeField] private double[] contactSoil = { .1, .4, .5, .1, .8, .4, .3 };
        [SerializeField] private BodyPathogenSO foodPathogen, woundPathogen;
        [SerializeField, Min(0)] private double dirtyMealDose = .4, dirtyTreatmentDose = .4;
        [Serializable] private struct ItemContact
        {
            public WorldItemSO item;
            public HygieneItemUse use;
            public HygieneContact contact;
        }
        [SerializeField] private ItemContact[] itemContacts = Array.Empty<ItemContact>();
        [SerializeField] private HygieneContact wasteContact = HygieneContact.Refuse;
        [Tooltip("Fresh, normal, dusty, foul: current body-state mood contribution.")]
        [SerializeField] private double[] bodyMood = { .03, 0, -.03, -.08 };
        private HygieneItemContactDefinition[] CompileContacts(Predicate<WorldItemSO> hasItem) => Array.ConvertAll(itemContacts ?? throw new ArgumentException("Missing hygiene contact list."),
            row => row.item && (hasItem == null || hasItem(row.item)) ? new HygieneItemContactDefinition(row.item.Id,row.use,row.contact) : throw new ArgumentException("Missing or unregistered hygiene contact item on " + name + ": " + row.item?.name));
        internal HygieneDefinition Compile(Predicate<WorldItemSO> hasItem, Predicate<BodyPathogenSO> hasPathogen)
        {
            foreach (var pathogen in new[] { foodPathogen, woundPathogen })
                if (pathogen && hasPathogen != null && !hasPathogen(pathogen))
                    throw new ArgumentException("Unregistered hygiene pathogen on " + name + ": " + pathogen.name);
            return new(daySeconds, dailySoil, freshBelow, dustAt, foulAt,
                toiletRadius, preparationRadius, sensitiveDuties, contactSoil, FoodPathogen, WoundPathogen, dirtyMealDose, dirtyTreatmentDose, CompileContacts(hasItem), bodyMood, wasteContact, roughWashResidualSoil);
        }
        public string FoodPathogen => foodPathogen ? foodPathogen.Id : null;
        public string WoundPathogen => woundPathogen ? woundPathogen.Id : null;
        public double DirtyMealDose => dirtyMealDose;
        public double DirtyTreatmentDose => dirtyTreatmentDose;
    }
}
