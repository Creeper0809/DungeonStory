using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private void InitializeDefenseOccupants()
        {
            DefenseSimulation.AddOccupants(new WorldDefenseOccupants(this));
            actors.BindMovementErrorReporter(UnityEngine.Debug.LogException);
            Shops.BindMovementErrorReporter(UnityEngine.Debug.LogException);
            custody.BindMovementErrorReporter(UnityEngine.Debug.LogException);
            actors.Moved += DefenseSimulation.NotifyMovement;
            Shops.Moved += DefenseSimulation.NotifyMovement;
            custody.Moved += DefenseSimulation.NotifyMovement;
        }
        // Home residents, admitted customers and detained visitors are authorized.
        // Unauthorized is supplied by external occupant sources that own an actual permission rule.
        private sealed class WorldDefenseOccupants : IDefenseOccupants
        {
            private readonly GridWorld world;
            private readonly List<string> residents = new();
            private long rosterRevision = -1;
            internal WorldDefenseOccupants(GridWorld world) => this.world = world;
            private void RefreshRoster()
            {
                if (rosterRevision == world.actors.LocalActorsRevision) return;
                rosterRevision = world.actors.LocalActorsRevision; residents.Clear();
                foreach (var actor in world.actors.Members)
                    if (!actor.IsVisiting && !actor.OnExpedition) residents.Add(actor.Id);
            }
            public int Count
            { get { RefreshRoster(); return residents.Count + world.Shops.Customers.Count + world.Captivity.Prisoners.Count; } }
            public DefenseOccupant Read(int index)
            {
                RefreshRoster();
                if (index < residents.Count)
                {
                    string id = residents[index];
                    if (!world.actors.TryFind(id, out var actor)) throw new InvalidOperationException("Home defense occupant vanished: " + id);
                    var cell = actor.Cell; var goal = cell; float x = cell.X, y = cell.Y;
                    if (world.Construction.Workforce.TryReadWorker(id, out var worker) && worker.NextCell is CellCoord next)
                    { goal = next; x += (next.X - cell.X) * worker.TravelFraction; y += (next.Y - cell.Y) * worker.TravelFraction; }
                    return new DefenseOccupant(id, 1_000_000_000L + index, cell, goal, x, y, !actor.OnExpedition, false, false);
                }
                index -= residents.Count;
                if (index < world.Shops.Customers.Count)
                {
                    var customer = world.Shops.Customers[index];
                    float x = customer.Cell.X + (customer.NextCell.X - customer.Cell.X) * customer.TravelFraction;
                    float y = customer.Cell.Y + (customer.NextCell.Y - customer.Cell.Y) * customer.TravelFraction;
                    return new DefenseOccupant(customer.CharacterId, 2_000_000_000L + customer.Id, customer.Cell, customer.NextCell, x, y, true, false, false);
                }
                index -= world.Shops.Customers.Count;
                var prisoner = world.Captivity.Prisoners[index];
                return new DefenseOccupant(prisoner.CharacterId, 3_000_000_000L + index, prisoner.Cell, prisoner.Cell,
                    prisoner.X, prisoner.Y, true, false, false);
            }
            public bool IsDowned(string characterId) => !world.actors.TryFind(characterId, out var actor) || actor.IsDowned;
            public bool TryLegacyHit(string characterId, uint seed, double injuryFraction) =>
                world.actors.TryApplyCombatHit(characterId, seed, injuryFraction, out _);
        }
    }
}
