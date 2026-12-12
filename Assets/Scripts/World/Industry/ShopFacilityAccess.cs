using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    internal sealed class ShopFacilityAccess : IShopFacilities
    {
        private readonly FacilitySystem facilities;

        internal ShopFacilityAccess(FacilitySystem facilities) => this.facilities = facilities;
        public long LayoutRevision => facilities.ShopLayoutRevision;
        public IEnumerable<ShopStation> Stations
        {
            get
            {
                foreach (var node in facilities.Nodes)
                    if (node.Operational) foreach (var station in node.ShopStations) yield return station;
            }
        }

        public bool TryGet(string id, out ShopStation station)
        {
            station = null;
            if (!facilities.TryGetShopNode(id, out var node) || !node.Operational) return false;
            foreach (var service in node.ShopStations)
                if (service.Id == id) { station = service; return true; }
            if (node.Id == id && node.ShopStations.Count == 1) { station = node.ShopStations[0]; return true; }
            return false;
        }

        private bool TryGetShelf(ShopStation station, out FacilityNode node)
        {
            node = null;
            return station != null && facilities.TryGetShopNode(station.Id, out node) &&
                node.Operational && node.TryResolveShelf(station.Id, out var current) && ReferenceEquals(current, station);
        }

        public bool HasStock(ShopStation shelf) =>
            TryGetShelf(shelf, out var node) && node.SaleUnits(shelf.Item) > 0;
        public bool TryTakeUnit(ShopStation shelf, Inventory.StockInventory.TransferPort destination) =>
            TryGetShelf(shelf, out var node) && node.TransferSaleUnit(destination, shelf.Item);

        public IReadOnlyList<DiningMenu> Menus(string kitchen) =>
            facilities.TryGet(kitchen, out var node) && node.Definition.Kitchen != null
                ? node.Definition.Kitchen.Menus : System.Array.Empty<DiningMenu>();

        public bool IsMenuUnlocked(string kitchen, string menu) =>
            facilities.TryGet(kitchen, out var node) && node.Definition.Kitchen?.Find(menu) is FacilityRecipe recipe &&
            facilities.AllowsRecipe(node.Definition.Id, recipe.Key);

        public bool PreparesMeals(string kitchen) => facilities.TryGet(kitchen, out var node) && node.Definition.PreparesMeals;
        public void RequestServingStock(string kitchen, Inventory.StockLoad load)
        {
            if (!facilities.TryGet(kitchen, out var node) || !node.Operational || node.Definition.PreparesMeals || node.Definition.Kitchen == null)
                throw new System.InvalidOperationException("Prepared-food counter is unavailable: " + kitchen);
            const string owner = "dining-display";
            if (load.StackCount == 0) { node.ReleaseStockRequest(owner); return; }
            if (!node.CanRequestStock(owner, load)) throw new System.ArgumentException("Serving targets exceed counter capacity: " + kitchen);
            for (int i = 0; i < load.StackCount; i++)
            {
                var item = load.StackAt(i); bool found = false;
                foreach (var menu in node.Definition.Kitchen.Menus) if (menu.Item == item.item) { found = true; break; }
                if (!found || !node.Definition.AcceptsStockTarget(item.item, item.units) || !node.AcceptsStockPolicy(item.item))
                    throw new System.ArgumentException("Counter cannot receive this prepared dish: " + item.item);
            }
            node.RequestStock(owner, load);
        }

        public double CookingPowerFraction(string kitchen)
        {
            if (!facilities.TryGet(kitchen, out var node) || node.Definition.Kitchen == null)
                throw new System.InvalidOperationException("Cooking station no longer exists: " + kitchen);
            return node.CookingPowerFraction;
        }

        public void ReportCookingWork(string kitchen, double seconds)
        {
            if (!facilities.TryGet(kitchen, out var node) || node.Definition.Kitchen == null)
                throw new System.InvalidOperationException("Cooking station no longer exists: " + kitchen);
            node.ReportCookingWork(seconds);
        }

        public bool TryReserveMeal(string kitchen, string menu, string guest, out IMealReservation ingredients)
        {
            ingredients = null;
            return facilities.TryGet(kitchen, out var node) && node.TryReserveMeal(menu, guest, out ingredients);
        }

        public bool MatchesMenuItem(string item, string filter) => facilities.MatchesItem(item, filter);

        public int ReadyServings(string kitchen, string menu) => facilities.TryGet(kitchen, out var node) ? node.ReadyServings(menu) : 0;
        public int AvailableServings(string kitchen, string menu) => facilities.TryGet(kitchen, out var node) ? node.AvailableServings(menu) : 0;
        public bool CanStockServing(string kitchen, string menu) => TryGetPreparationInputs(kitchen, menu, out _);
        public int MaximumServings(string kitchen, string menu) => facilities.TryGet(kitchen, out var node) ? node.MaximumServings(menu) : 0;
        public bool TryGetPreparationInputs(string kitchen, string menu, out Production.ProductionBatchInputs inputs)
        {
            inputs = default;
            return facilities.TryGet(kitchen, out var node) && node.TryGetPreparationInputs(menu, out inputs);
        }
        public bool TryReserveServing(string kitchen, string menu, string actor, out IMealReservation serving)
        {
            serving = null;
            return facilities.TryGet(kitchen, out var node) && node.TryReserveServing(menu, actor, out serving);
        }

        public bool TrySeat(string table, string guest) => facilities.TryGetShopNode(table, out var node) &&
            facilities.TryBookDiningSeat(node, guest, false);
        public bool RestoreSeat(string table, string guest) => facilities.TryGetShopNode(table, out var node) &&
            facilities.TryBookDiningSeat(node, guest, true);
        public void ReleaseSeat(string table, string guest)
        {
            if (facilities.TryGetShopNode(table, out var node)) facilities.ReleaseDiningSeat(node.Id, guest);
        }
        public bool TryReadSeatPosition(string table, string guest, out CellCoord cell, out float offsetX)
        {
            cell=default;offsetX=0;
            return facilities.TryGetShopNode(table,out var node) &&
                facilities.ResidentServices.TryReadSeatPosition(node.Id,guest,out cell,out offsetX);
        }

        public bool HoldsSeat(string table, string guest) => !string.IsNullOrEmpty(guest) &&
            facilities.TryGetShopNode(table, out var node) && node.Operational && node.Definition.IsDiningTable && node.FindSeat(guest) >= 0;

        public bool IsRegisteredMerchandise(string item) => facilities.IsRegisteredCountedItem(item) || facilities.RequiresIdentity(item);
        public bool TryReadCookFoodExposure(string actor, out Inventory.FoodExposure exposure) => facilities.TryReadCookExposure(actor, out exposure);
        public void MarkPreparedFood(string kitchen, string actor, string item, int units)
        { if (!facilities.TryGet(kitchen, out var node)) throw new System.InvalidOperationException("Missing cooking stock."); node.MarkProducedFood(actor, item, units); }
        public void RecordPreparedInputs(string kitchen, string actor, string menu, int servings)
        {
            if (actor == null) return;
            if (!facilities.TryGet(kitchen, out var node) || node.Definition.Kitchen?.Find(menu) is not { } recipe)
                throw new System.InvalidOperationException("Missing completed cooking recipe: " + kitchen + "/" + menu);
            int batches = node.Definition.BuffetTarget == 0 ? 1 : servings / recipe.UnitsPerBatch;
            if (servings <= 0 || batches <= 0 || node.Definition.BuffetTarget > 0 && batches * recipe.UnitsPerBatch != servings)
                throw new System.InvalidOperationException("Completed cooking amount differs from its recipe.");
            foreach (var input in recipe.Inputs) facilities.ReportProcessingInput(actor, input.item, checked(input.units * batches));
        }
    }
}
