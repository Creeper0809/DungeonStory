using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyBoundaryPhysicsAuthoring
    {
        private const string Root = "Assets/Settings/World";
        private const string Folder = Root + "/BoundaryPhysics";

        [MenuItem("DungeonStory/World/Legacy/Migrate Boundary Physics")]
        public static void Migrate()
        {
            string[] changed = Apply();
            if (Apply().Length != 0)
                throw new InvalidOperationException("Boundary physics migration changed assets on reapplication.");
            Debug.Log("Boundary physics connected; reapplication unchanged. Updated: " + string.Join(", ", changed));
        }

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Boundary physics migration requires an idle Editor in Edit mode.");
            if (!AssetDatabase.IsValidFolder(Root)) throw new InvalidOperationException("Missing world content folder: " + Root);
            if (!AssetDatabase.IsValidFolder(Folder) && (File.Exists(Folder) || File.Exists(Folder + ".meta") || AssetDatabase.LoadMainAssetAtPath(Folder)))
                throw new InvalidOperationException("Boundary physics output folder conflicts with an asset: " + Folder);
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:BoundaryConstructionSO", new[] { Root }))
                paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            if (paths.Count == 0) throw new InvalidOperationException("No boundary construction definitions found in " + Root);

            var defaults = new SortedDictionary<BoundaryKind, (BoundaryPhysicsSO asset, string path, bool created)>();
            var prepared = new List<(BoundaryConstructionSO asset, BoundaryPhysicsSO physics, string path)>();
            try
            {
                foreach (string path in paths)
                {
                    var boundary = AssetDatabase.LoadAssetAtPath<BoundaryConstructionSO>(path);
                    RequireClean(boundary);
                    using var data = new SerializedObject(boundary);
                    string id = Field(data, "id").stringValue;
                    string label = Field(data, "displayName").stringValue;
                    var kind = (BoundaryKind)Field(data, "kind").intValue;
                    bool service = Field(data, "connectsServices").boolValue;
                    if (kind != BoundaryKind.Wall && kind != BoundaryKind.Floor && kind != BoundaryKind.Roof && kind != BoundaryKind.ClosedDoor)
                        throw new InvalidOperationException("Unsupported boundary construction kind on " + path);
                    var stageFields = Field(data, "stages");
                    if (stageFields.arraySize == 0) throw new InvalidOperationException("Missing construction stages on " + path);
                    var stages = new ConstructionStage[stageFields.arraySize];
                    for (int i = 0; i < stages.Length; i++)
                    {
                        var stage = stageFields.GetArrayElementAtIndex(i).objectReferenceValue as ConstructionStageSO;
                        RequireClean(stage);
                        stages[i] = stage.Compile(ItemId, SkillId);
                    }
                    var reference = Field(data, "physics");
                    var physics = reference.objectReferenceValue as BoundaryPhysicsSO;
                    if (!physics && reference.objectReferenceInstanceIDValue != 0)
                        throw new InvalidOperationException("Missing referenced boundary physics on " + path);
                    if (physics) RequireClean(physics);
                    else
                    {
                        if (!defaults.TryGetValue(kind, out var entry))
                        {
                            string output = Folder + "/" + kind + ".asset";
                            var existing = AssetDatabase.LoadMainAssetAtPath(output);
                            if (existing)
                            {
                                physics = existing as BoundaryPhysicsSO;
                                RequireClean(physics);
                                RequireDefaults(physics, kind);
                            }
                            else
                            {
                                if (File.Exists(output) || File.Exists(output + ".meta"))
                                    throw new InvalidOperationException("Unregistered boundary physics output exists: " + output);
                                physics = ScriptableObject.CreateInstance<BoundaryPhysicsSO>();
                                defaults.Add(kind, (physics, output, true));
                                physics.name = kind.ToString();
                                ConfigureDefaults(physics, kind);
                            }
                            if (existing) defaults.Add(kind, (physics, output, false));
                        }
                        else physics = entry.asset;
                        prepared.Add((boundary, physics, path));
                    }
                    // Read legacy typed relationships directly; the SO now deliberately requires physics.
                    _ = new BoundaryConstructionDefinition(id, label, kind, new BuildSpecification(stages), service,
                        physics.Compile(id, kind, service));
                }

                var changed = new SortedSet<string>(StringComparer.Ordinal);
                if (prepared.Count > 0 && !AssetDatabase.IsValidFolder(Folder)
                    && string.IsNullOrEmpty(AssetDatabase.CreateFolder(Root, "BoundaryPhysics")))
                    throw new InvalidOperationException("Could not create boundary physics output folder: " + Folder);
                foreach (var pair in defaults)
                {
                    var entry = pair.Value;
                    if (!entry.created) continue;
                    AssetDatabase.CreateAsset(entry.asset, entry.path);
                    AssetDatabase.SaveAssetIfDirty(entry.asset);
                    changed.Add(entry.path);
                }
                foreach (var entry in prepared)
                {
                    using var edit = new SerializedObject(entry.asset);
                    Field(edit, "physics").objectReferenceValue = entry.physics;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(entry.asset);
                    changed.Add(entry.path);
                }
                var result = new string[changed.Count];
                changed.CopyTo(result);
                return result;
            }
            finally
            {
                foreach (var entry in defaults.Values)
                    if (entry.created && entry.asset && !EditorUtility.IsPersistent(entry.asset)) Object.DestroyImmediate(entry.asset);
            }
        }

        private static void ConfigureDefaults(BoundaryPhysicsSO physics, BoundaryKind kind)
        {
            bool door = kind == BoundaryKind.ClosedDoor;
            using var data = new SerializedObject(physics);
            Write(Field(data, "closed"), true, false, false, door ? .04 : .01, door ? .025f : 0);
            Write(Field(data, "open"), true, door, door, door ? .2 : .01, door ? .55f : 0);
            Field(data, "doorOpeningHeight").intValue = door ? 2 : 0;
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void RequireDefaults(BoundaryPhysicsSO physics, BoundaryKind kind)
        {
            bool door = kind == BoundaryKind.ClosedDoor;
            using var data = new SerializedObject(physics);
            if (!Matches(Field(data, "closed"), true, false, false, door ? .04 : .01, door ? .025f : 0)
                || !Matches(Field(data, "open"), true, door, door, door ? .2 : .01, door ? .55f : 0)
                || Field(data, "doorOpeningHeight").intValue != (door ? 2 : 0))
                throw new InvalidOperationException("Shared default boundary physics has conflicting values: " + AssetDatabase.GetAssetPath(physics));
        }

        private static void Write(SerializedProperty data, bool rooms, bool air, bool liquid, double heat, float light)
        {
            data.FindPropertyRelative("separatesRooms").boolValue = rooms;
            data.FindPropertyRelative("transmitsAir").boolValue = air;
            data.FindPropertyRelative("transmitsLiquid").boolValue = liquid;
            data.FindPropertyRelative("heatConductance").doubleValue = heat;
            data.FindPropertyRelative("lightTransmission").floatValue = light;
        }

        private static bool Matches(SerializedProperty data, bool rooms, bool air, bool liquid, double heat, float light) =>
            data.FindPropertyRelative("separatesRooms").boolValue == rooms && data.FindPropertyRelative("transmitsAir").boolValue == air
            && data.FindPropertyRelative("transmitsLiquid").boolValue == liquid && data.FindPropertyRelative("heatConductance").doubleValue == heat
            && data.FindPropertyRelative("lightTransmission").floatValue == light;

        private static string ItemId(WorldItemSO item) { RequireClean(item); return item.Id; }
        private static string SkillId(ConstructionSkillSO skill) { RequireClean(skill); return skill.Id; }

        private static void RequireClean(Object asset)
        {
            if (!asset || !EditorUtility.IsPersistent(asset)) throw new InvalidOperationException("Missing persistent boundary physics migration input.");
            if (EditorUtility.IsDirty(asset))
                throw new InvalidOperationException("Save or revert pending asset edits before boundary physics migration: " + AssetDatabase.GetAssetPath(asset));
        }

        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing boundary physics migration field: " + data.targetObject.name + "." + name);
    }
}
