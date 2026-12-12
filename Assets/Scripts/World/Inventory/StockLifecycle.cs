using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    // World execution handle. It owns game time and climate exposure, never item quantities.
    public sealed partial class StockLifecycle
    {
        internal sealed class Exposure
        {
            internal readonly PerishabilityDefinition Definition;
            private double anchor, exposure;
            internal double Rate { get; private set; }
            internal Exposure(PerishabilityDefinition definition, double now, double temperature)
            { Definition = definition; anchor = now; Rate = definition.RateAt(temperature); }
            internal double At(double now) => exposure + (now - anchor) * Rate;
            internal void Observe(double now, double temperature)
            { exposure = At(now); anchor = now; Rate = Definition.RateAt(temperature); }
        }
        private sealed class Climate
        {
            internal readonly string Id;
            internal IStockClimate Source;
            internal StockInventory Owner;
            internal double Temperature;
            internal readonly Dictionary<string, Exposure> Groups = new(StringComparer.Ordinal);
            internal readonly List<PreservationDeadline> Stocks = new();
            internal Climate(string id, double temperature) { Id = id; Temperature = temperature; }
        }

        private readonly Dictionary<string, PerishabilityDefinition> definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PerishabilityDefinition> profiles = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Climate> climates = new(StringComparer.Ordinal);
        private readonly List<PreservationDeadline> deadlines = new();
        private readonly HashSet<long> activeLotIds = new();
        private readonly List<StockInventory> expiredNotifications = new();
        private readonly List<Action> individualNotifications = new();
        private long nextLot;
        private bool bindingStarted, advancing;
        public double Now { get; private set; }
        public void ReserveRestoredLotIdsThrough(long maximum)
        {
            if (Now != 0 || activeLotIds.Count != 0 || maximum < 0 || maximum == long.MaxValue)
                throw new ArgumentException("Food identity reservation requires a fresh restore candidate.");
            nextLot = Math.Max(nextLot, maximum);
        }

        public bool TryRegisterDefinition(string item, PerishabilityDefinition definition)
        {
            if (bindingStarted || string.IsNullOrWhiteSpace(item) || definition == null || definitions.ContainsKey(item) ||
                profiles.TryGetValue(definition.Id, out var existing) && !ReferenceEquals(existing, definition)) return false;
            definitions.Add(item, definition); profiles[definition.Id] = definition; return true;
        }
        public void ObserveClimate(string context, double temperature)
        {
            if (string.IsNullOrWhiteSpace(context) || !double.IsFinite(temperature)) throw new ArgumentException("Invalid storage climate.");
            if (!climates.TryGetValue(context, out var climate)) { climates.Add(context, new Climate(context, temperature)); return; }
            if (climate.Temperature == temperature) return;
            foreach (var group in climate.Groups.Values) group.Observe(Now, temperature);
            climate.Temperature = temperature;
            for (int i = 0; i < climate.Stocks.Count; i++) Schedule(climate.Stocks[i]);
        }
        public void Bind(StockInventory stock, string context)
        {
            if (stock == null || context == null || !climates.ContainsKey(context)) throw new ArgumentException("A stock needs a known storage climate.");
            if (climates[context].Owner != null) throw new ArgumentException("Storage climate belongs to another container.");
            stock.BindLifecycle(this, context); bindingStarted = true;
        }
        public void ObserveClimate(IStockClimate source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.Id != null && climates.TryGetValue(source.Id, out var existing) && existing.Source != null && !ReferenceEquals(existing.Source, source))
                throw new ArgumentException("A storage climate already has another authority: " + source.Id);
            ObserveClimate(source.Id, source.ReadTemperature());
            climates[source.Id].Source = source;
        }
        public void Bind(StockInventory stock, IStockClimate source, bool ownsClimate = false)
        {
            ObserveClimate(source);
            if (ownsClimate && climates[source.Id].Owner != null) throw new ArgumentException("Storage climate already has an owner.");
            Bind(stock, source.Id);
            if (ownsClimate) climates[source.Id].Owner = stock;
        }
        public void BindRestored(StockInventory stock, IStockClimate source, SavedStockLot[] saved, bool ownsClimate = false, bool migrateUntrackedFood = false)
        {
            ObserveClimate(source);
            if (ownsClimate && climates[source.Id].Owner != null) throw new ArgumentException("Storage climate already has an owner.");
            BindRestored(stock, source.Id, saved, migrateUntrackedFood);
            if (ownsClimate) climates[source.Id].Owner = stock;
        }
        internal void ReleaseOwnedClimate(StockInventory stock, string context)
        {
            if (context == null || !climates.TryGetValue(context, out var climate) || !ReferenceEquals(climate.Owner, stock)) return;
            if (climate.Stocks.Count != 0) throw new InvalidOperationException("Retired storage climate still has food.");
            climates.Remove(context);
        }
        public void Relocate(StockInventory stock, string context)
        {
            if (stock == null || !ReferenceEquals(stock.Lifecycle, this) || context == null || !climates.ContainsKey(context))
                throw new ArgumentException("Cannot relocate stock into an unknown lifecycle or climate.");
            if (climates[context].Owner != null && !ReferenceEquals(climates[context].Owner, stock))
                throw new ArgumentException("Storage climate belongs to another container.");
            stock.RelocateClimate(context);
        }
        public void Advance(double seconds)
        {
            if (advancing || !double.IsFinite(seconds) || seconds < 0 || !double.IsFinite(Now + seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            advancing = true;
            try
            {
                foreach (var climate in climates.Values)
                    if (climate.Source != null && climate.Stocks.Count > 0)
                        ObserveClimate(climate.Id, climate.Source.ReadTemperature());
                Now += seconds;
                while (deadlines.Count > 0 && deadlines[0].NextDue <= Now)
                {
                    var stock = deadlines[0]; Remove(stock); stock.Expire(); Schedule(stock);
                }
                // All due claims settle before any observer can plan another delivery or recipe.
                for (int i = 0; i < expiredNotifications.Count; i++) expiredNotifications[i].FoodExpired();
                for (int i = 0; i < individualNotifications.Count; i++) individualNotifications[i]();
            }
            finally { expiredNotifications.Clear(); individualNotifications.Clear(); advancing = false; }
        }

        internal PerishabilityDefinition Definition(string item) => item != null && definitions.TryGetValue(item, out var result) ? result : null;
        internal long NextLot() => checked(++nextLot);
        internal void RegisterLot(long id)
        {
            if (!activeLotIds.Add(id)) throw new InvalidOperationException("A physical food lot already has an owner.");
        }
        internal void ForgetLot(long id) => activeLotIds.Remove(id);
        internal void NotifyExpiry(StockInventory stock)
        {
            if (advancing) expiredNotifications.Add(stock);
            else stock.FoodExpired();
        }
        internal void NotifyIndividualExpiry(Action notification)
        { if (advancing) individualNotifications.Add(notification); else notification(); }
        internal Exposure Group(string context, PerishabilityDefinition definition)
        {
            var climate = climates[context];
            if (!climate.Groups.TryGetValue(definition.Id, out var group))
                climate.Groups.Add(definition.Id, group = new Exposure(definition, Now, climate.Temperature));
            return group;
        }
        internal void Attach(PreservationDeadline stock, string context) => climates[context].Stocks.Add(stock);
        internal void Detach(PreservationDeadline stock, string context)
        { Remove(stock); climates[context].Stocks.Remove(stock); }

        // Indexed heap: at most one deadline per active physical stock; no abandoned timer objects.
        internal void Schedule(PreservationDeadline stock)
        {
            stock.RefreshDeadline();
            if (double.IsPositiveInfinity(stock.NextDue)) { Remove(stock); return; }
            if (stock.HeapIndex < 0) { stock.HeapIndex = deadlines.Count; deadlines.Add(stock); Up(stock.HeapIndex); }
            else { Up(stock.HeapIndex); Down(stock.HeapIndex); }
        }
        private void Remove(PreservationDeadline stock)
        {
            int index = stock.HeapIndex;
            if (index < 0) return;
            int last = deadlines.Count - 1; stock.HeapIndex = -1;
            if (index == last) { deadlines.RemoveAt(last); return; }
            var moved = deadlines[last]; deadlines[index] = moved; moved.HeapIndex = index; deadlines.RemoveAt(last);
            Up(index); Down(moved.HeapIndex);
        }
        private void Up(int index)
        {
            while (index > 0)
            {
                int parent = (index - 1) / 2;
                if (deadlines[parent].NextDue <= deadlines[index].NextDue) break;
                Swap(parent, index); index = parent;
            }
        }
        private void Down(int index)
        {
            while (index >= 0 && index * 2 + 1 < deadlines.Count)
            {
                int child = index * 2 + 1;
                if (child + 1 < deadlines.Count && deadlines[child + 1].NextDue < deadlines[child].NextDue) child++;
                if (deadlines[index].NextDue <= deadlines[child].NextDue) break;
                Swap(index, child); index = child;
            }
        }
        private void Swap(int a, int b)
        {
            var value = deadlines[a]; deadlines[a] = deadlines[b]; deadlines[b] = value;
            deadlines[a].HeapIndex = a; deadlines[b].HeapIndex = b;
        }
    }
}
