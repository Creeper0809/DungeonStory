using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Construction;
using DungeonStory.World.Spatial;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Trade
{
    internal sealed partial class CaravanVisit
    {
        private const string ShipmentPrefix = CaravanTradeLedger.ShipmentPrefix;
        private readonly OutboundShipments shipments;
        private readonly CaravanTradeLedger ledger;
        private readonly Func<bool> canEdit, underRaid;
        private readonly Predicate<CellCoord> canArrive;
        private readonly Func<CellCoord, string, int, bool> canUnload;
        private readonly Func<CellCoord, string, int, StockReservation, bool> unload;
        private readonly Func<string, int, StockReservation, bool> settleDelivery;
        private readonly Action<StockInventory, Func<CellCoord?>, SavedStockLot[]> bindStorage;
        private readonly IReadOnlyDictionary<string, CaravanDefinition> catalog;
        private readonly Dictionary<(string, TradeDirection), Quote> quotes = new();
        private readonly Dictionary<string, Order> orders = new(StringComparer.Ordinal);
        internal string Id { get; }
        internal string DefinitionId { get; }
        internal long Sequence { get; }
        private CellCoord entrance;

        private sealed class Quote
        {
            internal readonly CaravanOffer Offer;
            internal int Available;
            internal Quote(CaravanOffer offer, int available) { Offer = offer; Available = available; }
        }

        private sealed class Order
        {
            internal readonly Quote Quote;
            internal readonly string Source;
            internal int OpenUnits;
            internal Order(Quote quote, string source, int units) { Quote = quote; Source = source; OpenUnits = units; }
        }

        public string ActiveId { get; private set; }
        public CellCoord? Entrance => ActiveId != null ? entrance : null;
        public long Balance => ledger.Balance;
        public IReadOnlyList<CaravanOffer> VisitingOffers => ActiveId != null || fieldTrade != null ? terms : Array.Empty<CaravanOffer>();

        internal CaravanVisit(string id, string definition, long sequence, IReadOnlyDictionary<string, CaravanDefinition> catalog,
            CaravanTradeLedger ledger, OutboundShipments shipments, Func<bool> canEdit,
            Func<bool> underRaid, Predicate<CellCoord> canArrive, Func<CellCoord, string, int, bool> canUnload,
            Func<CellCoord, string, int, StockReservation, bool> unload,
            Action<StockInventory, Func<CellCoord?>, SavedStockLot[]> bindStorage)
        {
            this.shipments = shipments;
            Id = id; DefinitionId = definition; Sequence = sequence; this.catalog = catalog; this.ledger = ledger;
            this.canEdit = canEdit;
            this.underRaid = underRaid;
            this.canArrive = canArrive;
            this.canUnload = canUnload ?? throw new ArgumentNullException(nameof(canUnload));
            this.unload = unload;
            this.bindStorage = bindStorage;
            settleDelivery = SettleDelivery;
        }

        internal bool Finished => ActiveId == null && journeyParty == null && fieldTrade == null && capturedCargo.Count == 0 && orders.Count == 0;
        internal bool HasMission => ActiveId != null || journeyParty != null;
        internal long OutstandingSettlement
        {
            get
            {
                long total = 0;
                foreach (var order in orders.Values) total = checked(total + (long)order.OpenUnits * order.Quote.Offer.UnitPrice);
                return total;
            }
        }
        internal CaravanVisitView ReadVisit()
        {
            bool travelling = TryReadJourney(out var journey);
            return new CaravanVisitView(Id, Sequence, DefinitionId, catalog[DefinitionId].Label, entrance, ActiveId != null, travelling, journey, VisitingOffers);
        }
        internal IEnumerable<string> OpenOrders => orders.Keys;

        public bool TryRequestVisit(string id, CellCoord cell, out string reason)
        {
            if (!canEdit() || underRaid()) reason = "지금은 상단을 맞을 수 없습니다.";
            else if (ActiveId != null || journeyParty != null) reason = "이미 방문하거나 이동 중인 상단이 있습니다.";
            else if (id != DefinitionId || !catalog.TryGetValue(id, out var visitor)) reason = "등록되지 않은 상단입니다.";
            else if (!canArrive(cell)) reason = "상단이 설 수 있는 입구를 선택하세요.";
            else
            {
                if (travel?.HasRoute(id) == true) return TryBeginJourney(id, cell, out reason);
                entrance = cell;
                ActiveId = id;
                PrepareTerms(visitor);
                reason = null;
                return true;
            }
            return false;
        }

        public int Available(string item, TradeDirection direction) =>
            quotes.TryGetValue((item, direction), out var quote) ? direction == TradeDirection.Buy
                ? Math.Min(quote.Available, cargo?.Available(item) ?? 0) : quote.Available : 0;

        public int Pending(string item)
        {
            int pending = 0;
            foreach (var order in orders.Values)
                if (order.Quote.Offer.Item == item) pending += order.OpenUnits;
            return pending;
        }

        private bool TryQuote(string item, TradeDirection direction, int units, out Quote quote, out string reason)
        {
            quote = null;
            if (!canEdit() || underRaid() || ActiveId == null) reason = "현재 거래할 수 있는 상단이 없습니다.";
            else if (!quotes.TryGetValue((item, direction), out quote)) reason = "이 상단이 거래하는 품목을 선택하세요.";
            else if (units <= 0 || units > Available(item, direction)) reason = "상단의 남은 거래 수량을 확인하세요.";
            else { reason = null; return true; }
            return false;
        }

        private bool CheckBuy(string item, int units, out Quote quote, out string reason)
        {
            if (!TryQuote(item, TradeDirection.Buy, units, out quote, out reason)) return false;
            long price = (long)quote.Offer.UnitPrice * units;
            if (Balance < price) { reason = "물품을 살 돈이 부족합니다."; return false; }
            if (cargo == null || cargo.Available(item) < units) { reason = "상단의 실제 재고가 부족합니다."; return false; }
            if (!canUnload(entrance, item, units)) { reason = "입구에 물품을 내릴 수 없습니다."; return false; }
            return true;
        }

        public bool TryBuy(string item, int units, out string reason)
        {
            if (!CheckBuy(item, units, out var quote, out reason)) return false;
            if (!cargo.TryReserve("caravan-unload", item, units, out var claim))
            { reason = "상단의 물품을 출고 예약할 수 없습니다."; return false; }
            long price = (long)quote.Offer.UnitPrice * units;
            quote.Available -= units;
            ledger.Debit(price);
            bool accepted = false;
            try
            {
                accepted = unload(entrance, item, units, claim);
                if (accepted && claim.State != StockReservationState.Closed)
                    throw new InvalidOperationException("A caravan unload must accept its physical stock.");
            }
            finally
            {
                if (!accepted)
                {
                    quote.Available += units; ledger.Credit(price);
                    if (!claim.Release()) throw new InvalidOperationException("Cannot release rejected caravan unload.");
                }
            }
            if (!accepted) reason = "입구에 물품을 내릴 수 없습니다.";
            return accepted;
        }

        // Information is a service purchased from the active caravan, settled in the same account as goods.
        internal bool TryPayForInformation(int price, out string reason)
        {
            // Only CaravanTrading's information settlement capability reaches this command.
            // An assigned resident completes the service inside the owning world tick.
            if (underRaid() || ActiveId == null) reason = "현재 이 상단에게 정보를 살 수 없습니다.";
            else if (price < 0 || Balance < price) reason = "정보를 살 돈이 부족합니다.";
            else { ledger.Debit(price); reason = null; return true; }
            return false;
        }

        private long SettlementHeadroom() => ledger.SettlementHeadroom;

        private string NextShipmentId() => ShipmentPrefix + (ledger.NextOrder + 1).ToString(CultureInfo.InvariantCulture);

        private bool CheckSell(string item, int units, string sourceId, out Quote quote, out string reason)
        {
            if (!TryQuote(item, TradeDirection.Sell, units, out quote, out reason)) return false;
            long headroom = SettlementHeadroom();
            if (ledger.NextOrder == long.MaxValue || headroom < (long)units * quote.Offer.UnitPrice)
            { reason = "추가 납품을 정산할 수 없습니다."; return false; }
            if (!shipments.CanOpen(NextShipmentId(), sourceId, item, units, entrance))
            { reason = "해당 창고에서 납품 수량을 예약할 수 없습니다."; return false; }
            return true;
        }

        public CaravanOrderQuote ReadOrderQuote(string item, TradeDirection direction, string sourceId, int units)
        {
            bool accepted;
            string reason;
            if (direction == TradeDirection.Buy) accepted = CheckBuy(item, units, out _, out reason);
            else if (direction == TradeDirection.Sell) accepted = CheckSell(item, units, sourceId, out _, out reason);
            else return new CaravanOrderQuote(0, false, "거래 방향을 선택하세요.");
            int maximum = 0;
            if (TryQuote(item, direction, 1, out var quote, out _))
            {
                if (direction == TradeDirection.Sell)
                {
                    if (ledger.NextOrder < long.MaxValue)
                        maximum = (int)Math.Min(Math.Min(quote.Available, shipments.AvailableToShip(sourceId, item)),
                            SettlementHeadroom() / quote.Offer.UnitPrice);
                }
                else
                {
                    int upper = (int)Math.Min(Available(item, direction), Balance / quote.Offer.UnitPrice);
                    // Ground capacity is monotone in quantity. Find the largest unloadable order.
                    while (maximum < upper)
                    {
                        int middle = maximum + (int)(((long)upper - maximum + 1) / 2);
                        if (canUnload(entrance, item, middle)) maximum = middle;
                        else upper = middle - 1;
                    }
                }
            }
            return new CaravanOrderQuote(maximum, accepted, reason);
        }

        public bool TrySell(string item, int units, string sourceId, out string reason)
        {
            if (!CheckSell(item, units, sourceId, out var quote, out reason)) return false;
            string id = NextShipmentId();
            if (!shipments.TryOpen(id, sourceId, item, units, entrance, settleDelivery))
            { reason = "해당 창고에서 납품 수량을 예약할 수 없습니다."; return false; }
            ledger.RecordOrder();
            quote.Available -= units;
            orders.Add(id, new Order(quote, sourceId, units));
            return true;
        }

        private bool SettleDelivery(string id, int units, StockReservation goods)
        {
            if (!orders.TryGetValue(id, out var order)) return false;
            long payment = (long)units * order.Quote.Offer.UnitPrice;
            if (units <= 0 || units > order.OpenUnits || payment > long.MaxValue - Balance) return false;
            return cargo != null && goods.CollectIf(cargo, (market: this, id, order, units, payment),
                static c => c.market.CommitDelivery(c.id, c.order, c.units, c.payment));
        }

        private bool CommitDelivery(string id, Order order, int units, long payment)
        {
            if (!orders.TryGetValue(id, out var current) || current != order || units <= 0 || units > order.OpenUnits ||
                payment > long.MaxValue - Balance) return false;
            ledger.Credit(payment);
            order.OpenUnits -= units;
            if (order.OpenUnits == 0) orders.Remove(id);
            return true;
        }

        public bool TryDepart(out string reason)
        {
            if (!canEdit() || ActiveId == null && journeyParty == null) { reason = "철수할 수 있는 상단이 없습니다."; return false; }
            if (journeyParty != null && travel.TryRead(journeyParty, out var party) && party.IsCaptive)
            { reason = "포로로 붙잡힌 상단에 철수를 지시할 수 없습니다."; return false; }
            if (fieldTrade != null) { reason = "현장 거래를 마친 뒤 상단이 출발할 수 있습니다."; return false; }
            Evacuate();
            reason = null;
            return true;
        }

        internal void EndVisit()
        {
            if (ActiveId == null) return;
            foreach (var pair in orders)
                if (!shipments.TryRead(pair.Key, out var shipment) || shipment.OpenUnits != pair.Value.OpenUnits)
                    throw new InvalidOperationException("Outstanding shipment disagrees with trade order: " + pair.Key);
            foreach (var row in orders)
            {
                if (!shipments.Cancel(row.Key)) throw new InvalidOperationException("Could not release trade shipment: " + row.Key);
                row.Value.Quote.Available = checked(row.Value.Quote.Available + row.Value.OpenUnits);
            }
            orders.Clear();
            ActiveId = null;
            if (journeyParty != null) returnRequested = true;
            else { quotes.Clear(); terms = Array.Empty<CaravanOffer>(); RetireCargo(); }
        }

        private void RetireCargo()
        {
            if (cargo != null && !cargo.TryRetire()) throw new InvalidOperationException("Departing caravan still owns cargo reservations.");
            cargo = null;
        }
    }
}
