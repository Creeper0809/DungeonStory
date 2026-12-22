using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public readonly struct GasExplosionCell
    {
        public CellCoord Cell { get; }
        public float ConsumedConcentration { get; }
        public int WaveDistance { get; }
        public bool IsSpillover { get; }

        internal GasExplosionCell(CellCoord cell, float consumedConcentration, int waveDistance, bool isSpillover)
        {
            Cell = cell;
            ConsumedConcentration = consumedConcentration;
            WaveDistance = waveDistance;
            IsSpillover = isSpillover;
        }
    }

    public sealed class GasExplosionEvent
    {
        public CellCoord Origin { get; }
        public string Channel { get; }
        public IReadOnlyList<GasExplosionCell> Cells { get; }
        public IReadOnlyList<BoundaryCoord> DestroyedBoundaries { get; }
        public IReadOnlyList<string> AffectedActors { get; }
        public float TotalConsumed { get; }
        public float PeakConcentration { get; }

        internal GasExplosionEvent(
            CellCoord origin,
            string channel,
            IReadOnlyList<GasExplosionCell> cells,
            IReadOnlyList<BoundaryCoord> destroyedBoundaries,
            IReadOnlyList<string> affectedActors,
            float totalConsumed,
            float peakConcentration)
        {
            Origin = origin;
            Channel = channel;
            Cells = cells;
            DestroyedBoundaries = destroyedBoundaries;
            AffectedActors = affectedActors;
            TotalConsumed = totalConsumed;
            PeakConcentration = peakConcentration;
        }
    }

    public sealed partial class GridWorld
    {
        private bool hasCombustibleGases;
        private bool resolvingDeflagration;
        private uint deflagrationSeed = 0x51A7BEEFu;

        private Action<GasExplosionEvent> gasExplosionObserved;
        private Delegate[] gasExplosionObservers = Array.Empty<Delegate>();
        public event Action<GasExplosionEvent> GasExplosionObserved
        {
            add { gasExplosionObserved += value; gasExplosionObservers = gasExplosionObserved?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { gasExplosionObserved -= value; gasExplosionObservers = gasExplosionObserved?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }

        private void RefreshCombustibleGasPresence()
        {
            hasCombustibleGases = false;
            var defs = Environment.GasDefinitions;
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].Combustion.IsCombustible)
                {
                    hasCombustibleGases = true;
                    break;
                }
            }
        }

        // Explicit ignition command for rune traps ([점화]), sparks, spells, and public contract tests.
        public bool TryIgniteGas(CellCoord origin, out GasExplosionEvent report)
        {
            report = null;
            if (ticking || placements.IsNotifying || DemoEnded || !hasCombustibleGases || !Grid.Contains(origin))
                return false;
            return TryIgniteCombustibleGasInternal(origin, "gas-ignition", out report);
        }

        // Automatic ignition during GridWorld.Tick whenever an active fire cell overlaps combustible gas >= LEL.
        private void AdvanceCombustibleGasIgnition()
        {
            if (!hasCombustibleGases || resolvingDeflagration || fire.Query.BurningCount == 0) return;
            int burning = fire.Query.BurningCount;
            for (int i = 0; i < burning; i++)
            {
                var site = fire.Query.ReadBurningAt(i);
                TryIgniteCombustibleGasInternal(site.Cell, site.Id, out _);
            }
        }

        private bool TryIgniteCombustibleGasInternal(CellCoord origin, string source, out GasExplosionEvent primaryReport)
        {
            primaryReport = null;
            if (resolvingDeflagration || !Grid.TryGetCell(origin, out var originCell) || originCell.Area == CellArea.Blocked) return false;

            resolvingDeflagration = true;
            try
            {
                var defs = Environment.GasDefinitions;
                for (int i = 0; i < defs.Count; i++)
                {
                    var gas = defs[i];
                    if (!gas.Combustion.IsCombustible) continue;
                    if (!Environment.Query.TryGetValue(gas.Channel, origin, out float originConc) ||
                        originConc < gas.Combustion.LowerExplosiveLimit)
                        continue;

                    if (ResolveGasDeflagration(origin, source, gas, out var ev))
                    {
                        primaryReport ??= ev;
                        PublishGasExplosion(ev);
                    }
                }
                return primaryReport != null;
            }
            finally
            {
                resolvingDeflagration = false;
            }
        }

        private bool ResolveGasDeflagration(CellCoord origin, string source, GasDefinition gas, out GasExplosionEvent report)
        {
            report = null;
            var comb = gas.Combustion;
            var visited = new HashSet<CellCoord>();
            var queue = new Queue<(CellCoord Cell, int Dist)>();
            var ignited = new List<(CellCoord Cell, float Conc, int Dist)>();
            var spillover = new Dictionary<CellCoord, (float EffectiveConc, int Dist, int DirX, int DirY)>();
            var boundaryPressure = new Dictionary<BoundaryCoord, (double Pressure, CellCoord Inside, CellCoord Outside, int Dist)>();
            var destroyedBoundaries = new List<BoundaryCoord>();
            var testedBoundaries = new HashSet<BoundaryCoord>();

            if (!Environment.Query.TryGetValue(gas.Channel, origin, out float startConc) || startConc < comb.LowerExplosiveLimit)
                return false;

            visited.Add(origin);
            queue.Enqueue((origin, 0));

            // Allow up to 2 propagation passes so an overpressure-shattered door can chain-ignite combustible dust in the next room!
            for (int wavePass = 0; wavePass < 2 && queue.Count > 0; wavePass++)
            {
                while (queue.Count > 0)
                {
                    var (cell, dist) = queue.Dequeue();
                    if (!Environment.Query.TryGetValue(gas.Channel, cell, out float conc) || conc < comb.LowerExplosiveLimit)
                        continue;

                    ignited.Add((cell, conc, dist));

                    // Deterministic 4-neighbor expansion across non-solid boundaries; accumulate overpressure on solid boundaries.
                    InspectNeighbor(cell, new CellCoord(cell.X - 1, cell.Y), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical), conc, dist);
                    InspectNeighbor(cell, new CellCoord(cell.X + 1, cell.Y), new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical), conc, dist);
                    InspectNeighbor(cell, new CellCoord(cell.X, cell.Y - 1), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal), conc, dist);
                    InspectNeighbor(cell, new CellCoord(cell.X, cell.Y + 1), new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal), conc, dist);
                }

                // Consume all ignited combustible dust immediately so no double-burn can occur.
                for (int i = 0; i < ignited.Count; i++)
                {
                    var (cell, conc, _) = ignited[i];
                    if (Environment.Query.TryGetValue(gas.Channel, cell, out float remaining) && remaining > 0f)
                        Environment.TryConsumeGas(gas.Channel, cell, Math.Min(remaining, conc));
                }

                // Apply overpressure damage to adjacent breakable solid boundaries (e.g., closed wooden doors).
                if (comb.BoundaryDamagePerConcentration > 0f && boundaryPressure.Count > 0)
                {
                    var sortedEdges = new List<BoundaryCoord>(boundaryPressure.Keys);
                    sortedEdges.Sort(CompareBoundary);
                    for (int i = 0; i < sortedEdges.Count; i++)
                    {
                        var edge = sortedEdges[i];
                        if (!testedBoundaries.Add(edge)) continue;
                        var info = boundaryPressure[edge];
                        if (info.Pressure <= 0) continue;

                        if (Construction.TryDamageBoundary(edge, info.Pressure, out bool destroyed, out _) && destroyed)
                        {
                            destroyedBoundaries.Add(edge);
                            // Check the cell beyond the shattered boundary: either chain-ignite dust OR create a shockwave spillover jet!
                            if (Grid.TryGetCell(info.Outside, out var spillCell) && spillCell.Area != CellArea.Blocked)
                            {
                                if (Environment.Query.TryGetValue(gas.Channel, info.Outside, out float outConc) &&
                                    outConc >= comb.LowerExplosiveLimit && visited.Add(info.Outside))
                                {
                                    queue.Enqueue((info.Outside, info.Dist + 1));
                                }
                                else
                                {
                                    int dx = info.Outside.X - info.Inside.X;
                                    int dy = info.Outside.Y - info.Inside.Y;
                                    float baseConc = (float)Math.Min(100.0, info.Pressure / Math.Max(0.1f, comb.BoundaryDamagePerConcentration));
                                    RecordSpillover(info.Outside, baseConc * 0.55f, info.Dist + 1, dx, dy);
                                    var second = new CellCoord(info.Outside.X + dx, info.Outside.Y + dy);
                                    if (Grid.TryGetCell(second, out var secondCell) && secondCell.Area != CellArea.Blocked &&
                                        !Grid.GetBoundary(Between(info.Outside, second)).IsSolid)
                                        RecordSpillover(second, baseConc * 0.35f, info.Dist + 2, dx, dy);
                                }
                            }
                        }
                    }
                    boundaryPressure.Clear();
                }
            }

            if (ignited.Count == 0) return false;

            // Build cell lookup for actor damage & emissions.
            var cellEnergy = new Dictionary<CellCoord, (float Conc, int Dist, bool IsSpillover, int DirX, int DirY)>(ignited.Count + spillover.Count);
            var reportCells = new List<GasExplosionCell>(ignited.Count + spillover.Count);
            float totalConsumed = 0f;
            float peakConc = 0f;
            for (int i = 0; i < ignited.Count; i++)
            {
                var (cell, conc, dist) = ignited[i];
                totalConsumed += conc;
                if (conc > peakConc) peakConc = conc;
                cellEnergy[cell] = (conc, dist, false, cell.X - origin.X, cell.Y - origin.Y);
                reportCells.Add(new GasExplosionCell(cell, conc, dist, isSpillover: false));
            }
            foreach (var kv in spillover)
            {
                if (cellEnergy.ContainsKey(kv.Key)) continue;
                cellEnergy[kv.Key] = (kv.Value.EffectiveConc, kv.Value.Dist, true, kv.Value.DirX, kv.Value.DirY);
                reportCells.Add(new GasExplosionCell(kv.Key, kv.Value.EffectiveConc, kv.Value.Dist, isSpillover: true));
            }

            // Emit heat & smoke byproduct into Environment, and ignite flammable facilities/items via FireSimulation!
            bool emitSmoke = comb.SmokeChannel != null && comb.SmokePerConcentration > 0f &&
                Environment.Query.TryGetValue(comb.SmokeChannel, origin, out _);
            var emissions = new List<EnvironmentEmission>(ignited.Count * (emitSmoke ? 2 : 1));
            for (int i = 0; i < ignited.Count; i++)
            {
                var (cell, conc, _) = ignited[i];
                if (comb.HeatPerConcentration > 0f)
                    emissions.Add(new EnvironmentEmission(EnvironmentChannels.Temperature, cell, conc * comb.HeatPerConcentration));
                if (emitSmoke)
                    emissions.Add(new EnvironmentEmission(comb.SmokeChannel, cell, conc * comb.SmokePerConcentration));
                if (comb.SecondaryFireExposure > 0f)
                    fire.Ignition.TryExposeAt(cell, comb.SecondaryFireExposure * Math.Max(1f, conc / Math.Max(1f, comb.LowerExplosiveLimit)));
            }
            if (emissions.Count > 0)
                Environment.Emissions.Deposit(emissions.ToArray());

            // Apply authoritative body damage, armor/clothing wear, burn status, and shockwave knockback to present actors!
            var victimIds = new List<string>();
            foreach (var actor in actors.Members)
            {
                if (actor.OnExpedition) continue;
                if (!cellEnergy.TryGetValue(actor.Cell, out _)) continue;
                if (!actors.TryReadParticipantHealth(actor.Id, out _)) continue;
                victimIds.Add(actor.Id);
            }
            victimIds.Sort(StringComparer.Ordinal);

            var affectedActors = new List<string>(victimIds.Count);
            for (int i = 0; i < victimIds.Count; i++)
            {
                string actorId = victimIds[i];
                if (!actors.TryFind(actorId, out var person) || !cellEnergy.TryGetValue(person.Cell, out var blast)) continue;

                double dmgAmount = blast.Conc * comb.BlastDamagePerConcentration;
                bool touched = false;
                if (dmgAmount > 0.0)
                {
                    double armorWear = Math.Clamp(dmgAmount * 0.012, 0.08, 0.65);
                    if (actors.TryApplyWeaponDamage(actorId, unchecked(++deflagrationSeed),
                        new BodyDamage(dmgAmount, 0.35, BodyDamageKind.Blunt, nonlethal: false, armorWear: armorWear), out _))
                        touched = true;
                }

                double burnMult = blast.IsSpillover ? 0.65 : 1.0;
                double suppression = Math.Clamp(dmgAmount * 0.025, 0.2, 1.5);
                if ((comb.BurnSeconds > 0f && comb.BurnPotency > 0f) || suppression > 0.0)
                {
                    if (actors.TryApplyCombatStatus(actorId, suppression, 0, 0,
                        comb.BurnSeconds * burnMult, comb.BurnPotency * burnMult))
                        touched = true;
                }

                if (comb.ImpulseStrength > 0f)
                {
                    double dx = blast.DirX;
                    double dy = blast.DirY;
                    if (dx == 0 && dy == 0) dx = 1.0; // Away from zero-offset epicenter deterministically
                    // True radial blast direction clamped against the floor plane so horizontal shockwaves
                    // propel bodies cleanly through shattered 2-cell doorways without clipping upper lintels.
                    double launchY = Math.Max(0.0, dy);
                    double impulseMag = blast.Conc * comb.ImpulseStrength * (blast.IsSpillover ? 0.75 : 1.0);
                    TryImpulse(actorId, source, dx, launchY, impulseMag);
                }

                if (touched) affectedActors.Add(actorId);
            }

            report = new GasExplosionEvent(
                origin,
                gas.Channel,
                reportCells.AsReadOnly(),
                destroyedBoundaries.AsReadOnly(),
                affectedActors.AsReadOnly(),
                totalConsumed,
                peakConc);
            return true;

            void InspectNeighbor(CellCoord from, CellCoord to, BoundaryCoord edge, float conc, int dist)
            {
                if (!Grid.ContainsBoundary(edge)) return;
                var boundary = Grid.GetBoundary(edge);
                if (boundary.IsSolid)
                {
                    if (comb.BoundaryDamagePerConcentration > 0f)
                    {
                        double add = conc * comb.BoundaryDamagePerConcentration;
                        if (boundaryPressure.TryGetValue(edge, out var cur))
                            boundaryPressure[edge] = (Math.Min(500.0, cur.Pressure + add), cur.Inside, cur.Outside, Math.Min(cur.Dist, dist));
                        else
                            boundaryPressure[edge] = (Math.Min(500.0, add), from, to, dist);
                    }
                    return;
                }
                if (!Grid.TryGetCell(to, out var targetCell) || targetCell.Area == CellArea.Blocked) return;
                if (!visited.Add(to)) return;
                if (Environment.Query.TryGetValue(gas.Channel, to, out float nextConc) && nextConc >= comb.LowerExplosiveLimit)
                    queue.Enqueue((to, dist + 1));
            }

            void RecordSpillover(CellCoord cell, float effConc, int dist, int dx, int dy)
            {
                if (effConc <= 0f) return;
                if (!spillover.TryGetValue(cell, out var cur) || effConc > cur.EffectiveConc)
                    spillover[cell] = (effConc, dist, dx, dy);
            }
        }

        private static BoundaryCoord Between(CellCoord a, CellCoord b) =>
            a.X == b.X
                ? new BoundaryCoord(a.X, Math.Max(a.Y, b.Y), BoundaryAxis.Horizontal)
                : new BoundaryCoord(Math.Max(a.X, b.X), a.Y, BoundaryAxis.Vertical);

        private static int CompareBoundary(BoundaryCoord a, BoundaryCoord b)
        {
            int c = a.X.CompareTo(b.X);
            if (c != 0) return c;
            c = a.Y.CompareTo(b.Y);
            if (c != 0) return c;
            return a.Axis.CompareTo(b.Axis);
        }

        private void PublishGasExplosion(GasExplosionEvent ev)
        {
            var list = gasExplosionObservers;
            for (int i = 0; i < list.Length; i++)
                ((Action<GasExplosionEvent>)list[i])(ev);
        }
    }
}
