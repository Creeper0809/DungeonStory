using System;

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
    public interface IDefenseActivationClaim
    {
        bool Commit(out string reason);
        void Release();
    }
    public interface IDefenseTuning
    {
        bool TryConfigure(string facility, TrapLoadoutDefinition loadout, out string reason);
        bool TrySetArmed(string facility, bool armed, out string reason);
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
        public string Reason { get; }
        internal DefenseTuningView(string facility, TrapFrameDefinition frame, TrapLoadoutDefinition desired,
            TrapLoadoutDefinition applied, bool armed, double cooldown, string reason)
        { Facility = facility; Frame = frame; Desired = desired; Applied = applied; Armed = armed; Cooldown = cooldown; Reason = reason; }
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
