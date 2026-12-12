using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class CaveTorchAuthoring
    {
        private const string Folder = "Assets/Settings/World/Demo/CaveTorch";
        private const string Shared = "Assets/Settings/World/SandboxContent/";
        private const string Atlas = "Assets/Art/Environment/PixelSet/facilities-0.png";

        [MenuItem("DungeonStory/Demo/Connect Cave Torch")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Cave torch authoring requires an idle Editor.");
            var catalog = Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var wood = Require<WorldItemSO>(Shared + "Wood.asset");
            var light = Require<EnvironmentChannelSO>(Shared + "RoomLight.asset");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Settings/World/Demo", "CaveTorch");
            var emission = Ensure<FacilityEmissionSO>("Torch light", edit =>
            {
                edit.FindProperty("channel").objectReferenceValue = light;
                edit.FindProperty("strength").floatValue = 85;
                edit.FindProperty("radius").intValue = 6;
                edit.FindProperty("trigger").enumValueIndex = 0; // Always, independent of electricity.
            });
            var torch = Ensure<FacilityBlueprintSO>("Cave torch", edit =>
            {
                edit.FindProperty("id").stringValue = "cave-torch";
                edit.FindProperty("displayName").stringValue = "횃불";
                edit.FindProperty("buildCategory").stringValue = "조명";
                edit.FindProperty("buildSeconds").floatValue = 2;
                var costs = edit.FindProperty("materials"); costs.arraySize = 1;
                costs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = wood;
                costs.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 2;
                var features = edit.FindProperty("features"); features.arraySize = 1;
                features.GetArrayElementAtIndex(0).objectReferenceValue = emission;
            });
            if (torch.Id != "cave-torch") throw new InvalidOperationException("Conflicting cave torch identity.");
            using (var edit = new SerializedObject(catalog))
            {
                var facilities = edit.FindProperty("facilities");
                bool present = false;
                for (int i = 0; i < facilities.arraySize; i++)
                {
                    var entry = facilities.GetArrayElementAtIndex(i).objectReferenceValue as FacilityBlueprintSO;
                    if (entry == torch) present = true;
                    else if (entry && entry.Id == torch.Id) throw new InvalidOperationException("Another facility uses cave-torch.");
                }
                if (!present) facilities.GetArrayElementAtIndex(facilities.arraySize++).objectReferenceValue = torch;
                if (edit.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(catalog);
            }
            InstallAppearance(torch);
            AssetDatabase.SaveAssets();
        }

        private static void InstallAppearance(FacilityBlueprintSO torch)
        {
            var art = Require<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            using var edit = new SerializedObject(art);
            var entries = edit.FindProperty("entries");
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue == torch)
                {
                    var existing = entries.GetArrayElementAtIndex(i).FindPropertyRelative("body");
                    if (existing.objectReferenceValue == AssetDatabase.LoadAssetAtPath<Sprite>(Folder + "/Torch wood post.asset"))
                    {
                        existing.objectReferenceValue = Slice("Torch wood post clean", new Rect(204, 1440, 18, 96));
                        edit.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(art);
                    }
                    return;
                }
            // Native wood post and fire retain their authored pixels and palette. Both slices share
            // a shared atlas origin; trim the neighbouring pillow from the wood slice.
            var body = Slice("Torch wood post clean", new Rect(204, 1440, 18, 96));
            var flame = Slice("Torch flame", new Rect(1200, 752, 24, 96));
            var row = entries.GetArrayElementAtIndex(entries.arraySize++);
            row.FindPropertyRelative("definition").objectReferenceValue = torch;
            row.FindPropertyRelative("body").objectReferenceValue = body;
            row.FindPropertyRelative("contents").objectReferenceValue = null;
            row.FindPropertyRelative("activity").objectReferenceValue = flame;
            row.FindPropertyRelative("foreground").objectReferenceValue = null;
            row.FindPropertyRelative("occupiedForeground").objectReferenceValue = null;
            row.FindPropertyRelative("pixelsPerCell").floatValue = 64;
            row.FindPropertyRelative("floorPixel").vector2Value = new Vector2(12, 0);
            row.FindPropertyRelative("mountOffset").vector2Value = Vector2.zero;
            row.FindPropertyRelative("activitySource").enumValueIndex = 5; // Available.
            row.FindPropertyRelative("activityLiftPixels").intValue = 0;
            row.FindPropertyRelative("contactShadowSize").vector2Value = new Vector2(.22f, .08f);
            row.FindPropertyRelative("showSurfaceDetails").boolValue = false;
            row.FindPropertyRelative("anchors").arraySize = 0;
            row.FindPropertyRelative("workpieces").arraySize = 0;
            row.FindPropertyRelative("clipOccupantBelowSurface").boolValue = false;
            row.FindPropertyRelative("constructionHeight").floatValue = 1.5f;
            row.FindPropertyRelative("constructionWidth").floatValue = .375f;
            edit.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(art);
        }

        private static Sprite Slice(string name, Rect rect)
        {
            string path = Folder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (existing) return existing;
            var texture = Require<Texture2D>(Atlas);
            var sprite = Sprite.Create(texture, rect, new Vector2(.5f, 0), 64, 0, SpriteMeshType.FullRect);
            sprite.name = name; AssetDatabase.CreateAsset(sprite, path); return sprite;
        }
        private static T Ensure<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<T>(path); if (existing) return existing;
            var value = ScriptableObject.CreateInstance<T>();
            using (var edit = new SerializedObject(value)) { configure(edit); edit.ApplyModifiedPropertiesWithoutUndo(); }
            AssetDatabase.CreateAsset(value, path); return value;
        }
        private static T Require<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ? AssetDatabase.LoadAssetAtPath<T>(path) : throw new InvalidOperationException("Missing cave torch dependency: " + path);
    }
}
