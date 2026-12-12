using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    public readonly struct CustomerExperience
    {
        public string Id { get; }
        public string ActionKey { get; }
        public string Label { get; }
        public CellCoord Cell { get; }

        public CustomerExperience(string id, string actionKey, string label, CellCoord cell)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(actionKey) || string.IsNullOrWhiteSpace(label))
                throw new ArgumentException("A customer experience needs an identity, action key and label.");
            Id = id; ActionKey = actionKey; Label = label; Cell = cell;
        }
    }

    // The provider owns live targets, session progress and persistence. Shops owns route execution.
    public interface ICustomerExperiences
    {
        bool TryOffer(string character, CellCoord origin, Func<CellCoord, long?> routeCost, out CustomerExperience offer);
        bool TryStart(string character, in CustomerExperience offer);
        bool TryReadActive(string character, out CustomerExperience offer);
        void Advance(string character, CellCoord location, bool arrived, double seconds);
        void Cancel(string character);
    }

    public interface IShopPerformance
    {
        double CookingRate(string cookId);
        double CheckoutRate(string cashierId);
        double SpendingFraction(string patronId);
    }

    // Only the composition root holds the clock, persistence and cashier attendance authority.
    public sealed class ShopSimulation : IResidentStationWork, IResidentTargetedStationWork, IResidentDining, IResidentResumableStationWork
    {
        public void BindFoodSafety(Action<string, System.Collections.Generic.IReadOnlyList<DungeonStory.World.Inventory.FoodExposureDose>> consume) => Shops.BindFoodSafety(consume);
        private static readonly IReadOnlyList<(string kind, StationDutyOptions options)> duties = Array.AsReadOnly(new[] {
            (ResidentWorkKinds.Cooking, new StationDutyOptions(true, false, "At service station")),
            (ResidentWorkKinds.Checkout, new StationDutyOptions(true, false, "At service station"))
        });
        IReadOnlyList<(string kind, StationDutyOptions options)> IResidentStationWork.Duties => duties;
        public ShopSystem Shops { get; }
        public bool HasPendingReturns => Shops.HasPendingReturns;
        public void ConfigureAdmission(Func<bool> permit)=>Shops.ConfigureAdmission(permit);
        public bool IntersectsBoundary(BoundaryCoord edge) => IntersectsBoundaries(new BoundaryBodyQuery(edge));
        public bool IntersectsBoundaries(in BoundaryBodyQuery query) => Shops.IntersectsBoundaries(query);
        public bool HasStaffAssignment(string residentId) => Shops.HasStaffAssignment(residentId);
        public void ConfigureExperiences(ICustomerExperiences provider) => Shops.ConfigureExperiences(provider);

        public ShopSimulation(IShopFacilities facilities, Grid grid, RoomMap rooms, NavigationService navigation,
            Func<CellCoord, string, int, bool> tryDrop, Func<string, bool> enrolled,
            Action<string, string, int> recordSale, Func<bool> hasRaiders, Func<string, CellCoord?> cookLocation, Action<string,string> recordKitchenUse,
            IVisitingPatrons characters, Func<CellCoord, string, int, bool> canDrop,
            IShopPerformance performance, Func<CellCoord, string, int, StockReservation, bool> dropStock,
            Action<StockInventory, Func<CellCoord?>, SavedStockLot[]> bindStorage,
            Func<string, bool> holdsOtherStation = null, Func<string, bool> canWork = null, Func<string, bool> conversing = null,
            Func<string, InventoryAllowance?> purchaseAllowance = null, Func<string, StockInventory, bool> receivePurchases = null,
            Func<string, IReadOnlyList<string>, int?> selectStaffTarget = null, Func<BoundaryCoord,bool> openDoor = null, WorldEntrance entrance = null,
            Func<string, TraversalPolicy> staffMovement = null)
        {
            Shops = new ShopSystem(facilities, grid, rooms, navigation, tryDrop, enrolled, recordSale, hasRaiders, cookLocation, recordKitchenUse, characters, canDrop, performance, dropStock, bindStorage, holdsOtherStation, canWork, conversing, purchaseAllowance, receivePurchases, selectStaffTarget, openDoor, entrance, staffMovement);
        }

        bool IResidentDining.TryOrder(string resident, CellCoord start, string itemFilter, ReadResidentDiningRoutes readRoutes,
            Func<Predicate<string>, bool> hasOtherCook, long travelLimit, out string table, out string item) =>
            Shops.TryOrderResidentMeal(resident, start, itemFilter, readRoutes, hasOtherCook, travelLimit, out table, out item);
        DiningProgress IResidentDining.AdvanceMeal(string resident, CellCoord cell, bool arrived, double seconds) =>
            Shops.AdvanceResidentMeal(resident, cell, arrived, seconds);
        bool IResidentDining.TryShortenPickup(string resident, CellCoord start, ReadResidentDiningRoutes readRoutes, out string table, out string item) =>
            Shops.TryShortenResidentPickup(resident, start, readRoutes, out table, out item);
        bool IResidentDining.TryReadPickup(string resident, out string facility) => Shops.TryReadResidentPickup(resident, out facility);
        bool IResidentDining.TryReadSeat(string resident, out CellCoord cell) => Shops.TryReadResidentSeat(resident, out cell);
        bool IResidentDining.IsCarryingMeal(string resident) => Shops.IsCarryingResidentMeal(resident);
        void IResidentDining.CancelMeal(string resident) => Shops.CancelResidentMeal(resident);
        bool IResidentDining.ExpectRestoredMeal(string resident, string table, string item, string itemFilter) =>
            Shops.ExpectRestoredMeal(resident, table, item, itemFilter);

        public ShopCheckpoint Capture() => Shops.Capture();
        public void BindIndividualItems(ItemInstances items) => Shops.BindIndividualItems(items);
        public void VerifyRestoredIndividualMerchandise() => Shops.VerifyRestoredIndividualMerchandise();
        public bool TryPrepareRecruitment(string characterId, out Action settle, out string reason) =>
            Shops.TryPrepareRecruitment(characterId, out settle, out reason);
        public void Restore(ShopCheckpoint saved, int version, Action<string> cancelResidentMeal = null) => Shops.Restore(saved, version, cancelResidentMeal);
        public void Advance(double elapsed) => Shops.Advance(elapsed);
        public void SynchronizeFacilities(Action<string> cancelResidentMeal) => Shops.SynchronizeFacilities(cancelResidentMeal);
        bool IResidentStationWork.HasStationWork => Shops.HasStationWork;
        public bool TryCaptureWork(string resident, out ResidentStationWorkToken token) => Shops.TryCaptureCookingWork(resident, out token);
        public bool HasWork(string resident, in ResidentStationWorkToken token) => Shops.HasCookingWork(resident, token);
        public bool TryResumeWork(string resident, in ResidentStationWorkToken token, Func<string, bool> canReach) => Shops.TryResumeCookingWork(resident, token, canReach);
        bool IResidentStationWork.TryGetCommittedWorkKind(string resident, out string workId) =>
            Shops.TryGetCommittedWorkKind(resident, out workId);
        bool IResidentStationWork.TryClaimStation(string resident, string workId, Func<string,bool> canReach) =>
            Shops.TryClaimStation(resident, workId, canReach);
        bool IResidentTargetedStationWork.CanClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach) =>
            Shops.CanClaimSpecifiedStation(resident, kind, station, canReach);
        bool IResidentTargetedStationWork.TryClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach) =>
            Shops.TryClaimSpecifiedStation(resident, kind, station, canReach);
        void IResidentStationWork.ReleaseStationClaim(string resident) => Shops.ReleaseStationClaim(resident);
        bool IResidentStationWork.TryGetAssignedStation(string resident, out string station) =>
            Shops.TryGetAssignedStation(resident, out station);
        void IResidentStationWork.ReportPresence(string resident, string station, CellCoord? stand) =>
            Shops.ReportPresence(resident, station, stand);
        void IResidentStationWork.ReportUnreachable(string resident, string station) => Shops.ReportUnreachable(resident, station);
    }
}
