using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    internal sealed class FacilityDefenseSupply : IDefenseBufferedSupply
    {
        private readonly StockInventory stock;
        private readonly StockExchange exchange;
        private readonly FluidStock fluid;
        private readonly FacilityNode node;
        private readonly Action<StockLoad> demand;
        private readonly Func<IRaidLootGround> ground;
        private readonly Func<bool> raidInProgress;
        private readonly List<(string item, int units, StockReservation claim)> installed = new();
        private TrapLoadoutDefinition requested;
        private StockLoad consumed, requiredConsumables, singleShotTarget;
        private readonly List<(string item, int units)> recovery = new(), reusable = new();
        private string fluidItem;
        private int fluidUnits;
        internal FacilityDefenseSupply(FacilityNode node, StockInventory stock, StockExchange exchange, FluidStock fluid,
            Action<StockLoad> demand, Func<IRaidLootGround> ground, Func<bool> raidInProgress = null)
        { this.node = node; this.stock = stock; this.exchange = exchange; this.fluid = fluid; this.demand = demand; this.ground = ground; this.raidInProgress = raidInProgress; }

        public bool TryRequestLoadout(TrapLoadoutDefinition loadout, out string reason)
        {
            var frame = node.Definition.TrapFrame;
            bool multiShot = frame != null && frame.MagazineShots > 1;
            return TryRegisterLoadout(loadout, multiShot ? 0 : 1, out reason);
        }

        public bool TryRequestBufferedLoadout(TrapLoadoutDefinition loadout, int magazineShots, out string reason)
        {
            if (magazineShots <= 0) { reason = "유효하지 않은 탄창 수량입니다."; return false; }
            if (raidInProgress != null && raidInProgress())
            {
                // Register configuration and pause replenishment demand during a raid so haulers do not enter killzones.
                bool registered = TryRegisterLoadout(loadout, 0, out reason);
                if (registered) demand(default);
                return registered;
            }
            return TryRegisterLoadout(loadout, magazineShots, out reason);
        }

        public bool TryReadBufferedShots(TrapLoadoutDefinition loadout, out int shotsAvailable, out int magazineCapacity)
        {
            var frame = node.Definition.TrapFrame;
            magazineCapacity = frame != null ? Math.Max(1, frame.MagazineShots) : 1;
            shotsAvailable = 0;
            if (!node.Operational || !ReferenceEquals(requested, loadout)) return false;
            int maxShots = magazineCapacity;
            if (requiredConsumables.StackCount > 0)
            {
                for (int i = 0; i < requiredConsumables.StackCount; i++)
                {
                    var row = requiredConsumables.StackAt(i);
                    long usable = stock.Available(row.item) - MissingPartUnits(row.item);
                    if (usable <= 0) { shotsAvailable = 0; return true; }
                    int byItem = (int)Math.Min(int.MaxValue, usable / row.units);
                    if (byItem < maxShots) maxShots = byItem;
                }
            }
            if (fluidItem != null && fluidUnits > 0)
            {
                int fluidAvailable = fluid != null ? fluid.Available(fluidItem) : 0;
                int byFluid = fluidAvailable / fluidUnits;
                if (byFluid < maxShots) maxShots = byFluid;
            }
            if (requiredConsumables.StackCount == 0 && (fluidItem == null || fluidUnits <= 0))
                shotsAvailable = TryReadReady(loadout, out _) ? magazineCapacity : 0;
            else
                shotsAvailable = Math.Max(0, maxShots);
            return true;
        }

        private bool TryRegisterLoadout(TrapLoadoutDefinition loadout, int requestedDemandShots, out string reason)
        {
            var preview = node.Definition.TrapFrame?.Preview(loadout);
            if (preview == null || !preview.Valid) { reason = preview?.Reason ?? "시설이 함정 설정을 지원하지 않습니다."; return false; }
            if (ReferenceEquals(requested, loadout))
            {
                if (requestedDemandShots > 0) PushDemand(requestedDemandShots);
                reason = null; return true;
            }
            var all = new List<(string item, int units)>(); var uses = new List<(string item, int units)>();
            var returns = new List<(string item, int units)>(); var parts = new List<(string item, int units)>();
            string liquid = null; int liquidCount = 0;
            foreach (var selection in loadout.Selections)
            {
                var payload = selection.Payload;
                if (payload.RequiresIdentity)
                { reason = "이 시설의 보충 경로는 수량형 충전물만 운반합니다."; return false; }
                if (payload.IsFluid)
                {
                    if (fluid == null || liquid != null && liquid != payload.ItemId)
                    { reason = "함정에는 한 종류의 유체를 담는 배관 탱크가 필요합니다."; return false; }
                    liquid = payload.ItemId; liquidCount = checked(liquidCount + selection.Units); continue;
                }
                if (!node.AcceptsStockPolicy(payload.ItemId) || !node.Definition.AcceptsStockTarget(payload.ItemId, selection.Units))
                { reason = "시설 재고에 허용되지 않는 충전물입니다."; return false; }
                all.Add((payload.ItemId, selection.Units));
                if (payload.Disposition == TrapPayloadDisposition.Consume) uses.Add((payload.ItemId, selection.Units));
                else if (payload.Disposition == TrapPayloadDisposition.Recover) returns.Add((payload.ItemId, selection.Units));
                else parts.Add((payload.ItemId, selection.Units));
            }
            var target = StockLoad.FromRequirements(all, row => row);
            if (target.TotalUnits > node.Definition.Capacity || liquidCount > node.Definition.FluidCapacity)
            { reason = "충전물을 담을 시설 용량이 부족합니다."; return false; }
            if (returns.Count > 0 && ground() == null) { reason = "회수물을 내려놓을 바닥 연결이 없습니다."; return false; }
            var nextConsumed = StockLoad.FromRequirements(uses, row => row);
            var returnedLoad = StockLoad.FromRequirements(returns, row => row);
            var partLoad = StockLoad.FromRequirements(parts, row => row);
            uses.AddRange(returns);
            var nextRequiredConsumables = StockLoad.FromRequirements(uses, row => row);
            // The complete request is validated and compiled before replacing any protection.
            ReleaseInstalled();
            requested = loadout; consumed = nextConsumed; requiredConsumables = nextRequiredConsumables;
            singleShotTarget = target;
            recovery.Clear(); reusable.Clear();
            for (int i = 0; i < returnedLoad.StackCount; i++) recovery.Add(returnedLoad.StackAt(i));
            for (int i = 0; i < partLoad.StackCount; i++) reusable.Add(partLoad.StackAt(i));
            fluidItem = liquid; fluidUnits = liquidCount;
            if (requestedDemandShots > 0) PushDemand(requestedDemandShots);
            reason = null; return true;
        }

        private void PushDemand(int shots)
        {
            if (shots <= 1 || requiredConsumables.StackCount == 0)
            {
                demand(singleShotTarget);
                return;
            }
            int partUnits = 0;
            for (int i = 0; i < reusable.Count; i++) partUnits = checked(partUnits + reusable[i].units);
            int consumablePerShot = requiredConsumables.TotalUnits;
            int capacityShots = consumablePerShot > 0
                ? Math.Max(1, (node.Definition.Capacity - partUnits) / consumablePerShot)
                : 1;
            int effectiveShots = Math.Max(1, Math.Min(shots, capacityShots));
            var scaled = new List<(string item, int units)>(reusable.Count + requiredConsumables.StackCount);
            for (int i = 0; i < reusable.Count; i++) scaled.Add(reusable[i]);
            for (int i = 0; i < requiredConsumables.StackCount; i++)
            {
                var row = requiredConsumables.StackAt(i);
                int desired = checked(row.units * effectiveShots);
                while (desired > row.units && !node.Definition.AcceptsStockTarget(row.item, desired))
                    desired -= row.units;
                scaled.Add((row.item, desired));
            }
            demand(StockLoad.FromRequirements(scaled, row => row));
        }
        public bool TryReadReady(TrapLoadoutDefinition loadout, out string reason)
        {
            if (!node.Operational || !ReferenceEquals(requested, loadout)) { reason = "현재 시설 설정과 요청이 다릅니다."; return false; }
            // All requirements are checked before creating any new component protection.
            // Existing installed parts stay protected when their consumables run out.
            for (int i = 0; i < requiredConsumables.StackCount; i++)
            {
                var row = requiredConsumables.StackAt(i);
                if (stock.Available(row.item) < (long)row.units + MissingPartUnits(row.item))
                { reason = "충전물 보충을 기다리는 중입니다."; return false; }
            }
            if (fluidItem != null && exchange.Availability(default, default, fluidItem, fluidUnits) != StockExchangeAvailability.Ready)
            { reason = "배관 유체가 부족합니다."; return false; }
            return TryProtectParts(includeConsumables: true, out reason);
        }
        private bool HoldsPart(int index) => index < installed.Count && installed[index].claim.State == StockReservationState.Held;
        private int MissingPartUnits(string item)
        {
            for (int i = 0; i < reusable.Count; i++) if (reusable[i].item == item && !HoldsPart(i)) return reusable[i].units;
            return 0;
        }
        private int ConsumableUnits(string item)
        { for (int i = 0; i < requiredConsumables.StackCount; i++) { var row = requiredConsumables.StackAt(i); if (row.item == item) return row.units; } return 0; }
        private bool TryProtectParts(bool includeConsumables, out string reason)
        {
            for (int i = 0; i < reusable.Count; i++)
            {
                if (HoldsPart(i)) continue;
                var part = reusable[i];
                long required = (long)part.units + (includeConsumables ? ConsumableUnits(part.item) : 0);
                if (stock.Available(part.item) < required) { reason = "부품을 운반하는 중입니다."; return false; }
            }
            List<int> acquired = null;
            for (int i = 0; i < reusable.Count; i++)
            {
                if (HoldsPart(i)) continue;
                var part = reusable[i];
                if (!stock.TryReserve("trap-part/" + node.Id + "/" + i, part.item, part.units, out var claim))
                {
                    if (acquired != null) foreach (int index in acquired)
                        if (!installed[index].claim.Release()) throw new InvalidOperationException("Cannot roll back trap component protection.");
                    reason = "부품이 다른 작업에 예약됐습니다."; return false;
                }
                if (i < installed.Count) installed[i] = (part.item, part.units, claim);
                else installed.Add((part.item, part.units, claim));
                (acquired ??= new List<int>()).Add(i);
            }
            reason = null; return true;
        }
        public void RestoreProtection(TrapLoadoutDefinition loadout, bool installedParts)
        {
            if (!TryRequestLoadout(loadout, out var reason)) throw new ArgumentException("Cannot restore trap loadout: " + reason);
            ReleaseInstalled();
            if (installedParts && !TryProtectParts(includeConsumables: false, out reason))
                throw new ArgumentException("Missing protected trap components on " + node.Id + ": " + reason);
        }
        public bool TryPrepare(TrapLoadoutDefinition loadout, string owner, out IDefenseActivationClaim claim, out string reason)
        {
            claim = null;
            if (string.IsNullOrWhiteSpace(owner)) { reason = "발동 예약의 소유자가 없습니다."; return false; }
            if (!TryReadReady(loadout, out reason)) return false;
            IStockOperation consume = null;
            if (consumed.StackCount > 0 || fluidItem != null)
            {
                if (!exchange.TryReserve(owner + "/trap-input", consumed, default, out var reserved, fluidItem, fluidUnits))
                { reason = "충전물이 다른 작업에 예약됐습니다."; return false; }
                consume = reserved;
            }
            var recoveryGround = ground();
            if (recovery.Count > 0 && recoveryGround == null)
            {
                if (consume != null && !consume.Release()) throw new InvalidOperationException("Cannot release trap input reservation.");
                reason = "회수물을 내려놓을 바닥 연결이 없습니다."; return false;
            }
            var recovered = new List<(string item, int units, StockReservation claim)>();
            // The inventory ledger permits one live ticket per owner, even for distinct items.
            // Consumption and each recoverable stack belong to the same activation but need distinct tickets.
            for (int i = 0; i < recovery.Count; i++)
            {
                var row = recovery[i];
                if (!recoveryGround.CanDrop(node.Cell, row.item, row.units) || !stock.TryReserve(owner + "/trap-recovery/" + i, row.item, row.units, out var ticket))
                {
                    if (consume != null && !consume.Release()) throw new InvalidOperationException("Cannot release trap input reservation.");
                    foreach (var held in recovered) if (!held.claim.Release()) throw new InvalidOperationException("Cannot release trap recovery reservation.");
                    reason = "낙하물을 내려놓을 공간이나 물품이 부족합니다."; return false;
                }
                recovered.Add((row.item, row.units, ticket));
            }
            claim = new Activation(node.Cell, recoveryGround, consume, recovered); reason = null; return true;
        }
        internal void ReleaseInstalled()
        {
            foreach (var entry in installed)
                if (entry.claim.State == StockReservationState.Held && !entry.claim.Release()) throw new InvalidOperationException("Cannot release trap component.");
            installed.Clear();
        }
        private sealed class Activation : IDefenseActivationClaim
        {
            private readonly CellCoord cell; private readonly IRaidLootGround ground;
            private readonly IStockOperation consumption;
            private readonly List<(string item, int units, StockReservation claim)> recovered;
            private bool closed;
            internal Activation(CellCoord cell, IRaidLootGround ground, IStockOperation consumption, List<(string item, int units, StockReservation claim)> recovered)
            { this.cell = cell; this.ground = ground; this.consumption = consumption; this.recovered = recovered; }
            public bool Commit(out string reason)
            {
                reason = "발동 예약이 유효하지 않습니다.";
                if (closed || consumption != null && consumption.State != StockReservationState.Held) return false;
                foreach (var row in recovered)
                    if (row.claim.State != StockReservationState.Held || !ground.CanDrop(cell, row.item, row.units)) return false;
                foreach (var row in recovered)
                    if (!ground.TryDrop(cell, row.item, row.units, row.claim)) throw new InvalidOperationException("Prepared trap payload transfer failed.");
                if (consumption != null && !consumption.Consume()) throw new InvalidOperationException("Prepared trap consumption failed.");
                closed = true; reason = null; return true;
            }
            public void Release()
            {
                if (closed) return;
                if (consumption != null && consumption.State == StockReservationState.Held && !consumption.Release()) throw new InvalidOperationException("Trap input release failed.");
                foreach (var row in recovered)
                    if (row.claim.State == StockReservationState.Held && !row.claim.Release()) throw new InvalidOperationException("Trap recovery release failed.");
                closed = true;
            }
        }
    }
    internal sealed partial class FacilityNode : ITunableDefenseEmplacement
    {
        private FacilityDefenseSupply defenseSupply;
        TrapFrameDefinition ITunableDefenseEmplacement.Frame => Definition.TrapFrame;
        IDefenseSupply ITunableDefenseEmplacement.Supply => defenseSupply ??= new FacilityDefenseSupply(this, stock, exchange, fluids,
            load => replenishment.RequireStock("defense", load), () => owner.DefenseGround, () => owner.DefenseRaidInProgress != null && owner.DefenseRaidInProgress());
        internal void ReleaseDefenseComponents() => defenseSupply?.ReleaseInstalled();
        internal int AvailableStockUnits(string item) => string.IsNullOrWhiteSpace(item) ? 0 : stock.Available(item);
        internal bool TryWithdrawPair(string firstItem, string secondItem, int unitsPerItem)
        {
            if (unitsPerItem <= 0 || string.IsNullOrWhiteSpace(firstItem) || string.IsNullOrWhiteSpace(secondItem)) return false;
            if (firstItem == secondItem) return stock.TryTake(firstItem, checked(unitsPerItem * 2));
            if (stock.Available(firstItem) < unitsPerItem || stock.Available(secondItem) < unitsPerItem) return false;
            if (!stock.TryTake(firstItem, unitsPerItem)) return false;
            if (!stock.TryTake(secondItem, unitsPerItem))
            {
                stock.TryAdd(firstItem, unitsPerItem);
                return false;
            }
            return true;
        }
    }
    public sealed partial class FacilitySystem
    {
        internal IRaidLootGround DefenseGround { get; set; }
        internal Func<bool> DefenseRaidInProgress { get; set; }
        public int ReadAvailableFacilityStock(string facilityId, string itemId) =>
            TryGet(facilityId, out var node) ? node.AvailableStockUnits(itemId) : 0;
        public bool TryDamageFacility(string id, double amount) =>
            double.IsFinite(amount) && amount > 0 && TryGet(id, out var node) && node.ApplyDamage(amount);
        public bool TryConsumeFacilityStock(string facilityId, string itemId, int units, out string reason)
        {
            if (units <= 0 || string.IsNullOrWhiteSpace(itemId)) { reason = "유효하지 않은 소비 요청입니다."; return false; }
            if (!TryGet(facilityId, out var node)) { reason = "대상 시설이 없습니다."; return false; }
            if (!node.TryWithdraw(itemId, units)) { reason = "시설 재고가 부족합니다."; return false; }
            reason = null; return true;
        }
        public bool TryConsumeFacilityStockPair(string facilityId, string primaryItemId, string secondaryItemId, int unitsPerItem, out string reason)
        {
            if (unitsPerItem <= 0 || string.IsNullOrWhiteSpace(primaryItemId) || string.IsNullOrWhiteSpace(secondaryItemId))
            { reason = "유효하지 않은 혼합 소비 요청입니다."; return false; }
            if (!TryGet(facilityId, out var node)) { reason = "대상 시설이 없습니다."; return false; }
            if (!node.TryWithdrawPair(primaryItemId, secondaryItemId, unitsPerItem)) { reason = "시설 혼합 재료가 부족합니다."; return false; }
            reason = null; return true;
        }
    }
    public sealed partial class FacilitySimulation
    {
        public void BindDefenseGround(IRaidLootGround ground) => Facilities.DefenseGround = ground ?? throw new ArgumentNullException(nameof(ground));
        public void BindDefenseRaidActiveQuery(Func<bool> raidInProgress) => Facilities.DefenseRaidInProgress = raidInProgress;
    }
}
