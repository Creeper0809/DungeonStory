using System;

namespace DungeonStory.World.WorldMap
{
    // Region geometry is shared by generation, checkpoint validation and map projection.
    public readonly struct HexRegionArea
    {
        public int Radius { get; }
        public int HalfColumns { get; }
        public int HalfRows { get; }
        public bool IsRectangular => HalfColumns > 0;
        internal int CellCount => checked((int)(IsRectangular
            ? (2L * HalfColumns + 1) * (2L * HalfRows + 1)
            : 1L + 3L * Radius * (Radius + 1L)));

        private HexRegionArea(int radius, int columns, int rows)
        { Radius = radius; HalfColumns = columns; HalfRows = rows; }

        public static HexRegionArea Hexagon(int radius)
        {
            HexValidation.Shape(radius, 1, 1);
            return new HexRegionArea(radius, 0, 0);
        }

        public static HexRegionArea Rectangle(int halfColumns, int halfRows)
        {
            if (halfColumns < 1 || halfRows < 1 ||
                (2L * halfColumns + 1) > int.MaxValue / (2L * halfRows + 1))
                throw new ArgumentOutOfRangeException(nameof(halfColumns), "Invalid rectangular region dimensions.");
            int radius = Math.Max(halfRows, halfColumns + (halfRows + 1) / 2);
            HexValidation.Shape(radius, 1, 1);
            return new HexRegionArea(radius, halfColumns, halfRows);
        }

        internal bool Contains(HexCoord coord)
        {
            if (!IsRectangular) return Math.Abs((long)coord.Q) <= Radius && Math.Abs((long)coord.R) <= Radius && Math.Abs((long)coord.Q + coord.R) <= Radius;
            long column = coord.Q + ((long)coord.R - (coord.R & 1)) / 2;
            return Math.Abs(column) <= HalfColumns && Math.Abs((long)coord.R) <= HalfRows;
        }

        internal HexCoord[] Coordinates()
        {
            var result = new HexCoord[CellCount]; int index = 0;
            if (IsRectangular)
            {
                for (int row = -HalfRows; row <= HalfRows; row++)
                    for (int column = -HalfColumns; column <= HalfColumns; column++)
                        result[index++] = new HexCoord(column - (row - (row & 1)) / 2, row);
            }
            else
                for (int q = -Radius; q <= Radius; q++)
                    for (int r = Math.Max(-Radius, -q - Radius); r <= Math.Min(Radius, -q + Radius); r++)
                        result[index++] = new HexCoord(q, r);
            return result;
        }
    }
}
