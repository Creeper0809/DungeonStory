using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Spatial;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Trade
{
    [Serializable]
    public sealed class CaravanVisitCheckpoint
    {
        public string id, definition, visitor;
        public int entranceX, entranceY;
        public CaravanCheckpoint.Price[] prices;
        public CaravanCheckpoint.Sale[] orders;
        public string journeyCaravan, journeyParty, journeyProblem;
        public bool returning, returnRequested;
        public CaravanCheckpoint.CargoRow[] cargo;
        public SavedStockLot[] food;
        public CaravanCheckpoint.CapturedCargo[] capturedCargo = Array.Empty<CaravanCheckpoint.CapturedCargo>();
        public string fieldOperation, fieldMerchant, fieldPartner;
        public string[] fieldMembers;
        public bool fieldEnded;
    }

    [Serializable]
    public sealed class CaravanCheckpoint
    {
        [Serializable] public sealed class Price
        {
            public string item;
            public TradeDirection direction;
            public int limit, unitPrice, available;
        }
        [Serializable] public sealed class Sale
        {
            public string shipment, source, item;
            public int outstanding;
        }
        [Serializable] public sealed class CargoRow { public string item; public int units; }
        [Serializable] public sealed class CapturedCargo
        {
            public string party, caravan;
            public int x, y, capacity;
            public CargoRow[] stock;
            public SavedStockLot[] food;
        }
        public long nextOrder, netTrade, nextVisit;
        public CaravanVisitCheckpoint[] visits;

        // Source compatibility for existing single-visit consumers; properties are not serialized.
        private CaravanVisitCheckpoint SingleVisit => visits is { Length: 1 } ? visits[0] :
            throw new InvalidOperationException("Select the saved caravan visit explicitly.");
        public Sale[] orders { get => SingleVisit.orders; set => SingleVisit.orders = value; }
        public CargoRow[] cargo { get => SingleVisit.cargo; set => SingleVisit.cargo = value; }
        public SavedStockLot[] food { get => SingleVisit.food; set => SingleVisit.food = value; }
    }

    internal sealed partial class CaravanVisit
    {
        internal CaravanVisitCheckpoint Capture()
        {
            bool routeReturning = returning || journeyParty != null && travel.TryRead(journeyParty, out var travelling) && travelling.Destination == travelling.Origin;
            var saved = new CaravanVisitCheckpoint { id = Id, definition = DefinitionId, visitor = ActiveId,
                entranceX = entrance.X, entranceY = entrance.Y,
                prices = new CaravanCheckpoint.Price[quotes.Count], orders = new CaravanCheckpoint.Sale[orders.Count],
                journeyCaravan = journeyCaravan, journeyParty = journeyParty, journeyProblem = journeyProblem,
                returning = routeReturning, returnRequested = returnRequested || routeReturning, cargo = CaptureStock(cargo), food = cargo?.CaptureLots() ?? Array.Empty<SavedStockLot>(),
                capturedCargo = new CaravanCheckpoint.CapturedCargo[capturedCargo.Count],
                fieldOperation = fieldTrade?.Operation, fieldMerchant = fieldTrade?.Merchant, fieldPartner = fieldTrade?.Partner, fieldEnded = fieldTrade?.Ended ?? false };
            if (fieldTrade != null) { saved.fieldMembers = new string[fieldTrade.Members.Count]; for (int i = 0; i < saved.fieldMembers.Length; i++) saved.fieldMembers[i] = fieldTrade.Members[i]; }
            int capturedIndex = 0;
            foreach (var stock in capturedCargo.Values) saved.capturedCargo[capturedIndex++] = new CaravanCheckpoint.CapturedCargo
            { party = stock.Party, caravan = stock.Caravan, x = stock.Arrival.X, y = stock.Arrival.Y, capacity = stock.Stock.Capacity, stock = CaptureStock(stock.Stock), food = stock.Stock.CaptureLots() };
            for (int i = 0; i < terms.Count; i++)
            {
                var offer = terms[i];
                saved.prices[i] = new CaravanCheckpoint.Price { item = offer.Item, direction = offer.Direction,
                    limit = offer.Units, unitPrice = offer.UnitPrice, available = quotes[(offer.Item, offer.Direction)].Available };
            }
            int index = 0;
            foreach (var pair in orders)
                saved.orders[index++] = new CaravanCheckpoint.Sale { shipment = pair.Key, source = pair.Value.Source,
                    item = pair.Value.Quote.Offer.Item, outstanding = pair.Value.OpenUnits };
            return saved;
        }

        // Called on an unpublished world after its physical inventory, carrier jobs and shop revenue are restored.
        internal void Restore(CaravanVisitCheckpoint saved, Predicate<CellCoord> contains, Predicate<string> registeredItem)
        {
            if (saved == null || saved.id != Id || saved.definition != DefinitionId || saved.prices == null || saved.orders == null)
                throw new ArgumentException("Invalid caravan balance or missing trade records.");
            // JsonUtility round-trips a missing string as empty. Both encode an absent visitor.
            string visitor = string.IsNullOrEmpty(saved.visitor) ? null : saved.visitor;
            string trip = string.IsNullOrEmpty(saved.journeyParty) ? null : saved.journeyParty;
            string caravan = string.IsNullOrEmpty(saved.journeyCaravan) ? null : saved.journeyCaravan;
            if ((trip == null) != (caravan == null) || trip == null && (saved.returning || saved.returnRequested) ||
                trip != null && (travel?.HasRoute(caravan) != true || caravan != DefinitionId ||
                    visitor != null && visitor != caravan || saved.returning && (visitor != null || !saved.returnRequested)))
                throw new ArgumentException("Invalid caravan journey binding.");
            if (visitor == null && (trip == null && saved.prices.Length != 0 || saved.orders.Length != 0))
                throw new ArgumentException("Outstanding terms without a visiting caravan.");
            var at = new CellCoord(saved.entranceX, saved.entranceY);
            if (visitor != null && (visitor != DefinitionId || !contains(at) ||
                underRaid() || saved.prices.Length == 0))
                throw new ArgumentException("Invalid saved caravan visit: " + saved.visitor);
            ActiveId = visitor;
            entrance = at;
            journeyParty = trip; journeyCaravan = caravan; journeyProblem = saved.journeyProblem;
            returning = saved.returning; returnRequested = saved.returnRequested;
            var offers = new CaravanOffer[saved.prices.Length];
            for (int i = 0; i < offers.Length; i++)
            {
                var row = saved.prices[i];
                if (row == null || string.IsNullOrEmpty(row.item) || !registeredItem(row.item) ||
                    row.available < 0 || row.available > row.limit) throw new ArgumentException("Invalid saved caravan quote.");
                var offer = new CaravanOffer(row.item, row.direction, row.limit, row.unitPrice);
                quotes.Add((offer.Item, offer.Direction), new Quote(offer, row.available));
                offers[i] = offer;
            }
            terms = Array.AsReadOnly(offers);
            long headroom = long.MaxValue - Balance;
            var claimed = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in saved.orders)
            {
                if (row == null || row.item == null || row.shipment == null ||
                    !row.shipment.StartsWith(ShipmentPrefix, StringComparison.Ordinal) ||
                    !long.TryParse(row.shipment.AsSpan(ShipmentPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out long number) ||
                    number <= 0 || number > ledger.NextOrder || !quotes.TryGetValue((row.item, TradeDirection.Sell), out var quote) ||
                    row.outstanding <= 0 || !shipments.TryRead(row.shipment, out var physical) ||
                    physical.SourceId != row.source || physical.Item != row.item || physical.Destination != entrance ||
                    physical.OpenUnits != row.outstanding)
                    throw new ArgumentException("Trade order does not match its shipment: " + row?.shipment);
                claimed.TryGetValue(row.item, out int previous);
                int total = checked(previous + row.outstanding);
                if (total > quote.Offer.Units - quote.Available) throw new ArgumentException("Trade quantity exceeds agreed volume.");
                claimed[row.item] = total;
                headroom = checked(headroom - (long)row.outstanding * quote.Offer.UnitPrice);
                if (headroom < 0) throw new ArgumentException("Trade settlement exceeds account capacity.");
                orders.Add(row.shipment, new Order(quote, row.source, row.outstanding));
                if (!shipments.BindRestoredSettlement(row.shipment, settleDelivery))
                    throw new ArgumentException("Trade settlement could not bind its shipment: " + row.shipment);
            }
            RestoreCargo(saved, contains, registeredItem);
        }
        private static CaravanCheckpoint.CargoRow[] CaptureStock(StockInventory stock)
        {
            if (stock == null) return Array.Empty<CaravanCheckpoint.CargoRow>();
            var view = stock.CaptureDurableStock(); var rows = new CaravanCheckpoint.CargoRow[view.Length];
            for (int i = 0; i < rows.Length; i++) { var row = view[i]; rows[i] = new CaravanCheckpoint.CargoRow { item = row.Item, units = row.Count }; }
            return rows;
        }
        private static StockInventory RestoreStock(int capacity, CaravanCheckpoint.CargoRow[] rows, Predicate<string> registeredItem, SavedStockLot[] food)
        {
            if (capacity < 0 || rows == null) throw new ArgumentException("Missing caravan physical cargo.");
            var contents = new InventoryStack[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row?.item == null || !registeredItem(row.item)) throw new ArgumentException("Invalid caravan physical cargo.");
                contents[i] = new InventoryStack(row.item, row.units);
            }
            return StockInventory.FromSavedStock(capacity, contents, acceptsItem: registeredItem, food: food);
        }
        private void RestoreCargo(CaravanVisitCheckpoint saved, Predicate<CellCoord> contains, Predicate<string> registeredItem)
        {
            bool ownsCargo = ActiveId != null || journeyParty != null;
            if (saved.capturedCargo == null || saved.capturedCargo.Length > 1 || ownsCargo && saved.capturedCargo.Length != 0)
                throw new ArgumentException("A visit cannot own live and already admitted cargo groups together.");
            var expected = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var offer in terms)
            {
                int agreed = quotes[(offer.Item, offer.Direction)].Available;
                int count = offer.Direction == TradeDirection.Buy ? agreed : offer.Units - agreed - Pending(offer.Item);
                expected.TryGetValue(offer.Item, out int previous); expected[offer.Item] = checked(previous + count);
            }
            if (saved.cargo == null) throw new ArgumentException("Missing physical caravan cargo.");
            cargo = ownsCargo ? RestoreStock(CargoCapacity(), saved.cargo, registeredItem, saved.food) : null;
            if (!ownsCargo && (saved.cargo.Length != 0 || saved.food is { Length: > 0 })) throw new ArgumentException("Cargo has no caravan owner.");
            foreach (var row in expected) if (cargo == null || cargo.Count(row.Key) != row.Value) throw new ArgumentException("Caravan cargo disagrees with completed trades.");
            if (cargo != null)
                for (int i = 0; i < cargo.Snapshot.StackCount; i++) if (!expected.ContainsKey(cargo.Snapshot.GetStack(i).Item)) throw new ArgumentException("Unexplained caravan cargo.");
            if (cargo != null) BindCargoStorage(cargo, saved.food);
            if (!string.IsNullOrEmpty(saved.fieldOperation))
            {
                if (saved.fieldMerchant != journeyParty || string.IsNullOrWhiteSpace(saved.fieldPartner) || saved.fieldMembers == null || saved.fieldMembers.Length == 0 ||
                    new HashSet<string>(saved.fieldMembers, StringComparer.Ordinal).Count != saved.fieldMembers.Length) throw new ArgumentException("Invalid field trade ownership.");
                fieldTrade = new FieldTrade(saved.fieldOperation, saved.fieldMerchant, saved.fieldPartner, saved.fieldMembers) { Ended = saved.fieldEnded };
            }
            else if (!string.IsNullOrEmpty(saved.fieldMerchant) || !string.IsNullOrEmpty(saved.fieldPartner) || saved.fieldEnded) throw new ArgumentException("Field trade has no operation.");
            foreach (var row in saved.capturedCargo ?? Array.Empty<CaravanCheckpoint.CapturedCargo>())
            {
                if (row?.party == null || row.caravan != DefinitionId || !contains(new CellCoord(row.x, row.y)) ||
                    !capturedCargo.TryAdd(row.party, new CapturedCaravanCargo(row.party, row.caravan, new CellCoord(row.x, row.y), RestoreStock(row.capacity, row.stock, registeredItem, row.food))))
                    throw new ArgumentException("Invalid captured caravan cargo.");
                if (capturedCargo[row.party].Stock.Total == 0) throw new ArgumentException("Empty admitted caravan cargo has no live owner.");
                BindCargoStorage(capturedCargo[row.party].Stock, row.food);
            }
        }
    }
}
