using System;
using DungeonStory.World.Trade;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Caravan Route")]
    public sealed class CaravanRouteSO : IncomingRouteSO
    {
        [SerializeField] private TradeCaravanSO caravan;
        [SerializeField, Min(1)] private int people = 1;
        [SerializeField] private WorldItemSO[] equipment = Array.Empty<WorldItemSO>();

        internal CaravanRouteDefinition Compile(Func<WorldItemSO, string> requireEquipment)
        {
            if (!caravan) throw new ArgumentException("Missing caravan on route " + name);
            if (!Origin || !Origin.AllowsCaravanOrigin) throw new ArgumentException("Site does not allow caravan departures on " + name);
            if (equipment == null) throw new ArgumentException("Missing caravan equipment list on " + name);
            var items = new string[equipment.Length];
            for (int i = 0; i < items.Length; i++)
            {
                if (!equipment[i]) throw new ArgumentException($"Missing equipment at {i} on caravan route {name}.");
                items[i] = requireEquipment(equipment[i]);
            }
            return new CaravanRouteDefinition(caravan.Id, CompileOrigin(), people, items);
        }
    }
}
