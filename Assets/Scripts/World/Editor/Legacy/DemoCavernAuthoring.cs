using System;
using DungeonStory.World.Authoring;
using UnityEditor;

namespace DungeonStory.World.Editor
{
    internal static class DemoCavernAuthoring
    {
        [MenuItem("DungeonStory/Demo/Apply Lakes and Caverns")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Configure new-game terrain outside Play.");
            var terrain = AssetDatabase.LoadAssetAtPath<LocalTerrainProfileSO>("Assets/Settings/World/Demo/NaturalTerrain/Local terrain.asset");
            var grid = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/Demo/DemoGrid.asset");
            if (!terrain || !grid) throw new InvalidOperationException("Missing Demo terrain or grid.");
            using (var edit = new SerializedObject(terrain))
            {
                void Set(string field, int value) => edit.FindProperty(field).intValue = value;
                Set("surface", 24); Set("lakeCount", 3); Set("surfaceLakeCount", 2);
                Set("caveCount", 4); Set("caveWidth", 18); Set("cavePassageHeight", 3); Set("caveSurfaceCover", 3);
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var edit = new SerializedObject(grid))
            {
                edit.FindProperty("width").intValue = 128;
                edit.FindProperty("floorCount").intValue = 12;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
    }
}
