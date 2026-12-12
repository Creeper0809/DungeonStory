using System;
using UnityEngine;

namespace DungeonStory.World.Spatial
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public sealed class GridCoordinates
    {
        private readonly Matrix4x4 localToWorld;
        private readonly Matrix4x4 worldToLocal;
        public float CellWidth { get; }
        public float CellHeight { get; }
        public Matrix4x4 CellToWorld { get; }
        public Vector3 Origin => localToWorld.MultiplyPoint3x4(Vector3.zero);
        public Vector3 Normal { get; }

        public GridCoordinates(float cellWidth, float cellHeight, Matrix4x4 localToWorld)
        {
            if (!Finite(cellWidth) || cellWidth <= 0) throw new ArgumentOutOfRangeException(nameof(cellWidth));
            if (!Finite(cellHeight) || cellHeight <= 0) throw new ArgumentOutOfRangeException(nameof(cellHeight));
            for (int i = 0; i < 16; i++)
                if (!Finite(localToWorld[i])) throw new ArgumentException("Non-finite transform.");
            if (!localToWorld.ValidTRS())
                throw new ArgumentException("Grid requires an invertible TRS transform.", nameof(localToWorld));
            CellWidth = cellWidth;
            CellHeight = cellHeight;
            this.localToWorld = localToWorld;
            CellToWorld = localToWorld * Matrix4x4.Scale(new Vector3(cellWidth, cellHeight, 1));
            worldToLocal = localToWorld.inverse;
            for (int i = 0; i < 16; i++)
                if (!Finite(worldToLocal[i]) || !Finite(CellToWorld[i]))
                    throw new ArgumentException("Grid transform exceeds the coordinate range.", nameof(localToWorld));
            // The third row of the inverse is perpendicular to both world-space cell axes.
            var normal = new Vector3(worldToLocal.m20, worldToLocal.m21, worldToLocal.m22);
            double length = Math.Sqrt((double)normal.x * normal.x + (double)normal.y * normal.y + (double)normal.z * normal.z);
            if (length == 0 || worldToLocal.m33 == 0)
                throw new ArgumentException("Grid requires an invertible TRS transform.", nameof(localToWorld));
            Normal = new Vector3((float)(normal.x / length), (float)(normal.y / length), (float)(normal.z / length));
        }

        public CellCoord WorldToCell(Vector3 worldPoint)
        {
            if (!Finite(worldPoint.x) || !Finite(worldPoint.y) || !Finite(worldPoint.z))
                throw new ArgumentOutOfRangeException(nameof(worldPoint));
            Vector3 local = worldToLocal.MultiplyPoint3x4(worldPoint);
            double x = Math.Floor((double)local.x / CellWidth);
            double floor = Math.Floor((double)local.y / CellHeight);
            if (!(x >= int.MinValue && x <= int.MaxValue && floor >= int.MinValue && floor <= int.MaxValue))
                throw new ArgumentOutOfRangeException(nameof(worldPoint));
            return new CellCoord((int)x, (int)floor);
        }

        public Vector3 GetCellOriginWorld(CellCoord cell) => WorldPoint(cell.X, cell.Y);
        public Vector3 GetCellCenterWorld(CellCoord cell) => WorldPoint(cell.X + .5f, cell.Y + .5f);
        private Vector3 WorldPoint(float x, float y)
        {
            Vector3 point = CellToWorld.MultiplyPoint3x4(new Vector3(x, y, 0));
            if (!Finite(point.x) || !Finite(point.y) || !Finite(point.z))
                throw new ArgumentOutOfRangeException("cell", "Cell position exceeds the world coordinate range.");
            return point;
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
