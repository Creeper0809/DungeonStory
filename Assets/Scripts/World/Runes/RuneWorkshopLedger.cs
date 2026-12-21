using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using static DungeonStory.World.Runes.RuneRules;

namespace DungeonStory.World.Runes
{
    public sealed partial class RuneWorkshopLedger : IRuneWorkshopCommands, IRuneWorkshopQueries
    {
        private sealed class State
        {
            internal readonly Dictionary<string, int> Counts = new Dictionary<string, int>();
            internal readonly Dictionary<string, CircuitPatternInstance> Patterns = new Dictionary<string, CircuitPatternInstance>();
            internal readonly Dictionary<CircuitHostKey, HostCircuitBinding> Hosts = new Dictionary<CircuitHostKey, HostCircuitBinding>();
            internal readonly List<CircuitHostKey> Cooling = new List<CircuitHostKey>();
            internal readonly ReadOnlyDictionary<string, int> CountView;
            internal readonly ReadOnlyDictionary<string, CircuitPatternInstance> PatternView;
            internal readonly ReadOnlyDictionary<CircuitHostKey, HostCircuitBinding> HostView;
            internal int Reengrave, Corrupt;
            internal uint Seed;

            internal State(uint seed)
            {
                Seed = seed;
                CountView = new ReadOnlyDictionary<string, int>(Counts);
                PatternView = new ReadOnlyDictionary<string, CircuitPatternInstance>(Patterns);
                HostView = new ReadOnlyDictionary<CircuitHostKey, HostCircuitBinding>(Hosts);
            }

            internal HostCircuitBinding Find(string id)
            {
                foreach (var pair in Hosts)
                    if (pair.Value.PatternInstanceId == id) return pair.Value;
                return null;
            }

            internal void AddBinding(HostCircuitBinding binding)
            {
                Hosts.Add(binding.Host, binding);
                if (binding.Host.TriggerSlot != CharacterTriggerSlot.OnHit) return;
                // Reserve during configuration, never on the first hit.
                if (Cooling.Capacity < Hosts.Count) Cooling.Capacity = Math.Max(Hosts.Count, 4 + Cooling.Capacity * 2);
                if (binding.InternalCooldownRemaining > 0) Cooling.Add(binding.Host);
            }
        }

        private State state;
        private readonly IRuneEngravingPayment payment;
        private bool paying;
        internal bool Busy => paying || executing;
        private bool executing;
        internal int RestoreGeneration { get; private set; }
        public RuneCatalog Catalog { get; }
        public long Revision { get; private set; }
        public event Action<CircuitHostKey, RuneCorruptionOutcome> CorruptionCommitted;
        public int FreeReengraveCharges => state.Reengrave;
        public int FreeCorruptCharges => state.Corrupt;
        public IReadOnlyDictionary<string, int> OwnedRunes => state.CountView;
        public IReadOnlyDictionary<string, CircuitPatternInstance> PatternInstances => state.PatternView;
        public IReadOnlyDictionary<CircuitHostKey, HostCircuitBinding> HostBindings => state.HostView;
        private RuneEngravingPolicy Policy => Catalog.EngravingPolicy;

        public RuneWorkshopLedger(RuneCatalog catalog, uint seed = 1, IRuneEngravingPayment payment = null,
            bool grantStarterKit = false)
        {
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.payment = payment;
            state = new State(seed);
            if (!grantStarterKit) return;
            foreach (string id in catalog.StarterKit.RuneIds)
                if (!TryGrantRune(id, 1, out string failure)) throw new InvalidOperationException(failure);
            int n = 0;
            foreach (string id in catalog.StarterKit.PatternIds)
                if (!TryGrantPattern(id, "starter-" + (++n), out string error)) throw new InvalidOperationException(error);
        }

        public int GetRuneCount(string runeId) => runeId != null && state.Counts.TryGetValue(runeId, out int count) ? count : 0;
        public bool TryGetBinding(CircuitHostKey host, out HostCircuitBinding binding) => state.Hosts.TryGetValue(host, out binding);

        public bool TryGrantRune(string runeId, int count, out string reason)
        {
            if (Busy || runeId == null || !Catalog.Runes.ContainsKey(runeId) || count <= 0)
                return Fail("Busy workshop, unknown rune or invalid grant.", out reason);
            if (count > int.MaxValue - TotalOwned(runeId)) return Fail("Rune inventory overflow.", out reason);
            state.Counts[runeId] = GetRuneCount(runeId) + count;
            return Changed(out reason);
        }

