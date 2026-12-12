#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCommissionedLines
    {
        public const int LineCount = 10, OrderCount = LineCount * 11;
        private const int WaterLoad = 48, RequiredMeals = 8;
        private const int Tank = 0, Pipe = 1, Processor = 2, Belt1 = 3, Belt2 = 4, Belt3 = 5,
            Store = 6, Generator = 7, Wire1 = 8, Wire2 = 9, Lamp = 10;
        private static readonly (string name, string definition, int x, int y)[] Parts =
        {
            ("source-tank", "source-tank", 0, 0), ("pipe", "pipe", 1, 0), ("processor", "processor", 2, 0),
            ("belt-1", "belt", 3, 0), ("belt-2", "belt", 4, 0), ("belt-3", "belt", 5, 0),
            ("warehouse", "warehouse", 6, 0), ("generator", "generator", 0, -1), ("wire-1", "wire", 1, -1),
            ("wire-2", "wire", 2, -1), ("lamp", "lamp", 3, -1)
        };

        [Serializable] public sealed class LineRow
        {
            public int line, builtParts, waterLoaded, tankWater, pipeWater, processorWater, waterConsumed;
            public int storedMeals, beltMeals, processorMeals, beltSeenMask;
            public long producedMeals;
            public float processorPower, lampPower;
            public double commissionedGameSeconds = -1, firstReceiptGameSeconds = -1, secondReceiptGameSeconds = -1;
            public bool powerConnected, powerIsolated, transportConnected, pipeWaterSeen, materialsConserved = true, functional;
            internal LineRow Copy() => (LineRow)MemberwiseClone();
        }

        [Serializable] public sealed class Report
        {
            public bool functional;
            public int functionalLines;
            public LineRow[] lines;
        }

        private sealed class Line
        {
            internal readonly FacilitySnapshot[] nodes = new FacilitySnapshot[Parts.Length];
            internal readonly string[] ids = new string[Parts.Length];
            internal readonly LineRow row;
            internal Line(int index)
            {
                row = new LineRow { line = index };
                for (int i = 0; i < Parts.Length; i++) ids[i] = Id(index, Parts[i].name);
            }

            internal void Refresh(FacilitySystem facilities)
            {
                row.builtParts = 0;
                for (int i = 0; i < Parts.Length; i++)
                    if (facilities.TryGetSnapshot(ids[i], out nodes[i]) && nodes[i].Definition.Id == Parts[i].definition)
                        row.builtParts++;
                bool Connects(int from, PortMedium medium, int side, int to) =>
                    facilities.TryGetConnectedSnapshot(ids[from], medium, side, out var neighbour) && neighbour.Id == ids[to];
                bool built = row.builtParts == Parts.Length;
                row.powerConnected = built && Connects(Generator, PortMedium.Power, 0, Wire1)
                    && Connects(Wire1, PortMedium.Power, 0, Wire2)
                    && Connects(Wire2, PortMedium.Power, 1, Processor)
                    && Connects(Wire2, PortMedium.Power, 0, Lamp);
                row.powerIsolated = built;
                if (built)
                {
                    foreach (var node in nodes)
                    for (int side = 0; side < 4; side++)
                    {
                        if (facilities.TryGetConnectedSnapshot(node.Id, PortMedium.Power, side, out var neighbour)
                            && Array.IndexOf(ids, neighbour.Id) < 0) row.powerIsolated = false;
                    }
                }
                row.transportConnected = built && Connects(Tank, PortMedium.Pipe, 0, Pipe)
                    && Connects(Pipe, PortMedium.Pipe, 0, Processor)
                    && Connects(Processor, PortMedium.Belt, 0, Belt1)
                    && Connects(Belt1, PortMedium.Belt, 0, Belt2)
                    && Connects(Belt2, PortMedium.Belt, 0, Belt3)
                    && Connects(Belt3, PortMedium.Belt, 0, Store);
            }

            internal void Observe(FacilitySystem facilities, double seconds)
            {
                row.functional = false;
                if (!row.transportConnected || !row.powerConnected || !row.powerIsolated) return;
                for (int i = 0; i < Parts.Length; i++)
                    if (!facilities.TryGetSnapshot(ids[i], out nodes[i])) throw new InvalidOperationException("Missing facility: " + ids[i]);
                row.processorPower = nodes[Processor].PowerFraction;
                row.lampPower = nodes[Lamp].PowerFraction;
                if (row.waterLoaded == 0)
                {
                    if (row.processorPower <= 0 || row.lampPower <= 0) return;
                    if (!facilities.TryFillFluid(ids[Tank], "water", WaterLoad))
                        throw new InvalidOperationException("Could not commission " + ids[Tank]);
                    if (!facilities.TryGetSnapshot(ids[Tank], out nodes[Tank])) throw new InvalidOperationException("Missing tank: " + ids[Tank]);
                    row.waterLoaded = WaterLoad;
                    row.commissionedGameSeconds = seconds;
                }

                row.tankWater = nodes[Tank].FluidUnits;
                row.pipeWater = nodes[Pipe].FluidUnits;
                row.processorWater = nodes[Processor].FluidUnits;
                row.pipeWaterSeen |= row.pipeWater > 0 && nodes[Pipe].FluidKind == "water";
                row.waterConsumed = WaterLoad - row.tankWater - row.pipeWater - row.processorWater;
                row.beltMeals = 0;
                for (int i = Belt1; i <= Belt3; i++)
                {
                    int meals = nodes[i].Inventory.Count("meal");
                    row.beltMeals += meals;
                    if (meals > 0) row.beltSeenMask |= 1 << (i - Belt1);
                }
                int stored = nodes[Store].Inventory.Count("meal");
                if (stored > row.storedMeals)
                {
                    if (row.firstReceiptGameSeconds < 0) row.firstReceiptGameSeconds = seconds;
                    else if (row.secondReceiptGameSeconds < 0) row.secondReceiptGameSeconds = seconds;
                }
                row.storedMeals = stored;
                row.processorMeals = nodes[Processor].Inventory.Count("meal");
                row.producedMeals = nodes[Processor].UnitsDispatched + row.processorMeals;
                // Each completed recipe consumes one water. Meals can only occupy these five inventories.
                row.materialsConserved &= row.waterConsumed == row.producedMeals &&
                    row.producedMeals == row.processorMeals + row.beltMeals + row.storedMeals;
                row.functional = row.materialsConserved && row.processorPower > 0 && row.lampPower > 0 && row.pipeWaterSeen &&
                    row.beltSeenMask == 7 && row.secondReceiptGameSeconds >= 0 && stored >= RequiredMeals;
            }
        }

        private readonly Line[] lines = new Line[LineCount];
        private long layoutRevision = -1, lastStep = -1;
        public bool Functional { get; private set; }
        public GridCommissionedLines()
        {
            for (int i = 0; i < lines.Length; i++) lines[i] = new Line(i);
        }

        public static CellCoord Anchor(int line)
        {
            int floorPair = line / 2;
            bool west = (line & 1) == 0;
            int x = (floorPair & 1) == 0 ? (west ? 4 : 13) : (west ? 1 : 16);
            return new CellCoord(x, 15 + 2 * floorPair);
        }
        public static string Id(int line, string part) => $"crowd-site-line-{line}-{part}";
        public bool IsCommissioned(int line) => lines[line].row.waterLoaded > 0;

        internal static void PlaceOrders(GridWorld world)
        {
            for (int line = 0; line < LineCount; line++)
            {
                var anchor = Anchor(line);
                foreach (var part in Parts)
                {
                    var cell = new CellCoord(anchor.X + part.x, anchor.Y + part.y);
                    string id = Id(line, part.name);
                    if (!world.Construction.TryStart(id, part.definition, cell, 0, out var error))
                        throw new InvalidOperationException($"Commissioning order {id} at {cell}: {error}");
                }
            }
        }

        public void Observe(GridWorld world)
        {
            var facilities = world.Facilities;
            long step = world.CompletedWorkSteps;
            bool layoutChanged = layoutRevision != facilities.LayoutRevision;
            if (lastStep == step && !layoutChanged) return;
            lastStep = step;
            layoutRevision = facilities.LayoutRevision;
            Functional = true;
            foreach (var line in lines)
            {
                if (layoutChanged) line.Refresh(facilities);
                line.Observe(facilities, facilities.SimulatedSeconds);
                Functional &= line.row.functional;
            }
        }

        public Report Snapshot()
        {
            var report = new Report { functional = Functional, lines = new LineRow[LineCount] };
            for (int i = 0; i < lines.Length; i++)
            {
                report.lines[i] = lines[i].row.Copy();
                if (report.lines[i].functional) report.functionalLines++;
            }
            return report;
        }
    }
}
#endif
