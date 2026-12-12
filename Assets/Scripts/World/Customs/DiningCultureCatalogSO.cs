using System;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Customs
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Customs/Catalog")]
    public sealed class DiningCultureCatalogSO : ScriptableObject
    {
        [SerializeField] private DiningCustomSO[] customs = Array.Empty<DiningCustomSO>();
        [SerializeField] private HumanObservationSO[] observations = Array.Empty<HumanObservationSO>();
        public void Configure(CustomsSimulation simulation, ContentRelations relations, Predicate<ResidentActivitySO> registeredActivity) => simulation.Configure(
            Array.ConvertAll(customs, value => value ? value.Compile(relations,registeredActivity) : throw new ArgumentException("Missing dining custom.")),
            Array.ConvertAll(observations, value => value ? value.Compile(relations,registeredActivity) : throw new ArgumentException("Missing observation.")));
    }
}
