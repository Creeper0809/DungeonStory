using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runes
{
    [Serializable]
    public sealed class RuneWorkshopCheckpoint
    {
        public int Version = 1;
        public uint Seed;
        public int FreeReengraveCharges;
        public int FreeCorruptCharges;
        public List<SavedRuneCount> OwnedRunes = new List<SavedRuneCount>();
        public List<SavedPatternInstance> Patterns = new List<SavedPatternInstance>();
        public List<SavedHostBinding> Hosts = new List<SavedHostBinding>();
        public List<SavedRelayLink> Relays = new List<SavedRelayLink>();
    }

    [Serializable]
    public sealed class SavedRuneCount
    {
        public string RuneId;
        public int Count;
    }

    [Serializable]
    public sealed class SavedPatternInstance
    {
        public string InstanceId;
        public string PatternId;
        public int TriggerSlotIndex;
        public int RerollCount;
        public CorruptionState CorruptionState;
        public CorruptionBonusKind CorruptionBonusKind;
        public int InitialSlotCount;
        public bool IsProceduralShape;
        public List<SavedCircuitNode> Slots = new List<SavedCircuitNode>();
    }

    [Serializable]
    public sealed class SavedCircuitNode
    {
        public int ParentIndex;
        public int Depth;
        public List<int> ChildIndices;
        public bool IsCrackedSlot;
    }

    [Serializable]
    public sealed class SavedHostBinding
    {
        public CircuitHostKind Kind;
        public string HostId;
        public CharacterTriggerSlot TriggerSlot;
        public string PatternInstanceId;
        public int AccumulationCount;
        public double InternalCooldownRemaining;
        public List<SavedSlotBinding> Slots = new List<SavedSlotBinding>();
    }

    [Serializable]
    public sealed class SavedSlotBinding
    {
        public int SlotIndex;
        public string RuneId;
        public string PrimaryItemId;
        public string SecondaryItemId;
    }

    [Serializable]
    public sealed class SavedRelayLink
    {
        public CircuitHostKind SourceKind;
        public string SourceHostId;
        public CharacterTriggerSlot SourceTriggerSlot;
        public CircuitHostKind TargetKind;
        public string TargetHostId;
        public CharacterTriggerSlot TargetTriggerSlot;
    }

    public sealed partial class RuneWorkshopLedger
    {
        public RuneWorkshopCheckpoint Capture()
        {
            if (Busy) throw new InvalidOperationException("Cannot capture during a transaction.");
            var checkpoint = new RuneWorkshopCheckpoint { Seed = state.Seed, FreeReengraveCharges = state.Reengrave,
                FreeCorruptCharges = state.Corrupt };
            foreach (var item in state.Counts)
                checkpoint.OwnedRunes.Add(new SavedRuneCount { RuneId = item.Key, Count = item.Value });
            foreach (var pair in state.Patterns)
            {
                var pattern = pair.Value;
                var saved = new SavedPatternInstance {
                    InstanceId = pair.Key, PatternId = pattern.PatternId, TriggerSlotIndex = pattern.TriggerSlotIndex,
                    RerollCount = pattern.RerollCount, CorruptionState = pattern.CorruptionState,
                    CorruptionBonusKind = pattern.CorruptionBonusKind,
                    InitialSlotCount = pattern.InitialSlotCount, IsProceduralShape = pattern.IsProceduralShape
                };
                foreach (var slot in pattern.Slots)
                    saved.Slots.Add(new SavedCircuitNode { ParentIndex = slot.ParentIndex, Depth = slot.Depth,
                        ChildIndices = new List<int>(slot.ChildIndices), IsCrackedSlot = slot.IsCrackedSlot });
                checkpoint.Patterns.Add(saved);
            }
            foreach (var pair in state.Hosts)
            {
                var host = pair.Key;
                var binding = pair.Value;
                var saved = new SavedHostBinding {
                    Kind = host.Kind, HostId = host.HostId, TriggerSlot = host.TriggerSlot,
                    PatternInstanceId = binding.PatternInstanceId, AccumulationCount = binding.AccumulationCount,
                    InternalCooldownRemaining = binding.InternalCooldownRemaining
                };
                foreach (var slot in binding.Runes)
                {
                    binding.Primary.TryGetValue(slot.Key, out var primary);
                    binding.Secondary.TryGetValue(slot.Key, out var secondary);
                    saved.Slots.Add(new SavedSlotBinding { SlotIndex = slot.Key, RuneId = slot.Value,
                        PrimaryItemId = primary, SecondaryItemId = secondary });
                }
                checkpoint.Hosts.Add(saved);
                if (!binding.RelayTargetHost.HasValue) continue;
                var target = binding.RelayTargetHost.Value;
                checkpoint.Relays.Add(new SavedRelayLink {
                    SourceKind = host.Kind, SourceHostId = host.HostId, SourceTriggerSlot = host.TriggerSlot,
                    TargetKind = target.Kind, TargetHostId = target.HostId, TargetTriggerSlot = target.TriggerSlot
                });
            }
            return checkpoint;
        }

        public void Restore(RuneWorkshopCheckpoint checkpoint)
        {
            if (Busy) throw new InvalidOperationException("Cannot restore during a transaction.");
            State candidate;
            try { candidate = ReadCheckpoint(checkpoint); }
            catch (ArgumentException e) { throw new InvalidOperationException("Invalid rune checkpoint. " + e.Message, e); }
            state = candidate;
            RestoreGeneration++;
            Revision++;
        }

        private State ReadCheckpoint(RuneWorkshopCheckpoint data)
        {
            if (data == null || data.Version != 1 || data.FreeReengraveCharges < 0 || data.FreeCorruptCharges < 0
                || data.OwnedRunes == null || data.Patterns == null || data.Hosts == null || data.Relays == null)
                throw new InvalidOperationException("Invalid rune checkpoint header or missing collection.");
            var next = new State(data.Seed) { Reengrave = data.FreeReengraveCharges, Corrupt = data.FreeCorruptCharges };
            foreach (var item in data.OwnedRunes)
            {
                if (item == null || item.Count < 0 || item.RuneId == null || !Catalog.Runes.ContainsKey(item.RuneId))
                    throw new InvalidOperationException("Unknown rune or invalid count " + item?.RuneId);
                next.Counts.Add(item.RuneId, item.Count);
            }
            foreach (var saved in data.Patterns)
            {
                if (saved == null || saved.PatternId == null || !Catalog.Patterns.TryGetValue(saved.PatternId, out var def)
                    || saved.Slots == null || saved.Slots.Count > CircuitPatternDefinition.MaxSlotCount)
                    throw new InvalidOperationException("Unknown pattern or invalid shape " + saved?.PatternId);
                int initialSlots = saved.InitialSlotCount > 0 ? saved.InitialSlotCount : def.Slots.Count;
                if ((!saved.IsProceduralShape && initialSlots != def.Slots.Count) || saved.Slots.Count < initialSlots)
                    throw new InvalidOperationException("Invalid pattern slot count " + saved.PatternId);
                var nodes = new List<CircuitSlotNode>();
                foreach (var slot in saved.Slots)
                {
                    if (slot == null || slot.ChildIndices == null)
                        throw new InvalidOperationException("Missing pattern node " + saved.InstanceId);
                    nodes.Add(new CircuitSlotNode(nodes.Count, slot.ParentIndex, slot.Depth, slot.ChildIndices, slot.IsCrackedSlot));
                }
                var p = new CircuitPatternInstance(saved.InstanceId, def, saved.TriggerSlotIndex,
                    CircuitPatternDefinition.Validate(nodes), saved.RerollCount, saved.CorruptionState,
                    saved.CorruptionBonusKind, initialSlots, saved.IsProceduralShape);
                if (!saved.IsProceduralShape)
                {
                    foreach (var original in def.Slots)
                    {
                        var restored = p.Slots[original.Index];
                        if (original.ParentIndex == -1 && restored.ParentIndex != -1)
                            throw new InvalidOperationException("Root changed " + saved.InstanceId);
                        if (p.RerollCount > p.ExtraSlots + p.CrackedSlotIndices.Count) continue;
                        if (restored.ParentIndex != original.ParentIndex || restored.ChildIndices.Count < original.ChildIndices.Count)
                            throw new InvalidOperationException("Unrolled pattern changed " + saved.InstanceId);
                        for (int i = 0; i < original.ChildIndices.Count; i++)
                            if (restored.ChildIndices[i] != original.ChildIndices[i])
                                throw new InvalidOperationException("Unrolled branch order changed " + saved.InstanceId);
                    }
                }
                next.Patterns.Add(p.InstanceId, p);
            }
            var totals = new Dictionary<string, int>(next.Counts);
            var used = new HashSet<string>();
            foreach (var saved in data.Hosts)
            {
                if (saved == null || saved.PatternInstanceId == null || !used.Add(saved.PatternInstanceId)
                    || !next.Patterns.TryGetValue(saved.PatternInstanceId, out var p) || !Allows(p, saved.Kind)
                    || saved.Slots == null || saved.AccumulationCount < 0 || saved.InternalCooldownRemaining < 0
                    || !RuneRules.Finite(saved.InternalCooldownRemaining)
                    || (saved.TriggerSlot != CharacterTriggerSlot.OnHit && saved.InternalCooldownRemaining != 0))
                    throw new InvalidOperationException("Invalid binding " + saved?.HostId);
                var key = new CircuitHostKey(saved.Kind, saved.HostId, saved.TriggerSlot);
                var binding = new HostCircuitBinding(key, saved.PatternInstanceId) {
                    AccumulationCount = saved.AccumulationCount, InternalCooldownRemaining = saved.InternalCooldownRemaining
                };
                foreach (var slot in saved.Slots)
                {
                    if (slot == null || slot.RuneId == null || !Catalog.Runes.ContainsKey(slot.RuneId))
                        throw new InvalidOperationException("Unknown equipped rune " + slot?.RuneId);
                    totals.TryGetValue(slot.RuneId, out int total);
                    if (total == int.MaxValue) throw new InvalidOperationException("Rune total overflow " + slot.RuneId);
                    totals[slot.RuneId] = total + 1;
                    binding.Runes.Add(slot.SlotIndex, slot.RuneId);
                    if (!string.IsNullOrEmpty(slot.PrimaryItemId)) binding.Primary.Add(slot.SlotIndex, slot.PrimaryItemId);
                    if (!string.IsNullOrEmpty(slot.SecondaryItemId)) binding.Secondary.Add(slot.SlotIndex, slot.SecondaryItemId);
                }
                if (!Compile(binding, p, out string error)) throw new InvalidOperationException(saved.HostId + ": " + error);
                next.AddBinding(binding);
            }
            foreach (var link in data.Relays)
            {
                if (link == null) throw new InvalidOperationException("Missing relay.");
                var source = new CircuitHostKey(link.SourceKind, link.SourceHostId, link.SourceTriggerSlot);
                if (!next.Hosts.TryGetValue(source, out var binding) || binding.RelayTargetHost.HasValue
                    || !binding.CompiledCircuit.HasRelay) throw new InvalidOperationException("Invalid relay origin " + link.SourceHostId);
                binding.RelayTargetHost = new CircuitHostKey(link.TargetKind, link.TargetHostId, link.TargetTriggerSlot);
            }
            if (!ValidateGraph(next, null, out string failure)) throw new InvalidOperationException(failure);
            return next;
        }
    }
}
