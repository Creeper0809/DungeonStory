using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runes
{
    public interface IRuneHostWorldPort
    {
        bool TryConsumeMaterial(CircuitHostKey host, string itemId, int units, out string failureReason);
        bool TryApplyBioSiphon(CircuitHostKey host, double healthCost, double fearCost, out string failureReason);
        void CollectTargets(CircuitHostKey host, bool roomWide, bool alliesOnly, bool excludeAlliesAndCaptives,
            string primaryTargetId, List<string> output);
        bool TryExecuteStep(in RuneStepExecutionRequest request, out RuneStepExecutionOutcome outcome);
        void ApplyOverloadBacklash(in RuneBacklashRequest request);
    }

    // A port must debit both items together or leave both inventories unchanged.
    public interface IRuneMixedMaterialPort
    {
        bool TryConsumePair(CircuitHostKey host, string primaryItemId, string secondaryItemId, int unitsPerItem,
            out string failureReason);
    }

    // Optional port for activating a relayed trap emplacement before executing its circuit.
    public interface IRuneTrapRelayPort
    {
        bool TryActivateTrap(in CircuitTriggerContext signal, out string reason);
    }

    // Optional port for expanding a hit target to nearby chain targets within range.
    public interface IRuneChainTargetPort
    {
        void CollectChainTargets(CircuitHostKey host, string sourceTargetId, int maxAdditionalTargets,
            bool alliesOnly, bool excludeAlliesAndCaptives, double rangeMultiplier, List<string> output);
    }

    public readonly struct RuneBounceHit
    {
        public int BounceIndex { get; }
        public int CellX { get; }
        public int CellY { get; }
        public string TargetId { get; }

        public RuneBounceHit(int bounceIndex, int cellX, int cellY, string targetId)
        {
            BounceIndex = bounceIndex;
            CellX = cellX;
            CellY = cellY;
            TargetId = targetId;
        }
    }

    // Optional port for tracing real 2D grid boundary reflections and collecting targets along the ricochet path.
    public interface IRuneBounceTrajectoryPort
    {
        void CollectBounceHits(CircuitHostKey host, string primaryTargetId, int bounceCount,
            bool alliesOnly, bool excludeAlliesAndCaptives, double rangeMultiplier, List<RuneBounceHit> output);
    }

    // Optional port for coupling rune elemental steps with host world environmental reactions (gas/liquid ignition, puddle conduction).
    public interface IRuneEnvironmentHookPort
    {
        void NotifyElementCell(CircuitHostKey host, int cellX, int cellY, RunePostTriggerEffect effect, double power);
    }

    public readonly struct CircuitTriggerContext
    {
        public CircuitHostKey Host { get; }
        public string PrimaryTargetId { get; }
        public int OriginX { get; }
        public int OriginY { get; }
        public long CauseEventId { get; }
        public RuneDamageSource DamageSource { get; }
        public int RelayHopDepth { get; }
        public bool PreTriggerHandledByHost { get; }

        public CircuitTriggerContext(CircuitHostKey host, string primaryTargetId, int originX, int originY,
            long causeEventId, RuneDamageSource damageSource = RuneDamageSource.Hostile, int relayHopDepth = 0,
            bool preTriggerHandledByHost = false)
        {
            Host = host;
            PrimaryTargetId = primaryTargetId;
            OriginX = originX;
            OriginY = originY;
            CauseEventId = causeEventId;
            DamageSource = damageSource;
            RelayHopDepth = relayHopDepth;
            PreTriggerHandledByHost = preTriggerHandledByHost;
        }
    }

    public readonly struct RuneStepExecutionRequest
    {
        public CircuitTriggerContext Context { get; }
        public CircuitHostKey Host => Context.Host;
        public CompiledExecutionStep Step { get; }
        public string TargetId { get; }
        public int SplitIndex { get; }
        public int BounceIndex { get; }
        public double AbsorbedPower { get; }

        internal RuneStepExecutionRequest(CircuitTriggerContext context, CompiledExecutionStep step,
            string target, int split, double absorbedPower, int bounceIndex = 0)
        {
            Context = context;
            Step = step;
            TargetId = target;
            SplitIndex = split;
            BounceIndex = bounceIndex;
            AbsorbedPower = absorbedPower;
        }
    }

    public readonly struct RuneStepExecutionOutcome
    {
        public double Damage { get; }
        public double Stun { get; }
        public double AbsorbedPower { get; }
        public string FailureReason { get; }

        public RuneStepExecutionOutcome(double damage = 0, double stun = 0, double absorbedPower = 0, string failureReason = null)
        {
            Damage = damage;
            Stun = stun;
            AbsorbedPower = absorbedPower;
            FailureReason = failureReason;
        }
    }

    public readonly struct RuneBacklashRequest
    {
        public CircuitTriggerContext Context { get; }
        public CircuitHostKey Host => Context.Host;
        public IReadOnlyList<string> Keywords { get; }
        public IReadOnlyList<string> EnvironmentalTags { get; }
        public double InstabilityChance { get; }

        internal RuneBacklashRequest(CircuitTriggerContext context, CompiledCircuit circuit)
        {
            Context = context;
            Keywords = circuit.PredictedKeywords;
            EnvironmentalTags = circuit.EnvironmentalTags;
            InstabilityChance = circuit.TotalInstabilityChance;
        }
    }

    public enum CircuitExecutionStatus
    {
        None, Executed, Scheduled, Accumulating, BlockedFriendlyOrBacklashLoop, Cooldown, DuplicateEvent,
        UnboundHost, InvalidTrigger, RelayLimit, EmptyCircuit, CapacityExceeded, Busy, Overloaded
    }

    public enum RuneSlotExecutionStatus
    {
        Executed, Scheduled, Accumulating, InsufficientMaterial, BioSiphonRejected, NoTargets,
        EffectRejected, RelayForwarded, RelayRejected, DependencyFailed, Cancelled, Overloaded
    }

    public readonly struct RuneSlotExecutionResult
    {
        public CircuitHostKey Host { get; }
        public int SlotIndex { get; }
        public RuneSlotExecutionStatus Status { get; }
        public string Reason { get; }
        public int Invocations { get; }
        public CircuitExecutionStatus RelayStatus { get; }

        internal RuneSlotExecutionResult(CircuitHostKey host, int index, RuneSlotExecutionStatus status, string reason,
            int invocations, CircuitExecutionStatus relayStatus)
        {
            Host = host;
            SlotIndex = index;
            Status = status;
            Reason = reason;
            Invocations = invocations;
            RelayStatus = relayStatus;
        }
    }

    /// <summary>Borrowed until the next Trigger or AdvanceTime on this engine.</summary>
    public sealed class CircuitExecutionReport
    {
        public CircuitExecutionStatus Status { get; internal set; }
        public bool BaseHostActionPreserved => true;
        public bool Overloaded { get; internal set; }
        public IReadOnlyList<RuneSlotExecutionResult> Slots { get; }
        private readonly List<RuneSlotExecutionResult> slots;

        internal CircuitExecutionReport(int capacity)
        {
            slots = new List<RuneSlotExecutionResult>(capacity);
            Slots = slots.AsReadOnly();
        }

        internal void Reset()
        {
            Status = CircuitExecutionStatus.None;
            Overloaded = false;
            slots.Clear();
        }

        internal void Add(CircuitHostKey host, int slot, RuneSlotExecutionStatus status, string reason = null,
            int invocations = 0, CircuitExecutionStatus relayStatus = CircuitExecutionStatus.None)
        {
            slots.Add(new RuneSlotExecutionResult(host, slot, status, reason, invocations, relayStatus));
        }
    }
}
