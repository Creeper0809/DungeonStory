using System;
using System.Collections.Generic;
using DungeonStory.World.Campaign;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private sealed class SettlementReadinessAccess : ISettlementReadiness
        {
            private readonly GridWorld world;
            private readonly List<ServiceLocation> sleeping = new();
            private readonly Func<string, string, bool> matches;
            internal SettlementReadinessAccess(GridWorld world)
            { this.world = world; matches = world.Facilities.MatchesItem; }

            public SettlementReadinessView ReadSettlementReadiness()
            {
                int residents = 0, armed = 0, beds = 0;
                double meals = 0;
                foreach (string id in world.Residents.EnrolledResidents)
                {
                    if (!world.actors.TryFind(id, out var actor) || actor.IsVisiting ||
                        !world.Construction.Workforce.TryReadWorker(id, out var worker)) continue;
                    residents++;
                    meals += Meals(worker.Bag);
                    if (actor.IsDowned) continue;
                    foreach (var worn in world.EquipmentQuery.ReadLoadout(id))
                    {
                        if (!worn.Usable) continue;
                        bool weapon = false;
                        foreach (var feature in worn.Definition.Features)
                            if (feature.Weapon != null || feature.Attack(worn.Condition).HasValue) { weapon = true; break; }
                        if (!weapon) continue;
                        armed++; break;
                    }
                }
                world.Residents.CopySleepLocations(sleeping);
                foreach (var place in sleeping)
                    if (world.Rooms.TryGetRoom(place.Cell, out var room) && room.IsEnclosed) beds += place.Capacity;
                // SupplySnapshots already includes facility outgoing stock and stockpiles.
                // Bags and ground piles are separate physical owners, never additional views of these stores.
                foreach (var store in world.Construction.SupplySnapshots) meals += Meals(store.Inventory);
                foreach (var pile in world.Construction.Ground.PileSnapshots) meals += Meals(pile.Inventory);
                return new SettlementReadinessView(residents, beds, meals, armed);
            }

            private double Meals(InventorySnapshot inventory)
            {
                double total = 0;
                for (int i = 0; i < inventory.StackCount; i++)
                {
                    var stack = inventory.GetStack(i);
                    if (stack.Usable > 0 && world.Residents.IsMealItem(stack.Item, matches)) total += stack.Usable;
                }
                return total;
            }
        }
    }
}
