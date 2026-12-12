using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    // The inventory retains the physical stock. All consumers compete for the same available units here.
    internal sealed class OutgoingStockLedger
    {
        public readonly struct Ticket
        {
            internal readonly OutgoingStockLedger Source;
            internal readonly string Owner;
            internal readonly long Sequence;

            internal Ticket(OutgoingStockLedger source, string owner, long sequence)
            { Source = source; Owner = owner; Sequence = sequence; }
        }

        private struct Claim
        {
            internal StockLoad Items;
            internal long Sequence;
            internal bool Committing;
            internal bool Fixed;
            internal bool Expired;
            internal StockUse Use;
        }

        private readonly Func<string, StockUse, int> count;
        private readonly Dictionary<string, Claim> claims = new(StringComparer.Ordinal);
        private readonly Dictionary<(string, StockUse), int> reserved = new();
        private long nextSequence;
        internal bool HasClaims => claims.Count != 0;

        public OutgoingStockLedger(Func<string, StockUse, int> count) =>
            this.count = count ?? throw new ArgumentNullException(nameof(count));

        // Scans already have the owning inventory's on-hand count. Reservation commands always read it from count.
        public int Available(string item, int onHand, StockUse use = StockUse.Usable) =>
            item != null && reserved.TryGetValue((item, use), out int held) ? onHand - held : onHand;

        public bool TryReserve(string owner, string item, int units, out Ticket ticket, StockUse use = StockUse.Usable)
        {
            ticket = default;
            if (!CanReserveFor(owner) || !CanHold(item, units, use)) return false;
            var items = new StockLoad();
            items.Add(item, units);
            ChangeReserved(item, units, use);
            ticket = Register(owner, items, false, use);
            return true;
        }

        public bool TryReserve(string owner, StockLoad requirements, out Ticket ticket)
        {
            ticket = default;
            if (!CanReserveFor(owner)) return false; // A fluid-only recipe holds output space without any solid inputs.
            for (int i = 0; i < requirements.StackCount; i++)
            {
                var row = requirements.StackAt(i);
                if (!CanHold(row.item, row.units, StockUse.Usable)) return false;
            }
            for (int i = 0; i < requirements.StackCount; i++)
            {
                var row = requirements.StackAt(i);
                ChangeReserved(row.item, row.units, StockUse.Usable);
            }
            ticket = Register(owner, requirements, true, StockUse.Usable);
            return true;
        }

        private bool CanReserveFor(string owner) => !string.IsNullOrWhiteSpace(owner) && !claims.ContainsKey(owner);
        private bool CanHold(string item, int units, StockUse use) =>
            !string.IsNullOrWhiteSpace(item) && units > 0 && units <= Available(item, count(item, use), use);

        private Ticket Register(string owner, StockLoad items, bool fixedRequirements, StockUse use)
        {
            long sequence = ++nextSequence;
            claims.Add(owner, new Claim { Items = items, Sequence = sequence, Fixed = fixedRequirements, Use = use });
            return new Ticket(this, owner, sequence);
        }

        private bool TryGet(Ticket ticket, out Claim claim)
        {
            claim = default;
            return ReferenceEquals(ticket.Source, this) && claims.TryGetValue(ticket.Owner, out claim) &&
                   claim.Sequence == ticket.Sequence && !claim.Committing;
        }

        internal bool HoldsExactly(Ticket ticket, string item, int units)
        {
            if (!TryGet(ticket, out var claim) || claim.Expired || claim.Items.StackCount != 1) return false;
            var held = claim.Items.StackAt(0);
            return held.item == item && held.units == units;
        }

        public bool TryExtend(Ticket ticket, string item, int units)
        {
            if (!TryGet(ticket, out var claim) || claim.Expired || claim.Fixed || !CanHold(item, units, claim.Use)) return false;
            claim.Items.Add(item, units);
            ChangeReserved(item, units, claim.Use);
            claims[ticket.Owner] = claim;
            return true;
        }

        internal StockReservationState State(Ticket ticket) => TryGet(ticket, out var claim)
            ? claim.Expired ? StockReservationState.Expired : StockReservationState.Held : StockReservationState.Closed;
        internal StockUse Use(Ticket ticket) => TryGet(ticket, out var claim) ? claim.Use : StockUse.Usable;
        internal bool TryRead(Ticket ticket, out StockLoad items, out StockUse use)
        {
            items = default; use = default;
            if (!TryGet(ticket, out var claim) || claim.Expired) return false;
            items = claim.Items; use = claim.Use; return true;
        }
        internal bool Invalidate(Ticket ticket)
        {
            if (!TryGet(ticket, out var claim) || claim.Expired) return false;
            Free(claim.Items, claim.Use); claim.Expired = true; claims[ticket.Owner] = claim; return true;
        }
        public bool TryRelease(Ticket ticket)
        {
            if (!TryGet(ticket, out var claim)) return false;
            claims.Remove(ticket.Owner);
            if (!claim.Expired) Free(claim.Items, claim.Use);
            return true;
        }

        public bool TryConsume(Ticket ticket, Func<bool> commit, out StockLoad items)
        {
            items = default;
            if (!TryGet(ticket, out var claim) || claim.Expired) return false;
            if (!Commit(ticket, ref claim, commit, commit == null ? null : InvokeCommit)) return false;
            items = Finish(ticket, claim);
            return true;
        }

        private static readonly Func<Func<bool>, bool> InvokeCommit = callback => callback();
        private bool Commit<T>(Ticket ticket, ref Claim claim, T context, Func<T, bool> commit)
        {
            if (commit != null)
            {
                claim.Committing = true;
                claims[ticket.Owner] = claim;
                try { if (!commit(context)) return false; }
                finally { claim.Committing = false; claims[ticket.Owner] = claim; }
            }
            return true;
        }

        public bool TryCollect(Ticket ticket, InventoryAllowance capacity, out StockLoad items)
            => TryCollect<object>(ticket, capacity, out items, null, null);

        internal bool TryCollect<T>(Ticket ticket, InventoryAllowance capacity, out StockLoad items, T context, Func<T, bool> commit)
        {
            items = default;
            if (!TryGet(ticket, out var claim) || claim.Expired) return false;
            for (int i = 0; i < claim.Items.StackCount; i++)
            {
                var row = claim.Items.StackAt(i);
                if (!capacity.TryInclude(row.item, row.units)) return false;
            }
            if (!Commit(ticket, ref claim, context, commit)) return false;
            items = Finish(ticket, claim);
            return true;
        }

        internal bool TryCollectPortion(Ticket ticket, string item, int units, InventoryAllowance capacity)
        {
            if (!TryGet(ticket, out var claim) || claim.Expired || claim.Fixed || claim.Items.StackCount != 1 || units <= 0) return false;
            var held = claim.Items.StackAt(0);
            if (held.item != item || units > held.units || !capacity.TryInclude(item, units)) return false;
            if (units == held.units) claims.Remove(ticket.Owner);
            else
            {
                claim.Items.Add(item, -units);
                claims[ticket.Owner] = claim;
            }
            ChangeReserved(item, -units, claim.Use);
            return true;
        }

        private StockLoad Finish(Ticket ticket, Claim claim)
        {
            claims.Remove(ticket.Owner);
            Free(claim.Items, claim.Use);
            return claim.Items;
        }

        private void Free(StockLoad items, StockUse use)
        {
            for (int i = 0; i < items.StackCount; i++)
            {
                var row = items.StackAt(i);
                ChangeReserved(row.item, -row.units, use);
            }
        }

        private void ChangeReserved(string item, int delta, StockUse use)
        {
            reserved.TryGetValue((item, use), out int previous);
            int next = previous + delta;
            if (next < 0) throw new InvalidOperationException("Released stock reservation more than once.");
            if (next == 0) reserved.Remove((item, use)); else reserved[(item, use)] = next;
        }
    }
}
