using System;
using System.Collections.Generic;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Fire.Work
{
    public sealed class FireWorkDefinition
    {
        public IReadOnlyList<string> AllowedItems { get; }
        public int CarryUnits { get; }
        public double BurstSeconds { get; }
        public FireWorkDefinition(string waterItem, int carryUnits, double burstSeconds)
            : this(new[] { waterItem }, carryUnits, burstSeconds) { }
        public FireWorkDefinition(IReadOnlyList<string> allowedItems, int carryUnits, double burstSeconds)
        {
            if (allowedItems == null || allowedItems.Count == 0 || carryUnits < 1 || !double.IsFinite(burstSeconds) || burstSeconds <= 0)
                throw new ArgumentException("Invalid firefighting supply definition.");
            var copied = new string[allowedItems.Count]; var unique = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copied.Length; i++)
                if (string.IsNullOrWhiteSpace(copied[i] = allowedItems[i]) || !unique.Add(copied[i]))
                    throw new ArgumentException("Missing or duplicate firefighting item.");
            AllowedItems = Array.AsReadOnly(copied); CarryUnits = carryUnits; BurstSeconds = burstSeconds;
        }
        internal bool Allows(string item) { for (int i = 0; i < AllowedItems.Count; i++) if (AllowedItems[i] == item) return true; return false; }
    }
    [Serializable] public sealed class SavedFireDuty
    {
        public string actor, target, source, item;
        public long generation;
        public int remaining;
        public bool collected;
        public double burst;
    }

    // The provider owns the job; station duty owns walking and Inventory owns every unit.
    public sealed class FirefightingWork : IResidentStationWork, IResidentStationCargo
    {
        private static readonly IReadOnlyList<(string kind, StationDutyOptions options)> duties =
            Array.AsReadOnly(new[] { (ResidentWorkKinds.Firefighting, new StationDutyOptions(false, true, "Extinguishing")) });
        private static readonly Footprint Contact = new(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure, SupportRequirement.None, blocksMovement: true);
        private readonly IFireQuery fires;
        private readonly IFireResponse response;
        private readonly IActivitySupplies supplies;
        private readonly Action<string, string> completed;
        private readonly Dictionary<string, Trip> byActor = new(StringComparer.Ordinal);
        private readonly HashSet<string> targets = new(StringComparer.Ordinal);
        private readonly List<string> expired = new();
        private FireWorkDefinition definition;
        private WorkplaceApproach? candidate;

        public FirefightingWork(IFireQuery fires, IFireResponse response, IActivitySupplies supplies,
            Action<string, string> completed)
        { this.fires = fires; this.response = response; this.supplies = supplies; this.completed = completed; }
        public void Configure(FireWorkDefinition definition)
        {
            if (byActor.Count != 0) throw new InvalidOperationException("Cannot change firefighting supplies during work.");
            this.definition = definition ?? throw new ArgumentNullException(nameof(definition));
        }
        public void CopyDefinitionTo(FirefightingWork other) { if (definition != null) other.Configure(definition); }
        public bool HoldsAssignment(string actor, string station = null) => actor != null && byActor.TryGetValue(actor, out var trip) &&
            (station == null || trip.Station == station);
        public bool AcceptsHeldCargo(string actor, string kind) => kind == ResidentWorkKinds.Firefighting &&
            byActor.TryGetValue(actor, out var trip) && trip.Collected && trip.Remaining > 0 &&
            supplies.CarriedUnits(actor, trip.Item) >= trip.Remaining;
        IReadOnlyList<(string kind, StationDutyOptions options)> IResidentStationWork.Duties => duties;
        bool IResidentStationWork.HasStationWork
        {
            get
            {
                if (definition == null) return false;
                for (int i = 0; i < fires.Count; i++) if (fires.ReadAt(i).Burning && !targets.Contains(fires.ReadAt(i).Id)) return true;
                return false;
            }
        }
        bool IResidentStationWork.TryGetCommittedWorkKind(string actor, out string kind)
        { kind = HoldsAssignment(actor) ? ResidentWorkKinds.Firefighting : null; return kind != null; }
        bool IResidentStationWork.TryGetAssignedStation(string actor, out string station)
        { station = byActor.TryGetValue(actor, out var trip) && Current(trip) ? trip.Station : null; return station != null; }
        private bool Current(Trip trip) => fires.TryRead(trip.Target, out var fire) && fire.Burning && fire.Generation == trip.Generation;

        public bool TryReadApproach(string station, out WorkplaceApproach approach)
        {
            approach = default;
            if (candidate is { } pending && pending.Id == station) { approach = pending; return true; }
            foreach (var trip in byActor.Values)
            {
                if (trip.SourceStation == station && supplies.TryReadSource(trip.Source, out var source))
                { approach = new WorkplaceApproach(station, 1, source.Approach.Origin, source.Approach.Shape); return true; }
                if (trip.FireStation == station && fires.TryRead(trip.Target, out var fire) && fire.Generation == trip.Generation)
                { approach = new WorkplaceApproach(station, trip.Generation, fire.Cell, Contact); return true; }
            }
            return false;
        }
        public bool IsCurrent(WorkplaceApproach approach) => TryReadApproach(approach.Id, out var current) &&
            current.Revision == approach.Revision && current.Origin == approach.Origin;

        bool IResidentStationWork.TryClaimStation(string actor, string kind, Func<string, bool> canReach)
        {
            if (definition == null || kind != ResidentWorkKinds.Firefighting || actor == null || canReach == null) return false;
            if (byActor.TryGetValue(actor, out var old)) return Current(old) && canReach(old.Station);
            FireView chosen = default; ActivitySupply stock = default; long best = long.MaxValue; int units = 0;
            string chosenItem = null;
            try
            {
                for (int itemIndex = 0; itemIndex < definition.AllowedItems.Count; itemIndex++)
                {
                    string item = definition.AllowedItems[itemIndex];
                    int capacity = Math.Min(definition.CarryUnits, supplies.FreeUnits(actor, item));
                    if (capacity < 1) continue;
                    for (int f = 0; f < fires.Count; f++)
                    {
                        var fire = fires.ReadAt(f);
                        if (!fire.Burning || targets.Contains(fire.Id)) continue;
                        string fireStation = FireAddress(fire.Id, fire.Generation);
                        var destination = new WorkplaceApproach(fireStation, fire.Generation, fire.Cell, Contact);
                        candidate = destination;
                        if (!canReach(fireStation)) continue;
                        for (int s = 0; s < supplies.SourceCount; s++)
                        {
                            var source = supplies.ReadSource(s);
                            int amount = Math.Min(capacity, supplies.AvailableAt(source.Id, item));
                            if (amount < 1) continue;
                            string address = SourceAddress(source.Id);
                            candidate = new WorkplaceApproach(address, 1, source.Approach.Origin, source.Approach.Shape);
                            if (!canReach(address)) continue;
                            if (!supplies.TryPlanPickup(actor, source.Approach, destination, best, out long score)) continue;
                            if (score >= best) continue;
                            best = score; chosen = fire; stock = source; units = amount; chosenItem = item;
                        }
                    }
                }
            }
            finally { candidate = null; }
            if (chosen.Id == null) return false;
            var trip = new Trip(this, actor, chosen, stock.Id, chosenItem, units);
            byActor.Add(actor, trip); targets.Add(chosen.Id);
            if (trip.Start(stock.Source)) return true;
            byActor.Remove(actor); targets.Remove(chosen.Id); return false;
        }
        void IResidentStationWork.ReleaseStationClaim(string actor) => Release(actor);
        private void Release(string actor)
        {
            if (!byActor.Remove(actor, out var trip)) return;
            targets.Remove(trip.Target); trip.Cancel();
        }
        void IResidentStationWork.ReportUnreachable(string actor, string station) => Release(actor);
        void IResidentStationWork.ReportPresence(string actor, string station, CellCoord? stand)
        {
            if (!byActor.TryGetValue(actor, out var trip) || trip.Station != station) return;
            trip.Present = stand.HasValue;
            if (!trip.Present || trip.Collected) return;
            if (!Current(trip) || !supplies.TryReadSource(trip.Source, out _)) { Release(actor); return; }
            if (!trip.Collect()) Release(actor);
        }
        public void Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            expired.Clear();
            foreach (var trip in byActor.Values)
                if (!Current(trip) || trip.Collected && trip.Present && !trip.Spray(seconds)) expired.Add(trip.Actor);
            foreach (var actor in expired) Release(actor);
        }
        public SavedFireDuty[] Capture()
        {
            var result = new SavedFireDuty[byActor.Count]; int index = 0;
            foreach (var t in byActor.Values) result[index++] = new SavedFireDuty { actor = t.Actor, target = t.Target, source = t.Source, item = t.Item,
                generation = t.Generation, remaining = t.Remaining, collected = t.Collected, burst = t.Burst };
            return result;
        }
        public void ValidateAssignments(SavedResident[] residents, Func<string, bool> hasOtherAssignment) =>
            SavedResident.ValidateStationAssignments(byActor.Keys, residents, ResidentWorkKinds.Firefighting, hasOtherAssignment);
        public void Restore(SavedFireDuty[] rows)
        {
            if (byActor.Count != 0) throw new InvalidOperationException("Fire duties restore into an empty provider.");
            try
            {
                foreach (var row in rows ?? throw new ArgumentException("Missing fire duties."))
                {
                    if (row == null || row.actor == null || row.source == null || definition == null || !definition.Allows(row.item) || row.remaining < 1 ||
                        row.remaining > definition.CarryUnits || !double.IsFinite(row.burst) || row.burst < 0 || row.burst > definition.BurstSeconds ||
                        byActor.ContainsKey(row.actor) || targets.Contains(row.target) ||
                        !fires.TryRead(row.target, out var fire) || !fire.Burning || fire.Generation != row.generation ||
                        (!row.collected && !supplies.TryReadSource(row.source, out _)) ||
                        row.collected && supplies.CarriedUnits(row.actor, row.item) < row.remaining)
                        throw new ArgumentException("Invalid firefighting duty: " + row?.actor);
                    var trip = new Trip(this, row.actor, fire, row.source, row.item, row.remaining) { Burst = row.burst, Collected = row.collected };
                    byActor.Add(row.actor, trip); targets.Add(row.target);
                    IHaulSource<CarrierPickup> source = null;
                    if (!row.collected)
                    {
                        supplies.TryReadSource(row.source, out var supply);
                        source = new Source(this, supply.Source);
                    }
                    if (!trip.Booking.TryRestore(source, trip.Owner, new HaulLine(trip, trip.Item, row.remaining), null))
                        throw new ArgumentException("Fire supplies could not restore: " + row.actor);
                }
            }
            catch
            {
                foreach (var trip in byActor.Values) trip.Cancel();
                byActor.Clear(); targets.Clear(); throw;
            }
        }
        private static string FireAddress(string target, long generation) => "firework:" + target.Length + ":" + target + ":" + generation;
        private static string SourceAddress(string source) => "firesupply:" + source;

        private readonly struct CarrierPickup : IHaulPickup<string>
        {
            private readonly PickupReservation pickup;
            private readonly IActivitySupplies supplies;
            internal CarrierPickup(PickupReservation pickup, IActivitySupplies supplies) { this.pickup = pickup; this.supplies = supplies; }
            public bool IsUsable => pickup.IsUsable;
            public bool TryExtend(string item, int units) => false;
            public bool Collect(string actor, double factor) => supplies.Collect(actor, pickup);
            public void Release()
            {
                if (pickup.StockClaim.State != StockReservationState.Closed && !pickup.StockClaim.Release())
                    throw new InvalidOperationException("Could not release firefighting pickup.");
            }
        }
        private sealed class Source : IHaulSource<CarrierPickup>
        {
            private readonly FirefightingWork work;
            private readonly IHaulSource<PickupReservation> source;
            internal Source(FirefightingWork work, IHaulSource<PickupReservation> source) { this.work = work; this.source = source; }
            public bool TryReserve(string actor, string item, int units, out CarrierPickup ticket, StockUse use)
            {
                bool reserved = source.TryReserve(actor, item, units, out var pickup, use);
                ticket = new CarrierPickup(pickup, work.supplies); return reserved;
            }
        }
        private sealed class Trip : IHaulDestination
        {
            private readonly FirefightingWork work;
            private readonly Func<bool> suppress;
            internal readonly string Actor, Target, Source, SourceStation, FireStation, Owner, Item;
            internal readonly long Generation;
            internal readonly HaulBooking<CarrierPickup, string> Booking = new();
            internal int Remaining;
            internal bool Collected, Present;
            internal double Burst;
            private bool held;
            internal string Station => Collected ? FireStation : SourceStation;
            string IHaulDestination.Id => Target;
            internal Trip(FirefightingWork work, string actor, FireView fire, string source, string item, int units)
            {
                this.work = work; Actor = actor; Target = fire.Id; Generation = fire.Generation; Source = source; Item = item; Remaining = units;
                Owner = "fire-cargo:" + actor; SourceStation = SourceAddress(source); FireStation = FireAddress(Target, Generation);
                suppress = () => work.response.TrySuppress(Target, Generation, 1);
            }
            bool IHaulDestination.TryReserve(string item, int units, bool restoring)
            { if (held || item != Item || units != Remaining) return false; held = true; return true; }
            void IHaulDestination.Release(string item, int units) => held = false;
            internal bool Start(IHaulSource<PickupReservation> source) => Booking.TryStart(new Source(work, source), Owner, new HaulLine(this, Item, Remaining));
            internal bool Collect()
            {
                if (!Booking.TryCollect(Actor, 1)) return false;
                Collected = true; Present = false; return true;
            }
            internal bool Spray(double elapsed)
            {
                if (Remaining < 1) return false;
                Burst += elapsed;
                while (Burst >= work.definition.BurstSeconds && Remaining > 0)
                {
                    if (!work.supplies.TryReserveCarried(Actor, Owner, Item, 1, out var dose)) return false;
                    if (!dose.TryConsumeIf(suppress))
                    {
                        if (dose.State == StockReservationState.Held && !dose.Release()) throw new InvalidOperationException("Could not release unused fire dose.");
                        return false;
                    }
                    Remaining--; Burst -= work.definition.BurstSeconds;
                    if (!work.Current(this)) { work.completed?.Invoke(Actor, Target); return false; }
                }
                return Remaining > 0;
            }
            internal void Cancel() => Booking.Cancel();
        }
    }
}
