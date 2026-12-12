using DungeonStory.World.WorldMap;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    internal readonly struct CampaignMapProjection
    {
        internal static readonly Vector2 LegacyHome = new(.16f, .72f), LegacyCapital = new(.86f, .26f);
        private readonly Rect viewport;
        private readonly Vector2 origin;
        private readonly float columnStep, rowStep;
        internal float CellSize { get; }

        internal CampaignMapProjection(HexWorld region, Rect viewport) : this(region.Radius, viewport)
        {
            if (!region.Area.IsRectangular) return;
            // Cover the viewport with actual cells; only partial border cells are clipped.
            CellSize = Mathf.Max(viewport.width / (Mathf.Sqrt(3) * 2 * region.Area.HalfColumns),
                viewport.height / (3 * region.Area.HalfRows - 1));
            columnStep = Mathf.Sqrt(3) * CellSize;
            rowStep = CellSize * 1.5f;
            origin = viewport.center - new Vector2(columnStep * .25f, 0);
        }

        internal CampaignMapProjection(int radius, Rect viewport)
        {
            this.viewport = viewport;
            var anchorArea = Rect.MinMaxRect(
                viewport.xMin + viewport.width * .04f, viewport.yMin + viewport.height * .09f,
                viewport.xMax - viewport.width * .04f, viewport.yMax - viewport.height * .18f);
            origin = anchorArea.center;
            CellSize = Mathf.Max(0, Mathf.Min(anchorArea.width / (Mathf.Sqrt(3) * (2 * radius + 1)),
                anchorArea.height / (3 * radius + 2)));
            columnStep = Mathf.Sqrt(3) * CellSize;
            rowStep = CellSize * 1.5f;
        }

        internal Vector2 Center(HexCoord cell) =>
            origin + new Vector2(Mathf.Sqrt(3) * (cell.Q + cell.R * .5f), cell.R * 1.5f) * CellSize;

        internal bool TryCell(Vector2 point, out HexCoord cell)
        {
            cell = default;
            if (CellSize <= 0 || !viewport.Contains(point)) return false;
            var local = (point - origin) / CellSize;
            float q = local.x / Mathf.Sqrt(3) - local.y / 3, r = local.y * 2 / 3;
            float x = q, z = r, y = -x - z;
            int rx = Mathf.RoundToInt(x), ry = Mathf.RoundToInt(y), rz = Mathf.RoundToInt(z);
            float dx = Mathf.Abs(rx - x), dy = Mathf.Abs(ry - y), dz = Mathf.Abs(rz - z);
            if (dx > dy && dx > dz) rx = -ry - rz;
            else if (dy <= dz) rz = -rx - ry;
            cell = new HexCoord(rx, rz);
            return true;
        }

        internal (int first, int last) VisibleRows => CellSize <= 0 ? (0, -1) :
            (Mathf.CeilToInt((viewport.yMin - origin.y - CellSize) / rowStep),
             Mathf.FloorToInt((viewport.yMax - origin.y + CellSize) / rowStep));

        internal (int first, int last) VisibleColumns(int row) => CellSize <= 0 ? (0, -1) :
            (Mathf.CeilToInt((viewport.xMin - origin.x - columnStep * .5f) / columnStep - row * .5f),
             Mathf.FloorToInt((viewport.xMax - origin.x + columnStep * .5f) / columnStep - row * .5f));
    }
}
