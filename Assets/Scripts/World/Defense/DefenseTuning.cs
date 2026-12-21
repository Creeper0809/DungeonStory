using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Defense
{
    public readonly struct DefenseCircuitPolicyOverride
    {
        public bool Active { get; }
        public bool InvertToAllies { get; }
        public bool Indiscriminate { get; }
        public bool RoomWideSensor { get; }
        public bool StealthFromSappers { get; }
        public int RequiredAccumulations { get; }
        public double TriggerDelaySeconds { get; }
        public bool ExcludeAlliesFromEffects { get; }

        public DefenseCircuitPolicyOverride(bool active, bool invertToAllies = false, bool indiscriminate = false,
            bool roomWideSensor = false, bool stealthFromSappers = false, int requiredAccumulations = 1,
            double triggerDelaySeconds = 0, bool excludeAlliesFromEffects = false)
        {
            if (requiredAccumulations < 1) throw new ArgumentOutOfRangeException(nameof(requiredAccumulations));
            if (!double.IsFinite(triggerDelaySeconds) || triggerDelaySeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(triggerDelaySeconds));
            Active = active;
            InvertToAllies = invertToAllies;
            Indiscriminate = indiscriminate;
            RoomWideSensor = roomWideSensor;
            StealthFromSappers = stealthFromSappers;
            RequiredAccumulations = requiredAccumulations;
            TriggerDelaySeconds = triggerDelaySeconds;
            ExcludeAlliesFromEffects = excludeAlliesFromEffects;
        }
    }

    public interface IDefenseCircuitHook
    {
        DefenseCircuitPolicyOverride ReadPolicyOverride(string facility);
        // The ordered target view is borrowed for this call only. Relays propagate the original cause.
        void OnTrapActivated(string facility, IReadOnlyList<string> targetIds, CellCoord originCell, long causeEventId);
    }
}

namespace DungeonStory.World.Industry
{
    public interface ITunableDefenseEmplacement
    {
        TrapFrameDefinition Frame { get; }
        IDefenseSupply Supply { get; }
    }
    public interface IDefenseSupply
    {
        void RestoreProtection(TrapLoadoutDefinition loadout, bool installed);
        bool TryRequestLoadout(TrapLoadoutDefinition loadout, out string reason);
        bool TryReadReady(TrapLoadoutDefinition loadout, out string reason);
        bool TryPrepare(TrapLoadoutDefinition loadout, string owner, out IDefenseActivationClaim claim, out string reason);
    }
    // Bind the one-shot recipe via TryRequestLoadout. Only the buffered request schedules
    // replenishment for multi-shot frames. TryPrepare still reserves exactly one recipe.
    public interface IDefenseBufferedSupply : IDefenseSupply
    {
        bool TryReadBufferedShots(TrapLoadoutDefinition loadout, out int shotsAvailable, out int magazineCapacity);
        bool TryRequestBufferedLoadout(TrapLoadoutDefinition loadout, int magazineShots, out string reason);
    }
    public interface IDefenseActivationClaim
    {
        bool Commit(out string reason);
        void Release();
    }
    public interface IDefenseTuning
    {
        bool TryConfigure(string facility, TrapLoadoutDefinition loadout, out string reason);
        bool TrySetArmed(string facility, bool armed, out string reason);
        bool TryManualTrigger(string facility, out string reason);
        TrapTuningPreview Preview(string facility, TrapLoadoutDefinition loadout);
        DefenseTuningView Read(string facility);
        event Action<DefenseActivationResult> Activated;
        event Action<DefenseHitResult> Hit;
    }
    public readonly struct DefenseTuningView
    {
        public string Facility { get; }
        public TrapFrameDefinition Frame { get; }
        public TrapLoadoutDefinition Desired { get; }
        public TrapLoadoutDefinition Applied { get; }
        public bool Armed { get; }
        public bool Pending => Desired != null && !ReferenceEquals(Desired, Applied);
        public double Cooldown { get; }
        public int BufferedShots { get; }
        public int MagazineCapacity { get; }
        public string Reason { get; }
        internal DefenseTuningView(string facility, TrapFrameDefinition frame, TrapLoadoutDefinition desired,
            TrapLoadoutDefinition applied, bool armed, double cooldown, string reason, int bufferedShots = 0, int magazineCapacity = 1)
        {
            Facility = facility; Frame = frame; Desired = desired; Applied = applied; Armed = armed;
            Cooldown = cooldown; Reason = reason; BufferedShots = bufferedShots; MagazineCapacity = magazineCapacity;
        }
    }
    public readonly struct DefenseHitResult
    {
        public string Facility { get; }
        public string Character { get; }
        internal DefenseHitResult(string facility, string character)
        {
            if (string.IsNullOrWhiteSpace(facility) || string.IsNullOrWhiteSpace(character)) throw new ArgumentException("Invalid defense hit result.");
            Facility = facility; Character = character;
        }
    }
    public readonly struct DefenseActivationResult
    {
        public string Facility { get; }
        public int TargetCount { get; }
        public int AppliedEffects { get; }
        public TrapLoadoutDefinition Loadout { get; }
        internal DefenseActivationResult(string facility, int targetCount, int appliedEffects, TrapLoadoutDefinition loadout)
        { Facility = facility; TargetCount = targetCount; AppliedEffects = appliedEffects; Loadout = loadout; }
    }
}
