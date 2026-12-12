using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public interface IConstructionSites
    {
        bool TryGetDefinition(string id, out FacilityDefinition definition);
        bool AllowsConstruction(FacilityDefinition definition);
        bool CanPlaceSite(string id, FacilityDefinition definition, CellCoord cell, int rotation, out string error);
        bool TryReserveSite(string id, FacilityDefinition definition, CellCoord cell, int rotation, out GridChange change, out string error);
        bool TryReleaseSite(string id, FacilityDefinition definition, CellCoord cell, int rotation, out GridChange change, out GridFailure failure);
        bool RestoreSiteReservation(CellCoord cell, FacilityDefinition definition, int rotation);
        void CommissionReservedSite(string id, FacilityDefinition definition, CellCoord cell, int rotation);
    }

    public interface IConstructionItemRules
    {
        int GetItemMassGrams(string item);
        Predicate<string> RequiresIdentity { get; }
        bool AcceptsCountedItem(string item);
    }

    public interface IConstructionStock : IConstructionItemRules
    {
        int WasteSourceCount { get; }
        IWorkStockSource ReadWasteSource(int index);
        bool TryDepositItem(string id, string item, int units);
        bool TryWithdrawItem(string id, string item, int units);
    }
}
