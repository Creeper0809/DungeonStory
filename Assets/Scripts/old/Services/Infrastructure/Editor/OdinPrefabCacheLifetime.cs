#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using Sirenix.Serialization;
using UnityEditor;

// Compatibility boundary for the installed Odin build. Its small strong-key
// cache can retain destroyed components and their entire injected scene scope.
[InitializeOnLoad]
internal static class OdinPrefabCacheLifetime
{
    private const string ReviewedAssemblySha256 = "58cb2d1f03e52099c149d6bd73c2d912bff54c84cdcbe70876da41feebbbe746";
    private const BindingFlags Fields = BindingFlags.Static | BindingFlags.NonPublic;
    private static bool compatibilityVerified;

    static OdinPrefabCacheLifetime() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode) PruneDestroyedEntries();
    }

    internal static int PruneDestroyedEntries()
    {
        Type cache = typeof(UnitySerializationUtility).GetNestedType("PrefabModificationCache", BindingFlags.Public)
            ?? throw new InvalidOperationException("Odin prefab cache type changed; review the Editor lifetime adapter.");
        if (!compatibilityVerified)
        {
            using var stream = File.OpenRead(typeof(UnitySerializationUtility).Assembly.Location);
            using var hash = SHA256.Create();
            string actual = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            if (actual != ReviewedAssemblySha256)
                throw new InvalidOperationException("Odin build changed; review prefab cache lifetime compatibility before pruning.");
            compatibilityVerified = true;
        }
        object Read(string name) => cache.GetField(name, Fields)?.GetValue(null)
            ?? throw new InvalidOperationException("Odin prefab cache field changed: " + name);
        var modifications = Read("CachedDeserializedModifications") as Dictionary<object, List<PrefabModification>>
            ?? throw new InvalidOperationException("Odin prefab modification cache shape changed.");
        var times = Read("CachedDeserializedModificationTimes") as Dictionary<object, int>
            ?? throw new InvalidOperationException("Odin prefab modification time cache shape changed.");
        object sync = Read("Caches_LOCK");
        lock (sync)
        {
            // Validate both key sets before any removal. The vendor uses this
            // same lock and reference comparer for its paired dictionaries.
            if (modifications.Count != times.Count)
                throw new InvalidOperationException("Odin prefab caches disagree; no entries were pruned.");
            var expired = new List<object>();
            foreach (object key in times.Keys)
            {
                if (!modifications.ContainsKey(key))
                    throw new InvalidOperationException("Odin prefab cache keys disagree; no entries were pruned.");
                if (key is UnityEngine.Object unityObject && unityObject == null) expired.Add(key);
            }
            foreach (object key in expired)
            {
                modifications.Remove(key);
                times.Remove(key);
            }
            return expired.Count;
        }
    }
}
#endif
