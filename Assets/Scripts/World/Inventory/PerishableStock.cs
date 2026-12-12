using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    // One object per physical batch, not per unit. References stay stable while reservation shares exist.
    internal sealed class StockLot
    {
        internal readonly long Id;
        internal readonly string Item;
        internal int Units, Reserved;
        internal bool Spoiled;
        internal double Threshold;
        internal StockLifecycle.Exposure Exposure;
        internal FoodExposure[] FoodExposures = Array.Empty<FoodExposure>();
        internal StockLot(long id, string item, int units, bool spoiled, double threshold, StockLifecycle.Exposure exposure)
        { Id = id; Item = item; Units = units; Spoiled = spoiled; Threshold = threshold; Exposure = exposure; }
    }

    internal sealed class PerishableStock : PreservationDeadline
    {
        private readonly struct Share
        {
            internal readonly StockLot Lot;
            internal readonly int Units;
            internal Share(StockLot lot, int units) { Lot = lot; Units = units; }
        }
        private sealed class Hold
        {
            internal readonly OutgoingStockLedger.Ticket Ticket;
            internal readonly List<Share> Shares = new();
            internal Hold(OutgoingStockLedger.Ticket ticket) => Ticket = ticket;
        }
        private readonly StockInventory owner;
        private readonly StockLifecycle life;
        private readonly Dictionary<string, List<StockLot>> items = new(StringComparer.Ordinal);
        private readonly Dictionary<long, Hold> holds = new();
        private readonly List<OutgoingStockLedger.Ticket> invalidated = new();
        private string context;
        private bool attached;
        internal int LotCount { get; private set; }
        internal int SpoiledUnits
        {
            get
            {
                int total = 0;
                foreach (var lots in items.Values)
                    foreach (var lot in lots) if (IsSpoiled(lot)) total = checked(total + lot.Units);
                return total;
            }
        }

        internal PerishableStock(StockInventory owner, StockLifecycle life, string context)
        { this.owner = owner; this.life = life; this.context = context; }

        internal int Count(string item, StockUse use, bool freeOnly = false)
        {
            if (!items.TryGetValue(item, out var lots)) return 0;
            int total = 0;
            for (int i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (IsSpoiled(lot) == (use == StockUse.Disposal)) total += lot.Units - (freeOnly ? lot.Reserved : 0);
            }
            return total;
        }
        private bool IsSpoiled(StockLot lot)
        {
            if (lot.Spoiled) return true;
            double remaining = lot.Threshold - lot.Exposure.At(life.Now);
            // If the next representable clock instant is already the deadline, expiry must settle now.
            return remaining <= 0 || lot.Exposure.Rate > 0 && life.Now + remaining / lot.Exposure.Rate <= life.Now;
        }
        internal IReadOnlyList<FoodExposure> ReadFoodExposures(int index)
        {
            if ((uint)index >= (uint)LotCount) throw new ArgumentOutOfRangeException(nameof(index));
            foreach (var lots in items.Values)
            {
                if (index >= lots.Count) { index -= lots.Count; continue; }
                return Array.AsReadOnly(lots[index].FoodExposures);
            }
            throw new InvalidOperationException("Lost food lot.");
        }
        internal IReadOnlyList<FoodExposureDose> ReadFoodExposures(OutgoingStockLedger.Ticket ticket)
        {
            if (!holds.TryGetValue(ticket.Sequence,out var hold)) return Array.Empty<FoodExposureDose>();
            var totals=new SortedDictionary<string,double>(StringComparer.Ordinal);
            foreach(var share in hold.Shares)
                foreach(var exposure in share.Lot.FoodExposures)
                {
                    totals.TryGetValue(exposure.Pathogen,out double prior);
                    double dose=prior+exposure.DosePerUnit*share.Units;
                    if(!double.IsFinite(dose)) throw new OverflowException("Reserved food exposure exceeds a finite dose.");
                    totals[exposure.Pathogen]=dose;
                }
            var result=new FoodExposureDose[totals.Count];int i=0;
            foreach(var pair in totals)result[i++]=new FoodExposureDose(pair.Key,pair.Value);
            return Array.AsReadOnly(result);
        }
        internal bool TryMarkFoodExposure(string item,int units,FoodExposure[] exposures)
        {
            if(!items.TryGetValue(item,out var lots))return false;
            var newest=new List<StockLot>(lots);newest.Sort((a,b)=>b.Id.CompareTo(a.Id));
            var selected=new List<(StockLot lot,int units,FoodExposure[] values)>();int remaining=units;
            foreach(var lot in newest)
            {
                int take=Math.Min(remaining,lot.Units);
                if(IsSpoiled(lot) || take>lot.Units-lot.Reserved ||
                    !FoodExposureValues.TryAdd(lot.FoodExposures,exposures,out var values))return false;
                selected.Add((lot,take,values));remaining-=take;if(remaining==0)break;
            }
            if(remaining!=0)return false;
            if(exposures.Length==0)return true;
            foreach(var part in selected)
            {
                var lot=part.lot;
                if(part.units==lot.Units)lot.FoodExposures=part.values;
                else
                {
                    long id=life.NextLot();life.RegisterLot(id);
                    var split=new StockLot(id,item,part.units,lot.Spoiled,lot.Threshold,lot.Exposure){FoodExposures=part.values};
                    lot.Units-=part.units;lots.Insert(lots.IndexOf(lot)+1,split);LotCount++;
                }
            }
            life.Schedule(this);return true;
        }
        internal StockLotSnapshot Read(int index)
        {
            if ((uint)index >= (uint)LotCount) throw new ArgumentOutOfRangeException(nameof(index));
            foreach (var lots in items.Values)
            {
                if (index >= lots.Count) { index -= lots.Count; continue; }
                var lot = lots[index]; bool spoiled = IsSpoiled(lot);
                double remaining = spoiled ? 0 : Math.Max(0, lot.Threshold - lot.Exposure.At(life.Now));
                return new StockLotSnapshot(lot.Id, lot.Item, lot.Units, lot.Reserved, spoiled,
                    Math.Clamp(remaining / lot.Exposure.Definition.Lifetime, 0, 1),
                    spoiled ? 0 : lot.Exposure.Rate > 0 ? remaining / lot.Exposure.Rate : double.PositiveInfinity);
            }
            throw new InvalidOperationException("Lost physical food lot.");
        }
        internal void AddFresh(string item, int units)
        {
            var profile = life.Definition(item); if (profile == null) return;
            Receive(item, units, false, profile.Lifetime, life.NextLot()); life.Schedule(this);
        }
        internal void AddRestored(SavedStockLot row)
        {
            Receive(row.item, row.units, row.spoiled, life.Definition(row.item).Lifetime * row.remaining / 1000, row.id, false, FoodExposureValues.Restore(row.exposures));
            life.Schedule(this);
        }
        private void Receive(string item, int units, bool spoiled, double remaining, long id, bool merge = true, FoodExposure[] foodExposures = null)
        {
            foodExposures ??= Array.Empty<FoodExposure>();
            var exposure = life.Group(context, life.Definition(item));
            if (!attached) { life.Attach(this, context); attached = true; }
            double threshold = exposure.At(life.Now) + Math.Max(0, remaining);
            if (!items.TryGetValue(item, out var lots)) items.Add(item, lots = new List<StockLot>());
            // Only unreserved equal-age lots can merge; an outstanding share never changes identity.
            for (int i = 0; merge && i < lots.Count; i++)
            {
                var lot = lots[i];
                if (lot.Reserved == 0 && lot.Spoiled == spoiled && FoodExposureValues.Same(lot.FoodExposures, foodExposures) && (spoiled || lot.Threshold == threshold))
                {
                    // A fresh receipt must remain newer than already reserved/contaminated lots.
                    // Only unreserved lots merge, so replacing this identity cannot invalidate a share.
                    int combined = checked(lot.Units + units);
                    life.ForgetLot(lot.Id);
                    life.RegisterLot(id);
                    lots[i] = new StockLot(id, item, combined, spoiled, threshold, exposure) { FoodExposures = foodExposures };
                    return;
                }
            }
            life.RegisterLot(id);
            var added = new StockLot(id, item, units, spoiled, threshold, exposure) { FoodExposures = foodExposures };
            int index = lots.Count;
            while (index > 0 && lots[index - 1].Threshold > threshold) index--;
            lots.Insert(index, added); LotCount++;
        }
        internal void HoldStock(OutgoingStockLedger.Ticket ticket, StockLoad load, StockUse use)
        {
            Hold hold = null;
            for (int i = 0; i < load.StackCount; i++)
            {
                var row = load.StackAt(i);
                if (life.Definition(row.item) == null) continue;
                hold ??= new Hold(ticket);
                Select(row.item, row.units, use, hold.Shares, true);
            }
            if (hold != null) holds.Add(ticket.Sequence, hold);
        }
        internal void ExtendHold(OutgoingStockLedger.Ticket ticket, string item, int units, StockUse use)
        {
            if (life.Definition(item) == null) return;
            if (!holds.TryGetValue(ticket.Sequence, out var hold)) holds.Add(ticket.Sequence, hold = new Hold(ticket));
            Select(item, units, use, hold.Shares, true);
        }
        private void Select(string item, int units, StockUse use, List<Share> selected, bool reserve)
        {
            if (!items.TryGetValue(item, out var lots)) throw new InvalidOperationException("A food quantity has no lot.");
            for (int i = 0; i < lots.Count && units > 0; i++)
            {
                var lot = lots[i];
                if (IsSpoiled(lot) != (use == StockUse.Disposal)) continue;
                int take = Math.Min(units, lot.Units - lot.Reserved);
                if (take <= 0) continue;
                selected.Add(new Share(lot, take)); if (reserve) lot.Reserved += take; units -= take;
            }
            if (units != 0) throw new InvalidOperationException("A food claim exceeded usable unreserved lots.");
        }
        internal void Release(OutgoingStockLedger.Ticket ticket)
        {
            if (!holds.Remove(ticket.Sequence, out var hold)) return;
            for (int i = 0; i < hold.Shares.Count; i++) hold.Shares[i].Lot.Reserved -= hold.Shares[i].Units;
        }
        internal bool Holds(OutgoingStockLedger.Ticket ticket) => holds.ContainsKey(ticket.Sequence);
        internal void Retire()
        {
            if (holds.Count != 0) throw new InvalidOperationException("Cannot retire reserved food.");
            foreach (var lots in items.Values) foreach (var lot in lots) life.ForgetLot(lot.Id);
            items.Clear(); LotCount = 0;
            if (attached) { life.Detach(this, context); attached = false; }
        }
        // Same-SKU recipe returns never create young replacements for their original food.
        // Genuine new products (different SKU or no food input) start their own lifetime.
        internal void Exchange(StockLoad inputs, StockLoad outputs, int times, OutgoingStockLedger.Ticket? ticket)
        {
            Hold hold = null;
            if (ticket.HasValue) holds.Remove(ticket.Value.Sequence, out hold);
            for (int i = 0; i < inputs.StackCount; i++)
            {
                var input = inputs.StackAt(i);
                if (life.Definition(input.item) == null) continue;
                int original = checked(input.units * times), returned = checked(outputs.UnitsOf(input.item) * times);
                int consumed = Math.Max(0, original - returned);
                double oldestRemaining = double.PositiveInfinity;
                FoodExposure[] inherited = Array.Empty<FoodExposure>();
                if (returned > original)
                {
                    var shares = new List<Share>();
                    if (ticket.HasValue && hold != null)
                    { foreach (var share in hold.Shares) if (share.Lot.Item == input.item) shares.Add(share); }
                    else Select(input.item, original, StockUse.Usable, shares, false);
                    var totals = new SortedDictionary<string,double>(StringComparer.Ordinal);
                    foreach (var share in shares) foreach (var exposure in share.Lot.FoodExposures)
                    { totals.TryGetValue(exposure.Pathogen,out double before); totals[exposure.Pathogen] = before + exposure.DosePerUnit * ((double)share.Units / original); }
                    inherited = new FoodExposure[totals.Count]; int e = 0;
                    foreach (var pair in totals) inherited[e++] = new FoodExposure(pair.Key, pair.Value);
                }
                if (ticket.HasValue)
                {
                    if (hold == null) throw new InvalidOperationException("Lost food shares on an approved exchange.");
                    int found = 0;
                    for (int j = 0; j < hold.Shares.Count; j++)
                    {
                        var share = hold.Shares[j];
                        if (share.Lot.Item != input.item) continue;
                        found += share.Units;
                        oldestRemaining = Math.Min(oldestRemaining, Math.Max(0, share.Lot.Threshold - share.Lot.Exposure.At(life.Now)));
                        share.Lot.Reserved -= share.Units;
                        int remove = Math.Min(consumed, share.Units);
                        if (remove > 0) Remove(share.Lot, remove);
                        consumed -= remove;
                    }
                    if (found != original || consumed != 0) throw new InvalidOperationException("Food exchange shares disagree with the approved input.");
                }
                else
                {
                    if (returned > original)
                        foreach (var lot in items[input.item])
                            if (!IsSpoiled(lot) && lot.Units > lot.Reserved)
                            { oldestRemaining = Math.Max(0, lot.Threshold - lot.Exposure.At(life.Now)); break; }
                    if (consumed > 0) TakeFree(input.item, consumed, StockUse.Usable);
                }
                if (returned > original)
                {
                    if (!double.IsFinite(oldestRemaining)) throw new InvalidOperationException("A returned food output has no original age.");
                    Receive(input.item, returned - original, false, oldestRemaining, life.NextLot(), foodExposures: inherited);
                }
            }
            for (int i = 0; i < outputs.StackCount; i++)
            {
                var output = outputs.StackAt(i);
                if (life.Definition(output.item) != null && inputs.UnitsOf(output.item) == 0)
                    AddFresh(output.item, checked(output.units * times));
            }
            life.Schedule(this);
        }
        internal void TransferHeld(OutgoingStockLedger.Ticket ticket, PerishableStock receiver, string item = null, int units = int.MaxValue)
        {
            if (!holds.TryGetValue(ticket.Sequence, out var hold)) return;
            for (int i = 0; i < hold.Shares.Count && units > 0;)
            {
                var share = hold.Shares[i];
                if (item != null && share.Lot.Item != item) { i++; continue; }
                int take = Math.Min(units, share.Units);
                share.Lot.Reserved -= take; Move(share.Lot, take, receiver); units -= take;
                if (take == share.Units) hold.Shares.RemoveAt(i);
                else { hold.Shares[i] = new Share(share.Lot, share.Units - take); i++; }
            }
            if (hold.Shares.Count == 0) holds.Remove(ticket.Sequence);
            life.Schedule(this); life.Schedule(receiver);
        }
        internal void TakeFree(string item, int units, StockUse use, PerishableStock receiver = null)
        {
            if (life.Definition(item) == null) return;
            var lots = items[item];
            for (int i = 0; i < lots.Count && units > 0;)
            {
                var lot = lots[i];
                if (IsSpoiled(lot) != (use == StockUse.Disposal)) { i++; continue; }
                int take = Math.Min(units, lot.Units - lot.Reserved);
                if (take <= 0) { i++; continue; }
                if (receiver == null) Remove(lot, take); else Move(lot, take, receiver);
                units -= take; if (lot.Units > 0) i++;
            }
            if (units != 0) throw new InvalidOperationException("Food withdrawal exceeded its physical lots.");
            life.Schedule(this); if (receiver != null) life.Schedule(receiver);
        }
        private void Move(StockLot lot, int units, PerishableStock receiver)
        {
            double remaining = Math.Max(0, lot.Threshold - lot.Exposure.At(life.Now));
            bool spoiled = IsSpoiled(lot);
            long id = units == lot.Units ? lot.Id : life.NextLot();
            var foodExposures = lot.FoodExposures;
            Remove(lot, units); receiver.Receive(lot.Item, units, spoiled, remaining, id, false, foodExposures);
        }
        private void Remove(StockLot lot, int units)
        {
            lot.Units -= units;
            if (lot.Units != 0) return;
            life.ForgetLot(lot.Id);
            var lots = items[lot.Item]; lots.Remove(lot); LotCount--;
            if (lots.Count == 0) items.Remove(lot.Item);
            if (LotCount == 0 && attached) { life.Detach(this, context); attached = false; }
        }
        internal void Relocate(string destination)
        {
            if (attached) life.Detach(this, context);
            context = destination;
            foreach (var lots in items.Values)
                for (int i = 0; i < lots.Count; i++)
                {
                    var lot = lots[i]; double remaining = Math.Max(0, lot.Threshold - lot.Exposure.At(life.Now));
                    lot.Spoiled = IsSpoiled(lot); lot.Exposure = life.Group(context, lot.Exposure.Definition);
                    lot.Threshold = lot.Exposure.At(life.Now) + remaining;
                }
            if (attached) life.Attach(this, context);
            life.Schedule(this);
        }
        internal override void RefreshDeadline()
        {
            double due = double.PositiveInfinity;
            foreach (var lots in items.Values)
                for (int i = 0; i < lots.Count; i++)
                {
                    var lot = lots[i];
                    if (lot.Spoiled) continue;
                    double remaining = lot.Threshold - lot.Exposure.At(life.Now);
                    double candidate = remaining <= 0 ? life.Now : lot.Exposure.Rate > 0 ? life.Now + remaining / lot.Exposure.Rate : double.PositiveInfinity;
                    due = Math.Min(due, candidate);
                }
            NextDue = due;
        }
        internal override void Expire()
        {
            bool changed = false;
            foreach (var lots in items.Values)
                for (int i = 0; i < lots.Count; i++)
                    if (!lots[i].Spoiled && IsSpoiled(lots[i])) { lots[i].Spoiled = true; changed = true; }
            if (!changed) return;
            invalidated.Clear();
            foreach (var hold in holds.Values)
                for (int i = 0; i < hold.Shares.Count; i++)
                    if (hold.Shares[i].Lot.Spoiled && owner.ReservationUse(hold.Ticket) == StockUse.Usable)
                    { invalidated.Add(hold.Ticket); break; }
            for (int i = 0; i < invalidated.Count; i++) owner.InvalidateFoodReservation(invalidated[i]);
            invalidated.Clear(); life.NotifyExpiry(owner);
        }
    }
}
