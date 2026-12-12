using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class CombatTrapArtAuthoring
    {
        internal static void Install()
        {
            var catalog=AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            if(!catalog || EditorUtility.IsDirty(catalog))throw new InvalidOperationException("Preserving missing or unsaved facility artwork.");
            using var edit=new SerializedObject(catalog);
            var entries=edit.FindProperty("entries");
            foreach(var name in new[]{"Spikes","Knockback","Stun","Trapdoor"})
            {
                string path="Assets/Art/Environment/CombatTraps/"+name.ToLowerInvariant()+".png";
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer=AssetImporter.GetAtPath(path) as TextureImporter;
                if(!importer)throw new InvalidOperationException("Missing authored trap sprite: "+path);
                var settings=new TextureImporterSettings();importer.ReadTextureSettings(settings);
                bool changed=importer.textureType!=TextureImporterType.Sprite || importer.spriteImportMode!=SpriteImportMode.Single ||
                    importer.spritePixelsPerUnit!=64 || importer.filterMode!=FilterMode.Point || importer.mipmapEnabled ||
                    importer.textureCompression!=TextureImporterCompression.Uncompressed || settings.spriteAlignment!=(int)SpriteAlignment.BottomCenter;
                if(changed)
                {
                    importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Single;
                    importer.spritePixelsPerUnit=64;importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;
                    importer.textureCompression=TextureImporterCompression.Uncompressed;importer.alphaIsTransparency=true;importer.wrapMode=TextureWrapMode.Clamp;
                    importer.ReadTextureSettings(settings);settings.spriteAlignment=(int)SpriteAlignment.BottomCenter;
                    settings.spritePivot=new Vector2(.5f,0);settings.spriteMeshType=SpriteMeshType.FullRect;importer.SetTextureSettings(settings);
                    importer.SaveAndReimport();
                }
                var sprite=AssetDatabase.LoadAssetAtPath<Sprite>(path);
                var definition=AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(CombatCompositionAuthoring.Root+"Traps/"+name+" blueprint.asset");
                if(!sprite||!definition)throw new InvalidOperationException("Missing trap art input: "+name);
                SerializedProperty row=null;
                for(int i=0;i<entries.arraySize;i++)if(entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue==definition){row=entries.GetArrayElementAtIndex(i);break;}
                if(row!=null)continue;
                row=entries.GetArrayElementAtIndex(entries.arraySize++);
                SerializedProperty P(string field)=>row.FindPropertyRelative(field)??throw new InvalidOperationException("Missing facility art field: "+field);
                P("definition").objectReferenceValue=definition;P("body").objectReferenceValue=sprite;
                foreach(var field in new[]{"contents","activity","foreground","seating","occupiedForeground","flame","constructionMaterials"})P(field).objectReferenceValue=null;
                P("pixelsPerCell").floatValue=64;P("floorPixel").vector2Value=new Vector2(32,0);P("mountOffset").vector2Value=Vector2.zero;
                P("alignToWalkSurface").boolValue=true;P("cropRootOffset").vector2Value=new Vector2(0,.08f);
                P("contactShadowSize").vector2Value=new Vector2(.8f,.08f);P("contactShadowOpacity").floatValue=.35f;
                P("activitySource").enumValueIndex=0;P("activityLiftPixels").intValue=0;
                P("showSurfaceDetails").boolValue=false;P("showStoredItems").boolValue=false;P("workpieces").arraySize=0;P("anchors").arraySize=0;
                P("constructionWidth").floatValue=1;P("constructionHeight").floatValue=.75f;
                P("detailOrigin").vector2Value=Vector2.zero;P("detailWidth").floatValue=1;
                P("clipOccupantBelowSurface").boolValue=false;P("occupantSurfaceHeight").floatValue=0;P("occupantVisibleMaxX").floatValue=0;P("occupantCoveredUpperRight").vector2Value=Vector2.zero;
            }
            if(edit.ApplyModifiedPropertiesWithoutUndo()){EditorUtility.SetDirty(catalog);AssetDatabase.SaveAssetIfDirty(catalog);}
        }
    }
}
