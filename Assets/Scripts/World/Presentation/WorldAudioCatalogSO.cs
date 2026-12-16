using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    public enum WorldAudioBus
    {
        Ambient = 0,
        WorldSfx = 1,
        EventChime = 2,
        Ui = 3,
        Music = 4
    }

    public static class WorldAudioEvents
    {
        // Adaptive BGM (RimWorld-style intermittent acoustic/minimal tracks + raid tension)
        public const string MusicPeacefulDay = "music:peaceful_day";
        public const string MusicNightDungeon = "music:night_dungeon";
        public const string MusicRaidTension = "music:raid_tension";

        // Seamless looping ambience
        public const string AmbientDayBreeze = "ambient:day_breeze";
        public const string AmbientNightCrickets = "ambient:night_crickets";
        public const string AmbientRainExterior = "ambient:rain_exterior";
        public const string AmbientRainInterior = "ambient:rain_interior";
        public const string AmbientHotSpring = "ambient:hotspring_waterfall";
        public const string AmbientHearthFire = "ambient:hearth_fire";

        // Construction, mining, doors, farming
        public const string BuildHammer = "world:build_hammer";
        public const string BuildSaw = "world:build_saw";
        public const string BuildComplete = "world:build_complete";
        public const string ChopWood = "world:chop_wood";
        public const string MineStone = "world:mine_stone";
        public const string DoorOpen = "world:door_open";
        public const string DoorClose = "world:door_close";
        public const string CropTill = "world:crop_till";
        public const string CropSow = "world:crop_sow";
        public const string CropWater = "world:crop_water";
        public const string CropHarvest = "world:crop_harvest";

        // Combat & traps
        public const string CombatMelee = "combat:melee_hit";
        public const string CombatRanged = "combat:ranged_shot";
        public const string CombatArcane = "combat:arcane_cast";
        public const string TrapSpikes = "trap:spikes";
        public const string TrapKnockback = "trap:knockback";
        public const string TrapSawblade = "trap:sawblade";
        public const string TrapSlime = "trap:slime_splash";

        // Resident life & facilities
        public const string FootstepWood = "life:footstep_wood";
        public const string FootstepStone = "life:footstep_stone";
        public const string FootstepGrass = "life:footstep_grass";
        public const string FootstepSnow = "life:footstep_snow";
        public const string EatMeal = "life:eat_meal";
        public const string CraftAnvil = "life:craft_anvil";
        public const string ResearchPage = "life:research_page";
        public const string CoinTrade = "life:coin_trade";
        public const string WaterSplash = "life:water_splash";
        public const string WaterDrip = "life:water_drip";

        // UI & milestone chimes
        public const string UiClick = "ui:click";
        public const string UiConfirm = "ui:confirm";
        public const string UiCancel = "ui:cancel";
        public const string UiError = "ui:error";
        public const string UiPlaceFacility = "ui:place_facility";
        public const string EventRaidWarning = "event:raid_warning";
        public const string EventTraitAwakened = "event:trait_awakened";
    }

    [Serializable]
    public sealed class WorldAudioEventEntry
    {
        public string id;
        public WorldAudioBus bus = WorldAudioBus.WorldSfx;
        public AudioClip[] clips = Array.Empty<AudioClip>();
        [Range(0f, 1f)] public float volume = 0.7f;
        [Range(0.5f, 2f)] public float pitchMin = 0.94f;
        [Range(0.5f, 2f)] public float pitchMax = 1.06f;
        [Min(0f)] public float cooldownSeconds = 0.08f;
        [Range(1, 8)] public int maxConcurrent = 3;
        [Min(0f)] public float maxCameraDistanceCells = 26f;
        [Min(0f), Tooltip("0 = audible at any zoom. Positive = fades out smoothly when orthographic camera size exceeds this threshold.")]
        public float maxZoomOrthoSize = 0f;
        public bool loop;
        [Range(0, 255)] public int priority = 128;
    }

    // Inspector-authored catalog of all world SFX & ambience events. Every clip array is drop-in replaceable.
    [CreateAssetMenu(menuName = "DungeonStory/World/Audio/World Audio Catalog")]
    public sealed class WorldAudioCatalogSO : ScriptableObject
    {
        [SerializeField] private WorldAudioEventEntry[] entries = Array.Empty<WorldAudioEventEntry>();
        private Dictionary<string, WorldAudioEventEntry> index;

        public IReadOnlyList<WorldAudioEventEntry> Entries => entries;

        public bool TryFind(string eventId, out WorldAudioEventEntry entry)
        {
            entry = null;
            if (string.IsNullOrWhiteSpace(eventId)) return false;
            if (index == null) RebuildIndex();
            return index.TryGetValue(eventId, out entry);
        }

        private void RebuildIndex()
        {
            index = new Dictionary<string, WorldAudioEventEntry>(entries?.Length ?? 0, StringComparer.Ordinal);
            if (entries == null) return;
            for (int i = 0; i < entries.Length; i++)
            {
                var row = entries[i];
                if (row != null && !string.IsNullOrWhiteSpace(row.id))
                    index[row.id] = row;
            }
        }

        private void OnEnable() => index = null;

        public static WorldAudioCatalogSO LoadOptional() => Resources.Load<WorldAudioCatalogSO>("WorldAudioCatalog");

        internal void SetEntriesForSetup(WorldAudioEventEntry[] items)
        {
            entries = items ?? Array.Empty<WorldAudioEventEntry>();
            index = null;
        }
    }
}
