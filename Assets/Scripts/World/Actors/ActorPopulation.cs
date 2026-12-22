using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public enum CharacterSex { Unknown = 0, Female = 1, Male = 2, Asexual = 3 }
    internal static class CharacterSexValues
    {
        private static readonly CharacterSex[] values = { CharacterSex.Female, CharacterSex.Male, CharacterSex.Asexual };
        internal static ReadOnlySpan<CharacterSex> Known => values;
        internal static bool IsKnown(CharacterSex sex) => sex is CharacterSex.Female or CharacterSex.Male or CharacterSex.Asexual;
        internal static bool CanReproduce(CharacterSex sex) => sex is CharacterSex.Female or CharacterSex.Male;
    }

    // Only the simulation keeps actor handles. Screens read detached values from the world.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Walking))]
    public sealed class WorldActor
    {
        internal readonly ResidentBody Body;
        public string Id { get; }
        public string DisplayName { get; }
        internal CharacterSex Sex { get; }
        private readonly CharacterSpecies species;
        private readonly string form;
        private CharacterDyes dyes;
        private bool generatedDyes;
        internal bool HasCustomDyes => !generatedDyes && !dyes.Equals(CharacterDyes.Original);
        private long appearanceRevision;
        internal CharacterAppearanceView Appearance
        {
            get
            {
                int stageRevision = 0;
                string effectiveForm = species?.FormAt(form, Sex, Body?.CurrentYears ?? 0, out stageRevision);
                return new(species, effectiveForm, dyes, appearanceRevision + stageRevision);
            }
        }
        internal bool TryDye(CharacterDyes value)
        {
            if (species == null || !species.Accepts(value)) return false;
            if (!dyes.Equals(value)) { dyes = value; generatedDyes = false; appearanceRevision++; }
            return true;
        }
        private CellCoord cell;
        private Func<CellCoord> visitCell;
        public CellCoord Cell => visitCell == null ? cell : visitCell();
        public bool CapturedAway { get; internal set; }
        public bool IsVisiting => visitCell != null;
        private bool onExpedition;
        public bool OnExpedition
        {
            get => onExpedition;
            internal set { if (onExpedition == value) return; onExpedition = value; presenceChanged?.Invoke(); }
        }
        private readonly Action<string, CellCoord, CellCoord> moved;
        private readonly Action presenceChanged;
        public bool HasCombatBody => Body?.Plan.Physiology != null;
        public bool Wounded => Body?.IsWounded == true;
        public double CombatReadiness => IsDowned ? 0 : Body?.Vitals.Consciousness ?? 0;
        private readonly Func<string, IReadOnlyList<string>> readEquipment;
        public IReadOnlyList<string> EquippedItems => readEquipment?.Invoke(Id) ?? Array.Empty<string>();
        internal long CapacityRevision => Body?.CapacityRevision ?? 0;
        private Dictionary<BodyCapacityFactor, (long revision, bool available, double value)> capacityFactors;
        internal bool TryEvaluateCapacity(BodyCapacityFactor formula, out double value)
        {
            var factors = capacityFactors ??= new();
            long revision = CapacityRevision;
            if (factors.TryGetValue(formula, out var result) && result.revision == revision)
            {
                value = result.value;
                return result.available;
            }
            bool available = formula.TryCompute(Body, out value);
            factors[formula] = (revision, available, value);
            return available;
        }
        public long InjuryRevision => Body?.InjuryRevision ?? 0;
        public bool IsDowned => Body?.IsDowned == true;
        public ResidentAutonomy Autonomy => Body?.CombatActionsBlocked == true ? ResidentAutonomy.None : Body?.Autonomy ?? ResidentAutonomy.All;
        private readonly HashSet<string> proficiencies;
        internal CharacterPractice Practice { get; private set; }

        public bool TryReadProficiency(string id, out double experience)
        {
            experience = 0;
            if (proficiencies?.Contains(id) != true) return false;
            experience = Practice?.Read(id) ?? 0;
            return true;
        }

        public void LearnProficiency(string skill, double xp, double ceiling)
        {
            if (proficiencies?.Contains(skill) != true || !double.IsFinite(xp) || xp <= 0 ||
                !double.IsFinite(ceiling) || ceiling <= 0)
                throw new ArgumentException("Invalid proficiency or learning reward: " + skill);
            EarnPractice(skill, xp, Math.Min(ceiling, CharacterPractice.Maximum));
        }

        internal void EarnPractice(string skill, double xp, double ceiling)
        {
            if (Body?.Plan.Aging != null) xp *= BodyAgingRule.LearningMultiplier(Body.CurrentYears);
            CreditPractice(skill, xp, ceiling);
        }

        // Starting proficiencies are already earned and bypass the current learning rate.
        internal void CreditPractice(string skill, double xp, double ceiling)
        {
            var practice = Practice ?? new CharacterPractice();
            if (!practice.Credit(skill, xp, ceiling)) return;
            Practice = practice;
            walkingRevision = -1;
        }

        internal void RestorePractice(CharacterPractice practice)
        {
            Practice = practice;
            walkingRevision = -1;
        }

        private readonly Func<string, double?> movement;
        private long walkingRevision = -1;
        private double walkingRate;
        internal void InvalidateWalking() => walkingRevision = -1;
        public double Walking
        {
            get
            {
                if (IsDowned || (Autonomy & ResidentAutonomy.Move) == 0) return 0;
                long revision = Body?.CapacityRevision ?? 0;
                if (walkingRevision != revision)
                {
                    walkingRate = movement?.Invoke(Id) ?? Body?.Walking ?? 1;
                    walkingRevision = revision;
                }
                return walkingRate * (Body?.ReadCombatFactor(DungeonStory.World.Combat.CombatFactor.Movement) ?? 1);
            }
        }

        public bool TryReadCapacity(string capacity, out double value)
        {
            int column = Body?.Plan.FindCapacity(capacity) ?? -1;
            value = column < 0 ? 0 : Body.Capacity(column);
            return column >= 0;
        }

        internal WorldActor(string id, string displayName, CellCoord cell, ResidentBody body, CharacterSex sex, Func<string, double?> movement, HashSet<string> proficiencies,
            Func<string, IReadOnlyList<string>> readEquipment, Action<string, CellCoord, CellCoord> moved, Action presenceChanged,
            CharacterSpecies species, string form, CharacterDyes dyes, bool generatedDyes)
        {
            Id = id;
            this.species = species; this.form = form; this.dyes = dyes; this.generatedDyes = generatedDyes;
            DisplayName = displayName;
            Sex = sex;
            this.cell = cell;
            Body = body;
            this.proficiencies = proficiencies;
            this.movement = movement;
            this.readEquipment = readEquipment; this.moved = moved; this.presenceChanged = presenceChanged;
        }

        public void CompleteStep(TraversalStep step)
        {
            if (IsVisiting || OnExpedition || step.From != cell) throw new InvalidOperationException("Actor cannot complete this movement step.");
            var previous = cell; cell = step.To;
            if (previous != cell) moved?.Invoke(Id, previous, cell);
        }

        internal void BeginVisit(Func<CellCoord> location)
        {
            walkingRevision = -1;
            visitCell = location; presenceChanged?.Invoke();
        }
        internal void LeaveVisit(bool keepVisitCell = true)
        {
            if (keepVisitCell) cell = Cell;
            walkingRevision = -1;
            visitCell = null; presenceChanged?.Invoke();
        }

        public Action<double> BindNeedExposure(Func<string, int> resolve, Func<int, double> deficit)
        {
            if (Body == null || Body.Plan.BurdenCount == 0) return null;
            var indices = Body.Plan.BindNeeds(resolve);
            return seconds => Body.AdvanceNeeds(deficit, indices, seconds);
        }

        public SavedBody CaptureBody()
        {
            var saved = Body?.Capture() ?? new SavedBody();
            saved.sex = Sex;
            saved.displayName = DisplayName;
            saved.appearance = species == null ? null : new SavedCharacterAppearance
            {
                species = species.Id, form = form, generatedDyes = generatedDyes,
                cloth = dyes.Cloth, metal = dyes.Metal, leather = dyes.Leather, hair = dyes.Hair,
                hasSeparateClothDyes = species.SeparateClothDyes,
                trousers = species.SeparateClothDyes ? dyes.Trousers : 0,
                accent = species.SeparateClothDyes ? dyes.Accent : 0
            };
            return saved;
        }
    }

    public sealed partial class ActorPopulation
    {
        // Composition reports changes in external movement inputs without changing body state.
        public void InvalidateWalking(string id)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (TryFindIdentity(id, out var actor)) actor.InvalidateWalking();
        }
        private readonly Dictionary<string, WorldActor> actors = new Dictionary<string, WorldActor>(StringComparer.Ordinal);
        public long LocalActorsRevision { get; private set; }
        private void PresenceChanged() => LocalActorsRevision++;
        private void AddLocalActor(string id, WorldActor actor) { actors.Add(id, actor); LocalActorsRevision++; }
        private bool RemoveLocalActor(string id)
        { if (!actors.Remove(id)) return false; LocalActorsRevision++; return true; }
        private Action<string, CellCoord, CellCoord> movedObservers;
        private Action<string, CellCoord, CellCoord>[] movedHandlers = Array.Empty<Action<string, CellCoord, CellCoord>>();
        private Action<Exception> observerError = error => System.Diagnostics.Trace.TraceError(error.ToString());
        // The existing world binding also reports observers of committed body changes.
        public void BindMovementErrorReporter(Action<Exception> report) => observerError = report ?? throw new ArgumentNullException(nameof(report));
        internal void ReportObserverError(Exception error)
        {
            try { observerError(error); }
            catch (Exception reportingError)
            {
                System.Diagnostics.Trace.TraceError(new AggregateException("Actor observer error reporter failed.", error, reportingError).ToString());
            }
        }
        public event Action<string, CellCoord, CellCoord> Moved
        {
            add { movedObservers += value; RefreshMovementObservers(); }
            remove { movedObservers -= value; RefreshMovementObservers(); }
        }
        private void RefreshMovementObservers() => movedHandlers = movedObservers == null ? Array.Empty<Action<string, CellCoord, CellCoord>>()
            : Array.ConvertAll(movedObservers.GetInvocationList(), value => (Action<string, CellCoord, CellCoord>)value);
        private void ReportMoved(string actor, CellCoord previous, CellCoord next)
        {
            var handlers = movedHandlers;
            foreach (var handler in handlers)
                try { handler(actor, previous, next); }
                catch (Exception error) { ReportObserverError(error); }
        }
        private readonly Random generation = new();
        private readonly Random nameGeneration = new();
        private readonly Random dyeGeneration = new();
        private string[] characterNames = { "모르", "루미", "도란", "니아", "코르", "세라", "나린", "로아", "토비", "미루", "노엘", "리안", "아린", "루카", "노아", "엘라", "레오", "유리", "로렌", "모나", "테오", "라니", "네르", "루엔" };
        private readonly Dictionary<string, WorldActor> away = new(StringComparer.Ordinal);
        public ResidentBodySystem Bodies { get; }
        public void BindProtection(IBodyProtection protection) => Bodies.BindProtection(protection);
        public event Action<string, string, bool> Damaged;

        public bool TryApplyCombatHit(string id, uint hitSeed, double damageFraction, out BodyPartSnapshot hit) =>
            TryApplyCombatHit(id, hitSeed, damageFraction, out hit, null);

        public bool TryApplyCombatHit(string id, uint hitSeed, double damageFraction, out BodyPartSnapshot hit, string source)
        {
            hit = default;
            if (!TryFindParticipant(id, out var actor)) return false;
            long before = actor.InjuryRevision;
            bool applied = Bodies.TryApplyParticipantHit(actor.Body, hitSeed, damageFraction, out hit);
            if (applied && before != actor.InjuryRevision) Damaged?.Invoke(id, source, false);
            if (applied) CombatContact?.Invoke(id);
            return applied;
        }
        public bool TryBeginPregnancy(string first, string second, ref uint random) =>
            Bodies.TryBeginPregnancy(first, second, ref random);
        public event Action<string> Collapsed;
        public event Action<string> CombatContact;
        private void OnCollapse(string id)
        {
            if (!actors.ContainsKey(id) || Collapsed == null) return;
            foreach (Action<string> handler in Collapsed.GetInvocationList())
                try { handler(id); }
                catch (Exception error) { ReportObserverError(error); }
        }
        public IEnumerable<WorldActor> Members => actors.Values;
        public void CollectLocalActorIds(List<string> output)
        {
            output.Clear();
            foreach (var actor in actors.Values)
                if (!actor.OnExpedition) output.Add(actor.Id);
        }
        internal IEnumerable<WorldActor> ParticipatingActors()
        {
            foreach (var actor in actors.Values) yield return actor;
            foreach (var actor in away.Values) if (actor.OnExpedition) yield return actor;
            foreach (var actor in remote.Values) yield return actor;
        }
        private readonly Func<string, double?> movement;
        private HashSet<string> proficiencies;
        private Dictionary<string, CharacterPractice> restoringPractice;

        private readonly Func<string, string, string, bool> welcomeNewborn;
        private readonly Predicate<string> acceptsEquipment;
        private readonly Func<string, IReadOnlyList<string>, bool> receiveEquipment;
        private readonly Func<string, IReadOnlyList<string>> readEquipment;
        private readonly Predicate<string> ownsPersonalItems;
        public ActorPopulation(Func<string, double?> movement = null, Func<string, string, string, bool> welcomeNewborn = null,
            Predicate<string> acceptsEquipment = null, Func<string, IReadOnlyList<string>, bool> receiveEquipment = null,
            Func<string, IReadOnlyList<string>> readEquipment = null, Predicate<string> ownsPersonalItems = null)
        {
            this.movement = movement;
            this.welcomeNewborn = welcomeNewborn;
            this.acceptsEquipment = acceptsEquipment;
            this.receiveEquipment = receiveEquipment;
            this.readEquipment = readEquipment;
            this.ownsPersonalItems = ownsPersonalItems;
            Bodies = new ResidentBodySystem(this);
        }

        public bool HasPresentBodies => actors.Count > 0 && Bodies.Configured;
        public void AdvancePhysiology(double seconds) => Bodies.AdvancePhysiology(seconds);
        public void BindHealthProgress(Func<string,string,double> readRate, Action<string,string> recordHealthEvent,
            Func<string,bool> gasPresent, Func<string,CellCoord,double> readGas) =>
            Bodies.BindHealthProgress(readRate, recordHealthEvent, gasPresent, readGas);

        internal bool HasActors => actors.Count != 0 || away.Count != 0 || remote.Count != 0;

        internal void ConfigureProficiencies(IEnumerable<string> ids)
        {
            if (ids == null || HasActors || proficiencies != null) throw new InvalidOperationException("Proficiencies must be bound before actors spawn.");
            var definitions = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ids)
                if (string.IsNullOrWhiteSpace(id) || !definitions.Add(id)) throw new ArgumentException("Invalid character proficiency: " + id);
            proficiencies = definitions;
        }

        private bool KnowsProficiency(string id) => proficiencies?.Contains(id) == true;

        public bool CreditCompletedWork(string actorId, string skill, double units)
        {
            if (!double.IsFinite(units) || units <= 0 || !KnowsProficiency(skill) || !TryFind(actorId, out var actor)) return false;
            actor.EarnPractice(skill, units * .08, CharacterPractice.Maximum);
            return true;
        }

        public SavedActorPractice[] CapturePractice()
        {
            var rows = new List<SavedActorPractice>();
            void Capture(WorldActor actor)
            {
                if (actor.Practice != null) rows.Add(new SavedActorPractice { actorId = actor.Id, proficiencies = actor.Practice.Capture() });
            }
            foreach (var actor in actors.Values) Capture(actor);
            foreach (var actor in away.Values) Capture(actor);
            foreach (var actor in remote.Values) Capture(actor);
            return rows.ToArray();
        }

        // Attach experience as each identity is restored. Job routes and visitor roles can
        // query a skill-dependent movement rate immediately after attaching to that identity.
        public Action PreparePracticeRestore(SavedActorPractice[] rows)
        {
            if (rows == null) throw new ArgumentException("Missing character proficiency records.");
            if (HasActors || restoringPractice != null) throw new InvalidOperationException("Restore proficiencies before restoring actors.");
            if (rows.Length == 0) return null;
            var staged = new Dictionary<string, CharacterPractice>(StringComparer.Ordinal);
            foreach (var row in rows)
                if (string.IsNullOrWhiteSpace(row?.actorId) ||
                    !staged.TryAdd(row.actorId, CharacterPractice.FromSaved(row.proficiencies, proficiencies)))
                    throw new ArgumentException("Invalid or duplicate character proficiency holder: " + row?.actorId);
            restoringPractice = staged;
            return () =>
            {
                foreach (string id in staged.Keys) throw new ArgumentException("Missing character proficiency holder: " + id);
                restoringPractice = null;
            };
        }

        public bool TryFind(string id, out WorldActor actor)
        {
            actor = null;
            return id != null && actors.TryGetValue(id, out actor);
        }

        public bool CanInstallImplant(string id, string slot, string implant) =>
            TryFindParticipant(id, out var actor) && actor.Body != null && actor.Body.CanInstall(actor.Body.Plan.FindSlot(slot), implant, out _);

        public bool TryInstallImplant(string id, string slot, string implant)
        {
            if (!TryFindParticipant(id, out var actor) || actor.Body == null || !actor.Body.TryInstall(actor.Body.Plan.FindSlot(slot), implant)) return false;
            Bodies.TrackRecovery(actor.Body);
            Bodies.RecordHealthEvent?.Invoke(id, actor.Body.Read(actor.Body.Plan.FindSlot(slot)).ImplantLabel + " · 이식");
            return true;
        }

        public bool TrySpawn(string id, CellCoord cell, string planId, out WorldActor actor, CharacterOriginProfile origin = null) =>
            Create(id, cell, planId, null, null, out actor, origin: origin);

        public bool BeginVisit(string id, Func<CellCoord> location, bool restoringExisting, CharacterOriginProfile origin = null)
        {
            if (location == null) return false;
            var cell = location();
            WorldActor actor;
            if (restoringExisting)
            {
                if (!TryFind(id, out actor) || actor.Cell != cell || actor.IsVisiting) return false;
            }
            else if (!TrySpawn(id, cell, null, out actor, origin)) return false;
            actor.BeginVisit(location);
            return true;
        }

        public bool EndVisit(string id)
        {
            if (!TryFind(id, out var actor) || !actor.IsVisiting) return false;
            actor.LeaveVisit();
            Bodies.UntrackRecovery(actor.Body);
            return RemoveLocalActor(id);
        }

        public bool HasIdentity(string id) => id != null && (actors.ContainsKey(id) || away.ContainsKey(id) || remote.ContainsKey(id));
        public string ReadDisplayName(string id) => TryFindIdentity(id, out var actor) ? actor.DisplayName : null;
        public bool HasPersistentPersonalState(string id)
        {
            if (id == null || (!TryFind(id, out var actor) && !away.TryGetValue(id, out actor))) return false;
            return actor.Practice != null || ownsPersonalItems?.Invoke(id) == true || actor.EquippedItems.Count != 0 || actor.Body?.HasIndividualCondition == true ||
                actor.HasCustomDyes;
        }
        public bool CanForgetAbsentVisitor(string id) => TryFindVisitor(away, id, out _) && !HasPersistentPersonalState(id);
        public bool TryForgetAbsentVisitor(string id) => CanForgetAbsentVisitor(id) && away.Remove(id);
        public bool ReceiveEquipment(string id, IReadOnlyList<string> items)
        {
            if (id == null || items == null || !TryFindParticipant(id, out var actor) && !away.TryGetValue(id, out actor)) return false;
            if (actor.EquippedItems.Count != 0) return false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string item in items)
                if (string.IsNullOrWhiteSpace(item) || acceptsEquipment?.Invoke(item) != true || !seen.Add(item)) return false;
            return items.Count == 0 || receiveEquipment?.Invoke(id, items) == true;
        }
        public bool SuspendVisit(string id)
        {
            if (!TryFind(id, out var actor) || !actor.IsVisiting) return false;
            actor.LeaveVisit();
            RemoveLocalActor(id);
            away.Add(id, actor);
            Bodies.UntrackRecovery(actor.Body);
            return true;
        }
        public bool ReturnFromAway(string id, Func<CellCoord> location)
        {
            if (location == null || !TryFindVisitor(away, id, out var actor)) return false;
            away.Remove(id);
            actor.BeginVisit(location);
            AddLocalActor(id, actor);
            Bodies.TrackRecovery(actor.Body);
            return true;
        }
        // A resident's body is saved with its workforce record, including while the resident is away.
        public bool SetExpeditionAway(string id, bool leaving)
        {
            if (id == null) return false;
            if (leaving)
            {
                if (!TryFind(id, out var resident) || resident.IsVisiting) return false;
                RemoveLocalActor(id);
                resident.OnExpedition = true;
                away.Add(id, resident);
                return true;
            }
            if (!away.TryGetValue(id, out var returning) || !returning.OnExpedition) return false;
            away.Remove(id);
            returning.OnExpedition = false;
            AddLocalActor(id, returning);
            Bodies.TrackRecovery(returning.Body);
            if (returning.IsDowned) OnCollapse(id);
            return true;
        }

        public bool TryReadExpeditionWalking(string id, out double walking)
        {
            walking = 0;
            if (id == null || !away.TryGetValue(id, out var actor) || !actor.OnExpedition) return false;
            walking = actor.Walking;
            return true;
        }

        public bool TryApplyExpeditionHit(string id, uint hitSeed, double damageFraction, out BodyPartSnapshot hit)
        {
            hit = default;
            return id != null && away.TryGetValue(id, out var actor) && actor.OnExpedition &&
                Bodies.TryApplyParticipantHit(actor.Body, hitSeed, damageFraction, out hit);
        }

        public void CaptureAway(Action<string, SavedBody> capture)
        {
            foreach (var pair in away)
                if (!pair.Value.OnExpedition && !pair.Value.CapturedAway) capture(pair.Key, pair.Value.CaptureBody());
        }
        public bool RestoreAway(string id, SavedBody saved, int saveVersion = int.MaxValue)
        {
            if (!TryRestore(id, default, saved, saveVersion, out var actor)) return false;
            RemoveLocalActor(id);
            away.Add(id, actor);
            Bodies.UntrackRecovery(actor.Body);
            return true;
        }
        public bool TakeIntoCustody(string id, Func<CellCoord> location)
        {
            if (location == null || !TryFind(id, out var actor) || !actor.IsVisiting || !actor.HasCombatBody) return false;
            actor.BeginVisit(location);
            return true;
        }

        // Pre-localized combat saves kept the visitor's damage solely on the raid row.
        public bool ApplyLegacyCombatWounds(string id, double remainingHealth)
        {
            if (!TryFind(id, out var actor) || !actor.IsVisiting || !actor.HasCombatBody ||
                !(remainingHealth > 0 && remainingHealth <= 1)) return false;
            actor.Body.CapHealth(remainingHealth);
            return true;
        }

        public bool CanCompleteRecruitment(string id) =>
            TryFind(id, out var actor) && actor.IsVisiting;

        public bool CompleteRecruitment(string id)
        {
            if (!CanCompleteRecruitment(id)) return false;
            actors[id].LeaveVisit();
            return true;
        }

        public bool TryRestore(string id, CellCoord cell, SavedBody saved, bool hasBodyRecords, out WorldActor actor) =>
            TryRestore(id, cell, saved, hasBodyRecords ? int.MaxValue : 10, out actor);

        public bool TryRestore(string id, CellCoord cell, SavedBody saved, int saveVersion, out WorldActor actor)
        {
            bool hasBodyRecords = saveVersion >= 11;
            actor = null;
            if (string.IsNullOrWhiteSpace(id)) return false;
            if (!hasBodyRecords) saved = null;
            CharacterSex sex = saveVersion < 47 ? MigrateLegacySex(id) : saved?.sex ?? CharacterSex.Unknown;
            if (!CharacterSexValues.IsKnown(sex)) return false;
            if (hasBodyRecords && Bodies.Configured && string.IsNullOrWhiteSpace(saved?.planId)) return false;
            if (!Bodies.Configured && saved != null)
            {
                // JsonUtility can deserialize a null inline record as an empty object.
                if (!string.IsNullOrEmpty(saved.planId) || saved.parts?.Length > 0 || saved.burdens?.Length > 0 ||
                    saved.mending?.Length > 0 || saved.dressings?.Length > 0 || saved.splints?.Length > 0 || saved.illnesses?.Length > 0 || saved.implants?.Length > 0 || !string.IsNullOrEmpty(saved.coParent) || saved.gestation != 0 || saved.contracepted || saved.hasAge || saved.ageYears != 0 ||
                    saved.injuryRevision != 0 || saved.bloodLoss != 0 || saved.incapacity != 0 || saved.ingestionRandomState != 0 ||
                    saved.substances?.Length > 0 || saved.immunity?.Length > 0 || saved.grafts?.Length > 0 || saved.medicationHistory?.Length > 0 || saved.implantExposures?.Length > 0 || saved.hasPregnancy || ResidentBody.HasPregnancyContent(saved.pregnancy) ||
                    saved.combat != null && (saved.combat.manaSpent != 0 || saved.combat.suppression != 0 || saved.combat.sedation != 0 ||
                        saved.combat.manaBlocked != 0 || saved.combat.burning != 0 || saved.combat.burnPotency != 0)) return false;
                saved = null;
            }
            if (!Create(id, cell, saved?.planId, saved, sex, out actor)) return false;
            if (restoringPractice != null && restoringPractice.Remove(id, out var practice)) actor.RestorePractice(practice);
            return true;
        }

        // Through v46 pregnancy roles depended on ID parity. Only the legacy save reader uses this mapping.
        private static CharacterSex MigrateLegacySex(string id)
        {
            uint role = 2166136261u;
            foreach (char c in id) role = unchecked((role ^ c) * 16777619u);
            return (role & 1u) == 1 ? CharacterSex.Female : CharacterSex.Male;
        }

        private bool Create(string id, CellCoord cell, string planId, SavedBody saved, CharacterSex? restoredSex, out WorldActor actor, bool newborn = false, CharacterOriginProfile origin = null)
        {
            actor = null;
            if (origin != null)
                foreach (var entry in origin.Proficiencies)
                    if (!KnowsProficiency(entry.SkillId)) return false;
            if (saved == null && planId == null && origin?.Species != null)
            {
                if (species == null || !species.TryGetValue(origin.Species, out var selectedSpecies)) return false;
                planId = selectedSpecies.BodyPlan;
            }
            // Resolve the same species for anatomy and appearance, including older saves without appearance data.
            string speciesId = saved?.appearance?.species ?? origin?.Species;
            if (string.IsNullOrEmpty(speciesId)) speciesId = defaultSpecies;
            if (string.IsNullOrWhiteSpace(id) || HasIdentity(id)) return false;
            var random = origin == null ? generation : new Random(origin.Seed);
            if (!Bodies.TryCreate(id, planId, speciesId, restoredSex, random, out var body, out var sex)) return false;
            // Validate the detached body before consuming appearance rolls or registering the actor.
            if (saved == null && !newborn && origin != null)
            {
                if (origin.StartingAge is double years && body?.TrySetInitialAge(years) != true) return false;
                foreach (var condition in origin.StartingHealth)
                {
                    if (body == null) return false;
                    if (condition.IsImplant)
                    {
                        if (!body.TryInstall(body.Plan.FindSlot(condition.Slot), condition.Id, initialReplacement: true)) return false;
                    }
                    else if (!body.TryStartChronicIllness(condition.Id, condition.Slot)) return false;
                }
            }
            if (!TryPrepareAppearance(body?.Plan.Id, sex, saved, origin, out var speciesDefinition, out var formId, out var selectedDyes)) return false;
            // Even pre-body saves supply a restored sex. Never roll their appearance on load.
            bool generatedDyes = saved?.appearance?.generatedDyes == true;
            if (!restoredSex.HasValue && speciesDefinition != null)
            {
                selectedDyes = speciesDefinition.RollDyes(origin?.Seed, dyeGeneration);
                generatedDyes = !selectedDyes.Equals(CharacterDyes.Original);
            }
            if (saved != null) body.Restore(saved, sex);
            if (newborn) body.RestoreAge(true, 0);
            // Older saves used the starting resident's Korean name as its key. Preserve it on migration.
            string displayName = saved?.displayName ?? origin?.DisplayName;
            if (string.IsNullOrWhiteSpace(displayName))
                displayName = id.IndexOf(':') < 0 && id[0] >= '\uac00' && id[0] <= '\ud7a3'
                    ? id : characterNames[nameGeneration.Next(characterNames.Length)];
            actor = new WorldActor(id, displayName, cell, body, sex, movement, proficiencies, readEquipment, ReportMoved, PresenceChanged, speciesDefinition, formId, selectedDyes, generatedDyes);
            if (origin != null)
                foreach (var entry in origin.Proficiencies)
                    if (entry.Experience > 0) actor.CreditPractice(entry.SkillId, entry.Experience, CharacterPractice.Maximum);
            AddLocalActor(id, actor);
            if (body != null)
            {
                body.OnCollapse = OnCollapse;
                if (body.IsDowned) OnCollapse(id);
            }
            Bodies.TrackRecovery(body);
            return true;
        }

        public void ConfigureBodies(BodyPlan[] plans, string defaultPlan, string walkingCapacity) =>
            Bodies.Configure(plans, defaultPlan, walkingCapacity);

        public void ConfigureNames(IReadOnlyList<string> names)
        {
            if (HasActors) throw new InvalidOperationException("Configure names before creating characters.");
            string[] prepared = null;
            if (names != null && names.Count > 0)
            {
                prepared = new string[names.Count];
                for (int i = 0; i < names.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(names[i])) throw new ArgumentException("Empty character name.", nameof(names));
                    prepared[i] = names[i];
                }
            }
            if (prepared != null) characterNames = prepared;
        }

        public void CopyDefinitionsTo(ActorPopulation empty)
        {
            if (empty.HasActors || empty.Bodies.Configured || empty.proficiencies != null) throw new InvalidOperationException("Target population is already configured.");
            Bodies.CopyDefinitionsTo(empty.Bodies);
            empty.proficiencies = proficiencies;
            empty.characterNames = characterNames;
            empty.species = species; empty.defaultSpecies = defaultSpecies;
        }
    }
}
