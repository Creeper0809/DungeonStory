#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;
using UnityEngine.SceneManagement;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

// Fixed diagnostic dependency only. UPM owns manifest/lock changes and resolution.
// The isolated owned Editor stays alive across asynchronous resolution/reloads.
[InitializeOnLoad]
public static class MemoryAnalysisPackageInstallBatch
{
    private const string Key = "DungeonStory.MemoryAnalysisPackageInstall.";
    private const string PackageId = "com.unity.memoryprofiler";
    private const string Version = "1.2.0";
    private static AddAndRemoveRequest request;
    private static bool finishing;
    private static string Output => Path.GetDirectoryName(DungeonPersistencePaths.Root);
    static MemoryAnalysisPackageInstallBatch()
    {
        EditorApplication.update += Poll;
        Application.logMessageReceived += Observe;
    }

    public static void RequestForBatch()
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
            "Memory analysis package installation requires owned isolated batch persistence.");
        Require(!EditorApplication.isPlayingOrWillChangePlaymode && !SceneManager.GetActiveScene().isDirty,
            "Preserve any running or unsaved Editor state.");
        Require(!SessionState.GetBool(Key + "pending", false), "Another package installation is pending.");
        Require(!File.Exists(Path.Combine(Output, "memory-package-install.json")), "Install output is create-only.");
        Write("packages-before.json", Registered().ToString());
        Write("manifest-before.json", File.ReadAllText("Packages/manifest.json"));
        Write("lock-before.json", File.ReadAllText("Packages/packages-lock.json"));
        SessionState.SetString(Key + "sourceBefore", V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest());
        SessionState.SetString(Key + "started", EditorApplication.timeSinceStartup.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        SessionState.SetString(Key + "errors", "");
        SessionState.SetBool(Key + "failed", false);
        SessionState.SetBool(Key + "pending", true);
        Environment.SetEnvironmentVariable("DUNGEONSTORY_LIVE_NARRATIVE_CAPTURE", "1");
        // No manual manifest write, removal, unpinned upgrade or UI operation.
        request = Client.AddAndRemove(new[] { PackageId + "@" + Version }, Array.Empty<string>());
    }

    private static void Poll()
    {
        if (!SessionState.GetBool(Key + "pending", false) || finishing) return;
        try
        {
            Require(EditorApplication.timeSinceStartup - double.Parse(SessionState.GetString(Key + "started", "0"),
                System.Globalization.CultureInfo.InvariantCulture) < 300, "Memory analysis UPM request exceeded its300-second window.");
            Require(!SessionState.GetBool(Key + "failed", false), "Console error during memory analysis package install.");
            if (request != null)
            {
                if (!request.IsCompleted) return;
                Require(request.Status == StatusCode.Success, "Memory Profiler UPM installation failed: " + request.Error?.message);
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            PackageInfo installed = PackageInfo.GetAllRegisteredPackages().SingleOrDefault(value => value.name == PackageId);
            if (installed == null) return; // Reload can replace the request; registered resolution remains authoritative.
            Require(installed.version == Version, "UPM resolved an unexpected Memory Profiler version: " + installed.version);
            Assembly assembly = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(value => value.GetName().Name == "Unity.MemoryProfiler.Editor");
            if (assembly == null) return; // Wait for the newly installed Editor assembly to finish importing/loading.
            Type reader = assembly.GetType("Unity.MemoryProfiler.Editor.Format.QueriedSnapshot.FileReader", true);
            Type snapshot = assembly.GetType("Unity.MemoryProfiler.Editor.CachedSnapshot", true);
            Require(reader.GetMethod("Open", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null
                && snapshot.GetMethod("PostProcess", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null,
                "Installed package does not provide the researched reader/crawler path.");
            Write("packages-after.json", Registered().ToString());
            Write("manifest-after.json", File.ReadAllText("Packages/manifest.json"));
            Write("lock-after.json", File.ReadAllText("Packages/packages-lock.json"));
            Finish(true, installed.resolvedPath, assembly.Location);
        }
        catch (Exception error)
        {
            AddError(error.ToString());
            Debug.LogException(error);
            Finish(false, null, null);
        }
    }

    private static JArray Registered() => new(PackageInfo.GetAllRegisteredPackages()
        .OrderBy(value => value.name, StringComparer.Ordinal).Select(value => new JObject {
            ["name"] = value.name, ["version"] = value.version, ["source"] = value.source.ToString(),
            ["resolvedPath"] = value.resolvedPath }));
    private static void Observe(string text, string stack, LogType type)
    {
        if (SessionState.GetBool(Key + "pending", false)
            && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)) AddError(text + "\n" + stack);
    }
    private static void AddError(string text)
    {
        SessionState.SetBool(Key + "failed", true);
        string errors = SessionState.GetString(Key + "errors", "");
        if (errors.Length < 65536) SessionState.SetString(Key + "errors", errors + "\n" + text);
    }
    private static void Finish(bool succeeded, string resolvedPath, string assemblyPath)
    {
        if (finishing) return;
        finishing = true;
        Write("memory-package-install-errors.txt", SessionState.GetString(Key + "errors", ""));
        Write("memory-package-install.json", new JObject { ["completed"] = succeeded,
            ["packageId"] = PackageId, ["version"] = Version, ["resolvedPath"] = resolvedPath,
            ["assemblyPath"] = assemblyPath, ["assemblyLoaded"] = succeeded,
            ["sourceBefore"] = SessionState.GetString(Key + "sourceBefore", ""),
            ["sourceAfter"] = V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest(),
            ["manifestChangedOnlyByUpmClient"] = true, ["headless"] = true, ["modelDeferred"] = true,
            ["heapSnapshotLoaded"] = false, ["heapObjectAndRootAnalysisComplete"] = false }.ToString());
        SessionState.SetBool(Key + "pending", false);
        EditorApplication.Exit(succeeded ? 0 : 1);
    }
    private static void Write(string name, string text)
    {
        Directory.CreateDirectory(Output);
        using var writer = new StreamWriter(new FileStream(Path.Combine(Output, name), FileMode.CreateNew)); writer.Write(text);
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
