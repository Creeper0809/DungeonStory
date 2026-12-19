using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    public readonly struct WorldAudioCameraState
    {
        public readonly Vector2 CenterCell;
        public readonly float OrthoSizeCells;
        public readonly float HalfWidthCells;
        public readonly bool CenterSkyExposed;

        public WorldAudioCameraState(Vector2 centerCell, float orthoSizeCells, float halfWidthCells, bool centerSkyExposed)
        {
            CenterCell = centerCell;
            OrthoSizeCells = orthoSizeCells;
            HalfWidthCells = halfWidthCells;
            CenterSkyExposed = centerSkyExposed;
        }
    }

    public readonly struct WorldAudioPlayDecision
    {
        public readonly bool Accepted;
        public readonly float Gain;
        public readonly float Pitch;
        public readonly float StereoPan;
        public readonly int ClipIndex;

        internal WorldAudioPlayDecision(bool accepted, float gain, float pitch, float stereoPan, int clipIndex)
        {
            Accepted = accepted;
            Gain = gain;
            Pitch = pitch;
            StereoPan = stereoPan;
            ClipIndex = clipIndex;
        }
    }

    // Zero-GC fixed-pool audio engine built for 100+ residents & 200+ invaders at 3-4x speed.
    // Applies unscaled cooldown throttling, max-concurrent caps, viewport/zoom attenuation, and interior rain muffling.
    public sealed class WorldAudioController : IDisposable
    {
        private const int DefaultPoolSize = 20;

        private sealed class VoiceSlot
        {
            internal AudioSource Source;
            internal string EventId;
            internal double EndTime;
            internal int Priority;
        }

        private readonly WorldAudioCatalogSO catalog;
        private readonly GameObject root;
        private readonly VoiceSlot[] pool;
        private readonly AudioSource dayLoop, nightLoop, rainExtLoop, rainIntLoop, localLoop, musicCalmSource, musicRaidLoop;
        private readonly AudioLowPassFilter rainExtLpf, rainIntLpf, localLpf;
        private readonly float[] busVolumes = { 0.44f, 0.64f, 0.68f, 0.60f, 0.13f };
        private readonly Dictionary<string, double> lastPlayedUnscaled = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> lastClipIndex = new(StringComparer.Ordinal);
        private uint rngState = 2463534242u;
        private bool disposed;
        private string activeLocalLoopId;
        private float dayGain, nightGain, rainExtGain, rainIntGain, localGain, musicCalmGain, musicRaidGain;
        private bool musicPlayingCalm;
        private float musicRestTimer = 8f; // Brief quiet ambience breath before first calm track enters (RimWorld style)
        private float caveDripTimer = 2.5f;
        private readonly Dictionary<string, double> siteWorkProgress = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ConstructionCadenceState> siteCadence = new(StringComparer.Ordinal);

        private struct ConstructionCadenceState
        {
            public int Step;      // 0 = Saw (1.48s), 1..3 = Hammer taps (0.32s, 0.32s, 0.58s)
            public float WaitSec;
            public float ActiveGraceSec;
        }

        public float MasterVolume { get; set; } = 1f;
        public bool Muted { get; set; }
        public int PoolSize => pool.Length;
        public float MusicRestMinSeconds { get; set; } = 45f;
        public float MusicRestMaxSeconds { get; set; } = 110f;
        public bool IsMusicResting => !musicPlayingCalm && musicRestTimer > 0f;
        public float MusicRestRemaining => musicRestTimer;

        public WorldAudioController(Transform parent, WorldAudioCatalogSO catalog, int poolSize = DefaultPoolSize)
        {
            this.catalog = catalog;
            int count = Math.Clamp(poolSize, 4, 48);
            root = new GameObject("World Audio Engine");
            if (parent != null) root.transform.SetParent(parent, false);

            pool = new VoiceSlot[count];
            for (int i = 0; i < count; i++)
            {
                var src = CreateSource("SfxVoice_" + i, false);
                pool[i] = new VoiceSlot { Source = src };
            }

            dayLoop = CreateSource("Ambient_Day", true);
            nightLoop = CreateSource("Ambient_Night", true);
            rainExtLoop = CreateSource("Ambient_RainExterior", true);
            rainIntLoop = CreateSource("Ambient_RainInterior", true);
            localLoop = CreateSource("Ambient_Local", true);
            musicCalmSource = CreateSource("Music_Calm", false);
            musicRaidLoop = CreateSource("Music_Raid", true);

            // Warm pixel-art acoustic shaping for field-recorded rain/water/hearth (keep bespoke acoustic BGM clean!)
            rainExtLpf = AddWarmFilter(rainExtLoop, 1800f);
            rainIntLpf = AddWarmFilter(rainIntLoop, 750f);
            localLpf = AddWarmFilter(localLoop, 1800f);

            BindLoopClip(dayLoop, WorldAudioEvents.AmbientDayBreeze);
            BindLoopClip(nightLoop, WorldAudioEvents.AmbientNightCrickets);
            BindLoopClip(rainExtLoop, WorldAudioEvents.AmbientRainExterior);
            BindLoopClip(rainIntLoop, WorldAudioEvents.AmbientRainInterior);
            BindLoopClip(musicRaidLoop, WorldAudioEvents.MusicRaidTension);
        }

        private AudioSource CreateSource(string name, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = 0f; // Managed 2D stereo panning + zoom/distance attenuation
            src.volume = 0f;
            return src;
        }

        private static AudioLowPassFilter AddWarmFilter(AudioSource src, float cutoffHz)
        {
            var lpf = src.gameObject.AddComponent<AudioLowPassFilter>();
            lpf.cutoffFrequency = cutoffHz;
            lpf.lowpassResonanceQ = 0.7f;
            return lpf;
        }

        private void BindLoopClip(AudioSource src, string eventId)
        {
            if (catalog == null || !catalog.TryFind(eventId, out var entry) || entry.clips == null || entry.clips.Length == 0)
                return;
            src.clip = entry.clips[0];
        }

        public float GetBusVolume(WorldAudioBus bus) => busVolumes[(int)bus];
        public void SetBusVolume(WorldAudioBus bus, float volume) => busVolumes[(int)bus] = Mathf.Clamp01(volume);

        public bool TryPlayUi(string eventId) => TryPlayUi(eventId, Time.unscaledTimeAsDouble);

        public bool TryPlayUi(string eventId, double nowUnscaled)
        {
            var decision = EvaluateAndReserve(eventId, hasCell: false, default, default, nowUnscaled, out var entry, out int slotIdx);
            if (!decision.Accepted) return false;
            DispatchVoice(slotIdx, entry, decision, nowUnscaled);
            return true;
        }

        public bool TryPlayWorld(string eventId, CellCoord cell, in WorldAudioCameraState camera) =>
            TryPlayWorld(eventId, new Vector2(cell.X + 0.5f, cell.Y + 0.5f), in camera, Time.unscaledTimeAsDouble);

        public bool TryPlayWorld(string eventId, Vector2 cellPos, in WorldAudioCameraState camera, double nowUnscaled)
        {
            var decision = EvaluateAndReserve(eventId, hasCell: true, cellPos, in camera, nowUnscaled, out var entry, out int slotIdx);
            if (!decision.Accepted) return false;
            DispatchVoice(slotIdx, entry, decision, nowUnscaled);
            return true;
        }

        // Pure scheduling & attenuation logic — also used directly by EditMode unit tests.
        internal WorldAudioPlayDecision EvaluateAndReserve(
            string eventId,
            bool hasCell,
            Vector2 cellPos,
            in WorldAudioCameraState camera,
            double nowUnscaled,
            out WorldAudioEventEntry entry,
            out int slotIndex)
        {
            entry = null;
            slotIndex = -1;
            if (disposed || Muted || MasterVolume <= 0.001f || catalog == null) return default;
            if (!catalog.TryFind(eventId, out entry) || entry.clips == null || entry.clips.Length == 0) return default;

            float busGain = busVolumes[(int)entry.bus] * MasterVolume;
            if (busGain <= 0.001f || entry.volume <= 0.001f) return default;

            // 1. Unscaled cooldown throttling (protects against 3-4x speed & 200-unit raid storms!)
            if (entry.cooldownSeconds > 0f && lastPlayedUnscaled.TryGetValue(eventId, out double prev) &&
                nowUnscaled - prev < entry.cooldownSeconds)
                return default;

            // 2. Camera viewport distance & zoom attenuation (ONI / RimWorld model)
            float gain = entry.volume * busGain;
            float pan = 0f;
            if (hasCell && entry.bus == WorldAudioBus.WorldSfx)
            {
                if (entry.maxZoomOrthoSize > 0f && camera.OrthoSizeCells > entry.maxZoomOrthoSize * 1.35f)
                    return default;
                if (entry.maxZoomOrthoSize > 0f && camera.OrthoSizeCells > entry.maxZoomOrthoSize * 0.65f)
                {
                    float t = Mathf.InverseLerp(entry.maxZoomOrthoSize * 1.35f, entry.maxZoomOrthoSize * 0.65f, camera.OrthoSizeCells);
                    gain *= t;
                }

                float dx = cellPos.x - camera.CenterCell.x;
                float dy = cellPos.y - camera.CenterCell.y;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float maxDist = Math.Max(4f, entry.maxCameraDistanceCells);
                if (dist > maxDist) return default;
                float distFactor = 1f - Mathf.SmoothStep(0f, 1f, dist / maxDist);
                gain *= distFactor * distFactor;
                if (gain <= 0.015f) return default;

                float panSpan = Math.Max(4f, camera.HalfWidthCells);
                pan = Mathf.Clamp(dx / panSpan, -0.75f, 0.75f);
            }

            // 3. Max-concurrent cap per event ID + voice pool allocation
            int activeSame = 0;
            int freeSlot = -1;
            int stealSlot = -1;
            int worstPriority = entry.priority;
            double earliestEnd = double.MaxValue;

            for (int i = 0; i < pool.Length; i++)
            {
                var v = pool[i];
                bool playing = v.EndTime > nowUnscaled;
                if (!playing)
                {
                    if (freeSlot < 0) freeSlot = i;
                    continue;
                }
                if (string.Equals(v.EventId, eventId, StringComparison.Ordinal)) activeSame++;
                if (v.Priority >= worstPriority && v.EndTime < earliestEnd)
                {
                    worstPriority = v.Priority;
                    earliestEnd = v.EndTime;
                    stealSlot = i;
                }
            }

            if (activeSame >= Math.Max(1, entry.maxConcurrent)) return default;
            slotIndex = freeSlot >= 0 ? freeSlot : stealSlot;
            if (slotIndex < 0) return default;

            // 4. Pick clip variation (avoid immediate back-to-back repeat) + subtle pitch jitter
            int clipCount = entry.clips.Length;
            int clipIdx = clipCount == 1 ? 0 : (int)(NextRandom() % (uint)clipCount);
            if (clipCount > 1 && lastClipIndex.TryGetValue(eventId, out int lastIdx) && clipIdx == lastIdx)
                clipIdx = (clipIdx + 1) % clipCount;
            lastClipIndex[eventId] = clipIdx;
            lastPlayedUnscaled[eventId] = nowUnscaled;

            float pitch = entry.pitchMin >= entry.pitchMax
                ? entry.pitchMin
                : Mathf.Lerp(entry.pitchMin, entry.pitchMax, (NextRandom() & 65535u) / 65535f);

            var clip = entry.clips[clipIdx];
            double duration = clip != null ? clip.length / Math.Max(0.25f, pitch) : 0.25;
            pool[slotIndex].EventId = eventId;
            pool[slotIndex].Priority = entry.priority;
            pool[slotIndex].EndTime = nowUnscaled + duration;

            return new WorldAudioPlayDecision(true, gain, pitch, pan, clipIdx);
        }

        private void DispatchVoice(int slotIdx, WorldAudioEventEntry entry, in WorldAudioPlayDecision decision, double nowUnscaled)
        {
            var clip = entry.clips[decision.ClipIndex];
            if (clip == null) return;
            var src = pool[slotIdx].Source;
            if (src == null) return;
            src.Stop();
            src.clip = clip;
            src.volume = decision.Gain;
            src.pitch = decision.Pitch;
            src.panStereo = decision.StereoPan;
            src.priority = entry.priority;
            src.Play();
            pool[slotIdx].EndTime = nowUnscaled + clip.length / Math.Max(0.25f, decision.Pitch);
        }

        public void UpdateAmbience(
            float daylight,
            WeatherKind weatherKind,
            float precipitationIntensity,
            in WorldAudioCameraState camera,
            string localLoopEventId,
            float localLoopWeight,
            float unscaledDeltaTime,
            bool raidActive = false)
        {
            if (disposed) return;
            float ambBus = Muted ? 0f : busVolumes[(int)WorldAudioBus.Ambient] * MasterVolume;
            float dt = Mathf.Clamp(unscaledDeltaTime, 0f, 0.25f);
            float blend = 1f - Mathf.Exp(-dt * 3.5f);

            float rain = weatherKind == WeatherKind.Rain ? Mathf.Clamp01(precipitationIntensity) : 0f;
            float dry = 1f - rain * 0.7f;
            float exteriorScale = camera.CenterSkyExposed ? 1f : 0.22f;

            float targetDay = ambBus * ReadBaseVolume(WorldAudioEvents.AmbientDayBreeze, 0.32f) * Mathf.Clamp01(daylight) * dry * exteriorScale;
            float targetNight = ambBus * ReadBaseVolume(WorldAudioEvents.AmbientNightCrickets, 0.30f) * Mathf.Clamp01(1f - daylight) * dry * exteriorScale;
            float targetRainExt = ambBus * ReadBaseVolume(WorldAudioEvents.AmbientRainExterior, 0.42f) * rain * (camera.CenterSkyExposed ? 1f : 0.08f);
            float targetRainInt = ambBus * ReadBaseVolume(WorldAudioEvents.AmbientRainInterior, 0.38f) * rain * (camera.CenterSkyExposed ? 0.05f : 0.92f);

            dayGain = Mathf.Lerp(dayGain, targetDay, blend);
            nightGain = Mathf.Lerp(nightGain, targetNight, blend);
            rainExtGain = Mathf.Lerp(rainExtGain, targetRainExt, blend);
            rainIntGain = Mathf.Lerp(rainIntGain, targetRainInt, blend);

            ApplyLoopGain(dayLoop, dayGain);
            ApplyLoopGain(nightLoop, nightGain);
            ApplyLoopGain(rainExtLoop, rainExtGain);
            ApplyLoopGain(rainIntLoop, rainIntGain);

            // Proximity-based local loop (hot spring waterfall or cozy hearth/forge fire)
            if (!string.IsNullOrEmpty(localLoopEventId) && localLoopWeight > 0.05f)
            {
                if (!string.Equals(activeLocalLoopId, localLoopEventId, StringComparison.Ordinal))
                {
                    activeLocalLoopId = localLoopEventId;
                    BindLoopClip(localLoop, localLoopEventId);
                    if (localLpf != null)
                        localLpf.cutoffFrequency = string.Equals(localLoopEventId, WorldAudioEvents.AmbientHotSpring, StringComparison.Ordinal)
                            ? 1700f : 2600f;
                }
                float targetLocal = ambBus * ReadBaseVolume(localLoopEventId, 0.40f) * Mathf.Clamp01(localLoopWeight);
                localGain = Mathf.Lerp(localGain, targetLocal, blend);
            }
            else
            {
                localGain = Mathf.Lerp(localGain, 0f, blend);
            }
            ApplyLoopGain(localLoop, localGain);
            UpdateRimWorldMusic(daylight, raidActive, dt);
        }

        // Gentle sparse cave water drips ("똑... 뚝...") when viewing underground pools instead of tiring rushing noise.
        public void UpdateCaveDrips(bool nearCaveWater, Vector2 waterCell, in WorldAudioCameraState camera, float unscaledDeltaTime)
        {
            if (disposed || !nearCaveWater || camera.OrthoSizeCells > 14f) return;
            caveDripTimer -= Mathf.Clamp(unscaledDeltaTime, 0f, 0.25f);
            if (caveDripTimer > 0f) return;
            caveDripTimer = 3.5f + 3.0f * ((NextRandom() & 65535u) / 65535f);
            TryPlayWorld(WorldAudioEvents.WaterDrip, waterCell, in camera, Time.unscaledTimeAsDouble);
        }

        // RimWorld-cadence live construction audio:
        // while any visible site's WorkDone advances, plays: Saw (1.2s) -> pause -> Tap -> Tap -> Tap -> loop.
        public void ObserveConstructionWork(IReadOnlyList<ConstructionSiteSnapshot> sites, in WorldAudioCameraState camera, float unscaledDeltaTime)
        {
            if (disposed || sites == null || sites.Count == 0) return;
            float dt = Mathf.Clamp(unscaledDeltaTime, 0f, 0.25f);
            double now = Time.unscaledTimeAsDouble;

            for (int i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site.IsCancelled || string.IsNullOrEmpty(site.Id)) continue;
                bool progressed = siteWorkProgress.TryGetValue(site.Id, out double prev) && site.WorkDone > prev + 1e-5;
                siteWorkProgress[site.Id] = site.WorkDone;

                if (!siteCadence.TryGetValue(site.Id, out var state))
                    state = new ConstructionCadenceState { Step = 0, WaitSec = 0f, ActiveGraceSec = 0f };

                if (progressed) state.ActiveGraceSec = 1.6f;
                else state.ActiveGraceSec -= dt;

                if (state.ActiveGraceSec <= 0f)
                {
                    siteCadence[site.Id] = state;
                    continue;
                }

                state.WaitSec -= dt;
                if (state.WaitSec <= 0f)
                {
                    if (state.Step == 0)
                    {
                        // Avoid starting a new 1.2s saw stroke right before the completion "탁!" lands.
                        if (site.WorkRequired > 0 && site.WorkRequired - site.WorkDone < 0.35)
                        {
                            state.WaitSec = 0.25f;
                        }
                        else
                        {
                            TryPlayWorld(WorldAudioEvents.BuildSaw, new Vector2(site.Cell.X + 0.5f, site.Cell.Y + 0.5f), in camera, now);
                            state.Step = 1;
                            state.WaitSec = 1.48f;
                        }
                    }
                    else
                    {
                        TryPlayWorld(WorldAudioEvents.BuildHammer, new Vector2(site.Cell.X + 0.5f, site.Cell.Y + 0.5f), in camera, now);
                        state.WaitSec = state.Step == 3 ? 0.58f : 0.32f;
                        state.Step = state.Step == 3 ? 0 : state.Step + 1;
                    }
                }
                siteCadence[site.Id] = state;
            }
        }

        // Fires at the exact frame a construction order completes: cuts any ongoing saw tail cleanly and lands crisp "탁!".
        public void ObserveConstructionCompleted(in ConstructionCompletion completion, in WorldAudioCameraState camera)
        {
            if (disposed) return;
            if (!string.IsNullOrEmpty(completion.TargetId))
            {
                siteWorkProgress.Remove(completion.TargetId);
                siteCadence.Remove(completion.TargetId);
            }
            StopActiveVoices(WorldAudioEvents.BuildSaw);
            TryPlayWorld(WorldAudioEvents.BuildComplete, completion.Cell, in camera);
        }

        private void StopActiveVoices(string eventId)
        {
            for (int i = 0; i < pool.Length; i++)
            {
                if (string.Equals(pool[i].EventId, eventId, StringComparison.Ordinal) && pool[i].Source != null && pool[i].Source.isPlaying)
                {
                    pool[i].Source.Stop();
                    pool[i].EndTime = 0;
                }
            }
        }

        // RimWorld-style intermittent music scheduler:
        // plays one calm track cleanly, then rests in quiet ambience for 45-110s before starting the next track.
        private void UpdateRimWorldMusic(float daylight, bool raidActive, float dt)
        {
            float musicBus = Muted ? 0f : busVolumes[(int)WorldAudioBus.Music] * MasterVolume;
            float fadeBlend = 1f - Mathf.Exp(-dt * 0.9f);

            if (raidActive)
            {
                musicCalmGain = Mathf.Lerp(musicCalmGain, 0f, fadeBlend * 2f);
                if (musicCalmGain <= 0.004f && musicCalmSource.isPlaying)
                {
                    musicCalmSource.Stop();
                    musicPlayingCalm = false;
                }
                else if (musicCalmSource.isPlaying)
                {
                    musicCalmSource.volume = musicCalmGain;
                }
                float targetRaid = musicBus * ReadBaseVolume(WorldAudioEvents.MusicRaidTension, 0.55f);
                musicRaidGain = Mathf.Lerp(musicRaidGain, targetRaid, fadeBlend * 1.8f);
                ApplyLoopGain(musicRaidLoop, musicRaidGain);
                return;
            }

            musicRaidGain = Mathf.Lerp(musicRaidGain, 0f, fadeBlend * 1.5f);
            ApplyLoopGain(musicRaidLoop, musicRaidGain);

            if (musicPlayingCalm)
            {
                if (!musicCalmSource.isPlaying)
                {
                    // Track finished cleanly -> enter RimWorld quiet ambience rest gap
                    musicPlayingCalm = false;
                    musicCalmGain = 0f;
                    float span = Math.Max(0f, MusicRestMaxSeconds - MusicRestMinSeconds);
                    musicRestTimer = MusicRestMinSeconds + span * ((NextRandom() & 65535u) / 65535f);
                }
                else
                {
                    string activeEvent = daylight >= 0.35f ? WorldAudioEvents.MusicPeacefulDay : WorldAudioEvents.MusicNightDungeon;
                    float targetCalm = musicBus * ReadBaseVolume(activeEvent, 0.42f);
                    musicCalmGain = Mathf.Lerp(musicCalmGain, targetCalm, fadeBlend);
                    musicCalmSource.volume = musicCalmGain;
                }
            }
            else if (musicBus > 0.005f)
            {
                musicRestTimer -= dt;
                if (musicRestTimer <= 0f)
                {
                    string eventId = daylight >= 0.35f ? WorldAudioEvents.MusicPeacefulDay : WorldAudioEvents.MusicNightDungeon;
                    if (TryPickClip(eventId, out var clip) && clip != null)
                    {
                        musicCalmSource.clip = clip;
                        musicCalmSource.volume = 0f;
                        musicCalmGain = 0f;
                        musicCalmSource.Play();
                        musicPlayingCalm = true;
                    }
                    else
                    {
                        musicRestTimer = Math.Max(10f, MusicRestMinSeconds);
                    }
                }
            }
        }

        private bool TryPickClip(string eventId, out AudioClip clip)
        {
            clip = null;
            if (catalog == null || !catalog.TryFind(eventId, out var entry) || entry.clips == null || entry.clips.Length == 0)
                return false;
            int n = entry.clips.Length;
            int idx = n == 1 ? 0 : (int)(NextRandom() % (uint)n);
            if (n > 1 && lastClipIndex.TryGetValue(eventId, out int last) && idx == last)
                idx = (idx + 1) % n;
            lastClipIndex[eventId] = idx;
            clip = entry.clips[idx];
            return clip != null;
        }

        public static WorldAudioCameraState ReadCameraState(Camera camera, WorldGrid grid, GridCoordinates coordinates)
        {
            if (camera == null || grid == null || coordinates == null)
                return new WorldAudioCameraState(Vector2.zero, 12f, 20f, true);
            var cell3 = coordinates.CellToWorld.inverse.MultiplyPoint3x4(camera.transform.position);
            var center = new Vector2(cell3.x, cell3.y);
            float orthoCells = camera.orthographic ? camera.orthographicSize / Math.Max(0.01f, coordinates.CellHeight) : 12f;
            float halfWCells = orthoCells * Math.Max(0.5f, camera.aspect);
            var probe = new CellCoord(Mathf.Clamp(Mathf.FloorToInt(center.x), 0, grid.Width - 1),
                Mathf.Clamp(Mathf.FloorToInt(center.y), 0, grid.Height - 1));
            bool skyExposed = grid.TryGetCell(probe, out var cell) && cell.Area == CellArea.Exterior;
            return new WorldAudioCameraState(center, orthoCells, halfWCells, skyExposed);
        }

        public void ObserveGridChange(GridChange change, in WorldAudioCameraState camera)
        {
            if (change.Cells != null)
            for (int i = 0; i < change.Cells.Count; i++)
            {
                var delta = change.Cells[i];
                if (delta.Before.Area == CellArea.Blocked && delta.After.Area != CellArea.Blocked)
                {
                    TryPlayWorld(WorldAudioEvents.MineStone, delta.Cell, in camera);
                    break;
                }
            }
            if (change.Boundaries != null)
            for (int i = 0; i < change.Boundaries.Count; i++)
            {
                var b = change.Boundaries[i];
                if (b.Before.Kind == BoundaryKind.ClosedDoor && b.After.Kind == BoundaryKind.OpenDoor)
                {
                    TryPlayWorld(WorldAudioEvents.DoorOpen, new CellCoord(b.Edge.X, b.Edge.Y), in camera);
                    break;
                }
                if (b.Before.Kind == BoundaryKind.OpenDoor && b.After.Kind == BoundaryKind.ClosedDoor)
                {
                    TryPlayWorld(WorldAudioEvents.DoorClose, new CellCoord(b.Edge.X, b.Edge.Y), in camera);
                    break;
                }
                if (!b.Before.IsSolid && b.After.IsSolid)
                {
                    TryPlayWorld(WorldAudioEvents.BuildHammer, new CellCoord(b.Edge.X, b.Edge.Y), in camera);
                    break;
                }
            }
            if (change.Placement != null)
                TryPlayWorld(WorldAudioEvents.UiPlaceFacility, change.Placement.Origin, in camera);
        }

        private float ReadBaseVolume(string eventId, float fallback) =>
            catalog != null && catalog.TryFind(eventId, out var e) ? e.volume : fallback;

        private static void ApplyLoopGain(AudioSource src, float gain)
        {
            if (src == null || src.clip == null) return;
            if (gain > 0.004f)
            {
                src.volume = gain;
                if (!src.isPlaying) src.Play();
            }
            else if (src.isPlaying)
            {
                src.volume = 0f;
                src.Stop();
            }
        }

        private uint NextRandom()
        {
            uint x = rngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            rngState = x;
            return x;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (root != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(root);
                else UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
