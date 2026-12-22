using System;
using System.Collections.Generic;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DungeonStory.World.Verification.Editor")]
#endif

namespace DungeonStory.World.Construction
{
    // World assembly retains the simulation controls. Player commands go through Construction.
    public sealed class WorkforceSimulation
    {
        private readonly FacilitySimulation facilities;
        private ConstructionWorkforce Workers => Construction.Workforce;
        public ConstructionSystem Construction { get; }
        public OutboundShipments Shipments => Construction.Shipments;
        public IResidentWork ResidentWork { get; }
        public MedicalWorkforce MedicalWorkforce { get; }
        public bool HasActors => Construction.HasActors;
        public void BindCollectionSources(IWorkSupplyDirectory sources) => Construction.BindCollectionSources(sources);
        public void ConfigureFieldWork(FieldWorkPolicy policy, Func<string, string, double, int> portions,
            ConsumeFieldSupply serve, Action<string, IReadOnlyList<FoodExposureDose>> exposure,
            Func<TraversalLink, bool> deploy, Action<string, string> installed) =>
            Workers.BindFieldWork(policy, portions, serve, exposure, deploy, installed);

        public void ConfigureDefaultTraversal(TraversalPolicy policy) => Workers.ConfigureDefaultTraversal(policy);
        public IGroundProduction GroundProduction => Construction.Ground.Production;
        public IActivitySupplies CreateActivitySupplies(Predicate<string> ownsActivity) => new ActivitySupplies(Workers, ownsActivity);

        public WorkforceSimulation(IConstructionSpace space, FacilitySimulation facilities, IActorTravelWorld travel,
            ActorPopulation actors, ItemInstances individualItems = null,
            Action<StockInventory, string, CellCoord, SavedStockLot[]> bindStorage = null,
            Action<StockInventory, string, CellCoord, SavedStockLot[]> bindBagStorage = null, IExcavationTerrain excavation = null)
        {
            this.facilities = facilities;
            Construction = new ConstructionSystem(space, facilities, travel, facilities, actors, facilities.Restocking, bindStorage, bindBagStorage, facilities.Maintenance, excavation);
            if (individualItems != null) Workers.BindIndividualItems(individualItems);
            ResidentWork = new ResidentWorkAccess(Workers);
            MedicalWorkforce = new MedicalWorkforce(Construction);
            facilities.BindWarehouses(Construction.RegisterWarehouse, Construction.ForgetSupply);
        }

        public event Action<string, string, int, CellCoord> Harvested
        {
            add => Construction.Ground.Harvested += value;
            remove => Construction.Ground.Harvested -= value;
        }

        public event Action<string, string, string, int> Replenished
        {
            add => Construction.Replenished += value;
            remove => Construction.Replenished -= value;
        }

        public event Action<string> GroundHaulCompleted
        {
            add => Construction.GroundHaulCompleted += value;
            remove => Construction.GroundHaulCompleted -= value;
        }
        public event Action<string, string, int, Inventory.StockUse, CellCoord> MaterialCollected
        {
            add => Construction.MaterialCollected += value;
            remove => Construction.MaterialCollected -= value;
        }

        public static string GroundPileKey(CellCoord cell, string item) =>
            "ground:" + cell.X.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
            cell.Y.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + item;

        private bool TryFindGroundPile(string key, out GroundResourcePile pile)
        {
            pile = null;
            if (key == null) return false;
            var parts = key.Split(new[] { ':' }, 4);
            return parts.Length == 4 && parts[0] == "ground" &&
                int.TryParse(parts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int x) &&
                int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int y) &&
                Construction.Ground.TryGetPile(new CellCoord(x, y), parts[3], out pile);
        }

        public bool CanHaulGroundPile(string actor, string pile, out string reason)
        {
            if (!Workers.TryGet(actor, out var worker) || !worker.CanOrderGroundHaul)
            { reason = "이 주민은 현재 바닥 물품을 운반할 수 없습니다."; return false; }
            if (!TryFindGroundPile(pile, out var target))
            { reason = "바닥 더미가 없어졌습니다."; return false; }
            return GroundHauling.CanDispatch(worker, target, out reason);
        }

        public bool TryHaulGroundPile(string actor, string pile, out string reason)
        {
            if (!Workers.TryGet(actor, out var worker) || !worker.CanOrderGroundHaul ||
                !worker.AwaitsDispatch || worker.Stage != ConstructionWorkerStage.Idle || worker.HasCargo ||
                Construction.Shipments.LoadedBy(actor) != null)
            { reason = "들고 있는 화물이나 다른 필수 임무를 먼저 마쳐야 합니다."; return false; }
            if (!TryFindGroundPile(pile, out var target))
            { reason = "바닥 더미가 없어졌습니다."; return false; }
            return GroundHauling.TryDispatch(worker, target, out reason);
        }

        public bool IsGroundHauling(string actor) => Workers.TryGet(actor, out var worker) &&
            (worker.Stage == ConstructionWorkerStage.GroundPickup || worker.Stage == ConstructionWorkerStage.GroundDeposit);

        public bool TryRegisterNewborn(string child, string parent, Func<bool> welcome) =>
            Workers.TryRegisterNewborn(child, parent, welcome);

