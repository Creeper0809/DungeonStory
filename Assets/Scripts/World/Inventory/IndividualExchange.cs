using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    public sealed partial class ItemInstances
    {
        private sealed class Creation
        {
            internal string Container, Item, Owner;
            internal double CapacityFactor;
            internal bool Committing;
        }
        private readonly Dictionary<long, Creation> creations = new();

        // The callback changes only its owner's prepared business state. It must not mutate
        // inventory, advance its clock, or publish observers. False/exception retains this claim.
        internal bool ConsumeIf(string id, long claim, Func<bool> commit)
        {
            if (commit == null || !FindClaim(id, claim, out var entry) || entry.DisposalClaim ||
                entry.Condition <= 0 || entry.Preservation?.Spoiled == true || entry.Destination != null ||
                !containers.TryGetValue(entry.Container, out var stock)) return false;
            entry.Committing = true;
            try { if (!commit()) return false; }
            finally { entry.Committing = false; }
            entry.Preservation?.Detach();
            entries.Remove(id); stock.DetachInstance(entry.Item);
            entry.ReservedBy = entry.Destination = null; entry.Claim = 0;
            Revision++; stock.InstanceChanged(); Publish(entry); return true;
        }

        public bool TryReserveCreation(string container, string item, string owner, out ItemCreationReservation reservation, double capacityFactor = 1)
        {
            reservation = default;
            if (string.IsNullOrWhiteSpace(owner) || container == null || string.IsNullOrWhiteSpace(item) ||
                !individual(item) || !containers.TryGetValue(container, out var stock) || !CanPreserve(stock, item) ||
                !stock.HoldInstanceSpace(item, capacityFactor)) return false;
            long ticket = ++sequence;
            creations.Add(ticket, new Creation { Container = container, Item = item, Owner = owner, CapacityFactor = capacityFactor });
            reservation = new ItemCreationReservation(this, ticket);
            Revision++; stock.InstanceReservationChanged(); return true;
        }

        internal bool ReleaseCreation(long ticket)
        {
            if (!creations.TryGetValue(ticket, out var pending) || pending.Committing ||
                !containers.TryGetValue(pending.Container, out var stock)) return false;
            stock.ReleaseInstanceSpace(pending.Item); creations.Remove(ticket);
            Revision++; stock.InstanceReservationChanged(); return true;
        }

        internal bool CreationIsUsable(long ticket, double capacityFactor) =>
            creations.TryGetValue(ticket, out var pending) && !pending.Committing && individual(pending.Item) &&
            containers.TryGetValue(pending.Container, out var stock) && CanPreserve(stock, pending.Item) &&
            stock.CanReceiveHeldInstance(pending.Item, pending.CapacityFactor) &&
            stock.CanReceiveHeldInstance(pending.Item, capacityFactor);

        internal bool CreateIf(long ticket, Func<string, bool> commit, out string id, out ItemInstanceReservation claim, double capacityFactor)
        {
            id = null; claim = default;
            if (commit == null || !CreationIsUsable(ticket, capacityFactor)) return false;
            var pending = creations[ticket];
            var stock = containers[pending.Container];
            var entry = new Entry { Id = Guid.NewGuid().ToString("N"), Item = pending.Item, Container = pending.Container,
                Condition = 1, ReservedBy = pending.Owner, Claim = ++sequence };
            // Prepare preservation before calling business code, so its validation cannot fail
            // after that code commits. An unsuccessful callback removes the prepared deadline.
            InitializePreservation(entry, stock, null);
            pending.Committing = true;
            bool committed = false;
            try { committed = commit(entry.Id); }
            finally
            {
                pending.Committing = false;
                if (!committed) entry.Preservation?.Detach();
            }
            if (!committed) return false;
            stock.ReleaseInstanceSpace(pending.Item); creations.Remove(ticket);
            entries.Add(entry.Id, entry); stock.AttachInstance(entry.Item);
            id = entry.Id; claim = new ItemInstanceReservation(this, entry.Id, entry.Claim);
            Revision++; stock.InstanceChanged(); Publish(entry); return true;
        }
    }

    public readonly struct ItemCreationReservation
    {
        private readonly ItemInstances items;
        private readonly long ticket;
        internal ItemCreationReservation(ItemInstances items, long ticket) { this.items = items; this.ticket = ticket; }
        public bool IsUsable(double capacityFactor) => items != null && items.CreationIsUsable(ticket, capacityFactor);
        public bool TryCreateIf(Func<string, bool> commit, out string id, out ItemInstanceReservation claim, double capacityFactor = 1)
        {
            id = null; claim = default;
            return items != null && items.CreateIf(ticket, commit, out id, out claim, capacityFactor);
        }
        public bool Release() => items != null && items.ReleaseCreation(ticket);
    }
}
