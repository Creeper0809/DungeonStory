using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Production;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class PreparedBuffetAuthoring
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        [MenuItem("DungeonStory/Content/Separate Cooking and Buffet Display")]
        internal static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Prepared-food authoring requires an idle Editor.");
            var kitchen = Load<FacilityBlueprintSO>("Restaurant kitchen");
            var pantry = Load<FacilityInventorySO>("Kitchen pantry");
            var counterMenus = Load<FacilityKitchenSO>("Buffet menus");
            var recipes = new List<(FacilityRecipeSO recipe, WorldItemSO product, int target)>();
            using (var data = new SerializedObject(counterMenus))
            {
                var targets = data.FindProperty("servingTargets");
                for (int i = 0; i < targets.arraySize; i++)
                {
                    var target = targets.GetArrayElementAtIndex(i);
                    var menu = target.FindPropertyRelative("menu").objectReferenceValue;
                    using var menuData = new SerializedObject(menu);
                    var recipe = (FacilityRecipeSO)menuData.FindProperty("recipe").objectReferenceValue;
                    using var recipeData = new SerializedObject(recipe);
                    var outputs = recipeData.FindProperty("outputs");
                    if (outputs.arraySize != 1) throw new InvalidOperationException("A displayed menu needs one prepared product: " + menu.name);
                    var product = (WorldItemSO)outputs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue;
                    recipes.Add((recipe, product, checked(target.FindPropertyRelative("portions").intValue * 2)));
                }
            }
            var plans = new List<FacilityProductionPlanSO>();
            foreach (var row in recipes)
            {
                string path = Folder + "Prepared " + row.recipe.name + " plan.asset";
                var plan = AssetDatabase.LoadAssetAtPath<FacilityProductionPlanSO>(path);
                if (!plan)
                {
                    if (AssetDatabase.LoadMainAssetAtPath(path)) throw new InvalidOperationException("Unexpected prepared plan asset: " + path);
                    plan = ScriptableObject.CreateInstance<FacilityProductionPlanSO>();
                    using (var data = new SerializedObject(plan))
                    {
                        data.FindProperty("recipe").objectReferenceValue = row.recipe;
                        data.FindProperty("start").intValue = 0;
                        data.FindProperty("target").intValue = row.target;
                        data.FindProperty("scope").enumValueIndex = (int)ProductionStockScope.Settlement;
                        data.ApplyModifiedPropertiesWithoutUndo();
                    }
                    AssetDatabase.CreateAsset(plan, path);
                }
                plans.Add(plan);
            }
            Edit(kitchen, data =>
            {
                foreach (var row in recipes) Append(data.FindProperty("features"), row.recipe);
                foreach (var plan in plans) Append(data.FindProperty("features"), plan);
            });
            Edit(pantry, data =>
            {
                data.FindProperty("offersHauling").boolValue = true;
                var allowed = data.FindProperty("allowedItems");
                if (allowed.arraySize > 0) foreach (var row in recipes) Append(allowed, row.product);
            });
            Edit(counterMenus, data => data.FindProperty("preparesFood").boolValue = false);
            // Inputs already held by an older saved counter remain accepted. Only
            // new restock demands change to prepared products; raw stock is retained.
            Edit(Load<FacilityInventorySO>("Buffet pantry"), data => data.FindProperty("replenishmentTargets").arraySize = 0);
            foreach (string name in new[] { "Buffet counter", "Unattended buffet" })
                Edit(Load<FacilityBlueprintSO>(name), data => data.FindProperty("productionStaffing").enumValueIndex = 2);
            var spritePath = "Assets/Art/Items/WorldProps/dining-stool.png";
            AssetDatabase.ImportAsset(spritePath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(spritePath);
            importer.textureType = TextureImporterType.Sprite; importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 64; importer.filterMode = FilterMode.Point; importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            var spriteSettings = new TextureImporterSettings(); importer.ReadTextureSettings(spriteSettings);
            spriteSettings.spriteAlignment = (int)SpriteAlignment.Custom; spriteSettings.spritePivot = new Vector2(.5f, 2f / 48);
            importer.SetTextureSettings(spriteSettings); importer.SaveAndReimport();
            var seating = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
            const string panelPath = "Assets/Art/Items/WorldProps/buffet-front.png";
            AssetDatabase.ImportAsset(panelPath);
            var panelImporter = (TextureImporter)AssetImporter.GetAtPath(panelPath);
            panelImporter.textureType = TextureImporterType.Sprite; panelImporter.spriteImportMode = SpriteImportMode.Single;
            panelImporter.spritePixelsPerUnit = 64; panelImporter.filterMode = FilterMode.Point; panelImporter.mipmapEnabled = false;
            panelImporter.textureCompression = TextureImporterCompression.Uncompressed;
            var panelSettings = new TextureImporterSettings(); panelImporter.ReadTextureSettings(panelSettings);
            panelSettings.spriteAlignment = (int)SpriteAlignment.Custom; panelSettings.spritePivot = new Vector2(.5f, 0);
            panelImporter.SetTextureSettings(panelSettings); panelImporter.SaveAndReimport();
            var panel = AssetDatabase.LoadAssetAtPath<Sprite>(panelPath);
            Edit(AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset"), data =>
            {
                var rows = data.FindProperty("entries");
                for (int i = 0; i < rows.arraySize; i++)
                {
                    var row = rows.GetArrayElementAtIndex(i);
                    var definition = (FacilityBlueprintSO)row.FindPropertyRelative("definition").objectReferenceValue;
                    bool dining = false, hasKitchen = false, buffet = false;
                    using (var blueprint = new SerializedObject(definition))
                    {
                        var features = blueprint.FindProperty("features");
                        for (int f = 0; f < features.arraySize; f++)
                        {
                            var feature = features.GetArrayElementAtIndex(f).objectReferenceValue;
                            dining |= feature is FacilityDiningSO;
                            if (feature is not FacilityKitchenSO) continue;
                            hasKitchen = true;
                            using var kitchenData = new SerializedObject(feature);
                            buffet |= kitchenData.FindProperty("servingTargets").arraySize > 0;
                        }
                    }
                    if (buffet)
                    {
                        row.FindPropertyRelative("showStoredItems").boolValue = false;
                        row.FindPropertyRelative("contents").objectReferenceValue = null;
                        row.FindPropertyRelative("activity").objectReferenceValue = null;
                        // Keep the counter's actual front panel separate from its rear guard; retire old pan lids.
                        row.FindPropertyRelative("foreground").objectReferenceValue = panel;
                        row.FindPropertyRelative("alignToWalkSurface").boolValue = true;
                        row.FindPropertyRelative("detailOrigin").vector2Value = new Vector2(0, 1f);
                        row.FindPropertyRelative("detailWidth").floatValue = 2.3f;
                    }
                    if (!dining || hasKitchen) continue;
                    float width = definition.LocalBounds.width;
                    row.FindPropertyRelative("seating").objectReferenceValue = seating;
                    row.FindPropertyRelative("alignToWalkSurface").boolValue = true;
                    row.FindPropertyRelative("foreground").objectReferenceValue = row.FindPropertyRelative("body").objectReferenceValue;
                    var origin = row.FindPropertyRelative("detailOrigin").vector2Value;
                    row.FindPropertyRelative("detailOrigin").vector2Value = new Vector2(origin.x, 1.03125f);
                    row.FindPropertyRelative("detailWidth").floatValue = width;
                    row.FindPropertyRelative("contents").objectReferenceValue = null;
                    row.FindPropertyRelative("showStoredItems").boolValue = false;
                    row.FindPropertyRelative("constructionWidth").floatValue = width;
                    var shadow = row.FindPropertyRelative("contactShadowSize").vector2Value;
                    row.FindPropertyRelative("contactShadowSize").vector2Value = new Vector2(Mathf.Round(width * .85f * 64) / 64, shadow.y);
                }
            });
            AssetDatabase.SaveAssets();
        }
        private static T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + name + ".asset")
            ?? throw new InvalidOperationException("Missing prepared-food content: " + name);
        private static void Append(SerializedProperty rows, Object value)
        {
            for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = value;
        }
        private static void Edit(Object asset, Action<SerializedObject> change)
        {
            using var data = new SerializedObject(asset); change(data);
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(asset);
        }
    }
}
