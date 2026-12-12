using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Trade
{
    public readonly struct FieldTradeView
    {
        public string Operation { get; }
        public string Caravan { get; }
        public string Label { get; }
        public IReadOnlyList<string> Members { get; }
        public bool Ended { get; }
        internal FieldTradeView(string operation, string caravan, string label, IReadOnlyList<string> members, bool ended)
        { Operation = operation; Caravan = caravan; Label = label; Members = members; Ended = ended; }
    }
    internal sealed class FieldTrade
    {
        internal readonly string Operation, Merchant, Partner;
        internal readonly IReadOnlyList<string> Members;
        internal bool Ended;
        internal FieldTrade(string operation, string merchant, string partner, IReadOnlyList<string> members)
        {
            Operation = operation; Merchant = merchant; Partner = partner;
            var copy = new string[members.Count]; for (int i = 0; i < copy.Length; i++) copy[i] = members[i]; Members = Array.AsReadOnly(copy);
        }
    }
    internal sealed class CapturedCaravanCargo
    {
        internal readonly string Party, Caravan;
        internal readonly CellCoord Arrival;
        internal readonly StockInventory Stock;
        internal CapturedCaravanCargo(string party, string caravan, CellCoord arrival, StockInventory stock)
        { Party = party; Caravan = caravan; Arrival = arrival; Stock = stock; }
    }
    public readonly struct CapturedCaravanCargoView
    {
        public string Id { get; }
        public string Caravan { get; }
        public InventorySnapshot Stock { get; }
        internal CapturedCaravanCargoView(CapturedCaravanCargo cargo) { Id = cargo.Party; Caravan = cargo.Caravan; Stock = cargo.Stock.Snapshot; }
    }
    internal sealed partial class CaravanVisit
    {
        private StockInventory cargo;
        private FieldTrade fieldTrade;
        private Func<string, ITravelPack> travelPack;
        private readonly Dictionary<string, CapturedCaravanCargo> capturedCargo = new(StringComparer.Ordinal);
        internal bool OwnsCapturedCargo(string id) => id != null && capturedCargo.ContainsKey(id);
        internal IEnumerable<string> CapturedParties => capturedCargo.Keys;
        public event Action<string, string, int, bool> FieldGoodsTransferred;
        internal void ConfigureTravelPacks(Func<string, ITravelPack> readPack) => travelPack = readPack ?? throw new ArgumentNullException(nameof(readPack));
        private int CargoCapacity()
        {
            int count = 0; foreach (var offer in terms) count = checked(count + offer.Units); return count;
        }
        private void PrepareCargo()
        {
            cargo = new StockInventory(CargoCapacity());
            BindCargoStorage(cargo, null);
            foreach (var offer in terms)
                if (offer.Direction == TradeDirection.Buy && !cargo.TryAdd(offer.Item, offer.Units)) throw new InvalidOperationException("Cannot load caravan offer.");
        }
        private void BindCargoStorage(StockInventory stock, SavedStockLot[] food) =>
            bindStorage?.Invoke(stock, () => CargoPosition(stock), food);
        private CellCoord? CargoPosition(StockInventory stock)
        {
            if (ReferenceEquals(stock, cargo)) return ActiveId != null ? entrance : null;
            foreach (var row in capturedCargo.Values) if (ReferenceEquals(row.Stock, stock)) return row.Arrival;
            throw new InvalidOperationException("Cargo has lost its travelling or captured owner.");
        }
        internal bool TryBeginFieldTrade(string operation, string merchant, string partner, out string reason)
        {
            if (fieldTrade != null || ActiveId != null || journeyParty != merchant || travelPack == null ||
                !travel.HoldsEncounter(merchant, partner, operation) || !travel.TryRead(partner, out var group) || !group.Definition.PlayerControlled)
            { reason = "같은 조우에서 만난 원정대와 이동 상단만 거래할 수 있습니다."; return false; }
            foreach (var member in group.Members)
                if (travelPack(member) == null) { reason = "거래할 원정대의 실제 가방을 확인할 수 없습니다: " + member; return false; }
            fieldTrade = new FieldTrade(operation, merchant, partner, group.Members); reason = null; return true;
        }
        public bool TryReadFieldTrade(out FieldTradeView view)
        {
            view = default; if (fieldTrade == null) return false;
            view = new FieldTradeView(fieldTrade.Operation, journeyCaravan, catalog[journeyCaravan].Label, fieldTrade.Members, fieldTrade.Ended); return true;
        }
        private bool TryFieldQuote(string operation, string member, string item, TradeDirection direction, int units,
            out Quote quote, out ITravelPack pack, out string reason)
        {
            quote = null; pack = null;
            if (!canEdit() || fieldTrade == null || fieldTrade.Operation != operation || fieldTrade.Ended ||
                !travel.HoldsEncounter(fieldTrade.Merchant, fieldTrade.Partner, operation))
            { reason = "진행 중인 평지 거래를 선택하세요."; return false; }
            bool found = false; foreach (var id in fieldTrade.Members) if (id == member) { found = true; break; }
            if (!found || (pack = travelPack(member)) == null) { reason = "이 원정대의 가방을 선택하세요."; return false; }
            if (units <= 0 || !quotes.TryGetValue((item, direction), out quote) || Available(item, direction) < units)
            { reason = "상단의 남은 거래 수량을 확인하세요."; return false; }
            reason = null; return true;
        }
        public bool TryBuyField(string operation, string member, string item, int units, out string reason)
        {
            if (!TryFieldQuote(operation, member, item, TradeDirection.Buy, units, out var quote, out var pack, out reason)) return false;
            long cost = (long)quote.Offer.UnitPrice * units;
            if (Balance < cost) { reason = "물품을 살 돈이 부족합니다."; return false; }
            if (!pack.TryReceive(cargo.Transfers, item, units)) { reason = "가방의 무게 한도 또는 상단의 실제 재고를 확인하세요."; return false; }
            quote.Available -= units; ledger.Debit(cost); FieldGoodsTransferred?.Invoke(member, item, units, true); return true;
        }
        public bool TrySellField(string operation, string member, string item, int units, out string reason)
        {
            if (!TryFieldQuote(operation, member, item, TradeDirection.Sell, units, out var quote, out var pack, out reason)) return false;
            long price = (long)quote.Offer.UnitPrice * units;
            if (price > SettlementHeadroom()) { reason = "추가 납품을 정산할 수 없습니다."; return false; }
            if (!pack.TryGiveTo(cargo.Transfers, item, units)) { reason = "가방에 예약되지 않은 물품이 부족합니다."; return false; }
            quote.Available -= units; ledger.Credit(price); FieldGoodsTransferred?.Invoke(member, item, units, false); return true;
        }
        public int FieldPackAvailable(string operation, string member, string item) =>
            fieldTrade?.Operation == operation && ContainsMember(member) ? travelPack(member)?.Available(item) ?? 0 : 0;
        public int FieldPackFreeUnits(string operation, string member, string item) =>
            fieldTrade?.Operation == operation && ContainsMember(member) ? travelPack(member)?.FreeUnits(item) ?? 0 : 0;
        private bool ContainsMember(string member) { foreach (var id in fieldTrade.Members) if (id == member) return true; return false; }
        public bool TryEndFieldTrade(string operation, out string reason)
        {
            if (!canEdit() || fieldTrade == null || fieldTrade.Operation != operation || fieldTrade.Ended)
            { reason = "종료할 평지 거래가 없습니다."; return false; }
            fieldTrade.Ended = true; reason = null; return true;
        }
        internal void AcknowledgeFieldTrade(string operation)
        {
            if (fieldTrade?.Operation != operation) return;
            if (!fieldTrade.Ended) throw new InvalidOperationException("Cannot acknowledge an open field trade.");
            fieldTrade = null;
        }
        internal void CapturedMemberAdmitted(string party, bool last, CellCoord arrival)
        {
            if (journeyParty != party || !last) return;
            if (ActiveId != null || fieldTrade != null || orders.Count != 0) throw new InvalidOperationException("Captured caravan still owns a live trade.");
            if (cargo.Total > 0) capturedCargo.Add(party, new CapturedCaravanCargo(party, journeyCaravan, arrival, cargo));
            else if (!cargo.TryRetire()) throw new InvalidOperationException("Empty captured cargo still owns reservations.");
            journeyParty = journeyCaravan = journeyProblem = null; returning = returnRequested = false;
            cargo = null; quotes.Clear(); terms = Array.Empty<CaravanOffer>();
        }
        public void CollectCapturedCargo(List<CapturedCaravanCargoView> rows)
        { foreach (var stock in capturedCargo.Values) if (stock.Stock.Total > 0) rows.Add(new CapturedCaravanCargoView(stock)); }
        public bool TryUnloadCapturedCargo(string id, string item, int units, out string reason)
        {
            if (!canEdit() || !capturedCargo.TryGetValue(id ?? "", out var stock) || units <= 0 || units > stock.Stock.Available(item) ||
                !canUnload(stock.Arrival, item, units))
            { reason = "포획한 화물을 실제 도착 입구에 내릴 수 없습니다."; return false; }
            if (!stock.Stock.TryReserve("captured-unload", item, units, out var claim))
            { reason = "포획 화물을 출고 예약할 수 없습니다."; return false; }
            if (!unload(stock.Arrival, item, units, claim))
            {
                if (!claim.Release()) throw new InvalidOperationException("Cannot release rejected captured cargo unload.");
                reason = "포획한 화물을 실제 도착 입구에 내릴 수 없습니다."; return false;
            }
            if (claim.State != StockReservationState.Closed) throw new InvalidOperationException("Captured cargo was acknowledged without physical transfer.");
            if (stock.Stock.Total == 0)
            {
                if (!stock.Stock.TryRetire()) throw new InvalidOperationException("Empty captured cargo still owns reservations.");
                capturedCargo.Remove(id);
            }
            reason = null; return true;
        }
        private void ValidateFieldTrade()
        {
            if (fieldTrade == null) return;
            if (fieldTrade.Merchant != journeyParty || !travel.HoldsEncounter(fieldTrade.Merchant, fieldTrade.Partner, fieldTrade.Operation) ||
                !travel.TryRead(fieldTrade.Partner, out var party) || !party.Definition.PlayerControlled || party.Members.Count != fieldTrade.Members.Count)
                throw new ArgumentException("Field trade has lost its held travellers.");
            for (int i = 0; i < party.Members.Count; i++)
                if (party.Members[i] != fieldTrade.Members[i] || travelPack?.Invoke(party.Members[i]) == null) throw new ArgumentException("Field trade pack is unavailable.");
        }
    }
}
