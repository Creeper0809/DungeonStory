using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Combat;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private readonly List<string> trainingDummies = new();
        public bool TryRegisterTrainingDummy(string facilityId) =>
            !ticking && RegisterTrainingDummy(facilityId, false);

        private bool RegisterTrainingDummy(string facilityId, bool restoring)
        {
            if (string.IsNullOrWhiteSpace(facilityId) || actors.TryFind(facilityId, out _) ||
                !Facilities.TryGetSnapshot(facilityId, out var view) || !restoring && !view.Operational ||
                trainingDummies.Contains(facilityId)) return false;
            trainingDummies.Add(facilityId);
            return true;
        }

        internal bool TryReadTrainingDummy(string id, out CellCoord cell)
        {
            cell = default;
            if (id == null || !trainingDummies.Contains(id) ||
                !Facilities.TryGetSnapshot(id, out var facility) || !facility.Operational) return false;
            cell = facility.Cell;
            return true;
        }

        private CombatantStats? ReadWorldCombatant(string id) => TryReadTrainingDummy(id, out _)
            ? new CombatantStats(false, health: 1, walking: 0, construct: true, canAct: false, hasBody: false)
            : ReadSiegeCombatant(id);
        private bool DamageWorldCombatant(string id, uint seed, WeaponDamage damage) =>
            TryReadTrainingDummy(id, out _) ? StrikeTrainingDummy(id, damage.Amount) : DamageSiegeCombatant(id, seed, damage);
        internal bool StrikeTrainingDummy(string id, double damage)
        {
            if (!TryReadTrainingDummy(id, out _) || !Facilities.TryGetSnapshot(id, out var view)) return false;
            return damage == 0 || view.Definition.Durability == null || Facilities.TryDamageFacility(id, damage);
        }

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
            { get { RefreshRoster(); return residents.Count + world.Shops.Customers.Count + world.Captivity.Prisoners.Count + world.trainingDummies.Count; } }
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
                if (index >= world.Captivity.Prisoners.Count)
                {
                    int slot = index - world.Captivity.Prisoners.Count;
                    string id = world.trainingDummies[slot];
                    bool active = world.TryReadTrainingDummy(id, out var cell);
                    return new DefenseOccupant(id, 4_000_000_000L + slot, cell, cell, cell.X, cell.Y,
                        active, false, false, isDummy: true);
                }
                var prisoner = world.Captivity.Prisoners[index];
                return new DefenseOccupant(prisoner.CharacterId, 3_000_000_000L + index, prisoner.Cell, prisoner.Cell,
                    prisoner.X, prisoner.Y, true, false, false);
            }
            public bool IsDowned(string characterId) => !world.actors.TryFind(characterId, out var actor) || actor.IsDowned;
            public bool TryLegacyHit(string characterId, uint seed, double injuryFraction) =>
                world.actors.TryApplyCombatHit(characterId, seed, injuryFraction, out _, characterId);
        }
    }
}
