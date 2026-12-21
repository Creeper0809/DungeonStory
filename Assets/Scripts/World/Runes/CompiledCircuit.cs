using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runes
{
    public readonly struct CircuitMaterialRequirement
    {
        public string ItemId { get; }
        public int Units { get; }
        internal CircuitMaterialRequirement(string itemId, int units) { ItemId = itemId; Units = units; }
    }

    public sealed class CompiledExecutionStep
    {
        internal CompiledExecutionStep() { }
        public int SlotIndex { get; internal set; }
        public RuneDefinition Rune { get; internal set; }
        public string RuneId => Rune.Id;
        public RunePostTriggerEffect Effect => Rune.PostTriggerEffect;
        public int SplitCount { get; internal set; }
        public int ChainTargets { get; internal set; }
        public int BounceCount { get; internal set; }
        public int BurstIndex { get; internal set; }
        public int BurstTotal { get; internal set; } = 1;
        public MaterialItemDescriptor PrimaryItem { get; internal set; }
        public MaterialItemDescriptor SecondaryItem { get; internal set; }
        public int UnitsPerItem { get; internal set; }
        public bool RoomWide { get; internal set; }
        public bool ExcludeAlliesAndCaptives { get; internal set; }
        public bool NonLethalStun { get; internal set; }
        public bool ForcedMaterialImprovisation { get; internal set; }
        public double BioHealthCost { get; internal set; }
        public double BioFearCost { get; internal set; }
        public double PowerMultiplier { get; internal set; }
        public double RangeMultiplier { get; internal set; }
        public double DelaySeconds { get; internal set; }
        public int RequiredAccumulations { get; internal set; }
        public IReadOnlyList<string> AppliedKeywords { get; internal set; }
        public IReadOnlyList<string> EnvironmentalTags { get; internal set; }
        internal int AbsorbStep { get; set; } = -1;
    }

    public sealed class CompiledCircuit
    {
        internal CompiledCircuit() { }
        public bool InvertAllegianceToAlly { get; internal set; }
        public bool RoomWideSensor { get; internal set; }
        public int RequiredTriggerAccumulations { get; internal set; } = 1;
        public double TriggerDelaySeconds { get; internal set; }
        public bool StealthFromSappers { get; internal set; }
        public bool IndiscriminateTrigger { get; internal set; }
        public double TotalOutputCost { get; internal set; }
        public long TotalMassGrams { get; internal set; }
        public double TotalInstabilityChance { get; internal set; }
        public double CooldownMultiplier { get; internal set; } = 1;
        public IReadOnlyList<string> PredictedKeywords { get; internal set; } = Array.Empty<string>();
        public IReadOnlyList<string> EnvironmentalTags { get; internal set; } = Array.Empty<string>();
        public IReadOnlyList<string> PredictedSynergies { get; internal set; } = Array.Empty<string>();
        public IReadOnlyList<string> PredictedAntiSynergies { get; internal set; } = Array.Empty<string>();
        public IReadOnlyList<CircuitMaterialRequirement> MaterialRequirements { get; internal set; } = Array.Empty<CircuitMaterialRequirement>();
        public bool HasRelay => RelaySlotIndex >= 0;
        public int RelaySlotIndex { get; internal set; } = -1;
        public string ValidationError { get; internal set; }
        public IReadOnlyList<CompiledExecutionStep> Steps { get; internal set; } = Array.Empty<CompiledExecutionStep>();
        internal int AccumulationPeriod = 1;
    }
}
