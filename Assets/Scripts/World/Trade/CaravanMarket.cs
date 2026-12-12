using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Construction;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Trade
{
    public readonly struct CaravanVisitView
    {
        public string Id { get; }
        public long Number { get; }
        public string CaravanId { get; }
        public string Label { get; }
        public CellCoord Entrance { get; }
        public bool IsVisiting { get; }
        public bool HasJourney { get; }
        public CaravanJourneyView Journey { get; }
        public IReadOnlyList<CaravanOffer> Offers { get; }
        internal CaravanVisitView(string id, long number, string caravan, string label, CellCoord entrance, bool visiting,
            bool hasJourney, CaravanJourneyView journey, IReadOnlyList<CaravanOffer> offers)
        { Id = id; Number = number; CaravanId = caravan; Label = label; Entrance = entrance; IsVisiting = visiting; HasJourney = hasJourney; Journey = journey; Offers = offers; }
    }

    // The market owns the shared account and visit directory. Each visit owns its physical cargo and agreements.
    public sealed class CaravanMarket
    {
        private const string VisitPrefix = "caravan-visit-", ShipmentPrefix = CaravanTradeLedger.ShipmentPrefix;
        private readonly OutboundShipments shipments;
        private readonly Func<bool> canEdit, underRaid;
        private readonly Predicate<CellCoord> canArrive;
        private readonly Func<CellCoord, string, int, bool> canUnload;
        private readonly Func<CellCoord, string, int, StockReservation, bool> unload;
        private readonly Action<StockInventory, Func<CellCoord?>, SavedStockLot[]> bindStorage;
        private readonly Dictionary<string, CaravanDefinition> catalog = new(StringComparer.Ordinal);
        private readonly List<CaravanVisit> visits = new();
        private readonly Dictionary<string, CaravanVisit> byId = new(StringComparer.Ordinal);
        private readonly CaravanTradeLedger ledger;
        private ICaravanTravel travel;
        private Func<string, ITravelPack> travelPack;
        private bool configured;
        public long VisitRevision { get; private set; }
        public int VisitingCount { get { int count = 0; for (int i = 0; i < visits.Count; i++) if (visits[i].ActiveId != null) count++; return count; } }
        public event Action<string, string, int, bool> FieldGoodsTransferred;
        public IReadOnlyList<CaravanDefinition> Definitions { get; private set; } = Array.Empty<CaravanDefinition>();
        public long Balance => ledger.Balance;

        internal CaravanMarket(OutboundShipments shipments, Func<long> shopRevenue, Func<bool> canEdit,
            Func<bool> underRaid, Predicate<CellCoord> canArrive, Func<CellCoord, string, int, bool> canUnload,
            Func<CellCoord, string, int, StockReservation, bool> unload,
            Action<StockInventory, Func<CellCoord?>, SavedStockLot[]> bindStorage)
        {
            this.shipments = shipments; this.canEdit = canEdit; this.underRaid = underRaid;
            this.canArrive = canArrive; this.canUnload = canUnload; this.unload = unload; this.bindStorage = bindStorage;
            ledger = new CaravanTradeLedger(shopRevenue, OutstandingSettlement);
        }
        private long OutstandingSettlement()
        {
            long total = 0;
            for (int i = 0; i < visits.Count; i++) total = checked(total + visits[i].OutstandingSettlement);
            return total;
        }
        internal void Configure(IReadOnlyList<CaravanDefinition> definitions)
        {
            if (configured) throw new InvalidOperationException("Caravans already configured.");
            var copy = new CaravanDefinition[definitions.Count];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            {
                var definition = definitions[i];
                if (definition == null || !ids.Add(definition.Id)) throw new ArgumentException("Missing or duplicate caravan.");
                int capacity = 0;
                foreach (var offer in definition.Offers) capacity = checked(capacity + offer.Units);
                copy[i] = definition;
            }
            foreach (var definition in copy) catalog.Add(definition.Id, definition);
            Definitions = Array.AsReadOnly(copy); configured = true;
        }
        internal void ConfigureTravel(ICaravanTravel port)
        {
            if (visits.Count != 0) throw new InvalidOperationException("A caravan is already active.");
            travel = port ?? throw new ArgumentNullException(nameof(port));
        }
        internal void ConfigureTravelPacks(Func<string, ITravelPack> readPack)
        {
            if (visits.Count != 0) throw new InvalidOperationException("A caravan is already active.");
            travelPack = readPack ?? throw new ArgumentNullException(nameof(readPack));
        }
        private CaravanVisit CreateVisit(string id, string definition, long sequence)
        {
            var visit = new CaravanVisit(id, definition, sequence, catalog, ledger, shipments, canEdit, underRaid,
                canArrive, canUnload, unload, bindStorage);
            if (travel != null) visit.ConfigureTravel(travel);
            if (travelPack != null) visit.ConfigureTravelPacks(travelPack);
            visit.FieldGoodsTransferred += ReportFieldGoods;
            return visit;
        }
        private void ReportFieldGoods(string member, string item, int units, bool buying) => FieldGoodsTransferred?.Invoke(member, item, units, buying);
        private void Add(CaravanVisit visit) { byId.Add(visit.Id, visit); visits.Add(visit); VisitRevision++; }
        private void RemoveFinished()
        {
            for (int i = visits.Count - 1; i >= 0; i--)
            {
                var visit = visits[i];
                if (!visit.Finished) continue;
                visit.FieldGoodsTransferred -= ReportFieldGoods;
                byId.Remove(visit.Id); visits.RemoveAt(i); VisitRevision++;
            }
        }
        public bool TryRequestVisit(string definition, CellCoord cell, out string visitId, out string reason)
        {
            visitId = null;
            if (definition == null || !catalog.ContainsKey(definition)) { reason = "등록되지 않은 상단입니다."; return false; }
            if (ledger.NextVisit == long.MaxValue) { reason = "상단 방문 식별자를 더 만들 수 없습니다."; return false; }
            long sequence = ledger.NextVisit + 1;
            string id = VisitPrefix + sequence.ToString(CultureInfo.InvariantCulture);
            var visit = CreateVisit(id, definition, sequence);
            if (!visit.TryRequestVisit(definition, cell, out reason)) return false;
            ledger.RecordVisit(); Add(visit); visitId = id; return true;
        }
        public bool TryRequestVisit(string definition, CellCoord cell, out string reason) => TryRequestVisit(definition, cell, out _, out reason);
        public void CollectVisits(List<CaravanVisitView> rows)
        { if (rows == null) throw new ArgumentNullException(nameof(rows)); for (int i = 0; i < visits.Count; i++) rows.Add(visits[i].ReadVisit()); }
        public bool TryReadVisit(string id, out CaravanVisitView view)
        {
            view = default;
            if (!byId.TryGetValue(id ?? "", out var visit)) return false;
            view = visit.ReadVisit(); return true;
        }
        public bool HasVisitingDefinition(string definition)
        { if (string.IsNullOrEmpty(definition)) return false; for (int i = 0; i < visits.Count; i++) if (visits[i].ActiveId == definition) return true; return false; }
        private CaravanVisit UniqueVisit(bool visiting)
        {
            CaravanVisit found = null;
            for (int i = 0; i < visits.Count; i++)
            {
                if (visiting ? visits[i].ActiveId == null : !visits[i].HasMission) continue;
                if (found != null) return null;
                found = visits[i];
            }
            return found;
        }
        private bool Find(string id, out CaravanVisit visit, out string reason)
        { if (byId.TryGetValue(id ?? "", out visit)) { reason = null; return true; } reason = "거래할 상단 방문을 선택하세요."; return false; }
        public string ActiveId => UniqueVisit(true)?.ActiveId;
        public CellCoord? Entrance => UniqueVisit(true)?.Entrance;
        public IReadOnlyList<CaravanOffer> VisitingOffers => FieldVisit(null)?.VisitingOffers ?? UniqueVisit(true)?.VisitingOffers ?? Array.Empty<CaravanOffer>();
        public int Available(string visit, string item, TradeDirection direction) => byId.TryGetValue(visit ?? "", out var row) ? row.Available(item, direction) : 0;
        public int Available(string item, TradeDirection direction) => (FieldVisit(null) ?? UniqueVisit(true) ?? UniqueVisit(false))?.Available(item, direction) ?? 0;
        public int Pending(string visit, string item) => byId.TryGetValue(visit ?? "", out var row) ? row.Pending(item) : 0;
        public int Pending(string item) { int total = 0; for (int i = 0; i < visits.Count; i++) total = checked(total + visits[i].Pending(item)); return total; }
        public CaravanOrderQuote ReadOrderQuote(string visit, string item, TradeDirection direction, string source, int units) =>
            byId.TryGetValue(visit ?? "", out var row) ? row.ReadOrderQuote(item, direction, source, units) : new CaravanOrderQuote(0, false, "거래할 상단 방문을 선택하세요.");
        public CaravanOrderQuote ReadOrderQuote(string item, TradeDirection direction, string source, int units) =>
            UniqueVisit(true)?.ReadOrderQuote(item, direction, source, units) ?? new CaravanOrderQuote(0, false, "거래할 상단 방문을 선택하세요.");
        public bool TryBuy(string visit, string item, int units, out string reason) => Find(visit, out var row, out reason) && row.TryBuy(item, units, out reason);
        public bool TrySell(string visit, string item, int units, string source, out string reason) => Find(visit, out var row, out reason) && row.TrySell(item, units, source, out reason);
        public bool TryBuy(string item, int units, out string reason)
        { var visit = UniqueVisit(true); if (visit == null) { reason = "거래할 상단 방문을 선택하세요."; return false; } return visit.TryBuy(item, units, out reason); }
        public bool TrySell(string item, int units, string source, out string reason)
        { var visit = UniqueVisit(true); if (visit == null) { reason = "거래할 상단 방문을 선택하세요."; return false; } return visit.TrySell(item, units, source, out reason); }
        public bool TryDepart(string visit, out string reason)
        { if (!Find(visit, out var row, out reason) || !row.TryDepart(out reason)) return false; VisitRevision++; RemoveFinished(); return true; }
        public bool TryDepart(out string reason)
        { var visit = UniqueVisit(false); if (visit == null) { reason = "철수할 상단 방문을 선택하세요."; return false; } return TryDepart(visit.Id, out reason); }
        public bool TryReadJourney(out CaravanJourneyView view)
        { view = default; CaravanVisit found = null; for (int i = 0; i < visits.Count; i++) if (visits[i].TryReadJourney(out var row)) { if (found != null) return false; found = visits[i]; view = row; } return found != null; }
        internal bool OwnsParty(string id) { for (int i = 0; i < visits.Count; i++) if (visits[i].OwnsParty(id)) return true; return false; }
        internal void AdvanceJourney()
        {
            for (int i = 0; i < visits.Count; i++)
            {
                string before = visits[i].ActiveId; visits[i].AdvanceJourney();
                if (before != visits[i].ActiveId) VisitRevision++;
            }
            RemoveFinished();
        }
        internal void Evacuate()
        {
            for (int i = 0; i < visits.Count; i++)
            {
                string before = visits[i].ActiveId; visits[i].Evacuate();
                if (before != visits[i].ActiveId) VisitRevision++;
            }
            RemoveFinished();
        }
        internal bool TryPayForInformation(string source, int price, out string reason)
        {
            if (source != null && byId.TryGetValue(source, out var actual)) return actual.TryPayForInformation(price, out reason);
            CaravanVisit selected = null;
            for (int i = 0; i < visits.Count; i++)
                if (visits[i].ActiveId == source)
                {
                    if (selected != null) { reason = "정보를 살 상단 방문을 선택하세요."; return false; }
                    selected = visits[i];
                }
            if (selected != null) return selected.TryPayForInformation(price, out reason);
            reason = "현재 이 상단에게 정보를 살 수 없습니다."; return false;
        }
        private CaravanVisit FieldVisit(string operation)
        { for (int i = 0; i < visits.Count; i++) if (visits[i].TryReadFieldTrade(out var field) && (operation == null || field.Operation == operation)) return visits[i]; return null; }
        internal bool TryBeginFieldTrade(string operation, string merchant, string partner, out string reason)
        {
            // The existing encounter adapter has one active field-trade context; keep that contract frozen.
            if (FieldVisit(null) != null) { reason = "진행 중인 현장 거래를 먼저 마치세요."; return false; }
            for (int i = 0; i < visits.Count; i++) if (visits[i].OwnsParty(merchant)) return visits[i].TryBeginFieldTrade(operation, merchant, partner, out reason);
            reason = "해당 이동 상단을 찾을 수 없습니다."; return false;
        }
        public bool TryReadFieldTrade(out FieldTradeView view) { var visit = FieldVisit(null); if (visit != null) return visit.TryReadFieldTrade(out view); view = default; return false; }
        public bool TryBuyField(string operation, string member, string item, int units, out string reason)
        { var visit = FieldVisit(operation); if (visit != null) return visit.TryBuyField(operation, member, item, units, out reason); reason = "진행 중인 현장 거래가 없습니다."; return false; }
        public bool TrySellField(string operation, string member, string item, int units, out string reason)
        { var visit = FieldVisit(operation); if (visit != null) return visit.TrySellField(operation, member, item, units, out reason); reason = "진행 중인 현장 거래가 없습니다."; return false; }
        public int FieldPackAvailable(string operation, string member, string item) => FieldVisit(operation)?.FieldPackAvailable(operation, member, item) ?? 0;
        public int FieldPackFreeUnits(string operation, string member, string item) => FieldVisit(operation)?.FieldPackFreeUnits(operation, member, item) ?? 0;
        public bool TryEndFieldTrade(string operation, out string reason)
        { var visit = FieldVisit(operation); if (visit != null) return visit.TryEndFieldTrade(operation, out reason); reason = "종료할 현장 거래가 없습니다."; return false; }
        internal void AcknowledgeFieldTrade(string operation) { FieldVisit(operation)?.AcknowledgeFieldTrade(operation); RemoveFinished(); }
        internal void CapturedMemberAdmitted(string party, bool last, CellCoord arrival)
        { for (int i = 0; i < visits.Count; i++) if (visits[i].OwnsParty(party)) { visits[i].CapturedMemberAdmitted(party, last, arrival); break; } RemoveFinished(); }
        public void CollectCapturedCargo(List<CapturedCaravanCargoView> rows) { for (int i = 0; i < visits.Count; i++) visits[i].CollectCapturedCargo(rows); }
        public bool TryUnloadCapturedCargo(string id, string item, int units, out string reason)
        {
            for (int i = 0; i < visits.Count; i++) if (visits[i].OwnsCapturedCargo(id))
            { bool accepted = visits[i].TryUnloadCapturedCargo(id, item, units, out reason); RemoveFinished(); return accepted; }
            reason = "포획 화물을 찾을 수 없습니다."; return false;
        }
        internal void ValidateTravel()
        {
            var parties = new HashSet<string>(StringComparer.Ordinal);
            int fields = 0;
            for (int i = 0; i < visits.Count; i++)
            {
                var visit = visits[i]; visit.ValidateTravel();
                if (visit.TryReadJourney(out var journey) && !parties.Add(journey.Party.Id)) throw new ArgumentException("Caravan party has multiple visit owners.");
                foreach (var captured in visit.CapturedParties) if (!parties.Add(captured)) throw new ArgumentException("Caravan cargo has multiple party owners.");
                if (visit.TryReadFieldTrade(out _)) fields++;
            }
            if (fields > 1) throw new ArgumentException("Multiple field-trade contexts are unsupported by the encounter adapter.");
        }
        internal CaravanCheckpoint Capture()
        {
            var rows = new CaravanVisitCheckpoint[visits.Count];
            for (int i = 0; i < rows.Length; i++) rows[i] = visits[i].Capture();
            return new CaravanCheckpoint { nextOrder = ledger.NextOrder, netTrade = ledger.NetTrade, nextVisit = ledger.NextVisit, visits = rows };
        }
        internal void Restore(CaravanCheckpoint saved, Predicate<CellCoord> contains, Predicate<string> registeredItem)
        {
            if (visits.Count != 0 || saved?.visits == null) throw new ArgumentException("Missing caravan visit records or already populated market.");
            ledger.Restore(saved.netTrade, saved.nextOrder, saved.nextVisit);
            var orders = new HashSet<string>(StringComparer.Ordinal);
            var captured = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in saved.visits)
            {
                if (row?.id == null || row.definition == null || !catalog.ContainsKey(row.definition) ||
                    !row.id.StartsWith(VisitPrefix, StringComparison.Ordinal) ||
                    !long.TryParse(row.id.AsSpan(VisitPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out long number) ||
                    number <= 0 || number > ledger.NextVisit || row.id != VisitPrefix + number.ToString(CultureInfo.InvariantCulture) ||
                    byId.ContainsKey(row.id)) throw new ArgumentException("Invalid caravan visit identity.");
                var visit = CreateVisit(row.id, row.definition, number);
                visit.Restore(row, contains, registeredItem);
                foreach (var order in visit.OpenOrders) if (!orders.Add(order)) throw new ArgumentException("Shipment has multiple caravan visit owners.");
                foreach (var stock in row.capturedCargo ?? Array.Empty<CaravanCheckpoint.CapturedCargo>())
                    if (!captured.Add(stock.party)) throw new ArgumentException("Captured cargo has multiple visit owners.");
                if (visit.Finished) throw new ArgumentException("Completed caravan visit must not remain active.");
                Add(visit);
            }
            foreach (var id in shipments.OpenIds)
                if (id.StartsWith(ShipmentPrefix, StringComparison.Ordinal) && !orders.Contains(id)) throw new ArgumentException("Caravan shipment has no trade order: " + id);
            if (OutstandingSettlement() > long.MaxValue - Balance) throw new ArgumentException("Trade settlements exceed shared account capacity.");
        }
    }

    internal sealed class CaravanTradeLedger
    {
        internal const string ShipmentPrefix = "caravan-order-";
        private readonly Func<long> shopRevenue, outstanding;
        internal long NetTrade { get; private set; }
        internal long NextOrder { get; private set; }
        internal long NextVisit { get; private set; }
        internal long Balance => checked(shopRevenue() + NetTrade);
        internal long SettlementHeadroom => Math.Max(0, long.MaxValue - Balance - outstanding());
        internal CaravanTradeLedger(Func<long> shopRevenue, Func<long> outstanding)
        { this.shopRevenue = shopRevenue ?? throw new ArgumentNullException(nameof(shopRevenue)); this.outstanding = outstanding; }
        internal void Credit(long units) { if (units < 0) throw new ArgumentOutOfRangeException(nameof(units)); NetTrade = checked(NetTrade + units); }
        internal void Debit(long units) { if (units < 0 || units > Balance) throw new ArgumentOutOfRangeException(nameof(units)); NetTrade = checked(NetTrade - units); }
        internal void RecordOrder() => NextOrder = checked(NextOrder + 1);
        internal void RecordVisit() => NextVisit = checked(NextVisit + 1);
        internal void Restore(long netTrade, long nextOrder, long nextVisit)
        { if (nextOrder < 0 || nextVisit < 0 || checked(shopRevenue() + netTrade) < 0) throw new ArgumentException("Invalid shared caravan account."); NetTrade = netTrade; NextOrder = nextOrder; NextVisit = nextVisit; }
    }
}
