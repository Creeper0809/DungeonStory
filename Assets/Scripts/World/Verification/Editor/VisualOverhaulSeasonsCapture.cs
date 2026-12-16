using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Calendar;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    [InitializeOnLoad]
    public static class VisualOverhaulSeasonsCapture
    {
        private const string ActiveKey = "DungeonStory.VisualOverhaulSeasons";
        private const double StepSeconds = 0.05;
        private const int GifFrames = 70; // 3.5s @ 20fps per animated showcase
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        private sealed class Condition
        {
            internal readonly string Key, SeasonId, SeasonName;
            internal readonly double Temperature, DaylightHours, StartHour;
            internal readonly bool HasPrecip;
            internal readonly WeatherKind ExpectedWeather;
            internal readonly float Intensity;
            internal readonly int WarmupTicks;
            internal readonly bool RecordGif;
            internal Condition(string key, string seasonId, string seasonName, double temp, double daylightHours, double startHour,
                bool hasPrecip, WeatherKind expectedWeather, float intensity, int warmupTicks, bool recordGif)
            {
                Key = key; SeasonId = seasonId; SeasonName = seasonName; Temperature = temp; DaylightHours = daylightHours; StartHour = startHour;
                HasPrecip = hasPrecip; ExpectedWeather = expectedWeather; Intensity = intensity; WarmupTicks = warmupTicks; RecordGif = recordGif;
            }
        }

        private static readonly Condition[] Conditions =
        {
            new("season_01_spring", "spring", "봄",   18, 14, 12, false, WeatherKind.Clear, 0f,    24, true),
            new("season_02_summer", "summer", "여름", 28, 16, 12, false, WeatherKind.Clear, 0f,    24, false),
            new("season_03_autumn", "autumn", "가을", 14, 12, 13, false, WeatherKind.Clear, 0f,    24, true),
            new("season_04_winter", "winter", "겨울", -4, 10, 12, false, WeatherKind.Clear, 0f,    24, false),
            new("weather_05_rain",  "summer", "여름", 16, 14, 12, true,  WeatherKind.Rain,  0.90f, 50, true),
            new("weather_06_snow",  "winter", "겨울", -6, 10, 12, true,  WeatherKind.Snow,  0.92f, 50, true),
        };

        private static GridWorldBehaviour host;
        private static GridWorld world;
        private static GridWorldSaveData baseSave;
        private static string outputDir, failure;
        private static int condIndex, subStage, ticks, gifFrame, lastUnityFrame;
        private static RenderTexture fullRt, gifRt;
        private static Texture2D fullTex, gifTex;

        static VisualOverhaulSeasonsCapture()
        {
            EditorApplication.update += Update;
            Application.logMessageReceived += (message, stack, type) =>
            {
                if (SessionState.GetBool(ActiveKey, false) &&
                    (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                {
                    if (stack != null && stack.Contains("UnityEditor.Search.SearchInit")) return;
                    failure = message + "\n" + stack;
                }
            };
        }

        [MenuItem("DungeonStory/Verification/Capture Seasons & Weather (Spring-Winter-Rain-Snow)")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(GridSandboxVerification.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetFloat(ActiveKey + ".start", (float)EditorApplication.timeSinceStartup);
            host = null;
            world = null;
            baseSave = null;
            condIndex = 0;
            subStage = 0;
            ticks = 0;
            gifFrame = 0;
            failure = null;
            EditorApplication.isPlaying = true;
        }

        private static void Update()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            try
            {
                Require(failure == null, failure);
                Require(EditorApplication.timeSinceStartup - SessionState.GetFloat(ActiveKey + ".start", 0) < 360,
                    "Seasons & weather capture timed out.");
                if (!EditorApplication.isPlaying || Time.frameCount == lastUnityFrame) return;
                lastUnityFrame = Time.frameCount;

                if (host == null)
                {
                    host = UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>();
                    if (host == null || host.World == null) { host = null; return; }
                    outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts", "QA", "Runs", "2026-12", "visual-overhaul-seasons"));
                    Directory.CreateDirectory(outputDir);
                    fullRt = CreateTarget(3456, 1280);
                    fullTex = new Texture2D(3456, 1280, TextureFormat.RGB24, false);
                    gifRt = CreateTarget(1408, 832);
                    gifTex = new Texture2D(1408, 832, TextureFormat.RGB24, false);

                    // Build the exact organic ant-farm stronghold once, then clone its clean save for each condition!
                    world = VisualOverhaulAntFarmCapture.BuildBaseWorldForSeasons(host);
                    baseSave = GridWorldPersistence.CaptureForSceneReload(world);
                    condIndex = 0;
                    subStage = 0;
                    return;
                }

                if (condIndex >= Conditions.Length)
                {
                    Finish(null);
                    return;
                }

                var cond = Conditions[condIndex];
                if (subStage == 0)
                {
                    ApplyCondition(cond);
                    ticks = 0;
                    gifFrame = 0;
                    subStage = 1;
                    return;
                }

                if (subStage == 1)
                {
                    // For rain, warm up ~18s of simulated rain so outdoor characters soak completely (soakingSeconds.y = 12s)!
                    int subSteps = cond.ExpectedWeather == WeatherKind.Rain && ticks < cond.WarmupTicks - 20 ? 12 : 1;
                    for (int s = 0; s < subSteps; s++)
                        world.Tick(StepSeconds, new EnvironmentStepInputs((float)cond.Temperature, 70));
                    ticks++;
                    if (ticks >= cond.WarmupTicks)
                    {
                        Debug.Log($"SEASON_DIAG key={cond.Key} season={world.Calendar.SeasonId} weather={world.Weather.Kind} intensity={world.Weather.Intensity:F2} temp={world.Calendar.OutdoorTemperature:F1}");
                        // 1x native 64px/cell full exterior + castle panorama (3456x1280 = 54x20 cells, y=13..33!)
                        RenderToTarget(fullRt, fullTex, Path.Combine(outputDir, cond.Key + ".png"),
                            3456, 1280, centerX: 27.0f, centerY: 23.0f, pixelScale: 1f);
                        if (cond.RecordGif)
                        {
                            string dir = Path.Combine(outputDir, "frames_" + cond.Key);
                            if (Directory.Exists(dir)) Directory.Delete(dir, true);
                            Directory.CreateDirectory(dir);
                            gifFrame = 0;
                            subStage = 2;
                        }
                        else
                        {
                            condIndex++;
                            subStage = 0;
                        }
                    }
                    return;
                }

                if (subStage == 2)
                {
                    world.Tick(StepSeconds, new EnvironmentStepInputs((float)cond.Temperature, 70));
                    string dir = Path.Combine(outputDir, "frames_" + cond.Key);
                    // 1x native 64px/cell closeup of 3F Terrace + Clinic Roof + East Oak Tree + Sky (1408x832 = 22x13 cells)
                    RenderToTarget(gifRt, gifTex, Path.Combine(dir, $"{gifFrame:D4}.png"),
                        1408, 832, centerX: 42.5f, centerY: 23.0f, pixelScale: 1f);
                    gifFrame++;
                    if (gifFrame >= GifFrames)
                    {
                        Debug.Log($"SEASON_GIF_FRAMES=PASS key={cond.Key} frames={gifFrame}");
                        condIndex++;
                        subStage = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                Finish(ex.ToString());
            }
        }

        private static void ApplyCondition(Condition cond)
        {
            // Deep-clone base save via JSON so every condition starts cleanly from identical state
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(baseSave));
            save.calendar = new CalendarCheckpoint
            {
                enabled = true,
                elapsedSeconds = 0,
                secondsPerDay = 600,
                startHour = cond.StartHour,
                dailyTemperatureSwing = 2,
                nightLight = 18,
                dayLight = 94,
                seasons = new[]
                {
                    new SavedCalendarSeason
                    {
                        id = cond.SeasonId,
                        name = cond.SeasonName,
                        days = 30,
                        temperature = cond.Temperature,
                        daylightHours = cond.DaylightHours
                    }
                }
            };

            if (cond.HasPrecip)
            {
                var def = new WeatherDefinition(
                    seed: 42,
                    clearWeather: new WeatherEventDefinition("weather:clear", "맑음", WeatherKind.Clear),
                    choices: new[]
                    {
                        new WeatherWeightedChoice(
                            new WeatherEventDefinition("weather:rain", "비", WeatherKind.Rain, lightMultiplier: 0.68f, temperatureOffset: -2f, fogOpacity: 0.14f, fogColor: new Color32(165, 185, 205, 255), windMultiplier: 1.25f),
                            new WeatherEventDefinition("weather:snow", "눈", WeatherKind.Snow, lightMultiplier: 0.78f, temperatureOffset: -4f, fogOpacity: 0.18f, fogColor: new Color32(215, 228, 240, 255), windMultiplier: 1.15f),
                            1.0)
                    },
                    cycleMinutes: 1440,
                    minimumPrecipitationMinutes: 1400,
                    maximumPrecipitationMinutes: 1400,
                    transitionMinutes: 10,
                    precipitationProbability: 1.0f,
                    minimumIntensity: cond.Intensity,
                    maximumIntensity: cond.Intensity,
                    snowTemperature: 0f);
                save.weather = SavedWeatherProfile.Capture(def);

                // Use the real Surface precipitation.asset rates (0.05 rain, 0.08 natural outdoor drainage) so yards stay naturally drained!
                save.naturalEnvironment.hasPrecipitation = true;
                save.naturalEnvironment.precipitationFluid = "water";
                save.naturalEnvironment.rainUnitsPerSecond = 0.05;
                save.naturalEnvironment.snowUnitsPerSecond = 0.05;
                save.naturalEnvironment.naturalDrainageUnitsPerSecond = 0.08;
                save.naturalEnvironment.meltTemperature = 0f;
                save.naturalEnvironment.meltUnitsPerSecond = 0.1;
                save.naturalEnvironment.snowThicknessRatio = 4.5f;
                if (cond.ExpectedWeather == WeatherKind.Snow)
                {
                    // Fluffy ~22-28px thick natural snow drifts with wavy hanging eaves on roofs, terrace & meadows!
                    var cells = new List<string>();
                    for (int x = 0; x < 68; x++)
                    {
                        int ox = x - 14;
                        int y = ox < 8 || ox >= 44 ? 17 : (ox < 10 ? 25 : (ox < 11 ? 29 : (ox < 25 ? 33 : (ox < 26 ? 29 : (ox < 38 ? 30 : 26)))));
                        cells.Add($"{{\"x\":{x},\"y\":{y},\"snow\":14.5,\"rain\":0,\"melt\":0,\"ice\":0,\"icePollution\":0,\"rainPollution\":0}}");
                    }
                    save.naturalEnvironment.precipitation = "{\"version\":2,\"width\":68,\"height\":36,\"overflow\":0,\"cells\":[" + string.Join(",", cells) + "]}";
                }
                else
                {
                    save.naturalEnvironment.precipitation = "{\"version\":2,\"width\":68,\"height\":36,\"overflow\":0,\"cells\":[]}";
                }
            }
            else
            {
                save.weather = new SavedWeatherProfile { enabled = false };
                if (cond.SeasonId == "winter")
                {
                    // Light crisp settled snow on clear winter ground/roofs via real precipitation simulation, then clear sky
                    save.naturalEnvironment.hasPrecipitation = true;
                    save.naturalEnvironment.precipitationFluid = "water";
                    save.naturalEnvironment.rainUnitsPerSecond = 0.05;
                    save.naturalEnvironment.snowUnitsPerSecond = 0.05;
                    save.naturalEnvironment.naturalDrainageUnitsPerSecond = 0.08;
                    save.naturalEnvironment.meltTemperature = 0f;
                    save.naturalEnvironment.meltUnitsPerSecond = 0.1;
                    save.naturalEnvironment.snowThicknessRatio = 4.5f;
                    // Pre-seed a light crisp winter snow blanket (~8 units = ~10% cell thickness) on exposed sky roofs & ground!
                    var cells = new List<string>();
                    for (int x = 0; x < 68; x++)
                    {
                        int ox = x - 14;
                        int y = ox < 8 || ox >= 44 ? 17 : (ox < 10 ? 25 : (ox < 11 ? 29 : (ox < 25 ? 33 : (ox < 26 ? 29 : (ox < 38 ? 30 : 26)))));
                        cells.Add($"{{\"x\":{x},\"y\":{y},\"snow\":6.5,\"rain\":0,\"melt\":0,\"ice\":0,\"icePollution\":0,\"rainPollution\":0}}");
                    }
                    save.naturalEnvironment.precipitation = "{\"version\":2,\"width\":68,\"height\":36,\"overflow\":0,\"cells\":[" + string.Join(",", cells) + "]}";
                }
                else
                {
                    save.naturalEnvironment.hasPrecipitation = false;
                    save.naturalEnvironment.precipitationFluid = null;
                    save.naturalEnvironment.rainUnitsPerSecond = 0;
                    save.naturalEnvironment.snowUnitsPerSecond = 0;
                    save.naturalEnvironment.meltTemperature = 0;
                    save.naturalEnvironment.meltUnitsPerSecond = 0;
                    save.naturalEnvironment.naturalDrainageUnitsPerSecond = 0;
                    save.naturalEnvironment.snowThicknessRatio = 0;
                    save.naturalEnvironment.precipitation = null;
                    save.naturalEnvironment.surfaceFreezingVersion = 0;
                    save.naturalEnvironment.freezingEnabled = false;
                    save.naturalEnvironment.freezeTemperature = 0;
                    save.naturalEnvironment.freezeUnitsPerSecond = 0;
                    save.naturalEnvironment.maximumSurfaceIceUnits = 0;
                }
            }

            Require(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var err),
                $"Restore {cond.Key}: {err}");
            world = restored;
            host.ReplaceWorld(world, host.Coordinates);
            host.SetSimulationSpeed(0);
            // Position camera to the full panorama BEFORE weather warmup so snow/rain spawns across the entire sky!
            PositionCamera(3456, 1280, centerX: 27.0f, centerY: 23.0f, pixelScale: 1f);
        }

        private static void PositionCamera(int w, int h, float centerX, float centerY, float pixelScale)
        {
            var cam = host.WorldCamera;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.aspect = (float)w / h;
            float cellH = host.Coordinates.CellToWorld.MultiplyVector(Vector3.up).magnitude;
            const float ppu = 64f;
            float step = cellH / (ppu * pixelScale);
            float snappedX = Mathf.Round(centerX / step) * step;
            float snappedY = Mathf.Round(centerY / step) * step;
            var center = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(snappedX, snappedY, 0f));
            cam.transform.position = center - host.Coordinates.Normal * 10f;
            cam.orthographicSize = (h * cellH) / (2f * ppu * pixelScale);
        }

        private static RenderTexture CreateTarget(int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Point };
            Require(rt.Create(), $"Failed to create RT {w}x{h}");
            return rt;
        }

        private static void RenderToTarget(RenderTexture rt, Texture2D tex, string filePath, int w, int h, float centerX, float centerY, float pixelScale)
        {
            PositionCamera(w, h, centerX, centerY, pixelScale);
            var cam = host.WorldCamera;

            RenderPipeline.SubmitRenderRequest(cam, new RenderPipeline.StandardRequest { destination = rt });
            var prev = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tex.Apply();
                File.WriteAllBytes(filePath, tex.EncodeToPNG());
            }
            finally { RenderTexture.active = prev; }
        }

        private static void Finish(string err)
        {
            SessionState.SetBool(ActiveKey, false);
            if (fullRt != null) { fullRt.Release(); UnityEngine.Object.DestroyImmediate(fullRt); fullRt = null; }
            if (gifRt != null) { gifRt.Release(); UnityEngine.Object.DestroyImmediate(gifRt); gifRt = null; }
            if (fullTex != null) { UnityEngine.Object.DestroyImmediate(fullTex); fullTex = null; }
            if (gifTex != null) { UnityEngine.Object.DestroyImmediate(gifTex); gifTex = null; }
            if (err == null) Debug.Log("SEASONS_CAPTURE=PASS");
            else Debug.LogError("SEASONS_CAPTURE=FAIL " + err);
            EditorApplication.Exit(err == null ? 0 : 1);
        }

        private static void Require(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException(msg);
        }
    }
}
