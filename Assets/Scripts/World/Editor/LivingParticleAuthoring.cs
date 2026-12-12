using DungeonStory.World.Authoring;
using DungeonStory.World.Presentation;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class LivingParticleAuthoring
    {
        internal static void Install()
        {
            const string path="Assets/Settings/World/Living particles.asset";
            var style=AssetDatabase.LoadAssetAtPath<WorldParticleStyleSO>(path);
            if(!style){style=ScriptableObject.CreateInstance<WorldParticleStyleSO>();AssetDatabase.CreateAsset(style,path);}
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DUST_TUNING")=="1")
            {
                using var settings=new SerializedObject(style);
                var soil=settings.FindProperty("soil");
                soil.FindPropertyRelative("color").colorValue=new Color(.72f,.60f,.45f,.84f);
                soil.FindPropertyRelative("count").intValue=4;
                soil.FindPropertyRelative("lifetime").floatValue=.65f;
                soil.FindPropertyRelative("sizePixels").vector2Value=new Vector2(4,7);
                soil.FindPropertyRelative("horizontalSpeed").vector2Value=new Vector2(-.45f,.45f);
                soil.FindPropertyRelative("upwardSpeed").vector2Value=new Vector2(.3f,.55f);
                soil.FindPropertyRelative("gravity").floatValue=.7f;
                soil.FindPropertyRelative("sizeOverLifetime").vector2Value=new Vector2(.75f,1.5f);
                settings.FindProperty("steam").FindPropertyRelative("sizeOverLifetime").vector2Value=new Vector2(.7f,1.4f);
                settings.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(style);
            }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LEDGE_CURVE")=="1")
            {
                const string motionPath="Assets/Settings/World/Ledge motion.asset";
                var motion=AssetDatabase.LoadAssetAtPath<LedgeMotionSO>(motionPath);
                if(!motion){motion=ScriptableObject.CreateInstance<LedgeMotionSO>();AssetDatabase.CreateAsset(motion,motionPath);}
                foreach(var guid in AssetDatabase.FindAssets("t:WorldContentCatalogSO",new[]{"Assets/Settings"}))
                {
                    var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(AssetDatabase.GUIDToAssetPath(guid));
                    using var data=new SerializedObject(catalog);
                    var reference=data.FindProperty("ledgeMotion");
                    if(reference.objectReferenceValue)continue;
                    reference.objectReferenceValue=motion;data.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(catalog);
                }
            }
            foreach(var guid in AssetDatabase.FindAssets("t:GridDefinitionSO",new[]{"Assets/Settings"}))
            {
                var definition=AssetDatabase.LoadAssetAtPath<GridDefinitionSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var data=new SerializedObject(definition);
                var reference=data.FindProperty("livingParticles");
                if(reference.objectReferenceValue)continue;
                reference.objectReferenceValue=style;data.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(definition);
            }
            DiningLifeAuthoring.UpdateCookingSurfaces();
            AssetDatabase.SaveAssets();
        }
    }
}
