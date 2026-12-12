using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class OperationalPlayerBuildBatch
{
    public static void RunForBatch()
    {
        string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
        if (!Application.isBatchMode || !DungeonPersistencePaths.IsIsolatedVerification
            || string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException("Release build requires the isolated QA launcher.");
        Directory.CreateDirectory(output);
        string player = Path.Combine(output, "Player", "DungeonStory.exe");
        if (Directory.Exists(Path.GetDirectoryName(player)))
            throw new InvalidOperationException("Player build output already exists.");
        string seedPlayer = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BUILD_SEED_PLAYER");
        bool scriptsOnly = !string.IsNullOrWhiteSpace(seedPlayer);
        bool profiling = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BUILD_PROFILING_PLAYER") == "1";
        if (profiling && scriptsOnly)
            throw new InvalidOperationException("Profiling Player requires a full Development build, not a release seed.");
        if (profiling) OperationalPlayerPerformanceCapture.VerifyNativeTickMarkersForBuild();
        bool originalFrameTiming = PlayerSettings.enableFrameTimingStats;
        try
        {
            VerifyPlayerPersistence(output);
            if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x)
                throw new InvalidOperationException("This installed Windows baseline requires the current Mono backend.");
            // Only use this for script changes that preserve serialized layouts and content.
            if (scriptsOnly) seedPlayer = CopySuccessfulPlayer(seedPlayer, Path.GetDirectoryName(player));
            PlayerSettings.enableFrameTimingStats = true;
            BuildReport build = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = new[] { "Assets/Scenes/TitleScene.unity",
                    "Assets/Scenes/StartPreparationScene.unity", "Assets/Scenes/GameplayScene.unity" },
                locationPathName = player, target = BuildTarget.StandaloneWindows64,
                subtarget = (int)StandaloneBuildSubtarget.Player,
                options = BuildOptions.StrictMode | (scriptsOnly ? BuildOptions.BuildScriptsOnly : BuildOptions.None)
                    | (profiling ? BuildOptions.Development : BuildOptions.None)
            });
            var summary = build.summary;
            bool passed = summary.result == BuildResult.Succeeded && summary.totalErrors == 0;
            File.WriteAllText(Path.Combine(output, "player-build.json"), JsonConvert.SerializeObject(new {
                passed, result = summary.result.ToString(), summary.totalErrors, summary.totalWarnings,
                summary.totalSize, seconds = summary.totalTime.TotalSeconds, player,
                development = profiling, debugging = false, backend = "Mono", frameTimingStats = true, scriptsOnly, seedPlayer,
                unity = Application.unityVersion, finalPerformanceAcceptance = false
            }, Formatting.Indented));
            Debug.Log("OPERATIONAL_PLAYER_BUILD=" + (passed ? "PASS" : "FAIL"));
            if (!passed) throw new BuildFailedException("Operational release Player build failed; see player-build.json.");
        }
        finally { PlayerSettings.enableFrameTimingStats = originalFrameTiming; }
    }

    private static string CopySuccessfulPlayer(string seed, string destination)
    {
        seed = Path.GetFullPath(seed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string qaRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath), "Artifacts", "QA"))
            + Path.DirectorySeparatorChar;
        if (!seed.StartsWith(qaRoot, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(Path.Combine(seed, "DungeonStory.exe"))
            || !Directory.Exists(Path.Combine(seed, "DungeonStory_Data")))
            throw new InvalidOperationException("Scripts-only seed must be an existing isolated QA Player.");
        JObject report = JObject.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(seed), "player-build.json")));
        if (report.Value<bool?>("passed") != true || report.Value<int?>("totalErrors") != 0
            || report.Value<bool?>("development") != false || report.Value<bool?>("debugging") != false
            || report.Value<string>("backend") != "Mono" || report.Value<string>("unity") != Application.unityVersion
            || !string.Equals(report.Value<string>("player"), Path.Combine(seed, "DungeonStory.exe"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Scripts-only seed requires a successful matching non-development Mono build report.");
        Directory.CreateDirectory(destination);
        foreach (string directory in Directory.GetDirectories(seed, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, directory.Substring(seed.Length + 1)));
        foreach (string file in Directory.GetFiles(seed, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(destination, file.Substring(seed.Length + 1)));
        return seed;
    }

    private static void VerifyPlayerPersistence(string output)
    {
        string project = Path.GetDirectoryName(Application.dataPath);
        string root = Path.Combine(output, "persistent-data");
        string data = Path.Combine(output, "Player", "DungeonStory_Data");
        if (DungeonPersistencePaths.ValidatePlayerVerificationRoot(root, output, project, data, true) != root)
            throw new InvalidOperationException("Player persistence root mismatch.");
        foreach (var test in new[] {
            new { Root = root, Data = data, Enabled = false },
            new { Root = Application.persistentDataPath, Data = data, Enabled = true },
            new { Root = root, Data = Application.dataPath, Enabled = true } })
        {
            bool rejected = false;
            try { DungeonPersistencePaths.ValidatePlayerVerificationRoot(test.Root, output, project, test.Data, test.Enabled); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException("Player persistence accepted an unsafe configuration.");
        }
        Debug.Log("OPERATIONAL_PLAYER_PERSISTENCE=PASS; valid root; missing entry; user save; non-QA build");
    }
}
