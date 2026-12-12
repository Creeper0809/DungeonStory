using System;
using DungeonStory.World.Expeditions;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Fort Supply Route")]
    public sealed class FortSupplyRouteSO : ScriptableObject
    {
        [SerializeField] private string id;
        [SerializeField] private WorldSiteSO destination;
        [SerializeField] private TravelPartySO party;
        [SerializeField] private WorldItemSO item;
        [SerializeField] private CharacterSpeciesSO escortSpecies;
        [SerializeField, Min(1)] private int units = 1;
        [SerializeField, Min(.01f)] private double interval = 300;
        internal FortSupplyRouteDefinition Compile(string source, Predicate<WorldItemSO> registered,
            Converter<CharacterSpeciesSO, string> resolveSpecies = null)
        {
            if (!destination || !party || !item || !registered(item)) throw new ArgumentException("Missing supply destination, convoy or registered equipment on " + name);
            if (!destination.Battlefield) throw new ArgumentException("A supply destination needs a garrison/economy template: " + name);
            return new FortSupplyRouteDefinition(id, source, destination.Id, party.Id, item.Id, units, interval,
                escortSpecies: CampaignContentCompiler.RequireSpecies(escortSpecies, resolveSpecies, name));
        }
    }
}
