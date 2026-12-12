using System;
using System.Collections.Generic;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public readonly struct OutboundShipmentSnapshot
    {
        public string SourceId { get; }
        public string Item { get; }
        public CellCoord Destination { get; }
        public int OpenUnits { get; }
        internal OutboundShipmentSnapshot(OutboundShipment order)
        { SourceId = order.Source.Id; Item = order.Item; Destination = order.Destination; OpenUnits = order.Open; }
    }

    // The source owns all uncollected stock. Each loaded bag owns its own claim until handoff or cancellation.
    public sealed class OutboundShipments
    {
        private readonly ConstructionSystem system;
        private readonly Dictionary<string, OutboundShipment> orders = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ShipmentTrip> loaded = new(StringComparer.Ordinal);
        public int Count => orders.Count;
        public IEnumerable<string> OpenIds => orders.Keys;
        private Action<string, int> delivered;
        private Action<string, string, string, int> handedOver;
        private Delegate[] deliveredSubscribers = Array.Empty<Delegate>(), handedOverSubscribers = Array.Empty<Delegate>();
        public event Action<string, int> Delivered
        {
            add { delivered += value; deliveredSubscribers = delivered?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { delivered -= value; deliveredSubscribers = delivered?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }
        public event Action<string, string, string, int> HandedOver
        {
            add { handedOver += value; handedOverSubscribers = handedOver?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { handedOver -= value; handedOverSubscribers = handedOver?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }

        internal OutboundShipments(ConstructionSystem system) => this.system = system;
        public int OpenUnits(string id) => Find(id)?.Open ?? 0;
        public bool TryRead(string id, out OutboundShipmentSnapshot snapshot)
        {
            var order = Find(id);
            snapshot = order == null ? default : new OutboundShipmentSnapshot(order);
            return order != null;
        }
        internal OutboundShipment Find(string id) =>
            id != null && orders.TryGetValue(id, out var order) ? order : null;
        public bool TryOpen(string id, string sourceId, string item, int units, CellCoord destination) =>
            TryOpen(id, sourceId, item, units, units, destination, null);

        // A receiver accepts the existing reserved cargo. Quantity must never be recreated from the receipt amount.
        public bool TryOpen(string id, string sourceId, string item, int units, CellCoord destination,
            Func<string, int, StockReservation, bool> settlement) => TryOpen(id, sourceId, item, units, units, destination, settlement);

        public int AvailableToShip(string sourceId, string item) =>
            sourceId != null && system.TryGetSupply(sourceId, out var source) ? source.Available(item) : 0;

        public bool CanOpen(string id, string sourceId, string item, int units, CellCoord destination) =>
            ValidOrder(id, sourceId, item, units, units, destination, out var source) && source.Available(item) >= units;

        private bool ValidOrder(string id, string sourceId, string item, int open, int uncollected,
            CellCoord destination, out ConstructionSupply source)
        {
            source = null;
            return !string.IsNullOrWhiteSpace(id) && !orders.ContainsKey(id) && !string.IsNullOrWhiteSpace(item) &&
                open > 0 && uncollected >= 0 && uncollected <= open && system.Travel.Contains(destination) &&
                sourceId != null && system.TryGetSupply(sourceId, out source);
        }

        public bool CanBindRestoredSettlement(string id) => Find(id) is { Settlement: null };
        public bool BindRestoredSettlement(string id, Func<string, int, StockReservation, bool> settlement)
        {
            var order = Find(id);
            if (order == null || settlement == null || order.Settlement != null) return false;
            order.Settlement = settlement;
            order.SettlementRequired = true;
            return true;
        }

        private bool TryOpen(string id, string sourceId, string item, int open, int uncollected, CellCoord destination,
            Func<string, int, StockReservation, bool> settlement, bool settlementRequired = false, int? reservedAtSource = null)
        {
            if (!ValidOrder(id, sourceId, item, open, uncollected, destination, out var source)) return false;
            int secured = reservedAtSource ?? uncollected;
            if (secured < 0 || secured > uncollected) return false;
            PickupReservation claim = default;
            if (secured > 0 && !source.TryReserve("outbound/" + id, item, secured, out claim)) return false;
            orders.Add(id, new OutboundShipment(this, id, source, item, destination, open, uncollected, claim, settlement,
                settlementRequired || settlement != null, secured));
            system.MarkChanged();
            return true;
        }

        public bool Cancel(string id)
        {
            var order = Find(id);
            if (order == null) return false;
            orders.Remove(id);
            order.SourceClaim.Release();
            foreach (var worker in system.Workforce.Workers)
            {
                if (worker.DeliveryKind == OutboundShipment.Kind && worker.SiteId == id) worker.ResetJob();
                var trip = LoadedBy(worker.Id);
                if (trip?.Order == order) { trip.ReleaseCargo(); loaded.Remove(worker.Id); }
            }
            system.MarkChanged();
            return true;
        }

        internal bool UsesSource(string id)
        {
            foreach (var order in orders.Values) if (order.Source.Id == id) return true;
            return false;
        }
        internal ShipmentTrip LoadedBy(string carrier) =>
            loaded.TryGetValue(carrier, out var trip) ? trip : null;
        internal bool TryAssign(ConstructionWorker worker)
        {
            foreach (var order in orders.Values)
            {
                order.TrySecureStock();
                if (order.Free > 0 && worker.TryStartShipment(order)) return true;
            }
            return false;
        }

        // Spoilage cancels physical promises, not the client's unfulfilled agreement.
        private readonly List<ShipmentTrip> expiredLoads = new();
        internal void ReconcileExpired()
        {
            if (orders.Count == 0) return;
            foreach (var trip in loaded.Values) if (trip.Expired) expiredLoads.Add(trip);
            foreach (var trip in expiredLoads)
            {
                if (!system.Workforce.TryGet(trip.Carrier, out var worker))
                    throw new InvalidOperationException("Missing carrier for spoiled shipment: " + trip.Carrier);
                worker.ResetJob();
                trip.Order.Uncollected += trip.CargoUnits;
                trip.ReleaseCargo();
                loaded.Remove(trip.Carrier);
                system.MarkChanged();
            }
            expiredLoads.Clear();
            foreach (var order in orders.Values)
            {
                if (order.Secured == 0 || order.SourceClaim.IsUsable) continue;
                if (order.SourceClaim.StockClaim.State != StockReservationState.Expired)
                    throw new InvalidOperationException("Lost shipment source reservation: " + order.Id);
                foreach (var worker in system.Workforce.Workers)
                    if (worker.DeliveryKind == OutboundShipment.Kind && worker.SiteId == order.Id && LoadedBy(worker.Id) == null)
                        worker.ResetJob();
                if (order.Pending != 0) throw new InvalidOperationException("Unreleased shipment pickup: " + order.Id);
                order.SourceClaim.Release(); order.SourceClaim = default; order.Secured = 0;
                system.MarkChanged();
            }
        }

        internal void Track(ShipmentTrip trip) => loaded.Add(trip.Carrier, trip);
        internal void Complete(ShipmentTrip trip, int units)
        {
            var order = trip.Order;
            loaded.Remove(trip.Carrier);
            order.Open -= units;
            if (order.Open == 0) orders.Remove(order.Id);
            system.MarkChanged();
        }

        internal void PublishHandoff(ShipmentTrip trip, int units)
        {
            var first = deliveredSubscribers;
            var last = handedOverSubscribers;
            foreach (Action<string, int> observer in first)
                try { observer(trip.Id, units); }
                catch (Exception error) { Console.Error.WriteLine("Shipment notification failed: " + error); }
            foreach (Action<string, string, string, int> observer in last)
                try { observer(trip.Carrier, trip.Id, trip.Order.Item, units); }
                catch (Exception error) { Console.Error.WriteLine("Shipment notification failed: " + error); }
        }

        internal SavedOutboundShipment[] Capture()
        {
            ReconcileExpired();
            if (orders.Count == 0) return Array.Empty<SavedOutboundShipment>();
            var result = new SavedOutboundShipment[orders.Count];
            var slots = new Dictionary<OutboundShipment, int>(orders.Count);
            var counts = new int[orders.Count];
            int index = 0;
            foreach (var order in orders.Values)
            {
                slots.Add(order, index);
                result[index++] = new SavedOutboundShipment { id = order.Id, source = order.Source.Id, item = order.Item,
                    destination = new SavedCell(order.Destination), open = order.Open, unsecured = order.Uncollected - order.Secured,
                    settlementRequired = order.SettlementRequired };
            }
            foreach (var trip in loaded.Values) counts[slots[trip.Order]]++;
            for (int i = 0; i < result.Length; i++)
            {
                result[i].loads = counts[i] == 0 ? Array.Empty<SavedShipmentLoad>() : new SavedShipmentLoad[counts[i]];
                counts[i] = 0;
            }
            foreach (var trip in loaded.Values)
            {
                int slot = slots[trip.Order];
                result[slot].loads[counts[slot]++] = new SavedShipmentLoad { carrier = trip.Carrier, units = trip.CargoUnits };
            }
            return result;
        }

        internal void Restore(SavedOutboundShipment[] records)
        {
            if (records == null) throw new ArgumentException("Missing outbound shipments.");
            foreach (var row in records)
            {
                if (row?.loads == null) throw new ArgumentException("Invalid outbound shipment.");
                int uncollected = row.open;
                foreach (var load in row.loads)
                {
                    if (load == null || string.IsNullOrWhiteSpace(load.carrier) || load.units <= 0 || load.units > uncollected)
                        throw new ArgumentException("Invalid carried shipment quantity.");
                    uncollected -= load.units;
                }
                if (row.unsecured < 0 || row.unsecured > uncollected ||
                    !TryOpen(row.id, row.source, row.item, row.open, uncollected, row.destination.Coordinate, null, row.settlementRequired,
                        uncollected - row.unsecured))
                    throw new ArgumentException("Invalid outbound shipment or insufficient source stock: " + row.id);
                foreach (var load in row.loads)
                    Track(new ShipmentTrip(orders[row.id], load.carrier, load.units));
            }
        }
        internal void ValidateRestoredLoads()
        {
            foreach (var trip in loaded.Values)
                if (!trip.Bound) throw new ArgumentException("Missing shipment carrier: " + trip.Carrier);
        }
    }

    internal sealed class OutboundShipment
    {
        internal const string Kind = "outbound-shipment";
        internal readonly OutboundShipments Owner;
        internal readonly string Id, Item;
        internal readonly ConstructionSupply Source;
        internal readonly CellCoord Destination;
        internal PickupReservation SourceClaim;
        internal Func<string, int, StockReservation, bool> Settlement;
        internal bool SettlementRequired;
        internal int Open, Uncollected, Pending, Secured;
        internal int Free => Secured - Pending;
        internal OutboundShipment(OutboundShipments owner, string id, ConstructionSupply source, string item,
            CellCoord destination, int open, int uncollected, PickupReservation claim, Func<string, int, StockReservation, bool> settlement, bool settlementRequired, int secured)
        {
            Owner = owner; Id = id; Source = source; Item = item; Destination = destination;
            Open = open; Uncollected = uncollected; SourceClaim = claim; Settlement = settlement; SettlementRequired = settlementRequired; Secured = secured;
        }
        internal void TrySecureStock()
        {
            if (Secured != 0 || Pending != 0 || Uncollected == 0) return;
            int available = Math.Min(Uncollected, Source.Available(Item));
            if (available > 0 && Source.TryReserve("outbound/" + Id, Item, available, out var claim))
            { SourceClaim = claim; Secured = available; }
        }
    }

    internal sealed class ShipmentTrip : IWorkDeliveryDestination, IHaulSource<PickupReservation>
    {
        internal readonly OutboundShipment Order;
        internal readonly string Carrier;
        private int reserved;
        internal int CargoUnits { get; private set; }
        internal bool Bound { get; private set; }
        private StockReservation cargo;
        internal bool Expired => Bound && cargo.State == StockReservationState.Expired;
        public string Id => Order.Id;
        public string DeliveryKind => OutboundShipment.Kind;
        public WorkArea Area => Order.Destination;
        public bool IsResupply => false;
        public StockUse Use => StockUse.Usable;
        internal ShipmentTrip(OutboundShipment order, string carrier, int cargoUnits = 0)
        { Order = order; Carrier = carrier; CargoUnits = cargoUnits; }

        public bool TryReserve(string item, int units, bool restoring)
        {
            if (item != Order.Item || units <= 0 || reserved != 0) return false;
            if (CargoUnits > 0)
            {
                if (!Bound || units != CargoUnits) return false;
            }
            else
            {
                if (units > Order.Free) return false;
                Order.Pending += units;
            }
            reserved = units;
            return true;
        }
        public bool TryReserve(string carrier, string item, int units, out PickupReservation pickup, StockUse use = StockUse.Usable)
        {
            pickup = default;
            if (use != StockUse.Usable || carrier != Carrier || item != Order.Item || units <= 0 || units != reserved || CargoUnits != 0 || !Order.SourceClaim.IsUsable) return false;
            pickup = Order.SourceClaim.ForPortion(item, units);
            return true;
        }
        public int Receivable(string item, int units) => item == Order.Item ? Math.Min(units, reserved) : 0;
        internal bool BindCargo(StockInventory bag)
        {
            if (Bound || !bag.TryReserve("outbound/" + Id, Order.Item, CargoUnits, out cargo)) return false;
            Bound = true;
            return true;
        }
        internal void Collected(StockInventory bag)
        {
            CargoUnits = reserved;
            Order.Pending -= reserved;
            Order.Uncollected -= reserved;
            Order.Secured -= reserved;
            if (!BindCargo(bag)) throw new InvalidOperationException("Shipment pickup did not enter its carrier's bag.");
            Order.Owner.Track(this);
        }
        public void Release(string item, int units)
        {
            if (reserved == 0) return; // The final handoff already settled this booking.
            if (units != reserved || item != Order.Item) throw new InvalidOperationException("Invalid shipment booking.");
            if (CargoUnits == 0) Order.Pending -= reserved;
            reserved = 0;
        }
        internal void ReleaseCargo() { cargo.Release(); cargo = default; Bound = false; CargoUnits = 0; }
        public int DeliverReserved(StockInventory.TransferPort bag, string item, int units)
        {
            if (!Bound || item != Order.Item || units != CargoUnits || units != reserved || cargo.State != StockReservationState.Held) return 0;
            bool accepted = Order.Settlement != null ? Order.Settlement(Order.Id, units, cargo) : !Order.SettlementRequired && cargo.Consume();
            if (!accepted) return 0;
            if (cargo.State != StockReservationState.Closed)
                throw new InvalidOperationException("A shipment receiver acknowledged cargo without accepting its physical reservation.");
            cargo = default; Bound = false; CargoUnits = reserved = 0;
            Order.Owner.Complete(this, units);
            return units;
        }
        public void HandoffCompleted(string carrier, int units) => Order.Owner.PublishHandoff(this, units);
    }
}
