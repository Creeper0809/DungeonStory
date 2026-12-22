using DungeonStory.World.Hauling;
using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    // The world retains this handle. Player commands and observations go through Facilities.
    public sealed partial class FacilitySimulation : IConstructionSites, IConstructionStock
    {
        public FacilitySystem Facilities { get; }
        public FacilityCareAccess Care { get; }
        public ProductionStationWork ProductionStations { get; }
        public FacilityRestocking Restocking => Facilities.Restocking;
        public IFacilityMaintenance Maintenance => Facilities.Maintenance;
        public void BindMaintenanceOccupancy(Func<string, bool> occupied) => Facilities.Maintenance.BindOccupancy(occupied);
        public IResidentServices ResidentServices => Facilities.ResidentServices;
        public bool HasContinuousOperations => Facilities.HasContinuousOperations;
        public bool NeedsPowerRefresh => Facilities.NeedsPowerRefresh;

        public FacilitySimulation(IFacilityWorld world, Func<string, bool> residentControlsServiceAccess,
            Func<string, WorkArea, bool, bool> canOperate, Predicate<string> canBuildDefinition = null,
            Func<string, string, bool> canQueueRecipe = null, Action<Exception> reportObserverError = null,
            Action<StockInventory, string, CellCoord, SavedStockLot[]> bindStorage = null, Func<string,bool> productionWorkerExists = null)
        {
            Facilities = new FacilitySystem(world, residentControlsServiceAccess, canOperate, canBuildDefinition, canQueueRecipe, reportObserverError, bindStorage, productionWorkerExists);
            Care = new FacilityCareAccess(Facilities);
            ProductionStations = new ProductionStationWork(Facilities);
        }

        public void BindProductionPerformance(Func<string, string, double> rate, Action<string, string, double> credit) =>
            Facilities.BindProductionPerformance(rate, credit);

        public IShopFacilities CreateShopAccess() => new ShopFacilityAccess(Facilities);
        // An activity may collect actual stock without registering the facility as
        // a general haul source. Physical approach and collection stay with Workforce.
        public bool TryReserveActivityPickup(string id, string actor, string item, int units, out PickupReservation pickup)
        {
            pickup = default;
            return !string.IsNullOrEmpty(id) && Facilities.TryGet(id, out var node) && node.TryReserveActivityPickup(actor, item, units, out pickup);
        }
        // A feature supplies temporary targets; FacilityReplenishment remains the single haul-demand owner.
        public bool CanRequestStock(string owner, string id, StockLoad load, out string reason)
        {
            if (!Facilities.TryGet(id, out var node) || !node.Operational)
            { reason = "자재를 받을 시설이 없습니다."; return false; }
            if (string.IsNullOrWhiteSpace(owner) || !node.CanRequestStock(owner, load))
            { reason = "시설의 자재 보관 공간이 부족합니다."; return false; }
            for (int i = 0; i < load.StackCount; i++)
            {
                var row = load.StackAt(i);
                if (!Facilities.AcceptsCountedItem(row.item) || !node.Definition.AcceptsStockTarget(row.item, row.units) || !node.AcceptsStockPolicy(row.item))
                { reason = "이 시설에서 받을 수 없는 자재입니다: " + row.item; return false; }
            }
            reason = null; return true;
        }
        public void RequestStock(string owner, string id, StockLoad load)
        {
            if (!CanRequestStock(owner, id, load, out string reason)) throw new ArgumentException(reason);
            Facilities.TryGet(id, out var node); node.RequestStock(owner, load);
        }
        public void ReleaseStockRequest(string owner, string id)
        { if (Facilities.TryGet(id, out var node)) node.ReleaseStockRequest(owner); }
        public int AvailableStock(string id, string item) => Facilities.TryGet(id, out var node) ? node.AvailableItem(item) : 0;
        // Composition uses this while preparing an unpublished starting world.
        public bool TryInstallInitial(string id, string definition, CellCoord cell, int rotation, out string error) =>
            Facilities.TryInstallInitial(id, definition, cell, rotation, out error);
        public void BindCombustion(Action<string, CellCoord, Fire.FireMaterialDefinition> register, Action<string> remove, Action<string, double> expose) =>
            Facilities.BindCombustion(register, remove, expose);
        public void BindFireSafety(Fire.IFireQuery query, Fire.IFireResponse response, Func<CellCoord, CellCoord, bool> sameRoom, Action<string> unavailable) =>
            Facilities.BindFireSafety(query, response, sameRoom, unavailable);
        public void ApplyBurnedFuel(string id, double fuel) => Facilities.ApplyBurnedFuel(id, fuel);
        public bool TryApplyEnvironmentalDamage(string id, double damage) => Facilities.TryApplyEnvironmentalDamage(id, damage);
        public void AdvanceSprinklers(double seconds) => Facilities.AdvanceSprinklers(seconds);
        public Cultivation.ICultivationResources CreateCultivationAccess(Action<string, string> install, Action<string> remove, Func<IGroundProduction> ground = null)
        {
            Facilities.BindWorkplaces(install, remove);
            return new FacilityCultivationAccess(Facilities, ground);
        }
        public IRaidFacilities CreateRaidAccess() => new RaidFacilityAccess(Facilities);
        public bool TryGetPrison(string id, out IPrisonPlace prison)
        {
            prison = Facilities.TryGet(id, out var node) && node.Definition.Prison != null ? node : null;
            return prison != null;
        }
        public void ReleaseManualVisitorSeat(string actor) => Facilities.ReleaseManualVisitorSeat(actor);
        public bool HasBuildConnection(FacilityNetworkLayout definition, CellCoord cell, int rotation, PortMedium medium) =>
            Facilities.HasBuildConnection(definition, cell, rotation, medium);
        public bool TryReadApproach(string id, out WorkplaceApproach target) => Facilities.TryReadApproach(id, out target);
        public bool IsCurrent(WorkplaceApproach target) => Facilities.IsCurrent(target);
        public bool CanRemove(string id) => Facilities.CanRemove(id);
        // Composition assigns a required starting instance after installation or restoration.
        public void ProtectPlacement(string id, string reason) => Facilities.ProtectPlacement(id, reason);
        public bool HasRestockRequests(string id) => Facilities.HasRestockRequests(id);
        public void Removed(string id) => Facilities.Removed(id);

        public event Action<string, CellCoord, SupplyPickupAccess, Footprint> WarehousePlaced
        {
            add => Facilities.WarehousePlaced += value;
            remove => Facilities.WarehousePlaced -= value;
        }

        public void BindWarehouses(Action<string, CellCoord, SupplyPickupAccess, Footprint> register, Action<string> unregister) =>
            Facilities.BindWarehouses(register, unregister);
        public void BindDefense(Action<IDefenseEmplacement> register, Action<IDefenseEmplacement> unregister) =>
            Facilities.BindDefense(register, unregister);

        public event Action<IDefenseEmplacement> DefenseInstalled
        {
            add => Facilities.DefenseInstalled += value;
            remove => Facilities.DefenseInstalled -= value;
        }

        public event Action<IDefenseEmplacement> DefenseRemoved
        {
            add => Facilities.DefenseRemoved += value;
            remove => Facilities.DefenseRemoved -= value;
        }

        public event Action<string, string, string, int> ProductionCompleted
        {
            add => Facilities.ProductionCompleted += value;
            remove => Facilities.ProductionCompleted -= value;
        }

        public void Step(double seconds, bool operationsAdvanced = false) => Facilities.Step(seconds, operationsAdvanced);
        public void PrepareThermal(IThermalEnvironment environment) => Facilities.PrepareThermal(environment);
        public void ApplyThermal(double seconds, IThermalEnvironment environment) => Facilities.ApplyThermal(seconds, environment);
        public EnvironmentStepInputs AdvanceOperatingSources(double seconds, EnvironmentStepInputs inputs) =>
            Facilities.AdvanceOperatingSources(seconds, inputs);
        public EnvironmentStepInputs ReadEnvironmentSources(EnvironmentStepInputs inputs) =>
            Facilities.ReadEnvironmentSources(inputs);

        public bool TryRegisterItem(string item, IReadOnlyList<string> tags, int unitMassGrams, bool requiresIdentity) =>
            Facilities.TryRegisterItem(item, tags, unitMassGrams, requiresIdentity);
        public void CopyDefinitionsTo(FacilitySimulation other) => Facilities.CopyDefinitionsTo(other.Facilities);
        public FacilityCheckpoint Capture() => FacilityCheckpoint.Capture(Facilities);
        public void Restore(FacilityCheckpoint checkpoint, Grid grid, int version) => checkpoint.Restore(Facilities, grid, version);

        bool IConstructionSites.AllowsConstruction(FacilityDefinition definition) => definition != null && Facilities.AllowsConstruction(definition.Id);
        bool IConstructionSites.TryGetDefinition(string id, out FacilityDefinition definition) =>
            Facilities.TryGetDefinition(id, out definition);
        bool IConstructionSites.CanPlaceSite(string id, FacilityDefinition definition, CellCoord cell, int rotation, out string error) =>
            Facilities.CanPlaceSite(id, definition, cell, rotation, out error);
        bool IConstructionSites.TryReserveSite(string id, FacilityDefinition definition, CellCoord cell, int rotation, out GridChange change, out string error) =>
            Facilities.TryReserveSite(id, definition, cell, rotation, out change, out error);
        bool IConstructionSites.RestoreSiteReservation(CellCoord cell, FacilityDefinition definition, int rotation) =>
            Facilities.RestoreSiteReservation(cell, definition, rotation);
        bool IConstructionSites.TryReleaseSite(string id, FacilityDefinition definition, CellCoord cell, int rotation, out GridChange change, out GridFailure failure) =>
            Facilities.TryReleaseSite(id, definition, cell, rotation, out change, out failure);
        void IConstructionSites.CommissionReservedSite(string id, FacilityDefinition definition, CellCoord cell, int rotation) =>
            Facilities.CommissionReservedSite(id, definition, cell, rotation);
        int IConstructionItemRules.GetItemMassGrams(string item) => Facilities.GetItemMassGrams(item);
        Predicate<string> IConstructionItemRules.RequiresIdentity => Facilities.RequiresIdentity;
        bool IConstructionItemRules.AcceptsCountedItem(string item) => Facilities.AcceptsCountedItem(item);
        bool IConstructionStock.TryDepositItem(string id, string item, int units) => Facilities.TryDepositItem(id, item, units);
        bool IConstructionStock.TryWithdrawItem(string id, string item, int units) => Facilities.TryWithdrawItem(id, item, units);
        int IConstructionStock.WasteSourceCount => Facilities.Nodes.Count;
        IWorkStockSource IConstructionStock.ReadWasteSource(int index) =>
            Facilities.Nodes[index].Definition.OffersHauling ? null : Facilities.Nodes[index].WasteSource;
        public event Action<string, string, string, int> WasteDisposed
        {
            add => Restocking.Disposed += value;
            remove => Restocking.Disposed -= value;
        }
    }
}
