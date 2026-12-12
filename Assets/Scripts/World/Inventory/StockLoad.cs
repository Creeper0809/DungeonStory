using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    // Values published to a recipe or a receiver are read-only. Only live pickup claims can grow.
    public struct StockLoad
    {
        private (string item, int units) first;
        private List<(string item, int units)> additional;
        public int TotalUnits { get; private set; }
        public int StackCount => first.item == null ? 0 : 1 + (additional?.Count ?? 0);

        public static StockLoad FromRequirements<T>(IReadOnlyList<T> rows, Func<T, (string item, int units)> read)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            if (read == null) throw new ArgumentNullException(nameof(read));
            var result = new StockLoad();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = read(rows[i]);
                if (string.IsNullOrWhiteSpace(row.item) || row.units <= 0)
                    throw new ArgumentException("Invalid stock requirement.", nameof(rows));
                result.Add(row.item, row.units);
            }
            return result;
        }

        public (string item, int units) StackAt(int index)
        {
            if (index == 0 && first.item != null) return first;
            if (additional == null) throw new ArgumentOutOfRangeException(nameof(index));
            return additional[index - 1];
        }

        internal int UnitsOf(string item)
        {
            if (first.item == item) return first.units;
            if (additional != null)
                for (int i = 0; i < additional.Count; i++)
                    if (additional[i].item == item) return additional[i].units;
            return 0;
        }

        internal void Add(string item, int units)
        {
            TotalUnits = checked(TotalUnits + units);
            if (first.item == null) { first = (item, units); return; }
            if (first.item == item) { first.units = checked(first.units + units); return; }
            additional ??= new List<(string item, int units)>();
            for (int i = 0; i < additional.Count; i++)
            {
                var row = additional[i];
                if (row.item != item) continue;
                additional[i] = (item, checked(row.units + units));
                return;
            }
            additional.Add((item, units));
        }
    }
}
