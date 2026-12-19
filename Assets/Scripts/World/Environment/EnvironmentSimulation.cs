using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Unity.Profiling;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Environment
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public sealed class EnvironmentSimulation
    {
        private sealed class Clock
        {
            public readonly IEnvironmentModule Module;
            public readonly string Id;
            public readonly double Interval;
            public double Pending;
#if DUNGEONSTORY_GRID_RENDERED_QA
            public long StepTicks;
#endif
            public readonly ProfilerMarker AccumulateMarker, StepMarker;
            public Clock(IEnvironmentModule module, string id, double interval)
            {
                Module = module; Id = id; Interval = interval;
                AccumulateMarker = new ProfilerMarker("World.Environment." + id + ".Accumulate");
                StepMarker = new ProfilerMarker("World.Environment." + id + ".Step");
            }
        }
        private static readonly ProfilerMarker TickMarker = new ProfilerMarker("World.Environment.Tick");
        private static readonly ConditionalWeakTable<IEnvironmentModule, WeakReference<EnvironmentSimulation>> ModuleOwners =
            new ConditionalWeakTable<IEnvironmentModule, WeakReference<EnvironmentSimulation>>();
        private readonly RoomMap rooms;
        private readonly List<Clock> clocks = new List<Clock>();
        private readonly Dictionary<string, IEnvironmentModule> channels = new Dictionary<string, IEnvironmentModule>(StringComparer.Ordinal);
        private readonly List<EnvironmentChannelDefinition> definitions = new List<EnvironmentChannelDefinition>();
        // World preflight checks the external inputs; advancement can include facility emissions.
        private EnvironmentStepInputs checkedExternalSources, checkedActiveSources;
        public IReadOnlyList<EnvironmentChannelDefinition> ChannelDefinitions { get; }
        public EnvironmentQuery Query { get; }
        public IThermalEnvironment Thermal { get; }
        public IEnvironmentEmissionSink Emissions { get; }
        public long GetChannelRevision(string channel) => channel != null && channels.TryGetValue(channel, out var owner)
            ? owner.GetChannelRevision(channel) : throw new ArgumentException("Unknown environment channel: " + channel);
        public bool TryGetChannel(string channel, out EnvironmentChannelDefinition definition)
        {
            foreach (var item in definitions) if (item.Id == channel) { definition = item; return true; }
            definition = null; return false;
        }
        public bool CanReceiveEmission(string channel, CellCoord cell) => !inOperation && !IsFaulted &&
            channel != null && rooms.TryGetRoom(cell, out _) && channels.TryGetValue(channel, out var module) &&
            module is IEnvironmentEmissionReceiver receiver && receiver.AcceptsEmission(channel, cell);
        public long Revision { get; private set; }
        public bool CanConsumeGas(string channel, CellCoord cell, float amount) => !inOperation && !IsFaulted &&
            channel != null && channels.TryGetValue(channel, out var module) &&
            module is IEnvironmentConsumable source && source.CanConsume(channel, cell, amount);

        public bool TryConsumeGas(string channel, CellCoord cell, float amount)
        {
            if (!CanConsumeGas(channel, cell, amount)) return false;
            using var operation = new Operation(this);
            ((IEnvironmentConsumable)channels[channel]).Consume(channel, cell, amount);
            Revision++;
            return true;
        }
        public bool IsFaulted { get; private set; }
        private bool inOperation;
        internal void RequireIdle()
        {
            if (inOperation) throw new InvalidOperationException("Cannot re-enter an environment operation from a module callback.");
            if (IsFaulted) throw new InvalidOperationException("Environment simulation stopped after a module failure.");
        }
        private readonly struct Operation : IDisposable
        {
            private readonly EnvironmentSimulation owner;
            internal Operation(EnvironmentSimulation owner)
            {
                owner.RequireIdle();
                this.owner = owner;
                owner.inOperation = true;
            }
            public void Dispose() => owner.inOperation = false;
        }
        internal EnvironmentSimulation(RoomMap rooms)
        {
            this.rooms = rooms; Query = new EnvironmentQuery(rooms, channels); ChannelDefinitions = definitions.AsReadOnly();
            Thermal = new ThermalAccess(this);
            Emissions = new EmissionAccess(this);
        }
        private sealed class EmissionAccess : IEnvironmentEmissionSink
        {
            private readonly EnvironmentSimulation owner;
            internal EmissionAccess(EnvironmentSimulation owner) => this.owner = owner;
            public void Deposit(ReadOnlySpan<EnvironmentEmission> emissions)
            {
                using var operation = new Operation(owner);
                // Resolve and validate the complete batch before touching any module's pending input.
                foreach (var emission in emissions)
                {
                    if (string.IsNullOrWhiteSpace(emission.Channel) || !EnvironmentSource.Finite(emission.Amount) || emission.Amount < 0 ||
                        !owner.rooms.TryGetRoom(emission.Cell, out _) || !owner.channels.TryGetValue(emission.Channel, out var module) ||
                        !(module is IEnvironmentEmissionReceiver receiver) || !receiver.AcceptsEmission(emission.Channel, emission.Cell))
                        throw new ArgumentException("Invalid emission cell or unsupported environment channel: " + emission.Channel, nameof(emissions));
                }
                bool changed = false;
                foreach (var emission in emissions)
                {
                    if (emission.Amount == 0) continue;
                    ((IEnvironmentEmissionReceiver)owner.channels[emission.Channel]).AccumulateEmission(emission.Channel, emission.Cell, emission.Amount);
                    changed = true;
                }
                if (changed) owner.Revision++;
            }
        }
        private sealed class ThermalAccess : IThermalEnvironment
        {
            private readonly EnvironmentSimulation owner;
            internal ThermalAccess(EnvironmentSimulation owner) => this.owner = owner;
            private IHeatTransferOwner HeatOwner => owner.channels.TryGetValue(EnvironmentChannels.Temperature, out var module) ? module as IHeatTransferOwner : null;
            public ThermalPathView Inspect(CellCoord intake, CellCoord exhaust)
            {
                owner.RequireIdle();
                return HeatOwner?.Inspect(intake, exhaust) ?? new ThermalPathView(ThermalTransferStatus.Unavailable);
            }
            public ThermalTransferResult Transfer(ThermalTransferRequest request)
            {
                using var operation = new Operation(owner);
                var result = HeatOwner?.Transfer(request) ?? new ThermalTransferResult(ThermalTransferStatus.Unavailable);
                if (result.Status == ThermalTransferStatus.Applied) owner.Revision++;
                return result;
            }
        }
        internal void Register(IEnvironmentModule module)
        {
            using var operation = new Operation(this);
            if (module == null) throw new ArgumentNullException(nameof(module));
            var id = module.Id;
            var offered = module.Channels;
            double interval = module.StepSeconds;
            if (string.IsNullOrWhiteSpace(id) || offered == null || offered.Count == 0 || !double.IsFinite(interval) || interval <= 0)
                throw new ArgumentException("Invalid environment module.");
            foreach (var clock in clocks) if (clock.Id == id) throw new ArgumentException("Duplicate environment module: " + id);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var incoming = new EnvironmentChannelDefinition[offered.Count];
            for (int i = 0; i < incoming.Length; i++)
            {
                var definition = offered[i];
                if (definition == null || !keys.Add(definition.Id) || channels.ContainsKey(definition.Id)) throw new ArgumentException("Duplicate or invalid channel.");
                incoming[i] = definition;
            }
            var clockToAdd = new Clock(module, id, interval);
            lock (ModuleOwners)
            {
                if (ModuleOwners.TryGetValue(module, out var owner))
                {
                    if (owner.TryGetTarget(out _)) throw new ArgumentException("Environment module already belongs to a live world: " + id);
                    ModuleOwners.Remove(module);
                }
                ModuleOwners.Add(module, new WeakReference<EnvironmentSimulation>(this));
            }
            foreach (var definition in incoming) channels.Add(definition.Id, module);
            definitions.AddRange(incoming); clocks.Add(clockToAdd); Revision++;
        }
        public IReadOnlyList<GasDefinition> GasDefinitions
        {
            get
            {
                foreach (var clock in clocks) if (clock.Module is IGasFieldReader gas) return gas.Definitions;
                throw new InvalidOperationException("Gas module is not registered.");
            }
        }
        internal EnvironmentCheckpoint[] CaptureCheckpoint()
        {
            using var operation = new Operation(this);
            var result = new List<EnvironmentCheckpoint>(clocks.Count);
            for (int i = 0; i < clocks.Count; i++)
            {
                var module = clocks[i].Module;
                if (module is IEnvironmentDerivedModule) continue;
                if (!(module is IEnvironmentCheckpoint persistent))
                    throw new InvalidOperationException("Module has no save contract: " + clocks[i].Id);
                result.Add(new EnvironmentCheckpoint { id = clocks[i].Id, payload = persistent.CaptureCheckpoint() });
            }
            return result.ToArray();
        }
        internal void RestoreCheckpoint(EnvironmentCheckpoint[] records)
        {
            using var operation = new Operation(this);
            int savedCount = 0;
            foreach (var clock in clocks) if (!(clock.Module is IEnvironmentDerivedModule)) savedCount++;
            CheckpointValues.Require(records != null && records.Length == savedCount, "Environment module set differs.");
            var payloads = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var record in records)
            {
                CheckpointValues.Require(record != null && record.id != null && payloads.TryAdd(record.id, record.payload),
                    "Duplicate or missing module.");
            }
            foreach (var clock in clocks)
                if (!(clock.Module is IEnvironmentDerivedModule))
                    CheckpointValues.Require(clock.Module is IEnvironmentCheckpoint && payloads.ContainsKey(clock.Id), "Missing registered save module: " + clock.Id);
            foreach (var clock in clocks)
            {
                if (clock.Module is IEnvironmentDerivedModule) { clock.Pending = 0; continue; }
                try { ((IEnvironmentCheckpoint)clock.Module).RestoreCheckpoint(payloads[clock.Id]); }
                catch (Exception ex) when (ex is FormatException || ex is InvalidDataException)
                { throw new ArgumentException("Invalid environment checkpoint for " + clock.Id, nameof(records), ex); }
                clock.Pending = 0;
            }
            Revision++;
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        //////////////////////////////
        // 디버그 API 영역
        //////////////////////////////
        public bool TryAddDebugValue(string channel, CellCoord cell, float amount, out float applied, out string failure)
        {
            applied = 0; failure = null;
            if (IsFaulted || !EnvironmentSource.Finite(amount) || amount <= 0 || channel == null || !rooms.TryGetRoom(cell, out _))
            { failure = "Invalid debug request"; return false; }
            using var operation = new Operation(this);
            if (!TryGetChannel(channel, out var definition) || !definition.DebugAdd || !channels.TryGetValue(channel, out var module) || !(module is IEnvironmentDebug debug))
            { failure = "Channel has no debug command"; return false; }
            if (!debug.TryAddDebugValue(channel, cell, amount, out applied, out failure)) return false;
            if (applied != 0) Revision++;
            return true;
        }
#endif
        //////////////////////////////
        // 조회 API 영역
        //////////////////////////////
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
        private Clock GetClock(string moduleId)
        {
            foreach (var clock in clocks) if (clock.Id == moduleId) return clock;
            throw new ArgumentException("Unknown environment module: " + moduleId);
        }
#if DUNGEONSTORY_GRID_RENDERED_QA
        public double GetStepSeconds(string moduleId) => GetClock(moduleId).Interval;

        [Serializable]
        public struct ModuleTimeForQa
        {
            public string id;
            public double stepMs;
        }

        private int steppedModules;

        public ModuleTimeForQa[] TakeModuleTimesForQa(bool capture)
        {
            if (steppedModules == 0) return null;
            var result = capture ? new ModuleTimeForQa[steppedModules] : null;
            int next = 0;
            foreach (var clock in clocks)
            {
                if (clock.StepTicks == 0) continue;
                if (capture)
                    result[next++] = new ModuleTimeForQa { id = clock.Id, stepMs = clock.StepTicks * (1000.0 / System.Diagnostics.Stopwatch.Frequency) };
                clock.StepTicks = 0;
            }
            steppedModules = 0;
            return result;
        }
#endif
        public double GetPendingSeconds(string moduleId) => GetClock(moduleId).Pending;
#endif
        // Row-major views valid until the next environment change. Zero strength has no origin.
        public long ReadDirectLight(out ReadOnlySpan<CellCoord> origins, out ReadOnlySpan<float> strengths)
        {
            if (inOperation || IsFaulted) throw new InvalidOperationException("Direct lighting is unavailable during an environment operation or fault.");
            return ((LightingField)channels[EnvironmentChannels.Light]).ReadDirectLight(out origins, out strengths);
        }

        public bool TrySample(CellCoord cell, out EnvironmentSample sample) => Query.TrySample(cell, out sample);
        //////////////////////////////
        // 내부 시뮬레이션 영역
        //////////////////////////////
        // Resolve daylight before the initial exploration snapshot. Advancing the
        // environment would also simulate gas, temperature and other timed fields.
        public void InitializeLighting(EnvironmentStepInputs inputs)
        {
            using var operation = new Operation(this);
            ValidateStepInputs(0, inputs, ref checkedExternalSources);
            var light = (LightingField)channels[EnvironmentChannels.Light];
            if (light.HasInputs) throw new InvalidOperationException("Lighting already initialized.");
            light.Accumulate(0, inputs);
            Revision++;
        }

        // Lighting is derived. Rebind current sources after restoration or a paused
        // input edit without advancing module clocks, gases or temperature.
        public void RefreshLighting(EnvironmentStepInputs inputs)
        {
            using var operation = new Operation(this);
            ValidateStepInputs(0, inputs, ref checkedExternalSources);
            var light = (LightingField)channels[EnvironmentChannels.Light];
            light.Accumulate(0, inputs);
            light.Step(0);
            Revision++;
        }

        public void ValidateStep(double gameDelta, EnvironmentStepInputs inputs)
        {
            using var operation = new Operation(this);
            ValidateStepInputs(gameDelta, inputs, ref checkedExternalSources);
        }
        private void ValidateStepInputs(double gameDelta, EnvironmentStepInputs inputs, ref EnvironmentStepInputs checkedSources)
        {
            if (double.IsNaN(gameDelta) || double.IsInfinity(gameDelta) || gameDelta < 0) throw new ArgumentOutOfRangeException(nameof(gameDelta));
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            for (int i = 0; i < inputs.OutdoorGases.Count; i++)
            {
                string channel = inputs.OutdoorGases[i].Channel;
                if (!channels.TryGetValue(channel, out var module) || !(module is IGasFieldReader gas) || !gas.HasSpecies(channel))
                    throw new ArgumentException("Unregistered outdoor gas channel: " + channel);
            }
            if (!ReferenceEquals(checkedSources, inputs))
            {
                bool fixedRules = true;
                for (int i = 0; i < inputs.SourceCount; i++)
                {
                    var owner = ValidateModuleSource(inputs.GetSource(i));
                    if (!(owner is IFixedSourceRules)) fixedRules = false;
                }
                checkedSources = fixedRules ? inputs : null;
            }
            if (gameDelta > 0)
            {
                foreach (var clock in clocks)
                {
                    double first = Math.Min(gameDelta, clock.Interval - clock.Pending);
                    double remaining = gameDelta - first;
                    double next = remaining - clock.Interval;
                    // At a half-ULP tie, one subtraction can round down to an even value
                    // and the next can stall. Precision only improves as remaining decreases.
                    // Completing a nearly full step can leave remaining rounded to gameDelta.
                    // Pending still resets, so it is the following full interval that must advance.
                    if (clock.Pending + first == clock.Pending || (remaining > clock.Interval &&
                        (next == remaining || next - clock.Interval == next)))
                        throw new ArgumentOutOfRangeException(nameof(gameDelta), "Time slices cannot advance the clock for " + clock.Id);
                }
            }
        }
        internal void Advance(double gameDelta, EnvironmentStepInputs inputs)
        {
            using var sample = TickMarker.Auto();
            using var operation = new Operation(this);
            ValidateStepInputs(gameDelta, inputs, ref checkedActiveSources);
            try
            {
                foreach (var clock in clocks)
                {
                    double remaining = gameDelta;
                    while (remaining > 0)
                    {
                        double slice = Math.Min(remaining, clock.Interval - clock.Pending);
                        using (clock.AccumulateMarker.Auto()) clock.Module.Accumulate(slice, inputs); clock.Pending += slice; remaining -= slice;
                        if (clock.Pending >= clock.Interval)
                        {
#if DUNGEONSTORY_GRID_RENDERED_QA
                            long begin = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
                            using (clock.StepMarker.Auto()) clock.Module.Step(clock.Interval);
#if DUNGEONSTORY_GRID_RENDERED_QA
                            long ticks = Math.Max(1, System.Diagnostics.Stopwatch.GetTimestamp() - begin);
                            if (clock.StepTicks == 0) steppedModules++;
                            clock.StepTicks += ticks;
#endif
                            clock.Pending = 0;
                            Revision++;
                        }
                    }
                }
            }
            catch { IsFaulted = true; throw; }
        }
        // Content definitions have no world position. Actual inputs still use ValidateSource.
        public void ValidateSourceDefinition(string channel, float strength, int radius)
        {
            using var operation = new Operation(this);
            var source = new EnvironmentSource(default, channel, strength, radius);
            if (!channels.TryGetValue(source.Channel, out var module))
                throw new ArgumentException("Unregistered environment channel: " + source.Channel);
            module.ValidateSource(source);
        }

        public void ValidateSource(EnvironmentSource source)
        {
            using var operation = new Operation(this);
            ValidateModuleSource(source);
        }
        private IEnvironmentModule ValidateModuleSource(EnvironmentSource source)
        {
            if (source.Channel == null || !rooms.TryGetRoom(source.Cell, out _) || !channels.TryGetValue(source.Channel, out var module))
                throw new ArgumentException("Invalid cell or unregistered environment channel: " + source.Channel);
            module.ValidateSource(source);
            return module;
        }
        internal void TopologyChanged(GridChange change, RoomChange roomChange)
        {
            using var operation = new Operation(this);
            if ((change.Impact & BoundaryImpact.Rooms) != 0)
                checkedExternalSources = checkedActiveSources = null;
            Revision++; // The grid committed before this call, even if an extension fails.
            foreach (var clock in clocks)
            {
                try
                {
                    if ((clock.Module.TopologyDependencies & change.Impact) != 0) clock.Module.TopologyChanged(change, roomChange);
                }
                catch (Exception ex)
                {
                    IsFaulted = true;
                    throw new InvalidOperationException($"Environment module '{clock.Id}' failed after grid revision {change.Revision} was committed.", ex);
                }
            }
        }
    }
    public sealed class EnvironmentQuery
    {
        private readonly RoomMap rooms;
        private readonly Dictionary<string, IEnvironmentModule> modules;
        internal EnvironmentQuery(RoomMap rooms, Dictionary<string, IEnvironmentModule> modules) { this.rooms = rooms; this.modules = modules; }
        internal long GetChannelRevision(string channel) => channel != null && modules.TryGetValue(channel, out var owner)
            ? owner.GetChannelRevision(channel) : throw new ArgumentException("Unknown environment channel: " + channel);
        public bool HasActiveGas(string channel) =>
            channel != null && modules.TryGetValue(channel, out var owner) && owner is IGasFieldReader gas &&
            gas.HasSpecies(channel) && gas.GetActiveCellCount(channel) > 0;

        public bool TryGetCellValues(string channel, out ReadOnlySpan<float> values)
        {
            values = default;
            if (channel == null || !modules.TryGetValue(channel, out var owner) || !(owner is ICellFieldReader field)
                || !field.TryGetCellValues(channel, out var fieldValues)) return false;
            if (fieldValues.Length != rooms.CellCount) throw new InvalidOperationException("Invalid field size for environment channel: " + channel);
            values = fieldValues;
            return true;
        }
        public bool TryGetValue(string channel, CellCoord cell, out float value)
        {
            value = default;
            if (channel == null || !rooms.TryGetRoom(cell, out _) || !modules.TryGetValue(channel, out var module)
                || !module.TrySample(channel, cell, out float sampled)) return false;
            if (!float.IsFinite(sampled)) throw new InvalidOperationException("Non-finite sample for environment channel: " + channel);
            value = sampled;
            return true;
        }
        internal bool TrySample(CellCoord cell, out EnvironmentSample sample)
        {
            sample = default;
            if (!TryGetValue(EnvironmentChannels.Temperature, cell, out float t) || !TryGetValue(EnvironmentChannels.AirQuality, cell, out float a)
                || !TryGetValue(EnvironmentChannels.Light, cell, out float l)) return false;
            sample = new EnvironmentSample(t, a, l); return true;
        }
    }
}
