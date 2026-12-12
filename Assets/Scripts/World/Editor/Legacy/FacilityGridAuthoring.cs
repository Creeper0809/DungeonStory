using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Explicit authoring command. Occupancy remains authored content, never texture-derived at runtime.
    internal static class FacilityGridAuthoring
    {
        private const string Root = "Assets/Art/Environment/FacilityGrid/";
        [Serializable] private sealed class Manifest { public int pixelsPerCell; public string atlas; public Slice[] sprites; public Row[] facilities; }
        [Serializable] private sealed class Slice { public string name; public int x, y, width, height; }
        [Serializable] private sealed class Row
        {
            public string id, definition;
            public int width, height;
            public Vector2Int[] oldCells;
            public float floorX, floorY;
            public Layer[] layers;
        }
        [Serializable] private sealed class Layer { public string field, sprite; }

        [MenuItem("DungeonStory/Art/Apply Facility Grid")]
        internal static void Apply()
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Root + "manifest.json"));
            if (manifest?.facilities == null || manifest.sprites == null || string.IsNullOrEmpty(manifest.atlas))
                throw new InvalidDataException("Missing facility grid manifest data.");
            if (manifest.pixelsPerCell != 64) throw new InvalidDataException("Facility grid must use 64 source pixels per cell.");
            var catalog = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            if (!catalog) throw new InvalidDataException("Missing facility art catalog.");
            using var edit = new SerializedObject(catalog);
            var entries = edit.FindProperty("entries") ?? throw new InvalidDataException("Missing facility art entries contract.");
            var definitions = new Dictionary<string, FacilityBlueprintSO>(StringComparer.Ordinal);
            var entryIndices = new Dictionary<string, int>(StringComparer.Ordinal);
            var interactionShifts = new Dictionary<FacilityInteractionSO, float>();
            var interactionUses = new Dictionary<FacilityInteractionSO, float>();
            for (int i = 0; i < entries.arraySize; i++)
            {
                var definition = (FacilityBlueprintSO)entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue;
                if (!definition || string.IsNullOrEmpty(definition.Id)) throw new InvalidDataException("Missing catalog facility definition at " + i);
                definitions.Add(definition.Id, definition); entryIndices.Add(definition.Id, i);
            }
            if (manifest.facilities.Length != definitions.Count) throw new InvalidDataException("Facility manifest/catalog count differs.");
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slice in manifest.sprites)
                if (slice == null || string.IsNullOrEmpty(slice.name) || !names.Add(slice.name) ||
                    slice.width <= 0 || slice.height <= 0 || slice.width % 64 != 0 || slice.height % 64 != 0)
                    throw new InvalidDataException("Invalid grid sprite: " + slice?.name);
            var rowIds = new HashSet<string>(StringComparer.Ordinal);
            var layerFields = new HashSet<string>(new[] { "body", "contents", "activity", "foreground", "occupiedForeground" }, StringComparer.Ordinal);
            // Validate every source and shared interaction before changing any content.
            foreach (var row in manifest.facilities)
            {
                if (row == null || string.IsNullOrEmpty(row.id) || !rowIds.Add(row.id) || row.width <= 0 || row.height <= 0 ||
                    (long)row.width * row.height > int.MaxValue || row.oldCells == null || row.layers == null)
                    throw new InvalidDataException("Invalid or duplicate facility grid row.");
                if (!definitions.TryGetValue(row.id, out var definition) || AssetDatabase.GetAssetPath(definition) != row.definition)
                    throw new InvalidDataException("Facility definition differs: " + row.id);
                using var serialized = new SerializedObject(definition);
                var cells = serialized.FindProperty("cells");
                if (!Matches(cells, row.oldCells) && !MatchesTarget(cells, row))
                    throw new InvalidDataException("Footprint changed since art export: " + row.id);
                foreach (var layer in row.layers)
                    if (layer == null || !layerFields.Contains(layer.field) || !names.Contains(layer.sprite) ||
                        entries.GetArrayElementAtIndex(entryIndices[row.id]).FindPropertyRelative(layer.field) == null)
                        throw new InvalidDataException("Missing facility layer: " + row.id + "/" + layer?.field);
                float shift = (row.width - definition.LocalBounds.width) * .5f;
                var features = serialized.FindProperty("features");
                for (int i = 0; i < features.arraySize; i++)
                    if (features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityInteractionSO interaction)
                    {
                        if (interactionUses.TryGetValue(interaction, out float prior) && prior != shift)
                            throw new InvalidDataException("Shared interaction needs different alignment: " + interaction.name);
                        interactionUses[interaction] = shift;
                        if (shift != 0) interactionShifts[interaction] = shift;
                    }
            }
            var sprites = Import(manifest);
            foreach (var row in manifest.facilities)
            {
                var definition = definitions[row.id];
                using var serialized = new SerializedObject(definition);
                var cells = serialized.FindProperty("cells");
                cells.arraySize = row.width * row.height;
                for (int y = 0; y < row.height; y++)
                    for (int x = 0; x < row.width; x++)
                        cells.GetArrayElementAtIndex(y * row.width + x).vector2IntValue = new Vector2Int(x, y);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var entry = entries.GetArrayElementAtIndex(entryIndices[row.id]);
                foreach (var layer in row.layers) entry.FindPropertyRelative(layer.field).objectReferenceValue = sprites[layer.sprite];
                entry.FindPropertyRelative("floorPixel").vector2Value = new Vector2(row.floorX, row.floorY);
                entry.FindPropertyRelative("pixelsPerCell").floatValue = manifest.pixelsPerCell;
            }
            foreach (var pair in interactionShifts)
            {
                using var interaction = new SerializedObject(pair.Key);
                var anchor = interaction.FindProperty("anchor");
                anchor.vector2Value += new Vector2(pair.Value, 0);
                interaction.ApplyModifiedPropertiesWithoutUndo();
            }
            edit.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            Debug.Log($"FACILITY_GRID_AUTHORING=PASS {manifest.facilities.Length} definitions; {sprites.Count} native64 layers; all content relations and local presentation anchors retained.");
        }

        private static bool Matches(SerializedProperty cells, Vector2Int[] expected)
        {
            if (cells.arraySize != expected.Length) return false;
            for (int i = 0; i < cells.arraySize; i++)
                if (Array.IndexOf(expected, cells.GetArrayElementAtIndex(i).vector2IntValue) < 0) return false;
            return true;
        }
        private static bool MatchesTarget(SerializedProperty cells, Row row)
        {
            if (cells.arraySize != row.width * row.height) return false;
            for (int i = 0; i < cells.arraySize; i++)
                if (cells.GetArrayElementAtIndex(i).vector2IntValue != new Vector2Int(i % row.width, i / row.width)) return false;
            return true;
        }
        private static Dictionary<string, Sprite> Import(Manifest manifest)
        {
            var slices = new SpriteMetaData[manifest.sprites.Length];
            for (int i = 0; i < slices.Length; i++)
            {
                var slice = manifest.sprites[i];
                slices[i] = new SpriteMetaData { name = slice.name, rect = new Rect(slice.x, slice.y, slice.width, slice.height),
                    alignment = (int)SpriteAlignment.BottomCenter, pivot = new Vector2(.5f, 0) };
            }
            return NativePixelAtlasImporter.Import(Root + manifest.atlas, manifest.pixelsPerCell, slices);
        }
    }
}
