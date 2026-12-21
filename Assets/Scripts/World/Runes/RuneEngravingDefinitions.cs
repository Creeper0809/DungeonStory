using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runes
{
    public enum RuneReengraveOutcome { None, Rerolled, ExtraSlot, CrackedSlot }
    public enum RuneCorruptionOutcome { None, CorruptedBonus, CursedLocked, Shattered }
    public enum RuneEngravingOperation { Transmute, Reengrave, Corrupt }

    // Implement as one inventory transaction. On false no inputs may have been consumed.
    public interface IRuneEngravingPayment
    {
        bool TryPay(RuneEngravingOperation operation, string mineralItemId, int mineralUnits,
            string catalystItemId, out string reason);
    }

    public sealed class RuneCatalystPolicy
    {
        public int InputCount { get; }
        public string MineralItemId { get; }
        public int MineralUnits { get; }
        public double TagMatchWeightBonus { get; }
        public double LegendaryBaseChance { get; }

        public RuneCatalystPolicy(int inputCount = 3, string mineralItemId = null, int mineralUnits = 0,
            double tagMatchWeightBonus = 2, double legendaryBaseChance = 0.05)
        {
            if (inputCount < 1 || mineralUnits < 0) throw new ArgumentException("Invalid catalyst quantities.");
            InputCount = inputCount;
            MineralItemId = mineralUnits == 0 && mineralItemId == null ? null : RuneRules.Key(mineralItemId);
            MineralUnits = mineralUnits;
            TagMatchWeightBonus = RuneRules.Number(tagMatchWeightBonus, float.MaxValue);
            LegendaryBaseChance = RuneRules.Number(legendaryBaseChance, 1);
        }
    }

    public sealed class RuneEngravingPolicy
    {
        public RuneCatalystPolicy Catalyst { get; }
        public int MinimumDungeonCoreLevel { get; }
        public int ReengraveCost { get; }
        public int CorruptCost { get; }
        public double JackpotWeight { get; }
        public double CrackWeight { get; }
        public double RerollWeight { get; }
        public double SuccessWeight { get; }
        public double CurseWeight { get; }
        public double ShatterWeight { get; }
        public int MaxRelayHops { get; }
        public double DefaultOnHitCooldownSeconds { get; }
        public double CrackedSlotInstability { get; }

        public RuneEngravingPolicy(RuneCatalystPolicy catalyst = null, int minimumDungeonCoreLevel = 3,
            int reengraveCost = 0, int corruptCost = 0, double jackpotWeight = 1, double crackWeight = 2,
            double rerollWeight = 7, double successWeight = 5, double curseWeight = 3, double shatterWeight = 2,
            int maxRelayHops = 3, double defaultOnHitCooldownSeconds = 0.5, double crackedSlotInstability = 0.1)
        {
            Catalyst = catalyst ?? new RuneCatalystPolicy();
            if (minimumDungeonCoreLevel < 1 || reengraveCost < 0 || corruptCost < 0
                || ((reengraveCost > 0 || corruptCost > 0) && Catalyst.MineralItemId == null)
                || maxRelayHops < 0 || defaultOnHitCooldownSeconds <= 0
                || RuneRules.Number(jackpotWeight + crackWeight + rerollWeight) == 0
                || RuneRules.Number(successWeight + curseWeight + shatterWeight) == 0)
                throw new ArgumentException("Invalid engraving policy.");
            MinimumDungeonCoreLevel = minimumDungeonCoreLevel;
            ReengraveCost = reengraveCost;
            CorruptCost = corruptCost;
            JackpotWeight = RuneRules.Number(jackpotWeight);
            CrackWeight = RuneRules.Number(crackWeight);
            RerollWeight = RuneRules.Number(rerollWeight);
            SuccessWeight = RuneRules.Number(successWeight);
            CurseWeight = RuneRules.Number(curseWeight);
            ShatterWeight = RuneRules.Number(shatterWeight);
            MaxRelayHops = maxRelayHops;
            DefaultOnHitCooldownSeconds = RuneRules.Number(defaultOnHitCooldownSeconds);
            CrackedSlotInstability = RuneRules.Number(crackedSlotInstability, 1);
        }
    }

    public sealed class RuneStarterKitDefinition
    {
        public IReadOnlyList<string> RuneIds { get; }
        public IReadOnlyList<string> PatternIds { get; }

        public RuneStarterKitDefinition(IEnumerable<string> runeIds, IEnumerable<string> patternIds)
        {
            RuneIds = RuneRules.Strings(runeIds, false);
            PatternIds = RuneRules.Strings(patternIds, false);
        }
    }
}
