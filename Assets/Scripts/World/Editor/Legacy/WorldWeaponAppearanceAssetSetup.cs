using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Debug silhouettes share the existing selected-hand composition path.
    internal static class WorldWeaponAppearanceAssetSetup
    {
        private const string Root = WorldContentAssetSetup.Folder + "/Equipment";
        private const string Art = Root + "/Appearance";
        private const string CatalogPath = "Assets/Scripts/World/Presentation/Resources/EquipmentAppearanceCatalog.asset";

        internal static void EnsureAssets()
        {
            var equipment = Require<EquipmentCatalogSO>(Root + "/Equipment catalog.asset");
            var catalog = Require<CharacterAppearanceCatalogSO>(CatalogPath);
            var swordSprite = AssetDatabase.LoadAllAssetsAtPath(Art + "/Equipment debug atlas.asset")
                .OfType<Sprite>().SingleOrDefault(sprite => sprite.name == "longsword") ??
                throw new InvalidOperationException("Weapon appearance requires the existing equipment debug atlas.");
            var sprites = EnsureGlyphs();
            using var equipmentData = new SerializedObject(equipment);
            using var catalogData = new SerializedObject(catalog);
            var rigField = Property(catalogData, "rigs");
            var rigs = new List<CharacterRenderRigSO>();
            for (int i = 0; i < rigField.arraySize; i++)
            {
                var rig = rigField.GetArrayElementAtIndex(i).objectReferenceValue as CharacterRenderRigSO;
                if (rig == null || rigs.Contains(rig)) throw new InvalidOperationException("Missing or duplicate weapon render rig.");
                rigs.Add(rig);
            }
            if (rigs.Count != 2) throw new InvalidOperationException("Weapon migration expects the two existing body rigs.");
            var appearances = Property(catalogData, "appearances");
            var definitions = Property(equipmentData, "definitions");
            int weaponCount = 0;
            for (int i = 0; i < definitions.arraySize; i++)
            {
                var definition = definitions.GetArrayElementAtIndex(i).objectReferenceValue as EquipmentDefinitionSO;
                if (definition == null) throw new InvalidOperationException("Missing equipment appearance definition.");
                using var definitionData = new SerializedObject(definition);
                var features = Property(definitionData, "features");
                WeaponSpecSO weapon = null;
                for (int j = 0; j < features.arraySize; j++)
                    if (features.GetArrayElementAtIndex(j).objectReferenceValue is WeaponSpecSO candidate)
                    {
                        if (weapon != null) throw new InvalidOperationException("Multiple weapon features on " + definition.Id);
                        weapon = candidate;
                    }
                if (weapon == null) continue;
                var compiled = weapon.CompileWeapon();
                var sprite = compiled.Verbs[0].Kind switch
                {
                    WeaponAttackKind.Melee => swordSprite,
                    WeaponAttackKind.Projectile => sprites["projectile-bow"],
                    WeaponAttackKind.RecoverableThrow => sprites["recoverable-javelin"],
                    _ => throw new InvalidOperationException("Unknown weapon appearance kind on " + definition.Id)
                };
                foreach (var rig in rigs)
                {
                    var installed = FindAppearance(appearances, definition, rig);
                    if (installed != null) continue;
                    string key = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(rig));
                    var appearance = Create<EquipmentAppearanceSO>(Art + "/Weapon " + definition.Id.Replace(':', '-') + " " + key + ".asset", data =>
                    {
                        Property(data, "equipment").objectReferenceValue = definition;
                        Property(data, "rig").objectReferenceValue = rig;
                        var pieces = Property(data, "pieces"); pieces.arraySize = 1;
                        var piece = pieces.GetArrayElementAtIndex(0);
                        Relative(piece, "slot").objectReferenceValue = null;
                        Relative(piece, "sprite").objectReferenceValue = sprite;
                        Relative(piece, "offset").vector2Value = new Vector2(.04f, .14f);
                        Relative(piece, "scale").vector2Value = Vector2.one;
                        Relative(piece, "band").intValue = 30;
                        Relative(piece, "selectedMountOnly").boolValue = false;
                        Relative(piece, "mountIndex").intValue = 0;
                    });
                    using (var appearanceData = new SerializedObject(appearance))
                        if (Property(appearanceData, "equipment").objectReferenceValue != definition || Property(appearanceData, "rig").objectReferenceValue != rig)
                            throw new InvalidOperationException("Existing weapon appearance belongs to another definition or rig: " + appearance.name);
                    WorldPassageAssetSetup.Append(appearances, appearance);
                }
                foreach (var rig in rigs)
                {
                    var appearance = FindAppearance(appearances, definition, rig) ?? throw new InvalidOperationException("Weapon appearance not registered: " + definition.Id);
                    using var data = new SerializedObject(appearance);
                    var pieces = Property(data, "pieces");
                    if (pieces.arraySize == 0) throw new InvalidOperationException("Weapon appearance has no visible pieces: " + definition.Id);
                    for (int j = 0; j < pieces.arraySize; j++)
                        if (Relative(pieces.GetArrayElementAtIndex(j), "sprite").objectReferenceValue == null)
                            throw new InvalidOperationException("Weapon appearance has a missing sprite: " + definition.Id);
                }
                weaponCount++;
            }
            if (weaponCount != 31) throw new InvalidOperationException("Expected the 31 compiled weapons before appearance registration.");
            if (catalogData.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            Debug.Log("Registered 31 weapon appearances for both body rigs, using melee, projectile and recoverable throw silhouettes.");
        }

        private static EquipmentAppearanceSO FindAppearance(SerializedProperty appearances, EquipmentDefinitionSO equipment, CharacterRenderRigSO rig)
        {
            EquipmentAppearanceSO found = null;
            for (int i = 0; i < appearances.arraySize; i++)
            {
                var candidate = appearances.GetArrayElementAtIndex(i).objectReferenceValue as EquipmentAppearanceSO;
                if (candidate == null) throw new InvalidOperationException("Missing equipment appearance in catalog.");
                using var data = new SerializedObject(candidate);
                if (Property(data, "equipment").objectReferenceValue != equipment || Property(data, "rig").objectReferenceValue != rig) continue;
                if (found != null) throw new InvalidOperationException("Duplicate equipment appearance for " + equipment.Id + "/" + rig.name);
                found = candidate;
            }
            return found;
        }

        private static Dictionary<string, Sprite> EnsureGlyphs()
        {
            const string path = Art + "/Weapon debug glyphs.asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing == null)
            {
                var texture = new Texture2D(48, 32, TextureFormat.RGBA32, false)
                { name = "Weapon debug glyphs", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var pixels = new Color32[48 * 32];
                var wood = new Color32(167, 111, 57, 255);
                var stringColor = new Color32(240, 229, 191, 255);
                var metal = new Color32(192, 222, 240, 255);
                void Pixel(int x, int y, Color32 color) => pixels[y * 48 + x] = color;
                // A curved bow and taut string distinguish projectile weapons from the blade.
                for (int y = 5; y <= 27; y++)
                {
                    int x = 8 + (int)Math.Round(6 * Math.Sin((y - 5) * Math.PI / 22));
                    Pixel(x, y, wood); Pixel(x + 1, y, wood); Pixel(8, y, stringColor);
                }
                for (int x = 6; x <= 20; x++) Pixel(x, 16, metal);
                Pixel(19, 15, metal); Pixel(19, 17, metal);
                // A long shaft and triangular point distinguish recoverable thrown weapons.
                for (int y = 3; y <= 23; y++) { Pixel(35, y, wood); Pixel(36, y, wood); }
                for (int y = 22; y <= 29; y++)
                {
                    int half = (29 - y) / 2;
                    for (int x = 35 - half; x <= 36 + half; x++) Pixel(x, y, metal);
                }
                texture.SetPixels32(pixels); texture.Apply(false, false);
                AssetDatabase.CreateAsset(texture, path);
                for (int i = 0; i < 2; i++)
                {
                    var sprite = Sprite.Create(texture, new Rect(i * 24, 0, 24, 32), new Vector2(.5f, .5f), 32, 0, SpriteMeshType.FullRect);
                    sprite.name = i == 0 ? "projectile-bow" : "recoverable-javelin";
                    AssetDatabase.AddObjectToAsset(sprite, texture);
                }
                AssetDatabase.SaveAssetIfDirty(texture);
                existing = texture;
            }
            if (existing is not Texture2D atlas || atlas.width != 48 || atlas.height != 32 || atlas.filterMode != FilterMode.Point)
                throw new InvalidOperationException("Unexpected existing weapon debug glyph atlas.");
            var result = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().ToDictionary(sprite => sprite.name, StringComparer.Ordinal);
            if (!result.ContainsKey("projectile-bow") || !result.ContainsKey("recoverable-javelin"))
                throw new InvalidOperationException("Missing weapon debug glyph sprite.");
            return result;
        }

        private static T Create<T>(string path, Action<SerializedObject> configure) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing != null) return existing as T ?? throw new InvalidOperationException("Unexpected weapon appearance asset: " + path);
            var asset = ScriptableObject.CreateInstance<T>();
            asset.name = System.IO.Path.GetFileNameWithoutExtension(path);
            using var data = new SerializedObject(asset);
            configure(data); data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(asset, path); AssetDatabase.SaveAssetIfDirty(asset);
            return asset;
        }
        private static T Require<T>(string path) where T : ScriptableObject => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing weapon appearance prerequisite: " + path);
        private static SerializedProperty Property(SerializedObject data, string field) => data.FindProperty(field) ?? throw new InvalidOperationException("Missing appearance field: " + field);
        private static SerializedProperty Relative(SerializedProperty data, string field) => data.FindPropertyRelative(field) ?? throw new InvalidOperationException("Missing appearance piece field: " + field);
    }
}
