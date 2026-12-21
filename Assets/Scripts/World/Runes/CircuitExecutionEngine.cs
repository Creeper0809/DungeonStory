using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runes
{
    public sealed class CircuitExecutionEngine
    {
        private readonly struct Cause : IEquatable<Cause>
        {
            private readonly CircuitHostKey host;
            private readonly string target;
            internal readonly long Id;

            internal Cause(in CircuitTriggerContext context)
            {
                host = context.Host;
                target = context.PrimaryTargetId;
                Id = context.CauseEventId;
            }

            public bool Equals(Cause other) => Id == other.Id && host == other.host && target == other.target;
            public override bool Equals(object obj) => obj is Cause other && Equals(other);
            public override int GetHashCode() => host.GetHashCode() ^ Id.GetHashCode() ^ (target?.GetHashCode() ?? 0);
        }

        internal const int MaxCompiledSteps = 64;

        private sealed class Activation
        {
            internal HostCircuitBinding Binding;
            internal CircuitTriggerContext Context;
            internal double Started;
            internal long Sequence;
            internal ulong Remaining;
            internal bool Rolled;
            internal readonly double[] Absorbed = new double[MaxCompiledSteps];
            internal ulong Successful;
            internal double Due(int i) => Started +
                (Context.PreTriggerHandledByHost ? 0d : Binding.CompiledCircuit.TriggerDelaySeconds) +
                Binding.CompiledCircuit.Steps[i].DelaySeconds;

            internal void Release()
            {
                Binding = null;
                Context = default;
                Remaining = Successful = 0;
                Rolled = false;
                Array.Clear(Absorbed, 0, Absorbed.Length);
            }
        }

        private readonly RuneWorkshopLedger ledger;
        private readonly Activation[] pool;
        private readonly List<string> targets;
        private readonly List<RuneBounceHit> bounceHits = new(32);
        private readonly HashSet<Cause> seen;
        private readonly Cause[] history;
        private readonly CircuitExecutionReport report;
        private readonly CircuitExecutionReport busy = new CircuitExecutionReport(0) { Status = CircuitExecutionStatus.Busy };
        private readonly CircuitExecutionReport loop = new CircuitExecutionReport(0)
            { Status = CircuitExecutionStatus.BlockedFriendlyOrBacklashLoop };
        private int historyIndex, historyCount, generation, active;
        private double now;
        private long sequence;

        public CircuitExecutionEngine(RuneWorkshopLedger ledger, int pendingCapacity = 64,
            int targetCapacity = 512, int eventCapacity = 4096)
        {
            this.ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
            if (pendingCapacity < 1 || targetCapacity < 1 || eventCapacity < 1)
                throw new ArgumentOutOfRangeException(nameof(pendingCapacity));
            pool = new Activation[pendingCapacity];
            for (int i = 0; i < pool.Length; i++) pool[i] = new Activation();
            targets = new List<string>(targetCapacity);
            seen = new HashSet<Cause>(eventCapacity);
            history = new Cause[eventCapacity];
            generation = ledger.RestoreGeneration;
            report = new CircuitExecutionReport(checked(MaxCompiledSteps * pendingCapacity * (ledger.Catalog.EngravingPolicy.MaxRelayHops + 1)));
        }

        private void ResetReport()
        {
            report.Reset();
            if (generation == ledger.RestoreGeneration) return;
            generation = ledger.RestoreGeneration;
            seen.Clear();
            Array.Clear(history, 0, history.Length);
            historyIndex = historyCount = active = 0;
            foreach (var entry in pool) entry.Release();
        }

        public CircuitExecutionReport Trigger(in CircuitTriggerContext context, IRuneHostWorldPort world)
        {
            if (Blocked(context)) return loop;
            if (ledger.Busy) return busy;
            if (world == null) throw new ArgumentNullException(nameof(world));
            ResetReport();
            ledger.BeginExecution();
            try
            {
                report.Status = Start(context, world);
                return report;
            }
            finally { ledger.EndExecution(); }
        }

        private static bool Blocked(in CircuitTriggerContext context) =>
            context.Host.TriggerSlot == CharacterTriggerSlot.OnHit &&
            (context.DamageSource == RuneDamageSource.Friendly || context.DamageSource == RuneDamageSource.Backlash);

        private CircuitExecutionStatus Start(in CircuitTriggerContext context, IRuneHostWorldPort world)
        {
            if (Blocked(context)) return CircuitExecutionStatus.BlockedFriendlyOrBacklashLoop;
            if (context.Host.HostId == null || context.RelayHopDepth < 0 || context.DamageSource < RuneDamageSource.Hostile
                || context.DamageSource > RuneDamageSource.Environment) return CircuitExecutionStatus.InvalidTrigger;
            if (context.RelayHopDepth > ledger.Catalog.EngravingPolicy.MaxRelayHops) return CircuitExecutionStatus.RelayLimit;
            if (!ledger.TryGetBinding(context.Host, out var binding)) return CircuitExecutionStatus.UnboundHost;
            var circuit = binding.CompiledCircuit;
            if (circuit.Steps.Count == 0) return CircuitExecutionStatus.EmptyCircuit;
            var cause = new Cause(context);
            if (seen.Contains(cause)) return CircuitExecutionStatus.DuplicateEvent;
            if (active != 0)
                foreach (var pending in pool)
                    if (pending.Binding != null && cause.Equals(new Cause(pending.Context)))
                        return CircuitExecutionStatus.DuplicateEvent;
            if (binding.InternalCooldownRemaining > 0) return CircuitExecutionStatus.Cooldown;
            if (active == pool.Length) return CircuitExecutionStatus.CapacityExceeded;
            if (historyCount == history.Length)
            {
                // Never evict part of the current event to admit another target of that same event.
                if (history[historyIndex].Id == cause.Id) return CircuitExecutionStatus.CapacityExceeded;
                seen.Remove(history[historyIndex]);
            }
            else historyCount++;
            history[historyIndex] = cause;
            historyIndex = (historyIndex + 1) % history.Length;
            seen.Add(cause);

            int next = ledger.RegisterTrigger(binding);
            int discharge;
            if (context.PreTriggerHandledByHost)
            {
                discharge = next;
            }
            else
            {
                if (next % circuit.RequiredTriggerAccumulations != 0) return CircuitExecutionStatus.Accumulating;
                discharge = next / circuit.RequiredTriggerAccumulations;
            }
            int index = 0;
            while (pool[index].Binding != null) index++;
            var entry = pool[index];
            entry.Binding = binding;
            entry.Context = context;
            entry.Started = now;
            entry.Sequence = ++sequence;
            active++;
            for (int i = 0; i < circuit.Steps.Count; i++)
            {
                var step = circuit.Steps[i];
                if (discharge % step.RequiredAccumulations != 0)
                    report.Add(binding.Host, step.SlotIndex, RuneSlotExecutionStatus.Accumulating);
                else entry.Remaining |= 1UL << i;
            }
            if (entry.Remaining == 0)
            {
                Release(entry);
                return CircuitExecutionStatus.Accumulating;
            }
            return Process(entry, world, true);
        }

        private void Release(Activation entry)
        {
            entry.Release();
            active--;
        }

        public bool TryCheckBreakdownOverload(in CircuitTriggerContext context, IRuneHostWorldPort world,
            out CircuitExecutionReport overloadReport)
        {
            overloadReport = null;
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (ledger.Busy || !ledger.TryGetBinding(context.Host, out var binding)) return false;
            var circuit = binding.CompiledCircuit;
            if (circuit == null || circuit.Steps.Count == 0 || circuit.TotalInstabilityChance <= 0) return false;
            ResetReport();
            ledger.BeginExecution();
            try
            {
                if (!ledger.Overloads(circuit.TotalInstabilityChance)) return false;
                report.Overloaded = true;
                report.Status = CircuitExecutionStatus.Overloaded;
                report.Add(binding.Host, circuit.Steps[0].SlotIndex, RuneSlotExecutionStatus.Overloaded, "Breakdown overload.");
                world.ApplyOverloadBacklash(new RuneBacklashRequest(context, circuit));
                overloadReport = report;
                return true;
            }
            finally { ledger.EndExecution(); }
        }

        public CircuitExecutionReport AdvanceTime(double seconds, IRuneHostWorldPort world)
        {
            if (ledger.Busy) return busy;
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (seconds < 0 || !RuneRules.Finite(now + seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            ResetReport();
            ledger.BeginExecution();
            try
            {
                double end = now + seconds;
                // Move the clock to each deadline so a delayed relay spends only the remaining frame time.
                while (active != 0)
                {
                    Activation earliest = null;
                    double deadline = end;
                    foreach (var entry in pool)
                    {
                        if (entry.Binding == null) continue;
                        for (int i = 0; i < entry.Binding.CompiledCircuit.Steps.Count; i++)
                        {
                            if ((entry.Remaining & (1UL << i)) == 0) continue;
                            double due = entry.Due(i);
                            if (due > deadline || (due == deadline && earliest != null && entry.Sequence >= earliest.Sequence))
                                continue;
                            earliest = entry;
                            deadline = due;
                        }
                    }
                    if (earliest == null) break;
                    ledger.AdvanceCooldowns(deadline - now);
                    now = deadline;
                    report.Status = Process(earliest, world, false);
                }
                ledger.AdvanceCooldowns(end - now);
                now = end;
                return report;
            }
            finally { ledger.EndExecution(); }
        }

        private CircuitExecutionStatus Process(Activation entry, IRuneHostWorldPort world, bool initial)
        {
            var binding = entry.Binding;
            var circuit = binding.CompiledCircuit;
            bool stale = !ledger.TryGetBinding(binding.Host, out var current) || current != binding;
            try
            {
                for (int i = 0; i < circuit.Steps.Count; i++)
                {
                    if ((entry.Remaining & (1UL << i)) == 0) continue;
                    var step = circuit.Steps[i];
                    if (stale)
                    {
                        report.Add(binding.Host, step.SlotIndex, RuneSlotExecutionStatus.Cancelled, "Binding changed.");
                        entry.Remaining &= ~(1UL << i);
                        continue;
                    }
                    if (entry.Due(i) > now)
                    {
                        if (initial) report.Add(binding.Host, step.SlotIndex, RuneSlotExecutionStatus.Scheduled);
                        continue;
                    }
                    if (!entry.Rolled)
                    {
                        entry.Rolled = true;
                        if (ledger.Overloads(circuit.TotalInstabilityChance))
                        {
                            report.Overloaded = true;
                            entry.Remaining = 0;
                            report.Add(binding.Host, step.SlotIndex, RuneSlotExecutionStatus.Overloaded);
                            world.ApplyOverloadBacklash(new RuneBacklashRequest(entry.Context, circuit));
                            return CircuitExecutionStatus.Overloaded;
                        }
                    }
                    entry.Remaining &= ~(1UL << i);
                    Execute(entry, i, step, world);
                }
                return entry.Remaining != 0 ? CircuitExecutionStatus.Scheduled : CircuitExecutionStatus.Executed;
            }
            catch
            {
                entry.Remaining = 0;
                throw;
            }
            finally
            {
                if (entry.Remaining == 0) Release(entry);
            }
        }

        private void Execute(Activation entry, int index, CompiledExecutionStep step, IRuneHostWorldPort world)
        {
            var ctx = entry.Context;
            var host = ctx.Host;
            int slot = step.SlotIndex;
            if (step.AbsorbStep >= 0 && (entry.Successful & (1UL << step.AbsorbStep)) == 0)
            {
                report.Add(host, slot, RuneSlotExecutionStatus.DependencyFailed, "Absorption failed.");
                return;
            }
            if (step.Effect == RunePostTriggerEffect.Relay)
            {
                var target = entry.Binding.RelayTargetHost;
                if (!target.HasValue || ctx.RelayHopDepth >= ledger.Catalog.EngravingPolicy.MaxRelayHops)
                {
                    report.Add(host, slot, RuneSlotExecutionStatus.RelayRejected,
                        target.HasValue ? "Relay hop limit exceeded." : "No relay target.");
                    return;
                }
                var signal = new CircuitTriggerContext(target.Value, ctx.PrimaryTargetId, ctx.OriginX, ctx.OriginY,
                    ctx.CauseEventId, RuneDamageSource.Environment, ctx.RelayHopDepth + 1,
                    preTriggerHandledByHost: target.Value.Kind == CircuitHostKind.Trap);
                if (target.Value.Kind == CircuitHostKind.Trap && world is IRuneTrapRelayPort trapRelay)
                {
                    if (!trapRelay.TryActivateTrap(signal, out string trapReason))
                    {
                        report.Add(host, slot, RuneSlotExecutionStatus.RelayRejected,
                            trapReason ?? "Destination trap rejected relay signal.", relayStatus: CircuitExecutionStatus.InvalidTrigger);
                        return;
                    }
                }
                var status = Start(signal, world);
                bool sent = status == CircuitExecutionStatus.Executed || status == CircuitExecutionStatus.Scheduled
                    || status == CircuitExecutionStatus.Overloaded || status == CircuitExecutionStatus.Accumulating;
                report.Add(host, slot, sent ? RuneSlotExecutionStatus.RelayForwarded : RuneSlotExecutionStatus.RelayRejected,
                    sent ? null : "Destination rejected signal.", relayStatus: status);
                return;
            }
            targets.Clear();
            world.CollectTargets(host, step.RoomWide, entry.Binding.CompiledCircuit.InvertAllegianceToAlly,
                step.ExcludeAlliesAndCaptives, ctx.PrimaryTargetId, targets);
            if (targets.Count == 0)
            {
                report.Add(host, slot, RuneSlotExecutionStatus.NoTargets, "No eligible targets.");
                return;
            }
            if (step.ChainTargets > 0 && world is IRuneChainTargetPort chainPort)
            {
                chainPort.CollectChainTargets(host, targets[0], step.ChainTargets,
                    entry.Binding.CompiledCircuit.InvertAllegianceToAlly, step.ExcludeAlliesAndCaptives,
                    step.RangeMultiplier, targets);
            }
            if (!Consume(host, step, world, out string reason))
            {
                report.Add(host, slot, RuneSlotExecutionStatus.InsufficientMaterial, reason ?? "Insufficient material.");
                return;
            }
            if ((step.BioHealthCost > 0 || step.BioFearCost > 0) &&
                !world.TryApplyBioSiphon(host, step.BioHealthCost, step.BioFearCost, out reason))
            {
                report.Add(host, slot, RuneSlotExecutionStatus.BioSiphonRejected, reason ?? "Bio-siphon denied.");
                return;
            }
            double absorbed = step.AbsorbStep < 0 ? 0 : entry.Absorbed[step.AbsorbStep];
            int invocations = 0;
            string failure = null;
            var bouncePort = step.BounceCount > 0 ? world as IRuneBounceTrajectoryPort : null;
            var envHook = world as IRuneEnvironmentHookPort;
            for (int n = 0; n < step.SplitCount; n++)
            {
                if (bouncePort != null)
                {
                    bounceHits.Clear();
                    bouncePort.CollectBounceHits(host, targets[0], step.BounceCount,
                        entry.Binding.CompiledCircuit.InvertAllegianceToAlly, step.ExcludeAlliesAndCaptives,
                        step.RangeMultiplier, bounceHits);
                    if (bounceHits.Count > 0)
                    {
                        for (int h = 0; h < bounceHits.Count; h++)
                        {
                            var hit = bounceHits[h];
                            envHook?.NotifyElementCell(host, hit.CellX, hit.CellY, step.Effect, step.PowerMultiplier);
                            if (string.IsNullOrEmpty(hit.TargetId)) continue;
                            var request = new RuneStepExecutionRequest(ctx, step, hit.TargetId, n, absorbed, hit.BounceIndex);
                            if (!world.TryExecuteStep(request, out var outcome))
                            {
                                failure ??= outcome.FailureReason ?? "World rejected step.";
                                continue;
                            }
                            invocations++;
                            entry.Absorbed[index] += outcome.AbsorbedPower;
                            entry.Successful |= 1UL << index;
                        }
                        continue;
                    }
                }
                int bouncePasses = 1 + step.BounceCount;
                for (int b = 0; b < bouncePasses; b++)
                {
                    for (int j = 0; j < targets.Count; j++)
                    {
                        var request = new RuneStepExecutionRequest(ctx, step, targets[j], n, absorbed, b);
                        if (!world.TryExecuteStep(request, out var outcome))
                        {
                            failure ??= outcome.FailureReason ?? "World rejected step.";
                            continue;
                        }
                        invocations++;
                        entry.Absorbed[index] += outcome.AbsorbedPower;
                        entry.Successful |= 1UL << index;
                    }
                }
            }
            report.Add(host, slot, failure == null ? RuneSlotExecutionStatus.Executed : RuneSlotExecutionStatus.EffectRejected,
                failure, invocations);
        }

        private static bool Consume(CircuitHostKey host, CompiledExecutionStep step, IRuneHostWorldPort world, out string reason)
        {
            int units = step.UnitsPerItem;
            reason = null;
            if (units == 0) return true;
            string first = step.PrimaryItem.ItemId;
            string second = step.SecondaryItem?.ItemId;
            if (second == null || first == second)
                return world.TryConsumeMaterial(host, first, second == null ? units : checked(2 * units), out reason);
            if (world is IRuneMixedMaterialPort port) return port.TryConsumePair(host, first, second, units, out reason);
            return RuneRules.Fail("Atomic mixed material consumption is unavailable.", out reason);
        }
    }
}