        private int TotalOwned(string id)
        {
            int total = GetRuneCount(id);
            foreach (var host in state.Hosts)
                foreach (var slot in host.Value.Runes)
                    if (slot.Value == id) total++;
            return total;
        }

        public bool TryGrantCharges(int reengrave, int corrupt, out string reason)
        {
            if (Busy || reengrave < 0 || corrupt < 0 || (reengrave == 0 && corrupt == 0)
                || reengrave > int.MaxValue - state.Reengrave || corrupt > int.MaxValue - state.Corrupt)
                return Fail("Busy workshop or invalid charge grant.", out reason);
            state.Reengrave += reengrave;
            state.Corrupt += corrupt;
            return Changed(out reason);
        }

        public bool TryGrantPattern(string patternId, string instanceId, out string reason)
        {
            if (Busy || patternId == null || !Catalog.Patterns.TryGetValue(patternId, out var definition))
                return Fail("Busy workshop or unknown pattern.", out reason);
            if (string.IsNullOrWhiteSpace(instanceId) || instanceId.Trim() != instanceId || state.Patterns.ContainsKey(instanceId))
                return Fail("Invalid or duplicate instance id.", out reason);
            state.Patterns.Add(instanceId, new CircuitPatternInstance(instanceId, definition,
                definition.DefaultTriggerSlotIndex, definition.Slots));
            return Changed(out reason);
        }

        public bool TryGrantRandomPattern(string patternId, string instanceId, int nodeCount, int branchCount,
            out string reason, int preTriggerSlots = 0, uint? seed = null)
        {
            if (Busy || patternId == null || !Catalog.Patterns.TryGetValue(patternId, out var definition))
                return Fail("Busy workshop or unknown pattern.", out reason);
            if (string.IsNullOrWhiteSpace(instanceId) || instanceId.Trim() != instanceId || state.Patterns.ContainsKey(instanceId))
                return Fail("Invalid or duplicate instance id.", out reason);
            uint nextSeed = state.Seed;
            uint generationSeed = seed ?? unchecked(nextSeed += 0x9e3779b9u);
            if (!CircuitPatternGenerator.TryGenerateSlots(nodeCount, branchCount, generationSeed, out var slots, out reason, preTriggerSlots))
                return false;
            state.Patterns.Add(instanceId, new CircuitPatternInstance(instanceId, definition,
                preTriggerSlots, slots, initialSlotCount: slots.Count, isProceduralShape: true));
            if (!seed.HasValue) state.Seed = nextSeed;
            return Changed(out reason);
        }

        public bool TryBindPattern(CircuitHostKey host, string patternInstanceId, out string reason)
        {
            if (Busy || patternInstanceId == null || !state.Patterns.TryGetValue(patternInstanceId, out var p)
                || host.HostId == null || !Allows(p, host.Kind))
                return Fail("Busy workshop or unsupported host or pattern.", out reason);
            if (state.Hosts.ContainsKey(host) || state.Find(patternInstanceId) != null)
                return Fail("Host or pattern already bound.", out reason);
            var draft = new HostCircuitBinding(host, patternInstanceId);
            if (!Compile(draft, p, out reason)) return false;
            state.AddBinding(draft);
            return Changed(out reason);
        }

        private static bool Allows(CircuitPatternInstance p, CircuitHostKind kind)
        {
            foreach (var allowed in p.Definition.AllowedHosts) if (kind == allowed) return true;
            return false;
        }

        public bool TryUnbindPattern(CircuitHostKey host, out string reason)
        {
            if (!Editable(host, out var current, out reason)) return false;
            if (current.InternalCooldownRemaining > 0) return Fail("On-hit cooldown is active.", out reason);
            foreach (var pair in state.Hosts)
                if (pair.Value.RelayTargetHost == host) return Fail("Remove incoming relay first.", out reason);
            RemoveBinding(current);
            return Changed(out reason);
        }

        private void RemoveBinding(HostCircuitBinding binding)
        {
            foreach (var slot in binding.Runes) state.Counts[slot.Value] = GetRuneCount(slot.Value) + 1;
            if (binding.InternalCooldownRemaining > 0) state.Cooling.Remove(binding.Host);
            state.Hosts.Remove(binding.Host);
        }

