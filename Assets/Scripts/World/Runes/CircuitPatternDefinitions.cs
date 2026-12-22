using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runes
{
    public enum CorruptionState { None, CorruptedBonus, CursedLocked }
    public enum CorruptionBonusKind { None, FixedMultiSplitCost, RoomResonanceAllySafe }

    public sealed class CircuitSlotNode
    {
        public int Index { get; }
        public int ParentIndex { get; }
        public int Depth { get; }
        public IReadOnlyList<int> ChildIndices { get; }
        public bool IsCrackedSlot { get; }

        public CircuitSlotNode(int index, int parentIndex, int depth, IEnumerable<int> childIndices = null,
            bool isCrackedSlot = false)
        {
            if (index < 0 || index >= CircuitPatternDefinition.MaxSlotCount
                || parentIndex < -1 || parentIndex >= CircuitPatternDefinition.MaxSlotCount
                || depth < 0 || depth >= CircuitPatternDefinition.MaxSlotCount)
                throw new ArgumentException("Invalid slot index, parent or depth.");
            Index = index;
            ParentIndex = parentIndex;
            Depth = depth;
            ChildIndices = new List<int>(childIndices ?? Array.Empty<int>()).AsReadOnly();
            IsCrackedSlot = isCrackedSlot;
        }
    }

    public sealed class CircuitPatternDefinition
    {
        public const int MinSlotCount = 2;
        public const int MaxSlotCount = 12;

        public string Id { get; }
        public string DisplayName { get; }
        public RuneTier Tier { get; }
        public IReadOnlyList<CircuitHostKind> AllowedHosts { get; }
        public IReadOnlyList<CircuitSlotNode> Slots { get; }
        public int DefaultTriggerSlotIndex { get; }
        public bool TriggerMovable { get; }
        public bool IndiscriminateTrigger { get; }
        public double IndiscriminatePowerBonus { get; }

        public CircuitPatternDefinition(string id, string displayName, RuneTier tier,
            IEnumerable<CircuitHostKind> allowedHosts, IEnumerable<CircuitSlotNode> slots,
            int defaultTriggerSlotIndex = 0, bool? triggerMovable = null,
            bool indiscriminateTrigger = false, double indiscriminatePowerBonus = 0)
        {
            Id = RuneRules.Key(id);
            DisplayName = RuneRules.Key(displayName);
            var hosts = new List<CircuitHostKind>(allowedHosts);
            foreach (var host in hosts)
                if (!Enum.IsDefined(typeof(CircuitHostKind), host)) throw new ArgumentException("Invalid host " + id);
            if (hosts.Count == 0 || !Enum.IsDefined(typeof(RuneTier), tier) || (triggerMovable == true && tier != RuneTier.Legendary))
                throw new ArgumentException("Invalid pattern " + id);
            AllowedHosts = hosts.AsReadOnly();
            Tier = tier;
            Slots = Validate(slots);
            foreach (var slot in Slots)
                if (slot.IsCrackedSlot) throw new ArgumentException("Cracks belong to pattern instances.");
            if (defaultTriggerSlotIndex < 0 || defaultTriggerSlotIndex >= Slots.Count)
                throw new ArgumentOutOfRangeException(nameof(defaultTriggerSlotIndex));
            DefaultTriggerSlotIndex = defaultTriggerSlotIndex;
            TriggerMovable = triggerMovable ?? tier == RuneTier.Legendary;
            IndiscriminateTrigger = indiscriminateTrigger;
            IndiscriminatePowerBonus = RuneRules.Number(indiscriminatePowerBonus);
        }

        internal static IReadOnlyList<CircuitSlotNode> Validate(IEnumerable<CircuitSlotNode> nodes)
        {
            var list = new List<CircuitSlotNode>(nodes);
            if (list.Count < MinSlotCount || list.Count > MaxSlotCount)
                throw new ArgumentException($"Expected {MinSlotCount} to {MaxSlotCount} slots.");
            var slots = new CircuitSlotNode[list.Count];
            foreach (var node in list)
            {
                if (node == null || node.Index >= slots.Length || slots[node.Index] != null)
                    throw new ArgumentException("Missing or duplicate slot index.");
                slots[node.Index] = node;
            }
            // Every non-root has one incoming edge and strictly greater depth than its parent.
            int roots = 0, edges = 0;
            var seen = new bool[list.Count];
            foreach (var node in slots)
            {
                if (node.ParentIndex == -1)
                {
                    roots++;
                    if (node.Depth != 0) throw new ArgumentException("Root must have depth zero.");
                }
                foreach (int c in node.ChildIndices)
                {
                    if (c < 0 || c >= slots.Length || seen[c] || slots[c].ParentIndex != node.Index
                        || slots[c].Depth != node.Depth + 1) throw new ArgumentException("Inconsistent tree edge.");
                    seen[c] = true;
                    edges++;
                }
            }
            if (roots != 1 || edges != list.Count - 1) throw new ArgumentException("Disconnected pattern.");
            return Array.AsReadOnly(slots);
        }
    }

    public sealed class CircuitPatternInstance
    {
        public string InstanceId { get; }
        public string PatternId => Definition.Id;
        public CircuitPatternDefinition Definition { get; }
        public int TriggerSlotIndex { get; }
        public IReadOnlyList<CircuitSlotNode> Slots { get; }
        public int InitialSlotCount { get; }
        public bool IsProceduralShape { get; }
        public int ExtraSlots => Slots.Count - InitialSlotCount;
        public IReadOnlyList<int> CrackedSlotIndices { get; }
        public CorruptionState CorruptionState { get; }
        public CorruptionBonusKind CorruptionBonusKind { get; }
        public bool IsLocked => CorruptionState == CorruptionState.CursedLocked;
        public int RerollCount { get; }

        internal CircuitPatternInstance(string id, CircuitPatternDefinition definition, int trigger,
            IReadOnlyList<CircuitSlotNode> slots, int rerolls = 0, CorruptionState state = CorruptionState.None,
            CorruptionBonusKind bonus = CorruptionBonusKind.None, int initialSlotCount = 0, bool isProceduralShape = false)
        {
            InstanceId = RuneRules.Key(id);
            Definition = definition;
            TriggerSlotIndex = trigger;
            Slots = slots;
            InitialSlotCount = initialSlotCount > 0 ? initialSlotCount : definition.Slots.Count;
            IsProceduralShape = isProceduralShape;
            RerollCount = rerolls;
            CorruptionState = state;
            CorruptionBonusKind = bonus;
            var cracks = new List<int>();
            foreach (var slot in slots)
                if (slot.IsCrackedSlot) cracks.Add(slot.Index);
            CrackedSlotIndices = cracks.AsReadOnly();
            if (trigger < 0 || trigger >= slots.Count
                || (!isProceduralShape && trigger != definition.DefaultTriggerSlotIndex && !definition.TriggerMovable)
                || InitialSlotCount < CircuitPatternDefinition.MinSlotCount || InitialSlotCount > CircuitPatternDefinition.MaxSlotCount
                || ExtraSlots < 0 || rerolls < ExtraSlots + cracks.Count
                || !Enum.IsDefined(typeof(CorruptionState), state) || !Enum.IsDefined(typeof(CorruptionBonusKind), bonus)
                || (state == CorruptionState.CorruptedBonus) != (bonus != CorruptionBonusKind.None))
                throw new ArgumentException("Inconsistent pattern instance " + id);
        }
    }

    public static class CircuitPatternGenerator
    {
        public static IReadOnlyList<CircuitSlotNode> GenerateSlots(int nodeCount, int branchCount, uint seed,
            int preTriggerSlots = 0)
        {
            if (!TryGenerateSlots(nodeCount, branchCount, seed, out var slots, out string reason, preTriggerSlots))
                throw new ArgumentException(reason);
            return slots;
        }

        public static bool TryGenerateSlots(int nodeCount, int branchCount, uint seed,
            out IReadOnlyList<CircuitSlotNode> slots, out string reason, int preTriggerSlots = 0)
        {
            slots = null;
            if (nodeCount < CircuitPatternDefinition.MinSlotCount || nodeCount > CircuitPatternDefinition.MaxSlotCount)
                return RuneRules.Fail($"Node count must be between {CircuitPatternDefinition.MinSlotCount} and {CircuitPatternDefinition.MaxSlotCount}.", out reason);
            if (preTriggerSlots < 0 || preTriggerSlots > nodeCount - 2)
                return RuneRules.Fail("Pre-trigger slots must leave a trigger and at least one post-trigger slot.", out reason);
            int postSubtreeNodes = nodeCount - preTriggerSlots;
            int maxBranches = (postSubtreeNodes - 1) / 2;
            if (branchCount < 0 || branchCount > maxBranches)
                return RuneRules.Fail($"Branch count must be between 0 and {maxBranches} for {nodeCount} nodes ({preTriggerSlots} pre-trigger).", out reason);

            var parents = new int[nodeCount];
            parents[0] = -1;
            for (int i = 1; i <= preTriggerSlots; i++) parents[i] = i - 1;

            var leaves = new List<int>(branchCount + 1) { preTriggerSlots };
            int nextIndex = preTriggerSlots + 1;
            int remainingForks = branchCount;
            int remainingChains = (postSubtreeNodes - 1) - 2 * branchCount;
            uint rng = seed;

            while (remainingForks > 0 || remainingChains > 0)
            {
                bool fork = remainingForks > 0 && (remainingChains == 0
                    || NextInt(ref rng, remainingForks + remainingChains) < remainingForks);
                int leafPos = NextInt(ref rng, leaves.Count);
                int parent = leaves[leafPos];
                if (fork)
                {
                    int left = nextIndex++;
                    int right = nextIndex++;
                    parents[left] = parent;
                    parents[right] = parent;
                    leaves[leafPos] = left;
                    leaves.Add(right);
                    remainingForks--;
                }
                else
                {
                    int child = nextIndex++;
                    parents[child] = parent;
                    leaves[leafPos] = child;
                    remainingChains--;
                }
            }

            var depths = new int[nodeCount];
            var children = new List<int>[nodeCount];
            for (int i = 0; i < nodeCount; i++) children[i] = new List<int>();
            for (int i = 1; i < nodeCount; i++)
            {
                int p = parents[i];
                depths[i] = depths[p] + 1;
                children[p].Add(i);
            }
            var nodes = new CircuitSlotNode[nodeCount];
            for (int i = 0; i < nodeCount; i++)
                nodes[i] = new CircuitSlotNode(i, parents[i], depths[i], children[i]);

            slots = CircuitPatternDefinition.Validate(nodes);
            reason = null;
            return true;
        }

        public static int CountBranchNodes(IReadOnlyList<CircuitSlotNode> slots)
        {
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            int count = 0;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].ChildIndices.Count > 1) count++;
            return count;
        }

        public static int MaxDepth(IReadOnlyList<CircuitSlotNode> slots)
        {
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            int max = 0;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].Depth > max) max = slots[i].Depth;
            return max;
        }

        private static int NextInt(ref uint seed, int exclusiveUpperBound)
        {
            unchecked
            {
                uint x = seed += 0x9e3779b9u;
                x = (x ^ (x >> 16)) * 0x7feb352du;
                x = (x ^ (x >> 15)) * 0x846ca68bu;
                x ^= x >> 16;
                return (int)(x % (uint)exclusiveUpperBound);
            }
        }
    }
}
