using System;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public sealed partial class FortressSiteSO
    {
        [Serializable]
        public struct Decoration
        {
            private enum Anchor { Floor, Wall }
            [SerializeField] private Sprite sprite;
            [Tooltip("그림의 불투명한 부분 아래쪽 중앙. 바닥 소품은 실제 바닥의 정수 Y 좌표를 사용합니다.")]
            [SerializeField] private Vector2 foot;
            [Tooltip("그림의 불투명한 부분 높이. 한 칸을 단위로 하며 직사각형 칸에서는 짧은 변을 기준으로 합니다.")]
            [SerializeField, Min(.01f)] private float height;
            [SerializeField] private Anchor anchor;
            [Tooltip("원본 스프라이트에서 제외할 투명 여백(픽셀). 왼쪽, 아래, 오른쪽, 위 순서입니다.")]
            [SerializeField] private Vector4 visiblePadding;

            public Sprite Sprite => sprite;
            public Vector2 Foot => foot;
            public float Height => height;
            public Rect VisiblePixels => Rect.MinMaxRect(visiblePadding.x, visiblePadding.y,
                sprite.rect.width - visiblePadding.z, sprite.rect.height - visiblePadding.w);

            public Rect Bounds(float cellWidth, float cellHeight)
            {
                var pixels = VisiblePixels;
                float size = Mathf.Min(cellWidth, cellHeight);
                float visibleHeight = height * size / cellHeight;
                float visibleWidth = height * pixels.width / pixels.height * size / cellWidth;
                return new Rect(foot.x - visibleWidth * .5f, foot.y, visibleWidth, visibleHeight);
            }

            internal void Validate(FortLayout layout)
            {
                if (!sprite || !float.IsFinite(height) || height <= 0 || !float.IsFinite(foot.x) || !float.IsFinite(foot.y) ||
                    (anchor != Anchor.Floor && anchor != Anchor.Wall))
                    throw new ArgumentException("Check sprite, height, position and anchor.");
                var pixels = VisiblePixels;
                if (!(pixels.xMin >= 0 && pixels.yMin >= 0 && pixels.xMax <= sprite.rect.width &&
                    pixels.yMax <= sprite.rect.height && pixels.width > 0 && pixels.height > 0))
                    throw new ArgumentException("Visible pixel rectangle is empty or outside the sprite.");
                var bounds = Bounds(1, 1);
                if (!(bounds.xMin >= 0 && bounds.xMax <= layout.Width && bounds.yMin >= 0 && bounds.yMax <= layout.Height))
                    throw new ArgumentException("Sprite extends outside the site.");
                int bottom = Mathf.FloorToInt(bounds.yMin);
                if (anchor == Anchor.Floor && foot.y != bottom)
                    throw new ArgumentException("Floor decoration needs its visible base on a floor.");
                for (int x = Mathf.FloorToInt(bounds.xMin); x < Mathf.CeilToInt(bounds.xMax); x++)
                {
                    if (anchor == Anchor.Floor && !layout.IsFloor(new CellCoord(x, bottom)))
                        throw new ArgumentException("Floor decoration needs support under its entire base.");
                    for (int y = bottom; y < Mathf.CeilToInt(bounds.yMax); y++)
                    {
                        if (!layout.TryGetCell(new CellCoord(x, y), out var cell) || cell.Area != CellArea.Interior)
                            throw new ArgumentException($"Sprite crosses the room shell at ({x},{y}).");
                        if (y > bottom && layout.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)).Kind != BoundaryKind.Open)
                            throw new ArgumentException($"Sprite crosses a floor or ceiling at ({x},{y}).");
                    }
                }
                const float halfWall = 1f / 6f;
                for (int y = bottom; y < Mathf.CeilToInt(bounds.yMax); y++)
                for (int x = Mathf.CeilToInt(bounds.xMin - halfWall); x <= Mathf.FloorToInt(bounds.xMax + halfWall); x++)
                    if (layout.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical)).Kind == BoundaryKind.Wall)
                        throw new ArgumentException($"Sprite overlaps the wall at ({x},{y}).");
                foreach (var gate in layout.Gates)
                {
                    int gateX = Math.Max(gate.Outside.X, gate.Inside.X);
                    int gateTop = gate.Inside.Y + 1;
                    while (gateTop < layout.Height &&
                        layout.TryGetCell(new CellCoord(gate.Inside.X, gateTop), out var above) && above.Area == CellArea.Interior &&
                        layout.GetBoundary(new BoundaryCoord(gate.Inside.X, gateTop, BoundaryAxis.Horizontal)).Kind == BoundaryKind.Open)
                        gateTop++;
                    if (bounds.Overlaps(Rect.MinMaxRect(gateX - .5f, gate.Inside.Y, gateX + .5f, gateTop)))
                        throw new ArgumentException("Sprite overlaps gate opening " + gate.Id + ".");
                }
            }


        }

        [SerializeField] private Decoration[] decorations = Array.Empty<Decoration>();
        public ReadOnlySpan<Decoration> Decorations => decorations;

        // Called before creating the destination view, using its actual cell geometry.
        public void ValidateAppearance(FortLayout layout, float cellWidth, float cellHeight)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (!(cellWidth > 0) || !(cellHeight > 0) || !float.IsFinite(cellWidth) || !float.IsFinite(cellHeight))
                throw new ArgumentException("Appearance requires finite positive cell dimensions.");
            var palette = Appearance;
            foreach (var decoration in decorations)
            {
                var bounds = decoration.Bounds(cellWidth, cellHeight);
                foreach (var stair in layout.Stairs)
                    if (bounds.Overlaps(palette.StairLandingBounds(stair.From.X, stair.From.Y, cellWidth, cellHeight)) ||
                        bounds.Overlaps(palette.StairLandingBounds(stair.To.X, stair.To.Y, cellWidth, cellHeight)))
                        throw new ArgumentException($"Decoration on {name} overlaps stair landing {stair.Id}.");
            }
        }

        private void ValidateDecorations(FortLayout layout)
        {
            if (decorations == null) throw new ArgumentException("Missing decorations array on " + name);
            for (int i = 0; i < decorations.Length; i++)
            {
                try { decorations[i].Validate(layout); }
                catch (ArgumentException e)
                {
                    throw new ArgumentException($"Invalid decoration {i} on {name}. {e.Message}", e);
                }
            }
        }
    }
}
