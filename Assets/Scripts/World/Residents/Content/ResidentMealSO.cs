using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Actions/Consume Stocked Item")]
    public sealed class ResidentMealSO : ResidentExecutorSO
    {
        public override ResidentActivityKind? ObservedKind => ResidentActivityKind.Consumption;
        [SerializeField] private WorldTagSO foodTag;
        [SerializeField] private ResidentNeedSO need;
        [SerializeField] private bool countsAsMeal = true;
        [SerializeField, Min(0)] private float eatingSeconds = 3;
        [Tooltip("Scale need relief by the nutrition efficiency of the consumer.")]
        [SerializeField] private bool providesNutrition;
        [Tooltip("Optional journal event published when the reserved item is consumed.")]
        [SerializeField] private ResidentJournalEventSO completedEvent;
        [UnityEngine.Serialization.FormerlySerializedAs("hungerRelief"), SerializeField, Range(0, 1)] private float relief = .65f;

        [Tooltip("Optional risky natural serving, used only after safe stocked servings fail.")]
        [SerializeField] private WorldItemSO naturalItem;
        [SerializeField, Min(1)] private int naturalUnits = 1;
        [SerializeField, Range(0, 1)] private float naturalBelow = .2f;
        [Tooltip("Additional illness exposure per unit of natural-water pollution concentration. Adds exposure only, never additional servings.")]
        [SerializeField, Min(0)] private float naturalPollutionExposureScale = 4;

        [Tooltip("After normal servings fail, reserve a matching consumable from ground stock or a warehouse below this satisfaction. Applies to food and drink.")]
        [SerializeField] private bool allowGroundFood;
        [Tooltip("Collect a safe stocked serving directly before looking for a service seat. Useful for drinking; risky natural servings keep their separate threshold.")]
        [SerializeField] private bool preferDirectPickup;
        [SerializeField, Min(0)] private float maximumDiningSeconds;
        [SerializeField, Range(0, 1)] private float groundFoodBelow = .2f;
        [SerializeField, Range(0, 1)] private float groundFoodMoodCost = .02f;
        [SerializeField, Min(.01f)] private float groundFoodMoodSeconds = 120;

        internal override ResidentExecutor Compile(ResidentActionContent content)
        {
            if (foodTag == null || !content.HasTag(foodTag))
                throw new ArgumentException($"Missing or unregistered food tag on {name}.");
            if (!need || !content.NeedSlots.TryGetValue(need, out int slot)) throw new ArgumentException($"Unregistered need on {name}.");
            if (naturalItem && content.HasItem?.Invoke(naturalItem) != true)
                throw new ArgumentException($"Unregistered natural intake item {naturalItem.name} on {name}.");
            if (!float.IsFinite(naturalPollutionExposureScale) || naturalPollutionExposureScale < 0)
                throw new ArgumentException("Invalid natural pollution exposure on " + name);
            var kind = completedEvent && content.Events != null ? completedEvent.BindTo(content.Events) : null;
            if (!float.IsFinite(eatingSeconds) || eatingSeconds < 0) throw new ArgumentException("Invalid eating duration on " + name);
            if (allowGroundFood && (!(groundFoodBelow >= 0 && groundFoodBelow <= 1) || !(groundFoodMoodCost >= 0 && groundFoodMoodCost <= 1)))
                throw new ArgumentException("Invalid direct consumption threshold or discomfort on " + name);
            var discomfort = allowGroundFood && groundFoodMoodCost > 0 ? new MoodEffectDefinition("primitive:ground-food", -groundFoodMoodCost, groundFoodMoodSeconds, countsAsMeal ? "간이 식사의 불편함" : "간이 음용의 불편함") : null;
            if (preferDirectPickup && !allowGroundFood) throw new ArgumentException("Direct pickup requires stocked pickup support on " + name);
            if (!float.IsFinite(maximumDiningSeconds) || maximumDiningSeconds < 0) throw new ArgumentException("Invalid dining travel time on " + name);
            return new ResidentConsumeExecutor(foodTag.Key, relief, slot, countsAsMeal, providesNutrition, kind, naturalItem ? naturalItem.Id : null, naturalUnits, naturalBelow, eatingSeconds, allowGroundFood, groundFoodBelow, discomfort, naturalPollutionExposureScale, preferDirectPickup, maximumDiningSeconds);
        }
    }
}
