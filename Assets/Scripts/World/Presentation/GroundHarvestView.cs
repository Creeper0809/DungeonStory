using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Presentation
{
    // Resource geometry stays cached; authored tree crowns move by whole source pixels.
    internal sealed class GroundHarvestView : IDisposable
    {
        private readonly GameObject root;
        private readonly Material material;
        private readonly Tilemap map, embeddedMap;
        private readonly HashSet<Vector3Int> embeddedKeys = new();
        private bool drawingEmbedded;
        private readonly Dictionary<Sprite, Tile> tiles = new();
        private readonly Dictionary<Vector3Int, TileChangeData> drawn = new();
        private readonly HashSet<Vector3Int> seen = new();
        private readonly List<Vector3Int> removed = new();
        private sealed class Crown
        {
            internal Matrix4x4 BasePlacement;
            internal Vector3 PixelStep;
            internal int Offset;
            internal double Phase;
        }
        private readonly Dictionary<Vector3Int, Crown> crowns = new();
        private double motionSeconds;
        private Matrix4x4 toLocal;
        private readonly Sprite surface, soil;

        internal GroundHarvestView(Transform parent, WorldSiteArtSO art)
        {
            surface = art.Surface.sprite;
            soil = art.Soil.sprite;
            root = new GameObject("Natural resources", typeof(UnityEngine.Grid));
            root.transform.SetParent(parent, false);
            var child = new GameObject("Harvest sprites", typeof(Tilemap), typeof(TilemapRenderer));
            child.transform.SetParent(root.transform, false);
            map = child.GetComponent<Tilemap>(); map.tileAnchor = Vector3.zero;
            var renderer = child.GetComponent<TilemapRenderer>();
            renderer.mode = TilemapRenderer.Mode.SRPBatch;
            // Standing resources sit on the terrain face, behind built walls and actors.
            renderer.sortingOrder = 2;
            material=new Material(art.Material) { shader=Resources.Load<Shader>("LocalWorldSprite") };
            renderer.sharedMaterial=material;
            var embedded = new GameObject("Embedded resource sprites", typeof(Tilemap), typeof(TilemapRenderer));
            embedded.transform.SetParent(root.transform, false);
            embeddedMap = embedded.GetComponent<Tilemap>(); embeddedMap.tileAnchor = Vector3.zero;
            var embeddedRenderer = embedded.GetComponent<TilemapRenderer>();
            embeddedRenderer.mode = TilemapRenderer.Mode.SRPBatch;
            embeddedRenderer.sharedMaterial = material;
        }

        internal void Begin(Matrix4x4 transform) { toLocal = transform; seen.Clear(); }
        internal void Draw(int x, int y, WorldSymbolProfileSO appearance, bool excavatesTerrain, bool exposedTop, bool terrainBackgroundPresent = false, float walkOffset = 0)
        {
            drawingEmbedded = excavatesTerrain;
            var sprite = appearance.GroundSprite;
            if (excavatesTerrain)
            {
                if (!terrainBackgroundPresent) DrawSprite(x, y, 0, soil, 1, true, 0);
                if (sprite && sprite != soil) DrawSprite(x, y, 1, sprite, .7f, false, .15f);
                if (!terrainBackgroundPresent && exposedTop && surface) DrawSprite(x, y, 2, surface, 1f / 3, true, 2f / 3);
            }
            else if (appearance.GroundTreeVariantCount > 0)
            {
                uint choice = unchecked((uint)x * 73856093u ^ (uint)y * 19349663u);
                var variant = appearance.ReadGroundTreeVariant((int)(choice % (uint)appearance.GroundTreeVariantCount));
                float pixelsPerCell = appearance.GroundPixelsPerCell;
                DrawSprite(x, y, 0, variant.Trunk, variant.Trunk.rect.height / pixelsPerCell, false, walkOffset);
                if (variant.Crown)
                    DrawSprite(x, y, 1, variant.Crown, variant.Crown.rect.height / pixelsPerCell, false, walkOffset, pixelsPerCell);
            }
            else DrawSprite(x, y, 0, sprite, appearance.GroundHeight, false, walkOffset);
        }
        private void DrawSprite(int x, int y, int layer, Sprite sprite, float height, bool fillWidth, float bottom, float crownPixelsPerCell = 0)
        {
            if (!tiles.TryGetValue(sprite, out var tile))
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                tile.sprite = sprite; tile.colliderType = Tile.ColliderType.None; tile.flags = TileFlags.None;
                tiles.Add(sprite, tile);
            }
            var cell = new Vector3Int(x, y, layer); seen.Add(cell);
            bool wasEmbedded = embeddedKeys.Contains(cell);
            var target = drawingEmbedded ? embeddedMap : map;
            if (wasEmbedded != drawingEmbedded)
            {
                (wasEmbedded ? embeddedMap : map).SetTile(cell, null);
                if (drawingEmbedded) embeddedKeys.Add(cell); else embeddedKeys.Remove(cell);
            }
            float scale = height * sprite.pixelsPerUnit / sprite.rect.height;
            float widthScale = fillWidth ? sprite.pixelsPerUnit / sprite.rect.width : scale;
            var offset = new Vector3(x + .5f, y + bottom, .10f - .001f * layer) +
                new Vector3((sprite.pivot.x - sprite.rect.width * .5f) * widthScale, sprite.pivot.y * scale, 0) / sprite.pixelsPerUnit;
            var placement = Matrix4x4.Translate(-(Vector3)cell) * toLocal *
                Matrix4x4.TRS(offset, Quaternion.identity, new Vector3(widthScale, scale, 1));
            if (crownPixelsPerCell > 0)
            {
                if (!crowns.TryGetValue(cell, out var crown))
                {
                    uint phase = unchecked((uint)x * 83492791u ^ (uint)y * 2971215073u);
                    crown = new Crown { Phase = (phase % 1024) * (Math.PI * 2 / 1024) };
                    crowns.Add(cell, crown);
                }
                crown.BasePlacement = placement;
                crown.PixelStep = toLocal.MultiplyVector(Vector3.right / crownPixelsPerCell);
                crown.Offset = CrownOffset(crown);
                placement = ShiftCrown(crown);
            }
            else crowns.Remove(cell);
            if (wasEmbedded == drawingEmbedded && drawn.TryGetValue(cell, out var prior) && prior.tile == tile && prior.transform == placement) return;
            var change = new TileChangeData(cell, tile, Color.white, placement);
            target.SetTile(change, true); drawn[cell] = change;
        }
        private int CrownOffset(Crown crown) => (int)Math.Round(Math.Sin(motionSeconds * (Math.PI * 2 / 3) + crown.Phase));
        private static Matrix4x4 ShiftCrown(Crown crown)
        {
            var placement = crown.BasePlacement;
            var shift = crown.PixelStep * crown.Offset;
            placement.m03 += shift.x; placement.m13 += shift.y; placement.m23 += shift.z;
            return placement;
        }
        internal void UpdateMotion(double simulationSeconds)
        {
            if (!double.IsFinite(simulationSeconds) || simulationSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(simulationSeconds));
            if (motionSeconds == simulationSeconds) return;
            motionSeconds = simulationSeconds;
            foreach (var pair in crowns)
            {
                var crown = pair.Value; int offset = CrownOffset(crown);
                if (offset == crown.Offset) continue;
                crown.Offset = offset;
                var placement = ShiftCrown(crown);
                map.SetTransformMatrix(pair.Key, placement);
                var previous = drawn[pair.Key];
                drawn[pair.Key] = new TileChangeData(pair.Key, previous.tile, previous.color, placement);
            }
        }

        internal void End()
        {
            removed.Clear();
            foreach (var pair in drawn) if (!seen.Contains(pair.Key)) removed.Add(pair.Key);
            foreach (var cell in removed) { (embeddedKeys.Remove(cell) ? embeddedMap : map).SetTile(cell, null); drawn.Remove(cell); crowns.Remove(cell); }
        }
        internal void SetVisible(bool visible) => root.SetActive(visible);
        public void Dispose()
        {
            UnityEngine.Object.Destroy(root); UnityEngine.Object.Destroy(material);
            foreach (var tile in tiles.Values) UnityEngine.Object.Destroy(tile);
            tiles.Clear(); crowns.Clear(); drawn.Clear(); seen.Clear(); removed.Clear(); embeddedKeys.Clear();
        }
    }
}
