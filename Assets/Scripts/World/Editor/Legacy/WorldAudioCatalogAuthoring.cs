using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class WorldAudioCatalogAuthoring
    {
        private const string LeohpazDir = "Assets/Audio/WorldSfx/Leohpaz/";
        private const string KenneyDir = "Assets/Audio/WorldSfx/Kenney/";
        private const string AmbienceDir = "Assets/Audio/WorldSfx/Ambience/";
        private const string MusicDir = "Assets/Audio/WorldSfx/Music/";
        private const string OgaDir = "Assets/Audio/WorldSfx/OpenGameArt/";
        private const string CatalogPath = "Assets/Scripts/World/Presentation/Resources/WorldAudioCatalog.asset";

        [MenuItem("DungeonStory/Audio/Build World Audio Catalog (Unified Pixel SFX + RimWorld BGM)")]
        public static void BuildCatalog()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var entries = new List<WorldAudioEventEntry>
            {
                // --- RimWorld-Style Intermittent BGM (Bespoke Suno Acoustic Guitar + Raid Tension) ---
                Make(WorldAudioEvents.MusicPeacefulDay, WorldAudioBus.Music, 0.36f, 1f, 1f, 0f, 1, 0f, 0f, false, 200,
                    Music("bgm_suno_frontier_dusk.mp3")),
                Make(WorldAudioEvents.MusicNightDungeon, WorldAudioBus.Music, 0.32f, 1f, 1f, 0f, 1, 0f, 0f, false, 200,
                    Music("bgm_suno_frontier_dusk.mp3")),
                Make(WorldAudioEvents.MusicRaidTension, WorldAudioBus.Music, 0.42f, 1f, 1f, 0f, 1, 0f, 0f, true, 195,
                    Music("bgm_raid_tension.ogg")),

                // --- Seamless Looping Ambience (Warm Low-Passed, Subtle Under BGM) ---
                Make(WorldAudioEvents.AmbientDayBreeze, WorldAudioBus.Ambient, 0.20f, 1f, 1f, 0f, 1, 0f, 0f, true, 180,
                    Amb("amb_day_forest.mp3")),
                Make(WorldAudioEvents.AmbientNightCrickets, WorldAudioBus.Ambient, 0.18f, 1f, 1f, 0f, 1, 0f, 0f, true, 180,
                    Amb("amb_night_crickets.mp3")),
                Make(WorldAudioEvents.AmbientRainExterior, WorldAudioBus.Ambient, 0.22f, 1f, 1f, 0f, 1, 0f, 0f, true, 170,
                    Amb("amb_rain_exterior.ogg")),
                Make(WorldAudioEvents.AmbientRainInterior, WorldAudioBus.Ambient, 0.20f, 1f, 1f, 0f, 1, 0f, 0f, true, 170,
                    Amb("amb_rain_interior.ogg")),
                Make(WorldAudioEvents.AmbientHotSpring, WorldAudioBus.Ambient, 0.18f, 1f, 1f, 0f, 1, 18f, 18f, true, 175,
                    Amb("amb_hotspring_water.ogg")),
                Make(WorldAudioEvents.AmbientHearthFire, WorldAudioBus.Ambient, 0.22f, 1f, 1f, 0f, 1, 14f, 14f, true, 175,
                    Amb("amb_hearth_fire.wav")),

                // --- Construction / Mining / Doors / Farming (Clean Stylized Game-y Foley) ---
                Make(WorldAudioEvents.BuildHammer, WorldAudioBus.WorldSfx, 0.42f, 0.94f, 1.06f, 0.14f, 3, 24f, 18f, false, 120,
                    Kenney("build_tap_01.ogg"), Kenney("build_tap_02.ogg"), Kenney("build_tap_03.ogg")),
                Make(WorldAudioEvents.BuildSaw, WorldAudioBus.WorldSfx, 0.36f, 0.95f, 1.05f, 0.35f, 2, 22f, 16f, false, 122,
                    Oga("build_saw_short_01.wav"), Oga("build_saw_short_02.wav")),
                Make(WorldAudioEvents.BuildComplete, WorldAudioBus.WorldSfx, 0.50f, 0.95f, 1.04f, 0.10f, 3, 28f, 22f, false, 105,
                    Kenney("build_place_01.ogg"), Kenney("build_place_02.ogg")),
                Make(WorldAudioEvents.ChopWood, WorldAudioBus.WorldSfx, 0.46f, 0.94f, 1.06f, 0.16f, 3, 24f, 18f, false, 120,
                    Kenney("chop_wood_01.ogg"), Kenney("chop_wood_02.ogg"), Kenney("chop_wood_03.ogg")),
                Make(WorldAudioEvents.MineStone, WorldAudioBus.WorldSfx, 0.40f, 0.92f, 1.08f, 0.14f, 3, 24f, 18f, false, 118,
                    Kenney("mine_tap_01.ogg"), Kenney("mine_tap_02.ogg"), Kenney("mine_tap_03.ogg"), Kenney("mine_tap_04.ogg")),
                Make(WorldAudioEvents.DoorOpen, WorldAudioBus.WorldSfx, 0.44f, 0.96f, 1.04f, 0.14f, 3, 22f, 16f, false, 125,
                    Kenney("door_open_01.ogg"), Kenney("door_open_02.ogg")),
                Make(WorldAudioEvents.DoorClose, WorldAudioBus.WorldSfx, 0.40f, 0.85f, 0.92f, 0.14f, 3, 22f, 16f, false, 125,
                    Kenney("door_open_01.ogg"), Kenney("door_open_02.ogg")),
                Make(WorldAudioEvents.CropTill, WorldAudioBus.WorldSfx, 0.38f, 0.94f, 1.06f, 0.16f, 2, 18f, 14f, false, 140,
                    Kenney("farm_till_01.ogg"), Kenney("farm_till_02.ogg")),
                Make(WorldAudioEvents.CropSow, WorldAudioBus.WorldSfx, 0.36f, 0.94f, 1.06f, 0.16f, 2, 18f, 14f, false, 140,
                    Kenney("farm_sow_01.ogg"), Kenney("farm_sow_02.ogg"), Kenney("farm_plant_01.ogg"), Kenney("farm_plant_02.ogg")),
                Make(WorldAudioEvents.CropWater, WorldAudioBus.WorldSfx, 0.34f, 0.95f, 1.05f, 0.18f, 2, 18f, 14f, false, 140,
                    Leohpaz("water_step.wav")),
                Make(WorldAudioEvents.CropHarvest, WorldAudioBus.WorldSfx, 0.40f, 0.95f, 1.05f, 0.16f, 2, 20f, 15f, false, 132,
                    Kenney("farm_harvest_01.ogg"), Kenney("farm_harvest_02.ogg"), Kenney("farm_harvest_03.ogg")),

                // --- Combat & Traps (Unified Leohpaz Pixel RPG Pack) ---
                Make(WorldAudioEvents.CombatMelee, WorldAudioBus.WorldSfx, 0.56f, 0.93f, 1.07f, 0.08f, 4, 28f, 24f, false, 90,
                    Leohpaz("combat_slash.wav"), Leohpaz("combat_hit.wav")),
                Make(WorldAudioEvents.CombatRanged, WorldAudioBus.WorldSfx, 0.52f, 0.94f, 1.06f, 0.09f, 3, 28f, 24f, false, 96,
                    Leohpaz("combat_block.wav"), Kenney("combat_ranged_01.ogg")),
                Make(WorldAudioEvents.CombatArcane, WorldAudioBus.WorldSfx, 0.52f, 0.95f, 1.05f, 0.12f, 3, 28f, 24f, false, 95,
                    Leohpaz("combat_magic.wav")),
                Make(WorldAudioEvents.TrapSpikes, WorldAudioBus.WorldSfx, 0.56f, 0.93f, 1.07f, 0.10f, 3, 26f, 22f, false, 92,
                    Leohpaz("combat_hit.wav"), Kenney("trap_spikes_01.ogg")),
                Make(WorldAudioEvents.TrapKnockback, WorldAudioBus.WorldSfx, 0.58f, 0.92f, 1.06f, 0.11f, 3, 28f, 22f, false, 90,
                    Leohpaz("trap_earth.wav")),
                Make(WorldAudioEvents.TrapSawblade, WorldAudioBus.WorldSfx, 0.50f, 0.95f, 1.05f, 0.16f, 2, 24f, 20f, false, 94,
                    Oga("trap_sawblade_01.ogg")),
                Make(WorldAudioEvents.TrapSlime, WorldAudioBus.WorldSfx, 0.48f, 0.94f, 1.06f, 0.14f, 2, 22f, 18f, false, 98,
                    Leohpaz("trap_slime.wav")),

                // --- Resident Life & Facilities (Unified Leohpaz Pixel Footsteps & Water, Zoom-Attenuated) ---
                Make(WorldAudioEvents.FootstepWood, WorldAudioBus.WorldSfx, 0.22f, 0.93f, 1.07f, 0.18f, 2, 13f, 9f, false, 180,
                    Leohpaz("step_wood.wav")),
                Make(WorldAudioEvents.FootstepStone, WorldAudioBus.WorldSfx, 0.22f, 0.93f, 1.07f, 0.18f, 2, 13f, 9f, false, 180,
                    Leohpaz("step_stone.wav")),
                Make(WorldAudioEvents.FootstepGrass, WorldAudioBus.WorldSfx, 0.20f, 0.93f, 1.07f, 0.18f, 2, 13f, 9f, false, 180,
                    Leohpaz("step_grass.wav")),
                Make(WorldAudioEvents.FootstepSnow, WorldAudioBus.WorldSfx, 0.22f, 0.94f, 1.06f, 0.18f, 2, 13f, 9f, false, 180,
                    Kenney("footstep_snow_01.ogg"), Kenney("footstep_snow_02.ogg")),
                Make(WorldAudioEvents.EatMeal, WorldAudioBus.WorldSfx, 0.34f, 0.95f, 1.05f, 0.24f, 2, 15f, 11f, false, 160,
                    Leohpaz("ui_use_item.wav")),
                Make(WorldAudioEvents.CraftAnvil, WorldAudioBus.WorldSfx, 0.46f, 0.95f, 1.05f, 0.18f, 2, 20f, 14f, false, 125,
                    Leohpaz("combat_block.wav"), Kenney("life_craft_anvil_01.ogg")),
                Make(WorldAudioEvents.ResearchPage, WorldAudioBus.WorldSfx, 0.34f, 0.96f, 1.04f, 0.24f, 2, 15f, 11f, false, 165,
                    Kenney("life_research_01.ogg"), Kenney("life_research_02.ogg")),
                Make(WorldAudioEvents.CoinTrade, WorldAudioBus.WorldSfx, 0.44f, 0.96f, 1.04f, 0.16f, 2, 18f, 14f, false, 130,
                    Leohpaz("coin_trade.wav")),
                Make(WorldAudioEvents.WaterSplash, WorldAudioBus.WorldSfx, 0.30f, 0.94f, 1.06f, 0.22f, 2, 16f, 12f, false, 145,
                    Leohpaz("water_step.wav")),
                Make(WorldAudioEvents.WaterDrip, WorldAudioBus.WorldSfx, 0.24f, 0.90f, 1.12f, 1.50f, 2, 16f, 13f, false, 165,
                    Oga("water_drip_01.ogg"), Oga("water_drip_02.ogg")),

                // --- Unified Leohpaz Pixel UI & Milestone Events ---
                Make(WorldAudioEvents.UiClick, WorldAudioBus.Ui, 0.40f, 0.97f, 1.03f, 0.05f, 2, 0f, 0f, false, 64,
                    Leohpaz("ui_click.wav")),
                Make(WorldAudioEvents.UiConfirm, WorldAudioBus.Ui, 0.44f, 0.98f, 1.02f, 0.06f, 2, 0f, 0f, false, 64,
                    Leohpaz("ui_confirm.wav")),
                Make(WorldAudioEvents.UiCancel, WorldAudioBus.Ui, 0.40f, 0.98f, 1.02f, 0.06f, 2, 0f, 0f, false, 64,
                    Leohpaz("ui_cancel.wav")),
                Make(WorldAudioEvents.UiError, WorldAudioBus.Ui, 0.44f, 0.98f, 1.02f, 0.12f, 2, 0f, 0f, false, 60,
                    Leohpaz("ui_error.wav")),
                Make(WorldAudioEvents.UiPlaceFacility, WorldAudioBus.WorldSfx, 0.44f, 0.95f, 1.05f, 0.08f, 3, 34f, 0f, false, 85,
                    Kenney("build_place_01.ogg"), Kenney("build_place_02.ogg")),
                Make(WorldAudioEvents.EventRaidWarning, WorldAudioBus.EventChime, 0.56f, 0.99f, 1.01f, 2.5f, 1, 0f, 0f, false, 32,
                    Leohpaz("event_raid.wav")),
                Make(WorldAudioEvents.EventTraitAwakened, WorldAudioBus.EventChime, 0.44f, 0.99f, 1.01f, 0.8f, 2, 0f, 0f, false, 40,
                    Leohpaz("event_trait.wav")),
            };

            var asset = AssetDatabase.LoadAssetAtPath<WorldAudioCatalogSO>(CatalogPath);
            if (!asset)
            {
                asset = ScriptableObject.CreateInstance<WorldAudioCatalogSO>();
                AssetDatabase.CreateAsset(asset, CatalogPath);
            }
            using (var so = new SerializedObject(asset))
            {
                var list = so.FindProperty("entries");
                list.arraySize = entries.Count;
                for (int i = 0; i < entries.Count; i++)
                {
                    var src = entries[i];
                    var el = list.GetArrayElementAtIndex(i);
                    el.FindPropertyRelative("id").stringValue = src.id;
                    el.FindPropertyRelative("bus").enumValueIndex = (int)src.bus;
                    el.FindPropertyRelative("volume").floatValue = src.volume;
                    el.FindPropertyRelative("pitchMin").floatValue = src.pitchMin;
                    el.FindPropertyRelative("pitchMax").floatValue = src.pitchMax;
                    el.FindPropertyRelative("cooldownSeconds").floatValue = src.cooldownSeconds;
                    el.FindPropertyRelative("maxConcurrent").intValue = src.maxConcurrent;
                    el.FindPropertyRelative("maxCameraDistanceCells").floatValue = src.maxCameraDistanceCells;
                    el.FindPropertyRelative("maxZoomOrthoSize").floatValue = src.maxZoomOrthoSize;
                    el.FindPropertyRelative("loop").boolValue = src.loop;
                    el.FindPropertyRelative("priority").intValue = src.priority;
                    var clipsProp = el.FindPropertyRelative("clips");
                    clipsProp.arraySize = src.clips.Length;
                    for (int c = 0; c < src.clips.Length; c++)
                        clipsProp.GetArrayElementAtIndex(c).objectReferenceValue = src.clips[c];
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            Debug.Log($"WORLD_AUDIO_CATALOG_BUILD=PASS entries={entries.Count}");
        }

        [MenuItem("DungeonStory/Audio/Bake Construction Saw+Hammer Mix Clips")]
        public static void BakeConstructionMixClips()
        {
            const int sr = 44100;
            var saw1 = ReadMonoResampled(Oga("build_saw_01.ogg"), sr);
            var saw2 = ReadMonoResampled(Oga("build_saw_02.ogg"), sr);
            var tap1 = ReadMonoResampled(Kenney("build_tap_01.ogg"), sr);
            var tap2 = ReadMonoResampled(Kenney("build_tap_02.ogg"), sr);
            var place = ReadMonoResampled(Kenney("build_place_01.ogg"), sr);

            var sawShort1 = TrimAndShape(saw1, sr, 0.05f, 1.15f, 3400f, 0.46f);
            var sawShort2 = TrimAndShape(saw2, sr, 0.02f, 1.22f, 3200f, 0.44f);
            var tap1Norm = TrimAndShape(tap1, sr, 0f, 0.24f, 3800f, 0.52f);
            var tap2Norm = TrimAndShape(tap2, sr, 0f, 0.24f, 3800f, 0.48f);
            var placeNorm = TrimAndShape(place, sr, 0f, 0.28f, 3600f, 0.50f);

            // RimWorld cadence 1 (~2.65s): 스-삭 · 스-삭 ... 톡 · 톡 · 톡
            var mix1 = new float[(int)(2.65f * sr)];
            MixInto(mix1, sawShort2, (int)(0.04f * sr), 0.86f);
            MixInto(mix1, tap1Norm,  (int)(1.52f * sr), 0.86f);
            MixInto(mix1, tap2Norm,  (int)(1.84f * sr), 0.80f);
            MixInto(mix1, tap1Norm,  (int)(2.16f * sr), 0.88f);

            // RimWorld cadence 2 (~5.40s continuous 2-cycle loop): 스-삭 · 스-삭 ... 톡 · 톡 · 톡 ... 스-삭 · 스-삭 ... 톡 · 톡 · 탁
            var mix2 = new float[(int)(5.45f * sr)];
            MixInto(mix2, sawShort2, (int)(0.04f * sr), 0.85f);
            MixInto(mix2, tap1Norm,  (int)(1.52f * sr), 0.84f);
            MixInto(mix2, tap2Norm,  (int)(1.84f * sr), 0.78f);
            MixInto(mix2, tap1Norm,  (int)(2.16f * sr), 0.86f);
            MixInto(mix2, sawShort1, (int)(2.82f * sr), 0.86f);
            MixInto(mix2, tap2Norm,  (int)(4.24f * sr), 0.82f);
            MixInto(mix2, tap1Norm,  (int)(4.56f * sr), 0.84f);
            MixInto(mix2, placeNorm, (int)(4.88f * sr), 0.86f);

            string ogaAbs = Path.GetFullPath(Path.Combine(Application.dataPath, "Audio", "WorldSfx", "OpenGameArt"));
            WriteMonoWav(Path.Combine(ogaAbs, "build_saw_short_01.wav"), sawShort1, sr);
            WriteMonoWav(Path.Combine(ogaAbs, "build_saw_short_02.wav"), sawShort2, sr);
            WriteMonoWav(Path.Combine(ogaAbs, "build_mix_01.wav"), mix1, sr);
            WriteMonoWav(Path.Combine(ogaAbs, "build_mix_02.wav"), mix2, sr);

            string candAbs = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings", "sfx_candidates"));
            Directory.CreateDirectory(candAbs);
            WriteMonoWav(Path.Combine(candAbs, "01_건설_5_톱질_1.2초.wav"), sawShort2, sr);
            WriteMonoWav(Path.Combine(candAbs, "01_건설_6_림월드패턴_1사이클.wav"), mix1, sr);
            WriteMonoWav(Path.Combine(candAbs, "01_건설_7_림월드패턴_연속2사이클.wav"), mix2, sr);

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("CONSTRUCTION_MIX_BAKE=PASS");
            BuildCatalog();
        }

        private static float[] ReadMonoResampled(AudioClip clip, int targetSr)
        {
            if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
            int ch = Math.Max(1, clip.channels);
            var raw = new float[clip.samples * ch];
            clip.GetData(raw, 0);
            var mono = new float[clip.samples];
            for (int i = 0; i < clip.samples; i++)
            {
                float s = 0f;
                for (int c = 0; c < ch; c++) s += raw[i * ch + c];
                mono[i] = s / ch;
            }
            if (clip.frequency == targetSr) return mono;
            double ratio = (double)clip.frequency / targetSr;
            int dstN = Math.Max(1, (int)(mono.Length / ratio));
            var res = new float[dstN];
            for (int i = 0; i < dstN; i++)
            {
                double p = i * ratio;
                int i0 = Math.Min(mono.Length - 1, (int)p);
                int i1 = Math.Min(mono.Length - 1, i0 + 1);
                float f = (float)(p - i0);
                res[i] = mono[i0] * (1f - f) + mono[i1] * f;
            }
            return res;
        }

        private static float[] TrimAndShape(float[] src, int sr, float startSec, float durSec, float lpfHz, float targetPeak)
        {
            int s0 = Math.Min(src.Length - 1, Math.Max(0, (int)(startSec * sr)));
            int len = Math.Min(src.Length - s0, Math.Max(1, (int)(durSec * sr)));
            var buf = new float[len];
            Array.Copy(src, s0, buf, 0, len);
            if (lpfHz > 0f)
            {
                float rc = 1f / (2f * Mathf.PI * lpfHz);
                float dt = 1f / sr;
                float a = dt / (rc + dt);
                float y = buf[0];
                for (int i = 0; i < len; i++) { y += a * (buf[i] - y); buf[i] = y; }
            }
            int fin = Math.Min(len / 4, (int)(0.025f * sr));
            int fout = Math.Min(len / 3, (int)(0.080f * sr));
            for (int i = 0; i < fin; i++) buf[i] *= i / (float)Math.Max(1, fin);
            for (int i = 0; i < fout; i++) buf[len - 1 - i] *= i / (float)Math.Max(1, fout);
            float pk = 0f;
            for (int i = 0; i < len; i++) pk = Math.Max(pk, Math.Abs(buf[i]));
            if (pk > 1e-4f)
            {
                float g = targetPeak / pk;
                for (int i = 0; i < len; i++) buf[i] *= g;
            }
            return buf;
        }

        private static void MixInto(float[] dst, float[] src, int offset, float gain)
        {
            for (int i = 0; i < src.Length; i++)
            {
                int d = offset + i;
                if (d >= 0 && d < dst.Length) dst[d] += src[i] * gain;
            }
        }

        private static void WriteMonoWav(string path, float[] samples, int sr)
        {
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs);
            int dataBytes = samples.Length * 2;
            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataBytes);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            bw.Write(16); bw.Write((short)1); bw.Write((short)1);
            bw.Write(sr); bw.Write(sr * 2); bw.Write((short)2); bw.Write((short)16);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(dataBytes);
            for (int i = 0; i < samples.Length; i++)
                bw.Write((short)Mathf.Clamp(Mathf.RoundToInt(MathF.Tanh(samples[i]) * 32767f), -32767, 32767));
        }

        private static AudioClip Leohpaz(string file) => LoadClip(LeohpazDir + file);
        private static AudioClip Kenney(string file) => LoadClip(KenneyDir + file);
        private static AudioClip Amb(string file) => LoadClip(AmbienceDir + file);
        private static AudioClip Music(string file) => LoadClip(MusicDir + file);
        private static AudioClip Oga(string file) => LoadClip(OgaDir + file);

        private static AudioClip LoadClip(string path)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (!clip) throw new InvalidOperationException("Missing AudioClip at " + path);
            return clip;
        }

        private static WorldAudioEventEntry Make(
            string id, WorldAudioBus bus, float volume, float pitchMin, float pitchMax,
            float cooldown, int maxConcurrent, float maxDist, float maxZoom, bool loop, int priority,
            params AudioClip[] clips) => new()
        {
            id = id, bus = bus, volume = volume, pitchMin = pitchMin, pitchMax = pitchMax,
            cooldownSeconds = cooldown, maxConcurrent = maxConcurrent,
            maxCameraDistanceCells = maxDist, maxZoomOrthoSize = maxZoom,
            loop = loop, priority = priority, clips = clips
        };
    }
}
