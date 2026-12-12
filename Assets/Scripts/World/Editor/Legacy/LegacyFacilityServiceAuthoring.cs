using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyFacilityServiceAuthoring
    {
        private const string DiningPath = "Assets/Settings/World/FacilityDining.asset";

        internal static FacilityDiningSO RequireOrCreateDining()
        {
            RequireIdle();
            var existing = AssetDatabase.LoadMainAssetAtPath(DiningPath);
            if (existing)
            {
                if (existing is not FacilityDiningSO dining)
                    throw new InvalidOperationException("Conflicting shared dining feature at " + DiningPath);
                RequireClean(dining);
                return dining;
            }
            if (!AssetDatabase.IsValidFolder("Assets/Settings/World") || File.Exists(DiningPath) || File.Exists(DiningPath + ".meta"))
                throw new InvalidOperationException("Cannot create shared dining feature at " + DiningPath);
            var created = ScriptableObject.CreateInstance<FacilityDiningSO>();
            created.name = "FacilityDining";
            try
            {
                AssetDatabase.CreateAsset(created, DiningPath);
                AssetDatabase.SaveAssetIfDirty(created);
                return created;
            }
            catch
            {
                if (!EditorUtility.IsPersistent(created)) Object.DestroyImmediate(created);
                throw;
            }
        }

        // Callers pass the published catalogs explicitly; unrelated drafts are never discovered.
        public static string[] Apply(params WorldContentCatalogSO[] catalogs)
        {
            RequireIdle();
            if (catalogs == null || catalogs.Length == 0)
                throw new ArgumentException("Pass the registered world catalogs to migrate.", nameof(catalogs));
            if (!AssetDatabase.IsValidFolder("Assets/Settings/World"))
                throw new InvalidOperationException("Missing world content folder.");

            var existing = AssetDatabase.LoadMainAssetAtPath(DiningPath);
            var dining = existing as FacilityDiningSO;
            if (existing && !dining || !existing && (File.Exists(DiningPath) || File.Exists(DiningPath + ".meta")))
                throw new InvalidOperationException("Conflicting shared dining feature at " + DiningPath);
            if (dining) RequireClean(dining);
            var temporary = new List<Object>();
            var keys = new Dictionary<FacilityInteractionSO, string>();
            var additions = new HashSet<FacilityBlueprintSO>();
            var inspected = new HashSet<Object>();
            var seenCatalogs = new HashSet<WorldContentCatalogSO>();
            try
            {
                if (!dining)
                {
                    dining = ScriptableObject.CreateInstance<FacilityDiningSO>();
                    dining.name = "FacilityDining";
                    temporary.Add(dining);
                }
                // Preparation changes only transient copies. Every catalog must compile before a write.
                foreach (var catalog in catalogs)
                {
                    RequireClean(catalog);
                    if (!seenCatalogs.Add(catalog)) throw new ArgumentException("Repeated migration catalog: " + catalog.name);
                    RequireReferences(catalog, inspected);
                    using var source = new SerializedObject(catalog);
                    var entries = Field(source, "facilities");
                    if (entries.arraySize == 0) throw new InvalidOperationException("No registered facilities in " + catalog.name);
                    var candidate = Copy(catalog, temporary);
                    var replacements = new Dictionary<ScriptableObject, ScriptableObject> { [catalog] = candidate };
                    using var candidateData = new SerializedObject(candidate);
                    var candidateEntries = Field(candidateData, "facilities");
                    var seen = new HashSet<FacilityBlueprintSO>();
                    for (int i = 0; i < entries.arraySize; i++)
                    {
                        var blueprint = entries.GetArrayElementAtIndex(i).objectReferenceValue as FacilityBlueprintSO;
                        RequireClean(blueprint);
                        if (!seen.Add(blueprint)) throw new InvalidOperationException("Repeated facility in " + catalog.name + ": " + blueprint.name);
                        var copy = Copy(blueprint, temporary);
                        replacements[blueprint] = copy;
                        using var data = new SerializedObject(copy);
                        var features = Field(data, "features");
                        bool legacyDining = WasDining(features);
                        bool hasDining = false;
                        for (int feature = 0; feature < features.arraySize; feature++)
                        {
                            var reference = features.GetArrayElementAtIndex(feature);
                            if (reference.objectReferenceValue is FacilityDiningSO) hasDining = true;
                            if (reference.objectReferenceValue is not FacilityInteractionSO interaction) continue;
                            using var original = new SerializedObject(interaction);
                            string key = Field(original, "interactionKey").stringValue;
                            if (!string.IsNullOrEmpty(key)) continue;
                            string path = AssetDatabase.GetAssetPath(interaction);
                            string serialized = File.ReadAllText(path);
                            if (!serialized.StartsWith("%YAML", StringComparison.Ordinal))
                                throw new InvalidOperationException("Facility key migration requires text-serialized assets: " + path);
                            if (serialized.Contains("\n  interactionKey:", StringComparison.Ordinal))
                                throw new InvalidOperationException("An explicitly authored interaction key is empty: " + path);
                            var kind = (FacilityInteractionKind)Field(original, "kind").intValue;
                            if (!Enum.IsDefined(typeof(FacilityInteractionKind), kind))
                                throw new InvalidOperationException("Invalid legacy interaction kind on " + interaction.name);
                            key = kind.ToString();
                            keys[interaction] = key;
                            var interactionCopy = Copy(interaction, temporary);
                            replacements[interaction] = interactionCopy;
                            using var edit = new SerializedObject(interactionCopy);
                            Field(edit, "interactionKey").stringValue = key;
                            edit.ApplyModifiedPropertiesWithoutUndo();
                            reference.objectReferenceValue = interactionCopy;
                        }
                        if (legacyDining && !hasDining)
                        {
                            Append(features, dining);
                            additions.Add(blueprint);
                        }
                        data.ApplyModifiedPropertiesWithoutUndo();
                        candidateEntries.GetArrayElementAtIndex(i).objectReferenceValue = copy;
                    }
                    candidateData.ApplyModifiedPropertiesWithoutUndo();
                    PreserveCandidateRelations(catalog, replacements, temporary, inspected);
                    Preflight(catalog, candidate, inspected);
                }

                var changed = new SortedSet<string>(StringComparer.Ordinal);
                if (additions.Count > 0 && !existing)
                {
                    AssetDatabase.CreateAsset(dining, DiningPath);
                    AssetDatabase.SaveAssetIfDirty(dining);
                    temporary.Remove(dining);
                    changed.Add(DiningPath);
                }
                foreach (var entry in keys)
                    Save(entry.Key, data => Field(data, "interactionKey").stringValue = entry.Value, changed);
                foreach (var blueprint in additions)
                    Save(blueprint, data => Append(Field(data, "features"), dining), changed);
                var result = new string[changed.Count];
                changed.CopyTo(result);
                return result;
            }
            finally
            {
                for (int i = temporary.Count - 1; i >= 0; i--)
                    if (temporary[i] && !EditorUtility.IsPersistent(temporary[i])) Object.DestroyImmediate(temporary[i]);
            }
        }

        private static void Preflight(WorldContentCatalogSO original, WorldContentCatalogSO candidate, HashSet<Object> inspected)
        {
            string catalogPath = AssetDatabase.GetAssetPath(original);
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:GridDefinitionSO"))
                paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            var profiles = new HashSet<LocalTerrainProfileSO>();
            bool found = false;
            foreach (string path in paths)
            {
                var grid = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>(path);
                if (!grid) throw new InvalidOperationException("Cannot read grid definition during facility migration: " + path);
                using var data = new SerializedObject(grid);
                if (Field(data, "content").objectReferenceValue != original) continue;
                found = true;
                try
                {
                    RequireClean(grid);
                    var field = Field(data, "terrainGeneration");
                    var generation = field.objectReferenceValue as LocalTerrainProfileSO;
                    if (!generation && field.objectReferenceInstanceIDValue != 0)
                        throw new InvalidOperationException("Missing referenced terrain generation profile.");
                    if (generation) RequireReferences(generation, inspected);
                    if (!profiles.Add(generation)) continue;
                    new LocalWorldFactory(candidate, generation, Array.Empty<BuilderProfileSO>(),
                        Array.Empty<LocalCellRegion>(), Array.Empty<LocalOutdoorGas>(), grid.name)
                        .Create(1, 3, new CellData(TerrainKind.Ground, CellArea.Interior), null, out _);
                }
                catch (Exception error)
                {
                    throw new InvalidOperationException("Facility migration preflight failed for catalog " + catalogPath
                        + " using grid " + path + ": " + error.Message, error);
                }
            }
            if (found) return;
            try { candidate.CreateWorld(1, 3, new CellData(TerrainKind.Ground, CellArea.Interior)); }
            catch (Exception error)
            {
                throw new InvalidOperationException("Facility migration preflight failed for standalone catalog "
                    + catalogPath + ": " + error.Message, error);
            }
        }

        // Typed authoring relations compare actual SO references. When a blueprint is copied,
        // copy its referring definitions too and rewire only the transient candidate graph.
        private static void PreserveCandidateRelations(ScriptableObject root,
            Dictionary<ScriptableObject, ScriptableObject> replacements, List<Object> temporary, HashSet<Object> inspected)
        {
            var parents = new Dictionary<ScriptableObject, HashSet<ScriptableObject>>();
            var visited = new HashSet<ScriptableObject>();
            var scan = new Queue<ScriptableObject>(); scan.Enqueue(root);
            while (scan.Count > 0)
            {
                var parent = scan.Dequeue();
                if (!visited.Add(parent)) continue;
                using var data = new SerializedObject(parent);
                var property = data.GetIterator();
                while (property.Next(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue is ScriptableObject child)
                    {
                        if (!parents.TryGetValue(child, out var owners)) parents.Add(child, owners = new HashSet<ScriptableObject>());
                        owners.Add(parent); scan.Enqueue(child);
                    }
            }
            var affected = new Queue<ScriptableObject>(replacements.Keys);
            while (affected.Count > 0)
            {
                var child = affected.Dequeue();
                if (!parents.TryGetValue(child, out var owners)) continue;
                foreach (var owner in owners)
                {
                    if (replacements.ContainsKey(owner)) continue;
                    RequireClean(owner); RequireReferences(owner, inspected);
                    replacements.Add(owner, Copy(owner, temporary)); affected.Enqueue(owner);
                }
            }
            foreach (var copy in replacements.Values)
            {
                using var data = new SerializedObject(copy);
                var property = data.GetIterator();
                while (property.Next(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue is ScriptableObject original &&
                        replacements.TryGetValue(original, out var replacement)) property.objectReferenceValue = replacement;
                data.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        // Retired inference, used only by this explicit migration of serialized authoring inputs.
        private static bool WasDining(SerializedProperty features)
        {
            int seats = 0, capacity = 0, buffetTarget = 0;
            bool tagged = false, medical = false, bedOrTap = false, inventoryConveyor = false, kitchen = false;
            bool? featureConveyor = null;
            for (int i = 0; i < features.arraySize; i++)
            {
                var feature = features.GetArrayElementAtIndex(i).objectReferenceValue as FacilityFeatureSO;
                RequireClean(feature);
                using var data = new SerializedObject(feature);
                if (feature is FacilitySeatsSO)
                {
                    seats = Field(data, "count").intValue;
                    tagged = Field(data, "serviceTag").objectReferenceValue != null;
                    medical = Field(data, "medicalBed").boolValue;
                }
                if (feature is FacilityInventorySO)
                {
                    capacity = Field(data, "capacity").intValue;
                    var role = (TransportRole)Field(data, "transport").intValue;
                    inventoryConveyor = role == TransportRole.Belt || role == TransportRole.BeltSorter;
                }
                if (feature is FacilityBeltSortingSO) featureConveyor = true;
                if (feature is FacilityPipeSortingSO) featureConveyor = false;
                if (feature is FacilityInteractionSO)
                {
                    var kind = (FacilityInteractionKind)Field(data, "kind").intValue;
                    bedOrTap |= kind == FacilityInteractionKind.Bed || kind == FacilityInteractionKind.Tap;
                }
                if (feature is FacilityKitchenSO)
                {
                    kitchen = true;
                    var targets = Field(data, "servingTargets");
                    for (int target = 0; target < targets.arraySize; target++)
                        buffetTarget = Math.Max(buffetTarget, targets.GetArrayElementAtIndex(target).FindPropertyRelative("portions").intValue);
                }
            }
            return seats > 0 && capacity > 0 && !tagged && !medical && !bedOrTap && (!kitchen || buffetTarget > 0)
                && !(featureConveyor ?? inventoryConveyor);
        }

        private static void RequireReferences(Object asset, HashSet<Object> inspected)
        {
            RequireClean(asset);
            if (!inspected.Add(asset)) return;
            using var data = new SerializedObject(asset);
            var field = data.GetIterator();
            while (field.Next(true))
            {
                if (field.propertyType != SerializedPropertyType.ObjectReference || field.propertyPath == "m_Script") continue;
                var reference = field.objectReferenceValue;
                if (!reference && field.objectReferenceInstanceIDValue != 0)
                    throw new InvalidOperationException("Broken authoring reference: " + AssetDatabase.GetAssetPath(asset) + "." + field.propertyPath);
                if (reference is ScriptableObject) RequireReferences(reference, inspected);
            }
        }

        private static T Copy<T>(T source, List<Object> temporary) where T : ScriptableObject
        {
            var result = Object.Instantiate(source);
            result.name = source.name;
            temporary.Add(result);
            return result;
        }

        private static void Save(Object asset, Action<SerializedObject> change, SortedSet<string> changed)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            string guid = AssetDatabase.AssetPathToGUID(path);
            var expected = Object.Instantiate(asset);
            expected.name = asset.name;
            try
            {
                using (var data = new SerializedObject(expected))
                {
                    change(data);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(asset))
                {
                    change(data);
                    if (!data.ApplyModifiedPropertiesWithoutUndo())
                        throw new InvalidOperationException("Prepared facility migration made no change: " + path);
                }
                AssetDatabase.SaveAssetIfDirty(asset);
                if (EditorUtility.IsDirty(asset) || AssetDatabase.AssetPathToGUID(path) != guid ||
                    EditorJsonUtility.ToJson(asset) != EditorJsonUtility.ToJson(expected))
                    throw new InvalidOperationException("Facility migration did not preserve the prepared values and GUID: " + path);
                changed.Add(path);
            }
            finally { Object.DestroyImmediate(expected); }
        }

        private static void Append(SerializedProperty entries, Object asset)
        {
            int index = entries.arraySize++;
            entries.GetArrayElementAtIndex(index).objectReferenceValue = asset;
        }

        private static void RequireClean(Object asset)
        {
            if (!asset || !EditorUtility.IsPersistent(asset)) throw new InvalidOperationException("Missing persistent facility migration input.");
            if (EditorUtility.IsDirty(asset))
                throw new InvalidOperationException("Save or revert pending asset edits before facility migration: " + AssetDatabase.GetAssetPath(asset));
        }

        private static void RequireIdle()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Facility service authoring requires an idle Editor in Edit mode.");
        }

        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing facility migration field: " + data.targetObject.name + "." + name);
    }
}
