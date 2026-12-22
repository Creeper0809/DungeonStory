using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed class LiquidConductionEvent
    {
        public CellCoord Origin { get; }
        public IReadOnlyList<CellCoord> ElectrifiedCells { get; }
        public IReadOnlyList<string> AffectedActors { get; }
        public double Power { get; }

        internal LiquidConductionEvent(CellCoord origin, IReadOnlyList<CellCoord> cells, IReadOnlyList<string> actors, double power)
        {
            Origin = origin;
            ElectrifiedCells = cells;
            AffectedActors = actors;
            Power = power;
        }
    }

    public readonly struct LiquidBoilNotice
    {
        public CellCoord Cell { get; }
        public string VaporChannel { get; }
        public float Amount { get; }

        internal LiquidBoilNotice(CellCoord cell, string vaporChannel, float amount)
        {
            Cell = cell;
            VaporChannel = vaporChannel;
            Amount = amount;
        }
    }

    public sealed partial class GridWorld
    {
        private bool hasContactGases;
        private bool hasCondensingGases;
        private readonly HashSet<CellCoord> burningLiquidSet = new();
        private readonly List<CellCoord> burningLiquidList = new();
        private readonly Dictionary<CellCoord, double> liquidBurnWork = new();
        private readonly Dictionary<CellCoord, double> liquidBoilWork = new();
        private readonly Dictionary<CellCoord, double> gasCondenseWork = new();
        private readonly List<CellCoord> scratchOccupiedLiquids = new(64);
        private readonly List<CellCoord> scratchNewPoolFires = new(16);
        private readonly List<CellCoord> scratchConductionCells = new(32);
        private readonly List<string> scratchConductionActors = new(16);
        private readonly Queue<(CellCoord Cell, int Dist)> scratchConductionQueue = new();
        private readonly HashSet<CellCoord> scratchConductionVisited = new();
        private readonly EnvironmentEmission[] envReactionEmission1 = new EnvironmentEmission[1];
        private readonly EnvironmentEmission[] envReactionEmission2 = new EnvironmentEmission[2];
        private uint envReactionSeed = 0x71E4A931u;

        public int BurningLiquidCellCount => burningLiquidList.Count;
        public CellCoord ReadBurningLiquidCell(int index) => burningLiquidList[index];
        public bool IsLiquidBurningAt(CellCoord cell) => burningLiquidSet.Contains(cell);

        public event Action<LiquidConductionEvent> LiquidConductionObserved;
        public event Action<LiquidBoilNotice> LiquidBoilObserved;
        public event Action<CellCoord> LiquidPoolIgnited;

        private void RefreshContactGasPresence()
        {
            hasContactGases = false;
            hasCondensingGases = false;
            var defs = Environment.GasDefinitions;
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].Contact.HasContact) hasContactGases = true;
                if (defs[i].Condensation.CanCondense) hasCondensingGases = true;
            }
        }

        public bool TryIgniteLiquidPool(CellCoord origin)
        {
            if (liquids == null || !Grid.Contains(origin)) return false;
            return TryIgniteLiquidPoolInternal(origin);
        }

        private bool TryIgniteLiquidPoolInternal(CellCoord cell)
        {
            if (liquids == null || liquids.Query.UnitsAt(cell) <= 0) return false;
            string fluid = liquids.Query.FluidAt(cell);
            if (!liquids.TryReadMaterial(fluid, out var material) || !material.Reactions.IsFlammable) return false;
            if (!burningLiquidSet.Add(cell)) return false;
            burningLiquidList.Add(cell);
            LiquidPoolIgnited?.Invoke(cell);
            return true;
        }

        public bool TryElectrifyLiquidPool(CellCoord origin, string source, double power, out LiquidConductionEvent report)
        {
            report = null;
            if (liquids == null || !Grid.Contains(origin) || !double.IsFinite(power) || power <= 0) return false;
            if (liquids.Query.UnitsAt(origin) <= 0) return false;
            string startFluid = liquids.Query.FluidAt(origin);
            if (!liquids.TryReadMaterial(startFluid, out var startMat) || !startMat.Reactions.IsConductive) return false;

            scratchConductionVisited.Clear();
            scratchConductionQueue.Clear();
            scratchConductionCells.Clear();
            scratchConductionActors.Clear();

            int maxRange = startMat.Reactions.MaxConductionRange;
            double damageMult = startMat.Reactions.ConductionDamageMultiplier;

            scratchConductionVisited.Add(origin);
            scratchConductionQueue.Enqueue((origin, 0));

            while (scratchConductionQueue.Count > 0)
            {
                var (cell, dist) = scratchConductionQueue.Dequeue();
                scratchConductionCells.Add(cell);
                if (dist >= maxRange) continue;

                EnqueueConductiveNeighbor(cell, new CellCoord(cell.X - 1, cell.Y), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical), dist);
                EnqueueConductiveNeighbor(cell, new CellCoord(cell.X + 1, cell.Y), new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical), dist);
                EnqueueConductiveNeighbor(cell, new CellCoord(cell.X, cell.Y - 1), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal), dist);
                EnqueueConductiveNeighbor(cell, new CellCoord(cell.X, cell.Y + 1), new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal), dist);
            }

            if (scratchConductionCells.Count == 0) return false;

            // Shock every local actor standing on any electrified puddle cell (even shallow 1% puddles!).
            foreach (var actor in actors.Members)
            {
                if (actor.OnExpedition || !scratchConductionVisited.Contains(actor.Cell)) continue;
                if (!actors.TryReadParticipantHealth(actor.Id, out var health) || health.Down) continue;
                scratchConductionActors.Add(actor.Id);

                double shockDamage = Math.Max(0.5, power * damageMult);
                actors.TryApplyWeaponDamage(actor.Id, unchecked(++envReactionSeed),
                    new BodyDamage(shockDamage, 0.1, BodyDamageKind.Blunt, nonlethal: false), out _);
                TryAddCappedActorStatus(actor.Id, "#combat-shock", Math.Max(1.0, power), 3.0, source);
                TryAddCappedActorStatus(actor.Id, "#combat-stun", 1.0, 3.0, source);
            }

            report = new LiquidConductionEvent(
                origin,
                scratchConductionCells.ToArray(),
                scratchConductionActors.ToArray(),
                power);
            LiquidConductionObserved?.Invoke(report);
            return true;

            void EnqueueConductiveNeighbor(CellCoord from, CellCoord to, BoundaryCoord edge, int dist)
            {
                if (!Grid.Contains(to) || scratchConductionVisited.Contains(to)) return;
                if (Grid.GetBoundary(edge).IsSolid) return;
                if (liquids.Query.UnitsAt(to) <= 0) return;
                string f = liquids.Query.FluidAt(to);
                if (!liquids.TryReadMaterial(f, out var m) || !m.Reactions.IsConductive) return;
                scratchConductionVisited.Add(to);
                scratchConductionQueue.Enqueue((to, dist + 1));
            }
        }

        private void NotifyLandingInLiquid(string actorId)
        {
            if (liquids == null || string.IsNullOrEmpty(actorId) || !actors.TryFind(actorId, out var person) || person.OnExpedition)
                return;
            var cell = person.Cell;
            if (liquids.Query.UnitsAt(cell) <= 0) return;
            string fluid = liquids.Query.FluidAt(cell);
            if (!liquids.TryReadMaterial(fluid, out var mat) || !mat.Reactions.HasLandingSplash) return;
            TryAddCappedActorStatus(actorId, mat.Reactions.ContactStatusId, mat.Reactions.LandingSplashAmount,
                mat.Reactions.ContactMaxAmount, null);
        }

        private void NotifyCombatElementAtCell(CellCoord cell, string impactTag, string source, double power)
        {
            if (liquids == null || !Grid.Contains(cell)) return;
            if (string.Equals(impactTag, "#combat-flame", StringComparison.Ordinal))
            {
                TryIgniteLiquidPoolInternal(cell);
            }
            else if (string.Equals(impactTag, "#combat-shock", StringComparison.Ordinal))
            {
                TryElectrifyLiquidPool(cell, source, Math.Max(1.0, power), out _);
            }
            else if (string.Equals(impactTag, "#combat-freeze", StringComparison.Ordinal) && hasCondensingGases)
            {
                TryFlashCondenseGasAt(cell, Math.Max(1.0, power));
            }
        }

        public bool TryFlashCondenseGasAt(CellCoord cell, double power = 1.0)
        {
            if (liquids == null || !hasCondensingGases || !Grid.Contains(cell) || !double.IsFinite(power) || power <= 0)
                return false;
            bool condensedAny = false;
            var defs = Environment.GasDefinitions;
            for (int i = 0; i < defs.Count; i++)
            {
                var cond = defs[i].Condensation;
                if (!cond.CanCondense || !liquids.TryReadMaterial(cond.LiquidKind, out _)) continue;
                if (!Environment.Query.TryGetValue(defs[i].Channel, cell, out float conc) || conc < cond.ThresholdConcentration)
                    continue;
                float spend = Math.Min(conc, (float)(cond.CondenseGasPerSecond * Math.Min(3.0, power)));
                int units = Math.Max(1, (int)Math.Floor(spend * cond.LiquidUnitsPerGas));
                int cap = liquids.DepositCapacity(cell, cond.LiquidKind);
                units = Math.Min(units, cap);
                if (units <= 0) continue;
                if (Environment.TryConsumeGas(defs[i].Channel, cell, spend) && liquids.TryDeposit(cell, cond.LiquidKind, units))
                    condensedAny = true;
            }
            return condensedAny;
        }

        private void AdvanceEnvironmentalReactions(double seconds)
        {
            if (seconds <= 0) return;
            AdvanceGasActorContact(seconds);
            AdvanceOutdoorRainWetness(seconds);
            if (liquids == null) return;
            AdvanceGasCondensation(seconds);
            AdvanceLiquidActorContact(seconds);
            AdvanceLiquidEnvironmentReactions(seconds);
        }

        private void AdvanceOutdoorRainWetness(double seconds)
        {
            var reading = Weather;
            if (reading.Kind != WeatherKind.Rain || reading.PrecipitationIntensity <= 0.05f) return;
            double delta = 0.35 * reading.PrecipitationIntensity * seconds;
            foreach (var actor in actors.Members)
            {
                if (actor.OnExpedition || !Grid.TryGetCell(actor.Cell, out var cell) || cell.Area != CellArea.Exterior)
                    continue;
                if (HasOverheadRoof(actor.Cell)) continue;
                TryAddCappedActorStatus(actor.Id, "#wet", delta, 2.0, null);
            }
        }

        private bool HasOverheadRoof(CellCoord cell)
        {
            for (int y = cell.Y + 1; y <= Grid.Height; y++)
            {
                var edge = new BoundaryCoord(cell.X, y, BoundaryAxis.Horizontal);
                if (Grid.ContainsBoundary(edge) && Grid.GetBoundary(edge).IsSolid) return true;
            }
            return false;
        }

        private void AdvanceGasCondensation(double seconds)
        {
            if (!hasCondensingGases || liquids == null) return;
            var defs = Environment.GasDefinitions;
            for (int g = 0; g < defs.Count; g++)
            {
                var cond = defs[g].Condensation;
                if (!cond.CanCondense || !liquids.TryReadMaterial(cond.LiquidKind, out _)) continue;
                string channel = defs[g].Channel;
                for (int y = 0; y < Grid.Height; y++)
                {
                    for (int x = 0; x < Grid.Width; x++)
                    {
                        var cell = new CellCoord(x, y);
                        if (!Environment.Query.TryGetValue(channel, cell, out float conc) || conc < cond.ThresholdConcentration)
                            continue;
                        if (!Environment.Query.TryGetValue(EnvironmentChannels.Temperature, cell, out float temp) || temp > cond.BelowTemperature)
                            continue;
                        // Only condense onto cells with solid floor support or existing liquid so droplets don't float in midair.
                        var floor = new BoundaryCoord(x, y, BoundaryAxis.Horizontal);
                        if (y > 0 && Grid.ContainsBoundary(floor) && !Grid.GetBoundary(floor).IsSolid && liquids.Query.UnitsAt(cell) == 0)
                            continue;
                        float maxSpend = Math.Min(conc, (float)(cond.CondenseGasPerSecond * seconds));
                        if (maxSpend <= 0f) continue;
                        gasCondenseWork.TryGetValue(cell, out double acc);
                        acc += maxSpend * cond.LiquidUnitsPerGas;
                        int whole = Math.Min((int)Math.Floor(acc), liquids.DepositCapacity(cell, cond.LiquidKind));
                        if (whole > 0)
                        {
                            float gasSpent = Math.Min(conc, whole / cond.LiquidUnitsPerGas);
                            if (Environment.TryConsumeGas(channel, cell, gasSpent) && liquids.TryDeposit(cell, cond.LiquidKind, whole))
                            {
                                acc -= whole;
                                if (acc <= 1e-6) gasCondenseWork.Remove(cell);
                                else gasCondenseWork[cell] = acc;
                            }
                        }
                        else if (acc > 0)
                        {
                            gasCondenseWork[cell] = acc;
                        }
                    }
                }
            }
        }

        private void AdvanceGasActorContact(double seconds)
        {
            if (!hasContactGases) return;
            var defs = Environment.GasDefinitions;
            foreach (var actor in actors.Members)
            {
                if (actor.OnExpedition || !Grid.Contains(actor.Cell)) continue;
                for (int i = 0; i < defs.Count; i++)
                {
                    var contact = defs[i].Contact;
                    if (!contact.HasContact) continue;
                    if (!Environment.Query.TryGetValue(defs[i].Channel, actor.Cell, out float conc) ||
                        conc < contact.ThresholdConcentration)
                        continue;
                    double delta = contact.RatePerSecond * seconds;
                    TryAddCappedActorStatus(actor.Id, contact.ContactStatusId, delta, contact.MaxAmount, null);
                }
            }
        }

        private void AdvanceLiquidActorContact(double seconds)
        {
            if (liquids.Query.OccupiedCells.Count == 0 && burningLiquidList.Count == 0) return;
            foreach (var actor in actors.Members)
            {
                if (actor.OnExpedition || !Grid.Contains(actor.Cell)) continue;
                var cell = actor.Cell;
                int units = liquids.Query.UnitsAt(cell);
                if (units <= 0) continue;
                string fluid = liquids.Query.FluidAt(cell);
                if (!liquids.TryReadMaterial(fluid, out var mat)) continue;
                var r = mat.Reactions;

                // 1. Depth-gated actor status contact (shallow puddles do not coat your head!).
                if (r.HasContactStatus)
                {
                    float depthPercent = Math.Max(liquids.Query.DepthAt(cell), ReadImmersionPosture(actor)) * 100f;
                    if (depthPercent >= r.ContactMinDepthPercent)
                    {
                        TryAddCappedActorStatus(actor.Id, r.ContactStatusId, r.ContactRatePerSecond * seconds,
                            r.ContactMaxAmount, null);
                    }
                }

                // 6. Corrosive puddle wears armor even at ankle depth.
                if (r.ArmorCorrosionPerSecond > 0f)
                {
                    double wear = Math.Min(1.0, r.ArmorCorrosionPerSecond * seconds);
                    if (wear > 0) equipment.TryCorrodeArmor(actor.Id, wear);
                }

                // 3. Standing in a burning flammable liquid pool deals continuous burn & contact flame.
                if (burningLiquidSet.Contains(cell) && r.BurnContactDamagePerSecond > 0f)
                {
                    actors.TryApplyCombatStatus(actor.Id, 0, 0, 0, 2.0, r.BurnContactDamagePerSecond);
                    TryAddCappedActorStatus(actor.Id, "#combat-flame", 0.75 * seconds, 3.0, null);
                }
            }
        }

        private void AdvanceLiquidEnvironmentReactions(double seconds)
        {
            var occupied = liquids.Query.OccupiedCells;
            if (occupied.Count == 0)
            {
                if (burningLiquidList.Count > 0) ClearBurningLiquids();
                return;
            }

            // Snapshot sparse occupied cells because burning/boiling withdraws integer liquid units.
            scratchOccupiedLiquids.Clear();
            for (int i = 0; i < occupied.Count; i++) scratchOccupiedLiquids.Add(occupied[i]);
            scratchNewPoolFires.Clear();

            for (int i = 0; i < scratchOccupiedLiquids.Count; i++)
            {
                var cell = scratchOccupiedLiquids[i];
                int units = liquids.Query.UnitsAt(cell);
                if (units <= 0)
                {
                    RemoveBurningLiquid(cell);
                    continue;
                }
                string fluid = liquids.Query.FluidAt(cell);
                if (!liquids.TryReadMaterial(fluid, out var mat)) continue;
                var r = mat.Reactions;

                bool hasFacilityFire = fire.Query.TryReadExposure(cell, out _);
                bool hasTemp = Environment.Query.TryGetValue(EnvironmentChannels.Temperature, cell, out float temp);

                // 4a. Extinguishing liquid (e.g. water) suppresses active fire at this cell and generates steam.
                if (r.ExtinguishesFire)
                {
                    RemoveBurningLiquid(cell);
                    if (hasFacilityFire)
                    {
                        double suppressPower = r.ExtinguishPowerPerSecond * seconds;
                        bool suppressedAny = false;
                        for (int fIdx = fire.Query.BurningCount - 1; fIdx >= 0; fIdx--)
                        {
                            var site = fire.Query.ReadBurningAt(fIdx);
                            if (site.Cell != cell) continue;
                            if (fireResponse.TrySuppress(site.Id, site.Generation, suppressPower))
                                suppressedAny = true;
                        }
                        if (suppressedAny)
                        {
                            int consume = Math.Min(units, Math.Max(1, (int)Math.Ceiling(suppressPower * 4.0)));
                            if (consume > 0 && liquids.TryWithdraw(cell, fluid, consume, () => true))
                            {
                                units -= consume;
                                if (!string.IsNullOrEmpty(r.VaporChannel) && r.VaporPerLiquidUnit > 0f)
                                {
                                    float vapor = consume * r.VaporPerLiquidUnit;
                                    EmitSingleChannel(cell, r.VaporChannel, vapor);
                                    LiquidBoilObserved?.Invoke(new LiquidBoilNotice(cell, r.VaporChannel, vapor));
                                }
                            }
                        }
                    }
                }

                // 4b. Boiling / evaporation when temperature >= BoilingPoint or active fire overlaps cell.
                if (units > 0 && r.CanBoil && ((hasTemp && temp >= r.BoilingPoint) || hasFacilityFire))
                {
                    double excessFactor = hasTemp && temp > r.BoilingPoint ? 1.0 + Math.Min(3.0, (temp - r.BoilingPoint) / 40.0) : 1.0;
                    liquidBoilWork.TryGetValue(cell, out double acc);
                    acc += r.BoilUnitsPerSecond * excessFactor * seconds;
                    int whole = Math.Min(units, (int)Math.Floor(acc));
                    if (whole > 0 && liquids.TryWithdraw(cell, fluid, whole, () => true))
                    {
                        acc -= whole;
                        units -= whole;
                        float vapor = whole * r.VaporPerLiquidUnit;
                        EmitSingleChannel(cell, r.VaporChannel, vapor);
                        LiquidBoilObserved?.Invoke(new LiquidBoilNotice(cell, r.VaporChannel, vapor));
                    }
                    if (units <= 0 || acc <= 1e-6) liquidBoilWork.Remove(cell);
                    else liquidBoilWork[cell] = acc;
                }

                // 3. Flammable pool fire auto-ignition & spread & burning.
                if (units > 0 && r.IsFlammable)
                {
                    bool burning = burningLiquidSet.Contains(cell);
                    if (!burning && (hasFacilityFire || (hasTemp && temp >= r.AutoIgnitionTemperature) || HasAdjacentBurningPool(cell)))
                    {
                        scratchNewPoolFires.Add(cell);
                    }
                    else if (burning)
                    {
                        liquidBurnWork.TryGetValue(cell, out double burnAcc);
                        burnAcc += r.BurnUnitsPerSecond * seconds;
                        int burned = Math.Min(units, (int)Math.Floor(burnAcc));
                        if (burned > 0 && liquids.TryWithdraw(cell, fluid, burned, () => true))
                        {
                            burnAcc -= burned;
                            units -= burned;
                            float heat = burned * r.BurnHeatPerUnit;
                            float gasAmt = r.BurnGasChannel != null ? burned * r.BurnGasPerUnit : 0f;
                            EmitHeatAndGas(cell, heat, r.BurnGasChannel, gasAmt);
                            fire.Ignition.TryExposeAt(cell, burned * 0.15);
                            if (hasCombustibleGases) TryIgniteCombustibleGasInternal(cell, "pool-fire", out _);
                        }
                        if (units <= 0)
                        {
                            liquidBurnWork.Remove(cell);
                            RemoveBurningLiquid(cell);
                        }
                        else
                        {
                            liquidBurnWork[cell] = burnAcc;
                        }
                    }
                }
                else if (burningLiquidSet.Contains(cell))
                {
                    RemoveBurningLiquid(cell);
                }

                // 6. Corrosive puddle damages facilities at cell & bordering solid boundaries.
                if (units > 0 && r.CorrosionDamagePerSecond > 0f)
                {
                    double dmg = r.CorrosionDamagePerSecond * seconds;
                    var facilities = Facilities.Snapshots;
                    for (int f = 0; f < facilities.Count; f++)
                    {
                        var fac = facilities[f];
                        if (fac.Cell == cell && !fac.Ruined && fac.Definition.Durability != null)
                            FacilitySimulation.TryApplyEnvironmentalDamage(fac.Id, dmg);
                    }
                    double edgeDmg = dmg * 0.5;
                    DamageSolidBoundaryIfPresent(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical), edgeDmg);
                    DamageSolidBoundaryIfPresent(new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical), edgeDmg);
                    DamageSolidBoundaryIfPresent(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal), edgeDmg);
                    DamageSolidBoundaryIfPresent(new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal), edgeDmg);
                }
            }

            // Ignite newly spread / auto-ignited pool cells for next tick's combustion.
            for (int i = 0; i < scratchNewPoolFires.Count; i++)
                TryIgniteLiquidPoolInternal(scratchNewPoolFires[i]);

            // Prune any burning entries whose cells dried up due to flow/pumping.
            for (int i = burningLiquidList.Count - 1; i >= 0; i--)
            {
                var c = burningLiquidList[i];
                if (liquids.Query.UnitsAt(c) <= 0) RemoveBurningLiquid(c);
            }
        }

        private bool HasAdjacentBurningPool(CellCoord cell)
        {
            if (burningLiquidSet.Count == 0) return false;
            return IsOpenBurningNeighbor(cell, new CellCoord(cell.X - 1, cell.Y), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical))
                || IsOpenBurningNeighbor(cell, new CellCoord(cell.X + 1, cell.Y), new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical))
                || IsOpenBurningNeighbor(cell, new CellCoord(cell.X, cell.Y - 1), new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal))
                || IsOpenBurningNeighbor(cell, new CellCoord(cell.X, cell.Y + 1), new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal));

            bool IsOpenBurningNeighbor(CellCoord _, CellCoord neighbor, BoundaryCoord edge) =>
                Grid.Contains(neighbor) && burningLiquidSet.Contains(neighbor) && !Grid.GetBoundary(edge).IsSolid;
        }

        private void RemoveBurningLiquid(CellCoord cell)
        {
            if (!burningLiquidSet.Remove(cell)) return;
            burningLiquidList.Remove(cell);
            liquidBurnWork.Remove(cell);
        }

        private void ClearBurningLiquids()
        {
            burningLiquidSet.Clear();
            burningLiquidList.Clear();
            liquidBurnWork.Clear();
        }

        private void DamageSolidBoundaryIfPresent(BoundaryCoord edge, double damage)
        {
            if (damage <= 0 || !Grid.ContainsBoundary(edge)) return;
            if (!Grid.GetBoundary(edge).IsSolid) return;
            Construction.TryDamageBoundary(edge, damage, out _, out _);
        }

        private void TryAddCappedActorStatus(string actorId, string statusId, double delta, double cap, string source)
        {
            if (delta <= 0 || cap <= 0 || string.IsNullOrEmpty(statusId)) return;
            double current = actors.Bodies.ReadCombatStatus(actorId, statusId);
            if (current >= cap) return;
            double add = Math.Min(delta, cap - current);
            if (add > 1e-6 && actors.Bodies.CanAddCombatStatus(actorId, statusId, add))
                actors.Bodies.TryAddCombatStatus(actorId, statusId, add, source);
        }

        private void EmitSingleChannel(CellCoord cell, string channel, float amount)
        {
            if (amount <= 0f || string.IsNullOrEmpty(channel) || !simulation.Environment.CanReceiveEmission(channel, cell)) return;
            envReactionEmission1[0] = new EnvironmentEmission(channel, cell, amount);
            simulation.Environment.Emissions.Deposit(envReactionEmission1);
        }

        private void EmitHeatAndGas(CellCoord cell, float heat, string gasChannel, float gasAmount)
        {
            bool emitHeat = heat > 0f && simulation.Environment.CanReceiveEmission(EnvironmentChannels.Temperature, cell);
            bool emitGas = gasAmount > 0f && !string.IsNullOrEmpty(gasChannel) && simulation.Environment.CanReceiveEmission(gasChannel, cell);
            if (emitHeat && emitGas)
            {
                envReactionEmission2[0] = new EnvironmentEmission(EnvironmentChannels.Temperature, cell, heat);
                envReactionEmission2[1] = new EnvironmentEmission(gasChannel, cell, gasAmount);
                simulation.Environment.Emissions.Deposit(envReactionEmission2);
            }
            else if (emitHeat) EmitSingleChannel(cell, EnvironmentChannels.Temperature, heat);
            else if (emitGas) EmitSingleChannel(cell, gasChannel, gasAmount);
        }
    }
}
