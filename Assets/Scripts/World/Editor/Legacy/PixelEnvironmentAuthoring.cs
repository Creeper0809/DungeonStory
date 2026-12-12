using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Editor
{
    // Explicit import only: this tool never runs during domain reload or normal gameplay.
    public static class PixelEnvironmentAuthoring
    {
        private const string Root = "Assets/Art/Environment/PixelSet/";
        private const string CatalogPath = "Assets/Resources/FacilityArtCatalog.asset";

        [MenuItem("DungeonStory/Art/Import Door Poses")]
        public static void ImportDoorPoses()
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Root + "manifest.json"));
            foreach (var atlas in manifest.terrain)
                if (atlas.file.StartsWith("PixelFacilitiesV3__", StringComparison.Ordinal) &&
                    (atlas.file.Contains("__door-") || atlas.file.Contains("__partition-door-")))
                    Import(atlas, null);
            // Named sprite IDs and the centre-bottom wall axis are preserved.
            // No content definitions or facility atlases are reinstalled.
        }

        [MenuItem("DungeonStory/Art/Install Occupied Bed Covers")]
        public static void InstallOccupiedBedCovers()
        {
            var manifest=JsonUtility.FromJson<Manifest>(File.ReadAllText(Root+"manifest.json"));
            var sprites=new Dictionary<string,Sprite>(StringComparer.Ordinal);
            foreach(var atlas in manifest.atlases)
                if(Array.Exists(atlas.sprites, slice => slice.name.EndsWith("__occupiedForeground",StringComparison.Ordinal)))
                    Import(atlas,sprites);
            var rows=new Dictionary<string,Facility>(StringComparer.Ordinal);
            foreach(var row in manifest.facilities)
                if(!string.IsNullOrEmpty(row.occupiedForeground))
                {
                    if(!sprites.ContainsKey(row.occupiedForeground))throw new InvalidDataException("Missing occupied cover: "+row.id);
                    rows.Add(row.id,row);
                }
            var catalog=AssetDatabase.LoadAssetAtPath<ScriptableObject>(CatalogPath);
            using var edit=new SerializedObject(catalog);
            var entries=edit.FindProperty("entries");int count=0;
            for(int i=0;i<entries.arraySize;i++)
            {
                var entry=entries.GetArrayElementAtIndex(i);
                var definition=(FacilityBlueprintSO)entry.FindPropertyRelative("definition").objectReferenceValue;
                if(rows.TryGetValue(definition.Id,out var row))
                {
                    SetSprite(entry,"occupiedForeground",row.occupiedForeground,sprites);
                    entry.FindPropertyRelative("occupantVisibleMaxX").floatValue=-.25f;
                    entry.FindPropertyRelative("occupantCoveredUpperRight").vector2Value=new Vector2(-.55f,.92f);
                    count++;
                }
            }
            if(count!=rows.Count)throw new InvalidDataException("Occupied cover catalog entries are missing.");
            edit.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.SaveAssets();
            Debug.Log("Installed occupied bed covers: "+count);
        }
        [Serializable] private sealed class Manifest
        {
            public Facility[] facilities;
            public Atlas[] atlases, terrain;
        }
        [Serializable] private sealed class Facility
        {
            public string id, definition, body, contents, activity, foreground, occupiedForeground;
            public float pixelsPerCell, floorX, floorY;
            public float mountY;
            public float shadowWidth, shadowDepth;
            public bool bedPose;
            public int activitySource, activityLiftPixels;
        }
        [Serializable] private sealed class Atlas { public string file; public Slice[] sprites; }
        [Serializable] private sealed class Slice { public string name; public int x, y, width, height; }

        [MenuItem("DungeonStory/Art/Refresh Contact Shadow Settings")]
        public static void RefreshContactShadowSettings()
        {
            var manifest=JsonUtility.FromJson<Manifest>(File.ReadAllText(Root+"manifest.json"));
            var rows=new Dictionary<string,Facility>(StringComparer.Ordinal);
            foreach(var row in manifest.facilities)rows.Add(row.id,row);
            var catalog=AssetDatabase.LoadAssetAtPath<ScriptableObject>(CatalogPath);
            using var edit=new SerializedObject(catalog);
            var entries=edit.FindProperty("entries");
            for(int i=0;i<entries.arraySize;i++)
            {
                var entry=entries.GetArrayElementAtIndex(i);
                var definition=(FacilityBlueprintSO)entry.FindPropertyRelative("definition").objectReferenceValue;
                // This legacy manifest owns only its original facility subset.
                if (!rows.TryGetValue(definition.Id, out var row)) continue;
                entry.FindPropertyRelative("contactShadowSize").vector2Value=new Vector2(row.shadowWidth,row.shadowDepth);
                var opacity=entry.FindPropertyRelative("contactShadowOpacity");
                if(Mathf.Approximately(opacity.floatValue,.35f))opacity.floatValue=.65f;
            }
            edit.ApplyModifiedPropertiesWithoutUndo();
            foreach(var guid in AssetDatabase.FindAssets("t:CharacterAppearanceCatalogSO"))
            {
                using var character=new SerializedObject(AssetDatabase.LoadAssetAtPath<ScriptableObject>(AssetDatabase.GUIDToAssetPath(guid)));
                var size=character.FindProperty("contactShadowSize");
                var opacity=character.FindProperty("contactShadowOpacity");
                if(size.vector2Value==new Vector2(.55f,.08f))size.vector2Value=new Vector2(.6f,.125f);
                if(Mathf.Approximately(opacity.floatValue,.4f))opacity.floatValue=.7f;
                character.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
            Debug.Log("Contact shadow settings updated for "+entries.arraySize+" facility entries.");
        }

        [MenuItem("DungeonStory/Art/Align Existing Bed Artwork Poses")]
        public static void AlignExistingBedArtworkPoses()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ScriptableObject>(CatalogPath);
            if (!catalog) throw new InvalidDataException("Missing facility art catalog.");
            using var edit = new SerializedObject(catalog);
            var entries = edit.FindProperty("entries");
            for (int i = 0; i < entries.arraySize; i++)
            {
                var anchors = entries.GetArrayElementAtIndex(i).FindPropertyRelative("anchors");
                for (int j = 0; j < anchors.arraySize; j++)
                {
                    var anchor = anchors.GetArrayElementAtIndex(j);
                    if (anchor.FindPropertyRelative("kind").enumValueIndex != (int)DungeonStory.World.Industry.FacilityInteractionKind.Bed) continue;
                    var point = anchor.FindPropertyRelative("point");
                    // Migrate only the previous generated default; preserve custom placements.
                    if (point.vector2Value == new Vector2(.6f, .65f) || point.vector2Value == new Vector2(.6f, .9f) || point.vector2Value == new Vector2(.6f, .8f)) point.vector2Value = new Vector2(.6f, .85f);
                    if (point.vector2Value == new Vector2(.6f, .85f))
                    {
                        entries.GetArrayElementAtIndex(i).FindPropertyRelative("clipOccupantBelowSurface").boolValue = true;
                        entries.GetArrayElementAtIndex(i).FindPropertyRelative("occupantSurfaceHeight").floatValue = .375f;
                        var edge=entries.GetArrayElementAtIndex(i).FindPropertyRelative("occupantVisibleMaxX");
                        if(Mathf.Approximately(edge.floatValue,-.55f) || Mathf.Approximately(edge.floatValue,.2f) || Mathf.Approximately(edge.floatValue,-.48f) || Mathf.Approximately(edge.floatValue,-.35f))edge.floatValue=-.25f;
                        entries.GetArrayElementAtIndex(i).FindPropertyRelative("occupantCoveredUpperRight").vector2Value=new Vector2(-.55f,.92f);
                    }
                }
            }
            edit.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        public static void RefineContactShadowAndBedPoses()
        {
            RefreshContactShadowSettings();
            AlignExistingBedArtworkPoses();
        }

        [MenuItem("DungeonStory/Art/Install Pixel Environment")]
        public static void Install()
        {
            // The current grid manifest owns facility layers and footprint authoring.
            // Keep per-entry presentation settings and separately authored terrain intact.
            FacilityGridAuthoring.Apply();
        }
        [MenuItem("DungeonStory/Art/Install Terrain Artwork")]
        public static void InstallTerrainArtwork()
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Root + "manifest.json"));
            if (manifest?.terrain == null) throw new InvalidDataException("Missing terrain art manifest.");
            // Explicit replacement command for the original terrain/tree palette settings.
            // Facility catalog rows and their presentation settings are not reinstalled.
            var sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
            foreach (var atlas in manifest.terrain) Import(atlas, sprites);
            InstallPalettes(sprites);
            InstallTrees(sprites);
            CropStageArtAuthoring.Install();
            AssetDatabase.SaveAssets();
            Debug.Log("Installed terrain artwork, natural trees and crop stage artwork.");
        }
        [MenuItem("DungeonStory/Art/Add Near Meadow Background")]
        public static void InstallNearMeadow()
        {
            var sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Root + "manifest.json"));
            var atlas = manifest?.terrain == null ? null : Array.Find(manifest.terrain,
                row => row.file == "TerrainDepth__layers__near-meadow.png");
            if (atlas == null) throw new InvalidDataException("Missing near-meadow terrain manifest.");
            Import(atlas, sprites);
            var sprite = sprites["near-meadow"];
            int added = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:WorldSiteArtSO"))
            {
                var palette = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (!palette || palette.NativePixelsPerCell != 64) continue;
                using var edit = new SerializedObject(palette);
                var layers = edit.FindProperty("backdrop");
                var factors = edit.FindProperty("backdropParallax");
                int forest = -1; bool present = false;
                for (int i = 0; i < layers.arraySize; i++)
                {
                    var existing = layers.GetArrayElementAtIndex(i).objectReferenceValue as Sprite;
                    if (existing == sprite) present = true;
                    if (existing && existing.name == "near-forest") forest = i;
                }
                if (present || forest < 0) continue;
                if (factors.arraySize != layers.arraySize)
                    throw new InvalidDataException("Background/parallax mismatch: " + AssetDatabase.GetAssetPath(palette));
                layers.InsertArrayElementAtIndex(forest + 1);
                factors.InsertArrayElementAtIndex(forest + 1);
                layers.GetArrayElementAtIndex(forest + 1).objectReferenceValue = sprite;
                factors.GetArrayElementAtIndex(forest + 1).floatValue = .76f;
                edit.ApplyModifiedPropertiesWithoutUndo();
                added++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"NEAR_MEADOW: added layer to {added} existing pixel palettes.");
        }
        [MenuItem("DungeonStory/Art/Refresh Referenced Background Artwork")]
        public static void RefreshBackdropArtwork()
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Root + "manifest.json"));
            if (manifest?.terrain == null) throw new InvalidDataException("Missing terrain art manifest.");
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var identities = new List<(WorldSiteArtSO palette, int index, string guid, long id)>();
            foreach (var guid in AssetDatabase.FindAssets("t:WorldSiteArtSO"))
            {
                var palette = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (!palette || palette.NativePixelsPerCell != 64) continue;
                for (int i = 0; i < palette.BackdropCount; i++)
                {
                    var sprite = palette.Backdrop(i);
                    string path = AssetDatabase.GetAssetPath(sprite);
                    if (!path.StartsWith(Root,StringComparison.Ordinal)) continue;
                    if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sprite,out string spriteGuid,out long id))
                        throw new InvalidDataException("Missing backdrop identity: " + path);
                    identities.Add((palette,i,spriteGuid,id)); paths.Add(path);
                }
            }
            foreach (string path in paths)
            {
                var atlas = Array.Find(manifest.terrain,row => Root + row.file == path);
                if (atlas == null) throw new InvalidDataException("Missing backdrop manifest: " + path);
                Import(atlas,null);
            }
            foreach (var entry in identities)
            {
                if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(entry.palette.Backdrop(entry.index),out string guid,out long id) ||
                    entry.guid != guid || entry.id != id)
                    throw new InvalidDataException("Backdrop identity changed: " + entry.palette.name);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"BACKDROP_ART=PASS {paths.Count} textures; {identities.Count} palette references preserved.");
        }
        private static void InstallPalettes(Dictionary<string, Sprite> sprites)
        {
            var columns = new Sprite[5];
            for (int i = 0; i < columns.Length; i++) columns[i] = sprites["rear-wall-" + i];
            var hallway = TileAsset("Rear wall", columns[0]);
            var wall = TileAsset("Structural wall", sprites["structural-wall-repeat"]);
            var floor = TileAsset("Floor", sprites["floor-repeat-0"]);
            var surface = new Tile[8];
            for (int i = 0; i < surface.Length; i++)
                surface[i] = TileAsset("Surface " + i, sprites[$"grass-soil-{i / 2}-{i % 2}-0"]);
            var soil = new Tile[4];
            for (int i = 0; i < soil.Length; i++)
                soil[i] = TileAsset("Soil " + i, sprites[$"subsoil-{i % 2}-{i / 2}"]);
            var backgrounds = new[] { sprites["sky"], sprites["far-ridges"], sprites["middle-woods"], sprites["near-forest"], sprites["near-meadow"] };
            var skyPixels=new Texture2D(2,2);
            skyPixels.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(backgrounds[0])));
            var skyColor=skyPixels.GetPixel(0,skyPixels.height-1);UnityEngine.Object.DestroyImmediate(skyPixels);
            var parallax = new[] { .03f, .12f, .27f, .48f, .76f };
            int count = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:WorldSiteArtSO"))
            {
                var palette = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (!palette) continue;
                using var edit = new SerializedObject(palette);
                edit.FindProperty("nativePixelsPerCell").floatValue = 64;
                edit.FindProperty("skyColor").colorValue=skyColor;
                edit.FindProperty("hallway").objectReferenceValue = hallway;
                edit.FindProperty("wall").objectReferenceValue = wall;
                edit.FindProperty("floor").objectReferenceValue = floor;
                edit.FindProperty("surface").objectReferenceValue = surface[0];
                edit.FindProperty("soil").objectReferenceValue = soil[0];
                edit.FindProperty("gate").objectReferenceValue = sprites["partition-door-closed"];
                edit.FindProperty("openGate").objectReferenceValue = sprites["partition-door-open"];
                edit.FindProperty("gateBottomPadding").floatValue = 0;
                WriteReferences(edit.FindProperty("wallpaperColumns"), columns);
                WriteReferences(edit.FindProperty("surfaceVariants"), surface);
                WriteReferences(edit.FindProperty("soilVariants"), soil);
                edit.FindProperty("soilPatternColumns").intValue = 2;
                WriteReferences(edit.FindProperty("backdrop"), backgrounds);
                var factors = edit.FindProperty("backdropParallax"); factors.arraySize = parallax.Length;
                for (int i = 0; i < parallax.Length; i++) factors.GetArrayElementAtIndex(i).floatValue = parallax[i];
                edit.ApplyModifiedPropertiesWithoutUndo();
                count++;
            }
            if (count == 0) throw new InvalidDataException("No authored site art palettes found.");
        }
        private static Tile TileAsset(string name, Sprite sprite)
        {
            var path = Root + name + ".asset";
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
            if (!tile) { tile = ScriptableObject.CreateInstance<Tile>(); AssetDatabase.CreateAsset(tile, path); }
            tile.sprite = sprite;
            tile.colliderType = Tile.ColliderType.None;
            tile.flags = TileFlags.None;
            EditorUtility.SetDirty(tile);
            return tile;
        }
        private static void WriteReferences<T>(SerializedProperty target, T[] references) where T : UnityEngine.Object
        {
            target.arraySize = references.Length;
            for (int i = 0; i < references.Length; i++) target.GetArrayElementAtIndex(i).objectReferenceValue = references[i];
        }
        private static void InstallTrees(Dictionary<string, Sprite> sprites)
        {
            const string path = "Assets/Settings/World/SandboxContent/Tree symbol.asset";
            var profile = AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>(path);
            if (!profile) throw new InvalidDataException("Missing natural tree profile: " + path);
            using var edit = new SerializedObject(profile);
            var variants = edit.FindProperty("groundTreeVariants") ?? throw new InvalidDataException("Tree profile has no groundTreeVariants contract.");
            var names = new[] { "oak-tall", "oak-short", "sapling", "pine-tall", "pine-short" };
            variants.arraySize = names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                var row = variants.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("trunk").objectReferenceValue = sprites[names[i] + "-trunk"];
                row.FindPropertyRelative("crown").objectReferenceValue = sprites.TryGetValue(names[i] + "-crown", out var crown) ? crown : null;
            }
            edit.FindProperty("groundPixelsPerCell").floatValue = 64;
            edit.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void SetSprite(SerializedProperty entry, string field, string key, Dictionary<string, Sprite> sprites)
            => entry.FindPropertyRelative(field).objectReferenceValue = string.IsNullOrEmpty(key) ? null : sprites[key];

        private static void Import(Atlas atlas, Dictionary<string, Sprite> sprites)
        {
            var slices = new SpriteMetaData[atlas.sprites.Length];
            for (int i = 0; i < slices.Length; i++)
            {
                var slice = atlas.sprites[i];
                slices[i] = new SpriteMetaData { name = slice.name, rect = new Rect(slice.x, slice.y, slice.width, slice.height),
                    alignment = (int)SpriteAlignment.BottomCenter, pivot = new Vector2(.5f, 0) };
            }
            var imported = NativePixelAtlasImporter.Import(Root + atlas.file, 64, slices);
            if (sprites != null)
                foreach (var pair in imported) sprites.Add(pair.Key, pair.Value);
        }
    }
}
