using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public enum WildlifeMood { Calm, Alert, Flee, Threat, Charge, Recover, Dead, Hooked }
    public enum HuntPhase { None, Approach, Aim, Flight, Reel, Dress }

    public readonly struct WildlifeSnapshot
    {
        public readonly long Id;
        public readonly WildlifeMood Mood;
        public readonly HuntPhase Phase;
        public readonly double Health, Progress, PhaseStartedAt, PhaseDuration, CorpseAge;
        public readonly CellCoord Origin, Aim, LastSeen;
        public readonly int Heading;
        public readonly string Hunter, Reason;
        public readonly bool Hit;
        internal WildlifeSnapshot(WildlifeState state)
        {
            this = default;
            if (state == null) return;
            Id = state.Id; Mood = state.Mood; Heading = state.Heading; Health = state.Health;
            Phase = state.Phase; Hunter = state.Hunter; Hit = state.Hit;
            Origin = state.Origin; Aim = state.Aim; LastSeen = state.LastSeen; Reason = state.Reason;
            CorpseAge = state.CorpseAge; PhaseStartedAt = state.Start; PhaseDuration = state.Duration;
            Progress = state.Duration > 0 ? Math.Min(1, state.Elapsed / state.Duration) : 0;
        }
    }

    internal sealed class WildlifeState
    {
        internal static double ButcheryWork(HarvestDefinition definition) => definition.WorkSeconds * .4;
        internal long Id;
        internal Inventory.StockInventory Carcass;
        internal bool AwaitingChange;
        internal long StalledGrid;
        internal CellCoord StalledAt;
        internal uint Random;
        internal WildlifeMood Mood;
        internal HuntPhase Phase;
        internal int Heading, ChargeSteps, Attempts;
        internal double Health, Alertness, MoodSeconds, MoveSeconds, SenseSeconds, CorpseAge;
        internal double Start, Duration, Elapsed, Damage, Retry, Search, Outing, DressWork, Wait;
        internal CellCoord Threat, Origin, Aim, LastSeen, Trace;
        internal bool Provoked, Hit, RolledHit, Blocked;
        internal string ThreatWorker, Hunter, Reason;
        internal bool Busy => Phase == HuntPhase.Flight || Phase == HuntPhase.Reel;
        internal void Begin(HuntPhase phase, double now, double duration = 0)
        {
            Start = now; Duration = duration; Elapsed = 0; Phase = phase;
        }
        internal void End()
        {
            Begin(HuntPhase.None, 0);
            Hunter = null; Attempts = 0; Outing = Search = Wait = 0;
            Hit = RolledHit = Blocked = false; Damage = 0;
        }
    }

    public readonly struct HuntingShot
    {
        public readonly double Range, AimTime, Speed, Damage, Accuracy;
        public HuntingShot(double range, double aimTime, double speed, double damage, double accuracy)
        { Range = range; AimTime = aimTime; Speed = speed; Damage = damage; Accuracy = accuracy; }
    }

    public interface IWildlifeCombat
    {
        bool Wearing(string actor, string tool);
        bool TryPrepare(string actor, WildlifeProfile profile, CellCoord target, double distance, bool borrowed, out HuntingShot shot);
        bool Release(string actor, WildlifeProfile profile, bool borrowed, double accuracy, ref uint random, out bool onTarget);
        void CreditShot(string actor);
        double ButcheryRate(string actor);
        void RecordKill(string actor, CellCoord cell);
        void CreditButchery(string actor, double work);
        bool Charge(string actor, double damage, CellCoord source);
        bool Visible(CellCoord cell);
    }
}
