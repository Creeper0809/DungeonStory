using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    public enum StockExchangeAvailability { Ready, InvalidRequest, MissingInput, MissingFluid, NoSpace }
    public interface IStockOperation
    {
        StockReservationState State { get; }
        bool Consume();
        bool Release();
    }
    // Only the creator receives the exchange capability. A carrier with the inventory alone can move physical stock.
    public sealed class StockExchange
    {
        public StockInventory Inventory { get; }
        private readonly FluidStock tank;
        private readonly Dictionary<string, FluidStock> reservoirs = new(StringComparer.Ordinal);
        private long immediateSequence;

        public StockExchange(int capacity, Predicate<string> acceptsItem, Predicate<string> requiresIdentity,
            ReadOnlySpan<InventoryStack> contents = default, FluidStock tank = null, SavedStockLot[] food = null,
            IReadOnlyDictionary<string, FluidStock> reservoirs = null)
        {
            this.tank = tank;
            var owners = new HashSet<FluidStock>();
            if (tank != null) { this.reservoirs.Add(FluidExchange.PrimaryReservoir, tank); owners.Add(tank); }
            if (reservoirs != null)
                foreach (var row in reservoirs)
                    if (string.IsNullOrWhiteSpace(row.Key) || row.Value == null || !this.reservoirs.TryAdd(row.Key, row.Value) || !owners.Add(row.Value))
                        throw new ArgumentException("Invalid, duplicate or aliased fluid reservoir.");
            Inventory = StockInventory.FromSavedStock(capacity, contents, acceptsItem, requiresIdentity: requiresIdentity, food: food);
        }

        public StockExchangeAvailability AvailabilityWithFluids(StockLoad inputs, StockLoad outputs, FluidExchange fluids)
        {
            if (fluids == null || !AcceptsOutputs(outputs)) return StockExchangeAvailability.InvalidRequest;
            for (int i = 0; i < inputs.StackCount; i++)
            {
                var row = inputs.StackAt(i);
                if (Inventory.Available(row.item) < row.units) return StockExchangeAvailability.MissingInput;
            }
            if (Math.Max(0, outputs.TotalUnits - inputs.TotalUnits) > Inventory.AvailableSpace) return StockExchangeAvailability.NoSpace;
            foreach (var row in fluids.Rows)
            {
                if (!reservoirs.TryGetValue(row.Reservoir, out var reservoir)) return StockExchangeAvailability.InvalidRequest;
                if (row.InputUnits > 0 && reservoir.Available(row.InputKind) < row.InputUnits) return StockExchangeAvailability.MissingFluid;
                if (reservoir.PossibleProduction(row.InputKind, row.InputUnits, row.Output) == 0) return StockExchangeAvailability.NoSpace;
            }
            return StockExchangeAvailability.Ready;
        }

        public int PossibleFluidExchanges(StockLoad inputs, StockLoad outputs, FluidExchange fluids)
        {
            if (AvailabilityWithFluids(inputs, outputs, fluids) != StockExchangeAvailability.Ready) return 0;
            int possible = int.MaxValue;
            for (int i = 0; i < inputs.StackCount; i++)
            { var row = inputs.StackAt(i); possible = Math.Min(possible, Inventory.Available(row.item) / row.units); }
            int growth = outputs.TotalUnits - inputs.TotalUnits;
            if (growth > 0) possible = Math.Min(possible, Inventory.AvailableSpace / growth);
            foreach (var row in fluids.Rows)
                possible = Math.Min(possible, reservoirs[row.Reservoir].PossibleProduction(row.InputKind, row.InputUnits, row.Output));
            return possible;
        }

        public bool TryReserveWithFluids(string owner, StockLoad inputs, StockLoad outputs, FluidExchange fluids, out Reservation reservation)
        {
            reservation = default;
            if (AvailabilityWithFluids(inputs, outputs, fluids) != StockExchangeAvailability.Ready) return false;
            var tanks = new FluidStock[fluids.Rows.Length]; int held = 0;
            for (; held < tanks.Length; held++)
            {
                var row = fluids.Rows[held]; tanks[held] = reservoirs[row.Reservoir];
                if (!tanks[held].HoldProduction(row.InputKind, row.InputUnits, row.Output)) break;
            }
            if (held != tanks.Length)
            {
                for (int i = 0; i < held; i++)
                {
                    var row = fluids.Rows[i];
                    if (row.InputUnits > 0) tanks[i].Settle(row.InputUnits, false);
                    if (row.Output.Units > 0) tanks[i].SettleProductionOutput(row.InputUnits, row.Output, false, 0);
                }
                return false;
            }
            var claim = new FluidBatchReservation(fluids, tanks);
            if (!Inventory.TryReserveLoad(owner, inputs, Math.Max(0, outputs.TotalUnits - inputs.TotalUnits), out var ticket, outputs, fluids: claim))
            { claim.Settle(false); return false; }
            reservation = new Reservation(this, ticket); return true;
        }

        public bool TryApplyWithFluids(StockLoad inputs, StockLoad outputs, int times, FluidExchange fluids)
        {
            if (times <= 0 || times > PossibleFluidExchanges(inputs, outputs, fluids)) return false;
            if (times != 1)
            {
                StockLoad Scale(StockLoad value)
                {
                    var result = new StockLoad();
                    for (int i = 0; i < value.StackCount; i++) { var row = value.StackAt(i); result.Add(row.item, checked(row.units * times)); }
                    return result;
                }
                inputs = Scale(inputs); outputs = Scale(outputs);
                var incoming = new FluidIngredient[fluids.Inputs.Count]; var outgoing = new FluidProduct[fluids.Outputs.Count];
                for (int i = 0; i < incoming.Length; i++)
                { var row = fluids.Inputs[i]; incoming[i] = new FluidIngredient(row.Reservoir, row.Kind, checked(row.Units * times)); }
                for (int i = 0; i < outgoing.Length; i++)
                { var row = fluids.Outputs[i]; outgoing[i] = new FluidProduct(row.Reservoir, row.Kind, checked(row.Units * times), row.Origin, row.Quality); }
                fluids = new FluidExchange(incoming, outgoing);
            }
            return TryReserveWithFluids("$fluid-exchange:" + checked(++immediateSequence), inputs, outputs, fluids, out var claim) && claim.Consume();
        }

        public InventoryProductStock ReadProductStock(string product)
        {
            var stock = Inventory.ReadProductStock(product);
            int onHand = stock.OnHand, available = stock.Available, incoming = stock.Incoming;
            foreach (var reservoir in reservoirs.Values)
            {
                if (reservoir.Kind == product) { onHand = checked(onHand + reservoir.Units); available = checked(available + reservoir.Available(product)); }
                incoming = checked(incoming + reservoir.IncomingProduction(product));
            }
            return new InventoryProductStock(onHand, available, incoming);
        }

        public int PossibleExchanges(StockLoad inputs, StockLoad outputs, string fluid = null, int fluidUnits = 0, FluidTreatment treatment = null)
        {
            if (outputs.StackCount == 0 || treatment != null && fluid == null) return 0;
            if (fluid == null ? fluidUnits != 0 : fluidUnits < 0 || fluidUnits == 0 && treatment?.Buffered != true) return 0;
            if (treatment != null && (tank == null || !tank.CanTreat(fluid, fluidUnits, treatment))) return 0;
            int possible = treatment?.Buffered == true ? 1 : fluid == null ? int.MaxValue : (tank?.Available(fluid) ?? 0) / fluidUnits;
            for (int i = 0; i < inputs.StackCount; i++)
            {
                var row = inputs.StackAt(i);
                possible = Math.Min(possible, Inventory.Available(row.item) / row.units);
            }
            if (treatment != null) possible = Math.Min(possible, 1);
            int growth = outputs.TotalUnits - inputs.TotalUnits;
            if (!AcceptsOutputs(outputs)) return 0;
            return growth > 0 ? Math.Min(possible, Inventory.AvailableSpace / growth) : possible;
        }

        public bool TryApply(StockLoad inputs, StockLoad outputs, int times, string fluid = null, int fluidUnits = 0, FluidTreatment treatment = null)
        {
            if (times <= 0 || times > PossibleExchanges(inputs, outputs, fluid, fluidUnits, treatment)) return false;
            if (treatment != null)
            {
                if (times != 1 || !tank.HoldTreatment(fluid, fluidUnits, treatment)) return false;
                tank.SettleTreatment(fluidUnits, true, treatment);
            }
            else if (fluid != null && !tank.TryDrain(fluid, checked(times * fluidUnits))) return false;
            Inventory.ApplyExchange(inputs, outputs, times);
            return true;
        }

        private bool AcceptsOutputs(StockLoad outputs)
        {
            for (int i = 0; i < outputs.StackCount; i++)
                if (!Inventory.AllowsOutput(outputs.StackAt(i).item)) return false;
            return true;
        }

        public StockExchangeAvailability Availability(StockLoad inputs, StockLoad outputs, string fluid = null, int fluidUnits = 0, FluidTreatment treatment = null)
        {
            if (treatment != null && (outputs.StackCount == 0 || fluid == null) || (fluid == null ? fluidUnits != 0 : fluidUnits == 0 && treatment?.Buffered != true) || fluidUnits < 0 ||
                outputs.StackCount == 0 && inputs.StackCount == 0 && fluid == null || !AcceptsOutputs(outputs)) return StockExchangeAvailability.InvalidRequest;
            for (int i = 0; i < inputs.StackCount; i++)
            {
                var row = inputs.StackAt(i);
                if (Inventory.Available(row.item) < row.units) return StockExchangeAvailability.MissingInput;
            }
            if (treatment != null && (tank == null || !tank.CanTreat(fluid, fluidUnits, treatment))) return StockExchangeAvailability.MissingFluid;
            if (fluid != null && (tank?.Available(fluid) ?? 0) < fluidUnits) return StockExchangeAvailability.MissingFluid;
            return Math.Max(0, outputs.TotalUnits - inputs.TotalUnits) > Inventory.AvailableSpace ? StockExchangeAvailability.NoSpace : StockExchangeAvailability.Ready;
        }
        public bool TryReserve(string owner, StockLoad inputs, StockLoad outputs, out Reservation reservation, string fluid = null, int fluidUnits = 0, FluidTreatment treatment = null)
        {
            reservation = default;
            int growth = Math.Max(0, outputs.TotalUnits - inputs.TotalUnits);
            if (Availability(inputs, outputs, fluid, fluidUnits, treatment) != StockExchangeAvailability.Ready) return false;
            if (fluid != null && (tank == null || !(treatment == null ? tank.Hold(fluid, fluidUnits) : tank.HoldTreatment(fluid, fluidUnits, treatment)))) return false;
            if (!Inventory.TryReserveLoad(owner, inputs, growth, out var ticket, outputs, tank, fluidUnits, treatment))
            {
                if (fluid != null) { if (treatment == null) tank.Settle(fluidUnits, false); else tank.SettleTreatment(fluidUnits, false, treatment); }
                return false;
            }
            reservation = new Reservation(this, ticket);
            return true;
        }

        public readonly struct Reservation : IStockOperation
        {
            private readonly StockExchange exchange;
            private readonly OutgoingStockLedger.Ticket ticket;
            internal Reservation(StockExchange exchange, OutgoingStockLedger.Ticket ticket)
            { this.exchange = exchange; this.ticket = ticket; }

            public StockReservationState State => exchange?.Inventory.ReservationState(ticket) ?? StockReservationState.Closed;
            public bool Release() => exchange != null && exchange.Inventory.ReleaseReservation(ticket);
            public bool Consume() => exchange != null && exchange.Inventory.ConsumeReserved(ticket);
        }
    }
}
