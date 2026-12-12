using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    public sealed partial class StockInventory
    {
        // The instance ledger owns the identities. Storage owns the same unit/mass budget as counted stock.
        private int instanceUnits, incomingInstanceUnits;
        private long instanceGrams, incomingInstanceGrams;
        private ItemInstances instanceOwner;
        private string instanceContainer;
        internal bool CanBindInstances(ItemInstances owner, string key) => instanceOwner == null || ReferenceEquals(owner, instanceOwner) && key == instanceContainer;
        internal void BindInstances(ItemInstances owner, string key)
        {
            if (!CanBindInstances(owner, key))
                throw new InvalidOperationException("Inventory is already owned by an individual item ledger.");
            instanceOwner = owner; instanceContainer = key;
        }
        internal void UnbindInstances(ItemInstances owner)
        {
            if (!ReferenceEquals(owner, instanceOwner) || instanceUnits != 0 || incomingInstanceUnits != 0) throw new InvalidOperationException("Cannot detach occupied individual inventory.");
            instanceOwner = null; instanceContainer = null;
        }
        public int ProductAvailable(string item, double minimumCondition = 0) => string.IsNullOrWhiteSpace(item) ? 0 :
            minimumCondition > 0 && instanceOwner?.IsIndividualProduct(item) == true
                ? instanceOwner.AvailableProduct(instanceContainer, item, minimumCondition) : ReadProductStock(item).Available;
        public int FreeProductUnits(string item, double capacityFactor = 1)
        {
            if (string.IsNullOrWhiteSpace(item)) return 0;
            bool physical = RequiresIdentity?.Invoke(item) == true || instanceOwner?.IsIndividualProduct(item) == true;
            return physical ? instanceOwner == null ? 0 : RemainingLoad(capacityFactor).FreeInstancesFor(item)
                : RemainingLoad(capacityFactor).FreeUnitsFor(item);
        }
        private bool TryTransferProductTo(StockInventory receiver, string item, int units, double capacityFactor, double minimumCondition)
        {
            if (receiver == null || ReferenceEquals(this, receiver) || string.IsNullOrWhiteSpace(item) || units <= 0) return false;
            bool physical = RequiresIdentity?.Invoke(item) == true || instanceOwner?.IsIndividualProduct(item) == true;
            if (!physical) return TryTransferTo(receiver, item, units, capacityFactor);
            return instanceOwner != null && ReferenceEquals(instanceOwner, receiver.instanceOwner) &&
                instanceOwner.TryTransferFreeProduct(instanceContainer, receiver.instanceContainer, item, units, capacityFactor, minimumCondition);
        }
        internal bool AllowsOutput(string item) => RequiresIdentity?.Invoke(item) == true
            ? instanceOwner != null && RemainingLoad(empty: true).FreeInstancesFor(item) > 0
            : RemainingLoad(empty: true).FreeUnitsFor(item) > 0;
        private void AddOutputUnits(string item, int units, List<string> created)
        {
            if (RequiresIdentity?.Invoke(item) != true) { AddUnits(item, units); return; }
            for (int i = 0; i < units; i++)
                created.Add(instanceOwner.CreateProductionOutput(instanceContainer, item));
        }
        public int IndividualCount => instanceUnits;
        public void CollectIndividualItems(List<ItemInstanceView> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            output.Clear();
            if (instanceUnits > 0) instanceOwner.Collect(instanceContainer, output);
        }
        internal bool HasIncomingInstanceClaims => incomingInstanceUnits != 0;
        internal int InstanceUnitMass(string item) => MassGrams?.Invoke(item) ?? 1;
        internal bool CanReceiveInstance(string item, double factor = 1) => RemainingLoad(factor).TryIncludeInstance(item);
        internal bool CanReceiveHeldInstance(string item, double factor) =>
            new InventoryAllowance(Capacity, Total + reservedGrowth + incomingInstanceUnits - 1,
                UsedGrams + incomingInstanceGrams - InstanceUnitMass(item), factor, MassGrams, acceptedItem, acceptsItem, RequiresIdentity).TryIncludeInstance(item);
        internal bool HoldInstanceSpace(string item, double factor = 1)
        {
            if (!CanReceiveInstance(item, factor)) return false;
            RestoreInstanceSpace(item);
            return true;
        }
        internal void RestoreInstanceSpace(string item)
        { incomingInstanceUnits++; incomingInstanceGrams += InstanceUnitMass(item); }
        internal void ReleaseInstanceSpace(string item)
        {
            if (incomingInstanceUnits <= 0) throw new InvalidOperationException("Lost incoming instance space.");
            incomingInstanceUnits--; incomingInstanceGrams -= InstanceUnitMass(item);
        }
        internal void AttachInstance(string item) { instanceUnits++; instanceGrams += InstanceUnitMass(item); }
        internal void DetachInstance(string item)
        {
            if (instanceUnits <= 0) throw new InvalidOperationException("Lost physical instance occupancy.");
            instanceUnits--; instanceGrams -= InstanceUnitMass(item);
        }
        internal void InstanceChanged() => NotifyContentsChanged();
        internal void InstanceReservationChanged() => Notify();
        internal void InstanceTransferred(StockInventory receiver) => NotifyTransfer(receiver);
    }
    public sealed partial class ItemInstances
    {
        public bool IsIndividualProduct(string item) => !string.IsNullOrWhiteSpace(item) && individual(item);

        public int AvailableProduct(string container, string item, double minimumCondition = 0)
        {
            if (!double.IsFinite(minimumCondition) || minimumCondition < 0 || minimumCondition > 1) throw new ArgumentOutOfRangeException(nameof(minimumCondition));
            int count = 0;
            foreach (var entry in entries.Values)
                if (entry.Container == container && entry.Item == item && entry.ReservedBy == null && entry.Condition > 0 && entry.Condition >= minimumCondition && entry.Preservation?.Spoiled != true) count++;
            return count;
        }

        // This synchronous ledger command validates the whole batch before changing any identity.
        // No observer runs between validation and the completed transfer.
        internal bool TryTransferFreeProduct(string source, string destination, string item, int units, double capacityFactor, double minimumCondition = 0)
        {
            if (!double.IsFinite(minimumCondition) || minimumCondition < 0 || minimumCondition > 1 || source == null || destination == null || source == destination || units <= 0 || !individual(item) ||
                !containers.TryGetValue(source, out var sender) || !containers.TryGetValue(destination, out var receiver) ||
                units > receiver.RemainingLoad(capacityFactor).FreeInstancesFor(item)) return false;
            var selected = new List<Entry>();
            foreach (var entry in entries.Values)
            {
                if (entry.Container != source || entry.Item != item || entry.ReservedBy != null || entry.Condition <= 0 || entry.Condition < minimumCondition ||
                    entry.Preservation?.Spoiled == true || entry.Preservation != null && !entry.Preservation.CanMove(receiver)) continue;
                selected.Add(entry);
                if (selected.Count == units) break;
            }
            if (selected.Count != units) return false;
            foreach (var entry in selected)
            {
                entry.Preservation?.Move(receiver);
                sender.DetachInstance(item); receiver.AttachInstance(item); entry.Container = destination;
            }
            Revision++;
            sender.InstanceTransferred(receiver);
            foreach (var entry in selected) Publish(entry);
            return true;
        }
    }

}
