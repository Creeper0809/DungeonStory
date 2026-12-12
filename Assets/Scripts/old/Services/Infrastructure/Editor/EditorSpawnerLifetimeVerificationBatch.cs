#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Sirenix.Serialization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

public static class EditorSpawnerLifetimeVerificationBatch
{
    private static string Output => Path.GetDirectoryName(DungeonPersistencePaths.Root);
    public static void RunForBatch()
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
            "Editor spawner verification requires owned isolated batch persistence.");
        Require(!EditorApplication.isPlayingOrWillChangePlaymode && !SceneManager.GetActiveScene().isDirty,
            "Preserve any running or unsaved Editor state.");
        string source = V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest();
        var cases = new JArray(); int errors = 0;
        void Observe(string text, string stack, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors++; }
        Application.logMessageReceived += Observe;
        try
        {
            // This is the fresh owned Editor. Authored scenes are never saved.
            Scene firstScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var provider = (ICharacterSpawnerProvider)typeof(CharacterAiEditorTestDependencies)
                .GetField("CharacterSpawner", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            Check(!provider.TryGetSpawner(out var absent) && absent == null, "empty scene explicitly unavailable");
            CharacterSpawner first = CreateInactive("QA first spawner");
            var legacy = new CharacterSpawnerProvider(new CharacterSceneRuntimeReferences(
                null, null, null, null, first, null, null, null));
            Check(provider.TryGetSpawner(out var found) && ReferenceEquals(first, found), "later inactive component discovered");
            Check(provider.TryGetSpawner(out found) && ReferenceEquals(first, found), "same-scene instance-ID cache resolves live component");
            Check(legacy.TryGetSpawner(out var original) && ReferenceEquals(first, original), "original live lookup control");
            JArray timing = Measure(provider, legacy, first);
            UnityEngine.Object.DestroyImmediate(first.gameObject);
            Check(!provider.TryGetSpawner(out found) && found == null, "destroyed cached ID explicitly unavailable");
            Check(!legacy.TryGetSpawner(out original), "original captured component becomes stale");
            CharacterSpawner replacement = CreateInactive("QA replacement spawner");
            Check(provider.TryGetSpawner(out found) && ReferenceEquals(replacement, found), "same-scene replacement discovered");
            Check(!legacy.TryGetSpawner(out original), "original captured reference does not follow replacement");

            // Additive creation requires the current scene to have a path. Save
            // this generated fixture only to this run's create-only QA directory.
            Directory.CreateDirectory(Output);
            string fixturePath = Path.GetRelativePath(Path.GetDirectoryName(Application.dataPath),
                Path.Combine(Output, "owned-spawner-fixture.unity")).Replace('\\', '/');
            Require(fixturePath.StartsWith("Artifacts/QA/", StringComparison.Ordinal), "Owned fixture must stay within project QA output.");
            Require(!File.Exists(fixturePath), "Owned scene fixture output already exists.");
            Check(EditorSceneManager.SaveScene(firstScene, fixturePath), "owned generated scene saved only to QA output");
            Scene secondScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(secondScene);
            CharacterSpawner second = CreateInactive("QA second-scene spawner");
            Check(provider.TryGetSpawner(out found) && ReferenceEquals(second, found), "active-scene change invalidates cached ID");
            SceneManager.SetActiveScene(firstScene);
            Check(provider.TryGetSpawner(out found) && ReferenceEquals(replacement, found), "switch back selects first-scene component");
            SceneManager.SetActiveScene(secondScene);
            Check(EditorSceneManager.CloseScene(firstScene, true), "owned old scene unloaded without saving");
            Check(provider.TryGetSpawner(out found) && ReferenceEquals(second, found), "provider rebinds after old scene unload");
            UnityEngine.Object.DestroyImmediate(second.gameObject);
            Check(!provider.TryGetSpawner(out found) && found == null, "final empty scene explicitly unavailable");
            Check(provider.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .All(field => field.FieldType == typeof(int) || field.FieldType == typeof(DungeonSceneComponentQuery)),
                "provider retains scene query and integer identities only");
            Check(typeof(CharacterAiEditorTestDependencies).GetField("CharacterRuntimeReferences", BindingFlags.Static | BindingFlags.NonPublic) == null,
                "static multi-component scene bundle removed");
            JObject odin = VerifyOdinPruning();
            Check(errors == 0, "console errors zero");
            Require(V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest() == source, "Source changed during verification.");
            Write("editor-spawner-lifetime.json", new JObject { ["status"] = "PASS_EDITOR_SPAWNER_LIFETIME",
                ["source"] = source, ["cases"] = cases, ["cached_lookup_cpu"] = timing,
                ["odinCachePruning"] = odin,
                ["authoredSceneOrPrefabSaved"] = false, ["domainReloadSettingChanged"] = false,
                ["ownedGeneratedSceneSavedToQaOnly"] = true,
                ["liveSceneObjectsRetainedByProvider"] = false,
                ["heapMemoryImprovementVerified"] = false }.ToString());
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Write("editor-spawner-lifetime-error.txt", error.ToString()); Debug.LogException(error); EditorApplication.Exit(1);
        }
        finally { Application.logMessageReceived -= Observe; }

        void Check(bool condition, string name)
        { Require(condition, name); cases.Add(name); }
    }

    private static JObject VerifyOdinPruning()
    {
        Type cache = typeof(UnitySerializationUtility).GetNestedType("PrefabModificationCache", BindingFlags.Public);
        const BindingFlags fields = BindingFlags.Static | BindingFlags.NonPublic;
        object Read(string name) => cache.GetField(name, fields).GetValue(null);
        var modifications = (Dictionary<object, List<PrefabModification>>)Read("CachedDeserializedModifications");
        var times = (Dictionary<object, int>)Read("CachedDeserializedModificationTimes");
        object sync = Read("Caches_LOCK"), nonUnity = new object(), badKey = new object();
        var live = new GameObject("QA live Odin key");
        var dead = new GameObject("QA destroyed Odin key");
        var liveRows = new List<PrefabModification>();
        var nonUnityRows = new List<PrefabModification>();
        var cases = new JArray();
        void Check(bool value, string name) { Require(value, name); cases.Add(name); }
        try
        {
            UnitySerializationUtility.PrefabModificationCache.CachePrefabModifications(live, liveRows);
            UnitySerializationUtility.PrefabModificationCache.CachePrefabModifications(dead, new List<PrefabModification>());
            lock (sync) { modifications.Add(nonUnity, nonUnityRows); times.Add(nonUnity, -1); }
            UnityEngine.Object.DestroyImmediate(dead);
            Check(!ReferenceEquals(dead, null) && dead == null, "destroyed key retains managed identity but has no native object");
            lock (sync)
            {
                var preserved = times.Where(pair => !(pair.Key is UnityEngine.Object value) || value != null)
                    .Select(pair => (pair.Key, pair.Value, Rows: modifications[pair.Key])).ToArray();
                int before = times.Count, counter = (int)Read("counter");
                int removed = OdinPrefabCacheLifetime.PruneDestroyedEntries();
                Check(removed >= 1 && times.Count == before - removed && modifications.Count == times.Count,
                    "destroyed entries removed from both maps");
                Check(!times.ContainsKey(dead) && !modifications.ContainsKey(dead), "destroyed wrapper is absent from both maps");
                Check(preserved.All(pair => times.TryGetValue(pair.Key, out int value) && value == pair.Value
                    && modifications.TryGetValue(pair.Key, out var rows) && ReferenceEquals(rows, pair.Rows)),
                    "all live and non-Unity entries retain values and list identities");
                Check(ReferenceEquals(modifications[live], liveRows) && ReferenceEquals(modifications[nonUnity], nonUnityRows),
                    "live Unity and non-Unity controls remain");
                Check((int)Read("counter") == counter, "vendor recency counter unchanged");
                Check(OdinPrefabCacheLifetime.PruneDestroyedEntries() == 0, "second prune is idempotent");
                times.Add(badKey, -2); int inconsistentCount = times.Count; bool rejected = false;
                try { OdinPrefabCacheLifetime.PruneDestroyedEntries(); }
                catch (InvalidOperationException error) { rejected = error.Message.Contains("caches disagree"); }
                Check(rejected && times.Count == inconsistentCount && modifications.Count == inconsistentCount - 1
                    && ReferenceEquals(modifications[live], liveRows), "inconsistent paired maps rejected before mutation");
                times.Remove(badKey);
            }
            return new JObject { ["status"] = "PASS_DESTROYED_ODIN_KEY_PRUNING", ["cases"] = cases,
                ["actualPostPlayHeapReductionVerifiedByThisFixture"] = false };
        }
        finally
        {
            lock (sync) { modifications.Remove(nonUnity); times.Remove(nonUnity); times.Remove(badKey); }
            if (dead != null) UnityEngine.Object.DestroyImmediate(dead);
            if (live != null) UnityEngine.Object.DestroyImmediate(live);
            OdinPrefabCacheLifetime.PruneDestroyedEntries();
        }
    }

    private static CharacterSpawner CreateInactive(string name)
    {
        var host = new GameObject(name); host.SetActive(false); return host.AddComponent<CharacterSpawner>();
    }
    private static JArray Measure(ICharacterSpawnerProvider current, ICharacterSpawnerProvider original, CharacterSpawner expected)
    {
        const int calls = 256; var rows = new JArray();
        int Run(ICharacterSpawnerProvider provider)
        {
            int sum = 0;
            for (int i = 0; i < calls; i++)
            {
                Require(provider.TryGetSpawner(out var value) && ReferenceEquals(value, expected), "Cached lookup changed during timing.");
                sum = unchecked(sum + value.GetInstanceID());
            }
            return sum;
        }
        int checksum = Run(original); Require(Run(current) == checksum, "Lookup warmup checksum changed.");
        for (int pair = 0; pair < 8; pair++) for (int turn = 0; turn < 2; turn++)
        {
            bool after = (turn == 0) == ((pair & 1) == 0); int collections = GC.CollectionCount(0);
            long started = Stopwatch.GetTimestamp(); int value = Run(after ? current : original);
            long elapsed = Stopwatch.GetTimestamp() - started; Require(value == checksum, "Lookup timing checksum changed.");
            rows.Add(new JObject { ["pair"] = pair, ["variant"] = after ? "instance-id" : "captured-reference",
                ["calls"] = calls, ["ms"] = elapsed * 1000.0 / Stopwatch.Frequency,
                ["gcCollections"] = GC.CollectionCount(0) - collections,
                ["scope"] = "Same live inactive component; warmed provider lookup and identity checksum, shared Editor, not gameplay FPS." });
        }
        return rows;
    }
    private static void Write(string name, string text)
    {
        Directory.CreateDirectory(Output); using var writer = new StreamWriter(new FileStream(Path.Combine(Output, name), FileMode.CreateNew)); writer.Write(text);
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
