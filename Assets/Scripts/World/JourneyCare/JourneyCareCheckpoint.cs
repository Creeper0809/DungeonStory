using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.JourneyCare
{
    [Serializable] public sealed class JourneyCareCheckpoint
    {
        public uint random;
        public SavedJourneyPack[] packs = Array.Empty<SavedJourneyPack>();
        public SavedJourneyCamp[] camps = Array.Empty<SavedJourneyCamp>();
    }
    [Serializable] public sealed class SavedJourneyPack { public string actor; public int capacity; public SavedJourneyStack[] stock; public SavedStockLot[] food; }
    [Serializable] public sealed class SavedJourneyStack { public string item; public int units; }
    [Serializable] public sealed class SavedJourneyCamp { public string party; public SavedJourneyRest[] rests; }
    [Serializable] public sealed class SavedJourneyRest { public string actor, activity; public double elapsed; public bool done; }

    public sealed partial class JourneyCare
    {
        public JourneyCareCheckpoint Capture()
        {
            var livePacks = new List<SavedJourneyPack>(); var liveCamps = new List<SavedJourneyCamp>();
            var saved = new JourneyCareCheckpoint { random = random };
            foreach (var row in personal)
            {
                if (!characters.Exists(row.Key)) continue;
                var snapshot = row.Value.Stock.CaptureDurableStock();
                var stacks = new SavedJourneyStack[snapshot.Length];
                for (int i = 0; i < stacks.Length; i++) { var stack = snapshot[i]; stacks[i] = new() { item = stack.Item, units = stack.Count }; }
                livePacks.Add(new() { actor = row.Key, capacity = row.Value.Stock.Capacity, stock = stacks, food = row.Value.Stock.CaptureLots() });
            }
            foreach (var row in camps)
            {
                if (!travel.TryRead(row.Key, out var party) || !party.Resting) continue;
                var rests = new SavedJourneyRest[row.Value.Sleepers.Count]; int slot = 0;
                foreach (var sleeper in row.Value.Sleepers) rests[slot++] = new() { actor = sleeper.Key, activity = sleeper.Value.Activity, elapsed = sleeper.Value.Elapsed, done = sleeper.Value.Done };
                liveCamps.Add(new() { party = row.Key, rests = rests });
            }
            saved.packs = livePacks.ToArray(); saved.camps = liveCamps.ToArray(); return saved;
        }
        public void Restore(JourneyCareCheckpoint saved)
        {
            if (saved == null || saved.random == 0 || saved.packs == null || saved.camps == null || personal.Count != 0 || camps.Count != 0)
                throw new ArgumentException("Invalid journey care checkpoint.");
            var newPacks = new Dictionary<string, PersonalPack>(StringComparer.Ordinal);
            foreach (var row in saved.packs)
            {
                if (row == null || row.actor == null || !characters.Exists(row.actor) || characters.IsResident(row.actor) || row.capacity <= 0 || row.stock == null || newPacks.ContainsKey(row.actor))
                    throw new ArgumentException("Invalid journey personal pack.");
                var contents = new InventoryStack[row.stock.Length];
                for (int i = 0; i < contents.Length; i++)
                {
                    var stack = row.stock[i];
                    if (stack == null) throw new ArgumentException("Invalid journey personal stock.");
                    contents[i] = new(stack.item, stack.units);
                }
                var stock = StockInventory.FromSavedStock(row.capacity, contents, acceptsItem, mass, food: row.food,
                    requiresIdentity: individualItems == null ? null : individualItems.IsIndividualProduct);
                var pack = new PersonalPack(row.capacity, acceptsItem, mass, row.actor, characters.CarryingFactor, stock);
                BindPack(stock, row.actor, row.food);
                newPacks.Add(row.actor, pack);
            }
            var newCamps = new Dictionary<string, Camp>(StringComparer.Ordinal);
            parties.Clear(); travel.CollectParties(parties);
            foreach (var row in saved.camps)
            {
                if (row == null || row.party == null || row.rests == null || newCamps.ContainsKey(row.party) ||
                    !travel.TryRead(row.party, out var party) || !party.Resting || party.Following != null || !definitions.ContainsKey(party.Definition.Id)) throw new ArgumentException("Invalid saved camp.");
                CollectPeople(party); var camp = new Camp();
                foreach (var rest in row.rests)
                {
                    if (rest == null || !recipients.Contains(rest.actor) || camp.Sleepers.ContainsKey(rest.actor) ||
                        !characters.CanResumeRest(rest.activity, rest.elapsed, rest.done)) throw new ArgumentException("Invalid saved camp rest.");
                    camp.Sleepers.Add(rest.actor, new(rest.activity) { Elapsed = rest.elapsed, Done = rest.done });
                }
                newCamps.Add(row.party, camp);
            }
            foreach (var party in parties) if (party.Resting && party.Following == null && !newCamps.ContainsKey(party.Id)) throw new ArgumentException("Resting travel party has no camp.");
            foreach (var row in newPacks) personal.Add(row.Key, row.Value);
            foreach (var row in newCamps) camps.Add(row.Key, row.Value);
            random = saved.random;
            // Incomplete treatment restarts from unspent material. A completed attempt is already in body, bag and journal.
        }
    }
}
