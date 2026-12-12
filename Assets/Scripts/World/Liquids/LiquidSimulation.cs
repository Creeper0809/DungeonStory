using System;
using System.Collections;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Liquids
{
    public sealed class LiquidSimulation : ILiquidPollutionTransfer, ITraversalMedium, IEnvironmentModule, IEnvironmentCheckpoint
    {
        // Published channel identity; its value is the total depth of every registered liquid.
        public const string DepthChannel = "water.depth", ModuleId = "liquids";
        private static readonly IReadOnlyList<EnvironmentChannelDefinition> channels = Array.AsReadOnly(new[] {
            new EnvironmentChannelDefinition(DepthChannel, "수심", "칸", 0, 1) });
        private readonly WorldGrid grid;
        private readonly int[] volumes, kinds, wet, wetSlot, queue, visited, flowOrder, exchanged;
        private readonly Dictionary<string, int> materialIndices = new(StringComparer.Ordinal);
        private int exchangeStep;
        private readonly double[] pollution;
        private readonly List<CellCoord> polluted = new();
        public IReadOnlyList<CellCoord> PollutedCells { get; }
        public double TotalPollutionMass { get; private set; }
        public double ImportedPollutionMass { get; private set; }
        public double ExportedPollutionMass { get; private set; }
        private int wetCount, visit;
        private bool needsFlow, transferring;
        public LiquidDefinition Definition { get; }
        public ILiquidQuery Query { get; }
        public IReadOnlyList<CellCoord> OccupiedCells { get; }
        public IReadOnlyList<LiquidMaterialDefinition> Materials => Definition.Materials;
        public string FluidAt(CellCoord cell) => grid.Contains(cell) && kinds[Index(cell)] >= 0 ? Materials[kinds[Index(cell)]].FluidKind : null;
        public bool TryReadMaterial(string fluidKind, out LiquidMaterialDefinition material)
        {
            if (fluidKind != null && materialIndices.TryGetValue(fluidKind, out int index)) { material = Materials[index]; return true; }
            material = null; return false;
        }
        public int CapacityPerCell => Definition.CapacityPerCell;
        public long Revision { get; private set; }
        public long TraversalRevision { get; private set; }
        public long TotalUnits { get; private set; }
        public long ImportedUnits { get; private set; }
        public long ExportedUnits { get; private set; }
        public string Id => ModuleId;
        public IReadOnlyList<EnvironmentChannelDefinition> Channels => channels;
        public BoundaryImpact TopologyDependencies => BoundaryImpact.Liquid;
        public double StepSeconds => Definition.StepSeconds;

        public LiquidSimulation(WorldGrid grid, LiquidDefinition definition, IReadOnlyList<LiquidCellVolume> initial = null)
        {
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            OccupiedCells = new OccupiedCellView(this);
            Query = new ReadOnlyQuery(this);
            PollutedCells = polluted.AsReadOnly();
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            for (int i = 0; i < Materials.Count; i++) materialIndices.Add(Materials[i].FluidKind, i);
            int count = checked(grid.Width * grid.Height);
            pollution = new double[count];
            kinds = new int[count]; Array.Fill(kinds, -1); flowOrder = new int[count]; exchanged = new int[count];
            volumes = new int[count]; wet = new int[count]; wetSlot = new int[count];
            queue = new int[count]; visited = new int[count]; Array.Fill(wetSlot, -1);
            if (initial == null) return;
            var seen = new HashSet<CellCoord>();
            foreach (var value in initial)
            {
                if (value.FluidKind == null || !materialIndices.TryGetValue(value.FluidKind, out int material) || !seen.Add(value.Cell) || value.Units <= 0 || value.Units > CapacityPerCell || !CanContain(value.Cell))
                    throw new ArgumentException("Invalid or duplicate initial liquid cell: " + value.Cell);
                Set(Index(value.Cell), value.Units, material); TotalUnits += value.Units;
            }
        }
        public int UnitsAt(CellCoord cell) => grid.Contains(cell) ? volumes[Index(cell)] : 0;
        public float DepthAt(CellCoord cell) => (float)UnitsAt(cell) / CapacityPerCell;
        public int DepositCapacity(CellCoord cell, string fluidKind) =>
            fluidKind != null && materialIndices.TryGetValue(fluidKind, out int kind) && CanContain(cell) &&
            (kinds[Index(cell)] < 0 || kinds[Index(cell)] == kind) ? CapacityPerCell - volumes[Index(cell)] : 0;
        private bool CanContain(CellCoord cell) => grid.TryGetCell(cell, out var data) && data.Area != CellArea.Blocked;
        private int Index(CellCoord cell) => cell.Y * grid.Width + cell.X;
        private CellCoord Cell(int index) => new CellCoord(index % grid.Width, index / grid.Width);

        public double PollutionMassAt(CellCoord cell) => grid.Contains(cell) ? pollution[Index(cell)] : 0;
        public double PollutionConcentrationAt(CellCoord cell) => UnitsAt(cell) > 0 ? PollutionMassAt(cell) / UnitsAt(cell) : 0;
        private void SetPollution(int index, double mass)
        {
            double before = pollution[index];
            if (before == mass) return;
            if (before == 0 && mass > 0) polluted.Add(Cell(index));
            else if (before > 0 && mass == 0) polluted.Remove(Cell(index));
            pollution[index] = mass; Revision++;
        }
        public bool TryAddPollution(CellCoord cell, double mass)
        {
            RequireIdle();
            if (!CanContain(cell) || !double.IsFinite(mass) || mass <= 0 ||
                !double.IsFinite(PollutionMassAt(cell) + mass) || !double.IsFinite(TotalPollutionMass + mass)) return false;
            SetPollution(Index(cell), PollutionMassAt(cell) + mass);
            TotalPollutionMass += mass; ImportedPollutionMass += mass; return true;
        }
        public bool TryRemovePollution(CellCoord cell, double mass)
        {
            RequireIdle();
            if (!double.IsFinite(mass) || mass <= 0 || mass > PollutionMassAt(cell)) return false;
            SetPollution(Index(cell), PollutionMassAt(cell) - mass);
            TotalPollutionMass -= mass; ExportedPollutionMass += mass; return true;
        }
        public bool TryRemovePollution(CellCoord cell, double mass, Func<bool> receiverCommit)
        {
            RequireIdle();
            if (receiverCommit == null) throw new ArgumentNullException(nameof(receiverCommit));
            if (!double.IsFinite(mass) || mass <= 0 || mass > PollutionMassAt(cell)) return false;
            transferring = true;
            try
            {
                if (!receiverCommit()) return false;
                SetPollution(Index(cell), PollutionMassAt(cell) - mass);
                TotalPollutionMass -= mass; ExportedPollutionMass += mass; return true;
            }
            finally { transferring = false; }
        }
        public bool TryDeposit(CellCoord cell, string fluidKind, int units) => TryDeposit(cell, fluidKind, units, 0);
        public bool TryDeposit(CellCoord cell, string fluidKind, int units, double pollutionMass)
        {
            RequireIdle();
            if (!double.IsFinite(pollutionMass) || pollutionMass < 0 || units <= 0 || units > DepositCapacity(cell, fluidKind) ||
                !double.IsFinite(PollutionMassAt(cell) + pollutionMass) || !double.IsFinite(TotalPollutionMass + pollutionMass)) return false;
            Set(Index(cell), volumes[Index(cell)] + units, materialIndices[fluidKind]); TotalUnits += units; ImportedUnits += units;
            if (pollutionMass > 0) { SetPollution(Index(cell), PollutionMassAt(cell) + pollutionMass);
                TotalPollutionMass += pollutionMass; ImportedPollutionMass += pollutionMass; }
            return true;
        }
        public bool TryWithdraw(CellCoord cell, string expectedFluid, int units, Func<bool> receiverCommit)
        {
            if (receiverCommit == null) throw new ArgumentNullException(nameof(receiverCommit));
            return Withdraw(cell, expectedFluid, units, receiverCommit, null);
        }
        public bool TryWithdraw(CellCoord cell, string expectedFluid, int units, Func<double, bool> receiverCommit)
        {
            if (receiverCommit == null) throw new ArgumentNullException(nameof(receiverCommit));
            return Withdraw(cell, expectedFluid, units, null, receiverCommit);
        }
        private bool Withdraw(CellCoord cell, string expectedFluid, int units, Func<bool> receive, Func<double, bool> receivePollution)
        {
            RequireIdle();
            if (expectedFluid == null || FluidAt(cell) != expectedFluid || units <= 0 || units > UnitsAt(cell)) return false;
            int index = Index(cell);
            double mass = units == volumes[index] ? pollution[index] : pollution[index] * ((double)units / volumes[index]);
            transferring = true;
            try
            {
                if (!(receivePollution != null ? receivePollution(mass) : receive())) return false;
                SetPollution(index, pollution[index] - mass); TotalPollutionMass -= mass; ExportedPollutionMass += mass;
                Set(index, volumes[index] - units); TotalUnits -= units; ExportedUnits += units; return true;
            }
            finally { transferring = false; }
        }
        public bool TryMove(CellCoord source, CellCoord destination, int units)
        {
            RequireIdle();
            if (source.Equals(destination) || units <= 0 || units > UnitsAt(source) || units > DepositCapacity(destination, FluidAt(source))) return false;
            Transfer(Index(source), Index(destination), units); return true;
        }
        public bool TryDisplace(CellCoord source)
        {
            RequireIdle();
            if (!CanContain(source)) return false;
            int from = Index(source), remaining = volumes[from];
            if (remaining == 0) return true;
            if (++visit == int.MaxValue) { Array.Clear(visited, 0, visited.Length); visit = 1; }
            int count = 1, cursor = 0;
            queue[0] = from; visited[from] = visit;
            // Reserve capacity by observation before making any authoritative change.
            // Full cells transmit displacement pressure through the same open boundaries as flow.
            while (cursor < count && remaining > 0)
            {
                int current = queue[cursor++];
                if (current != from) remaining -= Math.Min(remaining, CapacityPerCell - volumes[current]);
                if (remaining == 0) break;
                var cell = Cell(current);
                EnqueueDisplacement(new CellCoord(cell.X, cell.Y + 1), new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal), kinds[from], ref count);
                EnqueueDisplacement(new CellCoord(cell.X - 1, cell.Y), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical), kinds[from], ref count);
                EnqueueDisplacement(new CellCoord(cell.X + 1, cell.Y), new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical), kinds[from], ref count);
                EnqueueDisplacement(new CellCoord(cell.X, cell.Y - 1), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal), kinds[from], ref count);
            }
            if (remaining > 0) return false;
            for (int i = 1; i < cursor && volumes[from] > 0; i++)
            {
                int to = queue[i], units = Math.Min(volumes[from], CapacityPerCell - volumes[to]);
                if (units > 0) Transfer(from, to, units);
            }
            return true;
        }
        private void EnqueueDisplacement(CellCoord neighbor, BoundaryCoord edge, int material, ref int count)
        {
            if (!CanContain(neighbor) || !grid.GetBoundary(edge).TransmitsLiquid) return;
            int next = Index(neighbor);
            if (visited[next] == visit || kinds[next] >= 0 && kinds[next] != material) return;
            visited[next] = visit; queue[count++] = next;
        }
        private void RequireIdle()
        { if (transferring) throw new InvalidOperationException("Cannot mutate or checkpoint a liquid source during transfer."); }
        private void Transfer(int from, int to, int units)
        {
            double mass = units == volumes[from] ? pollution[from] : pollution[from] * ((double)units / volumes[from]);
            SetPollution(from, pollution[from] - mass); SetPollution(to, pollution[to] + mass);
            int kind = kinds[from];
            Set(from, volumes[from] - units); Set(to, volumes[to] + units, kind);
        }
        private int Band(int units) => units == 0 ? 0 :
            (long)units * 100 < (long)CapacityPerCell * ITraversalMedium.WadingDepthPercent ? 1 :
            (long)units * 100 < (long)CapacityPerCell * 65 ? 2 :
            (long)units * 100 < (long)CapacityPerCell * 99 ? 3 : 4;
        private void Set(int index, int units, int material = -1)
        {
            int before = volumes[index];
            int nextKind = units == 0 ? -1 : material >= 0 ? material : kinds[index];
            if (before == units && kinds[index] == nextKind) return;
            if (Band(before) != Band(units) || kinds[index] != nextKind) TraversalRevision++;
            if (before == 0 && units > 0) { wetSlot[index] = wetCount; wet[wetCount++] = index; }
            else if (before > 0 && units == 0)
            {
                int slot = wetSlot[index], last = wet[--wetCount]; wet[slot] = last; wetSlot[last] = slot; wetSlot[index] = -1;
            }
            volumes[index] = units; kinds[index] = nextKind; Revision++; needsFlow = true;
        }
        public long GetChannelRevision(string channel) => channel == DepthChannel ? Revision : 0;
        public bool TrySample(string channel, CellCoord cell, out float value)
        { value = DepthAt(cell); return channel == DepthChannel && grid.Contains(cell); }
        public void ValidateSource(EnvironmentSource source)
        { throw new ArgumentException("Liquid input requires an exact volume transfer, not an environment emission."); }
        public void Accumulate(double seconds, EnvironmentStepInputs inputs) { }
        public void TopologyChanged(GridChange change, RoomChange rooms)
        { RequireIdle(); needsFlow = true; TraversalRevision++; }

        public void Step(double seconds)
        {
            RequireIdle();
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (!needsFlow || wetCount == 0 || seconds == 0) return;
            needsFlow = false;
            int orderedCount = wetCount;
            Array.Copy(wet, flowOrder, orderedCount); Array.Sort(flowOrder, 0, orderedCount);
            SettleDensity(orderedCount);
            if (++visit == int.MaxValue) { Array.Clear(visited, 0, visited.Length); visit = 1; }
            int flowLimit = (int)Math.Min(CapacityPerCell, Math.Floor(Definition.FlowUnitsPerSecond * seconds));
            if (flowLimit == 0) { needsFlow = true; return; }
            // Connected wet cells transmit pressure without copying their volumes. A dry gap
            // has to fill before it transmits pressure. Per-component throughput is bounded.
            for (int slot = 0; slot < orderedCount; slot++)
            {
                int start = flowOrder[slot]; if (volumes[start] == 0 || visited[start] == visit) continue;
                int material = kinds[start];
                int count = 1, cursor = 0; queue[0] = start; visited[start] = visit;
                int donor = start, receiver = start;
                long high = Head(start), low = volumes[start] < CapacityPerCell ? high : long.MaxValue;
                while (cursor < count)
                {
                    int current = queue[cursor++]; long head = Head(current);
                    if (head > high || head == high && current < donor) { high = head; donor = current; }
                    if (volumes[current] < CapacityPerCell && (head < low || head == low && current < receiver)) { low = head; receiver = current; }
                    var cell = Cell(current);
                    Consider(new CellCoord(cell.X - 1, cell.Y), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical));
                    Consider(new CellCoord(cell.X + 1, cell.Y), new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical));
                    Consider(new CellCoord(cell.X, cell.Y - 1), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal));
                    Consider(new CellCoord(cell.X, cell.Y + 1), new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal));
                    void Consider(CellCoord neighbor, BoundaryCoord edge)
                    {
                        if (!CanContain(neighbor) || !grid.GetBoundary(edge).TransmitsLiquid) return;
                        int next = Index(neighbor);
                        if (kinds[next] >= 0 && kinds[next] != material) return;
                        long nextHead = Head(next);
                        if (volumes[next] < CapacityPerCell && (nextHead < low || nextHead == low && next < receiver)) { low = nextHead; receiver = next; }
                        if (volumes[next] == 0 || visited[next] == visit) return;
                        visited[next] = visit; queue[count++] = next;
                    }
                }
                if (donor == receiver || high <= low || high - low <= 1) continue;
                int units = (int)Math.Min(flowLimit, Math.Min(volumes[donor], Math.Min(CapacityPerCell - volumes[receiver], (high - low) / 2)));
                if (units <= 0) continue;
                Transfer(donor, receiver, units);
                visited[receiver] = visit;
            }
        }
        // Whole-parcel density relaxation is separate from same-liquid flow throughput.
        // Each cell participates at most once per step; partial mixtures never exist.
        private void SettleDensity(int orderedCount)
        {
            if (++exchangeStep == int.MaxValue) { Array.Clear(exchanged, 0, exchanged.Length); exchangeStep = 1; }
            for (int i = 0; i < orderedCount; i++)
            {
                int below = flowOrder[i], above = below + grid.Width;
                if (above >= volumes.Length || exchanged[below] == exchangeStep || exchanged[above] == exchangeStep ||
                    kinds[below] < 0 || kinds[above] < 0 || kinds[below] == kinds[above] ||
                    Materials[kinds[above]].Density <= Materials[kinds[below]].Density ||
                    !grid.GetBoundary(new BoundaryCoord(below % grid.Width, above / grid.Width, BoundaryAxis.Horizontal)).TransmitsLiquid) continue;
                int lowerKind = kinds[below], lowerUnits = volumes[below]; double lowerMass = pollution[below];
                SetPollution(below, pollution[above]); SetPollution(above, lowerMass);
                Set(below, volumes[above], kinds[above]); Set(above, lowerUnits, lowerKind);
                exchanged[below] = exchanged[above] = exchangeStep;
            }
        }
        private long Head(int index) => (long)(index / grid.Width) * CapacityPerCell + volumes[index];

        // The UI receives a distinct object so casting the query cannot recover transfer authority.
        private sealed class OccupiedCellView : IReadOnlyList<CellCoord>
        {
            private readonly LiquidSimulation owner;
            internal OccupiedCellView(LiquidSimulation owner) => this.owner = owner;
            public int Count => owner.wetCount;
            public CellCoord this[int index] => (uint)index < owner.wetCount
                ? owner.Cell(owner.wet[index]) : throw new ArgumentOutOfRangeException(nameof(index));
            public IEnumerator<CellCoord> GetEnumerator()
            { for (int i = 0; i < Count; i++) yield return this[i]; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        private sealed class ReadOnlyQuery : ILiquidPollutionQuery
        {
            private readonly LiquidSimulation owner;
            internal ReadOnlyQuery(LiquidSimulation owner) => this.owner = owner;
            public double TotalPollutionMass => owner.TotalPollutionMass;
            public IReadOnlyList<CellCoord> PollutedCells => owner.PollutedCells;
            public double PollutionMassAt(CellCoord cell) => owner.PollutionMassAt(cell);
            public double PollutionConcentrationAt(CellCoord cell) => owner.PollutionConcentrationAt(cell);
            public IReadOnlyList<LiquidMaterialDefinition> Materials => owner.Materials;
            public string FluidAt(CellCoord cell) => owner.FluidAt(cell);
            public bool TryReadMaterial(string fluidKind, out LiquidMaterialDefinition material) => owner.TryReadMaterial(fluidKind, out material);
            public int CapacityPerCell => owner.CapacityPerCell;
            public long Revision => owner.Revision;
            public long TotalUnits => owner.TotalUnits;
            public IReadOnlyList<CellCoord> OccupiedCells => owner.OccupiedCells;
            public int UnitsAt(CellCoord cell) => owner.UnitsAt(cell);
            public float DepthAt(CellCoord cell) => owner.DepthAt(cell);
            public int DepositCapacity(CellCoord cell, string fluidKind) => owner.DepositCapacity(cell, fluidKind);
        }

        [Serializable] private sealed class Saved
        {
            public int version = 3, capacity, width, height;
            public SavedMaterial[] materials;
            public SavedCell[] cells;
            public SavedPollution[] pollution;
        }
        [Serializable] private struct SavedPollution { public int index; public double mass; }
        [Serializable] private struct SavedMaterial { public string kind; public double density; }
        [Serializable] private struct SavedCell { public int index, units; public string kind; }
        public string CaptureCheckpoint()
        {
            RequireIdle();
            var state = new Saved { capacity = CapacityPerCell, width = grid.Width, height = grid.Height, materials = new SavedMaterial[Materials.Count], cells = new SavedCell[wetCount] };
            for (int i = 0; i < Materials.Count; i++) state.materials[i] = new SavedMaterial { kind = Materials[i].FluidKind, density = Materials[i].Density };
            for (int i = 0; i < wetCount; i++) state.cells[i] = new SavedCell { index = wet[i], units = volumes[wet[i]], kind = Materials[kinds[wet[i]]].FluidKind };
            state.pollution = new SavedPollution[polluted.Count];
            for (int i = 0; i < polluted.Count; i++) state.pollution[i] = new SavedPollution { index = Index(polluted[i]), mass = PollutionMassAt(polluted[i]) };
            return JsonUtility.ToJson(state);
        }
        public void RestoreCheckpoint(string payload)
        {
            RequireIdle();
            if (string.IsNullOrWhiteSpace(payload)) throw new ArgumentException("Missing liquid checkpoint.");
            var state = JsonUtility.FromJson<Saved>(payload);
            if (state == null || state.version != 3 || state.capacity != CapacityPerCell || state.materials == null || state.materials.Length != Materials.Count ||
                state.width != grid.Width || state.height != grid.Height || state.cells == null)
                throw new ArgumentException("Liquid checkpoint definition or geometry mismatch.");
            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (var material in state.materials)
                if (material.kind == null || !known.Add(material.kind) || !TryReadMaterial(material.kind, out var registered) || material.density != registered.Density)
                    throw new ArgumentException("Liquid checkpoint material mismatch.");
            var candidate = new int[volumes.Length]; var candidateKinds = new int[kinds.Length]; Array.Fill(candidateKinds, -1); long total = 0;
            foreach (var value in state.cells)
            {
                if (value.kind == null || !materialIndices.TryGetValue(value.kind, out int material) || (uint)value.index >= candidate.Length || value.units <= 0 || value.units > CapacityPerCell ||
                    candidate[value.index] != 0 || !CanContain(Cell(value.index))) throw new ArgumentException("Invalid saved liquid cell.");
                candidate[value.index] = value.units; candidateKinds[value.index] = material; total += value.units;
            }
            var candidatePollution = new double[pollution.Length]; double pollutionTotal = 0;
            if (state.pollution == null) throw new ArgumentException("Missing saved pollution.");
            if (state.pollution != null) foreach (var value in state.pollution)
            {
                if ((uint)value.index >= candidatePollution.Length || !double.IsFinite(value.mass) || value.mass <= 0 ||
                    candidatePollution[value.index] != 0 || !CanContain(Cell(value.index)) || !double.IsFinite(pollutionTotal + value.mass))
                    throw new ArgumentException("Invalid saved pollution cell.");
                candidatePollution[value.index] = value.mass; pollutionTotal += value.mass;
            }
            Array.Copy(candidatePollution, pollution, pollution.Length); polluted.Clear();
            for (int i = 0; i < pollution.Length; i++) if (pollution[i] > 0) polluted.Add(Cell(i));
            TotalPollutionMass = pollutionTotal; ImportedPollutionMass = ExportedPollutionMass = 0;
            Array.Copy(candidateKinds, kinds, kinds.Length);
            Array.Copy(candidate, volumes, volumes.Length); Array.Fill(wetSlot, -1); wetCount = 0;
            for (int i = 0; i < volumes.Length; i++) if (volumes[i] > 0) { wetSlot[i] = wetCount; wet[wetCount++] = i; }
            TotalUnits = total; ImportedUnits = ExportedUnits = 0; Revision++; TraversalRevision++; needsFlow = true;
        }
    }
}