        public void BindWorkRates(Func<string, double> resupplyRate, Func<string, double> carryingLimit,
            Func<string, string, double> harvestSpeed, ActorPerformance performance)
        {
            Workers.Performance = performance ?? throw new ArgumentNullException(nameof(performance));
            Workers.ResupplyRate = resupplyRate;
            Workers.CarryingLimit = carryingLimit;
            Workers.HarvestSpeed = harvestSpeed;
            Workers.AwardHarvest = performance.Credit;
        }

        public void ConfigurePerformance(CharacterPerformance haul, CharacterPerformance build, CharacterPerformance restock)
        {
            Workers.ConfigurePerformance(haul, build);
            Workers.ConfigureRestock(restock);
        }

        public bool CanOperate(string id, WorkArea station, bool mustBeAtStation)
        {
            if (!Workers.TryGet(id, out var worker) || !worker.CanWork || !worker.CanMoveForActivity) return false;
            var travel = Construction.Travel;
            return !mustBeAtStation || travel.IsInSameRoom(station.Origin, worker.Cell) &&
                station.CanInteract(travel.Navigation, worker.Navigation.Policy, worker.Cell);
        }

        public bool TryReadExpeditionPack(string id, out ITravelPack pack) => Workers.TryReadExpeditionPack(id, out pack);
        public bool CanLeaveForExpedition(string id) => Workers.CanLeaveForExpedition(id);
        public bool TryReadDepartureAllowance(string id, out InventoryAllowance allowance) => Workers.TryReadDepartureAllowance(id, out allowance);
        public bool SetExpeditionAway(string id, bool away) => Workers.SetExpeditionAway(id, away, false);
        public bool RestoreExpeditionAway(string id) => Workers.SetExpeditionAway(id, true, true);
        public bool TryApplyExpeditionHit(string id, uint hitSeed, double damageFraction, out BodyPartSnapshot hit) =>
            Workers.TryApplyExpeditionHit(id, hitSeed, damageFraction, out hit);
        public bool TryReadExpeditionCondition(string id, out bool downed, out bool wounded) =>
            Workers.TryReadExpeditionCondition(id, out downed, out wounded);

        public bool ContainsWorker(string id) => Workers.ContainsWorker(id);
        public bool TryRecruitVisitor(string id, int capacity, BuilderQualifications qualifications = null) =>
            Workers.TryRecruitVisitor(id, capacity, qualifications);
        public bool TryReserveAvailableEscort(CellCoord pickup, out EscortWorker guard, Predicate<string> eligible,
            Predicate<TraversalPolicy> canDeliver) => Workers.TryReserveAvailableEscort(pickup, out guard, eligible, canDeliver);
        public bool TryReserveVisitorRescue(string id, CellCoord exit, Predicate<string> eligible, out ResidentRescueCarry carry)
        {
            carry = null;
            if (!Workers.TryReadRescueVisitor(id, out var visitor)) return false;
            var navigation = MedicalWorkforce.Navigation;
            var start = visitor.Cell;
            if (!Workers.TryReserveAvailableEscort(start, out var rescuer, eligible,
                policy => navigation.FindPath(start, exit, policy).Status == PathStatus.Success, medical: true)) return false;
            carry = new ResidentRescueCarry(rescuer, null, visitor, rescuer.Cell == start);
            return true;
        }

        public bool TryReserveEscort(string id, CellCoord pickup, out EscortWorker guard, Predicate<TraversalPolicy> canDeliver) =>
            Workers.TryReserveEscort(id, pickup, out guard, canDeliver);
        public bool TryRestoreEscort(string id, CellCoord? joinedAt, bool allowObsoleteAssignment, out EscortWorker guard) =>
            Workers.TryRestoreEscort(id, joinedAt, allowObsoleteAssignment, out guard);

        public bool CanIntroduceItem(string item, bool individual) => Construction.CanIntroduceItem(item, individual);
        public bool CanDrop(CellCoord cell, string item, int units) => Construction.Ground.CanDrop(cell, item, units);
        public void RegisterBoundaryConstruction(BoundaryConstructionDefinition definition) => Construction.Boundaries.Register(definition);
        public void RegisterHarvestSource(HarvestDefinition source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!Construction.Ground.TryRegisterCatalogSource(source))
                throw new ArgumentException($"Invalid or duplicate harvest source {source.Id}.");
        }

        public void BindSurfaceWater(Func<CellCoord, double> depthAt, Predicate<CellCoord> water) => Construction.Ground.BindWater(depthAt, water);
        public void AdvanceSurface(Grid grid, double seconds, double now) => Construction.Ground.AdvanceSurface(grid, seconds, now);
        public void Advance(double seconds) => Construction.Advance(seconds);

        public void CopyDefinitionsTo(WorkforceSimulation target)
        {
            Workers.CopyPerformanceTo(target.Workers);
            Construction.Ground.CopyDefinitionsTo(target.Construction.Ground);
            Construction.Boundaries.CopyDefinitionsTo(target.Construction.Boundaries);
        }

        public ConstructionCheckpoint Capture() => ConstructionCheckpoint.Capture(Construction);
        public void CancelDeliveriesToUnavailableFacility(string id) => Construction.Workforce.CancelRestockingAt(id, storageUnavailable: true);
        public void Restore(ConstructionCheckpoint checkpoint, Grid grid, int version) =>
            checkpoint.Restore(Construction, grid, facilities, version);
    }
}
