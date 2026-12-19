using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using Unity.Collections;
using UnityEditor;
using UnityEditor.Media;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    [InitializeOnLoad]
    public static class VisualOverhaulSfxPreviewCapture
    {
        private const string ActiveKey = "DungeonStory.SfxPreviewMp4";
        private const int W = 1280, H = 768, Fps = 20, TotalFrames = 480; // 24.0 seconds, real live gameplay pacing
        private const int SampleRate = 44100, Channels = 2;

        private static GridWorldBehaviour host;
        private static GridWorld world;
        private static WorldAudioCatalogSO catalog;
        private static MediaEncoder encoder;
        private static RenderTexture rt;
        private static Texture2D tex;
        private static string mp4Path;
        private static int stage, frame, lastUnityFrame;
        private static float[] stereoMix;
        private static int totalSamples;
        private static float curCamX, curCamY;
        private static int doorClipSeq, buildClipSeq;
        private static string demoSiteId, demoBuilderId;
        private static CellCoord demoSiteCell;
        private static bool demoSiteStarted, demoSiteCompleted;
        private static double demoSitePrevWork;
        private static int buildStep;
        private static float buildWaitSec, buildActiveGraceSec;
        private static Action<GridChange> liveChangeObserver;
        private static Action<ConstructionCompletion> liveCompletedObserver;
        private static readonly List<ActiveVoice> liveVoices = new();
        private static readonly Dictionary<string, float[]> clipCache = new(StringComparer.Ordinal);
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        private sealed class ActiveVoice
        {
            public string EventId;
            public float[] Samples; // interleaved stereo at 44100Hz
            public double CursorFrame;
            public double Pitch;
            public float LGain;
            public float RGain;
            public int FadeOutSamplesLeft; // >0 => smoothly fading out on completion
            public int FadeOutTotal;
        }

        private sealed class ScheduledSfx
        {
            public float TimeSec;
            public string EventId;
            public float TargetPeak;
            public float Pan;
            public float Pitch;
            public int ClipIndex;
            public float LowPassHz;
        }

        static VisualOverhaulSfxPreviewCapture() => EditorApplication.update += Update;

        [MenuItem("DungeonStory/Audio/Record Calm Gameplay SFX+BGM Preview MP4")]
        public static void Run()
        {
            SessionState.SetBool(ActiveKey, true);
            stage = 0; frame = 0; lastUnityFrame = -1;
            EditorSceneManager.OpenScene("Assets/Scenes/GridSandbox.unity", OpenSceneMode.Single);
            EditorApplication.isPlaying = true;
        }

        private static void Update()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            if (!EditorApplication.isPlaying) return;
            if (Time.frameCount == lastUnityFrame) return;
            lastUnityFrame = Time.frameCount;

            try
            {
                if (stage == 0)
                {
                    host = UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>();
                    if (host == null || host.World == null || host.WorldCamera == null) return;
                    catalog = WorldAudioCatalogSO.LoadOptional();
                    if (catalog == null) throw new InvalidOperationException("Missing WorldAudioCatalog.asset");

                    var buildMethod = typeof(VisualOverhaulAntFarmCapture).GetMethod("BuildAndBind",
                        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                    typeof(VisualOverhaulAntFarmCapture).GetField("host",
                        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.SetValue(null, host);
                    buildMethod.Invoke(null, new object[] { false });
                    world = host.World;
                    host.SetSimulationSpeed(0);

                    // Stage a dedicated idle carpenter + material stockpile on 2F Bedroom; start the actual build when camera arrives at t=5.4s!
                    PrepareLiveConstructionCrew();

                    totalSamples = (TotalFrames * SampleRate) / Fps;
                    stereoMix = BuildCalmAudioTrack(catalog, totalSamples);

                    string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings"));
                    Directory.CreateDirectory(outDir);
                    mp4Path = Path.Combine(outDir, "latest_audio_preview.mp4");
                    if (File.Exists(mp4Path)) File.Delete(mp4Path);

                    var videoAttr = new VideoTrackAttributes
                    {
                        frameRate = new MediaRational(Fps),
                        width = W,
                        height = H,
                        includeAlpha = false,
                        bitRateMode = VideoBitrateMode.High
                    };
                    var audioAttr = new AudioTrackAttributes
                    {
                        sampleRate = new MediaRational(SampleRate),
                        channelCount = Channels,
                        language = "ko"
                    };
                    encoder = new MediaEncoder(mp4Path, videoAttr, audioAttr);
                    rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Point };
                    rt.Create();
                    tex = new Texture2D(W, H, TextureFormat.RGBA32, false);

                    for (int i = 0; i < 10; i++) world.Tick(0.05, Air);
                    liveVoices.Clear();
                    clipCache.Clear();
                    doorClipSeq = 0;
                    buildClipSeq = 0;
                    buildStep = 0;
                    buildWaitSec = 0f;
                    demoSitePrevWork = 0;
                    ComputeCamera(0f, out curCamX, out curCamY, out _);

                    liveChangeObserver = OnLiveGridChange;
                    liveCompletedObserver = OnLiveConstructionCompleted;
                    world.Changed += liveChangeObserver;
                    world.Construction.ProjectCompleted += liveCompletedObserver;
                    stage = 1;
                    return;
                }

                if (stage == 1)
                {
                    float t = frame / (float)Fps;
                    float dt = 1f / Fps;
                    ComputeCamera(t, out curCamX, out curCamY, out float scale);

                    // Start the REAL construction order right as the camera frames 2F Bedroom (t = 5.4s)!
                    if (!demoSiteStarted && t >= 5.4f)
                    {
                        demoSiteStarted = true;
                        StartLiveConstructionOnCamera(t);
                    }

                    // Normal 1.0x gameplay speed so residents walk, saw, hammer, and complete naturally!
                    world.Tick(0.05, Air);
                    ObserveLiveConstructionCadence(dt);

                    RenderFrameToEncoder(curCamX, curCamY, scale);

                    int s0 = (frame * SampleRate) / Fps;
                    int s1 = ((frame + 1) * SampleRate) / Fps;
                    int framesInSlice = s1 - s0;
                    int count = framesInSlice * Channels;
                    var buf = new NativeArray<float>(count, Allocator.Temp);
                    try
                    {
                        for (int i = 0; i < framesInSlice; i++)
                        {
                            float l = stereoMix[(s0 + i) * 2];
                            float r = stereoMix[(s0 + i) * 2 + 1];
                            for (int v = liveVoices.Count - 1; v >= 0; v--)
                            {
                                var voice = liveVoices[v];
                                int fIdx = (int)voice.CursorFrame;
                                voice.CursorFrame += voice.Pitch;
                                int vFrames = voice.Samples.Length / 2;
                                if (fIdx >= vFrames) { liveVoices.RemoveAt(v); continue; }

                                float fade = 1f;
                                if (voice.FadeOutTotal > 0)
                                {
                                    fade = voice.FadeOutSamplesLeft / (float)voice.FadeOutTotal;
                                    voice.FadeOutSamplesLeft--;
                                    if (voice.FadeOutSamplesLeft <= 0) { liveVoices.RemoveAt(v); continue; }
                                }
                                float mono = 0.5f * (voice.Samples[fIdx * 2] + voice.Samples[fIdx * 2 + 1]) * fade;
                                l += mono * voice.LGain;
                                r += mono * voice.RGain;
                            }
                            buf[i * 2] = (float)Math.Tanh(l * 1.05);
                            buf[i * 2 + 1] = (float)Math.Tanh(r * 1.05);
                        }
                        encoder.AddSamples(buf);
                    }
                    finally { buf.Dispose(); }

                    frame++;
                    if (frame >= TotalFrames) Finish(null);
                }
            }
            catch (Exception ex)
            {
                Finish(ex.ToString());
            }
        }

        private static void PrepareLiveConstructionCrew()
        {
            demoSiteId = null;
            demoSiteCell = new CellCoord(35, 21);
            demoBuilderId = "목수 리아";
            demoSiteStarted = false;
            demoSiteCompleted = false;

            // Spawn a dedicated carpenter right beside 2F storage (without Resident Routine lock so TryAssignSite dispatches her on cue!)
            bool added = world.Construction.Workforce.TryAdd(demoBuilderId, new CellCoord(35, 21), 8,
                origin: new CharacterOriginProfile(777, Array.Empty<InitialProficiency>(), demoBuilderId, "beastfolk"));
            if (added)
            {
                world.TryGrantStartingEquipmentForSetup(demoBuilderId, new[]
                {
                    "equipment-item:clothing:underwear", "equipment-item:clothing:shirt",
                    "equipment-item:clothing:trousers", "equipment-item:clothing:shoes"
                });
                world.Construction.Workforce.SetExternalDispatch(demoBuilderId, true);
            }
            bool supplyOk = world.Construction.TryAddSupply("build-demo-supply", new CellCoord(35, 21), 32, out var sErr);
            Debug.Log($"[LIVE BUILD] Prepared carpenter={demoBuilderId} added={added} supplyOk={supplyOk} sErr={sErr}");
        }

        private static void StartLiveConstructionOnCamera(float t)
        {
            // Prefer real blueprints with buildSeconds >= 2-3s so the viewer hears full RimWorld saw + hammer + "탁!" completion!
            var candidates = new (string Blueprint, CellCoord Site)[]
            {
                ("research-bench", new CellCoord(35, 21)),
                ("research-bench", new CellCoord(36, 21)),
                ("commons-table",  new CellCoord(35, 21)),
                ("commons-table",  new CellCoord(36, 21)),
                ("bed",            new CellCoord(36, 21)),
            };

            foreach (var c in candidates)
            {
                if (!world.Construction.TryStart("오디오 데모 건설", c.Blueprint, c.Site, 0, out var err))
                {
                    Debug.Log($"[LIVE BUILD] TryStart {c.Blueprint} at ({c.Site.X},{c.Site.Y}) rejected: {err}");
                    continue;
                }

                demoSiteId = "오디오 데모 건설";
                demoSiteCell = c.Site;
                demoSitePrevWork = 0;
                buildStep = 0;
                buildWaitSec = 0f;
                buildActiveGraceSec = 0f;

                ConstructionSiteSnapshot snap = default;
                foreach (var s in world.Construction.SiteSnapshots)
                    if (s.Id == demoSiteId) { snap = s; break; }

                if (snap.MaterialItems != null)
                {
                    foreach (var item in snap.MaterialItems)
                    {
                        int need = snap.RemainingNeed(item);
                        if (need <= 0) continue;
                        world.Construction.TryDepositSupply("build-demo-supply", item, need);
                        world.Facilities.TryDepositItem("2F 자재 창고", item, need);
                    }
                }

                // Play subtle blueprint placement click as the construction plan appears!
                SpawnLiveVoice(WorldAudioEvents.UiPlaceFacility, 0, targetPeak: 0.13f, pan: 0.05f, lowPassHz: 3600f, pitch: 1.02);
                bool ok = world.Construction.Workforce.TryAssignSite(demoBuilderId, demoSiteId);
                Debug.Log($"[LIVE BUILD] t={t:F2}s STARTED {c.Blueprint} at ({c.Site.X},{c.Site.Y}) workReq={snap.WorkRequired:F1}s assigned={ok}");
                return;
            }
            Debug.LogWarning("[LIVE BUILD] No candidate construction site succeeded.");
        }

        private static void ObserveLiveConstructionCadence(float dt)
        {
            if (demoSiteId == null || demoSiteCompleted) return;
            for (int i = 0; i < world.Construction.SiteSnapshots.Count; i++)
            {
                var site = world.Construction.SiteSnapshots[i];
                if (site.Id != demoSiteId) continue;

                bool progressed = site.WorkDone > demoSitePrevWork + 1e-5;
                demoSitePrevWork = site.WorkDone;
                if (progressed) buildActiveGraceSec = 2.0f;
                else buildActiveGraceSec -= dt;
                if (buildActiveGraceSec <= 0f) return;

                buildWaitSec -= dt;
                if (buildWaitSec > 0f) return;

                float dx = site.Cell.X + 0.5f - curCamX;
                float dy = site.Cell.Y + 0.5f - curCamY;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float atten = Mathf.Clamp01(1f - dist / 20f);
                float pan = Mathf.Clamp(dx / 10f, -0.6f, 0.6f);

                if (buildStep == 0)
                {
                    // 스-삭 · 스-삭 (1.2s saw)
                    SpawnLiveVoice(WorldAudioEvents.BuildSaw, buildClipSeq++, targetPeak: 0.13f * atten, pan, 3400f, 1.0);
                    Debug.Log($"[LIVE BUILD SFX] t={frame / (float)Fps:F2}s SAW work={site.WorkDone:F1}/{site.WorkRequired:F1}");
                    buildStep = 1;
                    buildWaitSec = 1.48f;
                }
                else
                {
                    // 톡 · 톡 · 톡 (3 unhurried wooden taps)
                    double tapPitch = buildStep == 2 ? 0.96 : (buildStep == 3 ? 1.03 : 1.00);
                    SpawnLiveVoice(WorldAudioEvents.BuildHammer, buildClipSeq++, targetPeak: 0.14f * atten, pan, 3800f, tapPitch);
                    Debug.Log($"[LIVE BUILD SFX] t={frame / (float)Fps:F2}s TAP#{buildStep} work={site.WorkDone:F1}/{site.WorkRequired:F1}");
                    buildWaitSec = buildStep == 3 ? 0.58f : 0.32f;
                    buildStep = buildStep == 3 ? 0 : buildStep + 1;
                }
                return;
            }
        }

        private static void OnLiveConstructionCompleted(ConstructionCompletion completion)
        {
            if (completion.TargetId == demoSiteId) demoSiteCompleted = true;

            // Smoothly fade out any ongoing saw stroke over 25ms so the completion "탁!" lands cleanly!
            int fadeSamples = (int)(0.025f * SampleRate);
            for (int i = 0; i < liveVoices.Count; i++)
            {
                if (liveVoices[i].EventId == WorldAudioEvents.BuildSaw && liveVoices[i].FadeOutTotal == 0)
                {
                    liveVoices[i].FadeOutTotal = fadeSamples;
                    liveVoices[i].FadeOutSamplesLeft = fadeSamples;
                }
            }

            float dx = completion.Cell.X + 0.5f - curCamX;
            float dy = completion.Cell.Y + 0.5f - curCamY;
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            float atten = Mathf.Clamp01(1f - dist / 22f);
            float pan = Mathf.Clamp(dx / 10f, -0.6f, 0.6f);
            SpawnLiveVoice(WorldAudioEvents.BuildComplete, 0, targetPeak: 0.20f * atten, pan, 3600f, 0.98);
            Debug.Log($"[LIVE BUILD SFX] t={frame / (float)Fps:F2}s COMPLETE '탁!' target={completion.TargetId} cell=({completion.Cell.X},{completion.Cell.Y})");
        }

        private static void ComputeCamera(float t, out float cx, out float cy, out float pixelScale)
        {
            pixelScale = 1f;
            float buildX = demoSiteId != null ? demoSiteCell.X - 1.5f : 31.0f;
            float buildY = demoSiteId != null ? demoSiteCell.Y + 1.4f : 19.0f;

            if (t < 5.0f)
            {
                // Ch1 (0-5s): Sunlit west meadow & farm -> glide toward stronghold entrance
                float u = Mathf.SmoothStep(0f, 1f, t / 5.0f);
                cx = Mathf.Lerp(10.0f, 19.0f, u);
                cy = 20.0f;
            }
            else if (t < 7.0f)
            {
                // Smooth pan straight onto the live construction site!
                float u = Mathf.SmoothStep(0f, 1f, (t - 5.0f) / 2.0f);
                cx = Mathf.Lerp(19.0f, buildX, u);
                cy = Mathf.Lerp(20.0f, buildY, u);
            }
            else if (t < 14.5f)
            {
                // Ch2 (7-14.5s): Hold gently over the live construction room (watch resident saw, hammer & complete "탁!")
                float u = Mathf.SmoothStep(0f, 1f, (t - 7.0f) / 7.5f);
                cx = Mathf.Lerp(buildX, buildX + 1.2f, u);
                cy = buildY;
            }
            else if (t < 19.0f)
            {
                // Ch3 (14.5-19s): Slow serene descent to steaming B2 cave hot spring
                float u = Mathf.SmoothStep(0f, 1f, (t - 14.5f) / 4.5f);
                cx = Mathf.Lerp(buildX + 1.2f, 22.0f, u);
                cy = Mathf.Lerp(buildY, 8.8f, u);
            }
            else
            {
                // Ch4 (19-24s): Rainy outdoor meadow gliding back indoors through wooden door
                float u = Mathf.SmoothStep(0f, 1f, (t - 19.0f) / 5.0f);
                cx = Mathf.Lerp(12.0f, 25.0f, u);
                cy = 19.6f;
            }
        }

        private static void OnLiveGridChange(GridChange change)
        {
            if (change.Boundaries == null || catalog == null) return;
            for (int i = 0; i < change.Boundaries.Count; i++)
            {
                var b = change.Boundaries[i];
                string ev = null;
                if (b.Before.Kind == BoundaryKind.ClosedDoor && b.After.Kind == BoundaryKind.OpenDoor)
                    ev = WorldAudioEvents.DoorOpen;
                else if (b.Before.Kind == BoundaryKind.OpenDoor && b.After.Kind == BoundaryKind.ClosedDoor)
                    ev = WorldAudioEvents.DoorClose;
                if (ev == null) continue;

                float dx = b.Edge.X - curCamX;
                float dy = b.Edge.Y - curCamY;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                if (dist > 15f) continue;

                float atten = Mathf.Clamp01(1f - dist / 18f);
                float pan = Mathf.Clamp(dx / 10f, -0.65f, 0.65f);
                bool isClose = ev == WorldAudioEvents.DoorClose;
                SpawnLiveVoice(ev, doorClipSeq++, targetPeak: (isClose ? 0.11f : 0.13f) * atten, pan, 2600f, isClose ? 0.88 : 1.00);
                Debug.Log($"[LIVE SFX] t={frame / (float)Fps:F2}s {ev} edge=({b.Edge.X},{b.Edge.Y}) dist={dist:F1} atten={atten:F2}");
                break;
            }
        }

        private static void SpawnLiveVoice(string eventId, int clipIdx, float targetPeak, float pan, float lowPassHz, double pitch)
        {
            if (!catalog.TryFind(eventId, out var entry) || entry.clips == null || entry.clips.Length == 0) return;
            var clip = entry.clips[clipIdx % entry.clips.Length];
            if (clip == null) return;
            string key = $"{eventId}:{clip.name}:{(int)lowPassHz}";
            if (!clipCache.TryGetValue(key, out var samples))
            {
                samples = ReadStereoSamples(clip);
                ApplyStereoLowPass(samples, lowPassHz);
                clipCache[key] = samples;
            }
            if (samples.Length < 4) return;
            float peak = 0f;
            for (int i = 0; i < samples.Length; i++) peak = Math.Max(peak, Math.Abs(samples[i]));
            if (peak < 1e-5f) return;
            float norm = targetPeak / peak;
            float panAngle = (Mathf.Clamp(pan, -1f, 1f) + 1f) * 0.25f * Mathf.PI;
            liveVoices.Add(new ActiveVoice
            {
                EventId = eventId,
                Samples = samples,
                CursorFrame = 0,
                Pitch = pitch,
                LGain = norm * Mathf.Cos(panAngle),
                RGain = norm * Mathf.Sin(panAngle)
            });
        }

        private static void RenderFrameToEncoder(float cx, float cy, float pixelScale)
        {
            var cam = host.WorldCamera;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.aspect = (float)W / H;
            cam.orthographic = true;
            cam.orthographicSize = (H * 0.5f) / (64f * pixelScale) * host.Coordinates.CellHeight;
            var worldPos = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cx, cy, 0));
            cam.transform.position = new Vector3(worldPos.x, worldPos.y, cam.transform.position.z);

            var prevRt = cam.targetTexture;
            var prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply(false, false);
            cam.targetTexture = prevRt;
            RenderTexture.active = prevActive;

            encoder.AddFrame(tex);
        }

        private static float[] BuildCalmAudioTrack(WorldAudioCatalogSO cat, int numSamples)
        {
            var mix = new float[numSamples * Channels];

            // 1. User's bespoke Suno acoustic guitar BGM (whisper-soft warm bed underneath all gameplay)
            AddStereoLoopTrack(mix, cat, WorldAudioEvents.MusicPeacefulDay, numSamples, targetRms: 0.034f, peakCap: 0.13f, lowPassHz: 0f, startOffsetSec: 0.0f, t =>
            {
                if (t < 0.8f) return 0f;
                float fadeIn = Mathf.Clamp01((t - 0.8f) / 1.1f);
                float fadeOut = Mathf.Clamp01((24.0f - t) / 2.4f);
                return fadeIn * fadeOut;
            });

            // 2. Clean, non-fatiguing ambience (morning breeze + gentle drizzle in rain chapter only)
            AddStereoLoopTrack(mix, cat, WorldAudioEvents.AmbientDayBreeze, numSamples, targetRms: 0.015f, peakCap: 0.05f, lowPassHz: 3000f, startOffsetSec: 0f, t =>
                t < 6.4f ? Mathf.Clamp01(t / 0.8f) * Mathf.Clamp01((6.4f - t) / 1.3f) : 0f);

            AddStereoLoopTrack(mix, cat, WorldAudioEvents.AmbientRainExterior, numSamples, targetRms: 0.014f, peakCap: 0.05f, lowPassHz: 1500f, startOffsetSec: 0f, t =>
                t >= 18.8f && t < 21.8f ? Mathf.Clamp01((t - 18.8f) / 1.0f) * Mathf.Clamp01((21.8f - t) / 1.2f) : 0f);

            AddStereoLoopTrack(mix, cat, WorldAudioEvents.AmbientRainInterior, numSamples, targetRms: 0.015f, peakCap: 0.05f, lowPassHz: 700f, startOffsetSec: 0f, t =>
                t >= 20.6f ? Mathf.Clamp01((t - 20.6f) / 1.1f) * Mathf.Clamp01((24.0f - t) / 1.5f) : 0f);

            // 3. Cave hot spring drips & light swim splash (doors & construction are 100% LIVE from GridWorld!)
            var cues = new[]
            {
                Cue(15.60f, WorldAudioEvents.WaterDrip,    0.075f, -0.20f, 1.04f, 0, 3600f),
                Cue(17.10f, WorldAudioEvents.WaterSplash,  0.085f,  0.12f, 0.98f, 0, 2800f),
                Cue(18.30f, WorldAudioEvents.WaterDrip,    0.065f,  0.25f, 0.93f, 1, 3400f),
            };

            foreach (var c in cues) MixOneShot(mix, cat, c, numSamples);
            LogMixLoudnessReport(mix, numSamples);
            return mix;
        }

        private static ScheduledSfx Cue(float t, string id, float targetPeak, float pan, float pitch, int clipIdx, float lowPassHz = 0f) =>
            new() { TimeSec = t, EventId = id, TargetPeak = targetPeak, Pan = pan, Pitch = pitch, ClipIndex = clipIdx, LowPassHz = lowPassHz };

        private static void ApplyStereoLowPass(float[] stereo, float cutoffHz)
        {
            if (cutoffHz <= 0f || stereo.Length < 4) return;
            float rc = 1f / (2f * Mathf.PI * cutoffHz);
            float dt = 1f / SampleRate;
            float a = dt / (rc + dt);
            int frames = stereo.Length / 2;
            for (int pass = 0; pass < 2; pass++)
            {
                float yl = stereo[0], yr = stereo[1];
                for (int i = 0; i < frames; i++)
                {
                    yl += a * (stereo[i * 2] - yl);
                    yr += a * (stereo[i * 2 + 1] - yr);
                    stereo[i * 2] = yl;
                    stereo[i * 2 + 1] = yr;
                }
            }
        }

        private static void LogMixLoudnessReport(float[] mix, int totalFrames)
        {
            int secCount = totalFrames / SampleRate;
            var parts = new System.Text.StringBuilder("[MIX CHECK] per-sec peak/rms:");
            for (int s = 0; s < secCount; s++)
            {
                int f0 = s * SampleRate;
                int f1 = Math.Min(totalFrames, (s + 1) * SampleRate);
                float pk = 0f; double sq = 0;
                for (int f = f0; f < f1; f++)
                {
                    float l = mix[f * 2], r = mix[f * 2 + 1];
                    pk = Math.Max(pk, Math.Max(Math.Abs(l), Math.Abs(r)));
                    sq += l * l + r * r;
                }
                double rms = Math.Sqrt(sq / Math.Max(1, (f1 - f0) * 2));
                parts.Append($" {s}s={pk:F2}/{rms:F2}");
            }
            Debug.Log(parts.ToString());
        }

        private static float[] ReadStereoSamples(AudioClip clip)
        {
            if (clip == null) return Array.Empty<float>();
            if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
            int srcCh = Math.Max(1, clip.channels);
            int srcFrames = clip.samples;
            var raw = new float[srcFrames * srcCh];
            clip.GetData(raw, 0);

            double ratio = (double)clip.frequency / SampleRate;
            int dstFrames = Math.Max(1, (int)(srcFrames / ratio));
            var stereo = new float[dstFrames * 2];
            for (int i = 0; i < dstFrames; i++)
            {
                double sp = i * ratio;
                int i0 = Math.Min(srcFrames - 1, (int)sp);
                int i1 = Math.Min(srcFrames - 1, i0 + 1);
                float frac = (float)(sp - i0);
                float l0 = raw[i0 * srcCh];
                float l1 = raw[i1 * srcCh];
                float r0 = srcCh > 1 ? raw[i0 * srcCh + 1] : l0;
                float r1 = srcCh > 1 ? raw[i1 * srcCh + 1] : l1;
                stereo[i * 2] = l0 * (1f - frac) + l1 * frac;
                stereo[i * 2 + 1] = r0 * (1f - frac) + r1 * frac;
            }
            return stereo;
        }

        private static float ComputeRmsScale(float[] samples, float targetRms)
        {
            if (samples.Length == 0) return 1f;
            double sumSq = 0;
            for (int i = 0; i < samples.Length; i++) sumSq += samples[i] * samples[i];
            double rms = Math.Sqrt(sumSq / samples.Length);
            if (rms < 1e-5) return 1f;
            return (float)Math.Clamp(targetRms / rms, 0.08, 4.0);
        }

        private static void AddStereoLoopTrack(
            float[] stereo, WorldAudioCatalogSO cat, string eventId, int totalFrames,
            float targetRms, float peakCap, float lowPassHz, float startOffsetSec, Func<float, float> env)
        {
            if (!cat.TryFind(eventId, out var entry) || entry.clips == null || entry.clips.Length == 0) return;
            var samples = ReadStereoSamples(entry.clips[0]);
            int clipFrames = samples.Length / 2;
            if (clipFrames == 0) return;
            ApplyStereoLowPass(samples, lowPassHz);
            float rmsScale = ComputeRmsScale(samples, targetRms);
            int offsetFrames = (int)(startOffsetSec * SampleRate) % clipFrames;

            for (int i = 0; i < totalFrames; i++)
            {
                float e = env(i / (float)SampleRate);
                if (e <= 0.0005f) continue;
                int idx = ((i + offsetFrames) % clipFrames) * 2;
                float sl = samples[idx] * rmsScale;
                float sr = samples[idx + 1] * rmsScale;
                if (peakCap > 0.01f)
                {
                    sl = peakCap * (float)Math.Tanh(sl / peakCap);
                    sr = peakCap * (float)Math.Tanh(sr / peakCap);
                }
                stereo[i * 2] += sl * e;
                stereo[i * 2 + 1] += sr * e;
            }
        }

        private static void MixOneShot(float[] stereo, WorldAudioCatalogSO cat, ScheduledSfx cue, int totalFrames)
        {
            if (!cat.TryFind(cue.EventId, out var entry) || entry.clips == null || entry.clips.Length == 0) return;
            var clip = entry.clips[cue.ClipIndex % entry.clips.Length];
            var clipStereo = ReadStereoSamples(clip);
            int clipFrames = clipStereo.Length / 2;
            if (clipFrames == 0) return;
            ApplyStereoLowPass(clipStereo, cue.LowPassHz);

            float peak = 0f; double sumSq = 0;
            for (int i = 0; i < clipStereo.Length; i++)
            {
                float a = Math.Abs(clipStereo[i]);
                if (a > peak) peak = a;
                sumSq += clipStereo[i] * clipStereo[i];
            }
            if (peak < 1e-5f) return;
            float rms = (float)Math.Sqrt(sumSq / clipStereo.Length);
            float scaleByPeak = cue.TargetPeak / peak;
            float scaleByRms = rms > 1e-5f ? (cue.TargetPeak * 0.45f) / rms : scaleByPeak;
            float norm = Math.Min(scaleByPeak, scaleByRms);

            int start = (int)(cue.TimeSec * SampleRate);
            float panAngle = (Mathf.Clamp(cue.Pan, -1f, 1f) + 1f) * 0.25f * Mathf.PI;
            float lGain = norm * Mathf.Cos(panAngle);
            float rGain = norm * Mathf.Sin(panAngle);
            double pitch = Math.Max(0.25, cue.Pitch);
            int dstLen = (int)(clipFrames / pitch);
            for (int i = 0; i < dstLen; i++)
            {
                int dst = start + i;
                if (dst < 0 || dst >= totalFrames) continue;
                double sp = i * pitch;
                int i0 = Math.Min(clipFrames - 1, (int)sp);
                int i1 = Math.Min(clipFrames - 1, i0 + 1);
                float f = (float)(sp - i0);
                float mono0 = 0.5f * (clipStereo[i0 * 2] + clipStereo[i0 * 2 + 1]);
                float mono1 = 0.5f * (clipStereo[i1 * 2] + clipStereo[i1 * 2 + 1]);
                float s = mono0 * (1f - f) + mono1 * f;
                stereo[dst * 2] += s * lGain;
                stereo[dst * 2 + 1] += s * rGain;
            }
        }

        private static void Finish(string err)
        {
            SessionState.SetBool(ActiveKey, false);
            if (world != null)
            {
                if (liveChangeObserver != null) world.Changed -= liveChangeObserver;
                if (liveCompletedObserver != null) world.Construction.ProjectCompleted -= liveCompletedObserver;
            }
            liveChangeObserver = null;
            liveCompletedObserver = null;
            liveVoices.Clear();
            clipCache.Clear();
            encoder?.Dispose(); encoder = null;
            if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); rt = null; }
            if (tex != null) { UnityEngine.Object.DestroyImmediate(tex); tex = null; }
            if (err == null) Debug.Log("SFX_PREVIEW_MP4=PASS path=" + mp4Path);
            else Debug.LogError("SFX_PREVIEW_MP4=FAIL " + err);
            EditorApplication.Exit(err == null ? 0 : 1);
        }
    }
}
