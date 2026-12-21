using System;
using System.Collections.Generic;
using static DungeonStory.World.Runes.RuneRules;

namespace DungeonStory.World.Runes
{
    public sealed partial class RuneWorkshopLedger
    {
        public bool TryTransmuteCatalyst(IReadOnlyList<string> inputRuneIds, string catalystItemId,
            IReadOnlyList<string> catalystTags, int dungeonCoreLevel, out string createdRuneId, out string reason)
        {
            createdRuneId = null;
            var policy = Policy.Catalyst;
            if (Busy || dungeonCoreLevel < Policy.MinimumDungeonCoreLevel)
                return Fail("Workshop busy or core level too low.", out reason);
            if (inputRuneIds == null || inputRuneIds.Count != policy.InputCount || catalystItemId == null
                || !Catalog.Materials.TryGetValue(catalystItemId, out var catalyst))
                return Fail("Invalid catalyst or rune count.", out reason);
            if (catalystTags == null || catalystTags.Count != catalyst.Tags.Count ||
                !new HashSet<string>(catalyst.Tags).SetEquals(catalystTags))
                return Fail("Catalyst tags differ from the catalog.", out reason);
            var inputs = new Dictionary<string, int>();
            RuneTier highest = RuneTier.Common;
            foreach (string id in inputRuneIds)
            {
                if (id == null || !Catalog.Runes.TryGetValue(id, out var rune) || rune.Tier == RuneTier.Legendary)
                    return Fail("Expected a lower-tier input rune.", out reason);
                if (rune.Tier > highest) highest = rune.Tier;
                inputs.TryGetValue(id, out int used);
                if (GetRuneCount(id) <= used) return Fail("Insufficient runes for transmutation.", out reason);
                inputs[id] = used + 1;
            }

            uint seed = state.Seed;
            double rare = 0, legendary = 0;
            foreach (string id in Catalog.SortedRuneIds)
            {
                var rune = Catalog.Runes[id];
                if (rune.Tier == RuneTier.Legendary) legendary += Weight(rune);
                else if (rune.Tier > highest) rare += Weight(rune);
            }
            if (rare + legendary == 0) return Fail("No higher tier available.", out reason);
            bool legend = rare == 0 || (legendary > 0 && Roll(ref seed) < policy.LegendaryBaseChance);
            var tier = legend ? RuneTier.Legendary : RuneTier.Rare;
            double choice = Roll(ref seed) * (legend ? legendary : rare);
            foreach (string id in Catalog.SortedRuneIds)
            {
                var rune = Catalog.Runes[id];
                if (rune.Tier != tier || (choice -= Weight(rune)) >= 0) continue;
                if (TotalOwned(id) == int.MaxValue) return Fail("Rune inventory overflow.", out reason);
                if (!Pay(RuneEngravingOperation.Transmute, policy.MineralUnits, catalystItemId, out reason)) return false;
                foreach (var entry in inputs) state.Counts[entry.Key] -= entry.Value;
                state.Counts[id] = GetRuneCount(id) + 1;
                state.Seed = seed;
                createdRuneId = id;
                return Changed(out reason);
            }
            return Fail("Invalid catalyst weights.", out reason);

            double Weight(RuneDefinition rune) => Overlap(catalyst.Tags, rune.CatalystTags) ? 1 + policy.TagMatchWeightBonus : 1;
        }

        private bool Pay(RuneEngravingOperation operation, int units, string catalyst, out string reason)
        {
            reason = null;
            if (units == 0 && catalyst == null) return true;
            if (payment == null) return Fail("Inventory payment port required.", out reason);
            paying = true;
            try { return payment.TryPay(operation, Policy.Catalyst.MineralItemId, units, catalyst, out reason); }
            finally { paying = false; }
        }

