using System;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Construction
{
    public interface IFilteredProductDestination
    {
        Predicate<ItemInstanceView> ProductFilter { get; }
    }
    // The source keeps its stock private and issues a claim for the requested purpose.
    public interface IWorkStockSource : IHaulSource<PickupReservation>
    {
        string Id { get; }
        WorkArea Area { get; }
        InventorySnapshot Inventory { get; }
        int Available(string item, StockUse use);
    }

    // Additional finite sources feed the same warehouse replenishment jobs.
    public interface IWorkSupplyDirectory
    {
        long Revision { get; }
        int CountFor(string item);
        IWorkStockSource Read(int index);
        bool TryGet(string id, out IWorkStockSource source);
    }

    public readonly struct DeliveryWorkOffer
    {
        public IWorkDeliveryDestination Destination { get; }
        public string Item { get; }
        public int Available { get; }
        public double UnfilledFraction { get; }
        public DeliveryWorkOffer(IWorkDeliveryDestination destination, string item, int available, double unfilledFraction = 1)
        { Destination = destination; Item = item; Available = available; UnfilledFraction = unfilledFraction; }
    }

    // The provider owns target quantities, inbound capacity and restoring the same destination.
    public interface IReplenishmentWork
    {
        System.Collections.Generic.IReadOnlyList<(string kind, StockUse use)> DeliveryKinds { get; }
        int DemandCount { get; }
        DeliveryWorkOffer ReadDemand(int index);
        DeliveryWorkOffer? FindOffer(string id, string item, StockUse use = StockUse.Usable);
        int RetainedStock(string id, string item);
        int FreeReturnSpace(string storeId, int remainingCapacity, string exceptWorker);
        void BindReturningLoads(Func<string, string, string, (long matching, long total)> readLoads);
        event Action Changed;
    }
}