        private bool Editable(CircuitHostKey host, out HostCircuitBinding binding, out string reason)
        {
            if (!TryGetBinding(host, out binding)) return Fail("No pattern bound to this host.", out reason);
            if (Busy) return Fail("Workshop is executing.", out reason);
            if (state.Patterns[binding.PatternInstanceId].IsLocked) return Fail("Cursed pattern is locked.", out reason);
            reason = null;
            return true;
        }

        public bool TryMoveTrigger(string patternInstanceId, int slotIndex, out string reason)
        {
            if (Busy || patternInstanceId == null || !state.Patterns.TryGetValue(patternInstanceId, out var p)
                || !p.Definition.TriggerMovable || p.IsLocked) return Fail("Trigger is locked or fixed.", out reason);
            if (slotIndex < 0 || slotIndex >= p.Slots.Count || slotIndex == p.TriggerSlotIndex)
                return Fail("Invalid trigger destination.", out reason);
            var replacement = new CircuitPatternInstance(p.InstanceId, p.Definition, slotIndex, p.Slots, p.RerollCount,
                p.CorruptionState, p.CorruptionBonusKind, p.InitialSlotCount, p.IsProceduralShape);
            if (!PrepareReplacement(replacement, out var draft, out reason)) return false;
            Replace(replacement, draft);
            return Changed(out reason);
        }

        private bool PrepareReplacement(CircuitPatternInstance replacement, out HostCircuitBinding draft, out string reason)
        {
            var current = state.Find(replacement.InstanceId);
            draft = current == null ? null : new HostCircuitBinding(current.Host, replacement.InstanceId, current);
            reason = null;
            return draft == null || Compile(draft, replacement, out reason);
        }

        private void Replace(CircuitPatternInstance pattern, HostCircuitBinding binding)
        {
            state.Patterns[pattern.InstanceId] = pattern;
            if (binding != null) state.Hosts[binding.Host] = binding;
        }

        private bool Compile(HostCircuitBinding draft, CircuitPatternInstance pattern, out string reason)
        {
            draft.CompiledCircuit = CircuitCompiler.Compile(Catalog, pattern, draft.SlotRunes,
                draft.SlotPrimaryItemIds, draft.SlotSecondaryItemIds);
            reason = draft.CompiledCircuit.ValidationError;
            if (reason != null) return false;
            if (draft.RelayTargetHost.HasValue && !draft.CompiledCircuit.HasRelay)
                return Fail("Relay target without relay slot.", out reason);
            if (draft.AccumulationCount >= draft.CompiledCircuit.AccumulationPeriod)
                return Fail("Incompatible stored accumulation.", out reason);
            return true;
        }

        public bool TryEquipRune(CircuitHostKey host, int slotIndex, string runeId, out string reason,
            string primaryItemId = null, string secondaryItemId = null)
        {
            if (!Editable(host, out var current, out reason)) return false;
            if (GetRuneCount(runeId) < 1) return Fail("Rune unavailable.", out reason);
            if (current.Runes.ContainsKey(slotIndex)) return Fail("Occupied slot.", out reason);
            var draft = new HostCircuitBinding(host, current.PatternInstanceId, current);
            draft.Runes.Add(slotIndex, runeId);
            if (primaryItemId != null) draft.Primary.Add(slotIndex, primaryItemId);
            if (secondaryItemId != null) draft.Secondary.Add(slotIndex, secondaryItemId);
            if (!Compile(draft, state.Patterns[current.PatternInstanceId], out reason)) return false;
            state.Counts[runeId]--;
            state.Hosts[host] = draft;
            return Changed(out reason);
        }

        public bool TryUnequipRune(CircuitHostKey host, int slotIndex, out string reason)
        {
            if (!Editable(host, out var current, out reason)) return false;
            if (!current.Runes.TryGetValue(slotIndex, out string id)) return Fail("Empty slot.", out reason);
            var draft = new HostCircuitBinding(host, current.PatternInstanceId, current);
            draft.Runes.Remove(slotIndex);
            draft.Primary.Remove(slotIndex);
            draft.Secondary.Remove(slotIndex);
            if (slotIndex == current.CompiledCircuit.RelaySlotIndex) draft.RelayTargetHost = null;
            if (!Compile(draft, state.Patterns[current.PatternInstanceId], out reason)) return false;
            state.Counts[id] = GetRuneCount(id) + 1;
            state.Hosts[host] = draft;
            return Changed(out reason);
        }

