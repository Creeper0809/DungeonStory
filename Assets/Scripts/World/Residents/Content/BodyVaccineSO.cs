using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Vaccine")]
    public sealed class BodyVaccineSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private BodyPathogenSO pathogen;
        [SerializeField, Min(.000001f)] private double formationSeconds = 60;
        [SerializeField, Range(.001f, 1)] private double protection = .8;
        public string Id => WorldContentKey.Require(id, name);
        internal BodyVaccineRule Compile(HashSet<BodyPathogenSO> pathogens)
        {
            if (!pathogen || !pathogens.Contains(pathogen))
                throw new ArgumentException("Vaccine pathogen is not registered in the health profile: " + name);
            return new BodyVaccineRule(Id, label, pathogen.IllnessId, formationSeconds, protection);
        }
    }
}
