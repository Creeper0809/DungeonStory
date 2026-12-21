using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Construction;

namespace DungeonStory.World.Industry
{
    public sealed class InvaderDefinition
    {
        internal string Id { get; }
        internal int LegacyHitPoints { get; }
        internal double Speed { get; }
        private static readonly TraversalPolicy defaultWalk = new(canOpenDoors: false, allowedKinds: TraversalKind.Walk | TraversalKind.Stairs);
        internal TraversalPolicy Traversal { get; }
        internal BuilderQualifications HumanSkills { get; }
        internal IReadOnlyList<string> Equipment { get; }
        internal string Species { get; }
        internal BoundaryBreachDefinition Breach { get; }
        public HostileCaptureDefinition Capture { get; }
        public RaidRiskPolicyDefinition Risk { get; }
        public SiegePlanPolicyDefinition Siege { get; }
        public IReadOnlyList<InvaderEnvironmentSource> EnvironmentSources { get; }
        public InvaderDefinition(string id, double cellsPerSecond, TraversalPolicy traversal = null,
            BuilderQualifications humanSkills = null, string[] equipment = null, int legacyHitPoints = 0, string species = null,BoundaryBreachDefinition breach=null,SiegePlanPolicyDefinition siege=null,InvaderEnvironmentSource[] environmentSources=null,HostileCaptureDefinition capture=null,RaidRiskPolicyDefinition risk=null)
        {
            if (string.IsNullOrWhiteSpace(id) || legacyHitPoints < 0 || !double.IsFinite(cellsPerSecond) || cellsPerSecond <= 0)
                throw new ArgumentException("Invalid invader definition: " + id);
            Traversal = traversal ?? defaultWalk;
            Id = id; LegacyHitPoints = legacyHitPoints; Speed = cellsPerSecond; Species = species;
            Breach=breach;Siege=siege;Capture=capture;Risk=risk;
            var sourceCopy=(InvaderEnvironmentSource[])(environmentSources??Array.Empty<InvaderEnvironmentSource>()).Clone();
            foreach(var source in sourceCopy)if(string.IsNullOrWhiteSpace(source.Channel) || string.IsNullOrWhiteSpace(source.RequiredEquipment))throw new ArgumentException("Invalid invader environment source on "+id);
            EnvironmentSources=Array.AsReadOnly(sourceCopy);
            HumanSkills = humanSkills ?? BuilderQualifications.None;
            var items = new List<string>(equipment ?? Array.Empty<string>());
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string item in items)
                if (string.IsNullOrWhiteSpace(item) || !seen.Add(item)) throw new ArgumentException("Invalid or repeated invader equipment on " + id);
            Equipment = items.AsReadOnly();
        }
    }

    public sealed class DefenseWeapon
    {
        internal readonly DefenseArea Area;
        internal readonly DefenseTrigger Trigger;
        internal readonly DefenseTarget Target;
        internal readonly double Interval, SplashSquared;
        internal readonly double InjuryFraction;
        public DefenseWeapon(DefenseArea area, DefenseTrigger trigger, DefenseTarget target, double shotInterval, double injuryFraction, float splashRadius = 0)
        {
            Area = area ?? throw new ArgumentNullException(nameof(area));
            if (!(injuryFraction > 0 && injuryFraction <= 1) || !double.IsFinite(shotInterval) || shotInterval <= 0 || !float.IsFinite(splashRadius) || splashRadius < 0)
                throw new ArgumentException("Invalid defense attack.");
            if (target == null || trigger == null) throw new ArgumentException("Missing defense policy.");
            if (target.UsesEntrant && !trigger.UsesCrossings)
                throw new ArgumentException("An activating target requires an entry trigger.");
            Trigger = trigger; Target = target; Interval = shotInterval; InjuryFraction = injuryFraction;
            SplashSquared = (double)splashRadius * splashRadius;
        }
    }

    public readonly struct InvaderView
    {
        public long Id { get; }
        public string CharacterId { get; }
        public float X { get; }
        public float Y { get; }
        public double Readiness { get; }
        public bool IsDowned { get; }
        public RaidActivity Activity { get; }
        public string ObjectiveId { get; }
        public string TargetId { get; }
        public string CargoItem { get; }
        public int CargoUnits { get; }
        public double WalkingCellsPerSecond { get; }
        public float ArrivalOffsetX { get; }
        public int FacingX { get; }
        public CellCoord Cell { get; }
        public bool IsScout { get; }
        internal InvaderView(long id, string characterId, float x, float y, double readiness, bool downed, RaidActivity activity, string objective, string target, string cargo, int units, double walking, float arrivalOffset, int facing, CellCoord cell, bool isScout)
        { Id = id; CharacterId = characterId; X = x; Y = y; Readiness = readiness; IsDowned = downed; Activity = activity; ObjectiveId = objective; TargetId = target; CargoItem = cargo; CargoUnits = units; WalkingCellsPerSecond = walking; ArrivalOffsetX = arrivalOffset; FacingX = facing; Cell = cell; IsScout = isScout; }
    }

    public readonly struct DefenseShotView
    {
        public CellCoord Origin { get; }
        public float TargetX { get; }
        public float TargetY { get; }
        internal DefenseShotView(CellCoord origin, float x, float y)
        { Origin = origin; TargetX = x; TargetY = y; }
    }

    // Commissioned facilities lend only the operating data the defense tick needs.
    public interface IDefenseEmplacement
    {
        string Id { get; }
        CellCoord Cell { get; }
        int Rotation { get; }
        DefenseWeapon Weapon { get; }
        bool Powered { get; }
    }

    internal interface ILegacyDefenseOccupants
    {
        int LegacyCount { get; }
        bool IsDownedAt(int index);
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(TryEnter), nameof(TrySendRaider), nameof(TryAnnounceRaid), nameof(TryApproach), nameof(AddInvader), nameof(Route), nameof(Advance), nameof(Move), nameof(TryReadStepDuration))]
    public sealed partial class DefenseSystem
    {
        private readonly List<string> executableRoleActions = new(2);
        private readonly IReadOnlyList<string> offeredRoleActions;
        private enum DefenseTimingPhase { NeedsBody, BehaviorTree, MovementObjective, Towers, Count }

        private sealed class Invader
        {
            internal RaidRiskMemory Risk;
            internal bool CombatSteeringActive;
            internal CellCoord? CombatSteeringGoal;
            internal readonly ForcedMotionState Motion=new();
            internal int Id, Step;
            internal long PlanId;
            internal string CharacterId;
            internal bool Active => !Exited;
            internal bool Exited;
            internal string Captive,CaptiveFailure;
            internal CellCoord? CaptiveExit;
            internal bool CarryingCaptive;
            internal RaidObjectiveDefinition Objective;
            internal RaidNotice Notice;
            internal string TargetId;
            internal CellCoord Entry;
            internal RaidActivity Activity;
            internal double WorkSeconds;
            internal Inventory.StockInventory Loot;
            internal int Cargo => Loot?.Total ?? 0;
            internal string CarriedItem => Cargo > 0 ? Objective.LootItem : null;
            internal long BlockedGrid = -1, BlockedLinks = -1;
            internal long ApproachCheckedAt = -1;
            internal CellCoord CheckedApproach;
            internal InvaderDefinition Kind;
            internal CellCoord Cell, Goal;
            internal CellCoord? CombatGoal;
            internal string Aggressor;
            internal string SiegeFailure;
            internal double Fraction;
            internal double ArrivalOffset;
            internal bool RepathAfterStep;
            internal PathResult Path;
            internal BoundaryPassageRoute Breach;
            internal double BreachSeconds;
            internal long BreachGrid=-1,BreachLinks=-1;
            internal TraversalPolicy MovementPolicy;
            internal PathResult DurationPath;
            internal int DurationStep = -1;
            internal long DurationGrid = -1, DurationLinks = -1;
            internal double StepDuration;
            internal void Position(out float x, out float y)
            {
                if(Motion.Active){x=(float)Motion.View.X;y=(float)Motion.View.Y;return;}
                x = Cell.X;
                y = Cell.Y;
                if (ArrivalOffset != 0) { x += (float)ArrivalOffset; return; }
                if (Path == null || Step >= Path.Steps.Count) return;
                var step = Path.Steps[Step];
                double fraction = step.PositionFraction(Fraction);
                x = (float)(Cell.X + (step.To.X - Cell.X) * fraction);
                y = (float)(Cell.Y + (step.To.Y - Cell.Y) * fraction + step.PositionLift(Fraction));
            }
            internal InvaderView View(IVisitingRaiders characters)
            {
                Position(out float x, out float y);
                int facing = ArrivalOffset != 0 ? -Math.Sign(ArrivalOffset) :
                    Math.Sign((Path != null && Step < Path.Steps.Count ? Path.Steps[Step].To.X : Goal.X) - Cell.X);
                if (facing == 0) facing = Entry.X > Cell.X ? -1 : 1;
                return new InvaderView(Id, CharacterId, x, y, characters.Readiness(CharacterId), characters.IsDowned(CharacterId), Activity, Objective?.Id, TargetId, CarriedItem, Cargo, Kind.Speed*characters.Walking(CharacterId)*100/Kind.Traversal.WalkCost, (float)ArrivalOffset, facing, Cell, Objective?.IsScout == true);
            }
        }
        private IDefenseOccupants defenseOccupants;
        private sealed class CompositeDefenseOccupants : IDefenseOccupants, ILegacyDefenseOccupants
        {
            private readonly IDefenseOccupants primary, additional;
            internal CompositeDefenseOccupants(IDefenseOccupants primary, IDefenseOccupants additional)
            { this.primary = primary; this.additional = additional; }
            public int Count => primary.Count + additional.Count;
            public int LegacyCount => primary is ILegacyDefenseOccupants legacy ? legacy.LegacyCount : primary.Count;
            public bool IsDownedAt(int index)
            {
                var source = index < primary.Count ? primary : additional;
                int local = index < primary.Count ? index : index - primary.Count;
                return source is ILegacyDefenseOccupants indexed ? indexed.IsDownedAt(local) : source.IsDowned(source.Read(local).CharacterId);
            }
            public DefenseOccupant Read(int index) => index < primary.Count ? primary.Read(index) : additional.Read(index - primary.Count);
            private bool InPrimary(string character)
            { for (int i = 0; i < primary.Count; i++) if (primary.Read(i).CharacterId == character) return true; return false; }
            public bool IsDowned(string character) => InPrimary(character) ? primary.IsDowned(character) : additional.IsDowned(character);
            public bool TryLegacyHit(string character, uint seed, double injury) =>
                InPrimary(character) ? primary.TryLegacyHit(character, seed, injury) : additional.TryLegacyHit(character, seed, injury);
        }
        private sealed class RaidDefenseOccupants : IDefenseOccupants, ILegacyDefenseOccupants
        {
            private readonly DefenseSystem owner;
            internal RaidDefenseOccupants(DefenseSystem owner) => this.owner = owner;
            public int Count => owner.incoming.Count;
            public int LegacyCount => Count;
            public bool IsDownedAt(int index) => owner.characters.IsDowned(owner.incoming[index].CharacterId);
            public DefenseOccupant Read(int index)
            {
                var actor = owner.incoming[index]; actor.Position(out float x, out float y);
                return new DefenseOccupant(actor.CharacterId, actor.Id, actor.Cell, actor.Goal, x, y, actor.Active && actor.ArrivalOffset == 0, true, false);
            }
            public bool IsDowned(string characterId) => owner.characters.IsDowned(characterId);
            public bool TryLegacyHit(string characterId, uint seed, double injuryFraction)
            {
                int index = owner.CombatIndex(characterId);
                if (index < 0) return false;
                var actor = owner.incoming[index];
#if DUNGEONSTORY_GRID_RENDERED_QA
                double before = owner.hitAudit == null ? 0 : owner.characters.Readiness(characterId);
#endif
                if (!owner.characters.ReceiveHit(characterId, seed, injuryFraction)) return false;
#if DUNGEONSTORY_GRID_RENDERED_QA
                owner.TraceDamage(actor, injuryFraction, before);
#endif
                if (owner.characters.IsDowned(characterId)) owner.Incapacitate(actor);
                return true;
            }
        }
        private readonly DefenseEmplacementController emplacements;
        private readonly List<Invader> incoming = new();
        private Dictionary<string, InvaderDefinition> definitions = new(StringComparer.Ordinal);
        private readonly NavigationService navigation;
        private readonly WorldEntrance entrance;
        private readonly Spatial.Grid grid;
        // The remainder of a shortest path is a shortest path for agents with the same policy and goal.
        // Only batch requests within one simulation step share this index. Actors keep their own cursor.
        private readonly Dictionary<(CellCoord start, CellCoord goal, TraversalPolicy policy), (PathResult path, int step)> gatePaths = new();
        private long gridRevision, linkRevision;

        //////////////////////////////
        // 방어 명령과 읽기 API 영역
        //////////////////////////////
        public IReadOnlyList<string> InvaderKinds { get; private set; } = Array.Empty<string>();
        public int ActiveCount => incoming.Count;
        public int DownedCount
        {
            get
            {
                int count = 0;
                foreach (var actor in incoming) if (characters.IsDowned(actor.CharacterId)) count++;
                return count;
            }
        }
        public int Entered { get; private set; }
        // Departures recorded by saves predating the shared body rule.
        public int Defeated { get; private set; }
        public int Escaped { get; private set; }
        private int legacyRecruited;
        public int Captured { get; private set; }
        public int Shots => emplacements.Shots;
        public int Hits => emplacements.Hits;
        public long Revision { get; private set; }
        public long VolleyRevision => emplacements.VolleyRevision;
        public int LastVolleyCount => emplacements.LastVolleyCount;
        public DefenseShotView ReadShot(int index) => emplacements.ReadShot(index);
        public InvaderView ReadInvader(int index) => incoming[index].View(characters);
        public int OperationalTowers => emplacements.OperationalTowers;
        private readonly Action evacuate;
        private readonly IVisitingRaiders characters;
        private readonly Func<string, string, double> performanceRate;
        internal DefenseSystem(Spatial.Grid grid, NavigationService navigation, RoomMap rooms, IRaidFacilities facilities, IRaidLootGround ground, Func<bool> hasCustomers, Action evacuate, IVisitingRaiders characters, Func<string, string, double> performanceRate = null,
            Action<Inventory.StockInventory, Func<CellCoord?>, Inventory.SavedStockLot[]> bindStorage = null, WorldEntrance entrance = null)
        { this.entrance = entrance; offeredRoleActions = executableRoleActions.AsReadOnly(); this.performanceRate = performanceRate; this.evacuate = evacuate; this.grid = grid; this.navigation = navigation; this.facilities = facilities; this.ground = ground; this.characters = characters ?? throw new ArgumentNullException(nameof(characters)); this.bindStorage = bindStorage; defenseOccupants = new RaidDefenseOccupants(this); emplacements = new DefenseEmplacementController(rooms, defenseOccupants, TraceEmplacementAim); emplacements.CaptureRiskWitnesses = CaptureTrapRiskWitnesses; }

#if DUNGEONSTORY_GRID_RENDERED_QA
        public bool TryReadFacilityActivityForQa(string id, out int shots, out int hits) =>
            emplacements.TryReadFacilityActivity(id, out shots, out hits);
#endif

        public bool TryEnter(string definitionId, CellCoord entry, CellCoord destination)
        {
            if (HasRaidSchedule || entry == destination || definitionId == null || !definitions.TryGetValue(definitionId, out var kind)) return false;
            if (entrance != null && !entrance.TryResolve(entry, kind.Traversal, out entry)) return false;
            var path = Route(entry, destination, kind.Traversal);
            if (path.path.Status != PathStatus.Success || Entered == int.MaxValue) return false;
            return AddInvader(kind, entry, destination, path, null);
        }
        private bool TryResolveRaidEntrance(CellCoord hint, TraversalPolicy policy, bool planned, out CellCoord entry,InvaderDefinition kind=null)
        {
            entry = hint;
            if (entrance == null) return navigation.CanOccupy(entry, policy);
            // A wave keeps its selected gate, even if that gate is subsequently blocked.
            if (planned && (hint.X == 0 || hint.X == grid.Width - 1)) return entrance.CanEnter(entry, policy) ||
                kind!=null && CanBreachEntrance(hint,kind);
            return entrance.TryResolve(hint, policy, out entry) || kind!=null && TryResolveBreachEntrance(hint,kind,out entry);
        }
        public static bool CanShareSettlement(bool invadersPresent, bool customersPresent) =>
            CanShareSettlement(invadersPresent, customersPresent, false);
        public static bool CanShareSettlement(bool invadersPresent, bool customersPresent, bool customersEvacuating) =>
            !invadersPresent || !customersPresent || customersEvacuating;

        private bool AddInvader(InvaderDefinition kind, CellCoord entry, CellCoord destination, (PathResult path, int step) path, RaidNotice notice,
            RaidSchedule withdrawing = null, string travellingParty = null, string travellingCharacter = null, long planId = 0)
        {
            int serial = Entered + 1;
            var actor = new Invader { Id = serial, PlanId = planId, Kind = kind, Entry = entry, Cell = entry, Goal = destination,
                Path = path.path, Step = path.step, ArrivalOffset = entrance == null ? 0 : WorldEntrance.StartOffset(entry),
                MovementPolicy = kind.Traversal, Notice = notice, Objective = notice?.Definition, TargetId = notice?.TargetId };
            if (withdrawing != null)
            {
                actor.Objective = withdrawing.Objective;
                actor.TargetId = withdrawing.TargetId;
                actor.Activity = RaidActivity.Retreating;
            }
            if (travellingParty != null)
            {
                if (raidTravel == null || !raidTravel.TryReceive(travellingParty, travellingCharacter, () => actor.Cell, out _)) return false;
                actor.CharacterId = travellingCharacter;
            }
            else actor.CharacterId = characters.ArriveArmed(serial, () => actor.Cell, kind.Equipment, kind.Species);
            if (string.IsNullOrWhiteSpace(actor.CharacterId)) return false;
            InitializeLoot(actor);
            if (actor.Objective?.IsScout != true && !HasRaidSchedule && !HasHostilePresence) evacuate();
            if(kind.Risk!=null)actor.Risk=new RaidRiskMemory(kind.Risk);
            incoming.Add(actor);
            if (planId != 0) (raidPlans.Find(planId) ?? throw new InvalidOperationException("Missing admitted raid plan.")).Active++;
            Entered = serial;
            TraceArrival(incoming[incoming.Count - 1]);
            Revision++;
            return true;
        }

        internal void Configure(InvaderDefinition[] kinds)
        {
            if (HasRaidSchedule || RaidInProgress) throw new InvalidOperationException("Cannot replace invader definitions during a raid.");
            var map = new Dictionary<string, InvaderDefinition>(StringComparer.Ordinal);
            var keys = new List<string>();
            foreach (var kind in kinds)
            {
                if (kind == null || !map.TryAdd(kind.Id, kind)) throw new ArgumentException("Missing or duplicate invader definition.");
                keys.Add(kind.Id);
            }
            gatePaths.Clear(); definitions = map; InvaderKinds = keys.AsReadOnly();
            hasRiskPolicies=false;foreach(var value in map.Values)if(value.Risk!=null){hasRiskPolicies=true;break;}
        }
        internal void CopyDefinitionsTo(DefenseSystem other)
        { other.definitions = definitions; other.InvaderKinds = InvaderKinds; other.objectives = objectives; other.ObjectiveKinds = ObjectiveKinds; other.knownProvisionItem=knownProvisionItem; other.hasRiskPolicies=hasRiskPolicies; }
        internal void Install(IDefenseEmplacement node) => emplacements.Install(node);
        internal void Remove(IDefenseEmplacement node) => emplacements.Remove(node);
        internal IDefenseTuning Tuning => emplacements;
        public void BindCircuitHook(DungeonStory.World.Defense.IDefenseCircuitHook hook) => emplacements.BindCircuitHook(hook);
        public bool IsTrapStealthed(string facility) => emplacements.IsTrapStealthed(facility);
        public bool TryManualTrigger(string facility, out string reason) => emplacements.TryManualTrigger(facility, out reason);
        public bool TryActivateFromRelay(string facility, string primaryTargetId, long causeEventId, out string reason)
            => emplacements.TryActivateFromRelay(facility, primaryTargetId, causeEventId, out reason);
        internal void ConnectDefenseEffects(IDefenseEffects effects) => emplacements.BindEffects(effects);
        internal void NotifyDefenseMovement(string characterId, CellCoord previous, CellCoord next) => emplacements.Entered(characterId, previous, next);
        internal void BindDefenseOccupants(IDefenseOccupants occupants)
        { defenseOccupants = occupants ?? throw new ArgumentNullException(nameof(occupants)); emplacements.BindOccupants(defenseOccupants); }
        internal void AddDefenseOccupants(IDefenseOccupants occupants) =>
            BindDefenseOccupants(new CompositeDefenseOccupants(defenseOccupants, occupants ?? throw new ArgumentNullException(nameof(occupants))));
        private void TraceEmplacementAim(IDefenseEmplacement node, int index) => TraceAim(node, index);
        private (PathResult path, int step) Route(CellCoord start, CellCoord goal, TraversalPolicy policy)
        {
            if (gridRevision != grid.Revision || linkRevision != navigation.Revision)
            {
                gatePaths.Clear(); gridRevision = grid.Revision; linkRevision = navigation.Revision;
            }
            if (gatePaths.TryGetValue((start, goal, policy), out var last) && navigation.IsPathCurrent(last.path, policy)) return last;
            var path = navigation.FindPath(start, goal, policy);
            for (int i = 0; i < path.Steps.Count; i++)
                gatePaths[(path.Steps[i].From, goal, policy)] = (path, i);
            return (path, 0);
        }
        public bool TryCopyMovementPath(string id, List<TraversalStep> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            foreach (var person in incoming)
                if (person.CharacterId == id)
                {
                    if (person.Active && person.Path != null)
                        for (int i = person.Step; i < person.Path.Steps.Count; i++) destination.Add(person.Path.Steps[i]);
                    return true;
                }
            return false;
        }

        public bool TryReadTraversalPolicy(string id, out TraversalPolicy policy)
        {
            foreach (var person in incoming)
                if (person.CharacterId == id)
                { policy = InvaderPolicy(person); return true; }
            policy = null; return false;
        }

        private TraversalPolicy InvaderPolicy(Invader actor, bool forRoute = false)
        {
            var mobility = actor.Kind.Traversal.ForMobility(characters.Walking(actor.CharacterId));
            var policy = actor.Risk?.Bind(mobility) ?? mobility;
            if (!ReferenceEquals(actor.MovementPolicy, policy))
            {
                actor.MovementPolicy = policy;
                actor.Breach=null;actor.BreachSeconds=0;
                InvalidateRoute(actor);
                actor.BlockedGrid = actor.BlockedLinks = actor.ApproachCheckedAt = -1;
            }
            // Keep the live personal policy for movement and blocked-state revisions.
            // Only the route query can share a mobility policy with identical entry costs.
            if (forRoute && actor.Risk != null && actor.Risk.IsEmpty && mobility.AdditionalCost == null)
                return mobility;
            return policy;
        }

        private void Move(int index, double delta, CellCoord? combatGoal=null)
        {
            var actor = incoming[index];
            var destination=combatGoal??(actor.Breach==null?actor.Goal:BreachApproach(actor.Breach));
            InvaderPolicy(actor);
            if (actor.BlockedGrid == grid.Revision && actor.BlockedLinks == navigation.GetTraversalRevision(InvaderPolicy(actor))) return;
            while (delta > 0 && actor.Active && (actor.Cell != destination || TraversalInProgress(actor)))
            {
                double duration;
                if (!TryReadStepDuration(actor, out duration))
                {
                    // A newly closed edge cannot rewind a body already on that edge.
                    if(TraversalInProgress(actor))
                    {
                        actor.BlockedGrid=grid.Revision; actor.BlockedLinks=navigation.GetTraversalRevision(InvaderPolicy(actor));
                        return;
                    }
                    (actor.Path, actor.Step) = Route(actor.Cell, destination, InvaderPolicy(actor, forRoute: true));
                    actor.Fraction = 0;
                    if (actor.Path.Status != PathStatus.Success)
                    {
                        actor.BlockedGrid = grid.Revision; actor.BlockedLinks = navigation.GetTraversalRevision(InvaderPolicy(actor)); return;
                    }
                    if (!TryReadStepDuration(actor, out duration))
                        throw new InvalidOperationException("Raid traversal changed during movement.");
                }
                var step = actor.Path.Steps[actor.Step];
                if(!TraversalInProgress(actor) && step.Link==null && !step.IsLedge && step.From.Y==step.To.Y &&
                    grid.GetBoundary(step.WalkBoundary).Kind==BoundaryKind.ClosedDoor &&
                    (boundaries==null || !boundaries.TryOpen(step.WalkBoundary,InvaderPolicy(actor))))
                {actor.BlockedGrid=grid.Revision;actor.BlockedLinks=navigation.GetTraversalRevision(InvaderPolicy(actor));return;}
                var next = step.To;
                double speed = step.UsesWalkingSpeed ? actor.Kind.Speed * characters.Walking(actor.CharacterId) : 1;
                if (speed <= 0) return;
                double elapsed = actor.Fraction * duration;
                bool complete = TraversalProgress.Advance(duration, speed, ref elapsed, ref delta, 0);
                actor.Fraction = elapsed / duration;
                if (!complete) return;
                actor.Step++;actor.Fraction=0;
                if(actor.RepathAfterStep)InvalidateRoute(actor);
                BeginDefenseTimingPhase(DefenseTimingPhase.Towers);
                CompleteCombatStep(index,next);
                EndDefenseTimingPhase();
                if (emplacements.HasEntryTriggers)
                {
                    BeginDefenseTimingPhase(DefenseTimingPhase.NeedsBody);
                    bool downed = characters.IsDowned(actor.CharacterId);
                    EndDefenseTimingPhase();
                    if (downed) return;
                }
            }
        }

        private static bool TraversalInProgress(Invader actor) =>
            actor.Fraction>0 && actor.Path!=null && actor.Step<actor.Path.Steps.Count;

        private static void InvalidateRoute(Invader actor, bool preserveStep=true)
        {
            actor.RepathAfterStep=preserveStep && TraversalInProgress(actor);
            if(!actor.RepathAfterStep){actor.Path=null;actor.Step=0;actor.Fraction=0;}
            actor.DurationPath=null;actor.DurationStep=-1;
            actor.BlockedGrid=actor.BlockedLinks=-1;
        }

        private static void ReplaceRoute(Invader actor,(PathResult path,int step) route)
        {
            InvalidateRoute(actor);
            if(!actor.RepathAfterStep)(actor.Path,actor.Step)=route;
        }

        private bool TryReadStepDuration(Invader actor, out double duration)
        {
            duration = 0;
            var policy = InvaderPolicy(actor);
            if (actor.Path == null || actor.Step >= actor.Path.Steps.Count) return false;
            var step = actor.Path.Steps[actor.Step];
            // Only the physical base time is reusable. Body speed is read again by Move,
            // and policies with environmental entry limits keep the live navigation check.
            bool reusable = step.UsesWalkingSpeed && policy.EnvironmentLimits.IsEmpty;
            if (reusable && ReferenceEquals(actor.DurationPath, actor.Path) && actor.DurationStep == actor.Step &&
                actor.DurationGrid == grid.Revision && actor.DurationLinks == navigation.GetTraversalRevision(policy))
            {
                duration = actor.StepDuration;
                return TraversalProgress.TryReadDuration(navigation, step, policy, ref duration, recheckCurrent: false);
            }
            if (!TraversalProgress.TryReadDuration(navigation, step, policy, ref duration)) return false;
            if (reusable)
            {
                actor.DurationPath = actor.Path;
                actor.DurationStep = actor.Step;
                actor.DurationGrid = grid.Revision;
                actor.DurationLinks = navigation.GetTraversalRevision(policy);
                actor.StepDuration = duration;
            }
            return true;
        }
        private bool movementTickPrepared;
        private double movementTickSeconds;
        internal void BeginMovementTick(double seconds)
        {
            if (movementTickPrepared) throw new InvalidOperationException("Defense movement tick was already prepared.");
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            emplacements.BeginTick(seconds); movementTickPrepared = true; movementTickSeconds = seconds;
        }

        internal void Advance(double seconds)
        {
            if (movementTickPrepared && movementTickSeconds != seconds) throw new InvalidOperationException("Prepared defense tick duration differs from advancement.");
            BeginDefenseTimingTick();
            BeginDefenseTimingPhase(DefenseTimingPhase.MovementObjective);
            TraceRaidTick();
            AdvanceRaidSchedule(seconds);
            RetryPendingLoot();
            if (movementTickPrepared)
            {
                movementTickPrepared = false;
            }
            else emplacements.BeginTick(seconds);
            if (incoming.Count > 0) Revision++;
            EndDefenseTimingPhase();
            for (int i = incoming.Count - 1; i >= 0; i--)
            {
                var actor = incoming[i];
                BeginDefenseTimingPhase(DefenseTimingPhase.NeedsBody);
                actor.Risk?.Advance(seconds);
                bool working = actor.Activity == RaidActivity.Working && !characters.IsDowned(actor.CharacterId);
                characters.AdvanceNeeds(actor.CharacterId, seconds, working);
                EndDefenseTimingPhase();
                if(characters.IsDowned(actor.CharacterId))ReleaseHostileCapture(actor);
                if(AdvanceForcedMotion(actor,i,seconds))
                {ResetMovement(actor,false);continue;}
                if (characters.IsDowned(actor.CharacterId)) { ReleaseHostileCapture(actor); if(actor.Aggressor!=null){PersonalCombat?.Stop(actor.CharacterId);actor.Aggressor=null;}Incapacitate(actor); continue; }
                if (actor.ArrivalOffset != 0)
                {
                    double available = seconds;
                    if (entrance.TryEnter(actor.Entry, InvaderPolicy(actor)))
                        WorldEntrance.Advance(ref actor.ArrivalOffset, actor.Kind.Speed * characters.Walking(actor.CharacterId) * 100 / actor.Kind.Traversal.WalkCost, ref available);
                    else if (actor.Objective?.IsScout != true) AdvanceExteriorBreach(actor,ref available);
                    continue;
                }
                if(ConsumeCombatSteering(actor,i,seconds))continue;
                if (actor.Objective?.IsScout == true)
                {
                    AdvanceScoutMission(i, seconds);
                    continue;
                }
                if(AdvanceHostileCapture(actor,i,seconds))continue;
                BeginDefenseTimingPhase(DefenseTimingPhase.BehaviorTree);
                executableRoleActions.Clear();
                executableRoleActions.Add(CharacterActionKeys.RaidObjective);
                string servingActivity = null;
                if (actor.Cargo > 0 && actor.Loot.Available(actor.CarriedItem) > 0 && characters.TrySelectServing(actor.CharacterId, actor.CarriedItem, true, out servingActivity))
                    executableRoleActions.Add(CharacterActionKeys.Eat);
                string action = characters.SelectAction(offeredRoleActions);
                if (action == CharacterActionKeys.Eat)
                {
                    if (ConsumeLoot(actor, servingActivity)) LootConsumed++;
                    EndDefenseTimingPhase();
                    continue;
                }
                EndDefenseTimingPhase();
                if (action != CharacterActionKeys.RaidObjective) continue;
                if(TryAdvanceSiegeDelivery(i,seconds))continue;
                if(TryHandleCachedSiegeFailure(i,seconds))continue;
                if(actor.Aggressor!=null && PersonalCombat!=null)
                {
                    if(PersonalCombat.Advance(actor.CharacterId,actor.Aggressor,seconds))continue;
                    PersonalCombat.Stop(actor.CharacterId);actor.Aggressor=null;StopCombatMovement(actor.CharacterId);
                }
                BeginDefenseTimingPhase(DefenseTimingPhase.MovementObjective);
                if (actor.Objective != null) AdvanceMission(i, seconds);
                else
                {
                    Move(i, seconds);
                    if (actor.Cell == actor.Goal && !TraversalInProgress(actor))
                    {
                        BeginDefenseTimingPhase(DefenseTimingPhase.NeedsBody);
                        bool downedAtExit = characters.IsDowned(actor.CharacterId);
                        EndDefenseTimingPhase();
                        if (!downedAtExit) Exit(actor);
                    }
                }
                EndDefenseTimingPhase();
            }
            BeginDefenseTimingPhase(DefenseTimingPhase.Towers);
            emplacements.Advance(seconds, RaidInProgress);
            EndDefenseTimingPhase();
            BeginDefenseTimingPhase(DefenseTimingPhase.MovementObjective);
            for (int i = incoming.Count - 1; i >= 0; i--)
                if (!incoming[i].Active)
                {
                    if(characters is IRaidDeparture permission) { if(!permission.TryDepart(incoming[i].CharacterId))continue; }
                    else characters.Depart(incoming[i].CharacterId);
                    RemoveAt(i);
                }
            if (gatePaths.Count != 0) gatePaths.Clear();
            EndDefenseTimingPhase();
            EndDefenseTimingTick();
        }

        private void Incapacitate(Invader actor)
        {
            ReleaseHostileCapture(actor);
            EndWork(actor);
            if (actor.Cargo == 0) return;
            string item = actor.CarriedItem;
            LootDropped += DropLoot(actor.Loot, actor.Cell, item);
            if (actor.Cargo > 0)
            {
                pendingLoot.Add((actor.Cell, item, actor.Loot));
                actor.Loot = null;
                InitializeLoot(actor);
            }
        }
        partial void TraceRaidTick();
        partial void BeginDefenseTimingTick();
        partial void BeginDefenseTimingPhase(DefenseTimingPhase phase);
        partial void EndDefenseTimingPhase();
        partial void EndDefenseTimingTick();
        partial void TraceArrival(Invader actor);
        partial void TraceEscape(Invader actor);
        partial void TraceAim(IDefenseEmplacement tower, int index);
        partial void TraceDamage(Invader actor, double injuryFraction, double readinessBefore);

        internal bool TryPrepareCapture(string characterId, out BuilderQualifications qualifications,
            out string objectiveId, out string targetId, out Action settle, out string reason)
        {
            qualifications = null;
            objectiveId = targetId = null;
            settle = null;
            reason = "The invader is no longer present.";
            if (string.IsNullOrEmpty(characterId)) return false;
            for (int i = 0; i < incoming.Count; i++)
            {
                var actor = incoming[i];
                if (actor.CharacterId != characterId || !actor.Active) continue;
                if (actor.Cargo > 0 && !ground.CanDrop(actor.Cell, actor.CarriedItem, actor.Cargo))
                {
                    reason = "Make room on the ground for the invader's " + actor.CarriedItem + ".";
                    return false;
                }
                qualifications = actor.Kind.HumanSkills;
                objectiveId = actor.Objective?.Id;
                targetId = actor.TargetId;
                int slot = i;
                settle = () =>
                {
                    if (actor.Cargo > 0)
                    {
                        int units = actor.Cargo;
                        int moved = DropLoot(actor.Loot, actor.Cell, actor.CarriedItem);
                        if (moved != units)
                            throw new InvalidOperationException("Raider cargo return space changed during capture.");
                        LootDropped += moved;
                    }
                    if (actor.Loot != null) { RetireLoot(actor.Loot); actor.Loot = null; }
                    ReleaseHostileCapture(actor);EndWork(actor);
                    RemoveAt(slot);
                    Captured++;
                    Revision++;
                };
                reason = null;
                return true;
            }
            return false;
        }

        private void RemoveAt(int i)
        {
            var plan = raidPlans.Find(incoming[i].PlanId);
            if (plan != null)
            {
                plan.Active--;
                if (plan.Active == 0 && plan.Remaining == 0) raidPlans.Plans.Remove(plan);
            }
            int last = incoming.Count - 1;
            incoming[i] = incoming[last]; incoming.RemoveAt(last);

        }

        internal DefenseCheckpoint Capture()
        {
            var rows = new SavedInvader[incoming.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var a = incoming[i];
                rows[i] = new SavedInvader { captive=a.Captive,carryingCaptive=a.CarryingCaptive,motion=a.Motion.Capture(), risks=a.Risk?.Capture()??Array.Empty<SavedRaidRisk>(), id = a.Id, planId = a.PlanId, characterId = a.CharacterId, kind = a.Kind.Id, cell = new SavedCell(a.Cell), goal = new SavedCell(a.Goal), aggressor=a.Aggressor, arrivalOffset=a.ArrivalOffset };
                CaptureMission(a, rows[i]);
            }
            return new DefenseCheckpoint { entered = Entered, escaped = Escaped, defeated = Defeated, recruited = legacyRecruited, captured = Captured, shots = Shots, hits = Hits,
                invaders = rows, cooldowns = emplacements.CaptureCooldowns(), tuning = emplacements.CaptureTuning(), coreStrikes = CoreStrikes, destroyedCores = DestroyedCores,
                lootTaken = LootTaken, lootEscaped = LootEscaped, lootDropped = LootDropped, lootConsumed = LootConsumed,
                pendingLoot = CapturePendingLoot(), raidSchedule = CaptureRaidSchedule(), raidReceipts = CaptureReceipts(), lastRaidPlanId = lastRaidPlanId };
        }
        private bool tuningRestored;
        internal void RestoreTuningProtection(DefenseCheckpoint data, int version)
        {
            if (tuningRestored) throw new InvalidOperationException("Defense tuning protection was already restored.");
            if (data == null) throw new ArgumentException("Missing defense checkpoint.");
            emplacements.ValidateTuning(data.tuning, version);
            emplacements.RestoreTuning(data.tuning, version);
            tuningRestored = true;
        }

        internal void Restore(DefenseCheckpoint data, int version)
        {
            if (data?.invaders == null || data.cooldowns == null || data.defeated < 0 || data.escaped < 0 ||
                data.recruited < 0 || version < 25 && data.recruited != 0 ||
                data.captured < 0 || version < 27 && data.captured != 0 ||
                data.entered != (long)data.invaders.Length + data.defeated + data.escaped + data.recruited + data.captured || data.shots < 0 || data.hits < 0 || version < 58 && data.hits < data.shots || data.shots == 0 && data.hits != 0)
                throw new ArgumentException("Invalid raid checkpoint.");
            emplacements.ValidateTuning(data.tuning, version);
            var ids = new HashSet<int>();
            var characterIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in data.invaders)
            {
                if (row == null || row.id <= 0 || row.id > data.entered || !ids.Add(row.id) || row.kind == null ||
                    version >= 25 && (string.IsNullOrWhiteSpace(row.characterId) || !characterIds.Add(row.characterId)) ||
                    !definitions.TryGetValue(row.kind, out var kind) || (version < 58 && (row.hp <= 0 || row.hp > kind.LegacyHitPoints)) ||
                    !grid.Contains(row.cell.Coordinate) || !grid.Contains(row.goal.Coordinate))
                    throw new ArgumentException("Invalid saved invader.");
                var actor = new Invader { Id = row.id, PlanId = version >= 84 ? row.planId : 0, Kind = kind, Cell = row.cell.Coordinate, Goal = row.goal.Coordinate, Aggressor=version>=74 && !string.IsNullOrEmpty(row.aggressor)?row.aggressor:null };
                string savedId = version >= 25 ? row.characterId : null;
                actor.CharacterId = characters.Resume(actor.Id, () => actor.Cell, savedId, version < 58 ? (double)row.hp / kind.LegacyHitPoints : 1);
                if (string.IsNullOrWhiteSpace(actor.CharacterId) || savedId != null && actor.CharacterId != savedId)
                    throw new ArgumentException("Invalid restored invader identity: " + row.id);
                actor.Motion.Restore(row.motion,actor.Cell);
                RestoreRisk(actor,row.risks);
                // A cancelled combat stride may still be leaving the exit cell at save
                // time. Fractional motion is transient; resume at this durable cell and
                // let the ordinary next tick commit the departure exactly once.
                RestoreMission(actor, row);
                WorldEntrance.ValidateOffset(row.arrivalOffset, actor.Cell, actor.Entry, grid.Width);
                if (row.arrivalOffset != 0 && entrance == null) throw new ArgumentException("An exterior arrival requires its world entrance.");
                actor.ArrivalOffset = row.arrivalOffset;
                incoming.Add(actor);
                RestoreHostileCapture(actor,row);
            }
            emplacements.RestoreCooldowns(data.cooldowns);
            if (!tuningRestored) RestoreTuningProtection(data, version);
            RestoreMissionTotals(data, version);
            Entered = data.entered; Defeated = data.defeated; Escaped = data.escaped; legacyRecruited = data.recruited; Captured = data.captured; emplacements.RestoreTotals(data.shots, data.hits);
            RestoreRaidSchedule(data.raidSchedule, version, data.lastRaidPlanId, data.raidReceipts);
            Revision++;
        }
    }
}
