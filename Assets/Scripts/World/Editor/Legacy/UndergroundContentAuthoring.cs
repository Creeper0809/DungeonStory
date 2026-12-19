using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class UndergroundContentAuthoring
    {
        private const string Folder = "Assets/Settings/World/Demo/UndergroundHarvest";
        [MenuItem("DungeonStory/Demo/Connect Underground Harvest")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Underground content authoring requires an idle Editor.");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Settings/World/Demo", "UndergroundHarvest");
            var item = Require<WorldItemSO>("Assets/Settings/World/SandboxContent/Cultivation/Cave mushroom.asset");
            var catalog = Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var scenario = Require<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            var source = AssetDatabase.LoadAssetAtPath<WorldHarvestSourceSO>(Folder + "/Wild cave mushroom.asset");
            if (!source)
            {
                source = ScriptableObject.CreateInstance<WorldHarvestSourceSO>();
                using (var edit = new SerializedObject(source))
                {
                    edit.FindProperty("id").stringValue = "source:wild-cave-mushroom";
                    edit.FindProperty("item").objectReferenceValue = item;
                    edit.FindProperty("yieldUnits").intValue = 1;
                    edit.FindProperty("workSeconds").floatValue = 2;
                    edit.FindProperty("appearance").objectReferenceValue = item.Appearance;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(source, Folder + "/Wild cave mushroom.asset");
            }
            var definition = source.Create(value => value.Id, value => value.Id, value => value.Id);
            if (definition.Item != item.Id || definition.ExcavatesTerrain)
                throw new InvalidOperationException("Wild mushroom source has conflicting authored output.");
            var profile = AssetDatabase.LoadAssetAtPath<UndergroundHarvestProfileSO>(Folder + "/Wild cave mushroom distribution.asset");
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<UndergroundHarvestProfileSO>();
                using (var edit = new SerializedObject(profile))
                {
                    edit.FindProperty("source").objectReferenceValue = source;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(profile, Folder + "/Wild cave mushroom distribution.asset");
            }
            if (profile.Source != source) throw new InvalidOperationException("Underground distribution has another source.");
            Append(catalog, "items", item);
            Append(catalog, "harvestSources", source);
            Append(scenario, "undergroundHarvests", profile);
            InstallScenery();
            AssetDatabase.SaveAssets();
        }
        private static void InstallScenery()
        {
            var palette=Require<WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset");
            Sprite moss=null;
            foreach(var asset in AssetDatabase.LoadAllAssetsAtPath("Assets/Art/Environment/ForestDetails/forest-details.png"))
                if(asset is Sprite sprite && sprite.name=="moss-stones") { moss=sprite; break; }
            if(!moss || !palette.Soil || !palette.Soil.sprite || palette.NativePixelsPerCell<=0)
                throw new InvalidOperationException("Underground scenery needs the existing native moss-stones and soil artwork.");
            var profile=AssetDatabase.LoadAssetAtPath<UndergroundSceneryProfileSO>(Folder+"/Underground scenery.asset");
            if(!profile)
            {
                var gravel=Crop(palette.Soil.sprite,"Native gravel",12,5,palette.NativePixelsPerCell);
                var ceiling=Crop(palette.Soil.sprite,"Native ceiling mineral",10,14,palette.NativePixelsPerCell);
                profile=ScriptableObject.CreateInstance<UndergroundSceneryProfileSO>();
                using(var edit=new SerializedObject(profile))
                {
                    Set("dryMoss",moss); Set("wetMoss",moss); Set("gravel",gravel); Set("ceiling",ceiling);
                    edit.FindProperty("pixelsPerCell").floatValue=palette.NativePixelsPerCell;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                    void Set(string field,Sprite value)
                    {var list=edit.FindProperty(field);list.arraySize=1;list.GetArrayElementAtIndex(0).objectReferenceValue=value;}
                }
                AssetDatabase.CreateAsset(profile,Folder+"/Underground scenery.asset");
            }
            using var appearance=new SerializedObject(palette);
            var target=appearance.FindProperty("undergroundScenery");
            if(target.objectReferenceValue && target.objectReferenceValue!=profile)
                throw new InvalidOperationException("Demo palette already has another underground scenery profile.");
            target.objectReferenceValue=profile; appearance.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(palette);
        }
        private static Sprite Crop(Sprite source,string name,int width,int height,float pixelsPerCell)
        {
            string path=Folder+"/"+name+".asset";
            var existing=AssetDatabase.LoadAssetAtPath<Sprite>(path); if(existing) return existing;
            var original=source.textureRect;
            if(original.width<width || original.height<height) throw new InvalidOperationException("Native soil sample is too small.");
            var rect=new Rect(original.x+Mathf.Floor((original.width-width)*.5f),original.y+Mathf.Floor((original.height-height)*.5f),width,height);
            var sprite=Sprite.Create(source.texture,rect,new Vector2(.5f,0),pixelsPerCell,0,SpriteMeshType.FullRect);
            sprite.name=name; AssetDatabase.CreateAsset(sprite,path); return sprite;
        }
        private static T Require<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ? AssetDatabase.LoadAssetAtPath<T>(path) : throw new InvalidOperationException("Missing underground content dependency: " + path);
        private static void Append(Object owner, string field, Object value)
        {
            using var edit = new SerializedObject(owner);
            var values = edit.FindProperty(field) ?? throw new InvalidOperationException("Missing field: " + field);
            for (int i = 0; i < values.arraySize; i++) if (values.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            values.GetArrayElementAtIndex(values.arraySize++).objectReferenceValue = value;
            edit.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(owner);
        }
    }
}
