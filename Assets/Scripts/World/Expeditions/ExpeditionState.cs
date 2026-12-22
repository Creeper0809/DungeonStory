using System;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Expeditions
{
    public enum ExpeditionPhase { Home, Outbound, Siege, Returning, Waiting }
    public readonly struct ExpeditionCharacterLocation
    {
        public string Actor { get; }
        public string Site { get; }
        public CellCoord Cell { get; }
        internal ExpeditionCharacterLocation(string actor, string site, CellCoord cell)
        { Actor = actor; Site = site; Cell = cell; }
    }
    public enum ExpeditionMode { Direct, Automatic, Reconnaissance, Travel }
    public readonly struct ExpeditionDestination
    {
        public bool IsCell { get; }
        public string FortId { get; }
        public WorldMap.HexCoord Cell { get; }
        private ExpeditionDestination(string fort, WorldMap.HexCoord cell, bool isCell) { FortId = fort; Cell = cell; IsCell = isCell; }
        public static ExpeditionDestination ForFort(string id) => !string.IsNullOrWhiteSpace(id)
            ? new(id, default, false) : throw new ArgumentException("A fortress destination needs an identity.", nameof(id));
        public static ExpeditionDestination ForCell(WorldMap.HexCoord cell) => new(null, cell, true);
    }
    public enum ExpeditionOrder { Assault, OpenGateQuietly, Hold, TakeFromContainer }
    public enum ExpeditionGuardActivity { Duty, GoingToMeal, ReturningToDuty, Down, Recruited, GoingToRest, Resting, Captured, Away }

    public readonly struct ExpeditionGuardCondition
    {
        public bool Down { get; }
        public bool Wounded { get; }
        public bool Recruited { get; }
        public bool Captured { get; }
        public double Readiness { get; }
        public double HungerSatisfaction { get; }
        public double Walking { get; }
        public ExpeditionGuardCondition(bool down, bool wounded, bool recruited, double readiness, double hungerSatisfaction, double walking, bool captured = false)
        { Down = down; Wounded = wounded; Recruited = recruited; Readiness = readiness; HungerSatisfaction = hungerSatisfaction; Walking = walking; Captured = captured; }
    }

    public interface IGuardPerception
    {
        bool TryReadCapacity(string guard, string capacity, out double value);
    }

    public interface IExpeditionGuards
    {
        void Bind(string actorId, string fortId, string entryId, bool expectExisting, string species = null);
        string SelectAtPost(string id, double seconds, string foodItem, bool foodAvailable, bool bedAvailable, bool working, out string servingActivity);
        string BeginRest(string id);
        bool AdvanceRest(string id, string activity, double seconds, ref double elapsed, out bool completed);
        bool TryRead(string actorId, out ExpeditionGuardCondition state);
        bool TryHit(string actorId, uint seed, double fraction);
        bool TryEat(string actorId, string item, string servingActivity, string fortId, CellCoord diningCell);
        bool CanCapture(string actorId, string prisonId, string escort);
        bool TryCapture(string actorId, string fort, string escort, CellCoord cell, string prisonId, out string reason);
        bool ReturnCaptured(string actorId, Predicate<string> returningEscort);
        void RestoreLegacyReadiness(string actorId, double remainingFraction);
    }

    public readonly struct ExpeditionGuardView
    {
        public string Id { get; }
        public string EntryId { get; }
        public CellCoord Cell { get; }
        public CellCoord Home { get; }
        public bool IsPatrol { get; }
        public int Facing { get; }
        public int Sight { get; }
        public ExpeditionGuardActivity Activity { get; }
        public bool Away { get; }
        public bool Down => condition.Down;
        public bool Wounded => condition.Wounded;
        public bool Recruited => condition.Recruited;
        public bool Captured => condition.Captured;
        public double Readiness => condition.Readiness;
        public double HungerSatisfaction => condition.HungerSatisfaction;
        private readonly ExpeditionGuardCondition condition;
        internal ExpeditionGuardView(string id, FortEntrance entry, CellCoord cell, bool patrol,
            ExpeditionGuardActivity activity, ExpeditionGuardCondition condition, int facing = 0, int sight = 0, bool away = false)
        {
            Id = id; EntryId = entry.Id; Home = entry.GuardCell; Cell = cell; IsPatrol = patrol;
            this.condition = condition; Facing = facing; Sight = sight; Away = away;
            Activity = away ? ExpeditionGuardActivity.Away : condition.Recruited ? ExpeditionGuardActivity.Recruited : condition.Captured ? ExpeditionGuardActivity.Captured : condition.Down ? ExpeditionGuardActivity.Down : activity;
        }
    }

    public readonly struct ExpeditionMemberView
    {
        public string Id { get; }
        public string EntryId { get; }
        public bool Down { get; }
        public bool Wounded { get; }
        public CellCoord Cell { get; }
        public ExpeditionOrder Order { get; }
        public bool WaitingForPatrol { get; }
        public bool CrossedGate { get; }
        public string InteractionResult { get; }
        internal ExpeditionMemberView(SiegeMember m)
        {
            Id = m.Id; EntryId = m.Entry?.Id; Down = m.Down; Wounded = m.Wounded; Cell = m.Cell;
            Order = m.Order; WaitingForPatrol = m.Waiting; CrossedGate = m.CrossedGate;
            InteractionResult = m.InteractionResult;
        }
    }

    public interface IExpeditionRoster
    {
        double Walking(string id);
        void AdvanceNeeds(string id, double seconds, bool working);
        bool CanLeave(string id);
        bool TryLeave(string id);
        bool TryRestoreAway(string id);
        void Return(string id);
        bool TryHit(string id, uint seed, double fraction);
        bool TryReadCondition(string id, out bool down, out bool wounded);
        void Record(string id, string detail, (string site, CellCoord cell)? field);
    }

    [Serializable] public sealed class ExpeditionCheckpoint : SavedFortGarrison
    {
        public SavedFortSupplyRoute[] supplyRoutes;
        public bool hasRegion;
        public DungeonStory.World.WorldMap.HexWorldCheckpoint region;
        public SavedHexJourney journey;
        public Travel.TravelCheckpoint travelState;
        public string travelParty;
        public string[] capturedParties = Array.Empty<string>();
        public string[] capturedPartyForts = Array.Empty<string>();
        public int layoutRevision;
        public ExpeditionPhase phase;
        public string lastFort;
        public double travel, gate, objective;
        public bool lastCaptured;
        public int lastParty, lastWounded;
        public string[] captured, openedGates;
        public SavedRuneDrop[] pendingRuneDrops = Array.Empty<SavedRuneDrop>();
        public SavedGateWork[] gateWork;
        public SavedExpeditionMember[] members;
        public SavedFortGarrison[] otherGarrisons;
        public ExpeditionMode mode;
        public bool withdrawing;
        public bool cellDestination;
        public int targetQ, targetR;
    }
    [Serializable] public sealed class SavedGateWork
    {
        public string fort, gateId;
        public double progress;
    }
    [Serializable] public sealed class SavedExpeditionMember
    {
        public string id, entry;
        public string container, item;
        public int units;
        public double progress; // v55 normalized lane position, retained for migration
        public int x, y;
        public ExpeditionOrder order;
        public bool crossedGate;
    }
    [Serializable] public sealed class SavedFortGuard
    {
        public string entry, actor;
        public string recruitment;
        public string source;
        public long awayPlan;
        public int x, y, strikes;
        public double elapsed;
        public ExpeditionGuardActivity activity;
        public bool hasPostState;
        public int patrolIndex, patrolDirection;
        public double patrolRemaining, restElapsed;
        public string restActivity;
        public double strength; // Aggregate combat state from v55 and v56.
    }
    [Serializable] public class SavedFortGarrison
    {
        public string[] openedContainers;
        public bool hasRecruitment;
        public SavedFortRecruitment recruitment;
        public SavedFortRecruitment[] recruitmentPrograms;
        public bool hasEconomy;
        public SavedProvisionStack[] supplyStock;
        public SavedFortProduction[] production;
        public Inventory.SavedStockLot[] food;
        public string fort, rationItem;
        public int guardLayoutRevision, rosterVersion, rations, patrolIndex, patrolDirection;
        public double patrolRemaining;
        public bool alarm;
        public SavedFortGuard[] guards;
    }
}

namespace DungeonStory.World.Expeditions
{
    [System.Serializable] public sealed class SavedHexJourney
    {
        public int q, r;
    }
}
