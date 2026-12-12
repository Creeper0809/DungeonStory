using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class DiningLifeAuthoring
    {
        private const string Slime="Assets/Settings/World/Slime/";
        private const string Gear="Assets/Settings/World/SandboxContent/Equipment/";
        private const string Art="Assets/Art/Characters/Slime/";
        private const string Source="Assets/Art/Characters/AuthoredRevisions/SourceContracts/95_슬라임과남성_팔분리_다리모음/01_인간형슬라임/Parts/";
        internal static void Install()
        {
            foreach(var part in new[]{"Top","Pants","Shoes"})
            {
                string path=Art+part+".png";
                File.Copy(Source+part+".png",path,true);
                var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                try
                {
                    texture.LoadImage(File.ReadAllBytes(path));var pixels=texture.GetPixels32();
                    for(int i=0;i<pixels.Length;i++)
                    {
                        var p=pixels[i];float light=(p.r+p.g+p.b)/3f;
                        pixels[i]=new Color32(255,(byte)(light>55?(part=="Shoes"?3:1):0),(byte)(light<110?0:light<185?1:2),p.a);
                    }
                    texture.SetPixels32(pixels);texture.Apply();File.WriteAllBytes(Art+part+"-data.png",texture.EncodeToPNG());
                }
                finally{UnityEngine.Object.DestroyImmediate(texture);}
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach(var part in new[]{"Top","Pants","Shoes"}) foreach(var suffix in new[]{".png","-data.png"})
            {
                var importer=(TextureImporter)AssetImporter.GetAtPath(Art+part+suffix);
                importer.textureType=TextureImporterType.Default;importer.isReadable=true;importer.mipmapEnabled=false;
                importer.filterMode=FilterMode.Point;importer.textureCompression=TextureImporterCompression.Uncompressed;
                importer.sRGBTexture=suffix==".png";importer.npotScale=TextureImporterNPOTScale.None;importer.SaveAndReimport();
            }
            Edit(Load<BodySlotSO>(Slime+"Slot envelope.asset"),s=>Refs(s.FindProperty("attachments"),Load<BodyAttachmentKindSO>(Gear+"Attachment torso.asset")));
            Edit(Load<BodySlotSO>(Slime+"Slot locomotor.asset"),s=>Refs(s.FindProperty("attachments"),Load<BodyAttachmentKindSO>(Gear+"Attachment leg.asset")));
            foreach(var slot in new[]{"envelope","locomotor"})
                Edit(Load<BodySlotSO>(Slime+"Slot "+slot+".asset"),s=>s.FindProperty("minimumAttachmentAge").floatValue=18);
            Edit(Load<CharacterRenderRigSO>(Slime+"Slime render rig.asset"),s=>
            {
                var anchors=s.FindProperty("anchors");anchors.arraySize=2;
                for(int i=0;i<2;i++)
                {var a=anchors.GetArrayElementAtIndex(i);a.FindPropertyRelative("slot").objectReferenceValue=Load<BodySlotSO>(Slime+"Slot "+(i==0?"envelope":"locomotor")+".asset");a.FindPropertyRelative("position").vector2Value=Vector2.zero;}
            });
            string[] names={"Underwear","Shirt","Trousers","Shoes"};
            var equipment=names.Select(n=>Load<EquipmentDefinitionSO>(Gear+n+".asset")).ToArray();
            using var template=new SerializedObject(Load<CharacterVisualStyleSO>("Assets/Settings/World/CharacterAppearance/human_female_legacy128 style.asset"));
            foreach(var sex in new[]{"female","male"})
                Edit(Load<CharacterVisualStyleSO>(Slime+"Style slime_adult-"+sex+".asset"),s=>
                {
                    s.FindProperty("bodyOpacity").floatValue=.76f;
                    s.CopyFromSerializedProperty(template.FindProperty("wetness"));
                    s.CopyFromSerializedProperty(template.FindProperty("outfits"));
                    var outfits=s.FindProperty("outfits");
                    for(int i=outfits.arraySize-1;i>=0;i--)
                    {
                        var row=outfits.GetArrayElementAtIndex(i);var def=row.FindPropertyRelative("equipment").objectReferenceValue;
                        int n=Array.IndexOf(equipment,def);
                        var layers=row.FindPropertyRelative("layers");
                        for(int j=0;j<layers.arraySize;j++) layers.GetArrayElementAtIndex(j).FindPropertyRelative("requiredSlot").objectReferenceValue=null;
                        if(n<1)continue;
                        string part=n==1?"Top":n==2?"Pants":"Shoes";
                        layers.arraySize=1;var layer=layers.GetArrayElementAtIndex(0);
                        layer.FindPropertyRelative("rgba").objectReferenceValue=Load<Texture2D>(Art+part+".png");
                        layer.FindPropertyRelative("data").objectReferenceValue=Load<Texture2D>(Art+part+"-data.png");
                        layer.FindPropertyRelative("occlusion").objectReferenceValue=null;
                        layer.FindPropertyRelative("stage").intValue=4;
                    }
                });
            foreach(var sex in new[]{"female","male"})
                Edit(Load<CharacterVisualStyleSO>(Slime+"Style slime_young-"+sex+".asset"),s=>s.FindProperty("bodyOpacity").floatValue=.76f);
            Edit(Load<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset"),s=>
            {
                var list=s.FindProperty("speciesLoadouts");var species=Load<CharacterSpeciesSO>(Slime+"Slime species.asset");
                for(int i=0;i<list.arraySize;i++)
                {
                    var row=list.GetArrayElementAtIndex(i);
                    if(row.FindPropertyRelative("species").objectReferenceValue==species)
                        Refs(row.FindPropertyRelative("items"),equipment.Select(x=>(UnityEngine.Object)x.Item).ToArray());
                }
            });
            const string seatsPath="Assets/Settings/World/Demo/DemoDiningSeats.asset";
            var seats=AssetDatabase.LoadAssetAtPath<FacilitySeatsSO>(seatsPath);
            if(!seats){seats=ScriptableObject.CreateInstance<FacilitySeatsSO>();AssetDatabase.CreateAsset(seats,seatsPath);}
            Edit(seats,s=>s.FindProperty("count").intValue=2);
            Edit(Load<FacilityBlueprintSO>("Assets/Settings/World/Demo/DemoCommons.asset"),s=>
            {
                var features=s.FindProperty("features");
                for(int i=0;i<features.arraySize;i++) if(features.GetArrayElementAtIndex(i).objectReferenceValue is FacilitySeatsSO)
                    features.GetArrayElementAtIndex(i).objectReferenceValue=seats;
            });
            Edit(Load<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset"),s=>
            {
                var entries=s.FindProperty("entries");
                for(int i=0;i<entries.arraySize;i++)
                {
                    var row=entries.GetArrayElementAtIndex(i);
                    var definition=row.FindPropertyRelative("definition").objectReferenceValue as FacilityBlueprintSO;
                    if(definition && definition.Id=="demo-commons-table") row.FindPropertyRelative("detailOrigin").vector2Value=new Vector2(0,.9375f);
                }
            });
            UpdateCookingSurfaces();
            // Rebuilding the clothing bindings must retain the current slime contact appearance.
            UnifiedUnderwearAuthoring.Install();
            SlimeSpeciesAuthoring.UpdateContactAppearance();
            AssetDatabase.SaveAssets();
        }
        internal static void UpdateCookingSurfaces()
        {
            // Original 64px/cell artwork: dish centre and pot rim, measured from its floor pivot.
            Edit(Load<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset"),s=>
            {
                var entries=s.FindProperty("entries");
                for(int i=0;i<entries.arraySize;i++)
                {
                    var row=entries.GetArrayElementAtIndex(i);
                    var definition=row.FindPropertyRelative("definition").objectReferenceValue as FacilityBlueprintSO;
                    if(!definition)continue;
                    if(definition.Id=="buffet-counter")
                        row.FindPropertyRelative("detailOrigin").vector2Value=new Vector2(0,67f/64);
                    else if(definition.Id=="restaurant-kitchen")
                        row.FindPropertyRelative("detailOrigin").vector2Value=new Vector2(-43f/64,84f/64);
                }
            });
            AssetDatabase.SaveAssets();
        }
        private static T Load<T>(string path) where T:UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing asset: "+path);
        private static void Refs(SerializedProperty p,params UnityEngine.Object[] values)
        {p.arraySize=values.Length;for(int i=0;i<values.Length;i++)p.GetArrayElementAtIndex(i).objectReferenceValue=values[i];}
        private static void Edit(UnityEngine.Object target,Action<SerializedObject> edit)
        {using var s=new SerializedObject(target);edit(s);if(target is CharacterVisualStyleSO) CharacterVisualMetadataAuthoring.UpgradeLegacy(s);s.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(target);}
    }
}
