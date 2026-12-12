using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Health Profile")]
    public sealed class BodyHealthProfileSO : ScriptableObject
    {
        internal bool ContainsPathogen(BodyPathogenSO pathogen) => pathogen && Array.IndexOf(pathogens, pathogen) >= 0;
        [SerializeField] private BodyCapacitySO immuneCapacity;
        [SerializeField] private BodySubstanceSO[] substances = Array.Empty<BodySubstanceSO>();
        [SerializeField] private BodyMedicationSO[] medications = Array.Empty<BodyMedicationSO>();
        [SerializeField] private BodyPathogenSO[] pathogens = Array.Empty<BodyPathogenSO>();
        [SerializeField] private BodyVaccineSO[] vaccines = Array.Empty<BodyVaccineSO>();

        [SerializeField] private BodyPregnancyComplicationSO[] complications = Array.Empty<BodyPregnancyComplicationSO>();

        internal BodyHealthProfile Compile(Dictionary<BodyCapacitySO, int> columns,
            WoundIllnessSO[] illnesses, Predicate<WorldItemSO> registeredItem)
        {
            if (immuneCapacity && !columns.ContainsKey(immuneCapacity))
                throw new ArgumentException("Unsupported immune capacity on " + name);
            var substanceSet = ValidateList(substances, entry => entry.Id);
            ValidateList(medications, entry => entry.Id);
            var pathogenSet = ValidateList(pathogens, entry => entry.Id);
            ValidateList(vaccines, entry => entry.Id);
            ValidateList(complications, entry => entry.Id);
            var illnessSet = new HashSet<WoundIllnessSO>(illnesses);
            return new BodyHealthProfile(Array.ConvertAll(substances, entry => entry.Compile(columns)),
                Array.ConvertAll(medications, entry => entry.Compile(substanceSet, registeredItem)),
                Array.ConvertAll(pathogens, entry => entry.Compile(illnessSet)),
                Array.ConvertAll(vaccines, entry => entry.Compile(pathogenSet)), immuneCapacity ? immuneCapacity.Id : null,
                Array.ConvertAll(complications, entry => entry.Compile(columns, illnessSet, substanceSet)));
        }

        private HashSet<T> ValidateList<T>(T[] entries, Func<T, string> identity) where T : ScriptableObject
        {
            if (entries == null) throw new ArgumentException("Missing health definition list on " + name);
            var assets = new HashSet<T>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
                if (!entry || !assets.Add(entry) || !ids.Add(identity(entry)))
                    throw new ArgumentException("Missing or repeated " + typeof(T).Name + " on " + name);
            return assets;
        }
    }
}
