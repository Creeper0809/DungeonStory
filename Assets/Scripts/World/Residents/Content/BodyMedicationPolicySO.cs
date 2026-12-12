using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Automatic Oral Medication Policy")]
    public sealed class BodyMedicationPolicySO : ScriptableObject
    {
        [SerializeField] private BodyMedicationSO medication;
        [SerializeField, Min(0)] private double minimumIntervalSeconds = 60;
        [Tooltip("Maximum amount after a dose, as a fraction of each ingredient's toxic dose.")]
        [SerializeField, Range(.001f, 1)] private double maximumBodyBurden = .5;
        [Tooltip("At least one authored condition must match the current body.")]
        [SerializeField] private MedicationConditionSO[] conditions = Array.Empty<MedicationConditionSO>();

        internal BodyMedicationPolicy Compile(Predicate<WorldItemSO> registeredItem)
        {
            if (!medication || !medication.Item || registeredItem?.Invoke(medication.Item) != true || conditions == null)
                throw new ArgumentException("Automatic medication requires a registered medication item and condition lists: " + name);
            var compiled = new BodyMedicationCondition[conditions.Length];
            var seen = new HashSet<MedicationConditionSO>();
            for (int i = 0; i < conditions.Length; i++)
            {
                var condition = conditions[i];
                if (!condition || !seen.Add(condition)) throw new ArgumentException("Missing or duplicate medication condition: " + name);
                compiled[i] = condition.Compile();
            }
            return new BodyMedicationPolicy(medication.Id, medication.Item.Id, minimumIntervalSeconds, maximumBodyBurden, compiled);
        }
    }
}
