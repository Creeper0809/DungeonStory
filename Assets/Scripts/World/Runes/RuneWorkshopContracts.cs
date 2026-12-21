using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DungeonStory.World.Runes
{
    public readonly struct CircuitHostKey : IEquatable<CircuitHostKey>
    {
        public CircuitHostKind Kind { get; }
        public string HostId { get; }
        public CharacterTriggerSlot TriggerSlot { get; }

        public CircuitHostKey(CircuitHostKind kind, string hostId, CharacterTriggerSlot triggerSlot = CharacterTriggerSlot.None)
        {
            if ((uint)kind > (uint)CircuitHostKind.Character || (uint)triggerSlot > (uint)CharacterTriggerSlot.NearDeath
                || (kind == CircuitHostKind.Character) != (triggerSlot != CharacterTriggerSlot.None))
                throw new ArgumentException("Invalid trigger slot for host " + hostId);
            Kind = kind;
            HostId = RuneRules.Key(hostId);
            TriggerSlot = triggerSlot;
        }

        public bool Equals(CircuitHostKey other) => Kind == other.Kind && HostId == other.HostId && TriggerSlot == other.TriggerSlot;
        public override bool Equals(object obj) => obj is CircuitHostKey other && Equals(other);
        public override int GetHashCode() => unchecked((HostId?.GetHashCode() ?? 0) * 31 + (int)Kind * 7 + (int)TriggerSlot);
        public static bool operator ==(CircuitHostKey a, CircuitHostKey b) => a.Equals(b);
        public static bool operator !=(CircuitHostKey a, CircuitHostKey b) => !a.Equals(b);
    }

    public sealed class HostCircuitBinding
    {
        public CircuitHostKey Host { get; }
        public string PatternInstanceId { get; }
        public IReadOnlyDictionary<int, string> SlotRunes { get; }
        public IReadOnlyDictionary<int, string> SlotPrimaryItemIds { get; }
        public IReadOnlyDictionary<int, string> SlotSecondaryItemIds { get; }
        public CircuitHostKey? RelayTargetHost { get; internal set; }
        public int AccumulationCount { get; internal set; }
        public double InternalCooldownRemaining { get; internal set; }
        public CompiledCircuit CompiledCircuit { get; internal set; }

        internal readonly Dictionary<int, string> Runes = new Dictionary<int, string>();
        internal readonly Dictionary<int, string> Primary = new Dictionary<int, string>();
        internal readonly Dictionary<int, string> Secondary = new Dictionary<int, string>();

        internal HostCircuitBinding(CircuitHostKey host, string instanceId, HostCircuitBinding source = null)
        {
            Host = host;
            PatternInstanceId = instanceId;
            SlotRunes = new ReadOnlyDictionary<int, string>(Runes);
            SlotPrimaryItemIds = new ReadOnlyDictionary<int, string>(Primary);
            SlotSecondaryItemIds = new ReadOnlyDictionary<int, string>(Secondary);
            if (source == null) return;
            foreach (var pair in source.Runes) Runes.Add(pair.Key, pair.Value);
            foreach (var pair in source.Primary) Primary.Add(pair.Key, pair.Value);
            foreach (var pair in source.Secondary) Secondary.Add(pair.Key, pair.Value);
            RelayTargetHost = source.RelayTargetHost;
            InternalCooldownRemaining = source.InternalCooldownRemaining;
            AccumulationCount = source.AccumulationCount;
        }
    }

    public interface IRuneWorkshopQueries
    {
        RuneCatalog Catalog { get; }
        long Revision { get; }
        int FreeReengraveCharges { get; }
        int FreeCorruptCharges { get; }
        IReadOnlyDictionary<string, int> OwnedRunes { get; }
        IReadOnlyDictionary<string, CircuitPatternInstance> PatternInstances { get; }
        IReadOnlyDictionary<CircuitHostKey, HostCircuitBinding> HostBindings { get; }
        int GetRuneCount(string runeId);
        bool TryGetBinding(CircuitHostKey host, out HostCircuitBinding binding);
    }

    public interface IRuneWorkshopCommands
    {
        bool TryGrantRune(string runeId, int count, out string reason);
        bool TryGrantPattern(string patternId, string instanceId, out string reason);
        bool TryGrantRandomPattern(string patternId, string instanceId, int nodeCount, int branchCount,
            out string reason, int preTriggerSlots = 0, uint? seed = null);
        bool TryGrantCharges(int reengrave, int corrupt, out string reason);
        bool TryBindPattern(CircuitHostKey host, string patternInstanceId, out string reason);
        bool TryUnbindPattern(CircuitHostKey host, out string reason);
        bool TryMoveTrigger(string patternInstanceId, int slotIndex, out string reason);
        bool TryEquipRune(CircuitHostKey host, int slotIndex, string runeId, out string reason,
            string primaryItemId = null, string secondaryItemId = null);
        bool TryUnequipRune(CircuitHostKey host, int slotIndex, out string reason);
        bool TrySetMaterials(CircuitHostKey host, int slotIndex, string primaryItemId, string secondaryItemId, out string reason);
        bool TrySetRelayTarget(CircuitHostKey host, CircuitHostKey? target, out string reason);
        bool TryTransmuteCatalyst(IReadOnlyList<string> inputRuneIds, string catalystItemId,
            IReadOnlyList<string> catalystTags, int dungeonCoreLevel, out string createdRuneId, out string reason);
        bool TryReengravePattern(string patternInstanceId, int dungeonCoreLevel, bool useFreeCharge,
            out RuneReengraveOutcome outcome, out string reason);
        bool TryCorruptEngraving(string patternInstanceId, int dungeonCoreLevel, bool useFreeCharge,
            out RuneCorruptionOutcome outcome, out string reason);
    }
}
