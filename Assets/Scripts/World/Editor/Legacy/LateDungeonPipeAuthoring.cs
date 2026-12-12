using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Reusable junction content assembled from the ordinary named-reservoir feature.
    public static class LateDungeonPipeAuthoring
    {
        private const string Folder = "Assets/Settings/World/Plumbing/Pipe Junction";
        private const string Identity = "plumbing-water-junction";

        public static FacilityRecipeSO EnsureFamilyPot()
        {
            const string root="Assets/Settings/World/SandboxContent/";
            var source=AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>(root+"Cultivation/Grain ration recipe.asset");
            var kitchen=AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(root+"Restaurant kitchen.asset");
            if(!source || !kitchen)throw new InvalidOperationException("Missing grain ration or restaurant kitchen.");
            Edit(AssetDatabase.LoadAssetAtPath<FacilityInventorySO>(root+"Kitchen pantry.asset"),data=>
            {
                data.FindProperty("transport").intValue=(int)TransportRole.Processor;
                data.FindProperty("beltOut").intValue=1;
            });
            Edit(AssetDatabase.LoadAssetAtPath<FacilityInventorySO>(root+"Buffet pantry.asset"),data=>
                data.FindProperty("beltIn").intValue=4);
            var recipe=Copy<FacilityRecipeSO>(source,root+"Cultivation/Grain ration pot.asset");
            using var original=new SerializedObject(source);
            Edit(recipe,data=>
            {
                data.FindProperty("recipeKey").stringValue="cultivation-grain-ration-pot";
                data.FindProperty("seconds").floatValue=8;
                foreach(string key in new[]{"inputs","outputs"})
                {
                    var from=original.FindProperty(key);
                    var to=data.FindProperty(key);
                    to.arraySize=from.arraySize;
                    for(int i=0;i<from.arraySize;i++)
                    {
                        var ingredient=from.GetArrayElementAtIndex(i);
                        var batch=to.GetArrayElementAtIndex(i);
                        batch.FindPropertyRelative("item").objectReferenceValue=ingredient.FindPropertyRelative("item").objectReferenceValue;
                        batch.FindPropertyRelative("units").intValue=checked(4*ingredient.FindPropertyRelative("units").intValue);
                    }
                }
            });
            Edit(kitchen,data=>
            {
                var features=data.FindProperty("features");
                for(int i=0;i<features.arraySize;i++)if(features.GetArrayElementAtIndex(i).objectReferenceValue==recipe)return;
                features.arraySize++;
                features.GetArrayElementAtIndex(features.arraySize-1).objectReferenceValue=recipe;
            });
            return recipe;
        }

        public static FacilityRecipeSO EnsurePipedPot(FacilityRecipeSO pot)
        {
            const string root="Assets/Settings/World/SandboxContent/";
            var kitchen=AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(root+"Restaurant kitchen.asset");
            var water=AssetDatabase.LoadAssetAtPath<WorldItemSO>(root+"Water.asset");
            if(!pot || !kitchen || !water)throw new InvalidOperationException("Missing pot or water definition.");
            var recipe=Copy<FacilityRecipeSO>(pot,root+"Cultivation/Piped grain ration pot.asset");
            Edit(recipe,data=>
            {
                data.FindProperty("recipeKey").stringValue="cultivation-piped-grain-ration-pot";
                using var source=new SerializedObject(pot);
                var sourceItems=source.FindProperty("inputs");
                var inputs=data.FindProperty("inputs");
                int count=0,liquid=0;
                inputs.arraySize=sourceItems.arraySize;
                for(int i=0;i<sourceItems.arraySize;i++)
                {
                    var entry=sourceItems.GetArrayElementAtIndex(i);
                    var item=(WorldItemSO)entry.FindPropertyRelative("item").objectReferenceValue;
                    int units=entry.FindPropertyRelative("units").intValue;
                    if(item.Id=="raw-water"){liquid+=units;continue;}
                    var input=inputs.GetArrayElementAtIndex(count++);
                    input.FindPropertyRelative("item").objectReferenceValue=item;
                    input.FindPropertyRelative("units").intValue=units;
                }
                if(liquid<=0 || count==0)throw new InvalidOperationException("Invalid cooking inputs.");
                inputs.arraySize=count;
                data.FindProperty("fluid").objectReferenceValue=water;
                data.FindProperty("fluidUnits").intValue=liquid;
                data.FindProperty("seconds").floatValue=source.FindProperty("seconds").floatValue;
            });
            Edit(AssetDatabase.LoadAssetAtPath<FacilityInventorySO>(root+"Kitchen pantry.asset"),data=>
            {
                data.FindProperty("fluidCapacity").intValue=24;
                data.FindProperty("fluidIn").intValue=8;
            });
            Edit(kitchen,data=>
            {
                var features=data.FindProperty("features");
                for(int i=0;i<features.arraySize;i++)if(features.GetArrayElementAtIndex(i).objectReferenceValue==recipe)return;
                features.arraySize++;
                features.GetArrayElementAtIndex(features.arraySize-1).objectReferenceValue=recipe;
            });
            return recipe;
        }

        public static FacilityRecipeSO EnsurePipedPurification()
        {
            const string root="Assets/Settings/World/WaterCycle/";
            var source=AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>(root+"Purify drinking water.asset");
            var water=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset");
            var inventory=AssetDatabase.LoadAssetAtPath<FacilityInventorySO>(root+"Purifier stock.asset");
            var blueprint=AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(root+"Water purifier.asset");
            if(!source || !water || !inventory || !blueprint)throw new InvalidOperationException("Missing purifier content.");
            var recipe=Copy<FacilityRecipeSO>(source,root+"Purify piped drinking water.asset");
            Edit(recipe,data=>
            {
                data.FindProperty("recipeKey").stringValue="purify-piped-drinking-water";
                data.FindProperty("inputs").arraySize=0;
                data.FindProperty("fluid").objectReferenceValue=water;
                data.FindProperty("fluidUnits").intValue=4;
            });
            Edit(inventory,data=>
            {
                data.FindProperty("fluidCapacity").intValue=24;
                data.FindProperty("fluidIn").intValue=8;
            });
            Edit(blueprint,data=>
            {
                var features=data.FindProperty("features");
                for(int i=0;i<features.arraySize;i++)if(features.GetArrayElementAtIndex(i).objectReferenceValue==recipe)return;
                features.arraySize++;
                features.GetArrayElementAtIndex(features.arraySize-1).objectReferenceValue=recipe;
            });
            return recipe;
        }

        public static FacilityBlueprintSO EnsureJunction(WorldContentCatalogSO catalog, string variant = "", int input = 4, int output = 3)
        {
            string folder=Folder+variant, identity=Identity+variant;
            if (!catalog || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Pipe authoring requires a catalog and an idle Editor.");
            using var catalogData = new SerializedObject(catalog);
            var facilities = catalogData.FindProperty("facilities");
            var registered = Enumerable.Range(0, facilities.arraySize)
                .Select(i => facilities.GetArrayElementAtIndex(i).objectReferenceValue as FacilityBlueprintSO).ToArray();
            var source = registered.Single(p => p && p.Id == "pipe");
            var existing = registered.Where(p => p && p.Id == identity).ToArray();
            string blueprintPath = folder + "/Water junction.asset";
            if (existing.Length > 1 || existing.Length == 1 && AssetDatabase.GetAssetPath(existing[0]) != blueprintPath)
                throw new InvalidOperationException("Water junction identity belongs to another asset.");
            using var sourceData = new SerializedObject(source);
            var sourceFeatures = sourceData.FindProperty("features");
            var inventory = Enumerable.Range(0, sourceFeatures.arraySize)
                .Select(i => sourceFeatures.GetArrayElementAtIndex(i).objectReferenceValue)
                .OfType<FacilityInventorySO>().Single();
            var water = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset")
                ?? throw new InvalidOperationException("Missing water definition.");
            EnsureFolder(folder);
            var stock = Copy<FacilityInventorySO>(inventory, folder + "/Junction inventory.asset");
            Edit(stock, data =>
            {
                data.FindProperty("transport").intValue = (int)TransportRole.Pipe;
                foreach (string field in new[] { "capacity", "fluidCapacity", "fluidIn", "fluidOut", "beltIn", "beltOut" })
                    data.FindProperty(field).intValue = 0;
                data.FindProperty("offersHauling").boolValue = false;
            });
            string reservoirPath = folder + "/Junction reservoir.asset";
            var reservoir = AssetDatabase.LoadAssetAtPath<FacilityReservoirSO>(reservoirPath);
            if (!reservoir)
            {
                if (AssetDatabase.LoadMainAssetAtPath(reservoirPath)) throw new InvalidOperationException("Unexpected junction reservoir asset.");
                reservoir = ScriptableObject.CreateInstance<FacilityReservoirSO>();
                AssetDatabase.CreateAsset(reservoir, reservoirPath);
            }
            Edit(reservoir, data =>
            {
                data.FindProperty("reservoirKey").stringValue = "water";
                data.FindProperty("displayName").stringValue = "분기 수조";
                data.FindProperty("capacity").intValue = 8;
                data.FindProperty("fluidIn").intValue = input;
                data.FindProperty("fluidOut").intValue = output;
                var fluids = data.FindProperty("fluids"); fluids.arraySize = 1;
                fluids.GetArrayElementAtIndex(0).objectReferenceValue = water;
            });
            var junction = Copy<FacilityBlueprintSO>(source, blueprintPath);
            Edit(junction, data =>
            {
                data.FindProperty("id").stringValue = identity;
                data.FindProperty("displayName").stringValue = "급수 분기관";
                var features = data.FindProperty("features"); features.arraySize = 2;
                features.GetArrayElementAtIndex(0).objectReferenceValue = stock;
                features.GetArrayElementAtIndex(1).objectReferenceValue = reservoir;
            });
            if (existing.Length == 0)
            {
                facilities.arraySize++;
                facilities.GetArrayElementAtIndex(facilities.arraySize - 1).objectReferenceValue = junction;
                if (catalogData.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            }
            CopyArt(source, junction);
            return junction;
        }

        private static void CopyArt(FacilityBlueprintSO source, FacilityBlueprintSO junction)
        {
            var art = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset")
                ?? throw new InvalidOperationException("Missing facility art catalog.");
            using var data = new SerializedObject(art);
            var entries = data.FindProperty("entries"); int sourceIndex = -1;
            for (int i = 0; i < entries.arraySize; i++)
            {
                var definition = entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue;
                if (definition == junction) return;
                if (definition == source) sourceIndex = i;
            }
            // Legacy pipes use procedural presentation and need no authored art entry.
            if (sourceIndex < 0) return;
            entries.InsertArrayElementAtIndex(sourceIndex);
            entries.GetArrayElementAtIndex(sourceIndex).FindPropertyRelative("definition").objectReferenceValue = junction;
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(art);
        }

        private static T Copy<T>(Object source, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            if (AssetDatabase.LoadMainAssetAtPath(path) || !AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), path))
                throw new InvalidOperationException("Cannot create junction content: " + path);
            return AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing copied content: " + path);
        }
        private static void Edit(Object target, Action<SerializedObject> change)
        {
            using var data = new SerializedObject(target); change(data);
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(target);
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/'); string parent = path.Substring(0, slash);
            EnsureFolder(parent); AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }
    }
}
