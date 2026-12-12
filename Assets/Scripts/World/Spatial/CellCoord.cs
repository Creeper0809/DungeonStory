using System;

namespace DungeonStory.World.Spatial
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public readonly struct CellCoord : IEquatable<CellCoord>
    {
        public int X { get; }
        public int Y { get; }
        public CellCoord(int x, int y) { X = x; Y = y; }
        public bool Equals(CellCoord other) => X == other.X && Y == other.Y;
        public override bool Equals(object obj) => obj is CellCoord other && Equals(other);
        public override int GetHashCode() => unchecked((X * 397) ^ Y);
        public static bool operator ==(CellCoord left, CellCoord right) => left.Equals(right);
        public static bool operator !=(CellCoord left, CellCoord right) => !left.Equals(right);
        public override string ToString() => $"({X}, {Y})";
    }

    // The one identity of the local settlement grid. Loose items, weapon engagements and contact
    // transmission use it to tell the local grid apart from remote fortresses and battlefields.
    // Multiple local settlements are outside the current game rules.
    public static class WorldSites
    {
        public const string Local = "home";
    }
}
