using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    public interface IRaidTarget
    {
        string Id { get; }
        WorkArea Approach { get; }
        bool HasCore { get; }
        int CoreHealth { get; }
        bool OffersLoot { get; }
        int AvailableItem(string item);
        bool TryTransferTo(StockInventory.TransferPort destination, string item, int units);
    }

    public interface IRaidFacilities
    {
        System.Collections.Generic.IEnumerable<IRaidTarget> Targets { get; }
        bool TryGet(string id, out IRaidTarget target);
        bool TryDamageCore(IRaidTarget target, int damage);
        bool IsLootItem(string item);
    }

    public interface IRaidLootGround
    {
        long Revision { get; }
        bool CanDrop(CellCoord cell, string item, int units);
        bool TryDrop(CellCoord cell, string item, int units, StockReservation goods);
    }

    // Installation, persistence and advancement belong to the world that created the simulation.
    // Player commands receive only Defense.
    public sealed class DefenseSimulation
    {
        public DefenseSystem Defense { get; }
        public IDefenseTuning Tuning => Defense.Tuning;
        public void ConnectEffects(IDefenseEffects effects) => Defense.ConnectDefenseEffects(effects);
        public void BindOccupants(IDefenseOccupants occupants) => Defense.BindDefenseOccupants(occupants);
        public void AddOccupants(IDefenseOccupants occupants) => Defense.AddDefenseOccupants(occupants);
        public void BeginMovementTick(double seconds) => Defense.BeginMovementTick(seconds);
        public void NotifyMovement(string characterId, CellCoord previous, CellCoord next) => Defense.NotifyDefenseMovement(characterId, previous, next);
        public void RestoreTuningProtection(DefenseCheckpoint data, int version) => Defense.RestoreTuningProtection(data, version);
        public bool HasPendingLoot => Defense.HasPendingLoot;
        public event Action<long, string> ScoutObserved
        {
            add => Defense.ScoutObserved += value;
            remove => Defense.ScoutObserved -= value;
        }

        public DefenseSimulation(Grid grid, NavigationService navigation, RoomMap rooms, IRaidFacilities facilities,
            IRaidLootGround ground, Func<bool> hasCustomers, Action evacuate, IVisitingRaiders characters,
            Func<string, string, double> performanceRate, Action<StockInventory, Func<CellCoord?>, SavedStockLot[]> bindStorage = null, WorldEntrance entrance = null)
        {
            Defense = new DefenseSystem(grid, navigation, rooms, facilities, ground, hasCustomers, evacuate, characters, performanceRate, bindStorage, entrance);
        }

        public void ConnectPersonalCombat(IRaidEngagement combat)=>Defense.PersonalCombat=combat??throw new ArgumentNullException(nameof(combat));
        public void ConnectBoundaryCombat(IRaidBoundaryAccess boundaries)=>Defense.ConnectBoundaryCombat(boundaries);
        public bool IntersectsBoundary(BoundaryCoord edge) => IntersectsBoundaries(new BoundaryBodyQuery(edge));
        public bool IntersectsBoundaries(in BoundaryBodyQuery query) => Defense.IntersectsBoundaries(query);
        public bool TryReadCombatPosition(string actor,out CellCoord cell)=>Defense.TryReadCombatPosition(actor,out cell);
        public bool CanStandForCombat(string actor,CellCoord cell)=>Defense.CanStandForCombat(actor,cell);
        public bool TryFindCombatPosition(string actor,Predicate<CellCoord> matches,out CellCoord cell)=>Defense.TryFindCombatPosition(actor,matches,out cell);
        public bool TryMoveForCombat(string actor,CellCoord cell,double seconds,out bool arrived)=>Defense.TryMoveForCombat(actor,cell,seconds,out arrived);
        public void StopCombatMovement(string actor)=>Defense.StopCombatMovement(actor);
        public void ReportAggression(string victim,string attacker)=>Defense.ReportAggression(victim,attacker);
        public void Configure(InvaderDefinition[] definitions) => Defense.Configure(definitions);
        public void ConfigureProvisionItems(Predicate<string> registered) => Defense.ConfigureProvisionItems(registered);
        public void BindFoodSafety(Action<string, System.Collections.Generic.IReadOnlyList<DungeonStory.World.Inventory.FoodExposureDose>> consume) => Defense.BindFoodSafety(consume);
        public void ConfigureObjectives(RaidObjectiveDefinition[] objectives) => Defense.ConfigureObjectives(objectives);
        public void ConfigureTravel(IRaidTravel travel) => Defense.ConfigureTravel(travel);
        public void ConfigureReadiness(IRaidReadiness readiness) => Defense.ConfigureReadiness(readiness);
        public void ValidateTravelAfterRestore() => Defense.ValidateTravel();
        public bool OwnsParty(string id) => Defense.OwnsTravelParty(id);
        public void Install(IDefenseEmplacement node) => Defense.Install(node);
        public void Remove(IDefenseEmplacement node) => Defense.Remove(node);
        public void Advance(double seconds) => Defense.Advance(seconds);
        public void CopyDefinitionsTo(DefenseSimulation other) => Defense.CopyDefinitionsTo(other.Defense);
        public DefenseCheckpoint Capture() => Defense.Capture();
        public void Restore(DefenseCheckpoint checkpoint, int version) => Defense.Restore(checkpoint, version);
        public bool TryPrepareCapture(string character, out BuilderQualifications training,
            out string objective, out string target, out Action settle, out string reason) =>
            Defense.TryPrepareCapture(character, out training, out objective, out target, out settle, out reason);
    }
}
