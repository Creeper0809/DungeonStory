using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Exploration;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Runes;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public readonly struct RuneWorkshopHostSummary
    {
        public string HostId { get; }
        public string DisplayName { get; }
        public CharacterTriggerSlot TriggerSlot { get; }
        public int AvailableBuffer { get; }
        public int BufferCapacity { get; }
        public RuneWorkshopHostSummary(string hostId, string displayName, CharacterTriggerSlot triggerSlot,
            int availableBuffer, int bufferCapacity)
        {
            HostId = hostId;
            DisplayName = displayName;
            TriggerSlot = triggerSlot;
            AvailableBuffer = availableBuffer;
            BufferCapacity = bufferCapacity;
        }
    }

    public sealed partial class GridWorld
    {
        private RuneWorkshopLedger runeWorkshop;
        private CircuitExecutionEngine circuitEngine;
        private WorldRuneHostPort runeHostPort;
        private Queue<CircuitTriggerContext> runeEvents;
        private long runeCause = 1L << 60;
        private bool executingRunes;

        public bool HasRuneWorkshop => runeWorkshop != null;
        public IRuneWorkshopQueries RuneWorkshopQueries => runeWorkshop;
        public IRuneWorkshopCommands RuneWorkshopCommands => runeWorkshop;
        public int RuneWorkshopCoreLevel
        {
            get
            {
                int level = 1;
                for (var stage = Research.CurrentStage; stage?.Previous != null; stage = Research.FindStage(stage.Previous))
                    level++;
                return level;
            }
        }

        public void ConfigureRunes(RuneCatalog catalog, uint seed = 1, bool grantStarterKit = true)
        {
            if (HasRuneWorkshop || ticking) throw new InvalidOperationException("Cannot replace an active rune workshop.");
            var port = new WorldRuneHostPort(this);
            var ledger = new RuneWorkshopLedger(catalog, seed, port, grantStarterKit);
            var engine = new CircuitExecutionEngine(ledger);
            Defense.BindCircuitHook(port);
            runeHostPort = port;
            runeWorkshop = ledger;
            circuitEngine = engine;
            runeEvents = new Queue<CircuitTriggerContext>(512);
            actors.Damaged += OnRuneDamage;
            actors.Collapsed += OnRuneCollapse;
            actors.Moved += OnRuneMovement;
            workforce.GroundHaulCompleted += OnRuneWork;
            FacilitySimulation.ProductionCompleted += (actor, facility, item, units) => OnRuneWork(actor);
            Construction.ProjectCompleted += completion => OnRuneWork(completion.Actor);
            Residents.BreakdownStarted += CheckBreakdownOverload;
            ledger.CorruptionCommitted += RecordRuneCorruption;
            Campaign.RuneDropAwarded += ReceiveRuneDrop;
            if (Exploration != null) Exploration.RuneDropAwarded += ReceiveRuneDrop;
        }

        private void ReceiveRuneDrop(RuneDropAward award)
        {
            var entry = award.Entry;
            string reason;
            bool granted = entry.Kind == RuneDropKind.Pattern
                ? runeWorkshop.TryGrantPattern(entry.Id, award.PatternInstanceId, out reason)
                : runeWorkshop.TryGrantRune(entry.Id, entry.Count, out reason);
            if (!granted) throw new InvalidOperationException("기질 보상 지급 실패 · " + award.SourceId + " · " + reason);
        }

        private void RecordRuneCorruption(CircuitHostKey host, RuneCorruptionOutcome outcome)
        {
            if (!runeHostPort.TryResolve(host, out var actor, out var cell) || actor == null ||
                !Residents.TryRead(actor, out _)) return;
            string detail = outcome switch
            {
                RuneCorruptionOutcome.CorruptedBonus => "금기 각인으로 문양의 힘이 강해졌다",
                RuneCorruptionOutcome.CursedLocked => "금기 각인의 저주로 문양이 잠겼다",
                RuneCorruptionOutcome.Shattered => "금기 각인 중 문양이 깨졌다",
                _ => throw new InvalidOperationException("Unknown engraving outcome.")
            };
            residentSimulation.RecordCharacterExperience(actor, detail, cell);
        }

        public bool TryTriggerTrapManually(string facilityId, out string reason) =>
            DefenseTuning.TryManualTrigger(facilityId, out reason);

        public int ReadAvailableWarehouseItemStock(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return 0;
            long available = 0;
            var facilities = Facilities.Snapshots;
            for (int i = 0; i < facilities.Count; i++)
            {
                var storage = facilities[i];
                if (storage.Definition.IsDispatchStorage && storage.Operational)
                    available += storage.Inventory.Available(itemId);
            }
            return (int)Math.Min(int.MaxValue, available);
        }

        public bool TryReadRuneHostBuffer(CircuitHostKey host, out int availableShots, out int capacity)
        {
            availableShots = capacity = 0;
            if (!HasRuneWorkshop || !runeHostPort.TryResolve(host, out _, out _)) return false;
            TrapLoadoutDefinition recipe = null;
            if (host.Kind == CircuitHostKind.Trap)
            {
                var tuning = DefenseTuning.Read(host.HostId);
                recipe = tuning.Desired;
                capacity = tuning.MagazineCapacity;
                availableShots = tuning.BufferedShots;
            }
            if (!runeWorkshop.TryGetBinding(host, out var binding) || binding.CompiledCircuit.MaterialRequirements.Count == 0)
                return true;
            var requirements = binding.CompiledCircuit.MaterialRequirements;
            string container = runeHostPort.Container(host);
            if (!individualItems.TryReadCapacity(container, out int units)) return false;
            long cost = 0;
            int shots = int.MaxValue;
            for (int i = 0; i < requirements.Count; i++)
            {
                var item = requirements[i];
                if (item.Units <= 0) continue;
                long perShot = item.Units;
                if (recipe != null)
                    for (int j = 0; j < recipe.Selections.Count; j++)
                    {
                        var row = recipe.Selections[j];
                        if (!row.Payload.IsFluid && row.Payload.Disposition != TrapPayloadDisposition.Reusable &&
                            row.Payload.ItemId == item.ItemId) perShot += row.Units;
                    }
                shots = Math.Min(shots, (int)(individualItems.AvailableContents(container, item.ItemId) / perShot));
                cost += item.Units;
            }
            if (cost == 0) return true;
            if (host.Kind == CircuitHostKind.Trap) availableShots = Math.Min(availableShots, shots);
            else { capacity = (int)(units / cost); availableShots = shots; }
            return true;
        }

        public void CollectRuneWorkshopTargets(CircuitHostKind kind, List<RuneWorkshopHostSummary> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            output.Clear();
            if (!HasRuneWorkshop) return;
            if (kind == CircuitHostKind.Trap)
            {
                foreach (var facility in Facilities.Snapshots)
                    if (facility.Definition.TrapFrame != null && !facility.Ruined)
                        Add(new CircuitHostKey(kind, facility.Id), facility.Definition.Id + " · " + facility.Id);
                return;
            }
            foreach (var actor in actors.Members)
            {
                if (actor.IsVisiting || actor.OnExpedition) continue;
                if (kind == CircuitHostKind.Character)
                {
                    for (var slot = CharacterTriggerSlot.OnHit; slot <= CharacterTriggerSlot.NearDeath; slot++)
                        Add(new CircuitHostKey(kind, actor.Id, slot), actor.DisplayName);
                }
                else if (kind == CircuitHostKind.Weapon)
                {
                    foreach (var item in equipment.Query.ReadLoadout(actor.Id))
                        foreach (var feature in item.Definition.Features)
                            if (feature.Weapon != null)
                            {
                                Add(new CircuitHostKey(kind, item.Instance), actor.DisplayName + " · " + item.Definition.Item);
                                break;
                            }
                }
            }
            void Add(CircuitHostKey host, string name)
            {
                if (TryReadRuneHostBuffer(host, out int available, out int limit))
                    output.Add(new RuneWorkshopHostSummary(host.HostId, name, host.TriggerSlot, available, limit));
            }
        }

        public bool TryTriggerRuneHost(in CircuitTriggerContext context, out CircuitExecutionReport report)
        {
            report = null;
            if (!HasRuneWorkshop || executingRunes || !runeHostPort.TryResolve(context.Host, out _, out _)) return false;
            executingRunes = true;
            try
            {
                report = circuitEngine.Trigger(context, runeHostPort);
                return report.Status is CircuitExecutionStatus.Executed or CircuitExecutionStatus.Scheduled
                    or CircuitExecutionStatus.Accumulating or CircuitExecutionStatus.Overloaded;
            }
            finally { executingRunes = false; }
        }

        private void AdvanceRunes(double seconds)
        {
            if (!HasRuneWorkshop) return;
            // Owner callbacks raised while applying a step must wait for the borrowed report to be released.
            FlushRuneEvents();
            executingRunes = true;
            try { circuitEngine.AdvanceTime(seconds, runeHostPort); }
            finally { executingRunes = false; }
            FlushRuneEvents();
        }

        private void FlushRuneEvents()
        {
            if (executingRunes || !HasRuneWorkshop) return;
            while (runeEvents.Count != 0) TryTriggerRuneHost(runeEvents.Dequeue(), out _);
        }

        private void OnRuneMovement(string actor, CellCoord previous, CellCoord next)
        {
            if (previous != next) OnRuneWork(actor);
        }

        private void OnRuneWork(string actor) =>
            QueueCharacterRune(actor, CharacterTriggerSlot.MoveWork, actor, RuneDamageSource.Environment);

        private void OnRuneCollapse(string actor) =>
            QueueCharacterRune(actor, CharacterTriggerSlot.NearDeath, actor, RuneDamageSource.Environment);

        private void OnRuneDamage(string actor, string source, bool backlash)
        {
            var damage = backlash || runeHostPort.BacklashActive ? RuneDamageSource.Backlash :
                source == null ? RuneDamageSource.Environment :
                runeHostPort.SameSide(actor, source) ? RuneDamageSource.Friendly : RuneDamageSource.Hostile;
            if (damage is RuneDamageSource.Hostile or RuneDamageSource.Environment)
                QueueCharacterRune(actor, CharacterTriggerSlot.OnHit, source ?? actor, damage);
        }

        private void QueueCharacterRune(string actor, CharacterTriggerSlot slot, string target, RuneDamageSource damage)
        {
            if (runeWorkshop.HostBindings.Count == 0 || !actors.TryFind(actor, out var person) || person.OnExpedition) return;
            var host = new CircuitHostKey(CircuitHostKind.Character, actor, slot);
            if (!runeWorkshop.TryGetBinding(host, out _)) return;
            runeEvents.Enqueue(new CircuitTriggerContext(host, target, person.Cell.X, person.Cell.Y, ++runeCause, damage));
        }

        internal bool CanEngageWithRunes(string actor, string target, string instance, out bool support, out bool safeProjectile)
        {
            support = safeProjectile = false;
            if (!HasRuneWorkshop || instance == null ||
                !runeWorkshop.TryGetBinding(new CircuitHostKey(CircuitHostKind.Weapon, instance), out var binding)) return true;
            var circuit = binding.CompiledCircuit;
            support = circuit.InvertAllegianceToAlly;
            safeProjectile = WorldRuneHostPort.ProtectsAllies(circuit);
            bool ally = runeHostPort.SameSide(actor, target);
            return support ? ally && actor != target && actors.TryFind(target, out var person) && person.Wounded &&
                !runeHostPort.Captive(target) : !safeProjectile || !ally && !runeHostPort.Captive(target);
        }

        private bool ObserveRuneAttack(WeaponOutcome outcome)
        {
            if (!HasRuneWorkshop || outcome.Instance == null ||
                outcome.Kind is not (WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded
                    or WeaponOutcomeKind.Covered or WeaponOutcomeKind.Blocked)) return false;
            var host = new CircuitHostKey(CircuitHostKind.Weapon, outcome.Instance);
            if (!runeWorkshop.TryGetBinding(host, out var binding)) return false;
            var attack = outcome.Engagement;
            runeHostPort.BeginAttack(outcome.Instance, outcome.Actor);
            try
            {
                var context = new CircuitTriggerContext(host, attack.Defender, attack.FromX, attack.FromY, ++runeCause);
                if (TryTriggerRuneHost(context, out var report))
                    for (int i = 0; i < report.Slots.Count; i++)
                        if (report.Slots[i].Status == RuneSlotExecutionStatus.InsufficientMaterial)
                        {
                            residentSimulation.RecordEquipmentOutcome(outcome.Actor, report.Slots[i].Reason,
                                new CellCoord(attack.FromX, attack.FromY));
                            break;
                        }
            }
            finally { runeHostPort.EndAttack(); }
            return binding.CompiledCircuit.InvertAllegianceToAlly;
        }

        private void CheckBreakdownOverload(string actor)
        {
            if (!actors.TryFind(actor, out var person) || person.OnExpedition) return;
            long cause = ++runeCause;
            for (var slot = CharacterTriggerSlot.OnHit; slot <= CharacterTriggerSlot.NearDeath; slot++)
                Check(new CircuitHostKey(CircuitHostKind.Character, actor, slot));
            if (equipment.WeaponUse.TryReadWeapon(actor, out var weapon)) Check(new CircuitHostKey(CircuitHostKind.Weapon, weapon.Instance));

            void Check(CircuitHostKey host)
            {
                var context = new CircuitTriggerContext(host, actor, person.Cell.X, person.Cell.Y, cause, RuneDamageSource.Backlash);
                circuitEngine.TryCheckBreakdownOverload(context, runeHostPort, out _);
            }
        }
    }
}
