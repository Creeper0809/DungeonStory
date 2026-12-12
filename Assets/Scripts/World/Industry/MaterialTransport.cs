using System;
using System.Collections.Generic;

namespace DungeonStory.World.Industry
{
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Step), nameof(AcceptFluid), nameof(OfferFluid),
        nameof(Destination), nameof(AcceptItems), nameof(ResolveBeltLine))]
    internal sealed class MaterialTransport
    {
        private readonly IReadOnlyDictionary<string, FacilityNode> byId;
        private readonly List<FacilityNode> active = new List<FacilityNode>(), belts = new List<FacilityNode>();

        private readonly Dictionary<FacilityNode, (string item, bool checkIntake, FacilityNode destination)> destinations =
            new Dictionary<FacilityNode, (string, bool, FacilityNode)>();
        private readonly List<FacilityNode> routeTrace = new List<FacilityNode>();
        private readonly Dictionary<(FacilityNode, string), long> inbound = new Dictionary<(FacilityNode, string), long>();
        private readonly Dictionary<FacilityNode, long> inboundTotal = new Dictionary<FacilityNode, long>();
        private bool countDemand;
        private bool incomingDirty = true;
        internal event Action IncomingChanged;

        private readonly struct ItemMove
        {
            public readonly FacilityNode Stock, To;
            public readonly string Item;
            public readonly int EntrySide;
            public ItemMove(FacilityNode stock, FacilityNode to, string item, int entrySide)
            { Stock = stock; To = to; Item = item; EntrySide = entrySide; }
        }

        private readonly Dictionary<FacilityNode, ItemMove> moves = new Dictionary<FacilityNode, ItemMove>();
        private readonly Dictionary<FacilityNode, (FacilityNode stock, string item, int side, int remaining)> dispatches = new();
        private readonly HashSet<FacilityNode> dispatched = new();
        private readonly List<FacilityNode> receivers = new(), dispatchers = new();
        private readonly Dictionary<FacilityNode, int> dispatchInputTurns = new(), dispatchOutputTurns = new();
        private readonly Dictionary<(FacilityNode, string), int> openingStock = new Dictionary<(FacilityNode, string), int>();
        private readonly HashSet<FacilityNode> visited = new HashSet<FacilityNode>();
        private readonly List<FacilityNode> lineTrace = new List<FacilityNode>();
        private readonly Dictionary<(FacilityNode to, int entrySide), (FacilityNode from, int side, int units)> flow = new();
        private readonly Dictionary<FacilityNode, int> beltTurns = new Dictionary<FacilityNode, int>(), pipeTurns = new Dictionary<FacilityNode, int>();

        private readonly Func<FacilityNode, string, bool, bool> canDispatch;
        internal MaterialTransport(IReadOnlyDictionary<string, FacilityNode> byId, Func<FacilityNode, string, bool, bool> canDispatch)
        { this.byId = byId; this.canDispatch = canDispatch; }

        internal void Changed(FacilityNode node, bool added)
        {
            if (IsBelt(node))
            {
                if (added)
                {
                    belts.Add(node);
                    node.StockContentsChanged += MarkIncomingChanged;
                }
                else
                {
                    belts.Remove(node);
                    node.StockContentsChanged -= MarkIncomingChanged;
                }
            }
            if (node.Definition.TransportStrategy.Advances || node.UsesNamedReservoirs)
            {
                if (added) active.Add(node); else active.Remove(node);
            }
            if (!added)
            {
                beltTurns.Remove(node); pipeTurns.Remove(node);
                dispatchInputTurns.Remove(node); dispatchOutputTurns.Remove(node);
            }
            if ((node.Definition.Ports(PortMedium.Belt, true) | node.Definition.Ports(PortMedium.Belt, false)) != 0)
                InvalidateRoutes();
        }

        internal void InvalidateRoutes()
        {
            destinations.Clear();
            // Edits can redirect a live shipment even while the clock is paused.
            for (int i = 0; i < belts.Count; i++)
            {
                var belt = belts[i];
                if (belt.ClaimId != null && Destination(belt, belt.FirstStockItem())?.Id != belt.ClaimId)
                    belt.SetShipmentClaim(null);
            }
            MarkIncomingChanged();
        }

        private void MarkIncomingChanged()
        {
            if (incomingDirty) return;
            incomingDirty = true;
            IncomingChanged?.Invoke();
        }

        private void CountInboundStock()
        {
            incomingDirty = false;
            inbound.Clear(); inboundTotal.Clear();
            for (int i = 0; i < belts.Count; i++)
            {
                var belt = belts[i];
                if (belt.StockTotal == 0) continue;
                var inventory = belt.Inventory;
                for (int s = 0; s < inventory.StackCount; s++)
                {
                    var stack = inventory.GetStack(s);
                    var destination = Destination(belt, stack.Item);
                    if (destination != null) ChangeIncoming(destination, stack.Item, stack.Count);
                }
            }
        }

        internal bool TryRestoreClaim(FacilityNode node, string claim, bool allowBlockedDestination)
        {
            if (claim == null) return true;
            if (!node.IsBelt || node.FirstStockItem() is not string item) return false;
            if (Destination(node, item)?.Id != claim)
            {
                // Earlier saves could dispatch through an input that rejects the item.
                // Keep its physical cargo and release only a shipment to that former endpoint.
                return allowBlockedDestination && Destination(node, item, checkIntake: false)?.Id == claim;
            }
            node.SetShipmentClaim(claim);
            return true;
        }

        internal void ReadIncoming(FacilityNode destination, string item, out long matching, out long total)
        {
            if (incomingDirty) CountInboundStock();
            inbound.TryGetValue((destination, item), out matching);
            inboundTotal.TryGetValue(destination, out total);
        }

        private void ChangeIncoming(FacilityNode end, string item, int change)
        {
            inbound.TryGetValue((end, item), out long count);
            inbound[(end, item)] = count + change;
            inboundTotal.TryGetValue(end, out count);
            inboundTotal[end] = count + change;
        }

        internal void Step(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (seconds == 0 || active.Count == 0) return;
            moves.Clear(); dispatches.Clear(); dispatched.Clear(); receivers.Clear(); dispatchers.Clear();
            openingStock.Clear(); flow.Clear(); countDemand = false;
            for (int i = 0; i < active.Count; i++)
            {
                var node = active[i];
                node.Definition.TransportStrategy.Prepare(this, node, seconds);
                if (node.UsesNamedReservoirs) node.PrepareReservoirTransport(this, seconds);
            }
            if (countDemand && incomingDirty) CountInboundStock();
            visited.Clear();
            for (int i = 0; i < receivers.Count; i++) ResolveBeltLine(receivers[i]);
            // A sender's preferred outlet is independent of which shared receiver was visited first.
            // Retry only dispatch offers after opening belt cargo has had its one move.
            for (int attempt = 1; attempt < 4; attempt++)
            {
                receivers.Clear();
                for (int i = 0; i < dispatchers.Count; i++)
                {
                    var sender = dispatchers[i];
                    var offer = dispatches[sender];
                    if (dispatched.Contains(sender) || offer.remaining == 0) continue;
                    int side = offer.side;
                    do { side = (side + 1) & 3; } while ((offer.remaining & (1 << side)) == 0);
                    dispatches[sender] = (offer.stock, offer.item, side, offer.remaining & ~(1 << side));
                    var to = sender.ConnectedPort(PortMedium.Belt, side, true, out _);
                    if (to != null) receivers.Add(to);
                }
                if (receivers.Count == 0) break;
                visited.Clear();
                for (int i = 0; i < receivers.Count; i++)
                    if (visited.Add(receivers[i])) AcceptItems(receivers[i], dispatchOnly: true);
            }
            visited.Clear();
            foreach (var receiver in flow.Keys)
                if (visited.Add(receiver.to)) AcceptFluid(receiver.to);
        }

        internal void OfferBeltCargo(FacilityNode node, string item)
        {
            var next = BeltOutput(node, item, out int entrySide);
            if (next != null)
            {
                moves.Add(node, new ItemMove(node, next, item, entrySide));
                receivers.Add(next);
            }
        }

        internal bool OfferFluid(FacilityNode node, int side, int units)
        {
            var next = node.ConnectedPort(PortMedium.Pipe, side, true, out int entrySide);
            if (next == null || !next.HasFluidInput(entrySide)) return false;
            flow.Add((next, entrySide), (node, side, units)); return true;
        }

        internal void OfferDispatch(FacilityNode sender, FacilityNode stock, string item)
        {
            if (item == null) return;
            int available = stock.AvailableItem(item);
            if (available == 0) return;
            // A warehouse may receive cargo during this step; only its opening stock can leave.
            openingStock[(stock, item)] = available;
            PrepareDispatch(sender, stock, item);
        }

        internal void OfferEjection(FacilityNode sender, string item)
        {
            if (item == null) return;
            bool available = false;
            for (int side = 0; side < 4; side++)
            {
                var source = sender.ConnectedPort(PortMedium.Belt, side, false, out _);
                if (source == null || !source.Definition.IsDispatchStorage || !source.CanExportStock(item, Inventory.StockUse.Usable)) continue;
                int units = source.AvailableItem(item);
                if (units <= 0) continue;
                openingStock[(source, item)] = units;
                available = true;
            }
            if (available) PrepareDispatch(sender, null, item);
        }

        private void PrepareDispatch(FacilityNode sender, FacilityNode stock, string item)
        {
            dispatchOutputTurns.TryGetValue(sender, out int start);
            int connected = 0, first = -1;
            for (int offset = 0; offset < 4; offset++)
            {
                int side = (start + offset) & 3;
                var receiver = sender.ConnectedPort(PortMedium.Belt, side, true, out _);
                if (!IsBelt(receiver)) continue;
                receivers.Add(receiver);
                connected |= 1 << side;
                if (first < 0) first = side;
            }
            if (first < 0) return;
            dispatches.Add(sender, (stock, item, first, connected & ~(1 << first)));
            dispatchers.Add(sender);
            if (sender.DestinationId != null) countDemand = true;
        }

        private void ResolveBeltLine(FacilityNode receiver)
        {
            lineTrace.Clear();
            while (visited.Add(receiver))
            {
                lineTrace.Add(receiver);
                if (!IsBelt(receiver) || !moves.TryGetValue(receiver, out var outgoing)) break;
                receiver = outgoing.To;
            }
            // Drain the downstream opening cargo first. Each receiver arbitrates only once,
            // so a new arrival cannot advance again in this step.
            for (int i = lineTrace.Count - 1; i >= 0; i--) AcceptItems(lineTrace[i]);
        }

        private void AcceptItems(FacilityNode to, bool dispatchOnly = false)
        {
            beltTurns.TryGetValue(to, out int start);
            for (int offset = 0; offset < 4 && to.StockTotal < to.Definition.Capacity; offset++)
            {
                int side = (start + offset) & 3;
                var sender = to.Next(PortMedium.Belt, side);
                if (sender == null) continue;
                if (moves.TryGetValue(sender, out var move))
                {
                    if (dispatchOnly || move.To != to || move.EntrySide != side ||
                        !move.Stock.TryTransferTo(to, move.Item, 1, side, sender.ClaimId)) continue;
                    if (!IsBelt(to) && countDemand) ChangeIncoming(to, move.Item, -1);
                }
                else if (!IsBelt(to) || !dispatches.TryGetValue(sender, out var dispatch) ||
                    !TryAcceptDispatch(sender, to, side, dispatch.stock, dispatch.item, dispatch.side)) continue;
                beltTurns[to] = (side + 1) & 3;
            }
        }

        private bool TryAcceptDispatch(FacilityNode sender, FacilityNode to, int entrySide, FacilityNode stock, string item, int selectedSide)
        {
            if (dispatched.Contains(sender)) return false;
            int outputSide = (to.Rotation + entrySide + 2 - sender.Rotation) & 3;
            if (outputSide != selectedSide || sender.ConnectedPort(PortMedium.Belt, outputSide, true, out int opposite) != to || opposite != entrySide) return false;
            var end = Destination(to, item);
            if (sender.DestinationId != null)
            {
                if (!NeedsShipment(sender, end, item)) return false;
            }
            else if (end != null && !canDispatch(end, item, false)) return false;
            if (stock != null) return TryDispatchStock(sender, stock, to, item, entrySide, outputSide, end);

            dispatchInputTurns.TryGetValue(sender, out int start);
            for (int offset = 0; offset < 4; offset++)
            {
                int side = (start + offset) & 3;
                var source = sender.ConnectedPort(PortMedium.Belt, side, false, out _);
                if (source == null || !source.Definition.IsDispatchStorage ||
                    !TryDispatchStock(sender, source, to, item, entrySide, outputSide, end)) continue;
                dispatchInputTurns[sender] = (side + 1) & 3;
                return true;
            }
            return false;
        }

        private bool TryDispatchStock(FacilityNode sender, FacilityNode stock, FacilityNode to, string item,
            int entrySide, int outputSide, FacilityNode end)
        {
            if (!stock.CanExportStock(item, Inventory.StockUse.Usable) || !openingStock.TryGetValue((stock, item), out int available) || available <= 0 ||
                !stock.TryTransferTo(to, item, 1, entrySide, sender.DestinationId)) return false;
            openingStock[(stock, item)] = available - 1;
            dispatched.Add(sender);
            dispatchOutputTurns[sender] = (outputSide + 1) & 3;
            sender.RecordDispatch();
            if (end != null && countDemand) ChangeIncoming(end, item, 1);
            return true;
        }

        private bool NeedsShipment(FacilityNode sender, FacilityNode end, string item)
        {
            if (!byId.TryGetValue(sender.DestinationId, out var requested) || requested != end) return false;
            return canDispatch(end, item, true);
        }

        private void AcceptFluid(FacilityNode to)
        {
            pipeTurns.TryGetValue(to, out int start);
            for (int offset = 0; offset < 4; offset++)
            {
                int side = (start + offset) & 3;
                if (!flow.TryGetValue((to, side), out var offer)) continue;
                int units = Math.Min(offer.units, to.FluidInputSpace(side));
                if (units <= 0 || !offer.from.TryTransferFluidTo(to, offer.side, side, units)) continue;
                pipeTurns[to] = (side + 1) & 3;
            }
        }

        private static bool IsBelt(FacilityNode node) => node != null && node.IsBelt;

        private static FacilityNode BeltOutput(FacilityNode from, string item, out int entrySide) =>
            from.ConnectedPort(PortMedium.Belt, from.TransportOutputSide(item), true, out entrySide);

        private FacilityNode Destination(FacilityNode belt, string item, bool checkIntake = true)
        {
            FacilityNode end = null;
            routeTrace.Clear();
            while (IsBelt(belt))
            {
                if (checkIntake && (belt.Definition.Capacity == 0 || !belt.Definition.AllowsItem(item))) break;
                if (destinations.TryGetValue(belt, out var cached) && cached.item == item && cached.checkIntake == checkIntake)
                {
                    end = cached.destination;
                    break;
                }
                // One current item per segment bounds retained keys even when custom goods are replaced.
                // Encountering this provisional entry again in the same route means the belt loops.
                destinations[belt] = (item, checkIntake, null);
                routeTrace.Add(belt);
                belt = BeltOutput(belt, item, out _);
            }
            if (belt != null && !IsBelt(belt) && belt.Definition.Capacity > 0 &&
                (!checkIntake || belt.Definition.AllowsItem(item) && belt.AcceptsShipment(item))) end = belt;
            for (int i = 0; i < routeTrace.Count; i++) destinations[routeTrace[i]] = (item, checkIntake, end);
            return end;
        }
    }
}
