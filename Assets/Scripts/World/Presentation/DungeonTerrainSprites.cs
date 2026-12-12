using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Presentation
{
    // Pixel-space artwork operations shared by terrain display owners.
    internal static class DungeonTerrainSprites
    {
        internal static Tile SliceTile(Tile original, Rect rect)
        {
            var source = original.sprite;
            var sprite = Sprite.Create(source.texture, rect, new Vector2(.5f, 0), source.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = source.name;
            var tile = ScriptableObject.CreateInstance<Tile>();
            tile.name = original.name;
            tile.sprite = sprite;
            return tile;
        }

        internal static TileChangeData Change(Vector3Int pos, Tile tile, Matrix4x4 transform) =>
            new TileChangeData(pos, tile, Color.white, transform);

        internal static Matrix4x4 TileTransform(Tile tile, float x, float y, float width, float height, float tileWidth, float tileHeight)
        {
            var sprite = tile.sprite;
            var frame = sprite.rect.size;
            var scale = new Vector3(width * tileWidth * sprite.pixelsPerUnit / frame.x,
                height * tileHeight * sprite.pixelsPerUnit / frame.y, 1);
            Vector3 center = (frame * .5f - sprite.pivot) / sprite.pixelsPerUnit;
            var offset = new Vector3(x * tileWidth, y * tileHeight, 0) - Vector3.Scale(center, scale);
            return Matrix4x4.TRS(offset, Quaternion.identity, scale);
        }

        internal static SpriteRenderer MakeSprite(Transform parent, string name, Sprite sprite, Vector2 center,
            float width, float height, int order, float tileWidth, float tileHeight, Material material)
        {
            var obj = Child(parent, name);
            var renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sharedMaterial = material;
            renderer.sortingOrder = order;
            var bounds = sprite.bounds;
            var scale = new Vector3(width * tileWidth / bounds.size.x, height * tileHeight / bounds.size.y, 1);
            obj.transform.localScale = scale;
            obj.transform.localPosition = new Vector3(center.x * tileWidth, center.y * tileHeight, 0) - Vector3.Scale(bounds.center, scale);
            return renderer;
        }

        internal static GameObject Child(Transform parent, string name)
        {
            var obj = new GameObject(name) { layer = parent.gameObject.layer };
            obj.transform.SetParent(parent, false);
            return obj;
        }

        internal static void DestroySlice(Tile tile)
        {
            if (!tile) return;
            DestroyAsset(tile.sprite);
            DestroyAsset(tile);
        }

        internal static void DestroyObject(GameObject obj)
        {
            obj.SetActive(false);
            DestroyAsset(obj);
        }

        internal static void DestroyAsset(UnityEngine.Object obj)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
