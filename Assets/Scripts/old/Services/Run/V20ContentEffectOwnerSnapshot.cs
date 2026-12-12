using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using DungeonStory.Foundation.Facts;
using DungeonStory.Operation;
using UnityEngine;


internal sealed class V20CharacterEffectOwnerSnapshot
{
    private static readonly Unity.Profiling.ProfilerMarker MoodMarker = new("Content.Character.MoodCapture");
    private static readonly Unity.Profiling.ProfilerMarker ProgressionMarker = new("Content.Character.ProgressionCapture");
    private static readonly Unity.Profiling.ProfilerMarker SocialMarker = new("Content.Character.SocialCapture");
    internal V20CharacterEffectOwnerSnapshot(CharacterActor actor)
    {
        Actor = actor ?? throw new ArgumentNullException(nameof(actor));
        using (MoodMarker.Auto())
            Stats = actor.Stats?.CaptureMoodDeliveryTransactionState();
        using (ProgressionMarker.Auto())
            Progression = actor.Progression?.CapturePersistentState();
        using (SocialMarker.Auto())
            Social = actor.SocialMemory?.CaptureSnapshot();
    }

    internal CharacterActor Actor { get; }
    internal CharacterMoodDeliveryTransactionSnapshot Stats { get; }
    internal CharacterProgressionSnapshot Progression { get; }
    internal CharacterSocialMemorySnapshot Social { get; }
}

internal sealed class V20ContentEffectOwnerSnapshot
{
    internal SeasonalEventWorldSaveData Seasonal;
    internal SocietyEventWorldSaveData Society;
    internal FactionCampaignWorldSaveData Factions;
    internal RunMilestoneWorldSaveData Milestones;
    internal DungeonPhysicalItemSaveData Items;
    internal int MoneyBalance;
    internal Action RestoreMoney;
    internal int EffectAbsoluteDay;
    internal CharacterCareerWorldSaveData Careers;
    internal DungeonCharacterBodyHealthSaveData BodyHealth;
    internal CharacterPsychosocialWorldSaveData Psychosocial;
    internal PopulationHealthWorldSaveData PopulationHealth;
    internal CharacterNarrativeWorldSaveData Narrative;
    internal V20CharacterEffectOwnerSnapshot[] Characters =
        Array.Empty<V20CharacterEffectOwnerSnapshot>();
}
