using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Expeditions
{
    public readonly struct ProvisionRequest
    {
        public string Source { get; }
        public string Item { get; }
        public int Units { get; }
        public ProvisionRequest(string source, string item, int units) { Source = source; Item = item; Units = units; }
    }

    // The home workforce owns source reservations and physical deliveries; this port never teleports stock.
    public interface IExpeditionProvisions
    {
        bool Accepts(string item);
        int Available(string source, string item);
        bool TryReadAllowance(string resident, out InventoryAllowance allowance);
        bool HasResident(string resident);
        ITravelPack Pack(string resident);
        bool Open(string id, ProvisionRequest request, CellCoord rally, Func<int, StockReservation, bool> receive);
        bool Bind(string id, Func<int, StockReservation, bool> receive);
        bool CanBind(string id);
        int OpenUnits(string id);
        bool Cancel(string id);
        bool CanDrop(CellCoord rally, string item, int units);
        bool Drop(CellCoord rally, string item, int units, StockReservation contents);
    }

    public sealed class OutfittingView
    {
        public string FortId { get; }
        public ExpeditionDestination Destination { get; }
        public ExpeditionMode Mode { get; }
        public CellCoord Rally { get; }
        public IReadOnlyList<string> Crew { get; }
        public IReadOnlyList<ProvisionRequest> Requests { get; }
        public InventorySnapshot Stock { get; }
        public bool Ready { get; }
        public string TransferSite { get; }
        internal OutfittingView(ExpeditionDestination destination, ExpeditionMode mode, CellCoord rally, string[] crew, ProvisionRequest[] requests, InventorySnapshot stock, bool ready, string transferSite)
        { Destination = destination; FortId = destination.FortId; Mode = mode; Rally = rally; Crew = Array.AsReadOnly((string[])crew.Clone()); Requests = Array.AsReadOnly((ProvisionRequest[])requests.Clone()); Stock = stock; Ready = ready; TransferSite = transferSite; }
    }

    // A physical rally stock exists only before departure; after loading the original resident bags own every unit.
    public interface IExpeditionOutfitting
    {
        bool IsPreparing { get; }
        OutfittingView View { get; }
        bool TryPrepare(string destination, IReadOnlyList<string> residents, ExpeditionMode purpose, IReadOnlyList<ProvisionRequest> supplies, CellCoord gatheringPoint, out string reason, string transferSite = null);
        bool TryPrepare(ExpeditionDestination destination, IReadOnlyList<string> residents, ExpeditionMode purpose, IReadOnlyList<ProvisionRequest> supplies, CellCoord gatheringPoint, out string reason, string transferSite = null);
        bool TryDepart(out string reason);
        bool TryCancel(out string reason);
    }
    public sealed partial class ExpeditionOutfitting : IExpeditionOutfitting
    {
        private readonly ExpeditionMap campaign;
        private readonly IExpeditionProvisions delivery;
        private readonly Func<bool> acceptsCommands;
        private readonly Action<StockInventory, string, CellCoord, SavedStockLot[]> bindStorage;
        private ExpeditionDestination? destination;
        private string transferSite;
        private ExpeditionMode mode;
        private CellCoord rally;
        private string[] crew = Array.Empty<string>(), orders = Array.Empty<string>();
        private ProvisionRequest[] requests = Array.Empty<ProvisionRequest>();
        private StockInventory stock;
        private long sequence;
        public bool IsPreparing => destination.HasValue;
        public OutfittingView View => !IsPreparing ? null : new(destination.Value, mode, rally, crew, requests, stock.Snapshot, AllDelivered(), transferSite);

        public ExpeditionOutfitting(ExpeditionMap campaign, IExpeditionProvisions delivery, Func<bool> acceptsCommands,
            Action<StockInventory, string, CellCoord, SavedStockLot[]> bindStorage = null)
        { this.campaign = campaign ?? throw new ArgumentNullException(nameof(campaign)); this.delivery = delivery ?? throw new ArgumentNullException(nameof(delivery)); this.acceptsCommands = acceptsCommands ?? throw new ArgumentNullException(nameof(acceptsCommands)); this.bindStorage = bindStorage; }

        public bool TryPrepare(string destination, IReadOnlyList<string> residents, ExpeditionMode purpose,
            IReadOnlyList<ProvisionRequest> supplies, CellCoord gatheringPoint, out string reason, string transferSite = null)
        {
            if (string.IsNullOrWhiteSpace(destination)) return Reject("원정 목적지를 선택하세요.", out reason);
            return TryPrepare(ExpeditionDestination.ForFort(destination), residents, purpose, supplies, gatheringPoint, out reason, transferSite);
        }
        public bool TryPrepare(ExpeditionDestination destination, IReadOnlyList<string> residents, ExpeditionMode purpose,
            IReadOnlyList<ProvisionRequest> supplies, CellCoord gatheringPoint, out string reason, string transferSite = null)
        {
            if (!acceptsCommands() || IsPreparing || campaign.Phase != ExpeditionPhase.Home || residents == null || residents.Count == 0 ||
                supplies == null || supplies.Count == 0 || !Enum.IsDefined(typeof(ExpeditionMode), purpose)) return Reject("출정 준비를 시작할 수 없습니다.", out reason);
            if (!campaign.CanPlanDeparture(destination, purpose, transferSite, out reason)) return false;
            var unique = new HashSet<string>(StringComparer.Ordinal);
            var members = new string[residents.Count];
            for (int i = 0; i < members.Length; i++)
                if (!campaign.CanDepart(residents[i]) || !unique.Add(members[i] = residents[i])) return Reject("출발할 수 없는 대원입니다: " + residents[i], out reason);
            var rows = new ProvisionRequest[supplies.Count]; int total = 0;
            var sourceTotals = new Dictionary<(string, string), int>();
            try
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    var row = supplies[i];
                    if (row.Source == null || !delivery.Accepts(row.Item) || row.Units <= 0) return Reject("보급 품목과 수량을 확인하세요.", out reason);
                    total = checked(total + row.Units); rows[i] = row;
                    var key = (row.Source, row.Item); sourceTotals.TryGetValue(key, out int existing);
                    sourceTotals[key] = checked(existing + row.Units);
                }
            }
            catch (OverflowException) { return Reject("보급 수량이 너무 큽니다.", out reason); }
            foreach (var row in sourceTotals) if (delivery.Available(row.Key.Item1, row.Key.Item2) < row.Value) return Reject("다른 주민의 예약을 제외한 창고 물량이 부족합니다.", out reason);
            if (!TryDistribute(members, rows, out _)) return Reject("대원의 현재 가방 무게 한도를 초과합니다.", out reason);
            this.destination = destination; mode = purpose; rally = gatheringPoint; crew = members; requests = rows;
            this.transferSite = transferSite;
            stock = new StockInventory(total); orders = new string[rows.Length]; sequence++;
            bindStorage?.Invoke(stock, "outfit:" + sequence, rally, null);
            for (int i = 0; i < rows.Length; i++)
            {
                int slot = i; orders[i] = "outfit:" + sequence + ":" + i;
                if (delivery.Open(orders[i], rows[i], rally, (units, cargo) => Receive(slot, units, cargo))) continue;
                for (int j = 0; j < i; j++) if (!delivery.Cancel(orders[j])) throw new InvalidOperationException("Cannot release prepared supply shipment.");
                Clear(); return Reject("보급 운반 예약을 잡지 못했습니다. 집결지와 출고 상태를 확인하세요.", out reason);
            }
            reason = null; return true;
        }

        private bool Receive(int index, int units, StockReservation cargo) => IsPreparing && units > 0 &&
            stock.UsableCount(requests[index].Item) + units <= Target(requests[index].Item) && cargo.Collect(stock);
        private int Target(string item) { int total = 0; foreach (var request in requests) if (request.Item == item) total += request.Units; return total; }
        private bool AllDelivered()
        {
            foreach (var order in orders) if (delivery.OpenUnits(order) > 0) return false;
            foreach (var row in requests) if (stock.Available(row.Item) < Target(row.Item)) return false;
            return true;
        }

        private bool TryDistribute(string[] members, ProvisionRequest[] rows, out List<(string resident, string item, int units)> loads)
        {
            loads = new(); var allowance = new InventoryAllowance[members.Length];
            for (int i = 0; i < members.Length; i++) if (!delivery.TryReadAllowance(members[i], out allowance[i])) return false;
            foreach (var row in rows)
            {
                int remaining = row.Units;
                for (int i = 0; i < members.Length && remaining > 0; i++)
                {
                    int units = Math.Min(remaining, allowance[i].FreeUnitsFor(row.Item));
                    if (units == 0) continue;
                    if (!allowance[i].TryInclude(row.Item, units)) throw new InvalidOperationException("Load allowance disagrees with itself.");
                    loads.Add((members[i], row.Item, units)); remaining -= units;
                }
                if (remaining != 0) return false;
            }
            return true;
        }

        public bool TryDepart(out string reason)
        {
            if (!acceptsCommands() || !IsPreparing || !AllDelivered()) return Reject("보급품이 집결지에 모두 도착해야 출발할 수 있습니다.", out reason);
            int expected = 0; foreach (var row in requests) expected += row.Units;
            if (stock.Total != expected) return Reject("집결지의 실제 보급 수량이 주문과 다릅니다.", out reason);
            if (!TryDistribute(crew, requests, out var loads)) return Reject("현재 대원의 가방 무게 여유가 부족하거나 다른 일을 맡고 있습니다.", out reason);
            if (!campaign.TryDepart(destination.Value, crew, mode, out reason, transferSite)) return false;
            foreach (var load in loads)
                if (delivery.Pack(load.resident)?.TryReceive(stock.Transfers, load.item, load.units) != true)
                    throw new InvalidOperationException("Prepared expedition load could not enter its original bag: " + load.resident);
            Clear(); return true;
        }

        public bool TryCancel(out string reason)
        {
            if (!acceptsCommands() || !IsPreparing) return Reject("취소할 출정 준비가 없습니다.", out reason);
            var snapshot = stock.Snapshot;
            for (int i = 0; i < snapshot.StackCount; i++) { var row = snapshot.GetStack(i); if (!delivery.CanDrop(rally, row.Item, row.Count)) return Reject("집결지에 보급품을 내려놓을 수 없습니다.", out reason); }
            foreach (var order in orders) if (delivery.OpenUnits(order) > 0 && !delivery.Cancel(order)) throw new InvalidOperationException("Cannot cancel supply shipment.");
            for (int i = 0; i < snapshot.StackCount; i++)
            {
                var row = snapshot.GetStack(i);
                DropCanceledStock(row.Item, row.Usable, StockUse.Usable);
                DropCanceledStock(row.Item, row.Count - row.Usable, StockUse.Disposal);
            }
            Clear(); reason = null; return true;
        }
        private void DropCanceledStock(string item, int units, StockUse use)
        {
            if (units == 0) return;
            if (!stock.TryReserve("cancel-outfit", item, units, use, out var claim))
                throw new InvalidOperationException("Cannot reserve canceled rally stock.");
            if (delivery.Drop(rally, item, units, claim)) return;
            if (!claim.Release()) throw new InvalidOperationException("Cannot release rejected rally drop.");
            throw new InvalidOperationException("Cannot preserve canceled rally stock.");
        }
        private void Clear()
        {
            if (stock != null && (stock.Total != 0 || !stock.TryRetire())) throw new InvalidOperationException("Cannot discard rally supplies or reservations.");
            destination = null; transferSite = null; stock = null; crew = orders = Array.Empty<string>(); requests = Array.Empty<ProvisionRequest>();
        }
        private static bool Reject(string message, out string reason) { reason = message; return false; }

        public OutfittingCheckpoint Capture()
        {
            var result = new OutfittingCheckpoint { sequence = sequence, fort = destination?.FortId, cellDestination = destination?.IsCell == true,
                targetQ = destination?.IsCell == true ? destination.Value.Cell.Q : 0, targetR = destination?.IsCell == true ? destination.Value.Cell.R : 0,
                transferSite = transferSite, mode = mode, x = rally.X, y = rally.Y, crew = (string[])crew.Clone(), rows = new SavedProvision[requests.Length], food = Array.Empty<SavedStockLot>() };
            for (int i = 0; i < requests.Length; i++) result.rows[i] = new SavedProvision { source = requests[i].Source, item = requests[i].Item, units = requests[i].Units, order = orders[i] };
            if (stock != null) { var view = stock.CaptureDurableStock(); result.stock = new SavedProvisionStack[view.Length]; for (int i = 0; i < view.Length; i++) { var row = view[i]; result.stock[i] = new SavedProvisionStack { item = row.Item, units = row.Count }; } result.food = stock.CaptureLots(); }
            return result;
        }
        public void Restore(OutfittingCheckpoint saved)
        {
            if (saved == null || saved.sequence < 0 || saved.rows == null || saved.stock == null || saved.crew == null || IsPreparing) throw new ArgumentException("Invalid outfitting checkpoint.");
            if (string.IsNullOrEmpty(saved.fort) && !saved.cellDestination)
            {
                if (saved.rows.Length != 0 || saved.stock.Length != 0 || saved.food is { Length: > 0 } || saved.crew.Length != 0 || !string.IsNullOrEmpty(saved.transferSite)) throw new ArgumentException("Orphan preparation stock.");
                sequence = saved.sequence; return;
            }
            if (campaign.Phase != ExpeditionPhase.Home || saved.crew.Length == 0 || saved.rows.Length == 0 || saved.sequence == 0 || !Enum.IsDefined(typeof(ExpeditionMode), saved.mode)) throw new ArgumentException("Invalid preparation mission.");
            if (saved.cellDestination && !string.IsNullOrEmpty(saved.fort)) throw new ArgumentException("Ambiguous preparation destination.");
            var restoredDestination = saved.cellDestination ? ExpeditionDestination.ForCell(new WorldMap.HexCoord(saved.targetQ, saved.targetR)) : ExpeditionDestination.ForFort(saved.fort);
            if (!campaign.CanPlanDeparture(restoredDestination, saved.mode, string.IsNullOrEmpty(saved.transferSite) ? null : saved.transferSite, out _)) throw new ArgumentException("Invalid preparation transfer or destination.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in saved.crew) if (id == null || !delivery.HasResident(id) || !seen.Add(id)) throw new ArgumentException("Invalid preparation crew.");
            var rows = new ProvisionRequest[saved.rows.Length]; var ids = new string[rows.Length];
            var targets = new Dictionary<string, int>(StringComparer.Ordinal);
            var remaining = new Dictionary<string, int>(StringComparer.Ordinal);
            int total = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = saved.rows[i];
                if (row == null || row.units <= 0 || !delivery.Accepts(row.item) || string.IsNullOrEmpty(row.source) || row.order != "outfit:" + saved.sequence + ":" + i)
                    throw new ArgumentException("Invalid saved provision.");
                total = checked(total + row.units); rows[i] = new(row.source, row.item, row.units); ids[i] = row.order;
                targets.TryGetValue(row.item, out int target); targets[row.item] = checked(target + row.units);
                int open = delivery.OpenUnits(row.order);
                if (open < 0 || open > row.units || open > 0 && !delivery.CanBind(row.order)) throw new ArgumentException("Invalid remaining provision shipment.");
                remaining.TryGetValue(row.item, out int previous); remaining[row.item] = checked(previous + open);
            }
            var stacks = new InventoryStack[saved.stock.Length];
            for (int i = 0; i < stacks.Length; i++)
            {
                var row = saved.stock[i];
                if (row == null || row.item == null || row.units <= 0 || !targets.TryGetValue(row.item, out int target) || row.units > target) throw new ArgumentException("Invalid rally stock.");
                stacks[i] = new(row.item, row.units);
            }
            var restoredStock = StockInventory.FromSavedStock(total, stacks, food: saved.food);
            foreach (var row in targets) if (restoredStock.Count(row.Key) + remaining[row.Key] != row.Value) throw new ArgumentException("Provision quantities do not balance.");
            for (int i = 0; i < restoredStock.Snapshot.StackCount; i++)
                if (!targets.ContainsKey(restoredStock.Snapshot.GetStack(i).Item)) throw new ArgumentException("Unrequested rally stock.");
            destination = restoredDestination; mode = saved.mode; rally = new(saved.x, saved.y); crew = (string[])saved.crew.Clone();
            transferSite = string.IsNullOrEmpty(saved.transferSite) ? null : saved.transferSite;
            requests = rows; orders = ids; stock = restoredStock; sequence = saved.sequence;
            bindStorage?.Invoke(stock, "outfit:" + sequence, rally, saved.food);
            for (int i = 0; i < orders.Length; i++)
            {
                int slot = i;
                if (delivery.OpenUnits(orders[i]) > 0 && !delivery.Bind(orders[i], (units, cargo) => Receive(slot, units, cargo)))
                    throw new InvalidOperationException("Prepared shipment binding changed during restore.");
            }
        }
    }

    [Serializable] public sealed class OutfittingCheckpoint
    {
        public long sequence; public string fort, transferSite; public ExpeditionMode mode; public int x, y;
        public bool cellDestination; public int targetQ, targetR;
        public SavedStockLot[] food;
        public string[] crew = Array.Empty<string>(); public SavedProvision[] rows = Array.Empty<SavedProvision>(); public SavedProvisionStack[] stock = Array.Empty<SavedProvisionStack>();
    }
    [Serializable] public sealed class SavedProvision { public string source, item, order; public int units; }
    [Serializable] public sealed class SavedProvisionStack { public string item; public int units; }
}
