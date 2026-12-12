using System;

namespace DungeonStory.World.Inventory
{
    public sealed partial class ItemInstances
    {
        private PerishabilityDefinition PreservationDefinition(string item, StockInventory stock) => preservation?.Invoke(item) ?? stock.Lifecycle?.Definition(item);
        private bool CanPreserve(StockInventory stock, string item) => PreservationDefinition(item, stock) == null || stock.Lifecycle != null;
        private void ValidatePreservation(SavedItemInstance row, StockInventory stock)
        {
            var definition = PreservationDefinition(row.item, stock);
            if (row.hasPreservation != (definition != null) || !row.hasPreservation && (row.spoiled || row.preservationRemaining != 0) ||
                definition != null && (stock.Lifecycle == null || !double.IsFinite(row.preservationRemaining) || row.preservationRemaining < 0 ||
                    row.preservationRemaining > definition.Lifetime || row.spoiled != (row.preservationRemaining == 0)))
                throw new ArgumentException("Invalid individual preservation: " + row.id);
        }
        private void InitializePreservation(Entry entry, StockInventory stock, SavedItemInstance saved)
        {
            var definition = PreservationDefinition(entry.Item, stock);
            if (definition == null) return;
            entry.Preservation = new IndividualPreservation(stock, definition, saved?.preservationRemaining ?? definition.Lifetime,
                saved?.spoiled == true, () => ExpirePreservedEntry(entry));
        }
        private void ExpirePreservedEntry(Entry entry)
        {
            var source = containers[entry.Container];
            if (entry.ReservedBy != null && !entry.DisposalClaim)
            {
                if (entry.Destination != null)
                {
                    var receiving = containers[entry.Destination];
                    receiving.ReleaseInstanceSpace(entry.Item);
                    source.Lifecycle.NotifyIndividualExpiry(receiving.InstanceReservationChanged);
                }
                entry.ExpiredClaim = entry.Claim;
                if (IsCarriedHaul(entry, source))
                {
                    // The usable claim expires. The same carrier now owes a physical waste drop.
                    entry.Claim = ++sequence;
                    entry.DisposalClaim = true;
                    source.TrackExpiredHaul(entry.Id);
                }
                else { entry.Claim = 0; entry.ReservedBy = entry.Destination = null; }
            }
            Revision++;
            source.Lifecycle.NotifyExpiry(source);
            source.Lifecycle.NotifyIndividualExpiry(() => Publish(entry));
        }
        internal void RelocatePreservation(string container, StockInventory stock)
        { foreach (var entry in entries.Values) if (entry.Container == container) entry.Preservation?.Move(stock); }
        internal StockReservationState ClaimState(string id, long claim) =>
            id != null && claim > 0 && entries.TryGetValue(id, out var entry)
                ? entry.Claim == claim && entry.ReservedBy != null ? StockReservationState.Held :
                    entry.ExpiredClaim == claim ? StockReservationState.Expired : StockReservationState.Closed
                : StockReservationState.Closed;
    }
}