        public bool TryReengravePattern(string patternInstanceId, int dungeonCoreLevel, bool useFreeCharge,
            out RuneReengraveOutcome outcome, out string reason)
        {
            outcome = RuneReengraveOutcome.None;
            if (Busy || dungeonCoreLevel < Policy.MinimumDungeonCoreLevel || patternInstanceId == null
                || !state.Patterns.TryGetValue(patternInstanceId, out var p) || p.IsLocked || p.RerollCount == int.MaxValue)
                return Fail("Pattern unavailable, locked or core level too low.", out reason);
            if (useFreeCharge && state.Reengrave < 1) return Fail("No free re-engraving charges.", out reason);

            // Only sample legal shapes. A reroll cannot detach an item, discard a rune or hide a branch.
            var candidates = new List<CircuitPatternInstance>();
            var outcomes = new List<RuneReengraveOutcome>();
            foreach (var shape in RunePatternShapes.Candidates(p))
            {
                var candidate = new CircuitPatternInstance(p.InstanceId, p.Definition, p.TriggerSlotIndex,
                    shape, p.RerollCount + 1, p.CorruptionState, p.CorruptionBonusKind, p.InitialSlotCount, p.IsProceduralShape);
                if (!PrepareReplacement(candidate, out _, out _)) continue;
                candidates.Add(candidate);
                outcomes.Add(candidate.ExtraSlots > p.ExtraSlots ? RuneReengraveOutcome.ExtraSlot :
                    candidate.CrackedSlotIndices.Count > p.CrackedSlotIndices.Count ?
                        RuneReengraveOutcome.CrackedSlot : RuneReengraveOutcome.Rerolled);
            }
            double jackpot = outcomes.Contains(RuneReengraveOutcome.ExtraSlot) ? Policy.JackpotWeight : 0;
            double crack = outcomes.Contains(RuneReengraveOutcome.CrackedSlot) ? Policy.CrackWeight : 0;
            double normal = outcomes.Contains(RuneReengraveOutcome.Rerolled) ? Policy.RerollWeight : 0;
            if (jackpot + crack + normal == 0) return Fail("No legal re-engraving outcome.", out reason);
            uint seed = state.Seed;
            double roll = Roll(ref seed) * (jackpot + crack + normal);
            var selected = roll < jackpot ? RuneReengraveOutcome.ExtraSlot :
                roll < jackpot + crack ? RuneReengraveOutcome.CrackedSlot : RuneReengraveOutcome.Rerolled;
            int count = 0;
            foreach (var kind in outcomes) if (kind == selected) count++;
            int pick = (int)(Roll(ref seed) * count);
            for (int i = 0; i < outcomes.Count; i++)
            {
                if (outcomes[i] != selected || pick-- > 0) continue;
                if (!PrepareReplacement(candidates[i], out var draft, out reason)) return false;
                if (!useFreeCharge && !Pay(RuneEngravingOperation.Reengrave, Policy.ReengraveCost, null, out reason))
                    return false;
                if (useFreeCharge) state.Reengrave--;
                Replace(candidates[i], draft);
                outcome = selected;
                state.Seed = seed;
                return Changed(out reason);
            }
            return Fail("Invalid re-engraving weights.", out reason);
        }

