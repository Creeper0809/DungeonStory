using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using Unity.Burst;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Environment
{
    [BurstCompile]
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Step))]
    internal sealed class RoomTemperatureSystem : IFixedSourceRules, IEnvironmentCheckpoint, IHeatTransferOwner, IEnvironmentEmissionReceiver
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        , IEnvironmentDebug
#endif
    {
        private readonly WorldGrid grid;
        private readonly RoomMap rooms;
        private int[] volumes = Array.Empty<int>();
        private bool[] exterior = Array.Empty<bool>();
        private double[] temperatures = Array.Empty<double>(), heat = Array.Empty<double>(), delta = Array.Empty<double>();
        private double[] temperatureSums = Array.Empty<double>(), heatSums = Array.Empty<double>();
        private double outdoorIntegral, accumulated, outdoor = 20;
        private readonly CellConnections contacts;
        private readonly RoomHeatSources sources = new();
        public string Id => "room-temperature";
        public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; } =
            new List<EnvironmentChannelDefinition> { EnvironmentChannelDefinition.Temperature }.AsReadOnly();
        public BoundaryImpact TopologyDependencies => BoundaryImpact.Rooms | BoundaryImpact.Heat;
        private long revision;
        public long GetChannelRevision(string channel) => revision;
        public double StepSeconds => 1;
        internal RoomTemperatureSystem(WorldGrid grid, RoomMap rooms)
        {
            this.grid = grid; this.rooms = rooms; EnsureCapacity();
            for (int id = 0; id < rooms.Capacity; id++)
            {
                var region = rooms.Region(id); if (region == null) continue;
                temperatures[id] = outdoor; volumes[id] = region.Info.CellCount; exterior[id] = region.Info.IsExterior;
            }
            contacts = new CellConnections(grid);
        }
        //////////////////////////////
        // 환경 API 영역
        //////////////////////////////
        public void ValidateSource(EnvironmentSource source)
        { if (source.Radius != 0) throw new ArgumentException("Room heat output is total energy; a cell radius is not used."); }
        public bool TrySample(string channel, CellCoord cell, out float value)
        {
            value = 0;
            if (channel != EnvironmentChannels.Temperature || !rooms.TryGetRoom(cell, out var room)) return false;
            value = (float)(room.IsExterior ? outdoor : temperatures[room.Id]); return true;
        }
        public void Accumulate(double seconds, EnvironmentStepInputs inputs)
        {
            outdoorIntegral += inputs.OutdoorTemperature * seconds; accumulated += seconds;
            sources.Accumulate(rooms, inputs, seconds, heat);
        }
        bool IEnvironmentEmissionReceiver.AcceptsEmission(string channel, CellCoord cell) =>
            channel == EnvironmentChannels.Temperature && rooms.TryGetRoom(cell, out _);
        void IEnvironmentEmissionReceiver.AccumulateEmission(string channel, CellCoord cell, float amount)
        {
            rooms.TryGetRoom(cell, out var room);
            // Exterior heat is released to the shared outdoor boundary, not retained in an indoor room.
            if (!room.IsExterior) heat[room.Id] += amount;
        }
        public ThermalPathView Inspect(CellCoord intake, CellCoord exhaust)
        {
            if (!rooms.TryGetRoom(intake, out var source) || !rooms.TryGetRoom(exhaust, out var destination))
                return new ThermalPathView(ThermalTransferStatus.InvalidContact);
            if (source.IsExterior) return new ThermalPathView(ThermalTransferStatus.OutdoorIntake);
            if (source.Id == destination.Id) return new ThermalPathView(ThermalTransferStatus.SameRoom, temperatures[source.Id], temperatures[source.Id]);
            return new ThermalPathView(ThermalTransferStatus.Ready, temperatures[source.Id], destination.IsExterior ? outdoor : temperatures[destination.Id], destination.IsExterior);
        }
        public ThermalTransferResult Transfer(ThermalTransferRequest request)
        {
            var path = Inspect(request.Intake, request.Exhaust);
            if (path.Status != ThermalTransferStatus.Ready) return new ThermalTransferResult(path.Status);
            // Resolve both contacts now. A placement-time room ID is never used as authority.
            rooms.TryGetRoom(request.Intake, out var source); rooms.TryGetRoom(request.Exhaust, out var destination);
            double removable = Math.Max(0, (temperatures[source.Id] - request.Target) * volumes[source.Id]);
            double amount = Math.Min(request.MaximumRemoval, removable);
            if (!(amount > 0)) return new ThermalTransferResult(ThermalTransferStatus.AtTarget);
            double ratio = request.OperatingHeat / request.MaximumRemoval;
            if (!destination.IsExterior)
            {
                double roomSpace = Math.Max(0, (EnvironmentChannelDefinition.Temperature.Maximum - temperatures[destination.Id]) * volumes[destination.Id]);
                amount = Math.Min(amount, roomSpace / (1 + ratio));
            }
            if (!(amount > 0)) return new ThermalTransferResult(ThermalTransferStatus.ExhaustSaturated);
            double exhausted = amount * (1 + ratio);
            temperatures[source.Id] = amount == removable ? request.Target : Math.Max(request.Target, temperatures[source.Id] - amount / volumes[source.Id]);
            if (!destination.IsExterior) temperatures[destination.Id] = Math.Min(EnvironmentChannelDefinition.Temperature.Maximum,
                temperatures[destination.Id] + exhausted / volumes[destination.Id]);
            revision++;
            return new ThermalTransferResult(ThermalTransferStatus.Applied, amount, exhausted);
        }
        public unsafe void Step(double seconds)
        {
            bool changed = outdoor != outdoorIntegral / accumulated; outdoor = outdoorIntegral / accumulated;
            Array.Clear(delta, 0, delta.Length);
            var boundaries = contacts.Links;
            fixed (CellConnections.Link* links = boundaries)
            fixed (int* starts = rooms.StripStarts, owners = rooms.StripOwners)
            fixed (bool* outside = exterior)
            fixed (double* roomTemperature = temperatures, changes = delta)
                ExchangeHeat(links, boundaries.Length, starts, owners, outside, roomTemperature, changes, outdoor, seconds);
            for (int i = 0; i < temperatures.Length; i++)
            {
                if (volumes[i] == 0) continue;
                double before = temperatures[i];
                temperatures[i] = exterior[i] ? outdoor : EnvironmentChannelDefinition.Temperature.Clamp(before + (delta[i] + heat[i]) / volumes[i]);
                changed |= before != temperatures[i]; heat[i] = 0;
            }
            outdoorIntegral = accumulated = 0; if (changed) revision++;
        }
        //////////////////////////////
        // 국소 방/열 연결 갱신 영역
        //////////////////////////////
        public void TopologyChanged(GridChange change, RoomChange roomChange)
        {
            if (roomChange.Current.Count != 0)
            {
                sources.Invalidate();
                EnsureCapacity();
                foreach (var region in roomChange.Current) { temperatureSums[region.Info.Id] = 0; heatSums[region.Info.Id] = 0; }
                foreach (var previous in roomChange.Previous)
                {
                    int old = previous.Info.Id;
                    double temperature = previous.Info.IsExterior ? outdoor : temperatures[old];
                    double heatPerCell = heat[old] / previous.Info.CellCount;
                    for (int i = 0; i < previous.StripCount; i++)
                    {
                        var strip = previous.GetStrip(i);
                        for (int cell = strip.Start; cell <= strip.End;)
                        {
                            int end = Math.Min(strip.End, rooms.StripAt(cell).End);
                            int id = rooms.RoomId(cell), volume = end - cell + 1;
                            temperatureSums[id] += temperature * volume;
                            heatSums[id] += heatPerCell * volume;
                            cell = end + 1;
                        }
                    }
                }
                foreach (var cell in change.Cells)
                {
                    int id = rooms.RoomId(cell.Cell.Y * grid.Width + cell.Cell.X);
                    temperatureSums[id] += outdoor;
                }
                foreach (var previous in roomChange.Previous) { volumes[previous.Info.Id] = 0; heat[previous.Info.Id] = 0; }
                foreach (var region in roomChange.Current)
                {
                    int id = region.Info.Id; volumes[id] = region.Info.CellCount; exterior[id] = region.Info.IsExterior;
                    temperatures[id] = temperatureSums[id] / volumes[id]; heat[id] = heatSums[id];
                }
                revision++;
            }
            contacts.Apply(change);
        }
        private void EnsureCapacity()
        {
            if (volumes.Length >= rooms.Capacity) return;
            int capacity = rooms.Capacity;
            Array.Resize(ref volumes, capacity); Array.Resize(ref exterior, capacity); Array.Resize(ref temperatures, capacity);
            Array.Resize(ref heat, capacity); Array.Resize(ref delta, capacity); Array.Resize(ref temperatureSums, capacity); Array.Resize(ref heatSums, capacity);
        }
        // Resolve the current room on each side at the thermal tick. A split or merge
        // can change ownership, but only an edited face can change its conductance.
        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        private static unsafe void ExchangeHeat(CellConnections.Link* links, int count, int* starts, int* owners,
            bool* outside, double* temperature, double* changes, double weather, double seconds)
        {
            for (int i = 0; i < count; i++)
            {
                var face = links[i];
                int a = face.A < 0 ? -1 : owners[starts[face.A]];
                int b = face.B < 0 ? -1 : owners[starts[face.B]];
                if (a >= 0 && outside[a]) a = -1;
                if (b >= 0 && outside[b]) b = -1;
                if (a == b) continue;
                double transfer = ((b < 0 ? weather : temperature[b]) - (a < 0 ? weather : temperature[a])) * face.Factor * seconds;
                if (a >= 0) changes[a] += transfer;
                if (b >= 0) changes[b] -= transfer;
            }
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        //////////////////////////////
        // 디버그 영역
        //////////////////////////////
        public bool TryAddDebugValue(string channel, CellCoord cell, float amount, out float applied, out string failure)
        {
            applied = 0; failure = null;
            if (channel != EnvironmentChannels.Temperature || !rooms.TryGetRoom(cell, out var room)) { failure = "Temperature cell unavailable"; return false; }
            if (room.IsExterior) { failure = "Enclose this room first; outdoor temperature is shared weather"; return false; }
            double before = temperatures[room.Id]; temperatures[room.Id] = EnvironmentChannelDefinition.Temperature.Clamp(before + amount);
            applied = (float)(temperatures[room.Id] - before); if (applied != 0) revision++; return true;
        }
#endif
        //////////////////////////////
        // 저장 API 영역 — 방 번호 대신 소속 셀을 저장 식별자로 사용
        //////////////////////////////
        [Serializable] private sealed class SavedRooms { public int version; public double outdoor; public SavedRoom[] rooms; }
        [Serializable] private sealed class SavedRoom { public int anchor, cells; public float temperature; }
        public string CaptureCheckpoint()
        {
            var saved = new List<SavedRoom>(rooms.Count);
            for (int id = 0; id < rooms.Capacity; id++)
            {
                var region = rooms.Region(id); if (region == null) continue;
                saved.Add(new SavedRoom { anchor = region.Cells[0], cells = volumes[id], temperature = (float)(Math.Round((exterior[id] ? outdoor : temperatures[id]) * 10) / 10) });
            }
            return UnityEngine.JsonUtility.ToJson(new SavedRooms { version = 1, outdoor = Math.Round(outdoor * 10) / 10, rooms = saved.ToArray() });
        }
        public void RestoreCheckpoint(string payload)
        {
            var data = CheckpointValues.Read<SavedRooms>(payload);
            CheckpointValues.Require(data.version == 1 && data.rooms != null && data.rooms.Length == rooms.Count
                && EnvironmentChannelDefinition.Temperature.Contains(data.outdoor), "Invalid room checkpoint.");
            var seen = new HashSet<int>();
            foreach (var item in data.rooms)
            {
                CheckpointValues.Require(item != null && item.anchor >= 0 && item.anchor < grid.CellCount, "Invalid room anchor.");
                int id = rooms.RoomId(item.anchor);
                CheckpointValues.Require(id >= 0 && seen.Add(id) && item.cells == volumes[id]
                    && EnvironmentChannelDefinition.Temperature.Contains(item.temperature), "Room checkpoint does not match layout.");
                temperatures[id] = item.temperature;
            }
            outdoor = data.outdoor; outdoorIntegral = accumulated = 0; revision++;
            Array.Clear(heat, 0, heat.Length); Array.Clear(delta, 0, delta.Length);
        }
    }

    internal sealed class RoomHeatSources
    {
        private EnvironmentStepInputs sourceInputs;
        private readonly List<(int room, float rate)> heatSources = new();

        internal void Invalidate() => sourceInputs = null;

        internal void Accumulate(RoomMap rooms, EnvironmentStepInputs inputs, double seconds, double[] heat)
        {
            if (!ReferenceEquals(inputs, sourceInputs))
            {
                heatSources.Clear();
                for (int i = 0; i < inputs.SourceCount; i++)
                {
                    var source = inputs.GetSource(i);
                    if (source.Channel == EnvironmentChannels.Temperature && rooms.TryGetRoom(source.Cell, out var room) && !room.IsExterior)
                        heatSources.Add((room.Id, source.Value));
                }
                sourceInputs = inputs;
            }
            foreach (var source in heatSources) heat[source.room] += source.rate * seconds;
        }
    }
}
