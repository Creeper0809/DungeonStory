using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor.Legacy
{
    // Imports only the three original fortresses that formerly synthesized a main gate.
    public static class LegacyFortGateAuthoring
    {
        private static readonly Dictionary<string, string> originals = new(StringComparer.Ordinal)
        {
            ["Assets/Settings/World/SandboxContent/East watch fortress.asset"] = "f475ed3b359c44d6996f3fce76aca81d",
            ["Assets/Settings/World/SandboxContent/Campaign/Supply fortress.asset"] = "07ebe6126d458f84ca6ad9669bfd02a0",
            ["Assets/Settings/World/SandboxContent/WorldMap/Human capital.asset"] = "09accf1ba597bcf43a200403cdc0ec37"
        };

        [MenuItem("DungeonStory/World/Legacy/Migrate Original Fortress Gates")]
        public static void Migrate()
        {
            RequireEditMode();
            var plans = new List<Migration>();
            foreach (string path in originals.Keys)
            {
                var fort = AssetDatabase.LoadAssetAtPath<FortressSiteSO>(path);
                if (!fort) throw new InvalidOperationException("Missing original fortress: " + path);
                plans.Add(new Migration(fort));
            }
            var changed = new List<string>();
            foreach (var plan in plans) changed.AddRange(plan.Commit());
            Debug.Log("Original fortress gates updated: " + string.Join(", ", changed));
        }

        public static string[] Apply(FortressSiteSO fort)
        {
            RequireEditMode();
            if (!fort) throw new ArgumentNullException(nameof(fort));
            return new Migration(fort).Commit();
        }

        private sealed class Migration
        {
            private readonly FortressSiteSO fort;
            private readonly string path, gatePath;
            private readonly bool needed;
            private readonly List<int> approaches = new();
            private Vector2Int outside, inside, lever;

            internal Migration(FortressSiteSO fort)
            {
                this.fort = fort;
                path = AssetDatabase.GetAssetPath(fort);
                if (!originals.TryGetValue(path, out string guid) || AssetDatabase.AssetPathToGUID(path) != guid)
                    throw new InvalidOperationException("This importer accepts only the three original fortress assets: " + path);
                gatePath = path.Substring(0, path.Length - ".asset".Length) + " main gate.asset";
                using var data = new SerializedObject(fort);
                if (Field(data, "gates").arraySize > 0) return;
                outside = Field(data, "gateOutside").vector2IntValue;
                inside = Field(data, "gateInside").vector2IntValue;
                lever = Field(data, "lever").vector2IntValue;
                if (outside != new Vector2Int(6, 3) || inside != new Vector2Int(7, 3) || lever != new Vector2Int(7, 6))
                    throw new InvalidOperationException("Original fortress gate coordinates were edited; author gates explicitly: " + path);
                if (AssetDatabase.LoadMainAssetAtPath(gatePath))
                    throw new InvalidOperationException("A gate import asset already exists but the fortress has no gates; preserve the authored empty list or resolve the interrupted import explicitly: " + gatePath);
                var entries = Field(data, "entrances");
                for (int i = 0; i < entries.arraySize; i++)
                {
                    var entry = entries.GetArrayElementAtIndex(i);
                    bool usesGate = entry.FindPropertyRelative("requiresGate").boolValue || entry.FindPropertyRelative("targetsGate").boolValue;
                    if (entry.FindPropertyRelative("gate").objectReferenceValue)
                        throw new InvalidOperationException("Original fortress already has an authored approach gate: " + path + "[" + i + "]");
                    if (usesGate) approaches.Add(i);
                }
                if (approaches.Count == 0)
                    throw new InvalidOperationException("No original gate approaches remain; preserve this authored open fortress: " + path);
                needed = true;
            }

            internal string[] Commit()
            {
                if (!needed) return Array.Empty<string>();
                var gate = ScriptableObject.CreateInstance<FortGateSO>();
                gate.name = fort.name + " main gate";
                using (var data = new SerializedObject(gate))
                {
                    Field(data, "id").stringValue = "main";
                    Field(data, "outside").vector2IntValue = outside;
                    Field(data, "inside").vector2IntValue = inside;
                    Field(data, "lever").vector2IntValue = lever;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(gate, gatePath);
                using (var data = new SerializedObject(fort))
                {
                    var gates = Field(data, "gates"); gates.arraySize = 1;
                    gates.GetArrayElementAtIndex(0).objectReferenceValue = gate;
                    var entries = Field(data, "entrances");
                    foreach (int index in approaches)
                        entries.GetArrayElementAtIndex(index).FindPropertyRelative("gate").objectReferenceValue = gate;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                EditorUtility.SetDirty(gate); EditorUtility.SetDirty(fort);
                AssetDatabase.SaveAssetIfDirty(gate); AssetDatabase.SaveAssetIfDirty(fort);
                return new[] { gatePath, path };
            }
        }

        private static SerializedProperty Field(SerializedObject data, string field) => data.FindProperty(field)
            ?? throw new InvalidOperationException("Missing gate import field: " + data.targetObject.name + "." + field);
        private static void RequireEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before fortress gate migration.");
        }
    }
}
