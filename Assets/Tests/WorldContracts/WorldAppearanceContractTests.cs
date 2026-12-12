using System;
using DungeonStory.World.Content;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WorldAppearanceContractTests
    {
        private const string Content = "Assets/Settings/World/SandboxContent/";
        private static WorldSiteArtSO Palette()
        {
            using var grid = new SerializedObject(AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Settings/World/GridSandbox.asset"));
            return WorldSiteArtSO.Resolve((WorldSiteArtSO)grid.FindProperty("appearance").objectReferenceValue);
        }

        [Test]
        public void NewItemAndHarvestIdentityUseAuthoredSharedProfile()
        {
            var catalog = ScriptableObject.CreateInstance<WorldContentCatalogSO>();
            var item = ScriptableObject.CreateInstance<WorldItemSO>();
            var source = ScriptableObject.CreateInstance<WorldHarvestSourceSO>();
            var profile = ScriptableObject.CreateInstance<WorldSymbolProfileSO>();
            try
            {
                using (var row = new SerializedObject(profile))
                {
                    row.FindProperty("color").colorValue = new Color32(19, 204, 231, 255);
                    row.FindProperty("shape").enumValueIndex = (int)WorldSymbolShape.Rock;
                    row.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var row = new SerializedObject(item))
                {
                    row.FindProperty("id").stringValue = "custom:cyan-fluid";
                    row.FindProperty("appearance").objectReferenceValue = profile;
                    row.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var row = new SerializedObject(source))
                {
                    row.FindProperty("id").stringValue = "custom:cyan-source";
                    row.FindProperty("item").objectReferenceValue = item;
                    row.FindProperty("appearance").objectReferenceValue = profile;
                    row.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var row = new SerializedObject(catalog))
                {
                    row.FindProperty("items").arraySize = 1;
                    row.FindProperty("items").GetArrayElementAtIndex(0).objectReferenceValue = item;
                    row.FindProperty("harvestSources").arraySize = 1;
                    row.FindProperty("harvestSources").GetArrayElementAtIndex(0).objectReferenceValue = source;
                    row.ApplyModifiedPropertiesWithoutUndo();
                }
                Assert.That(catalog.FindItemAppearance(item.Id), Is.SameAs(profile));
                Assert.That(catalog.FindHarvestAppearance(source.Id), Is.SameAs(profile));
                Assert.That(profile.Color, Is.EqualTo(new Color32(19, 204, 231, 255)));
                Assert.That(profile.Shape, Is.EqualTo(WorldSymbolShape.Rock));
                Assert.That(catalog.FindItemAppearance("missing"), Is.Null);
                Assert.That(catalog.FindHarvestAppearance("missing"), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(catalog); Object.DestroyImmediate(source);
                Object.DestroyImmediate(item); Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void SelectedPaletteOwnsStairSlicesAndFootprintAtActualCellRatio()
        {
            var original = Palette();
            var selected = Object.Instantiate(original);
            var texture = new Texture2D(80, 120);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 80, 120), new Vector2(.5f, .5f));
            var tile = ScriptableObject.CreateInstance<Tile>();
            tile.sprite = sprite;
            try
            {
                using (var row = new SerializedObject(selected))
                {
                    row.FindProperty("stair").objectReferenceValue = tile;
                    row.ApplyModifiedPropertiesWithoutUndo();
                }
                Assert.That(WorldSiteArtSO.Resolve(selected), Is.SameAs(selected));
                Assert.That(Palette(), Is.SameAs(original));
                Assert.That(selected.StairLandingPixels(true), Is.EqualTo(new Rect(0, 0, 80, 60)));
                Assert.That(selected.StairLandingPixels(false), Is.EqualTo(new Rect(0, 60, 80, 60)));
                float pixelWidth = original.Hallway.sprite.rect.width;
                var footprint = selected.StairLandingBounds(8, 4, 2, 1);
                Assert.That(footprint.width, Is.EqualTo(80 / pixelWidth));
                Assert.That(footprint.height, Is.EqualTo(120 / pixelWidth));
                Assert.That(footprint.center.x, Is.EqualTo(8.5f));
                Assert.That(footprint.yMin, Is.EqualTo(4));
                var square = selected.StairLandingBounds(8, 4, 1, 1);
                Assert.That(square.height * 2, Is.EqualTo(footprint.height));
                Assert.Throws<ArgumentException>(() => selected.StairLandingBounds(8, 4, float.NaN, 1));
            }
            finally
            {
                Object.DestroyImmediate(selected); Object.DestroyImmediate(tile);
                Object.DestroyImmediate(sprite); Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void DecorationAtStairArtworkEdgePassesAndOverlapIsRejected()
        {
            var floors = new List<CellCoord>();
            for (int y = 0; y < 8; y++) for (int x = 0; x < 16; x++) floors.Add(new CellCoord(x, y));
            var landing = new CellCoord(8, 1);
            var layout = new FortLayout(16, 8, floors, Array.Empty<BoundaryCoord>(),
                new[] { new TraversalLink("custom-stair", landing, new CellCoord(8, 4), TraversalKind.Stairs, 100) },
                Array.Empty<CellCoord>(), new CellCoord(0, 0), new CellCoord(1, 0), new CellCoord(2, 0),
                new CellCoord(3, 0), new CellCoord(2, 0), new CellCoord(3, 0), 5, 1, 1, 1, Array.Empty<FortEntrance>());
            var site = ScriptableObject.CreateInstance<FortressSiteSO>();
            var texture = new Texture2D(2, 2);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 2, 2), new Vector2(.5f, .5f));
            try
            {
                using (var settings = new SerializedObject(site))
                {
                    settings.FindProperty("appearance").objectReferenceValue = Palette();
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                float edge = site.Appearance.StairLandingBounds(landing.X, landing.Y, 2, 1).xMax;
                using var row = new SerializedObject(site);
                row.FindProperty("decorations").arraySize = 1;
                var prop = row.FindProperty("decorations").GetArrayElementAtIndex(0);
                prop.FindPropertyRelative("sprite").objectReferenceValue = sprite;
                prop.FindPropertyRelative("height").floatValue = .5f;
                // Width is .25 logical X cells at this 2:1 cell ratio.
                prop.FindPropertyRelative("foot").vector2Value = new Vector2(edge + .125f, landing.Y);
                row.ApplyModifiedPropertiesWithoutUndo();
                Assert.DoesNotThrow(() => site.ValidateAppearance(layout, 2, 1));
                prop.FindPropertyRelative("foot").vector2Value = new Vector2(edge + .10f, landing.Y);
                row.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => site.ValidateAppearance(layout, 2, 1));
            }
            finally
            {
                Object.DestroyImmediate(site); Object.DestroyImmediate(sprite); Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void ExistingTreeRockAndFluidProfilesRemainAuthored()
        {
            var palette = Palette();
            var site = AssetDatabase.LoadAssetAtPath<FortressSiteSO>(Content + "East watch fortress.asset");
            Assert.That(site.Appearance, Is.SameAs(palette));
            using (var home = new SerializedObject(AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Settings/World/GridSandbox.asset")))
                Assert.That(home.FindProperty("appearance").objectReferenceValue, Is.SameAs(palette));
            Assert.That(AssetDatabase.LoadAssetAtPath<WorldItemSO>(Content + "Wood.asset").Appearance.Shape,
                Is.EqualTo(WorldSymbolShape.Timber));
            Assert.That(AssetDatabase.LoadAssetAtPath<WorldItemSO>(Content + "Stone.asset").Appearance.Shape,
                Is.EqualTo(WorldSymbolShape.Stone));
            Assert.That(AssetDatabase.LoadAssetAtPath<WorldHarvestSourceSO>(Content + "Wood logging.asset").Appearance.Shape,
                Is.EqualTo(WorldSymbolShape.Tree));
            Assert.That(AssetDatabase.LoadAssetAtPath<WorldHarvestSourceSO>(Content + "Stone quarrying.asset").Appearance.Shape,
                Is.EqualTo(WorldSymbolShape.Rock));
            Assert.That(AssetDatabase.LoadAssetAtPath<WorldItemSO>(Content + "Water.asset").Appearance.Color,
                Is.EqualTo(new Color32(55, 168, 219, 255)));
        }

        [Test]
        public void InvalidExplicitPaletteIsRejectedWithoutUsingDefault()
        {
            var invalid = ScriptableObject.CreateInstance<WorldSiteArtSO>();
            try { Assert.Throws<InvalidOperationException>(() => WorldSiteArtSO.Resolve(invalid)); }
            finally { Object.DestroyImmediate(invalid); }
        }
    }
}
