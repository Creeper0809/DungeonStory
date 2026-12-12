using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Prison Workshop")]
    public sealed class FacilityPrisonSO : FacilityFeatureSO
    {
        [SerializeField, Min(1)] private int places = 2, interviewsForConsent = 2;
        [SerializeField, Min(.1f)] private float interviewInterval = 2, workSeconds = 3;
        [SerializeField, Min(.1f)] private float mealSeconds = 20;
        [Tooltip("Outside the prison, remaining hit points must be at or below this fraction to surrender.")]
        [SerializeField, Range(0, 1)] private float surrenderHealth = .5f;
        [SerializeField] private MonsterFormSO monsterForm;
        [SerializeField] private ItemAmount[] inputs = Array.Empty<ItemAmount>();
        [SerializeField] private ItemAmount product;
        [SerializeField] private CharacterPerformanceSO workPerformance, carryPerformance;
        [SerializeField] private WorkProficiencySO secondaryWorkSkill;

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            var recipe = new FacilityRecipe(workSeconds, ItemAmount.CompileAll(inputs, relations.Item),
                new[] { product.Compile(relations.Item) });
            if (workPerformance ? !workPerformance.AcceptsWorkContext(secondaryWorkSkill) : secondaryWorkSkill != null)
                throw new ArgumentException("Invalid workshop performance or secondary proficiency on " + name);
            features.Prison = new PrisonWorkshop(places, interviewsForConsent, interviewInterval, surrenderHealth,
                relations.MonsterForm(monsterForm), recipe, relations.Performance(workPerformance),
                secondaryWorkSkill ? relations.WorkProficiency(secondaryWorkSkill) : null,
                carryPerformance ? relations.WorkSpeed(carryPerformance) : null, mealSeconds);
        }
    }
}
