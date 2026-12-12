using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Trade
{
    // Only the composition and persistence layers receive the lifetime commands.
    public sealed class CaravanTrading
    {
        private sealed class PaymentPort : IInformationPayment
        {
            private readonly CaravanMarket market;
            private readonly Func<bool> canSettle;
            internal PaymentPort(CaravanMarket market, Func<bool> canSettle) { this.market = market; this.canSettle = canSettle; }
            public bool TryPay(string sourceId, int price, out string reason)
            {
                if (!canSettle()) { reason = "현재 정보를 정산할 수 없습니다."; return false; }
                return market.TryPayForInformation(sourceId, price, out reason);
            }
        }
        public CaravanMarket Market { get; }
        public IInformationPayment InformationPayments { get; }

        public CaravanTrading(OutboundShipments shipments, Func<long> shopRevenue, Func<bool> canEdit,
            Func<bool> underRaid, Predicate<CellCoord> canArrive, Func<CellCoord, string, int, bool> canUnload,
            Func<CellCoord, string, int, Inventory.StockReservation, bool> unload,
            Action<Inventory.StockInventory, Func<CellCoord?>, Inventory.SavedStockLot[]> bindStorage = null,
            Func<bool> canCompleteInformation = null)
        {
            Market = new CaravanMarket(shipments, shopRevenue, canEdit, underRaid, canArrive, canUnload, unload, bindStorage);
            InformationPayments = new PaymentPort(Market, () => canEdit() || canCompleteInformation?.Invoke() == true);
        }

        public void Configure(IReadOnlyList<CaravanDefinition> definitions) => Market.Configure(definitions);
        public void ConfigureTravel(ICaravanTravel port) => Market.ConfigureTravel(port);
        public void ConfigureTravelPacks(Func<string, Inventory.ITravelPack> readPack) => Market.ConfigureTravelPacks(readPack);
        public bool TryBeginFieldTrade(string operation, string merchant, string partner, out string reason) => Market.TryBeginFieldTrade(operation, merchant, partner, out reason);
        public void AcknowledgeFieldTrade(string operation) => Market.AcknowledgeFieldTrade(operation);
        public void CapturedMemberAdmitted(string party, bool last, CellCoord arrival) => Market.CapturedMemberAdmitted(party, last, arrival);
        public void Advance() => Market.AdvanceJourney();
        public void ValidateTravelAfterRestore() => Market.ValidateTravel();
        public bool OwnsParty(string id) => Market.OwnsParty(id);
        public void Evacuate() => Market.Evacuate();
        public CaravanCheckpoint Capture() => Market.Capture();
        public void Restore(CaravanCheckpoint saved, Predicate<CellCoord> contains, Predicate<string> registeredItem) =>
            Market.Restore(saved, contains, registeredItem);
    }
}
