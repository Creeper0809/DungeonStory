using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal static class CharacterPortraitView
    {
        internal static VisualElement Create(CharacterDrawPlan plan, int size, System.Action<int, Image> configurePiece = null)
        {
            var portrait = new VisualElement { pickingMode = PickingMode.Ignore };
            portrait.AddToClassList("portrait");
            portrait.style.position = Position.Relative;
            portrait.style.width = size; portrait.style.height = size;
            if (plan.Pieces.Count == 0) return portrait;
            Measure(plan, size, out var min, out var max, out float scale, out var offset);
            for (int index = 0; index < plan.Pieces.Count; index++)
            {
                var piece = plan.Pieces[index];
                var center = piece.Position + Vector2.Scale(piece.Sprite.bounds.center, piece.Scale);
                var extent = Vector2.Scale(piece.Sprite.bounds.extents, new Vector2(Mathf.Abs(piece.Scale.x), Mathf.Abs(piece.Scale.y)));
                var image = new Image { sprite = piece.Sprite, scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
                image.AddToClassList("portrait-piece");
                image.style.position = Position.Absolute;
                image.style.left = offset.x + (center.x - extent.x - min.x) * scale;
                image.style.top = offset.y + (max.y - center.y - extent.y) * scale;
                image.style.width = extent.x * 2 * scale; image.style.height = extent.y * 2 * scale;
                image.style.scale = new Scale(new Vector3(Mathf.Sign(piece.Scale.x), Mathf.Sign(piece.Scale.y), 1));
                portrait.Add(image);
                configurePiece?.Invoke(index, image);
            }
            return portrait;
        }

        internal static Vector2 Project(CharacterDrawPlan plan, int size, Vector2 point)
        {
            if (plan.Pieces.Count == 0) return new Vector2(size * .5f, size * .5f);
            Measure(plan, size, out var min, out var max, out float scale, out var offset);
            return offset + new Vector2(point.x - min.x, max.y - point.y) * scale;
        }

        private static void Measure(CharacterDrawPlan plan, int size, out Vector2 min, out Vector2 max, out float scale, out Vector2 offset)
        {
            min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var piece in plan.Pieces)
            {
                var center = piece.Position + Vector2.Scale(piece.Sprite.bounds.center, piece.Scale);
                var extent = Vector2.Scale(piece.Sprite.bounds.extents, new Vector2(Mathf.Abs(piece.Scale.x), Mathf.Abs(piece.Scale.y)));
                min = Vector2.Min(min, center - extent); max = Vector2.Max(max, center + extent);
            }
            var span = max - min;
            scale = (size - 8) / Mathf.Max(span.x, span.y);
            offset = new Vector2((size - span.x * scale) * .5f, (size - span.y * scale) * .5f);
        }
    }
}
