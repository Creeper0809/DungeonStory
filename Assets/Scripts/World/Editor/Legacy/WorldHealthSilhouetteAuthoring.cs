using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Authored sample silhouettes. The runtime reads these contours and body-slot references.
    internal static class WorldHealthSilhouetteAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent/";

        [MenuItem("DungeonStory/Content/Create Missing Health Silhouettes")]
        internal static void EnsureAssets()
        {
            Apply("Human", HumanOutline(), new Dictionary<string, Vector2[]>
            {
                ["head"] = Symmetric(Points(64,8, 54,9, 48,14, 45,24, 44,33, 47,41, 51,48, 55,51, 55,58)),
                ["torso"] = Symmetric(Points(55,58, 44,63, 34,67, 40,78, 42,85, 43,101, 41,119, 43,136, 46,148, 64,154)),
                ["arm-left"] = Points(34,67, 29,74, 26,92, 21,111, 18,126, 14,140, 26,138, 28,128, 34,111, 39,95, 42,85, 40,78),
                ["hand-left"] = Points(14,140, 11,146, 8,154, 9,162, 13,165, 18,161, 24,153, 27,144, 26,138),
                ["leg-left"] = Points(46,148, 45,165, 43,181, 44,202, 46,222, 45,233, 42,239, 42,246, 61,246, 63,239, 61,230, 61,211, 62,193, 62,173, 64,154)
            });
            Apply("Insect", Symmetric(Points(64,14, 52,17, 43,28, 40,43, 42,57, 49,68, 53,74, 48,78, 44,89,
                45,97, 24,83, 8,61, 4,65, 19,93, 42,110,
                43,119, 22,125, 7,150, 11,154, 29,137, 47,132,
                47,149, 51,158, 34,178, 25,216, 30,228, 35,224, 34,213, 43,187, 56,174, 60,184, 64,189)),
                new Dictionary<string, Vector2[]>
                {
                    ["head"] = Symmetric(Points(64,14, 52,17, 43,28, 40,43, 42,57, 49,68, 53,74)),
                    ["torso"] = Symmetric(Points(53,74, 48,78, 44,89, 45,97, 42,110, 43,119, 47,132, 47,149, 51,158, 56,174, 60,184, 64,189)),
                    ["leg-front-left"] = Points(45,97, 24,83, 8,61, 4,65, 19,93, 42,110),
                    ["leg-middle-left"] = Points(43,119, 22,125, 7,150, 11,154, 29,137, 47,132),
                    ["leg-rear-left"] = Points(51,158, 34,178, 25,216, 30,228, 35,224, 34,213, 43,187, 56,174)
                });
            AddOverlays("Human", new Dictionary<string, Vector2[]>
            {
                ["brain"] = Points(64,19, 59,16, 54,17, 51,21, 48,23, 48,28, 46,32, 49,36, 50,40, 56,42, 62,41,
                    64,38, 67,41, 74,41, 78,37, 80,32, 79,27, 77,24, 76,20, 71,17, 67,17),
                ["lung-left"] = Points(58,71, 53,73, 49,79, 46,87, 44,98, 45,105, 50,107, 57,104, 59,100, 59,82),
                ["lung-right"] = Points(69,71, 74,73, 79,80, 82,90, 84,100, 82,106, 77,107, 70,104, 68,99, 68,80),
                ["heart"] = Points(63,83, 59,80, 55,82, 54,87, 56,92, 62,99, 67,102, 71,97, 74,90, 73,85, 69,82, 66,83),
                ["liver"] = Points(45,109, 51,107, 60,108, 69,110, 73,114, 68,119, 62,119, 54,123, 48,120, 45,116),
                ["stomach"] = Points(68,106, 73,106, 73,114, 79,112, 83,117, 82,125, 77,131, 70,135, 64,134, 61,129,
                    63,125, 67,125, 70,122, 70,117, 68,113),
                ["kidney-left"] = Points(51,132, 47,134, 46,139, 47,145, 50,148, 54,147, 56,143, 53,140, 56,137, 54,133),
                ["kidney-right"] = Points(78,132, 82,134, 83,139, 82,145, 79,148, 75,147, 73,143, 76,140, 73,137, 75,133)
            });
            AddOverlays("Insect", new Dictionary<string, Vector2[]>
            {
                ["brain"] = Points(64,32, 58,28, 52,31, 50,38, 53,44, 59,46, 60,54, 64,58, 68,54, 69,46, 75,44, 78,38, 76,31, 70,28)
            });
        }

        private static void AddOverlays(string species, Dictionary<string, Vector2[]> shapes)
        {
            var body = AssetDatabase.LoadAssetAtPath<BodyPlanSO>(Root + species + " body.asset");
            if (!body) throw new InvalidOperationException("Missing body plan: " + species);
            foreach (string guid in AssetDatabase.FindAssets("t:CharacterRenderRigSO", new[] { Root + "Equipment/Appearance" }))
            {
                var rig = AssetDatabase.LoadAssetAtPath<CharacterRenderRigSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var data = new SerializedObject(rig);
                if (data.FindProperty("bodyPlan").objectReferenceValue != body) continue;
                var entries = data.FindProperty("healthRegions");
                var canvas = data.FindProperty("healthCanvas").vector2Value;
                var scale = new Vector2(canvas.x / 128, canvas.y / 256);
                foreach (var pair in shapes)
                {
                    var slot = AssetDatabase.LoadAssetAtPath<BodySlotSO>(Root + species + " body slots/" + pair.Key + ".asset");
                    if (!slot || !body.ContainsSlot(slot)) throw new InvalidOperationException("Missing organ slot: " + species + "/" + pair.Key);
                    bool exists = false;
                    for (int i = 0; i < entries.arraySize; i++) exists |= entries.GetArrayElementAtIndex(i).FindPropertyRelative("slot").objectReferenceValue == slot;
                    if (exists) continue;
                    int index = entries.arraySize++; var entry = entries.GetArrayElementAtIndex(index);
                    entry.FindPropertyRelative("slot").objectReferenceValue = slot;
                    entry.FindPropertyRelative("internalOverlay").boolValue = true;
                    WritePoints(entry.FindPropertyRelative("outline"), Array.ConvertAll(pair.Value, p => Vector2.Scale(p, scale)));
                }
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(rig);
            }
        }

        private static Vector2[] HumanOutline() => Symmetric(Points(64,8, 54,9, 48,14, 45,24, 44,33, 47,41, 51,48, 55,51, 55,58,
            44,63, 34,67, 29,74, 26,92, 21,111, 18,126, 14,140, 11,146, 8,154, 9,162, 13,165, 18,161, 24,153, 27,144,
            26,138, 28,128, 34,111, 39,95, 42,85, 43,101, 41,119, 43,136, 46,148, 45,165, 43,181, 44,202, 46,222,
            45,233, 42,239, 42,246, 61,246, 63,239, 61,230, 61,211, 62,193, 62,173, 64,154));

        private static void Apply(string species, Vector2[] outline, Dictionary<string, Vector2[]> shapes)
        {
            var body = AssetDatabase.LoadAssetAtPath<BodyPlanSO>(Root + species + " body.asset");
            if (!body) throw new InvalidOperationException("Missing body plan: " + species);
            var mirrored = new List<KeyValuePair<string, Vector2[]>>();
            foreach (var pair in shapes)
                if (pair.Key.EndsWith("-left", StringComparison.Ordinal))
                    mirrored.Add(new KeyValuePair<string, Vector2[]>(pair.Key.Replace("-left", "-right"), Mirror(pair.Value)));
            foreach (var pair in mirrored) shapes.Add(pair.Key, pair.Value);
            foreach (string guid in AssetDatabase.FindAssets("t:CharacterRenderRigSO", new[] { Root + "Equipment/Appearance" }))
            {
                var rig = AssetDatabase.LoadAssetAtPath<CharacterRenderRigSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var data = new SerializedObject(rig);
                if (data.FindProperty("bodyPlan").objectReferenceValue != body || data.FindProperty("healthRegions").arraySize > 0) continue;
                data.FindProperty("healthCanvas").vector2Value = new Vector2(128, 256);
                WritePoints(data.FindProperty("healthOutline"), outline);
                var regions = data.FindProperty("healthRegions"); regions.arraySize = shapes.Count; int index = 0;
                foreach (var pair in shapes)
                {
                    var slot = AssetDatabase.LoadAssetAtPath<BodySlotSO>(Root + species + " body slots/" + pair.Key + ".asset");
                    if (!slot || !body.ContainsSlot(slot)) throw new InvalidOperationException("Missing silhouette slot: " + species + "/" + pair.Key);
                    var entry = regions.GetArrayElementAtIndex(index++);
                    entry.FindPropertyRelative("slot").objectReferenceValue = slot;
                    WritePoints(entry.FindPropertyRelative("outline"), pair.Value);
                }
                data.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssetIfDirty(rig);
            }
        }

        private static Vector2[] Points(params float[] values)
        {
            var result = new Vector2[values.Length / 2];
            for (int i = 0; i < result.Length; i++) result[i] = new Vector2(values[2 * i], values[2 * i + 1]);
            return result;
        }
        private static Vector2[] Mirror(Vector2[] values)
        {
            var result = new Vector2[values.Length];
            for (int i = 0; i < values.Length; i++) result[values.Length - i - 1] = new Vector2(128 - values[i].x, values[i].y);
            return result;
        }
        private static Vector2[] Symmetric(Vector2[] half)
        {
            var points = new List<Vector2>(half);
            foreach (var p in Mirror(half)) if ((p - points[points.Count - 1]).sqrMagnitude > .001) points.Add(p);
            if ((points[0] - points[points.Count - 1]).sqrMagnitude < .001) points.RemoveAt(points.Count - 1);
            return points.ToArray();
        }
        private static void WritePoints(SerializedProperty property, Vector2[] points)
        { property.arraySize = points.Length; for (int i = 0; i < points.Length; i++) property.GetArrayElementAtIndex(i).vector2Value = points[i]; }
    }
}
