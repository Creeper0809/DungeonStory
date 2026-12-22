using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Navigation;
using Unity.Burst;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Environment
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public readonly struct GasCombustionDefinition : IEquatable<GasCombustionDefinition>
    {
        public static readonly GasCombustionDefinition None = default;

        public float LowerExplosiveLimit { get; }
        public float BlastDamagePerConcentration { get; }
        public float BurnSeconds { get; }
        public float BurnPotency { get; }
        public float BoundaryDamagePerConcentration { get; }
        public float ImpulseStrength { get; }
        public float HeatPerConcentration { get; }
        public string SmokeChannel { get; }
        public float SmokePerConcentration { get; }
        public float SecondaryFireExposure { get; }
        public bool IsCombustible => LowerExplosiveLimit > 0f;

        public GasCombustionDefinition(
            float lowerExplosiveLimit,
            float blastDamagePerConcentration = 0.75f,
            float burnSeconds = 6f,
            float burnPotency = 1.2f,
            float boundaryDamagePerConcentration = 1.8f,
            float impulseStrength = 14f,
            float heatPerConcentration = 2.4f,
            string smokeChannel = null,
            float smokePerConcentration = 0.85f,
            float secondaryFireExposure = 1.5f)
        {
            if (!EnvironmentSource.Finite(lowerExplosiveLimit) || lowerExplosiveLimit < 0f || lowerExplosiveLimit > 100f
                || !EnvironmentSource.Finite(blastDamagePerConcentration) || blastDamagePerConcentration < 0f
                || !EnvironmentSource.Finite(burnSeconds) || burnSeconds < 0f
                || !EnvironmentSource.Finite(burnPotency) || burnPotency < 0f
                || !EnvironmentSource.Finite(boundaryDamagePerConcentration) || boundaryDamagePerConcentration < 0f
                || !EnvironmentSource.Finite(impulseStrength) || impulseStrength < 0f
                || !EnvironmentSource.Finite(heatPerConcentration) || heatPerConcentration < 0f
                || !EnvironmentSource.Finite(smokePerConcentration) || smokePerConcentration < 0f
                || !EnvironmentSource.Finite(secondaryFireExposure) || secondaryFireExposure < 0f)
                throw new ArgumentException("Invalid gas combustion definition.");

            LowerExplosiveLimit = lowerExplosiveLimit;
            BlastDamagePerConcentration = blastDamagePerConcentration;
            BurnSeconds = burnSeconds;
            BurnPotency = burnPotency;
            BoundaryDamagePerConcentration = boundaryDamagePerConcentration;
            ImpulseStrength = impulseStrength;
            HeatPerConcentration = heatPerConcentration;
            SmokeChannel = string.IsNullOrWhiteSpace(smokeChannel) ? null : smokeChannel;
            SmokePerConcentration = SmokeChannel == null ? 0f : smokePerConcentration;
            SecondaryFireExposure = secondaryFireExposure;
        }

        public bool Equals(GasCombustionDefinition other) =>
            LowerExplosiveLimit == other.LowerExplosiveLimit
            && BlastDamagePerConcentration == other.BlastDamagePerConcentration
            && BurnSeconds == other.BurnSeconds
            && BurnPotency == other.BurnPotency
            && BoundaryDamagePerConcentration == other.BoundaryDamagePerConcentration
            && ImpulseStrength == other.ImpulseStrength
            && HeatPerConcentration == other.HeatPerConcentration
            && string.Equals(SmokeChannel, other.SmokeChannel, StringComparison.Ordinal)
            && SmokePerConcentration == other.SmokePerConcentration
            && SecondaryFireExposure == other.SecondaryFireExposure;

        public override bool Equals(object obj) => obj is GasCombustionDefinition other && Equals(other);

        public override int GetHashCode()
        {
            var hc = new HashCode();
            hc.Add(LowerExplosiveLimit);
            hc.Add(BlastDamagePerConcentration);
            hc.Add(BurnSeconds);
            hc.Add(BurnPotency);
            hc.Add(BoundaryDamagePerConcentration);
            hc.Add(ImpulseStrength);
            hc.Add(HeatPerConcentration);
            hc.Add(SmokeChannel, StringComparer.Ordinal);
            hc.Add(SmokePerConcentration);
            hc.Add(SecondaryFireExposure);
            return hc.ToHashCode();
        }
    }

    public readonly struct GasContactDefinition : IEquatable<GasContactDefinition>
    {
        public static readonly GasContactDefinition None = default;

        public string ContactStatusId { get; }
        public float ThresholdConcentration { get; }
        public float RatePerSecond { get; }
        public float MaxAmount { get; }
        public bool HasContact => !string.IsNullOrWhiteSpace(ContactStatusId) && ThresholdConcentration > 0f && RatePerSecond > 0f && MaxAmount > 0f;

        public GasContactDefinition(string contactStatusId, float thresholdConcentration, float ratePerSecond, float maxAmount = 3f)
        {
            if (string.IsNullOrWhiteSpace(contactStatusId)
                || !EnvironmentSource.Finite(thresholdConcentration) || thresholdConcentration <= 0f || thresholdConcentration > 100f
                || !EnvironmentSource.Finite(ratePerSecond) || ratePerSecond <= 0f
                || !EnvironmentSource.Finite(maxAmount) || maxAmount <= 0f)
                throw new ArgumentException("Invalid gas contact definition.");
            ContactStatusId = contactStatusId;
            ThresholdConcentration = thresholdConcentration;
            RatePerSecond = ratePerSecond;
            MaxAmount = maxAmount;
        }

        public bool Equals(GasContactDefinition other) =>
            string.Equals(ContactStatusId, other.ContactStatusId, StringComparison.Ordinal)
            && ThresholdConcentration == other.ThresholdConcentration
            && RatePerSecond == other.RatePerSecond
            && MaxAmount == other.MaxAmount;

        public override bool Equals(object obj) => obj is GasContactDefinition other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(ContactStatusId, ThresholdConcentration, RatePerSecond, MaxAmount);
    }

    public readonly struct GasCondensationDefinition : IEquatable<GasCondensationDefinition>
    {
        public static readonly GasCondensationDefinition None = default;

        public float BelowTemperature { get; }
        public string LiquidKind { get; }
        public float ThresholdConcentration { get; }
        public float CondenseGasPerSecond { get; }
        public float LiquidUnitsPerGas { get; }
        public bool CanCondense => !string.IsNullOrWhiteSpace(LiquidKind) && ThresholdConcentration > 0f && CondenseGasPerSecond > 0f && LiquidUnitsPerGas > 0f;

        public GasCondensationDefinition(float belowTemperature, string liquidKind, float thresholdConcentration,
            float condenseGasPerSecond, float liquidUnitsPerGas)
        {
            if (string.IsNullOrWhiteSpace(liquidKind)
                || !EnvironmentSource.Finite(belowTemperature)
                || !EnvironmentSource.Finite(thresholdConcentration) || thresholdConcentration <= 0f || thresholdConcentration > 100f
                || !EnvironmentSource.Finite(condenseGasPerSecond) || condenseGasPerSecond <= 0f
                || !EnvironmentSource.Finite(liquidUnitsPerGas) || liquidUnitsPerGas <= 0f)
                throw new ArgumentException("Invalid gas condensation definition.");
            BelowTemperature = belowTemperature;
            LiquidKind = liquidKind;
            ThresholdConcentration = thresholdConcentration;
            CondenseGasPerSecond = condenseGasPerSecond;
            LiquidUnitsPerGas = liquidUnitsPerGas;
        }

        public bool Equals(GasCondensationDefinition other) =>
            BelowTemperature == other.BelowTemperature
            && string.Equals(LiquidKind, other.LiquidKind, StringComparison.Ordinal)
            && ThresholdConcentration == other.ThresholdConcentration
            && CondenseGasPerSecond == other.CondenseGasPerSecond
            && LiquidUnitsPerGas == other.LiquidUnitsPerGas;

        public override bool Equals(object obj) => obj is GasCondensationDefinition other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(BelowTemperature, LiquidKind, ThresholdConcentration, CondenseGasPerSecond, LiquidUnitsPerGas);
    }

    public sealed class GasDefinition
    {
        public const float DefaultHalfLifeSeconds = 60;
        public string Channel => Descriptor.Id;
        public EnvironmentChannelDefinition Descriptor { get; }
        public float Diffusion { get; }
        public float AirQualityPenalty { get; }
        public float HalfLifeSeconds { get; }
        public GasCombustionDefinition Combustion { get; }
        public GasContactDefinition Contact { get; }
        public GasCondensationDefinition Condensation { get; }
        public GasDefinition(string channel, float diffusion, float airQualityPenalty, string displayName = null, UnityEngine.Color32? overlayColor = null,
            float halfLifeSeconds = DefaultHalfLifeSeconds, GasCombustionDefinition combustion = default,
            GasContactDefinition contact = default, GasCondensationDefinition condensation = default)
        {
            if (string.IsNullOrWhiteSpace(channel) || channel == EnvironmentChannels.AirQuality || channel == EnvironmentChannels.Ventilation
                || !EnvironmentSource.Finite(diffusion) || diffusion < 0 || diffusion > 1
                || !EnvironmentSource.Finite(airQualityPenalty) || airQualityPenalty < 0
                || !EnvironmentSource.Finite(halfLifeSeconds) || halfLifeSeconds < 0) throw new ArgumentException("Invalid gas definition.");
            Descriptor = EnvironmentChannelDefinition.Gas(channel, displayName, overlayColor); Diffusion = diffusion; AirQualityPenalty = airQualityPenalty;
            HalfLifeSeconds = halfLifeSeconds;
            Combustion = combustion;
            Contact = contact;
            Condensation = condensation;
        }
    }
    [BurstCompile]
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(TrySample), nameof(StepSparse))]
    internal sealed class GasField : IFixedSourceRules, IEnvironmentCheckpoint, ICellFieldReader, IGasFieldReader, IEnvironmentEmissionReceiver, IEnvironmentConsumable
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        , IEnvironmentDebug
#endif
    {
        private sealed class Species
        {
            public readonly GasDefinition Definition;
            public readonly double IntervalRetention;
            public readonly float[] Concentration;
            public readonly double[] Delta, Input;
            // Unpublished dense results. Sources, outdoor boundaries and later edits are resolved at publication.
            public float[] Next;
            public byte[] BandResults;
            public int PreparedBands;
            public long Revision;
            public double OutdoorIntegral;
            public readonly List<int> Active = new List<int>();
            public readonly int[] ActivePositions;
            public Species(GasDefinition definition, int size)
            { Definition = definition; IntervalRetention = Decay(definition, Interval); Concentration = new float[size + 1]; Delta = new double[size]; Input = new double[size];
                ActivePositions = new int[size]; Array.Fill(ActivePositions, -1); }
            public void SetActive(int cell, bool active)
            {
                int position = ActivePositions[cell];
                if (active && position < 0) { ActivePositions[cell] = Active.Count; Active.Add(cell); }
                else if (!active && position >= 0)
                {
                    int last = Active.Count - 1; int moved = Active[last]; Active[position] = moved; ActivePositions[moved] = position;
                    Active.RemoveAt(last); ActivePositions[cell] = -1;
                }
            }
        }
        private readonly WorldGrid grid;
        private ITraversalMedium fluidMedium;
        private long fluidRevision = long.MinValue;
        private readonly bool[] submerged;
        private readonly List<int> submergedCells = new();
        internal void BindFluidMedium(ITraversalMedium medium)
        {
            if (medium == null) throw new ArgumentNullException(nameof(medium));
            if (fluidMedium != null && !ReferenceEquals(fluidMedium, medium)) throw new InvalidOperationException("Gas fluid medium is already bound.");
            fluidMedium = medium;
            RefreshFluidMedium();
        }
        private bool IsSubmerged(int cell) => fluidMedium != null && fluidMedium.DepthAt(new CellCoord(cell % grid.Width, cell / grid.Width)) >= .99f;
        private void RefreshFluidMedium()
        {
            if (fluidMedium == null || fluidRevision == fluidMedium.TraversalRevision) return;
            // A previously submerged cell can disappear from the live wet list after drainage.
            for (int i = submergedCells.Count - 1; i >= 0; i--)
            {
                int cell = submergedCells[i];
                if (IsSubmerged(cell)) continue;
                SetSubmerged(cell, false);
                int last = submergedCells.Count - 1;
                submergedCells[i] = submergedCells[last]; submergedCells.RemoveAt(last);
            }
            var occupied = fluidMedium.OccupiedCells;
            for (int i = 0; i < occupied.Count; i++)
            {
                var coordinate = occupied[i];
                int cell = coordinate.Y * grid.Width + coordinate.X;
                if (submerged[cell] || !IsSubmerged(cell)) continue;
                SetSubmerged(cell, true); submergedCells.Add(cell);
            }
            fluidRevision = fluidMedium.TraversalRevision;
        }
        private void SetSubmerged(int cell, bool value)
        {
            submerged[cell] = value;
            for (int direction = 0; direction < 4; direction++)
            {
                int edge = grid.CellBoundaryIndex(cell, direction);
                UpdateConnection(edge, grid.BoundaryAt(edge).Axis);
                grid.AdjacentCells(edge, out int a, out int b);
                if (a >= 0) RefreshBand(a / BandSize);
                if (b >= 0 && (a < 0 || a / BandSize != b / BandSize)) RefreshBand(b / BandSize);
            }
        }
        private readonly Dictionary<string, Species> species = new Dictionary<string, Species>(StringComparer.Ordinal);
        private readonly double[] ventilation;
        private readonly int[] neighbors;
        private const int BandSize = 16;
        // Fully open bands have contiguous neighbors in the four directions.
        private readonly bool[] openBands, forcedBands;
        private readonly HashSet<int> outsideCells = new HashSet<int>();
        private const int PreparationSlices = 8;
        private double elapsed;
        private int preparedSlices;
        private readonly int[] activeChanges, touchedCells;
        private readonly List<int> ventCells = new List<int>();
        private EnvironmentStepInputs sourceInputs;
        private double sourceSeconds;
        private readonly List<(Species gas, int cell, float rate)> gasSources = new List<(Species, int, float)>();
        private readonly List<(int cell, float rate)> ventSources = new List<(int, float)>();
        private readonly bool[] touchedFlags;
        private int validCells;
        public int GetActiveCellCount(string channel) => species[channel].Active.Count;
        public bool HasSpecies(string channel) => species.ContainsKey(channel);
        public string Id => "gas";
        public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; }
        public IReadOnlyList<GasDefinition> Definitions { get; }
        public BoundaryImpact TopologyDependencies => BoundaryImpact.Air;
        private long airRevision;
        public long GetChannelRevision(string channel) => species.TryGetValue(channel, out var gas) ? gas.Revision : airRevision;
        private const double Interval = .25;
        public double StepSeconds => Interval;
        // The saved catalog is the prefix. Newly authored species start empty on the first restore.
        private int checkpointSpeciesCount;
        internal GasField(WorldGrid grid, IReadOnlyList<GasDefinition> definitions, IReadOnlyList<GasDefinition> sceneGases = null)
        {
            this.grid = grid; submerged = new bool[grid.CellCount]; ventilation = new double[grid.CellCount];
            var names = new List<EnvironmentChannelDefinition> { EnvironmentChannelDefinition.AirQuality, EnvironmentChannelDefinition.Ventilation };
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));
            checkpointSpeciesCount = definitions.Count;
            var gasDefinitions = new List<GasDefinition>(definitions.Count);
            foreach (var definition in definitions) AddSpecies(definition);
            if (sceneGases != null)
                foreach (var definition in sceneGases)
                    if (definition == null || !species.ContainsKey(definition.Channel)) AddSpecies(definition);

            void AddSpecies(GasDefinition definition)
            {
                if (definition == null || species.ContainsKey(definition.Channel)) throw new ArgumentException("Duplicate or missing gas definition.");
                species.Add(definition.Channel, new Species(definition, grid.CellCount)); names.Add(definition.Descriptor);
                gasDefinitions.Add(definition);
            }
            Channels = names.AsReadOnly();
            Definitions = gasDefinitions.AsReadOnly();
            // A closed edge reads its own cell. An open exterior edge reads the per-species ambient slot.
            neighbors = new int[checked(grid.CellCount * 4)];
            activeChanges = new int[grid.CellCount];
            touchedCells = new int[grid.CellCount];
            for (int edge = 0; edge < grid.BoundaryCount; edge++)
                UpdateConnection(edge, grid.BoundaryAt(edge).Axis);
            openBands = new bool[(grid.CellCount + BandSize - 1) / BandSize];
            forcedBands = new bool[openBands.Length];
            for (int band = 0; band < openBands.Length; band++) RefreshBand(band);
            touchedFlags = new bool[grid.CellCount];
            for (int i = 0; i < grid.CellCount; i++) if (grid.HasEnvironment(i)) validCells++;
        }
        public void ValidateSource(EnvironmentSource source)
        {
            if (source.Channel == EnvironmentChannels.AirQuality || source.Radius != 0 || source.Value < 0)
                throw new ArgumentException("Gas/ventilation uses a nonnegative point source; air quality is a derived query.");
        }
        public bool TryGetCellValues(string channel, out ReadOnlySpan<float> values)
        {
            values = default;
            if (channel == null || !species.TryGetValue(channel, out var gas)) return false;
            values = gas.Concentration.AsSpan(0, grid.CellCount);
            return true;
        }
        public bool TrySample(string channel, CellCoord cell, out float value)
        {
            value = 0;
            if (!grid.HasEnvironment(cell)) return false;
            int index = cell.Y * grid.Width + cell.X;
            if (species.TryGetValue(channel, out var gas)) { value = gas.Concentration[index]; return true; }
            if (channel != EnvironmentChannels.AirQuality) return false;
            double pollution = 0;
            foreach (var item in species.Values) pollution += item.Concentration[index] * item.Definition.AirQualityPenalty;
            value = (float)Math.Max(0, 100 - pollution); return true;
        }
        //////////////////////////////
        // 시뮬레이션 API 영역
        //////////////////////////////
        bool IEnvironmentEmissionReceiver.AcceptsEmission(string channel, CellCoord cell) =>
            species.ContainsKey(channel) && grid.HasEnvironment(cell) && !IsSubmerged(cell.Y * grid.Width + cell.X);
        void IEnvironmentEmissionReceiver.AccumulateEmission(string channel, CellCoord cell, float amount)
        {
            int index = cell.Y * grid.Width + cell.X;
            var gas = species[channel];
            gas.Input[index] += amount;
            gas.SetActive(index, true);
            // Prepared dense values use the previous published concentration. Recompute this band at
            // publication so newly deposited input is included even if its preparation already ran.
            forcedBands[index / BandSize] = true;
        }
        public void Accumulate(double seconds, EnvironmentStepInputs inputs)
        {
            if (seconds == 0) return;
            RefreshFluidMedium();
            for (int i = 0; i < inputs.OutdoorGases.Count; i++)
            {
                var outdoor = inputs.OutdoorGases[i];
                species[outdoor.Channel].OutdoorIntegral += outdoor.Concentration * seconds;
            }
            if (!ReferenceEquals(inputs, sourceInputs))
            {
                ApplySourceExposure();
                gasSources.Clear();
                ventSources.Clear();
                for (int i = 0; i < inputs.SourceCount; i++)
                {
                    var source = inputs.GetSource(i);
                    if (source.Value == 0) continue;
                    int cell = source.Cell.Y * grid.Width + source.Cell.X;
                    if (source.Channel == EnvironmentChannels.Ventilation) ventSources.Add((cell, source.Value));
                    else if (species.TryGetValue(source.Channel, out var gas)) gasSources.Add((gas, cell, source.Value));
                }
                sourceInputs = inputs;
            }
            sourceSeconds += seconds;
            elapsed += seconds;
            int slice = (int)(elapsed * (PreparationSlices / StepSeconds));
            if (slice > preparedSlices && slice < PreparationSlices)
            {
                int end = (int)((long)openBands.Length * slice / PreparationSlices);
                foreach (var gas in species.Values)
                    if (gas.Active.Count > validCells / 4 && gas.PreparedBands < end)
                        PrepareDense(gas, end, StepSeconds);
                preparedSlices = slice;
            }
        }
        private void ApplySourceExposure()
        {
            double seconds = sourceSeconds;
            if (seconds == 0) return;
            sourceSeconds = 0;
            foreach (var source in gasSources)
            {
                if (submerged[source.cell]) continue;
                forcedBands[source.cell / BandSize] = true;
                source.gas.Input[source.cell] += source.rate * seconds;
                source.gas.SetActive(source.cell, true);
            }
            foreach (var source in ventSources)
            {
                if (submerged[source.cell]) continue;
                forcedBands[source.cell / BandSize] = true;
                if (ventilation[source.cell] == 0) ventCells.Add(source.cell);
                ventilation[source.cell] += source.rate * seconds;
            }
        }
        public void Step(double seconds)
        {
            RefreshFluidMedium();
            elapsed = 0;
            preparedSlices = 0;
            ApplySourceExposure();
            foreach (var gas in species.Values)
            {
                float outdoor = (float)(gas.OutdoorIntegral / seconds);
                gas.OutdoorIntegral = 0;
                if (outdoor > 0 && gas.Definition.Diffusion > 0)
                    foreach (int cell in outsideCells)
                    {
                        // Ambient input may activate a previously empty boundary cell before the solve.
                        forcedBands[cell / BandSize] = true;
                        gas.SetActive(cell, true);
                    }
                if (gas.Active.Count == 0) { gas.PreparedBands = 0; continue; }
                double coefficient = gas.Definition.Diffusion * seconds;

                // Dense fields gather from the previous tick. Sparse fields scatter across the occupied frontier.
                bool changed = gas.Active.Count > validCells / 4
                    ? StepDense(gas, seconds, outdoor)
                    : StepSparse(gas, coefficient, Retention(gas, seconds), outdoor);
                gas.PreparedBands = 0;
                if (changed) { gas.Revision++; airRevision++; }
            }
            foreach (int cell in ventCells) ventilation[cell] = 0; ventCells.Clear();
            Array.Clear(forcedBands, 0, forcedBands.Length);
        }
        private unsafe bool StepSparse(Species gas, double coefficient, double retention, float outdoor)
        {
            // Snapshot the frontier before applying activation changes. Reuse this buffer for the output.
            gas.Active.CopyTo(activeChanges);
            int changeCount, changed;
            fixed (int* frontier = activeChanges, positions = gas.ActivePositions, adjacent = neighbors, touched = touchedCells)
            fixed (bool* seen = touchedFlags, flooded = submerged)
            fixed (float* values = gas.Concentration)
            fixed (double* delta = gas.Delta, input = gas.Input, vent = ventilation)
                changed = DiffuseSparse(gas.Active.Count, grid.CellCount, outdoor, coefficient, retention,
                    frontier, positions, adjacent, touched, seen, values, delta, input, vent, flooded, out changeCount);
            ApplyTransitions(gas, changeCount);
            return changed != 0;
        }
        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        private static unsafe int DiffuseSparse(int activeCount, int outside, float outdoor, double coefficient, double retention,
            [NoAlias] int* frontier, [NoAlias] int* positions, [NoAlias] int* adjacent, [NoAlias] int* touched,
            [NoAlias] bool* seen, [NoAlias] float* values, [NoAlias] double* delta, [NoAlias] double* input,
            [NoAlias] double* vent, [NoAlias] bool* flooded, out int changeCount)
        {
            int touchedCount = 0;
            for (int n = 0; n < activeCount; n++)
            {
                int cell = frontier[n];
                if (flooded[cell]) continue;
                Touch(cell, touched, seen, ref touchedCount);
                for (int direction = 0; direction < 4; direction++)
                {
                    int neighbor = adjacent[cell * 4 + direction];
                    if (neighbor == cell || (neighbor < cell && positions[neighbor] >= 0)) continue;
                    double transfer = (values[cell] - (neighbor == outside ? outdoor : values[neighbor])) * coefficient;
                    delta[cell] -= transfer;
                    if (neighbor == outside) continue;
                    delta[neighbor] += transfer;
                    Touch(neighbor, touched, seen, ref touchedCount);
                }
            }
            int changed = 0, pending = 0;
            for (int n = 0; n < touchedCount; n++)
            {
                int cell = touched[n];
                float before = values[cell];
                float after = FinalConcentration(before + delta[cell], retention, input[cell], vent[cell]);
                values[cell] = after;
                delta[cell] = input[cell] = 0;
                seen[cell] = false;
                changed |= before != after ? 1 : 0;
                if ((after > 0) != (positions[cell] >= 0)) frontier[pending++] = cell;
            }
            changeCount = pending;
            return changed;
        }
        private static unsafe void Touch(int cell, int* touched, bool* seen, ref int count)
        {
            if (seen[cell]) return;
            seen[cell] = true;
            touched[count++] = cell;
        }
        private unsafe void PrepareDense(Species gas, int end, double seconds)
        {
            gas.Next ??= new float[grid.CellCount];
            gas.BandResults ??= new byte[openBands.Length];
            fixed (float* before = gas.Concentration, after = gas.Next)
            fixed (int* adjacent = neighbors)
            fixed (bool* regular = openBands, forced = forcedBands, flooded = submerged)
            fixed (byte* results = gas.BandResults)
                PrepareBands(gas.PreparedBands, end, grid.CellCount, grid.Width, gas.Definition.Diffusion * seconds,
                    Retention(gas, seconds), before, after, adjacent, regular, forced, flooded, results);
            gas.PreparedBands = end;
        }

        private static double Retention(Species gas, double seconds) => seconds == Interval ? gas.IntervalRetention : Decay(gas.Definition, seconds);
        private static double Decay(GasDefinition definition, double seconds) => definition.HalfLifeSeconds == 0 ? 1 :
            Math.Exp(-0.6931471805599453 * seconds / definition.HalfLifeSeconds);

        private unsafe bool StepDense(Species gas, double seconds, float outdoor)
        {
            if (seconds != StepSeconds) gas.PreparedBands = 0;
            PrepareDense(gas, openBands.Length, seconds);
            int count = grid.CellCount;
            gas.Concentration[count] = outdoor;
            int changeCount, changed;
            fixed (float* before = gas.Concentration, after = gas.Next)
            fixed (int* adjacent = neighbors, positions = gas.ActivePositions, transitions = activeChanges)
            fixed (bool* forced = forcedBands, flooded = submerged)
            fixed (byte* results = gas.BandResults)
            fixed (double* input = gas.Input, vent = ventilation)
                changed = FinishDense(count, openBands.Length, gas.Definition.Diffusion * seconds, Retention(gas, seconds),
                    before, after, adjacent, forced, flooded, results, input, vent, positions, transitions, out changeCount);
            // Keep the public read-only view live. No cell exposes a partially advanced field.
            Array.Copy(gas.Next, gas.Concentration, count);
            gas.Concentration[count] = 0;
            ApplyTransitions(gas, changeCount);
            return changed != 0;
        }
        private void ApplyTransitions(Species gas, int changeCount)
        {
            for (int n = 0; n < changeCount; n++)
            {
                int cell = activeChanges[n];
                gas.SetActive(cell, gas.Concentration[cell] > 0);
            }
        }
        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        private static unsafe void PrepareBands(int firstBand, int endBand, int count, int width, double coefficient,
            double retention, [NoAlias] float* before, [NoAlias] float* after, [NoAlias] int* adjacent,
            [NoAlias] bool* regular, [NoAlias] bool* forced, [NoAlias] bool* flooded, [NoAlias] byte* results)
        {
            for (int band = firstBand; band < endBand; band++)
            {
                if (forced[band]) continue;
                int start = band * BandSize, end = Math.Min(start + BandSize, count);
                int changed = 0;
                int crossing = 0;
                if (regular[band])
                {
                    for (int i = start; i < start + BandSize; i++)
                    {
                        float center = before[i];
                        double gradient = (double)(before[i - 1] - center) + (before[i + 1] - center)
                            + (before[i - width] - center) + (before[i + width] - center);
                        StoreUnforced(i, center, gradient, coefficient, retention, after, ref changed, ref crossing);
                    }
                }
                else
                {
                    for (int i = start; i < end; i++)
                    {
                        float center = before[i];
                        if (flooded[i]) { after[i] = center; continue; }
                        double gradient = ReadGradient(i, center, before, adjacent);
                        StoreUnforced(i, center, gradient, coefficient, retention, after, ref changed, ref crossing);
                    }
                }
                results[band] = (byte)(changed | (crossing << 1));
            }
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        private static unsafe int FinishDense(int count, int bands, double coefficient, double retention,
            [NoAlias] float* before, [NoAlias] float* after, [NoAlias] int* adjacent, [NoAlias] bool* forced, [NoAlias] bool* flooded,
            [NoAlias] byte* results, [NoAlias] double* input, [NoAlias] double* vent,
            [NoAlias] int* positions, [NoAlias] int* transitions, out int changeCount)
        {
            int changed = 0, pending = 0;
            for (int band = 0; band < bands; band++)
            {
                int start = band * BandSize, end = Math.Min(start + BandSize, count);
                if (forced[band])
                {
                    for (int i = start; i < end; i++)
                    {
                        float center = before[i];
                        if (flooded[i]) { after[i] = center; continue; }
                        double gradient = ReadGradient(i, center, before, adjacent);
                        StoreDense(i, center, gradient, coefficient, retention, after, input, vent, positions, transitions, ref changed, ref pending);
                    }
                }
                else
                {
                    changed |= results[band] & 1;
                    if ((results[band] & 2) != 0)
                        for (int i = start; i < end; i++)
                            if ((before[i] > 0) != (after[i] > 0)) transitions[pending++] = i;
                }
            }
            changeCount = pending;
            return changed;
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static unsafe double ReadGradient(int cell, float center, float* before, int* adjacent)
        {
            int n = cell * 4;
            return (double)(before[adjacent[n]] - center) + (before[adjacent[n + 1]] - center)
                + (before[adjacent[n + 2]] - center) + (before[adjacent[n + 3]] - center);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static unsafe void StoreUnforced(int i, float center, double gradient, double coefficient,
            double retention, float* after, ref int changed, ref int crossing)
        {
            float value = FinalConcentration(center + gradient * coefficient, retention, 0, 0);
            after[i] = value;
            changed |= center != value ? 1 : 0;
            crossing |= (center > 0) != (value > 0) ? 1 : 0;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static unsafe void StoreDense(int i, float center, double gradient, double coefficient, double retention,
            float* after, double* input, double* vent, int* positions, int* transitions, ref int changed, ref int pending)
        {
            float value = FinalConcentration(center + gradient * coefficient, retention, input[i], vent[i]);
            after[i] = value;
            input[i] = 0;
            changed |= center != value ? 1 : 0;
            if ((value > 0) != (positions[i] >= 0)) transitions[pending++] = i;
        }

        private static float FinalConcentration(double transported, double retention, double emission, double vent)
        {
            double value = transported * retention + emission - vent;
            return value <= 0 ? 0 : value >= 100 ? 100 : (float)value;
        }
        public bool CanConsume(string channel, CellCoord cell, float amount) =>
            float.IsFinite(amount) && amount > 0 && grid.HasEnvironment(cell) &&
            species.TryGetValue(channel, out var gas) && gas.Concentration[cell.Y * grid.Width + cell.X] >= amount;

        public void Consume(string channel, CellCoord cell, float amount)
        {
            if (!CanConsume(channel, cell, amount)) throw new InvalidOperationException("Unavailable gas consumption.");
            var gas = species[channel];
            int index = cell.Y * grid.Width + cell.X;
            gas.Concentration[index] -= amount;
            gas.SetActive(index, gas.Concentration[index] > 0 || gas.Input[index] > 0);
            forcedBands[index / BandSize] = true;
            for (int side = 0; side < 4; side++)
            {
                int adjacent = neighbors[index * 4 + side];
                if (adjacent < grid.CellCount) forcedBands[adjacent / BandSize] = true;
            }
            gas.Revision++; airRevision++;
        }
        [Serializable] private sealed class SavedGases { public int version; public SavedGas[] gases; }
        [Serializable] private sealed class SavedGas { public string channel; public int[] cells; public int[] values; }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        //////////////////////////////
        // 디버그 영역 — 단발 값 변경
        //////////////////////////////
        public bool TryAddDebugValue(string channel, CellCoord cell, float amount, out float applied, out string failure)
        {
            applied = 0; failure = null;
            if (!species.TryGetValue(channel, out var gas) || !grid.HasEnvironment(cell)) { failure = "Gas cell unavailable"; return false; }
            int index = cell.Y * grid.Width + cell.X;
            float before = gas.Concentration[index]; gas.Concentration[index] = Math.Min(100, before + amount);
            gas.SetActive(index, gas.Concentration[index] > 0);
            forcedBands[index / BandSize] = true;
            for (int side = 0; side < 4; side++)
            {
                int adjacent = neighbors[index * 4 + side];
                if (adjacent < grid.CellCount) forcedBands[adjacent / BandSize] = true;
            }
            applied = gas.Concentration[index] - before; if (applied != 0) { gas.Revision++; airRevision++; } return true;
        }
#endif
        //////////////////////////////
        // 저장 API 영역
        //////////////////////////////
        public string CaptureCheckpoint()
        {
            var saved = new List<SavedGas>();
            foreach (var gas in species.Values)
            {
                var cells = new List<int>(); var values = new List<int>();
                foreach (int i in gas.Active)
                {
                    int value = (int)Math.Round(gas.Concentration[i]);
                    if (value == 0) continue;
                    cells.Add(i); values.Add(value);
                }
                saved.Add(new SavedGas { channel = gas.Definition.Channel, cells = cells.ToArray(), values = values.ToArray() });
            }
            return UnityEngine.JsonUtility.ToJson(new SavedGases { version = 1, gases = saved.ToArray() });
        }
        public void RestoreCheckpoint(string payload)
        {
            var data = CheckpointValues.Read<SavedGases>(payload);
            CheckpointValues.Require(data.version == 1 && data.gases != null && data.gases.Length == checkpointSpeciesCount, "Invalid gas checkpoint.");
            var expected = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < checkpointSpeciesCount; i++) expected.Add(Definitions[i].Channel);
            foreach (var item in data.gases)
            {
                CheckpointValues.Require(item != null && item.channel != null && expected.Remove(item.channel)
                    && item.cells != null && item.values != null && item.cells.Length == item.values.Length, "Invalid gas species.");
                var gas = species[item.channel]; gas.OutdoorIntegral = 0; gas.Revision++; airRevision++; gas.Active.Clear(); Array.Fill(gas.ActivePositions, -1); var cells = new HashSet<int>();
                Array.Clear(gas.Concentration, 0, gas.Concentration.Length); Array.Clear(gas.Input, 0, gas.Input.Length); Array.Clear(gas.Delta, 0, gas.Delta.Length);
                for (int i = 0; i < item.cells.Length; i++)
                {
                    int cell = item.cells[i], value = item.values[i];
                    CheckpointValues.Require(cell >= 0 && cell < grid.CellCount && cells.Add(cell) && value > 0 && value <= 100
                        && grid.HasEnvironment(cell), "Invalid gas concentration cell.");
                    gas.Concentration[cell] = value; gas.SetActive(cell, true);
                }
            }
            foreach (var gas in species.Values) gas.PreparedBands = 0;
            elapsed = 0; preparedSlices = 0;
            checkpointSpeciesCount = Definitions.Count;
            sourceSeconds = 0;
            Array.Clear(forcedBands, 0, forcedBands.Length);
            Array.Clear(ventilation, 0, ventilation.Length); ventCells.Clear();
        }
        //////////////////////////////
        // 내부 처리 영역 — 공간 변경 때만 연결 재구성
        //////////////////////////////
        public void TopologyChanged(GridChange change, RoomChange roomChange)
        {
            foreach (var delta in change.Cells)
            {
                int cell = delta.Cell.Y * grid.Width + delta.Cell.X;
                validCells++;
                for (int direction = 0; direction < 4; direction++)
                {
                    int edge = grid.CellBoundaryIndex(cell, direction);
                    UpdateConnection(edge, grid.BoundaryAt(edge).Axis);
                    grid.AdjacentCells(edge, out int a, out int b);
                    if (a >= 0) RefreshBand(a / BandSize);
                    if (b >= 0 && (a < 0 || b / BandSize != a / BandSize)) RefreshBand(b / BandSize);
                }
            }
            foreach (var delta in change.Boundaries)
            {
                int edge = grid.BoundaryIndex(delta.Edge);
                UpdateConnection(edge, delta.Edge.Axis);
                grid.AdjacentCells(edge, out int a, out int b);
                if (a >= 0) RefreshBand(a / BandSize);
                if (b >= 0 && (a < 0 || b / BandSize != a / BandSize)) RefreshBand(b / BandSize);
            }
        }

        private void RefreshBand(int band)
        {
            forcedBands[band] = true;
            int start = band * BandSize, end = Math.Min(start + BandSize, grid.CellCount);
            bool open = end - start == BandSize && start >= grid.Width && end <= grid.CellCount - grid.Width;
            for (int i = start; open && i < end; i++)
            {
                int n = i * 4;
                open = neighbors[n] == i - 1 && neighbors[n + 1] == i + 1 &&
                    neighbors[n + 2] == i - grid.Width && neighbors[n + 3] == i + grid.Width;
            }
            openBands[band] = open;
        }
        private void UpdateConnection(int edge, BoundaryAxis axis)
        {
            grid.AdjacentCells(edge, out int a, out int b);
            bool open = grid.GetBoundary(edge).TransmitsHeatAndAir
                && (a < 0 || grid.HasEnvironment(a) && !submerged[a]) && (b < 0 || grid.HasEnvironment(b) && !submerged[b]);
            int direction = axis == BoundaryAxis.Vertical ? 0 : 2;
            // a touches the right/top edge of its cell, b the left/bottom edge.
            if (a >= 0) neighbors[a * 4 + direction + 1] = open ? (b >= 0 ? b : grid.CellCount) : a;
            if (b >= 0) neighbors[b * 4 + direction] = open ? (a >= 0 ? a : grid.CellCount) : b;
            if (a >= 0 && b >= 0) return;
            int cell = a >= 0 ? a : b;
            if (open) outsideCells.Add(cell);
            else
            {
                for (int side = 0; side < 4; side++)
                    if (neighbors[cell * 4 + side] == grid.CellCount) return;
                outsideCells.Remove(cell);
            }
        }
    }
}
