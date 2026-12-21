using System;
using System.Collections.Generic;
using DungeonStory.World.Defense;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public readonly struct DefenseOccupant
    {
        public string CharacterId { get; }
        public long SortKey { get; }
        public CellCoord Cell { get; }
        public CellCoord Goal { get; }
        public float X { get; }
        public float Y { get; }
        public bool Active { get; }
        public bool Hostile { get; }
        public bool Unauthorized { get; }
        public bool IsDummy { get; }
        public DefenseOccupant(string characterId, long sortKey, CellCoord cell, CellCoord goal, float x, float y, bool active, bool hostile, bool unauthorized, bool isDummy = false)
        {
            CharacterId = characterId; SortKey = sortKey; Cell = cell; Goal = goal; X = x; Y = y; Active = active;
            IsDummy = isDummy; Hostile = !isDummy && hostile; Unauthorized = !isDummy && unauthorized;
        }
    }
    public interface IDefenseOccupants
    {
        int Count { get; }
        DefenseOccupant Read(int index);
        bool IsDowned(string characterId);
        bool TryLegacyHit(string characterId, uint seed, double injuryFraction);
    }
    internal delegate void DefenseAimTrace(IDefenseEmplacement node, int index);
    internal sealed class DefenseEmplacement
    {
        internal IDefenseEmplacement Node;
        internal double Cooldown;
        internal TrapFrameDefinition Frame;
        internal IDefenseSupply Supply;
        internal TrapLoadoutDefinition Desired, Applied;
        internal TrapTuningPreview Preview;
        internal bool Armed;
        internal string Reason;
        internal bool NeedsRestock;
        internal bool RaidPausedRestock;
        internal bool NotifyingCircuit;
        internal int Detections;
        internal double DelayRemaining;
        internal string DelayedTarget;
        internal readonly List<string> CircuitTargets = new();
        internal readonly IReadOnlyList<string> CircuitTargetView;
        internal DefenseEmplacement() => CircuitTargetView = CircuitTargets.AsReadOnly();
        internal void RequestRestock() => NeedsRestock = Frame.MagazineShots > 1 && Supply is IDefenseBufferedSupply;
        internal void ResetTrigger()
        {
            Detections = 0;
            DelayRemaining = 0;
            DelayedTarget = null;
        }
        internal readonly HashSet<string> PresentAtTickStart = new(StringComparer.Ordinal);
#if DUNGEONSTORY_GRID_RENDERED_QA
        internal int Shots, Hits;
#endif
    }
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(SelectTarget), nameof(IsInRange), nameof(Fire), nameof(ApplyLegacyHit))]
    internal sealed class DefenseEmplacementController : IDefenseTuning
    {
        private readonly List<DefenseEmplacement> towers = new();
        private readonly List<DefenseEmplacement> entryTowers = new();
        private readonly List<DefenseShotView> impactCenters = new();
        private readonly List<DefenseShotView> volley = new();
        private readonly RoomMap rooms;
        private readonly DefenseAimTrace traceAim;
        private IDefenseOccupants occupants;
        private int LegacyOccupantCount => occupants is ILegacyDefenseOccupants legacy ? legacy.LegacyCount : occupants.Count;
        private bool IsDowned(int index) => occupants is ILegacyDefenseOccupants indexed
            ? indexed.IsDownedAt(index) : occupants.IsDowned(occupants.Read(index).CharacterId);
        private bool firedThisTick, activating;
        private IDefenseEffects effects;
        private IDefenseCircuitHook circuit;
        private long lastCause;
        private int notifyingCircuits;
        private bool Busy => activating || notifyingCircuits != 0;
        private readonly List<DefenseOccupant> activationTargets = new();
        private readonly HashSet<string> activationActors = new(StringComparer.Ordinal);
        private readonly HashSet<string> activationHitActors = new(StringComparer.Ordinal);
        private Action<DefenseHitResult> hitObservers;
        private Action<DefenseHitResult>[] hitHandlers = Array.Empty<Action<DefenseHitResult>>();
        public event Action<DefenseHitResult> Hit
        {
            add { hitObservers += value; RefreshHitObservers(); }
            remove { hitObservers -= value; RefreshHitObservers(); }
        }
        private void RefreshHitObservers() => hitHandlers = hitObservers == null ? Array.Empty<Action<DefenseHitResult>>()
            : Array.ConvertAll(hitObservers.GetInvocationList(), value => (Action<DefenseHitResult>)value);
        private void PublishHit(DefenseEmplacement tower, string character)
        {
            Hits++;
#if DUNGEONSTORY_GRID_RENDERED_QA
            tower.Hits++;
#endif
            var result = new DefenseHitResult(tower.Node.Id, character);
            var handlers = hitHandlers;
            foreach (var handler in handlers)
                try { handler(result); }
                catch (Exception error) { tower.Reason = "Defense hit observer failed: " + error.Message; }
        }
        internal Func<IReadOnlyList<CellCoord>,IDefenseRiskObservation> CaptureRiskWitnesses;
        private readonly List<CellCoord> riskCells=new();
        private Action<DefenseActivationResult> activationObservers;
        private Action<DefenseActivationResult>[] activationHandlers = Array.Empty<Action<DefenseActivationResult>>();
        public event Action<DefenseActivationResult> Activated
        {
            add { activationObservers += value; RefreshActivationObservers(); }
            remove { activationObservers -= value; RefreshActivationObservers(); }
        }
        private void RefreshActivationObservers() => activationHandlers = activationObservers == null ? Array.Empty<Action<DefenseActivationResult>>()
            : Array.ConvertAll(activationObservers.GetInvocationList(), value => (Action<DefenseActivationResult>)value);
        internal int Shots { get; private set; }
        internal int Hits { get; private set; }
        internal long VolleyRevision { get; private set; }
        internal int LastVolleyCount => volley.Count;
        internal DefenseShotView ReadShot(int index) => volley[index];
        internal bool HasEntryTriggers => entryTowers.Count != 0;
        internal int OperationalTowers
        { get { int count = 0; foreach (var tower in towers) if (tower.Frame == null ? tower.Node.Powered : tower.Armed && tower.Applied != null && (!tower.Frame.RequiresPower || tower.Node.Powered)) count++; return count; } }
        internal DefenseEmplacementController(RoomMap rooms, IDefenseOccupants occupants, DefenseAimTrace traceAim)
        { this.rooms = rooms; this.occupants = occupants ?? throw new ArgumentNullException(nameof(occupants)); this.traceAim = traceAim; }
        internal void BindOccupants(IDefenseOccupants value) => occupants = value ?? throw new ArgumentNullException(nameof(value));
        internal DefenseOccupant ReadOccupant(int index) => occupants.Read(index);
        internal int FindOccupant(string characterId)
        { for (int i = 0; i < occupants.Count; i++) if (occupants.Read(i).CharacterId == characterId) return i; return -1; }
        internal void BindEffects(IDefenseEffects value) => effects = value ?? throw new ArgumentNullException(nameof(value));
        internal void BindCircuitHook(IDefenseCircuitHook hook)
        {
            if (circuit != null) throw new InvalidOperationException("Defense circuit hook is already bound.");
            circuit = hook ?? throw new ArgumentNullException(nameof(hook));
        }
        private DefenseCircuitPolicyOverride Policy(DefenseEmplacement tower)
        {
            if (circuit == null || tower?.Frame == null) return default;
            var policy = circuit.ReadPolicyOverride(tower.Node.Id);
            return policy.Active ? policy : default;
        }
        internal bool IsTrapStealthed(string facility) => Policy(Find(facility)).StealthFromSappers;
        internal void BeginTick(double seconds)
        {
            firedThisTick = false;
            foreach (var tower in towers) if (tower.Frame != null)
            {
                RefreshLoadout(tower); tower.PresentAtTickStart.Clear();
                if (tower.DelayedTarget != null) tower.DelayRemaining -= seconds;
                if (tower.Applied != null && !tower.Applied.Trigger.UsesCrossings)
                {
                    if (tower.Cooldown > 0)
                    {
                        tower.Cooldown -= seconds;
                        if (tower.Cooldown < -1e-10)
                        {
                            var policy = Policy(tower);
                            for (int i = 0; i < occupants.Count; i++)
                                if (IsOccupantInRange(tower.Node, i, occupants.Read(i), out _, out _, tower.Applied, policy))
                                    tower.PresentAtTickStart.Add(occupants.Read(i).CharacterId);
                        }
                    }
                }
                else tower.Cooldown = Math.Max(0, tower.Cooldown - seconds);
                if(tower.Cooldown<=1e-10)TryRearmMechanism(tower);
            }
        }
        internal void Install(IDefenseEmplacement node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (Find(node.Id) != null) throw new ArgumentException("Duplicate defense emplacement: " + node.Id);
            var tower = new DefenseEmplacement { Node = node };
            if (node is ITunableDefenseEmplacement tuning && tuning.Frame != null)
            {
                tower.Frame = tuning.Frame; tower.Supply = tuning.Supply ?? throw new ArgumentException("Missing defense supply: " + node.Id);
                tower.Desired = tower.Frame.DefaultLoadout;
                tower.RequestRestock();
                if (!tower.Supply.TryRequestLoadout(tower.Desired, out var reason)) throw new ArgumentException("Cannot request default trap loadout: " + reason);
                tower.Reason = "Awaiting loadout installation.";
                RefreshLoadout(tower);
            }
            towers.Add(tower); if (tower.Frame != null || node.Weapon.Trigger.UsesCrossings) entryTowers.Add(tower);
        }
        internal void Remove(IDefenseEmplacement node)
        {
            for (int i = 0; i < towers.Count; i++)
                if (towers[i].Node == node) { entryTowers.Remove(towers[i]); towers.RemoveAt(i); return; }
        }
        internal void Entered(string characterId, CellCoord previous, CellCoord next)
        {
            if (entryTowers.Count == 0) return;
            int entrant = -1;
            int count = LegacyOccupantCount;
            foreach (var tower in entryTowers) if (tower.Frame != null) { count = occupants.Count; break; }
            for (int i = 0; i < count; i++) if (occupants.Read(i).CharacterId == characterId) { entrant = i; break; }
            if (entrant < 0) return;
            foreach (var tower in entryTowers)
            {
                var actor = occupants.Read(entrant);
                if (!actor.IsDummy && IsDowned(entrant)) break;
                var node = tower.Node;
                if (tower.Frame != null)
                {
                    RefreshLoadout(tower);
                    var loadout = tower.Applied;
                    if (loadout == null || !loadout.Trigger.UsesCrossings || !tower.Armed || tower.Cooldown > 1e-10) continue;
                    var policy = Policy(tower);
                    if (actor.Active && Eligible(actor, loadout, policy, false) &&
                        loadout.Trigger.FiresOnEdge(policy.RoomWideSensor ? DefenseArea.Room : loadout.Area, rooms, node, previous, next))
                        FireTuned(tower, entrant, policy);
                }
                else if (!actor.IsDummy && node.Powered && node.Weapon.Trigger.FiresOnEdge(node.Weapon.Area, rooms, node, previous, next)) Fire(tower, entrant);
            }
        }
        internal void Advance(double seconds) => Advance(seconds, false);
        internal void Advance(double seconds, bool raidActive)
        {
            foreach (var tower in towers)
            {
                if (tower.Frame != null)
                {
                    if (tower.Supply is IDefenseBufferedSupply buffered && tower.Desired != null)
                    {
                        if (raidActive)
                        {
                            if (!tower.RaidPausedRestock)
                            {
                                buffered.TryRequestBufferedLoadout(tower.Desired, tower.Frame.MagazineShots, out _);
                                tower.RaidPausedRestock = true;
                                tower.NeedsRestock = true;
                            }
                        }
                        else if (tower.NeedsRestock || tower.RaidPausedRestock)
                        {
                            if (buffered.TryRequestBufferedLoadout(tower.Desired, tower.Frame.MagazineShots, out var failure))
                            {
                                tower.NeedsRestock = false;
                                tower.RaidPausedRestock = false;
                            }
                            else tower.Reason = failure;
                        }
                    }
                    RefreshLoadout(tower);
                    if (tower.DelayedTarget != null)
                    {
                        var delayedPolicy = Policy(tower);
                        if (delayedPolicy.TriggerDelaySeconds <= 0) tower.ResetTrigger();
                        else
                        {
                            if (tower.DelayRemaining > 1e-10) continue;
                            int target = FindOccupant(tower.DelayedTarget);
                            tower.ResetTrigger();
                            if (!tower.Applied.Target.UsesEntrant || target >= 0)
                                FireTuned(tower, target, delayedPolicy, mode: TriggerMode.Delayed);
                            continue;
                        }
                    }
                    if (tower.Applied != null && !tower.Applied.Trigger.UsesCrossings)
                    {
                        var policy = tower.Cooldown <= 1e-10 && tower.Armed ? Policy(tower) : default;
                        while (tower.Cooldown <= 1e-10)
                        {
                            double overdue = Math.Min(0, tower.Cooldown);
                            bool tickStartOnly = overdue < -1e-10;
                            if (tickStartOnly && SelectTarget(tower.Node, -1, tower.Applied, tower.PresentAtTickStart, policy) < 0)
                            { tower.Cooldown = 0; overdue = 0; tickStartOnly = false; }
                            double nextCooldown = overdue + tower.Frame.RearmSeconds;
                            if (nextCooldown <= overdue)
                            { tower.Armed = false; tower.Reason = "Trap rearm interval cannot advance this elapsed time."; throw new InvalidOperationException(tower.Reason); }
                            if (!FireTuned(tower, -1, policy, tickStartOnly)) { tower.Cooldown = 0; break; }
                            tower.Cooldown = nextCooldown;
                        }
                    }
                    continue;
                }
                if (!tower.Node.Powered || tower.Node.Weapon.Trigger.UsesCrossings) continue;
                if (tower.Cooldown > 0) tower.Cooldown -= seconds;
                while (tower.Cooldown <= 1e-10)
                {
                    if (!Fire(tower, -1)) { tower.Cooldown = 0; break; }
                    tower.Cooldown = Math.Min(0, tower.Cooldown) + tower.Node.Weapon.Interval;
                }
            }
        }
        internal SavedTowerCooldown[] CaptureCooldowns()
        {
            var cooling = new List<SavedTowerCooldown>();
            foreach (var tower in towers) if (tower.Frame == null && tower.Cooldown > 0) cooling.Add(new SavedTowerCooldown { site = tower.Node.Id, seconds = tower.Cooldown });
            return cooling.ToArray();
        }
        internal void RestoreCooldowns(SavedTowerCooldown[] rows)
        {
            foreach (var row in rows)
            {
                var tower = row == null ? null : towers.Find(value => value.Node.Id == row.site);
                if (tower == null || tower.Frame != null || tower.Node.Weapon.Trigger.UsesCrossings || tower.Cooldown != 0 || !double.IsFinite(row.seconds) || row.seconds <= 0 || row.seconds > tower.Node.Weapon.Interval + 1e-10)
                    throw new ArgumentException("Invalid saved tower cooldown.");
                tower.Cooldown = Math.Min(row.seconds, tower.Node.Weapon.Interval);
            }
        }
        internal void RestoreTotals(int shots, int hits) { Shots = shots; Hits = hits; }
#if DUNGEONSTORY_GRID_RENDERED_QA
        internal bool TryReadFacilityActivity(string id, out int shots, out int hits)
        {
            foreach (var tower in towers) if (tower.Node.Id == id) { shots = tower.Shots; hits = tower.Hits; return true; }
            shots = hits = 0; return false;
        }
#endif
        internal bool IsInRange(IDefenseEmplacement node, int index, int entrant, out float x, out float y, TrapLoadoutDefinition loadout = null)
            => IsOccupantInRange(node, index, occupants.Read(index), out x, out y, loadout);

        private static bool Eligible(in DefenseOccupant actor, TrapLoadoutDefinition loadout,
            in DefenseCircuitPolicyOverride policy, bool manual)
        {
            if (loadout == null) return actor.Hostile;
            if (manual) return true;
            if (actor.IsDummy) return loadout.Eligibility.AllowsDummy;
            if (policy.Indiscriminate) return true;
            if (policy.InvertToAllies) return !actor.Hostile && !actor.Unauthorized;
            return loadout.Eligibility.Allows(actor.Hostile, actor.Unauthorized);
        }

        private bool IsOccupantInRange(IDefenseEmplacement node, int index, in DefenseOccupant actor, out float x, out float y,
            TrapLoadoutDefinition loadout, DefenseCircuitPolicyOverride policy = default, bool manual = false)
        {
            // The entrant has crossed the last edge but has not escaped until entry effects finish.
            if (!actor.Active) { x = y = 0; return false; }
            x = actor.X; y = actor.Y;
            var area = policy.RoomWideSensor ? DefenseArea.Room : loadout?.Area ?? node.Weapon.Area;
            return area.Contains(rooms, node, actor.Cell, x, y) && Eligible(actor, loadout, policy, manual) &&
                (actor.IsDummy || !(occupants is ILegacyDefenseOccupants indexed ? indexed.IsDownedAt(index) : occupants.IsDowned(actor.CharacterId)));
        }

        private int SelectTarget(IDefenseEmplacement node, int entrant, TrapLoadoutDefinition loadout = null,
            HashSet<string> restrict = null, DefenseCircuitPolicyOverride policy = default, bool manual = false)
        {
            var target = loadout?.Target ?? node.Weapon.Target;
            if (target.UsesEntrant && !manual) return entrant >= 0 && (loadout == null
                ? occupants.Read(entrant).Hostile && !IsDowned(entrant)
                : IsOccupantInRange(node, entrant, occupants.Read(entrant), out _, out _, loadout, policy)) ? entrant : -1;
            int best = -1;
            double bestScore = double.PositiveInfinity;
            long bestSortKey = long.MaxValue;
            for (int i = 0, count = loadout == null ? LegacyOccupantCount : occupants.Count; i < count; i++)
            {
                var actor = occupants.Read(i);
                if (restrict != null && !restrict.Contains(actor.CharacterId)) continue;
                if (!IsOccupantInRange(node, i, actor, out var x, out var y, loadout, policy, manual)) continue;
                if (target.SelectsAll) return i;
                double score = target.Score(node.Cell, x, y, actor.Goal);
                if (score < bestScore || (score == bestScore && actor.SortKey < bestSortKey))
                { bestScore = score; bestSortKey = actor.SortKey; best = i; }
            }
            return best;
        }

        private bool Fire(DefenseEmplacement tower, int entrant)
        {
            if (tower.Frame != null) return FireTuned(tower, entrant, Policy(tower));
            var node = tower.Node;
            int index = SelectTarget(node, entrant);
            if (index < 0) return false;
            var weapon = node.Weapon;
            traceAim?.Invoke(node, index);
            if (!firedThisTick) { firedThisTick = true; volley.Clear(); VolleyRevision++; }
            Shots++;
#if DUNGEONSTORY_GRID_RENDERED_QA
            tower.Shots++;
#endif
            impactCenters.Clear();
            if (weapon.Target.SelectsAll)
            {
                // SelectTarget already checked the prefix and found the first matching invader.
                Impact(index);
                for (int i = index + 1; i < LegacyOccupantCount; i++)
                    if (IsInRange(node, i, entrant, out _, out _)) Impact(i);
            }
            else Impact(index);
            if (impactCenters.Count > 0)
                for (int i = LegacyOccupantCount - 1; i >= 0; i--)
                {
                    if (!occupants.Read(i).Active) continue;
                    var at = occupants.Read(i); var atX = at.X; var atY = at.Y;
                    foreach (var center in impactCenters)
                    {
                        double x = atX - center.TargetX, y = atY - center.TargetY;
                        if (x * x + y * y <= weapon.SplashSquared) { ApplyLegacyHit(tower, i); break; }
                    }
                }
            return true;

            void Impact(int i)
            {
                var at = occupants.Read(i); float x = at.X, y = at.Y;
                var shot = new DefenseShotView(node.Cell, x, y);
                volley.Add(shot);
                if (weapon.SplashSquared > 0) impactCenters.Add(shot);
                else ApplyLegacyHit(tower, i);
            }
        }

        private void ApplyLegacyHit(DefenseEmplacement tower, int index)
        {
            var target = occupants.Read(index);
            if (target.IsDummy || IsDowned(index)) return;
            double injuryFraction = tower.Node.Weapon.InjuryFraction;
            uint seed = unchecked((uint)(Hits + 1) * 0x9E3779B9u ^ (uint)target.SortKey * 0x85EBCA6Bu);
            riskCells.Clear();riskCells.Add(tower.Node.Cell);if(target.Cell!=tower.Node.Cell)riskCells.Add(target.Cell);
            var witnesses=CaptureRiskWitnesses?.Invoke(riskCells);
            if (!occupants.TryLegacyHit(target.CharacterId, seed, injuryFraction)) return;
            witnesses?.Commit();
            PublishHit(tower, target.CharacterId);
        }

        internal SavedTrapTuning[] CaptureTuning()
        {
            if (Busy) throw new InvalidOperationException("Cannot save during a defense activation.");
            var rows = new List<SavedTrapTuning>();
            foreach (var tower in towers) if (tower.Frame != null)
                rows.Add(new SavedTrapTuning { site = tower.Node.Id, frame = tower.Frame.Id, armed = tower.Armed,
                    cooldown = tower.Cooldown, pending = !ReferenceEquals(tower.Desired, tower.Applied), hasApplied = tower.Applied != null,
                    desired = CaptureLoadout(tower.Frame, tower.Desired), applied = CaptureLoadout(tower.Frame, tower.Applied) });
            return rows.ToArray();
        }
        private static SavedTrapLoadout CaptureLoadout(TrapFrameDefinition frame, TrapLoadoutDefinition loadout)
        {
            if (loadout == null) return null;
            var rows = new SavedTrapSlot[loadout.Selections.Count];
            for (int i = 0; i < rows.Length; i++)
            { var slot = loadout.Selections[i]; rows[i] = new SavedTrapSlot { slot = slot.SlotId, payload = slot.Payload.Id, units = slot.Units }; }
            return new SavedTrapLoadout { slots = rows, area = PolicyIndex(frame.AllowedAreas, loadout.Area),
                trigger = PolicyIndex(frame.AllowedTriggers, loadout.Trigger), target = PolicyIndex(frame.AllowedTargets, loadout.Target),
                eligibility = PolicyIndex(frame.AllowedEligibility, loadout.Eligibility) };
        }
        private static int PolicyIndex<T>(IReadOnlyList<T> values, T value) where T : class
        { for (int i = 0; i < values.Count; i++) if (ReferenceEquals(values[i], value)) return i; throw new ArgumentException("Unregistered trap policy."); }
        private static T ReadPolicy<T>(IReadOnlyList<T> values, int index)
        { if ((uint)index >= values.Count) throw new ArgumentException("Invalid saved trap policy."); return values[index]; }
        private static TrapLoadoutDefinition ReadLoadout(TrapFrameDefinition frame, SavedTrapLoadout saved)
        {
            if (saved == null) return null;
            if (saved.slots == null) throw new ArgumentException("Missing saved trap slots.");
            var slots = new TrapLoadoutSelection[saved.slots.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                var row = saved.slots[i] ?? throw new ArgumentException("Missing saved trap slot.");
                TrapPayloadDefinition payload = null;
                foreach (var candidate in frame.AllowedPayloads) if (candidate.Id == row.payload) { payload = candidate; break; }
                if (payload == null) throw new ArgumentException("Unknown saved trap payload: " + row.payload);
                slots[i] = new TrapLoadoutSelection(row.slot, payload, row.units);
            }
            var loadout = new TrapLoadoutDefinition(slots, ReadPolicy(frame.AllowedAreas, saved.area), ReadPolicy(frame.AllowedTriggers, saved.trigger),
                ReadPolicy(frame.AllowedTargets, saved.target), ReadPolicy(frame.AllowedEligibility, saved.eligibility));
            var preview = frame.Preview(loadout);
            if (!preview.Valid) throw new ArgumentException("Invalid saved trap loadout: " + preview.Reason);
            return loadout;
        }
        private static bool SameLoadout(TrapLoadoutDefinition left, TrapLoadoutDefinition right)
        {
            if (left == null || right == null) return ReferenceEquals(left, right);
            if (!ReferenceEquals(left.Area, right.Area) || !ReferenceEquals(left.Trigger, right.Trigger) || !ReferenceEquals(left.Target, right.Target) ||
                !ReferenceEquals(left.Eligibility, right.Eligibility) || left.Selections.Count != right.Selections.Count) return false;
            foreach (var row in left.Selections)
            {
                bool found = false;
                foreach (var other in right.Selections) if (row.SlotId == other.SlotId && ReferenceEquals(row.Payload, other.Payload) && row.Units == other.Units) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }
        internal void ValidateTuning(SavedTrapTuning[] saved, int version) => RestoreTuning(saved, version, true);
        internal void RestoreTuning(SavedTrapTuning[] saved, int version, bool validateOnly = false)
        {
            if (version < 88)
            {
                if (saved != null && saved.Length != 0) throw new ArgumentException("Trap tuning is unsupported by this save version.");
                return;
            }
            if (saved == null) throw new ArgumentException("Missing saved trap tuning.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var restored = new List<(DefenseEmplacement tower, TrapLoadoutDefinition desired, TrapLoadoutDefinition applied, bool armed, double cooldown)>();
            foreach (var row in saved)
            {
                if (row == null || row.site == null || !seen.Add(row.site)) throw new ArgumentException("Missing or duplicate saved trap tuning.");
                var tower = Find(row.site);
                if (tower?.Frame == null || tower.Frame.Id != row.frame || !double.IsFinite(row.cooldown) || row.cooldown < 0 ||
                    row.cooldown > tower.Frame.RearmSeconds + 1e-10) throw new ArgumentException("Invalid saved trap frame or cooldown.");
                var desired = ReadLoadout(tower.Frame, row.desired) ?? throw new ArgumentException("Missing desired trap loadout.");
                // Unity's inline JSON serializer turns a null class into an empty object.
                // Preserve installation presence explicitly; an empty installed loadout is also valid.
                if (!row.hasApplied && row.applied?.slots?.Length > 0) throw new ArgumentException("Uninstalled trap has applied payloads.");
                var applied = row.hasApplied ? ReadLoadout(tower.Frame, row.applied) ?? throw new ArgumentException("Missing applied trap loadout.") : null;
                if (!row.pending)
                { if (!SameLoadout(desired, applied)) throw new ArgumentException("Saved applied trap loadout differs from desired loadout."); applied = desired; }
                if (row.armed && (row.pending || applied == null)) throw new ArgumentException("Uninstalled trap cannot be armed.");
                restored.Add((tower, desired, applied, row.armed, row.cooldown));
            }
            foreach (var tower in towers) if (tower.Frame != null && !seen.Contains(tower.Node.Id)) throw new ArgumentException("Missing installed trap tuning: " + tower.Node.Id);
            if (validateOnly) return;
            foreach (var state in restored)
            {
                if (!state.tower.Supply.TryRequestLoadout(state.desired, out var reason)) throw new ArgumentException("Cannot restore trap supply request: " + reason);
                state.tower.Supply.RestoreProtection(state.desired, ReferenceEquals(state.desired, state.applied));
                state.tower.ResetTrigger();
                state.tower.RequestRestock();
                state.tower.Desired = state.desired; state.tower.Applied = state.applied; state.tower.Armed = state.armed;
                state.tower.Cooldown = state.cooldown; state.tower.Preview = state.applied == null ? null : state.tower.Frame.Preview(state.applied);
                state.tower.Reason = ReferenceEquals(state.desired, state.applied) ? null : "Awaiting restored loadout installation.";
            }
        }
        private DefenseEmplacement Find(string facility)
        { foreach (var tower in towers) if (tower.Node.Id == facility) return tower; return null; }
        private static void RefreshLoadout(DefenseEmplacement tower)
        {
            if (tower.Desired == null || ReferenceEquals(tower.Desired, tower.Applied)) return;
            if (!tower.Supply.TryReadReady(tower.Desired, out var reason)) { tower.Reason = reason; return; }
            tower.Applied = tower.Desired; tower.Preview = tower.Frame.Preview(tower.Applied); tower.Reason = null;
        }
        public TrapTuningPreview Preview(string facility, TrapLoadoutDefinition loadout)
        {
            var tower = Find(facility);
            return tower?.Frame == null ? new TrapTuningPreview("Facility does not support tuning.") : tower.Frame.Preview(loadout);
        }
        public DefenseTuningView Read(string facility)
        {
            var tower = Find(facility);
            if (tower?.Frame == null) throw new ArgumentException("Facility does not support tuning: " + facility);
            int shots = 0, capacity = tower.Frame.MagazineShots;
            if (tower.Supply is IDefenseBufferedSupply buffered &&
                buffered.TryReadBufferedShots(tower.Desired, out var available, out var limit))
            {
                shots = available;
                capacity = limit;
            }
            return new DefenseTuningView(facility, tower.Frame, tower.Desired, tower.Applied, tower.Armed, tower.Cooldown, tower.Reason, shots, capacity);
        }
        public bool TryConfigure(string facility, TrapLoadoutDefinition loadout, out string reason)
        {
            var tower = Find(facility);
            if (Busy) { reason = "Defense activation is in progress."; return false; }
            if (tower?.Frame == null) { reason = "Facility does not support tuning."; return false; }
            var preview = tower.Frame.Preview(loadout);
            if (!preview.Valid) { reason = preview.Reason; return false; }
            if (!tower.Supply.TryRequestLoadout(loadout, out reason)) return false;
            tower.ResetTrigger();
            tower.RequestRestock();
            tower.Armed = false; tower.Desired = loadout; tower.Reason = "Awaiting loadout installation.";
            RefreshLoadout(tower); reason = null; return true;
        }
        public bool TrySetArmed(string facility, bool armed, out string reason)
        {
            var tower = Find(facility);
            if (Busy) { reason = "Defense activation is in progress."; return false; }
            if (tower?.Frame == null) { reason = "Facility does not support tuning."; return false; }
            if (armed)
            {
                RefreshLoadout(tower);
                if (!ReferenceEquals(tower.Applied, tower.Desired) || tower.Applied == null)
                { reason = tower.Reason ?? "Loadout is not installed."; return false; }
                if (effects == null) { reason = "Defense effects are not connected."; return false; }
                if (!tower.Supply.TryReadReady(tower.Applied, out reason)) return false;
            }
            if (!armed) tower.ResetTrigger();
            tower.Armed = armed; if (armed) tower.Reason = null; reason = null; return true;
        }
        private bool TryRearmMechanism(DefenseEmplacement tower)
        {
            if(tower.Cooldown>1e-10)return false;
            var fixedEffects = tower.Frame.FixedEffects;
            bool required = false;
            for (int i = 0; i < fixedEffects.Count; i++)
                if (fixedEffects[i].RequiresRearm) { required = true; break; }
            if(!required)return true;
            if(effects==null){tower.Reason="Defense effects are not connected.";return false;}
            if(tower.Frame.RequiresPower&&!tower.Node.Powered){tower.Reason="Mechanical rearming requires power.";return false;}
            for (int i = 0; i < fixedEffects.Count; i++)
            {
                var effect = fixedEffects[i];
                if(effect.RequiresRearm&&!effect.CanRearm(effects,tower.Node.Cell,out tower.Reason))return false;
            }
            for (int i = 0; i < fixedEffects.Count; i++)
            {
                var effect = fixedEffects[i];
                if(effect.RequiresRearm&&!effect.Rearm(effects,tower.Node.Cell))
                {tower.Reason="Mechanical rearming was refused.";return false;}
            }
            tower.Reason=null;return true;
        }
        private enum TriggerMode { Sensor, Manual, Relay, Delayed }

        public bool TryManualTrigger(string facility, out string reason)
            => TryTrigger(facility, TriggerMode.Manual, null, 0, out reason);

        internal bool TryActivateFromRelay(string facility, string primaryTargetId, long causeEventId, out string reason)
        {
            if (causeEventId <= 0) { reason = "A relay requires a positive cause event ID."; return false; }
            return TryTrigger(facility, TriggerMode.Relay, primaryTargetId, causeEventId, out reason);
        }

        private bool TryTrigger(string facility, TriggerMode mode, string targetId, long cause, out string reason)
        {
            if (mode == TriggerMode.Manual && Busy) { reason = "Defense activation is in progress."; return false; }
            var tower = Find(facility);
            if (tower?.Frame == null) { reason = "Tunable trap not found."; return false; }
            if (!CanTrigger(tower, out reason)) return false;
            int target = mode == TriggerMode.Relay ? FindOccupant(targetId) : -1;
            if (mode == TriggerMode.Relay && target < 0) { reason = "Relay target not found."; return false; }
            bool fired = FireTuned(tower, target, Policy(tower), mode: mode, cause: cause);
            reason = fired ? null : tower.Reason ?? "Trap activation was refused.";
            return fired;
        }

        private bool CanTrigger(DefenseEmplacement tower, out string reason)
        {
            if (activating || tower.NotifyingCircuit) { reason = "Defense activation is in progress."; return false; }
            if (!tower.Armed) { reason = "Trap is disarmed."; return false; }
            if (tower.Applied == null || !ReferenceEquals(tower.Applied, tower.Desired))
            { reason = "Loadout is not installed."; return false; }
            if (tower.Cooldown > 1e-10) { reason = "Trap is on cooldown."; return false; }
            if (tower.Frame.RequiresPower && !tower.Node.Powered) { reason = "Trap requires power."; return false; }
            reason = null;
            return true;
        }

        private bool FireTuned(DefenseEmplacement tower, int entrant, DefenseCircuitPolicyOverride policy,
            bool tickStartOnly = false, TriggerMode mode = TriggerMode.Sensor, long cause = 0)
        {
            if (!CanTrigger(tower, out _)) return false;
            if (mode == TriggerMode.Sensor && tower.DelayedTarget != null) return false;
            if (effects == null) { tower.Reason = "Defense effects are not connected."; return false; }
            if(!TryRearmMechanism(tower))return false;
            var loadout = tower.Applied;
            bool manual = mode == TriggerMode.Manual;
            int selected = mode == TriggerMode.Relay
                ? (IsOccupantInRange(tower.Node, entrant, occupants.Read(entrant), out _, out _, loadout, policy) ? entrant : -1)
                : SelectTarget(tower.Node, entrant, loadout, tickStartOnly ? tower.PresentAtTickStart : null, policy, manual);
            if (selected < 0)
            {
                if (manual || mode == TriggerMode.Relay) tower.Reason = "No eligible trap target in range.";
                return false;
            }
            if (mode == TriggerMode.Sensor && policy.Active)
            {
                if (tower.Detections < policy.RequiredAccumulations - 1) { tower.Detections++; return false; }
                if (policy.TriggerDelaySeconds > 0)
                {
                    tower.DelayedTarget = occupants.Read(selected).CharacterId;
                    tower.DelayRemaining = policy.TriggerDelaySeconds;
                    return false;
                }
            }
            activationTargets.Clear();
            activationTargets.Add(occupants.Read(selected));
            if (loadout.Target.SelectsAll)
            {
                activationActors.Clear();
                activationActors.Add(activationTargets[0].CharacterId);
                for (int i = mode == TriggerMode.Relay ? 0 : selected + 1; i < occupants.Count; i++)
                {
                    var candidate = occupants.Read(i);
                    if ((!tickStartOnly || tower.PresentAtTickStart.Contains(candidate.CharacterId)) &&
                        IsOccupantInRange(tower.Node, i, candidate, out _, out _, loadout, policy, manual) &&
                        activationActors.Add(candidate.CharacterId)) activationTargets.Add(candidate);
                }
            }
            var impact = activationTargets[0].Cell;
            var outputs = tower.Preview.Effects;
            for (int i = 0; i < outputs.Count; i++)
            {
                var effect = outputs[i];
                if (effect.Definition.TargetsActor)
                {
                    foreach (var target in activationTargets)
                    {
                        if (policy.ExcludeAlliesFromEffects && !target.Hostile) continue;
                        if (!effect.Definition.CanApply(effects, target.CharacterId, target.Cell, effect.Rotated(tower.Node.Rotation), out tower.Reason)) return false;
                    }
                }
                else if (!effect.Definition.CanApply(effects, null, effect.Definition.ResolveCell(tower.Node.Cell,impact), effect, out tower.Reason)) return false;
            }
            if (!tower.Supply.TryPrepare(loadout, tower.Node.Id, out var claim, out tower.Reason)) return false;
            if (claim == null) throw new InvalidOperationException("Defense supply returned a missing activation claim: " + tower.Node.Id);
            activating = true;
            bool committed = false;
            try
            {
                if (!claim.Commit(out tower.Reason)) return false;
                committed = true;
                tower.ResetTrigger();
                tower.RequestRestock();
                tower.Cooldown = tower.Frame.RearmSeconds;
                if (!firedThisTick) { firedThisTick = true; volley.Clear(); VolleyRevision++; }
                Shots++;
#if DUNGEONSTORY_GRID_RENDERED_QA
                tower.Shots++;
#endif
                riskCells.Clear();riskCells.Add(tower.Node.Cell);
                for (int i = 0; i < outputs.Count; i++)
                {
                    var effect = outputs[i];
                    if(effect.Definition.TargetsActor)
                    {
                        foreach(var target in activationTargets)
                        {
                            if (policy.ExcludeAlliesFromEffects && !target.Hostile) continue;
                            var cell = effect.Definition.ObservedCell(tower.Node.Cell, target.Cell);
                            if (!riskCells.Contains(cell)) riskCells.Add(cell);
                        }
                    }
                    else
                    {var cell=effect.Definition.ObservedCell(tower.Node.Cell,impact);if(!riskCells.Contains(cell))riskCells.Add(cell);}
                }
                var witnesses = policy.StealthFromSappers ? null : CaptureRiskWitnesses?.Invoke(riskCells);
                int appliedEffects = 0; activationHitActors.Clear(); tower.Reason = null;
                for (int i = 0; i < outputs.Count; i++)
                {
                    var effect = outputs[i];
                    if (effect.Definition.TargetsActor)
                    {
                        foreach (var target in activationTargets)
                            if (!policy.ExcludeAlliesFromEffects || target.Hostile) Apply(effect, target.CharacterId, target.Cell);
                    }
                    else Apply(effect, null, impact);
                }
                foreach (var target in activationTargets) volley.Add(new DefenseShotView(tower.Node.Cell, target.X, target.Y));
                witnesses?.Commit();
                Publish(tower, new DefenseActivationResult(tower.Node.Id, activationTargets.Count, appliedEffects, loadout));
                void Apply(TrapEffectPreview effect, string actor, CellCoord cell)
                {
                    if (!effect.Definition.Apply(effects, actor, effect.Definition.ResolveCell(tower.Node.Cell,cell), effect.Rotated(tower.Node.Rotation)))
                    {
                        tower.Armed = false; tower.Reason = "Committed defense effect failed: " + tower.Node.Id;
                        throw new InvalidOperationException(tower.Reason);
                    }
                    appliedEffects++;
                    if (actor != null && effect.ImpactAttack.HasValue && activationHitActors.Add(actor)) PublishHit(tower, actor);
                }
            }
            catch (Exception exception)
            {
                tower.Armed = false; tower.Reason = (committed ? "Committed activation failed: " : "Activation commit failed: ") + exception.Message;
                throw;
            }
            finally { if (!committed) claim.Release(); activating = false; }
            // A synchronous relay may reuse controller scratch after the entire activation commits.
            if (policy.Active)
            {
                tower.CircuitTargets.Clear();
                foreach (var target in activationTargets) tower.CircuitTargets.Add(target.CharacterId);
                if (cause == 0) cause = checked(++lastCause);
                else lastCause = Math.Max(lastCause, cause);
                notifyingCircuits++;
                tower.NotifyingCircuit = true;
                try { circuit.OnTrapActivated(tower.Node.Id, tower.CircuitTargetView, tower.Node.Cell, cause); }
                catch (Exception error)
                {
                    tower.Armed = false;
                    tower.Reason = "Committed circuit activation failed: " + error.Message;
                    throw;
                }
                finally { tower.NotifyingCircuit = false; notifyingCircuits--; }
            }
            return true;
        }
        private void Publish(DefenseEmplacement tower, DefenseActivationResult result)
        {
            foreach (var observer in activationHandlers)
            {
                try { observer(result); }
                catch (Exception exception) { tower.Reason = "Defense observer failed: " + exception.Message; }
            }
        }
    }
}
