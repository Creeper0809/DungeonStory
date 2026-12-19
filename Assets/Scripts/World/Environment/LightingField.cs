using System;
using System.Collections.Generic;
using Unity.Burst;
using DungeonStory.World.Spatial;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Environment
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Solve))]
    internal sealed class LightingField : IFixedSourceRules, IEnvironmentCheckpoint, ICellFieldReader
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        , IEnvironmentDebug
#endif
    {
        private readonly WorldGrid grid;
        private readonly RoomMap rooms;
        private float[] light, nextLight;
        private readonly bool[] scheduled, changedBands;
        private float lastAmbient = float.NaN;
        private readonly float[] peak, nextPeak;
        private readonly CellCoord[] peakOrigins;
        private long directRevision;
        internal long ReadDirectLight(out ReadOnlySpan<CellCoord> origins, out ReadOnlySpan<float> strengths)
        {
            EnsureCurrent();
            origins = peakOrigins;
            strengths = peak;
            return directRevision;
        }
        // Rays depend on geometry. Room membership and lamp strength can change independently.
        private sealed class Lamp
        {
            internal CellCoord Cell;
            internal int Radius;
            internal bool Dirty = true;
            internal readonly List<(int Index, int Distance)> Visible = new();
        }
        private readonly List<Lamp> lamps = new();
        private int lampCount;
        private readonly float[] eastTransmission, northTransmission;
        private readonly int[] neighborCounts;
        private readonly int[] litCells;
        private readonly bool[] valid, exterior;
        private int litCount;
        private EnvironmentStepInputs cachedInputs;
        private bool topologyPending, peaksPending, bandsPending;
        private int exteriorCount;
        public string Id => "lighting";
        public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; } =
            new List<EnvironmentChannelDefinition> { EnvironmentChannelDefinition.Light }.AsReadOnly();
        public BoundaryImpact TopologyDependencies => BoundaryImpact.Rooms | BoundaryImpact.Light;
        private long revision;
        public long GetChannelRevision(string channel) { EnsureCurrent(); return revision; }
        public double StepSeconds => 1;
        internal LightingField(WorldGrid grid, RoomMap rooms)
        {
            this.grid = grid; this.rooms = rooms;
            // A dark padding row on either side lets the kernel read all four neighbors.
            // Boundary weights are zero where no neighbor exists.
            light = new float[grid.CellCount + 2 * grid.Width]; nextLight = new float[light.Length];
            scheduled = new bool[(grid.CellCount + LightingStep.Band - 1) / LightingStep.Band];
            changedBands = new bool[scheduled.Length];
            peakOrigins = new CellCoord[grid.CellCount];
            peak = new float[grid.CellCount];
            nextPeak = new float[grid.CellCount];
            litCells = new int[grid.CellCount];
            eastTransmission = new float[grid.CellCount + grid.Width]; northTransmission = new float[eastTransmission.Length];
            neighborCounts = new int[grid.CellCount];
            valid = new bool[grid.CellCount]; exterior = new bool[grid.CellCount];
            for (int edge = 0; edge < grid.BoundaryCount; edge++) UpdateConnection(edge, grid.BoundaryAt(edge).Axis);
            for (int i = 0; i < grid.CellCount; i++)
            {
                var cell = new CellCoord(i % grid.Width, i / grid.Width);
                valid[i] = rooms.TryGetRoom(cell, out _);
                exterior[i] = valid[i] && grid.TryGetCell(cell, out var data) && data.Area == CellArea.Exterior;
                if (exterior[i]) exteriorCount++;
                light[i + grid.Width] = nextLight[i + grid.Width] = exterior[i] ? 70 : 0;
            }
        }
        public void ValidateSource(EnvironmentSource source)
        { if (source.Value < 0 || source.Value > 100) throw new ArgumentOutOfRangeException(nameof(source)); }
        public bool TrySample(string channel, CellCoord cell, out float value)
        {
            EnsureCurrent();
            value = 0; if (channel != EnvironmentChannels.Light || !rooms.TryGetRoom(cell, out _)) return false;
            value = light[grid.Width + cell.Y * grid.Width + cell.X]; return true;
        }
        public bool TryGetCellValues(string channel, out ReadOnlySpan<float> values)
        {
            values = default;
            if (channel != EnvironmentChannels.Light) return false;
            EnsureCurrent();
            values = light.AsSpan(grid.Width, grid.CellCount);
            return true;
        }
        //////////////////////////////
        // 시뮬레이션 API 영역
        //////////////////////////////
        internal bool HasInputs => cachedInputs != null;
        public void Accumulate(double seconds, EnvironmentStepInputs inputs)
        {
            bool sourceChange = !SameLightSources(cachedInputs, inputs);
            if (sourceChange || peaksPending) RebuildSources(inputs);
            cachedInputs = inputs;
            if (sourceChange || topologyPending || float.IsNaN(lastAmbient)) Solve(inputs.OutdoorLight);
        }
        private static bool SameLightSources(EnvironmentStepInputs a, EnvironmentStepInputs b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null) return false;
            int i = 0, j = 0;
            while (true)
            {
                while (i < a.SourceCount && a.GetSource(i).Channel != EnvironmentChannels.Light) i++;
                while (j < b.SourceCount && b.GetSource(j).Channel != EnvironmentChannels.Light) j++;
                if (i == a.SourceCount || j == b.SourceCount) return i == a.SourceCount && j == b.SourceCount;
                var x = a.GetSource(i++); var y = b.GetSource(j++);
                if (!x.Cell.Equals(y.Cell) || x.Value != y.Value || x.Radius != y.Radius) return false;
            }
        }
        private void RebuildSources(EnvironmentStepInputs inputs)
        {
            peaksPending = false;
            int previousCount = lampCount;
            lampCount = 0;
            for (int s = 0; s < inputs.SourceCount; s++)
            {
                var source = inputs.GetSource(s);
                if (source.Channel != EnvironmentChannels.Light || source.Value == 0) continue;
                if (lampCount == lamps.Count) lamps.Add(new Lamp());
                var lamp = lamps[lampCount++];
                if (lamp.Dirty || lamp.Cell != source.Cell || lamp.Radius != source.Radius)
                    TraceLamp(lamp, source);
                int origin = rooms.RoomId(source.Cell.Y * grid.Width + source.Cell.X);
                if (origin < 0) continue;
                // A distant opening can join two rooms across an already visible doorway.
                // Recheck the endpoints even for rays whose local geometry did not change.
                var points = lamp.Visible;
                for (int j = 0; j < points.Count; j++)
                {
                    var (index, distance) = points[j];
                    if (rooms.RoomId(index) != origin) continue;
                    float value = (float)(source.Value * (1 - distance / (source.Radius + 1.0)));
                    if (value <= nextPeak[index]) continue;
                    if (peak[index] == 0 && nextPeak[index] == 0) litCells[litCount++] = index;
                    nextPeak[index] = value;
                    peakOrigins[index] = source.Cell;
                }
            }
            for (int i = lampCount; i < previousCount; i++) lamps[i].Dirty = true;
            int retained = 0;
            for (int n = 0; n < litCount; n++)
            {
                int cell = litCells[n];
                float value = nextPeak[cell];
                nextPeak[cell] = 0;
                if (value != peak[cell]) { peak[cell] = value; ScheduleCell(cell); }
                if (value != 0) litCells[retained++] = cell;
                else peakOrigins[cell] = default;
            }
            // A source can move without changing the peak brightness.
            if (litCount != 0) directRevision++;
            litCount = retained;
        }

        private void TraceLamp(Lamp lamp, EnvironmentSource source)
        {
            lamp.Visible.Clear();
            lamp.Cell = source.Cell;
            lamp.Radius = source.Radius;
            lamp.Dirty = false;
            int y0 = (int)Math.Max(0, (long)source.Cell.Y - source.Radius), y1 = (int)Math.Min(grid.Height - 1, (long)source.Cell.Y + source.Radius);
            for (int y = y0; y <= y1; y++)
            {
                int dy = Math.Abs(y - source.Cell.Y), reach = source.Radius - dy;
                int x0 = (int)Math.Max(0, (long)source.Cell.X - reach), x1 = (int)Math.Min(grid.Width - 1, (long)source.Cell.X + reach);
                for (int x = x0; x <= x1; x++)
                    if (grid.HasLineOfSight(source.Cell, new CellCoord(x, y)))
                        lamp.Visible.Add((y * grid.Width + x, dy + Math.Abs(x - source.Cell.X)));
            }
        }

        private void InvalidateRays(int x, int y)
        {
            // Every grid step of a direct ray, including both sides of a corner, lies inside its Manhattan radius.
            for (int i = 0; i < lampCount; i++)
            {
                var lamp = lamps[i];
                if (lamp.Dirty || Math.Abs(lamp.Cell.X - x) + Math.Abs(lamp.Cell.Y - y) > lamp.Radius) continue;
                lamp.Dirty = peaksPending = true;
            }
        }
        // Ambient day/night changes retain the existing one-second sampling cadence.
        // Source and topology changes publish a fully solved field immediately.
        public void Step(double seconds)
        {
            if (cachedInputs != null && cachedInputs.OutdoorLight != lastAmbient) Solve(cachedInputs.OutdoorLight);
        }
        private unsafe void Solve(float ambient)
        {
            topologyPending = false;
            if (float.IsNaN(lastAmbient) || lastAmbient != ambient && exteriorCount == grid.CellCount)
            {
                Array.Fill(scheduled, true);
                bandsPending = true;
            }
            else if (lastAmbient != ambient && exteriorCount > 0)
            {
                for (int i = 0; i < exterior.Length; i++)
                    if (exterior[i]) ScheduleCell(i);
            }
            lastAmbient = ambient;
            if (!bandsPending) return;
            bandsPending = false;
            bool changedAny = false;
            while (true)
            {
                fixed (float* current = light, destination = nextLight, east = eastTransmission, north = northTransmission, sources = peak)
                fixed (bool* active = scheduled, changed = changedBands, usable = valid, exposed = exterior)
                fixed (int* neighbors = neighborCounts)
                    LightingStep.Run(current + grid.Width, destination + grid.Width, east + grid.Width, north + grid.Width,
                        neighbors, usable, exposed, sources, active, changed, 0, scheduled.Length, grid.CellCount, grid.Width, ambient);
                int changedCount;
                fixed (bool* active = scheduled, changed = changedBands)
                    changedCount = LightingStep.ScheduleChanges(active, changed, grid.CellCount, grid.Width);
                (light, nextLight) = (nextLight, light);
                if (changedCount == 0) break;
                changedAny = true;
            }
            if (changedAny) revision++;
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        //////////////////////////////
        // 디버그 영역 — 단발 값 변경
        //////////////////////////////
        public bool TryAddDebugValue(string channel, CellCoord cell, float amount, out float applied, out string failure)
        {
            applied = 0; failure = null;
            if (channel != EnvironmentChannels.Light || !rooms.TryGetRoom(cell, out _)) { failure = "Light cell unavailable"; return false; }
            int index = cell.Y * grid.Width + cell.X;
            int sample = index + grid.Width;
            float before = light[sample]; light[sample] = Math.Min(100, before + amount);
            applied = light[sample] - before;
            if (applied != 0)
            {
                ScheduleCell(index);
                if (cell.X > 0) ScheduleCell(index - 1);
                if (cell.X + 1 < grid.Width) ScheduleCell(index + 1);
                if (cell.Y > 0) ScheduleCell(index - grid.Width);
                if (cell.Y + 1 < grid.Height) ScheduleCell(index + grid.Width);
                revision++;
            }
            return true;
        }
#endif
        //////////////////////////////
        // 저장 API 영역
        //////////////////////////////
        public string CaptureCheckpoint() => "lighting-v1-rebuild";
        public void RestoreCheckpoint(string payload)
        {
            CheckpointValues.Require(payload == "lighting-v1-rebuild", "Unknown lighting checkpoint.");
            cachedInputs = null;
            lastAmbient = float.NaN;
        }
        //////////////////////////////
        // 내부 처리 영역 — 광원·공간 파생 정보
        //////////////////////////////
        public void TopologyChanged(GridChange change, RoomChange roomChange)
        {
            for (int i = 0; i < change.Cells.Count; i++)
            {
                var delta = change.Cells[i];
                InvalidateRays(delta.Cell.X, delta.Cell.Y);
                int cell = delta.Cell.Y * grid.Width + delta.Cell.X;
                RefreshCellClassification(cell);
                for (int direction = 0; direction < 4; direction++)
                {
                    int edge = grid.CellBoundaryIndex(cell, direction);
                    UpdateConnection(edge, grid.BoundaryAt(edge).Axis);
                }
                ScheduleCell(cell);
            }
            for (int i = 0; i < change.Boundaries.Count; i++)
            {
                var boundary = change.Boundaries[i];
                if (boundary.Before.IsSolid != boundary.After.IsSolid)
                    InvalidateRays(boundary.Edge.X, boundary.Edge.Y);
                if (boundary.Before.LightTransmission != boundary.After.LightTransmission)
                    UpdateConnection(grid.BoundaryIndex(boundary.Edge), boundary.Edge.Axis);
            }
            // Boundaries can regroup rooms, but only cell edits can change blocked or exterior terrain.
            if (roomChange.Current.Count != 0 && lampCount != 0) peaksPending = true;
            topologyPending = true;
        }
        private void EnsureCurrent()
        {
            // Coalesce several geometry commands until the next observation or environment input.
            if (!topologyPending || cachedInputs == null) return;
            if (peaksPending) RebuildSources(cachedInputs);
            Solve(cachedInputs.OutdoorLight);
        }
        private void RefreshCellClassification(int index)
        {
            var cell = new CellCoord(index % grid.Width, index / grid.Width);
            bool usable = rooms.TryGetRoom(cell, out _);
            bool daylight = usable && grid.TryGetCell(cell, out var data) && data.Area == CellArea.Exterior;
            if (valid[index] == usable && exterior[index] == daylight) return;
            if (exterior[index] != daylight) exteriorCount += daylight ? 1 : -1;
            valid[index] = usable; exterior[index] = daylight;
            ScheduleCell(index);
        }
        private void ScheduleCell(int cell) => bandsPending = scheduled[cell / LightingStep.Band] = true;

        private void UpdateConnection(int edge, BoundaryAxis axis)
        {
            grid.AdjacentCells(edge, out int a, out int b);
            if (a < 0 || b < 0) return;
            float transmission = grid.HasEnvironment(a) && grid.HasEnvironment(b) ? grid.GetBoundary(edge).LightTransmission : 0;
            float[] weights = axis == BoundaryAxis.Vertical ? eastTransmission : northTransmission;
            int face = a + grid.Width;
            int change = (transmission > 0 ? 1 : 0) - (weights[face] > 0 ? 1 : 0);
            neighborCounts[a] += change;
            neighborCounts[b] += change;
            weights[face] = transmission;
            ScheduleCell(a); ScheduleCell(b);
        }
    }

    [BurstCompile]
    internal static class LightingStep
    {
        internal const int Band = 16;

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        public static unsafe void Run([NoAlias] float* before, [NoAlias] float* after, [NoAlias] float* east, [NoAlias] float* north,
            [NoAlias] int* neighbors, [NoAlias] bool* valid, [NoAlias] bool* exterior, [NoAlias] float* input,
            [NoAlias] bool* scheduled, [NoAlias] bool* changedBands, int firstBand, int endBand, int cells, int width, float ambient)
        {
            for (int band = firstBand; band < endBand; band++)
            {
                if (!scheduled[band]) continue;
                scheduled[band] = false;
                int start = band * Band;
                int end = Math.Min(start + Band, cells);
                int bandChanged = 0;
                for (int i = start; i < end; i++)
                {
                    float center = before[i];
                    float value = 0;
                    if (valid[i])
                    {
                        float right = east[i], left = east[i - 1], top = north[i], bottom = north[i - width];
                        int connected = neighbors[i];
                        float transfer = connected == 0 ? 0 : .6f / connected;
                        float decay = exterior[i] ? .5f : .08f;
                        float incoming = transfer * (before[i + 1] * right + before[i - 1] * left +
                            before[i + width] * top + before[i - width] * bottom);
                        float outgoing = transfer * (right + left + top + bottom) + decay;
                        // Solve the old spatial balance directly; elapsed time is not light travel time.
                        value = Math.Max(input[i], (incoming + (exterior[i] ? ambient * decay : 0)) / outgoing);
                        value = Math.Max(0, Math.Min(100, value));
                        // Contraction <= .6/(.6+.08). This bounds final error below .001 light units.
                        if (Math.Abs(value - center) < .0001f) value = center;
                    }
                    bandChanged |= value != center ? 1 : 0;
                    after[i] = value;
                }
                changedBands[band] = bandChanged != 0;
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        public static unsafe int ScheduleChanges([NoAlias] bool* scheduled, [NoAlias] bool* changedBands, int cells, int width)
        {
            int changed = 0;
            for (int start = 0; start < cells; start += Band)
            {
                int band = start / Band;
                if (!changedBands[band]) continue;
                changedBands[band] = false;
                changed = 1;
                int end = Math.Min(start + Band, cells);
                ScheduleRange(scheduled, cells, start - 1, end + 1);
                ScheduleRange(scheduled, cells, start - width, end - width);
                ScheduleRange(scheduled, cells, start + width, end + width);
            }
            return changed;
        }

        private static unsafe void ScheduleRange(bool* schedule, int cells, int start, int end)
        {
            start = Math.Max(0, start);
            end = Math.Min(cells, end);
            for (int i = start; i < end; i = (i / Band + 1) * Band) schedule[i / Band] = true;
        }
    }
}
