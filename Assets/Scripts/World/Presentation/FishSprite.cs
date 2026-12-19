using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // The same tail hinge works in open water and on the end of a line.
    internal static class FishSprite
    {
        internal static void Draw(ItemSpriteBatch batch, Sprite sprite, float pixel, float depth,
            Matrix4x4 frame, float stroke, float firstColumn = 0)
        {
            var rect = sprite.rect;
            var pivot = (sprite.pivot - rect.size * .5f) * pixel;
            // Keep the head steady. Fold the caudal fin in towards its hinge on each stroke.
            float hinge = Mathf.Round(rect.width * .31f);
            float fold = .23f * stroke * stroke;
            var fin = Matrix4x4.identity;
            fin.m00 = 1 - fold;
            fin.m03 = (hinge - rect.width * .5f) * pixel * fold;
            fin.m10 = .11f * stroke;
            fin.m13 = -(hinge - rect.width * .5f) * pixel * fin.m10;
            if (firstColumn < hinge)
                batch.AddRegion(sprite, Rect.MinMaxRect(firstColumn, 0, hinge, rect.height), pivot, pixel, depth, Color.white, frame * fin);
            if (firstColumn < rect.width)
                batch.AddRegion(sprite, Rect.MinMaxRect(Mathf.Max(firstColumn, hinge), 0, rect.width, rect.height),
                    pivot, pixel, depth, Color.white, frame);
        }
    }
}
