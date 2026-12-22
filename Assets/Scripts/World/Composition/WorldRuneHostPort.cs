using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Defense;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Runes;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        internal sealed class WorldRuneHostPort : IRuneHostWorldPort, IRuneMixedMaterialPort,
            IRuneEngravingPayment, IRuneTrapRelayPort, IRuneChainTargetPort, IRuneBounceTrajectoryPort,
            IRuneEnvironmentHookPort, IDefenseCircuitHook
        {
            private const string Empty = "탄약/재료 부족";
            private readonly GridWorld world;
            private readonly List<StockReservation> payments = new(8);
            private readonly List<string> occupants = new(512);
            private long roster = -1;
            private readonly List<CombatStatusSnapshot> statuses = new(16);
            private readonly List<CombatStatusCost> costs = new(16);
            private readonly EnvironmentEmission[] emission = new EnvironmentEmission[1];
            private readonly Dictionary<string, string> personalKeys = new(StringComparer.Ordinal);
            private readonly Dictionary<string, string> facilityKeys = new(StringComparer.Ordinal);
            private string attackingWeapon, attacker;
            private bool forwarding, filterReaction;
            private string reactionSource;
            private int targetCount, invocation;
            private uint seed;
            internal bool BacklashActive { get; private set; }
            internal WorldRuneHostPort(GridWorld world) => this.world = world;

            internal void BeginAttack(string instance, string actor)
            {
                attackingWeapon = instance;
                attacker = actor;
            }
            internal void EndAttack() { attackingWeapon = attacker = null; }

            internal bool TryResolve(CircuitHostKey host, out string actor, out CellCoord origin)
            {
                actor = null;
                origin = default;
                if (host.HostId == null) return false;
                if (host.Kind == CircuitHostKind.Trap)
                {
                    if (!world.Facilities.TryGetSnapshot(host.HostId, out var trap) ||
                        trap.Definition.TrapFrame == null || trap.Ruined) return false;
                    origin = trap.Cell;
                    return true;
                }
                if (host.Kind == CircuitHostKind.Character) actor = host.HostId;
                else if (host.HostId == attackingWeapon) actor = attacker;
                else if (!world.equipment.TryReadWeaponWearer(host.HostId, out actor)) return false;
                if (!world.actors.TryFind(actor, out var person) || person.OnExpedition) return false;
                origin = person.Cell;
                return true;
            }

            internal string Container(CircuitHostKey host)
            {
                if (!TryResolve(host, out string actor, out _)) return null;
                if (actor == null) return FacilityKey(host.HostId);
                if (!personalKeys.TryGetValue(actor, out var key))
                    personalKeys.Add(actor, key = IndividualContainerKey.Character(actor));
                return key;
            }

            private string FacilityKey(string id)
            {
                if (!facilityKeys.TryGetValue(id, out var key))
                    facilityKeys.Add(id, key = IndividualContainerKey.Facility(id));
                return key;
            }

            public bool TryConsumeMaterial(CircuitHostKey host, string itemId, int units, out string failureReason) =>
                Consume(host, itemId, null, units, out failureReason);

            public bool TryConsumePair(CircuitHostKey host, string primaryItemId, string secondaryItemId,
                int unitsPerItem, out string failureReason) =>
                Consume(host, primaryItemId, secondaryItemId, unitsPerItem, out failureReason);

            private bool Consume(CircuitHostKey host, string first, string second, int units, out string failureReason)
            {
                failureReason = Empty;
                string container = Container(host);
                var items = world.individualItems;
                if (units <= 0 || items.AvailableContents(container, first) < (first == second ? units * 2L : units)
                    || second != null && items.AvailableContents(container, second) < units ||
                    !items.TryReserveContents(container, "rune", first, units, out var claim, out int held)) return false;
                // Both stacks belong to the same physical container and commit as one outgoing load.
                if (held != units || second != null && !claim.TryExtend(second, units) || !claim.Consume())
                {
                    if (!claim.Release()) throw new InvalidOperationException("Cannot release rune material claim.");
                    return false;
                }
                failureReason = null;
                return true;
            }

            public bool TryPay(RuneEngravingOperation operation, string mineralItemId, int mineralUnits,
                string catalystItemId, out string reason)
            {
                reason = "창고의 각인 광물 또는 촉매가 부족합니다.";
                bool catalyst = catalystItemId != null;
                if (mineralUnits < 0 || world.ReadAvailableWarehouseItemStock(mineralItemId) <
                    mineralUnits + (catalyst && mineralItemId == catalystItemId ? 1L : 0L) ||
                    catalyst && world.ReadAvailableWarehouseItemStock(catalystItemId) == 0) return false;
                try
                {
                    var facilities = world.Facilities.Snapshots;
                    for (int i = 0; i < facilities.Count && (mineralUnits > 0 || catalyst); i++)
                    {
                        var storage = facilities[i];
                        if (!storage.Definition.IsDispatchStorage || !storage.Operational) continue;
                        string key = FacilityKey(storage.Id);
                        StockReservation claim = default;
                        int reserved = 0;
                        bool held = mineralUnits > 0 && world.individualItems.TryReserveContents(key,
                            "engraving", mineralItemId, mineralUnits, out claim, out reserved);
                        if (held)
                        {
                            payments.Add(claim);
                            mineralUnits -= reserved;
                        }
                        if (!catalyst || world.individualItems.AvailableContents(key, catalystItemId) == 0) continue;
                        if (held)
                        {
                            if (!claim.TryExtend(catalystItemId, 1)) return false;
                        }
                        else
                        {
                            if (!world.individualItems.TryReserveContents(key, "engraving", catalystItemId,
                                1, out claim, out _)) return false;
                            payments.Add(claim);
                        }
                        catalyst = false;
                    }
                    if (mineralUnits != 0 || catalyst) return false;
                    for (int i = 0; i < payments.Count; i++)
                        if (payments[i].State != StockReservationState.Held) return false;
                    for (int i = 0; i < payments.Count; i++)
                        if (!payments[i].Consume()) throw new InvalidOperationException("Prepared engraving payment failed.");
                    reason = null;
                    return true;
                }
                finally
                {
                    for (int i = 0; i < payments.Count; i++)
                        if (payments[i].State == StockReservationState.Held && !payments[i].Release())
                            throw new InvalidOperationException("Cannot release engraving payment.");
                    payments.Clear();
                }
            }

            internal static bool ProtectsAllies(CompiledCircuit circuit)
            {
                for (int i = 0; i < circuit.Steps.Count; i++)
                    if (circuit.Steps[i].ExcludeAlliesAndCaptives) return true;
                return false;
            }

            public DefenseCircuitPolicyOverride ReadPolicyOverride(string facility)
            {
                if (world.runeWorkshop.HostBindings.Count == 0 ||
                    !world.runeWorkshop.TryGetBinding(new CircuitHostKey(CircuitHostKind.Trap, facility), out var binding))
                    return default;
                var circuit = binding.CompiledCircuit;
                return new DefenseCircuitPolicyOverride(true, circuit.InvertAllegianceToAlly,
                    circuit.IndiscriminateTrigger, circuit.RoomWideSensor, circuit.StealthFromSappers,
                    circuit.RequiredTriggerAccumulations, circuit.TriggerDelaySeconds, ProtectsAllies(circuit));
            }

            public void OnTrapActivated(string facility, IReadOnlyList<string> targetIds, CellCoord originCell, long causeEventId)
            {
                if (forwarding || targetIds.Count == 0) return;
                var context = new CircuitTriggerContext(new CircuitHostKey(CircuitHostKind.Trap, facility),
                    targetIds[0], originCell.X, originCell.Y, causeEventId, preTriggerHandledByHost: true);
                world.TryTriggerRuneHost(context, out _);
            }

            public bool TryActivateTrap(in CircuitTriggerContext signal, out string reason)
            {
                // The engine starts the receiving circuit after this physical activation commits.
                forwarding = true;
                try { return world.Defense.TryActivateFromRelay(signal.Host.HostId, signal.PrimaryTargetId, signal.CauseEventId, out reason); }
                finally { forwarding = false; }
            }

            internal bool Captive(string id)
            {
                var prisoners = world.Captivity.Prisoners;
                for (int i = 0; i < prisoners.Count; i++) if (prisoners[i].CharacterId == id) return true;
                return false;
            }

            private bool Hostile(string id)
            {
                if (id == null) return false;
                if (world.Residents.TryReadAllegiance(id, out var side) && side == CharacterAllegiance.Hostile) return true;
                for (int i = 0; i < world.Defense.ActiveCount; i++)
                    if (world.Defense.ReadInvader(i).CharacterId == id) return true;
                return false;
            }

            internal bool SameSide(string actor, string target) =>
                world.actors.TryFind(target, out _) && Hostile(actor) == Hostile(target);

            public void CollectTargets(CircuitHostKey host, bool roomWide, bool alliesOnly,
                bool excludeAlliesAndCaptives, string primaryTargetId, List<string> output)
            {
                invocation = targetCount = 0;
                if (!TryResolve(host, out string actor, out var origin)) return;
                if (!roomWide)
                {
                    if (Eligible(primaryTargetId, out _)) { output.Add(primaryTargetId); targetCount = 1; }
                    return;
                }
                if (!world.Rooms.TryGetRoom(origin, out var room) || room.IsExterior) return;
                if (roster != world.actors.LocalActorsRevision)
                {
                    world.actors.CollectLocalActorIds(occupants);
                    roster = world.actors.LocalActorsRevision;
                }
                for (int i = 0; i < occupants.Count; i++)
                {
                    var id = occupants[i];
                    if (Eligible(id, out var cell) && world.Rooms.AreInSameRoom(origin, cell)) output.Add(id);
                }

                for (int i = 0; i < world.trainingDummies.Count; i++)
                {
                    string id = world.trainingDummies[i];
                    if (Eligible(id, out var cell) && world.Rooms.AreInSameRoom(origin, cell)) output.Add(id);
                }

                targetCount = output.Count;

                bool Eligible(string id, out CellCoord cell)
                {
                    if (world.TryReadTrainingDummy(id, out cell)) return !alliesOnly;
                    if (!world.actors.TryFind(id, out var target) || target.OnExpedition ||
                        world.actors.Bodies.IsWeaponDamageExhausted(id)) return false;
                    cell = target.Cell;
                    if (!alliesOnly && !excludeAlliesAndCaptives) return true;
                    if (Captive(id)) return false;
                    bool ally = SameSide(actor, id);
                    if (alliesOnly && (!world.Residents.TryReadAllegiance(id, out var side) ||
                        side == CharacterAllegiance.Neutral)) return false;
                    return (!alliesOnly || ally) && (!excludeAlliesAndCaptives || !ally);
                }
            }

            public void CollectChainTargets(CircuitHostKey host, string sourceTargetId, int maxAdditionalTargets,
                bool alliesOnly, bool excludeAlliesAndCaptives, double rangeMultiplier, List<string> output)
            {
                if (maxAdditionalTargets <= 0 || output == null || string.IsNullOrEmpty(sourceTargetId)) return;
                if (!TryResolve(host, out string actor, out _)) return;
                if (!world.TryReadTrainingDummy(sourceTargetId, out var anchor))
                {
                    if (!world.actors.TryFind(sourceTargetId, out var src) || src.OnExpedition) return;
                    anchor = src.Cell;
                }
                if (roster != world.actors.LocalActorsRevision)
                {
                    world.actors.CollectLocalActorIds(occupants);
                    roster = world.actors.LocalActorsRevision;
                }
                int maxDist = Math.Max(2, (int)Math.Ceiling(4.0 * Math.Max(0.25, rangeMultiplier)));
                var candidates = new List<(int Dist, string Id)>(16);
                void Consider(string id, CellCoord cell)
                {
                    if (output.Contains(id)) return;
                    int dist = Math.Abs(cell.X - anchor.X) + Math.Abs(cell.Y - anchor.Y);
                    if (dist > maxDist) return;
                    candidates.Add((dist, id));
                }
                for (int i = 0; i < occupants.Count; i++)
                {
                    string id = occupants[i];
                    if (!world.actors.TryFind(id, out var target) || target.OnExpedition ||
                        world.actors.Bodies.IsWeaponDamageExhausted(id)) continue;
                    if (alliesOnly || excludeAlliesAndCaptives)
                    {
                        if (Captive(id)) continue;
                        bool ally = SameSide(actor, id);
                        if (alliesOnly && (!world.Residents.TryReadAllegiance(id, out var side) ||
                            side == CharacterAllegiance.Neutral)) continue;
                        if ((alliesOnly && !ally) || (excludeAlliesAndCaptives && ally)) continue;
                    }
                    Consider(id, target.Cell);
                }
                for (int i = 0; i < world.trainingDummies.Count; i++)
                {
                    string id = world.trainingDummies[i];
                    if (!alliesOnly && world.TryReadTrainingDummy(id, out var dummyCell)) Consider(id, dummyCell);
                }
                candidates.Sort((a, b) => a.Dist != b.Dist ? a.Dist.CompareTo(b.Dist) : StringComparer.Ordinal.Compare(a.Id, b.Id));
                int added = 0;
                for (int i = 0; i < candidates.Count && added < maxAdditionalTargets; i++)
                {
                    output.Add(candidates[i].Id);
                    added++;
                }
                targetCount = output.Count;
            }

            private readonly List<BounceTraceStep> bounceTrace = new(64);

            public void CollectBounceHits(CircuitHostKey host, string primaryTargetId, int bounceCount,
                bool alliesOnly, bool excludeAlliesAndCaptives, double rangeMultiplier, List<RuneBounceHit> output)
            {
                if (bounceCount <= 0 || output == null || string.IsNullOrEmpty(primaryTargetId)) return;
                if (!TryResolve(host, out string actor, out var origin)) return;
                if (!world.TryReadTrainingDummy(primaryTargetId, out var targetCell))
                {
                    if (!world.actors.TryFind(primaryTargetId, out var primary) || primary.OnExpedition) return;
                    targetCell = primary.Cell;
                }
                double dx = targetCell.X - origin.X;
                double dy = targetCell.Y - origin.Y;
                if (dx == 0 && dy == 0) { dx = 0; dy = 1; }
                int span = Math.Max(world.Grid.Width, world.Grid.Height) + 2;
                int stepsPerLeg = Math.Min(64, Math.Max(12, (int)Math.Ceiling(span * Math.Max(0.5, rangeMultiplier))));
                int maxSteps = stepsPerLeg * (1 + bounceCount);
                CircuitBounceTracer.Trace(
                    origin.X, origin.Y, dx, dy, bounceCount, maxSteps,
                    (x, y) => world.Grid.Contains(new CellCoord(x, y)),
                    (x, y) =>
                    {
                        var e = new BoundaryCoord(x, y, BoundaryAxis.Vertical);
                        return !world.Grid.ContainsBoundary(e) || world.Grid.GetBoundary(e).IsSolid;
                    },
                    (x, y) =>
                    {
                        var e = new BoundaryCoord(x, y, BoundaryAxis.Horizontal);
                        return !world.Grid.ContainsBoundary(e) || world.Grid.GetBoundary(e).IsSolid;
                    },
                    bounceTrace);

                if (roster != world.actors.LocalActorsRevision)
                {
                    world.actors.CollectLocalActorIds(occupants);
                    roster = world.actors.LocalActorsRevision;
                }

                // Select at most one struck actor per bounce leg along the traced 2D reflection path.
                // Leg 0 prioritizes primaryTargetId; reflected legs prioritize a fresh target at another cell along the ricochet,
                // falling back to primaryTargetId before arbitrary co-located bystanders.
                int hitTargets = 0;
                string lastHitActor = null;
                CellCoord lastHitCell = default;
                bool hasLastHitCell = false;
                int s = 0;
                while (s < bounceTrace.Count)
                {
                    int leg = bounceTrace[s].BounceIndex;
                    RuneBounceHit? preferred = null;
                    RuneBounceHit? primaryFallback = null;
                    RuneBounceHit? fallback = null;
                    RuneBounceHit? reflectedWall = null;

                    while (s < bounceTrace.Count && bounceTrace[s].BounceIndex == leg)
                    {
                        var step = bounceTrace[s];
                        var cell = new CellCoord(step.CellX, step.CellY);
                        if (step.Reflected && !reflectedWall.HasValue)
                            reflectedWall = new RuneBounceHit(leg, step.CellX, step.CellY, null);

                        if (!preferred.HasValue)
                        {
                            for (int i = 0; i < occupants.Count; i++)
                            {
                                string id = occupants[i];
                                if (id == actor) continue;
                                if (!world.actors.TryFind(id, out var candidate) || candidate.OnExpedition || candidate.Cell != cell ||
                                    world.actors.Bodies.IsWeaponDamageExhausted(id)) continue;
                                if (alliesOnly || excludeAlliesAndCaptives)
                                {
                                    if (Captive(id)) continue;
                                    bool ally = SameSide(actor, id);
                                    if (alliesOnly && (!world.Residents.TryReadAllegiance(id, out var side) ||
                                        side == CharacterAllegiance.Neutral)) continue;
                                    if ((alliesOnly && !ally) || (excludeAlliesAndCaptives && ally)) continue;
                                }
                                var hit = new RuneBounceHit(leg, step.CellX, step.CellY, id);
                                if (!fallback.HasValue) fallback = hit;
                                bool isPrimary = string.Equals(id, primaryTargetId, StringComparison.Ordinal);
                                if (isPrimary && !primaryFallback.HasValue) primaryFallback = hit;
                                bool isPreferred = leg == 0
                                    ? isPrimary
                                    : (!string.Equals(id, lastHitActor, StringComparison.Ordinal) && (!hasLastHitCell || cell != lastHitCell));
                                if (isPreferred) { preferred = hit; break; }
                            }
                            if (!preferred.HasValue)
                            {
                                for (int i = 0; i < world.trainingDummies.Count; i++)
                                {
                                    string id = world.trainingDummies[i];
                                    if (alliesOnly || !world.TryReadTrainingDummy(id, out var dummyCell) || dummyCell != cell) continue;
                                    var hit = new RuneBounceHit(leg, step.CellX, step.CellY, id);
                                    if (!fallback.HasValue) fallback = hit;
                                    bool isPrimary = string.Equals(id, primaryTargetId, StringComparison.Ordinal);
                                    if (isPrimary && !primaryFallback.HasValue) primaryFallback = hit;
                                    bool isPreferred = leg == 0
                                        ? isPrimary
                                        : (!string.Equals(id, lastHitActor, StringComparison.Ordinal) && (!hasLastHitCell || cell != lastHitCell));
                                    if (isPreferred) { preferred = hit; break; }
                                }
                            }
                        }
                        s++;
                    }

                    var chosen = preferred ?? primaryFallback ?? fallback;
                    if (chosen.HasValue)
                    {
                        output.Add(chosen.Value);
                        lastHitActor = chosen.Value.TargetId;
                        lastHitCell = new CellCoord(chosen.Value.CellX, chosen.Value.CellY);
                        hasLastHitCell = true;
                        hitTargets++;
                    }
                    else if (reflectedWall.HasValue)
                    {
                        output.Add(reflectedWall.Value);
                    }
                }

                // Guarantee at least primary target hit if the ray started on an eligible primary.
                if (hitTargets == 0)
                    output.Add(new RuneBounceHit(0, targetCell.X, targetCell.Y, primaryTargetId));
                targetCount = Math.Max(1, hitTargets);
            }

            public void NotifyElementCell(CircuitHostKey host, int cellX, int cellY, RunePostTriggerEffect effect, double power)
            {
                var cell = new CellCoord(cellX, cellY);
                if (!world.Grid.Contains(cell)) return;
                if (effect == RunePostTriggerEffect.Ignite || effect == RunePostTriggerEffect.Explode)
                    world.fire.Ignition.TryExposeAt(cell, Math.Max(0.5, power));
            }

            public bool TryApplyBioSiphon(CircuitHostKey host, double healthCost, double fearCost, out string failureReason)
            {
                failureReason = "생체 착취에 필요한 체력 또는 인접 포로가 없습니다.";
                if (!TryResolve(host, out string actor, out var origin)) return false;
                if (actor == null)
                {
                    var prisoners = world.Captivity.Prisoners;
                    for (int i = 0; i < prisoners.Count; i++)
                    {
                        var prisoner = prisoners[i];
                        if (Math.Abs(prisoner.Cell.X - origin.X) + Math.Abs(prisoner.Cell.Y - origin.Y) == 1 &&
                            PayVitality(prisoner.CharacterId, healthCost, fearCost))
                        { failureReason = null; return true; }
                    }
                    return false;
                }
                if (!PayVitality(actor, healthCost, fearCost)) return false;
                failureReason = null;
                return true;
            }

            private bool PayVitality(string actor, double health, double fear)
            {
                var bodies = world.actors.Bodies;
                var status = fear > 0 ? StatusId("공포") : null;
                if (status != null && !bodies.CanAddCombatStatus(actor, status, fear)) return false;
                if (!bodies.TryPayVitality(actor, health, status == null ? fear : 0)) return false;
                if (status != null && !bodies.TryAddCombatStatus(actor, status, fear, actor))
                    throw new InvalidOperationException("Prepared bio-siphon fear cost failed.");
                return true;
            }

            private string StatusId(string keyword)
            {
                if (keyword == null || world.combatStatusDefinitions == null) return null;
                foreach (var status in world.combatStatusDefinitions)
                    if (status.Id == keyword || status.Label == keyword) return status.Id;
                return null;
            }

            private bool ApplyKeyword(string target, string source, string keyword, double power, double dx, double dy)
            {
                var id = StatusId(keyword);
                if (keyword != null && world.combatReactionDefinitions != null)
                {
                    string impactTag = null;
                    foreach (var reaction in world.combatReactionDefinitions)
                        if (reaction.Event == CombatEventKind.Impact &&
                            (reaction.EventTag == keyword || (id != null && reaction.EventTag == id)))
                        { impactTag = reaction.EventTag; break; }
                    if (impactTag != null)
                    {
                        double before = id != null ? world.combatReactionWorld.ReadStatus(target, id) : 0;
                        world.combatReactions.Publish(new CombatEvent(CombatEventKind.Impact, impactTag, source, target, power, dx, dy));
                        if (id != null && power > 1e-6)
                        {
                            double gained = world.combatReactionWorld.ReadStatus(target, id) - before;
                            if (gained > 1e-6 && gained + 1e-6 < power)
                                world.combatReactionWorld.TryAddStatus(target, id, power - gained, source);
                        }
                        return true;
                    }
                }
                if (id != null) return world.combatReactionWorld.TryAddStatus(target, id, power, source);
                return false;
            }

            private bool Emit(CellCoord cell, string channel, double amount, string actor)
            {
                if (amount <= 0 || amount > float.MaxValue || !world.simulation.Environment.CanReceiveEmission(channel, cell)) return false;
                emission[0] = new EnvironmentEmission(channel, cell, (float)amount);
                world.simulation.Environment.Emissions.Deposit(emission);
                if (actor != null) world.actors.TryExposeToGas(actor, channel, amount);
                return true;
            }

            private bool ReleaseMaterial(CellCoord cell, MaterialItemDescriptor item, int units, bool vapor, string actor)
            {
                if (item == null || units <= 0) return false;
                if (!vapor && world.liquids != null && world.liquids.TryReadMaterial(item.ItemId, out _))
                    return world.liquids.TryDeposit(cell, item.ItemId, units);
                if (Emit(cell, item.ItemId, units, actor)) return true;
                for (int i = 0; i < item.Tags.Count; i++)
                {
                    string tag = item.Tags[i];
                    if (!vapor && world.liquids != null && world.liquids.TryReadMaterial(tag, out _))
                        return world.liquids.TryDeposit(cell, tag, units);
                    if (Emit(cell, tag, units, actor)) return true;
                }
                return false;
            }

            private bool Absorb(string target, out RuneStepExecutionOutcome outcome)
            {
                world.actors.Bodies.CollectCombatStatuses(target, statuses);
                costs.Clear();
                double absorbed = 0;
                for (int i = 0; i < statuses.Count; i++)
                {
                    var status = statuses[i];
                    costs.Add(new CombatStatusCost(status.Id, status.Amount));
                    absorbed += status.Amount;
                }
                if (absorbed <= 0 || !world.actors.Bodies.TryConsumeCombatStatuses(target, costs))
                {
                    outcome = new RuneStepExecutionOutcome(failureReason: "흡수할 전투 상태가 없습니다.");
                    return false;
                }
                outcome = new RuneStepExecutionOutcome(absorbedPower: absorbed);
                return true;
            }

            internal bool ExcludeFromReaction(string id) =>
                filterReaction && (SameSide(reactionSource, id) || Captive(id));

            public bool TryExecuteStep(in RuneStepExecutionRequest request, out RuneStepExecutionOutcome outcome)
            {
                int index = invocation++;
                filterReaction = request.Step.ExcludeAlliesAndCaptives;
                try { return Execute(request, index, out outcome); }
                finally { filterReaction = false; reactionSource = null; }
            }

            private bool Execute(in RuneStepExecutionRequest request, int index, out RuneStepExecutionOutcome outcome)
            {
                outcome = new RuneStepExecutionOutcome(failureReason: "기질 효과를 적용할 대상 또는 채널이 없습니다.");
                string target = request.TargetId;
                if (!TryResolve(request.Host, out string actor, out var origin)) return false;
                reactionSource = actor;
                bool dummy = world.TryReadTrainingDummy(target, out var cell);
                if (!dummy)
                {
                    if (!world.actors.TryFind(target, out var person) || person.OnExpedition) return false;
                    cell = person.Cell;
                }
                var step = request.Step;
                double power = step.PowerMultiplier * (1 + request.AbsorbedPower);
                if (!double.IsFinite(power) || power <= 0) return false;
                double dx = cell.X - origin.X, dy = cell.Y - origin.Y;
                var bodies = world.actors.Bodies;
                bool applied = false;
                double damage = 0, stun = 0;
                if (step.Effect == RunePostTriggerEffect.AbsorbConvert) return !dummy && Absorb(target, out outcome);
                if (step.Effect == RunePostTriggerEffect.Immunity)
                {
                    if (dummy) return false;
                    var key = StatusId(step.PrimaryItem?.PrimaryKeyword ?? step.Rune.StatusKeyword);
                    if (key == null && step.PrimaryItem != null)
                    {
                        for (int i = 0; i < step.PrimaryItem.Tags.Count && key == null; i++)
                        {
                            string t = step.PrimaryItem.Tags[i];
                            if (t == "#soil" || t == "#wet") key = StatusId("#combat-flame");
                            else if (t == "#heavy") key = StatusId("#combat-knockback");
                        }
                    }
                    bool ok = key != null ? bodies.TryProtectFrom(target, key, power) : bodies.TryShield(target);
                    if (!ok) return false;
                    outcome = default;
                    return true;
                }
                bool support = request.Host.Kind == CircuitHostKind.Weapon &&
                    world.runeWorkshop.TryGetBinding(request.Host, out var binding) && binding.CompiledCircuit.InvertAllegianceToAlly;
                if (support && step.Rune.Category == RuneCategory.Action)
                {
                    if (dummy || !bodies.TryHealWound(target, power)) return false;
                    outcome = default;
                    return true;
                }
                if (!dummy && !support && step.Effect != RunePostTriggerEffect.Coating)
                    for (int i = 0; i < step.AppliedKeywords.Count; i++)
                        applied |= ApplyKeyword(target, actor, step.AppliedKeywords[i], power, dx, dy);
                switch (step.Effect)
                {
                    case RunePostTriggerEffect.Spray:
                    case RunePostTriggerEffect.Vaporize:
                        bool vapor = step.Effect == RunePostTriggerEffect.Vaporize;
                        // The engine pays once for the entire step, including splits, bounces, and room targets.
                        long count = (long)step.SplitCount * (1 + step.BounceCount) * targetCount;
                        int paid = step.UnitsPerItem;
                        if (step.BioHealthCost > 0 || step.BioFearCost > 0) paid = step.Rune.BaseMaterialUnits;
                        int portion = (int)(paid / count) + (index < paid % count ? 1 : 0);
                        if (portion > 0)
                        {
                            applied |= ReleaseMaterial(cell, step.PrimaryItem, portion, vapor, dummy ? null : target);
                            applied |= ReleaseMaterial(cell, step.SecondaryItem, portion, vapor, dummy ? null : target);
                        }
                        // Improvised solid spray/vaporize (e.g. dirt, stone, wood): pulverize into gravel sandblast or choking dust!
                        if (step.ForcedMaterialImprovisation)
                        {
                            double solidMassKg = ((step.PrimaryItem != null && !step.PrimaryItem.IsFluid ? step.PrimaryItem.UnitMassGrams : 0)
                                + (step.SecondaryItem != null && !step.SecondaryItem.IsFluid ? step.SecondaryItem.UnitMassGrams : 0)) * 0.001;
                            if (solidMassKg > 0)
                            {
                                double gritDamage = power * (vapor ? 0.25 : 0.45) * (1 + solidMassKg * 0.5);
                                if (dummy) applied |= world.StrikeTrainingDummy(target, gritDamage);
                                else
                                {
                                    applied |= world.actors.TryApplyWeaponDamage(target, unchecked(++seed),
                                        new BodyDamage(gritDamage, 0, BodyDamageKind.Blunt, step.NonLethalStun),
                                        out _, actor ?? target, out _);
                                    applied |= ApplyKeyword(target, actor, "#combat-darkness", power, dx, dy);
                                }
                            }
                        }
                        break;
                    case RunePostTriggerEffect.Ignite:
                        applied |= world.fire.Ignition.TryExposeAt(cell, power);
                        if (!dummy && !applied) applied = world.actors.TryApplyCombatStatus(target, 0, 0, 0, power, power);
                        break;
                    case RunePostTriggerEffect.Shock:
                    case RunePostTriggerEffect.Freeze:
                        if (!applied && !dummy) applied = ApplyKeyword(target, actor,
                            step.Effect == RunePostTriggerEffect.Shock ? "전격" : "빙결", power, dx, dy);
                        break;
                    case RunePostTriggerEffect.Shockwave:
                        if (!dummy) applied |= world.TryImpulse(target, actor, dx, dy,
                            power * (1 + (step.PrimaryItem?.UnitMassGrams ?? 0) * .001));
                        break;
                    case RunePostTriggerEffect.Launch:
                    case RunePostTriggerEffect.Explode:
                    case RunePostTriggerEffect.Leech:
                        if (support)
                        {
                            applied = bodies.TryHealWound(target, power);
                            break;
                        }
                        double amount = power * (1 + (step.PrimaryItem?.UnitMassGrams ?? 0) * .001);
                        if (dummy)
                            applied = world.StrikeTrainingDummy(target, amount);
                        else
                        {
                            applied |= world.actors.TryApplyWeaponDamage(target, unchecked(++seed),
                                new BodyDamage(amount, 0, BodyDamageKind.Blunt, step.NonLethalStun),
                                out _, actor ?? target, out damage);
                            if (damage > 0 && step.Effect == RunePostTriggerEffect.Leech && actor != null)
                                bodies.TryHealWound(actor, damage * .5);
                        }
                        if (step.Effect == RunePostTriggerEffect.Explode)
                        {
                            if (!dummy && step.ForcedMaterialImprovisation && step.PrimaryItem != null)
                            {
                                double shrapnelImpulse = power * (0.6 + step.PrimaryItem.UnitMassGrams * 0.0005);
                                applied |= world.TryImpulse(target, actor, dx, dy, shrapnelImpulse);
                            }
                            var facilities = world.Facilities.Snapshots;
                            for (int i = 0; i < facilities.Count; i++)
                            {
                                var facility = facilities[i];
                                if (facility.Cell == cell && facility.Id != target && facility.Definition.Durability != null)
                                    applied |= world.Facilities.TryDamageFacility(facility.Id, amount);
                            }
                        }
                        break;
                    case RunePostTriggerEffect.Coating:
                        if (!dummy)
                        {
                            for (int i = 0; i < step.AppliedKeywords.Count; i++)
                                applied |= ApplyKeyword(target, actor, step.AppliedKeywords[i], power, dx, dy);
                            applied |= bodies.TryHealWound(target, power);
                            applied |= world.actors.TryApplyCombatStatus(target, 0, 0, 0, 0, 0, power);
                        }
                        break;
                    case RunePostTriggerEffect.Haste:
                        if (!dummy) applied |= bodies.TryBoostCombat(target, haste: power);
                        break;
                    case RunePostTriggerEffect.Cloak:
                        if (!dummy) applied |= bodies.TryBoostCombat(target, concealment: power);
                        break;
                    case RunePostTriggerEffect.Shell:
                        if (!dummy) applied |= bodies.TryShield(target);
                        break;
                    case RunePostTriggerEffect.Frenzy:
                        if (!dummy) applied |= bodies.TryBoostCombat(target, frenzy: power);
                        break;
                }
                if (step.NonLethalStun && !dummy && !support && world.actors.TryApplyCombatStatus(target, 0, power, 0, 0, 0))
                { applied = true; stun = power; }
                if (!applied) return false;
                outcome = new RuneStepExecutionOutcome(damage, stun);
                return true;
            }

            public void ApplyOverloadBacklash(in RuneBacklashRequest request)
            {
                if (!TryResolve(request.Host, out string actor, out var cell)) return;
                BacklashActive = true;
                try
                {
                    if (actor == null)
                    {
                        if (world.Facilities.TryDamageFacility(request.Host.HostId, 1)) return;
                        for (int i = 0; i < request.EnvironmentalTags.Count; i++)
                            if (Emit(cell, request.EnvironmentalTags[i], 1, null)) return;
                        world.fire.Ignition.TryExposeAt(cell, 1);
                        return;
                    }
                    bool applied = false;
                    for (int i = 0; i < request.Keywords.Count && !applied; i++)
                        applied = ApplyKeyword(actor, actor, request.Keywords[i], 1, 0, 0);
                    for (int i = 0; i < request.EnvironmentalTags.Count && !applied; i++)
                        applied = Emit(cell, request.EnvironmentalTags[i], 1, actor);
                    if (!applied)
                        applied = world.actors.TryApplyWeaponDamage(actor, unchecked(++seed),
                            new BodyDamage(1, 0, BodyDamageKind.Blunt), out _, actor, out var loss, backlash: true) && loss > 0;
                    if (applied && world.Residents.TryRead(actor, out _))
                        world.residentSimulation.RecordCharacterExperience(actor, "기질 회로 과부하로 역류 사고를 겪었다", cell);
                }
                finally { BacklashActive = false; }
            }
        }
    }
}
