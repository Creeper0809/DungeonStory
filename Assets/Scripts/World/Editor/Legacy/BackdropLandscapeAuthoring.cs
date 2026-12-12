using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class BackdropLandscapeAuthoring
    {
        [MenuItem("DungeonStory/Art/Connect Seeded Background Trees")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Connect background art outside Play.");
            var trees = AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>("Assets/Settings/World/SandboxContent/Tree symbol.asset");
            if (!trees || trees.GroundTreeVariantCount == 0) throw new InvalidOperationException("Missing authored tree variants.");
            foreach (string guid in AssetDatabase.FindAssets("t:WorldSiteArtSO"))
            {
                var art = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (art.NativePixelsPerCell <= 0) continue;
                using var edit = new SerializedObject(art);
                var reference = edit.FindProperty("backdropTrees");
                if (!reference.objectReferenceValue) reference.objectReferenceValue = trees;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
    }
}
