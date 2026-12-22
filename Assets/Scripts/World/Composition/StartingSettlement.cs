using System;
using System.Collections.Generic;
using DungeonStory.World.GameStart;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public readonly struct StartingStock
    {
        public string Item { get; }
        public int Count { get; }
        public StartingStock(string item, int count)
        { if (string.IsNullOrWhiteSpace(item) || count < 0) throw new ArgumentException("Invalid starting stock."); Item = item; Count = count; }
    }
    public sealed class StartingFacility
    {
        public string Id { get; }
        public string Definition { get; }
        public CellCoord Cell { get; }
        public IReadOnlyList<StartingStock> Stock { get; }
        public StartingFacility(string id, string definition, CellCoord cell, StartingStock[] stock)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(definition) || stock == null) throw new ArgumentException("Invalid starting facility.");
            Id = id; Definition = definition; Cell = cell; Stock = Array.AsReadOnly((StartingStock[])stock.Clone());
        }
    }
    // Initialization transaction: the caller publishes only the fully prepared candidate world.
    public static class StartingSettlement
    {
        public static void Populate(GridWorld candidate, NewGameDraft draft, IReadOnlyList<BoundaryEdit> boundaries,
            IReadOnlyList<StartingFacility> facilities, IReadOnlyList<CellCoord> spawnCells, int bagCapacity,
            IReadOnlyList<string> personalEquipment = null,
            IReadOnlyDictionary<string, IReadOnlyList<string>> speciesEquipment = null)
        {
            if (candidate == null || draft == null || !draft.HasSettlement || boundaries == null || facilities == null ||
                spawnCells == null || spawnCells.Count < draft.Residents.Count || bagCapacity < 1)
                throw new ArgumentException("A fresh world and complete starting party are required.");
            if (!candidate.TryChangeBoundaries(boundaries, out _, out var failure)) throw new InvalidOperationException("Starting rooms: " + failure);
            foreach (var placement in facilities)
            {
                if (!candidate.FacilitySimulation.TryInstallInitial(placement.Id, placement.Definition, placement.Cell, 0, out var reason))
                    throw new InvalidOperationException("Starting facility " + placement.Id + ": " + reason);
                foreach (var stock in placement.Stock)
                    if (stock.Count > 0 && !candidate.Facilities.TryDepositItem(placement.Id, stock.Item, stock.Count))
                        throw new InvalidOperationException("Starting stock rejected: " + placement.Id + "/" + stock.Item);
            }
            for (int i = 0; i < draft.Residents.Count; i++)
            {
                var person = draft.Residents[i];
                if (!candidate.Construction.Workforce.TryAdd(person.Name, spawnCells[i], bagCapacity, origin: person.Origin) ||
                    !candidate.Residents.TryEnroll(person.Name, person.Origin.Seed, person.Origin.StartingBackground))
                    throw new InvalidOperationException("Starting resident rejected: " + person.Name);
                var equipment = personalEquipment;
                if (person.Origin.Species != null && speciesEquipment != null &&
                    speciesEquipment.TryGetValue(person.Origin.Species, out var selected))
                    equipment = selected ?? throw new ArgumentException("Missing starting species equipment list.");
                if (equipment != null && equipment.Count > 0 &&
                    !candidate.ReceiveStartingEquipment(person.Name, equipment))
                    throw new InvalidOperationException("Starting equipment rejected: " + person.Name);
            }
        }
    }
}