        public bool TryCorruptEngraving(string patternInstanceId, int dungeonCoreLevel, bool useFreeCharge,
            out RuneCorruptionOutcome outcome, out string reason)
        {
            outcome = RuneCorruptionOutcome.None;
            if (Busy || dungeonCoreLevel < Policy.MinimumDungeonCoreLevel || patternInstanceId == null
                || !state.Patterns.TryGetValue(patternInstanceId, out var p) || p.CorruptionState != CorruptionState.None)
                return Fail("Pattern unavailable, already corrupted or core level too low.", out reason);
            if (useFreeCharge && state.Corrupt < 1) return Fail("No free corruption charges.", out reason);
            uint seed = state.Seed;
            double roll = Roll(ref seed) * (Policy.SuccessWeight + Policy.CurseWeight + Policy.ShatterWeight);
            bool success = roll < Policy.SuccessWeight;
            bool shatter = roll >= Policy.SuccessWeight + Policy.CurseWeight;
            var bonus = !success ? CorruptionBonusKind.None :
                Roll(ref seed) < 0.5 ? CorruptionBonusKind.FixedMultiSplitCost : CorruptionBonusKind.RoomResonanceAllySafe;
            var replacement = new CircuitPatternInstance(p.InstanceId, p.Definition, p.TriggerSlotIndex, p.Slots,
                p.RerollCount, success ? CorruptionState.CorruptedBonus : CorruptionState.CursedLocked, bonus,
                p.InitialSlotCount, p.IsProceduralShape);
            if (!PrepareReplacement(replacement, out var draft, out reason)) return false;
            if (!useFreeCharge && !Pay(RuneEngravingOperation.Corrupt, Policy.CorruptCost, null, out reason)) return false;
            if (useFreeCharge) state.Corrupt--;
            if (shatter)
            {
                if (draft != null)
                {
                    RemoveBinding(draft);
                    foreach (var pair in state.Hosts)
                        if (pair.Value.RelayTargetHost == draft.Host) pair.Value.RelayTargetHost = null;
                }
                state.Patterns.Remove(p.InstanceId);
                outcome = RuneCorruptionOutcome.Shattered;
            }
            else
            {
                Replace(replacement, draft);
                outcome = success ? RuneCorruptionOutcome.CorruptedBonus : RuneCorruptionOutcome.CursedLocked;
            }
            state.Seed = seed;
            bool ok = Changed(out reason);
            if (ok && draft != null) CorruptionCommitted?.Invoke(draft.Host, outcome);
            return ok;
        }
    }

    internal static class RunePatternShapes
    {
        internal static IEnumerable<IReadOnlyList<CircuitSlotNode>> Candidates(CircuitPatternInstance pattern)
        {
            var nodes = pattern.Slots;
            foreach (var node in nodes)
            {
                if (!node.IsCrackedSlot)
                {
                    var cracked = new List<CircuitSlotNode>(nodes);
                    cracked[node.Index] = new CircuitSlotNode(node.Index, node.ParentIndex, node.Depth, node.ChildIndices, true);
                    yield return cracked.AsReadOnly();
                }
                if (nodes.Count < CircuitPatternDefinition.MaxSlotCount && BelowTrigger(node.Index)) yield return Attach(nodes, nodes.Count, node.Index);
                foreach (var leaf in nodes)
                {
                    if (node.Index == leaf.Index || leaf.ChildIndices.Count != 0) continue;
                    if (leaf.Index != pattern.TriggerSlotIndex && !BelowTrigger(node.Index)) continue;
                    if (leaf.ParentIndex == node.Index && node.ChildIndices[node.ChildIndices.Count - 1] == leaf.Index)
                        continue;
                    yield return Attach(nodes, leaf.Index, node.Index);
                }
            }

            bool BelowTrigger(int index)
            {
                for (; index >= 0; index = nodes[index].ParentIndex)
                    if (index == pattern.TriggerSlotIndex) return true;
                return false;
            }
        }

        private static IReadOnlyList<CircuitSlotNode> Attach(IReadOnlyList<CircuitSlotNode> nodes, int child, int parent)
        {
            var result = new List<CircuitSlotNode>(nodes);
            bool added = child == nodes.Count;
            if (added) result.Add(null);
            else
            {
                var old = nodes[nodes[child].ParentIndex];
                var remaining = new List<int>(old.ChildIndices);
                remaining.Remove(child);
                result[old.Index] = new CircuitSlotNode(old.Index, old.ParentIndex, old.Depth, remaining, old.IsCrackedSlot);
            }
            var branch = result[parent];
            var children = new List<int>(branch.ChildIndices) { child };
            result[parent] = new CircuitSlotNode(parent, branch.ParentIndex, branch.Depth, children, branch.IsCrackedSlot);
            result[child] = new CircuitSlotNode(child, parent, branch.Depth + 1, null, !added && nodes[child].IsCrackedSlot);
            return result.AsReadOnly();
        }
    }
}