        public bool TrySetMaterials(CircuitHostKey host, int slotIndex, string primaryItemId, string secondaryItemId, out string reason)
        {
            if (!Editable(host, out var current, out reason)) return false;
            if (!current.Runes.ContainsKey(slotIndex)) return Fail("Empty slot.", out reason);
            var draft = new HostCircuitBinding(host, current.PatternInstanceId, current);
            if (primaryItemId == null) draft.Primary.Remove(slotIndex); else draft.Primary[slotIndex] = primaryItemId;
            if (secondaryItemId == null) draft.Secondary.Remove(slotIndex); else draft.Secondary[slotIndex] = secondaryItemId;
            if (!Compile(draft, state.Patterns[current.PatternInstanceId], out reason)) return false;
            state.Hosts[host] = draft;
            return Changed(out reason);
        }

        public bool TrySetRelayTarget(CircuitHostKey host, CircuitHostKey? target, out string reason)
        {
            if (!Editable(host, out var current, out reason)) return false;
            if (!current.CompiledCircuit.HasRelay) return Fail("Relay slot required.", out reason);
            var draft = new HostCircuitBinding(host, current.PatternInstanceId, current)
                { RelayTargetHost = target, CompiledCircuit = current.CompiledCircuit };
            if (!ValidateGraph(state, draft, out reason)) return false;
            state.Hosts[host] = draft;
            return Changed(out reason);
        }

        // One outgoing edge per host. Starting at every host also checks chains entering the edited host.
        private bool ValidateGraph(State candidate, HostCircuitBinding replacement, out string reason)
        {
            var path = new HashSet<CircuitHostKey>();
            foreach (var entry in candidate.Hosts)
            {
                path.Clear();
                var node = entry.Value;
                while (true)
                {
                    if (replacement != null && node.Host == replacement.Host) node = replacement;
                    if (!path.Add(node.Host)) return Fail("Cyclic relay.", out reason);
                    if (!node.RelayTargetHost.HasValue) break;
                    if (path.Count > Policy.MaxRelayHops) return Fail("Relay hop limit exceeded.", out reason);
                    if (!candidate.Hosts.TryGetValue(node.RelayTargetHost.Value, out node))
                        return Fail("Unknown relay target.", out reason);
                }
            }
            reason = null;
            return true;
        }

        private bool Changed(out string reason)
        {
            Revision++;
            reason = null;
            return true;
        }

        internal void BeginExecution() => executing = true;
        internal void EndExecution() => executing = false;

        internal int RegisterTrigger(HostCircuitBinding binding)
        {
            int next = binding.AccumulationCount + 1;
            if (binding.CompiledCircuit.AccumulationPeriod > 1)
            {
                binding.AccumulationCount = next % binding.CompiledCircuit.AccumulationPeriod;
                Revision++;
            }
            if (binding.Host.TriggerSlot == CharacterTriggerSlot.OnHit)
            {
                binding.InternalCooldownRemaining = Policy.DefaultOnHitCooldownSeconds *
                    Math.Max(1, binding.CompiledCircuit.CooldownMultiplier);
                state.Cooling.Add(binding.Host);
                Revision++;
            }
            return next;
        }

        internal void AdvanceCooldowns(double seconds)
        {
            if (seconds == 0) return;
            for (int i = state.Cooling.Count - 1; i >= 0; i--)
            {
                var binding = state.Hosts[state.Cooling[i]];
                binding.InternalCooldownRemaining = Math.Max(0, binding.InternalCooldownRemaining - seconds);
                if (binding.InternalCooldownRemaining == 0)
                {
                    int last = state.Cooling.Count - 1;
                    state.Cooling[i] = state.Cooling[last];
                    state.Cooling.RemoveAt(last);
                }
                Revision++;
            }
        }

        internal bool Overloads(double chance)
        {
            if (chance <= 0) return false;
            Revision++;
            return Roll(ref state.Seed) < chance;
        }

        private static double Roll(ref uint seed)
        {
            // Full-period 32-bit state increment, including seed zero, followed by integer mixing.
            unchecked
            {
                uint x = seed += 0x9e3779b9u;
                x = (x ^ (x >> 16)) * 0x7feb352du;
                x = (x ^ (x >> 15)) * 0x846ca68bu;
                return (x ^ (x >> 16)) / 4294967296.0;
            }
        }
    }
}
