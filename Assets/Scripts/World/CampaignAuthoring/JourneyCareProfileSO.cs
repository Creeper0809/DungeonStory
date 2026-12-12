using System;
using DungeonStory.World.JourneyCare;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Journey Care Profile")]
    public sealed class JourneyCareProfileSO : ScriptableObject
    {
        [Serializable]
        private struct Supply
        {
            public WorldItemSO item;
            [Min(0)] public int unitsPerPerson;
            public SurgerySO procedure;
        }

        [SerializeField] private Supply[] supplies = Array.Empty<Supply>();
        [SerializeField] private bool automaticCamp = true;
        [SerializeField, Min(.01f)] private double checkSeconds = 1;
        [SerializeField, Min(1)] private int personalCapacity = 25;
        [SerializeField, Range(.01f, 1)] private double restEfficiency = 1;
        internal int PersonalCapacity => personalCapacity;

        internal JourneyCareDefinition Compile(string partyDefinition, Func<WorldItemSO, string> requireItem)
        {
            if (supplies == null) throw new ArgumentException($"Missing journey supplies on {name}.");
            var compiled = new JourneySupply[supplies.Length];
            for (int i = 0; i < compiled.Length; i++)
            {
                var supply = supplies[i];
                if (!supply.item || supply.unitsPerPerson < 0)
                    throw new ArgumentException($"Missing item or negative units at journey supply {i} on {name}.");
                compiled[i] = new JourneySupply(requireItem(supply.item), supply.unitsPerPerson,
                    supply.procedure ? supply.procedure.Id : null);
            }
            try
            {
                return new JourneyCareDefinition(partyDefinition, compiled, automaticCamp,
                    checkSeconds, personalCapacity, restEfficiency);
            }
            catch (ArgumentException error)
            {
                throw new ArgumentException($"Invalid journey care profile {name} for party {partyDefinition}: {error.Message}", error);
            }
        }
    }
}
