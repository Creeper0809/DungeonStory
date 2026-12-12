using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    public readonly struct CaptiveView
    {
        public string CharacterId { get; }
        public string PrisonId { get; }
        public CellCoord Cell { get; }
        public float X { get; }
        public float Y { get; }
        public bool InTransit { get; }
        public string EscortResidentId { get; }
        public bool EscortTogether { get; }
        public bool IsDowned { get; }
        public bool IsConscious { get; }
        public bool IsCarried => IsDowned && EscortTogether;
        public bool AwaitingManualEscort { get; }
        public bool EscortBlocked { get; }
        public IReadOnlyList<string> HumanSkills { get; }
        public string FormId { get; }
        public int Trust { get; }
        public bool WillMutate { get; }
        public bool HasIntel => Intel != null;
        public string Intel { get; }
        public string MissionObjectiveId { get; }
        public long CompletedWork { get; }
        public double InterviewWait { get; }
        public bool IsEating { get; }
        public string MealItemId { get; }
        public string MealActivityId { get; }
        public double MealElapsed { get; }
        public double MealDuration { get; }
        public long MealSerial { get; }
        public bool CanPersuade { get; }
        public bool CanIntimidate { get; }
        public bool CanConvert { get; }

        internal CaptiveView(Captive captive, bool downed, bool conscious, bool inCare)
        {
            CharacterId = captive.Id;
            PrisonId = captive.Site.Id;
            Cell = captive.Cell;
            (X, Y) = captive.Escort?.Position(captive.Cell) ?? ((float)captive.Cell.X, (float)captive.Cell.Y);
            InTransit = captive.Escort != null;
            EscortResidentId = captive.Escort?.Guard?.Id;
            EscortTogether = captive.Escort?.Together ?? false;
            IsDowned = downed;
            IsConscious = conscious;
            AwaitingManualEscort = captive.Escort?.AwaitingManual ?? false;
            EscortBlocked = captive.Escort?.Blocked ?? false;
            HumanSkills = captive.Training.Ids;
            FormId = captive.Workshop.FormId;
            Trust = captive.Trust;
            WillMutate = captive.Consents;
            MissionObjectiveId = captive.Objective;
            Intel = captive.Revealed ? captive.Intelligence : null;
            CompletedWork = captive.CompletedWork;
            InterviewWait = captive.InterviewWait;
            IsEating = captive.Meal?.IsValid == true;
            MealItemId = captive.Meal?.ItemId;
            MealActivityId = captive.Meal?.ActivityId;
            MealElapsed = captive.MealElapsed;
            MealDuration = captive.Meal?.DurationSeconds ?? 0;
            MealSerial = captive.MealSerial;
            CanPersuade = captive.Refusal(CaptiveAction.Persuade, inCare, conscious) == null;
            CanIntimidate = captive.Refusal(CaptiveAction.Intimidate, inCare, conscious) == null;
            CanConvert = captive.Refusal(CaptiveAction.Convert, inCare, conscious) == null;
        }
    }

    internal enum CaptiveAction { Persuade, Intimidate, Convert }

    internal sealed class Captive
    {
        internal readonly string Id, Objective, Target;
        internal CellCoord Cell;
        internal CaptiveEscort Escort;
        internal readonly BuilderQualifications Training;
        internal IPrisonPlace Site { get; private set; }
        internal IPrisonTerms Workshop => Site.Terms;
        internal bool Consents;
        internal string Intelligence => Objective == null ? null : Objective + " · " + Target;
        internal int Trust;
        internal double InterviewWait, WorkFraction;
        internal long CompletedWork;
        internal bool Revealed;
        internal bool LastDownedPose;
        internal ICaptiveMeal Meal;
        internal double MealElapsed;
        internal long MealSerial;

        internal Captive(string id, IPrisonPlace site, CellCoord cell, BuilderQualifications training, string objective, string target)
        { Id = id; Site = site; Cell = cell; Training = training; Objective = objective; Target = target; }

        internal void Redirect(IPrisonPlace destination, CaptiveEscort escort)
        { CancelMeal(); Site = destination; Escort = escort; }

        internal void CancelMeal()
        {
            var meal = Meal;
            if (meal != null && !meal.Release()) throw new InvalidOperationException("Cannot release captive meal: " + Id);
            Meal = null;
            MealElapsed = 0;
        }

        internal string Refusal(CaptiveAction action, bool inCare, bool conscious)
        {
            if (inCare) return "치료를 마친 뒤 진행할 수 있습니다.";
            if (Escort != null) return action == CaptiveAction.Convert
                ? "감옥에 도착해야 변이할 수 있습니다." : "감옥에 도착한 뒤 면담할 수 있습니다.";
            if (!conscious) return action == CaptiveAction.Convert
                ? "포로가 의식을 회복하면 변이할 수 있습니다." : "포로가 의식을 회복하면 면담할 수 있습니다.";
            if (action == CaptiveAction.Convert)
                return Consents ? null : "면담을 통해 변이에 대한 포로의 동의를 얻으세요.";
            if (!(InterviewWait <= 1e-8)) return "다음 면담까지 기다려 주세요.";
            return action switch
            {
                CaptiveAction.Persuade => Consents ? "이미 권속으로 변이하는 데 동의했습니다." : null,
                CaptiveAction.Intimidate => Objective == null || Revealed ? "이 포로에게서 더 알아낼 습격 정보가 없습니다." : null,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
        }
    }

    // The active role owns its place in custody, interviews and work. The shared person owns body and traits.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Advance), nameof(Dispatch))]
    public sealed class CustodySimulation
    {
        private readonly Action<string, CellCoord, CellCoord> reportCommittedMovement;
        private Action<string, CellCoord, CellCoord> movedObservers;
        private Action<string, CellCoord, CellCoord>[] movedHandlers = Array.Empty<Action<string, CellCoord, CellCoord>>();
        private Action<Exception> movementError = error => System.Diagnostics.Trace.TraceError(error.ToString());
        public void BindMovementErrorReporter(Action<Exception> report) => movementError = report ?? throw new ArgumentNullException(nameof(report));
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
                catch (Exception error) { movementError(error); }
        }
        private readonly ICustodyAccess access;
        private ICaptiveMealSupply mealSupply;
        private Action<CaptiveMealCompletion> mealObservers;
        private Action<CaptiveMealCompletion>[] mealHandlers = Array.Empty<Action<CaptiveMealCompletion>>();
        public event Action<CaptiveMealCompletion> MealCompleted
        {
            add { mealObservers += value; RefreshMealObservers(); }
            remove { mealObservers -= value; RefreshMealObservers(); }
        }
        private void RefreshMealObservers() => mealHandlers = mealObservers == null ? Array.Empty<Action<CaptiveMealCompletion>>()
            : Array.ConvertAll(mealObservers.GetInvocationList(), value => (Action<CaptiveMealCompletion>)value);

        public void ConfigureMeals(ICaptiveMealSupply supply)
        {
            if (ReferenceEquals(mealSupply, supply)) return;
            foreach (var captive in order) captive.CancelMeal();
            mealSupply = supply;
        }
        private readonly Spatial.Grid grid;
        private readonly NavigationService navigation;
        private readonly Func<string, double> walking;
        private readonly Func<string, string, string, double> readRate;
        private readonly Func<string, bool> isDowned, isConscious, receivingCare;
        private readonly Action<string, string, double> creditWork;
        private readonly Action<string, string, CellCoord> recordOutcome;
        private readonly Action<string, double, bool> advanceNeeds;
        private readonly Predicate<string> available;
        private readonly Func<bool> acceptsCommands;
        private readonly Func<long> environmentRevision;
        private int travelling;
        private readonly Dictionary<string, Captive> byId = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SavedReturningCaptive> returning = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> occupancy = new(StringComparer.Ordinal);
        private readonly List<Captive> order = new();
        public IReadOnlyList<CaptiveView> Prisoners { get; }
        public Captivity Captivity { get; }
        internal long PoseRevision { get; private set; }
        internal long OccupancyRevision { get; private set; }

        public CustodySimulation(ICustodyAccess access, Spatial.Grid grid, NavigationService navigation,
            Predicate<string> available, Func<bool> acceptsCommands, Func<long> environmentRevision,
            Func<string, double> walking, Func<string, bool> isDowned, Func<string, bool> isConscious,
            Action<string, string, double> creditWork, Action<string, string, CellCoord> recordOutcome,
            Func<string, string, string, double> readRate, Func<string, bool> receivingCare,
            Action<string, double, bool> advanceNeeds)
        {
            Captivity = new Captivity(this);
            reportCommittedMovement = ReportMoved;
            this.available = available;
            this.acceptsCommands = acceptsCommands;
            this.environmentRevision = environmentRevision;
            this.access = access;
            this.grid = grid;
            this.navigation = navigation;
            this.walking = walking;
            this.readRate = readRate;
            this.receivingCare = receivingCare;
            this.isDowned = isDowned;
            this.isConscious = isConscious;
            this.creditWork = creditWork;
            this.recordOutcome = recordOutcome;
            this.advanceNeeds = advanceNeeds ?? throw new ArgumentNullException(nameof(advanceNeeds));
            Prisoners = new SnapshotList<Captive, CaptiveView>(order, View);
        }

        private CaptiveView View(Captive captive) => new(captive, isDowned(captive.Id), isConscious(captive.Id), receivingCare(captive.Id));

        internal int Occupied(string prisonId) => prisonId != null && occupancy.TryGetValue(prisonId, out int n) ? n : 0;
        internal bool HasVacancy(string prisonId) => TryFindVacancy(prisonId, out _, out _);
        public bool IsOccupied(string prisonId) => Occupied(prisonId) != 0;
        public bool IsAwaitingReturn(string id) => id != null && returning.ContainsKey(id);
        public bool CanReserveReturn(string id, string prisonId, string escort, double readiness, out string reason)
        {
            if (string.IsNullOrWhiteSpace(id) || byId.ContainsKey(id) || returning.ContainsKey(id))
            { reason = "이미 생포했거나 신원을 확인할 수 없습니다."; return false; }
            foreach (var pending in returning.Values)
                if (pending.escort == escort) { reason = "이 대원은 이미 다른 포로를 맡고 있습니다."; return false; }
            return TryFindVacancy(prisonId, out var site, out reason) && CanRestrain(site, false, isDowned(id), readiness, out reason);
        }
        public bool TryReserveReturn(string id, string prisonId, string fort, string escort, double readiness, out string reason)
        {
            if (string.IsNullOrWhiteSpace(fort) || string.IsNullOrWhiteSpace(escort))
            { reason = "포로를 데려올 요새와 대원을 선택하세요."; return false; }
            if (!CanReserveReturn(id, prisonId, escort, readiness, out reason)) return false;
            returning.Add(id, new SavedReturningCaptive { id = id, prison = prisonId, fort = fort, escort = escort });
            occupancy[prisonId] = Occupied(prisonId) + 1;
            OccupancyRevision++;
            return true;
        }
        public bool TryReadReturningEscort(string id, out string escort)
        {
            escort = id != null && returning.TryGetValue(id, out var pending) ? pending.escort : null;
            return escort != null;
        }
        public bool TryPrepareReturn(string id, CellCoord arrival, out Action admit, out string reason)
        {
            admit = null;
            if (id == null || !returning.TryGetValue(id, out var pending) || !access.TryGet(pending.prison, out var site))
            { reason = "귀환할 포로의 감옥 예약을 확인할 수 없습니다."; return false; }
            if (!TryPlanEscort(id, arrival, site, out var escort, out reason)) return false;
            var captive = new Captive(id, site, arrival, BuilderQualifications.None, null, null) { Escort = escort };
            admit = () =>
            {
                if (!returning.Remove(id)) throw new InvalidOperationException("Returning captive already admitted: " + id);
                occupancy[site.Id]--;
                Add(captive);
            };
            return true;
        }
        public void ValidateReturning(Func<string, string, string, bool> accompanying)
        {
            foreach (var pending in returning.Values)
                if (!accompanying(pending.id, pending.fort, pending.escort)) throw new ArgumentException("Returning captive has no expedition escort: " + pending.id);
        }
        public Func<CellCoord> BindLocation(string id)
        {
            var captive = byId[id];
            return () => captive.Cell;
        }
        public bool TryRead(string id, out CaptiveView view)
        {
            view = default;
            if (id == null || !byId.TryGetValue(id, out var captive)) return false;
            view = View(captive);
            return true;
        }

        private bool TrySelectEscort(string id, out Captive captive, out string reason)
        {
            captive = null;
            if (!acceptsCommands()) { reason = "처리 중인 작업이 끝난 뒤 다시 시도하세요."; return false; }
            if (id == null || !byId.TryGetValue(id, out captive) || captive.Escort == null)
            { reason = "감옥 밖에서 인계를 기다리는 포로를 선택하세요."; return false; }
            reason = null;
            return true;
        }

        internal bool TryAssignEscort(string prisonerId, string residentId, out string reason)
        {
            if (!TrySelectEscort(prisonerId, out var captive, out reason)) return false;
            if (!captive.Site.IsOperational) { reason = "사용 가능한 감옥으로 목적지를 바꾸세요."; return false; }
            if (captive.Escort.Guard != null) { reason = "이미 담당 주민이 있습니다."; return false; }
            bool downed = isDowned(prisonerId);
            captive.Escort.SetCarrierNeeded(downed);
            if (string.IsNullOrWhiteSpace(residentId) || !CanEscort(captive, residentId, downed) ||
                !access.TryReserveEscort(residentId, captive.Cell, out var guard,
                    policy => captive.Escort.CanDeliver(policy, captive.Cell, navigation)))
            { reason = "포로에게 갈 수 있는 빈손의 대기 주민을 선택하세요."; return false; }
            captive.Escort.Assign(guard, guard.Cell == captive.Cell);
            PoseRevision++;
            return true;
        }

        internal bool TryReleaseEscort(string prisonerId, string residentId, out string reason)
        {
            if (!TrySelectEscort(prisonerId, out var captive, out reason)) return false;
            if (residentId == null || captive.Escort.Guard?.Id != residentId)
            { reason = "현재 호송 담당 주민만 해제할 수 있습니다."; return false; }
            captive.Escort.Release(true);
            PoseRevision++;
            return true;
        }

        internal bool TryResumeEscortDispatch(string prisonerId, out string reason)
        {
            if (!TrySelectEscort(prisonerId, out var captive, out reason)) return false;
            if (!captive.Site.IsOperational) { reason = "사용 가능한 감옥으로 목적지를 바꾸세요."; return false; }
            if (!captive.Escort.AwaitingManual) { reason = "이미 호송이 진행 중이거나 자동 배정 중입니다."; return false; }
            captive.Escort.Release(false);
            PoseRevision++;
            return true;
        }

        public void Dispatch(double seconds)
        {
            if (travelling == 0) return;
            foreach (var c in order)
            {
                var escort = c.Escort;
                if (escort == null || escort.AwaitingManual) continue;
                bool downed = isDowned(c.Id);
                escort.SetCarrierNeeded(downed);
                if (escort.Guard != null)
                {
                    if (escort.Guard.Walking > 0 && CanEscort(c, escort.Guard.Id, downed)) continue;
                    escort.Release(false);
                    PoseRevision++;
                }
                escort.RetryAfter -= seconds;
                if (escort.RetryAfter > 1e-8) continue;
                DispatchWaiting(c, escort, downed);
            }
        }

        private bool CanEscort(Captive captive, string resident, bool downed) => captive.Site.IsOperational && available(resident) &&
            (!downed || captive.Workshop.CarryPerformance == null || readRate(resident, captive.Workshop.CarryPerformance, null) > 0);

        private void DispatchWaiting(Captive c, CaptiveEscort escort, bool downed)
        {
            // Workers often share a traversal policy. Check the prison leg once for consecutive candidates.
            TraversalPolicy previous = null;
            bool reachable = false;
            bool CanDeliver(TraversalPolicy policy)
            {
                if (previous != policy)
                {
                    previous = policy;
                    reachable = escort.CanDeliver(policy, c.Cell, navigation);
                }
                return reachable;
            }
            if (!access.TryReserveAvailableEscort(c.Cell, out var guard, id => CanEscort(c, id, downed), CanDeliver))
            { escort.RetryAfter = .5; return; }
            escort.Assign(guard, guard.Cell == c.Cell);
            PoseRevision++;
        }

        public bool TryPrepareAdmission(string id, string prisonId, CellCoord from, BuilderQualifications qualifications,
            string objectiveId, string targetId, double healthRatio, out Action admit, out string reason)
            => TryPrepareAdmission(id, prisonId, from, qualifications, objectiveId, targetId, healthRatio, false, out admit, out reason);
        // The admissions owner has already transferred a restrained campaign prisoner.
        // This entry is retained by world assembly, outside the player-facing Captivity facade.
        public bool TryPrepareCapturedArrival(string id, string prisonId, CellCoord from, BuilderQualifications qualifications,
            string objectiveId, string targetId, out Action admit, out string reason)
            => TryPrepareAdmission(id, prisonId, from, qualifications, objectiveId, targetId, 0, true, out admit, out reason);
        private bool TryPrepareAdmission(string id, string prisonId, CellCoord from, BuilderQualifications qualifications,
            string objectiveId, string targetId, double healthRatio, bool restrained, out Action admit, out string reason)
        {
            admit = null;
            if (string.IsNullOrWhiteSpace(id) || byId.ContainsKey(id) || returning.ContainsKey(id))
            { reason = "이미 수감됐거나 신원을 확인할 수 없습니다."; return false; }
            if (!TryFindVacancy(prisonId, out var site, out reason)) return false;
            if (!restrained && !CanRestrain(site, site.ContainsWorkCell(from), isDowned(id), healthRatio, out reason)) return false;
            if (!TryPlanEscort(id, from, site, out var escort, out reason)) return false;
            var captive = new Captive(id, site, from, qualifications ?? BuilderQualifications.None, objectiveId, targetId)
            { Escort = escort };
            admit = () => Add(captive);
            return true;
        }
        private static bool CanRestrain(IPrisonPlace site, bool inside, bool downed, double readiness, out string reason)
        {
            reason = !inside && !downed && readiness > site.Terms.SurrenderHealth
                ? "항복할 만큼 약해졌거나 쓰러진 적을 생포할 수 있습니다." : null;
            return reason == null;
        }

        private bool TryFindVacancy(string prisonId, out IPrisonPlace site, out string reason)
        {
            if (!access.TryGet(prisonId, out site) || !site.IsOperational)
            { reason = "완공된 감옥을 선택하세요."; return false; }
            if (Occupied(prisonId) >= site.Terms.Places)
            { reason = "빈 수감 자리가 없습니다."; return false; }
            reason = null;
            return true;
        }

        private bool TryPlanEscort(string id, CellCoord from, IPrisonPlace site, out CaptiveEscort escort, out string reason)
        {
            escort = null;
            if (!site.ContainsWorkCell(from))
            {
                bool downed = isDowned(id);
                if (!downed && !(walking(id) > 0))
                { reason = "이 침입자는 감옥까지 걸어갈 수 없습니다."; return false; }
                escort = new CaptiveEscort(site, downed);
                if (!escort.Plan(from, grid, navigation, environmentRevision()))
                { reason = "이 칸에서 감옥으로 가는 길이 막혀 있습니다."; return false; }
            }
            reason = null;
            return true;
        }

        public bool TryRedirectEscort(string id, string prisonId, out string reason)
        {
            if (id == null || !byId.TryGetValue(id, out var captive) || captive.Escort == null)
            { reason = "호송 중인 포로를 선택하세요."; return false; }
            string previous = captive.Site.Id;
            if (previous == prisonId)
            { reason = "이미 이 감옥으로 호송 중입니다."; return false; }
            if (!TryFindVacancy(prisonId, out var site, out reason) ||
                !TryPlanEscort(id, captive.Cell, site, out var escort, out reason)) return false;

            var old = captive.Escort;
            if (escort != null)
            {
                if (old.Guard != null)
                {
                    escort.Assign(old.Guard, old.Together);
                    if (!escort.Plan(captive.Cell, grid, navigation, environmentRevision()))
                    { reason = "담당 주민과 포로가 함께 갈 수 있는 길이 없습니다."; return false; }
                }
                escort.ContinueSharedStep(old);
            }
            string handoff = escort == null && old.Together ? old.Guard.Id : null;
            if (escort == null) { old.Release(false); travelling--; }
            occupancy[prisonId] = Occupied(prisonId) + 1;
            ReleasePlace(previous);
            captive.Redirect(site, escort);
            if (escort == null) RecordArrival(captive, handoff);
            PoseRevision++;
            if (escort != null) recordOutcome(id, "호송 목적지를 변경했다 · " + prisonId, captive.Cell);
            return true;
        }

        private void RecordArrival(Captive captive, string guard)
        {
            recordOutcome(captive.Id, "호송을 마치고 감옥에 수감됐다 · " + captive.Site.Id, captive.Cell);
            if (guard != null) recordOutcome(guard, captive.Id + " 포로를 감옥에 인계했다 · " + captive.Site.Id, captive.Cell);
        }

        private void Add(Captive captive)
        {
            byId.Add(captive.Id, captive);
            order.Add(captive);
            if (captive.Escort != null) travelling++;
            occupancy[captive.Site.Id] = Occupied(captive.Site.Id) + 1;
            OccupancyRevision++;
            PoseRevision++;
        }

        private bool TrySelect(string id, CaptiveAction action, out Captive captive, out string reason)
        {
            captive = null;
            if (id == null || !byId.TryGetValue(id, out captive))
            {
                reason = action == CaptiveAction.Convert ? "수감 중인 인물을 선택하세요." : "이 인물은 수감 중이 아닙니다.";
                return false;
            }
            reason = captive.Refusal(action, receivingCare(id), isConscious(id));
            return reason == null;
        }

        public bool TryPersuade(string id, out string reason)
        {
            if (!TrySelect(id, CaptiveAction.Persuade, out var captive, out reason)) return false;
            if (captive.Trust < captive.Workshop.InterviewsForConsent) captive.Trust++;
            captive.Consents = captive.Trust >= captive.Workshop.InterviewsForConsent;
            captive.InterviewWait = captive.Workshop.InterviewInterval;
            recordOutcome(id, captive.Consents ? "스스로 변이를 받아들이기로 했다." : "회유에 응해 신뢰가 높아졌다.", captive.Cell);
            return true;
        }

        public bool TryIntimidate(string id, out string intelligenceOrReason)
        {
            if (!TrySelect(id, CaptiveAction.Intimidate, out var captive, out intelligenceOrReason)) return false;
            captive.Revealed = true;
            captive.Trust = 0;
            captive.Consents = false;
            captive.InterviewWait = captive.Workshop.InterviewInterval;
            intelligenceOrReason = captive.Intelligence;
            recordOutcome(id, "습격대 정보를 밝혔다 · " + intelligenceOrReason, captive.Cell);
            return true;
        }

        public bool CanInterrogateMission(string id, out string mission, out string reason)
        {
            mission = null;
            if (id != null && byId.TryGetValue(id, out var known) && known.Revealed)
            {
                if (known.Escort != null || receivingCare(id) || !isConscious(id))
                { reason = "포로가 감옥에서 면담 가능한 상태여야 합니다."; return false; }
                mission = known.Intelligence; reason = null; return true;
            }
            if (!TrySelect(id, CaptiveAction.Intimidate, out var captive, out reason)) return false;
            mission = captive.Intelligence; return true;
        }

        public bool CanConvert(string id, out string reason) =>
            TrySelect(id, CaptiveAction.Convert, out _, out reason);

        public void CompleteConversion(string id)
        {
            var captive = byId[id];
            captive.CancelMeal();
            byId.Remove(id);
            order.Remove(captive);
            ReleasePlace(captive.Site.Id);
            PoseRevision++;
        }

        private void ReleasePlace(string prisonId)
        {
            int remaining = occupancy[prisonId] - 1;
            if (remaining == 0) occupancy.Remove(prisonId);
            else occupancy[prisonId] = remaining;
            OccupancyRevision++;
        }

        public void Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            bool poseChanged = false;
            foreach (var captive in order)
            {
                double working = AdvanceCaptive(captive, seconds, ref poseChanged);
                if (working < seconds) advanceNeeds(captive.Id, seconds - working, false);
                if (working > 0) advanceNeeds(captive.Id, working, true);
            }
            if (poseChanged) PoseRevision++;
        }

        private double AdvanceCaptive(Captive captive, double seconds, ref bool poseChanged)
        {
            bool downed = isDowned(captive.Id);
            bool conscious = isConscious(captive.Id);
            bool inCare = receivingCare(captive.Id);
            bool canEat = captive.Site.IsOperational && captive.Escort == null &&
                captive.Site.ContainsWorkCell(captive.Cell) && !downed && conscious && !inCare;
            if (!canEat || captive.Meal?.IsValid == false) captive.CancelMeal();
            if (!captive.Site.IsOperational)
            {
                if (captive.Escort != null && (!captive.Escort.AwaitingManual || captive.Escort.Guard != null))
                {
                    captive.Escort.Release(true); poseChanged = true;
                    recordOutcome(captive.Id, "호송 중단 · 감옥 사용 불가", captive.Cell);
                }
                return 0;
            }
            double remaining = seconds;
            poseChanged |= captive.LastDownedPose != downed;
            captive.LastDownedPose = downed;
            if (captive.Escort != null)
            {
                var escort = captive.Escort;
                escort.SetCarrierNeeded(downed);
                var guard = escort.Guard;
                if (guard == null) return 0;
                if (!escort.Together)
                {
                    var movement = guard.MoveTo(captive.Cell, ref remaining);
                    if (movement != MovementResult.Arrived)
                    {
                        if (movement != MovementResult.Moving) { escort.Release(false); poseChanged = true; }
                        return 0;
                    }
                    escort.Meet();
                    poseChanged = true;
                }
                var before = escort.Position(captive.Cell);
                bool wasBlocked = escort.Blocked;
                double speed = guard.Walking;
                if (!downed) speed = Math.Min(speed, walking(captive.Id));
                else if (captive.Workshop.CarryPerformance != null)
                    speed = Math.Min(speed, readRate(guard.Id, captive.Workshop.CarryPerformance, null));
                bool arrived = escort.Advance(ref captive.Cell, ref remaining, speed,
                    grid, navigation, environmentRevision(), captive.Id, reportCommittedMovement, isDowned, walking);
                poseChanged |= wasBlocked != escort.Blocked;
                poseChanged |= arrived || before != escort.Position(captive.Cell);
                if (!arrived) return 0;
                escort.Release(false);
                captive.Escort = null;
                travelling--;
                RecordArrival(captive, guard.Id);
            }
            if (inCare) return 0;
            captive.InterviewWait = Math.Max(0, captive.InterviewWait - remaining);
            if (downed || isDowned(captive.Id)) return 0;
            bool eatingBefore = captive.Meal != null;
            if (conscious && captive.Site.ContainsWorkCell(captive.Cell)) AdvanceMeal(captive, ref remaining);
            poseChanged |= eatingBefore != (captive.Meal != null);
            if (!(remaining > 0)) return 0;
            double workRate = captive.Workshop.WorkPerformance == null ? 1 :
                readRate(captive.Id, captive.Workshop.WorkPerformance, captive.Workshop.SecondaryWorkSkill);
            int completed = captive.Site.AdvancePrisonWork(remaining * workRate, ref captive.WorkFraction, out double workedSeconds);
            double working = workRate > 0 ? Math.Min(remaining, workedSeconds / workRate) : 0;
            if (completed == 0) return working;
            captive.CompletedWork += completed;
            creditWork(captive.Id, captive.Workshop.WorkPerformance, completed);
            recordOutcome(captive.Id, "감옥 작업 완료 · " + captive.Workshop.Product, captive.Cell);
            return working;
        }

        private void AdvanceMeal(Captive captive, ref double remaining)
        {
            if (captive.Meal == null && remaining > 0 && mealSupply != null)
            {
                if (captive.MealSerial == long.MaxValue) throw new InvalidOperationException("Captive meal serial exhausted: " + captive.Id);
                if (mealSupply.TryReserve(captive.Id, captive.Site.Id, captive.Cell, out var reserved))
                {
                    if (!ValidMeal(reserved))
                    { reserved?.Release(); throw new InvalidOperationException("Invalid captive meal reservation: " + captive.Id); }
                    captive.Meal = reserved;
                    captive.MealSerial++;
                }
            }
            var meal = captive.Meal;
            if (meal == null) return;
            double elapsed = Math.Min(remaining, meal.DurationSeconds - captive.MealElapsed);
            captive.MealElapsed += elapsed;
            remaining -= elapsed;
            if (captive.MealElapsed < meal.DurationSeconds) return;
            var completed = new CaptiveMealCompletion(captive.Id, captive.Site.Id, captive.Cell,
                captive.MealSerial, meal.ItemId, meal.ActivityId);
            bool consumed = meal.TryComplete();
            if (!consumed && !meal.Release()) throw new InvalidOperationException("Cannot release rejected captive serving: " + captive.Id);
            captive.Meal = null;
            captive.MealElapsed = 0;
            if (!consumed) return;
            var handlers = mealHandlers;
            foreach (var handler in handlers)
                try { handler(completed); }
                catch (Exception error) { movementError(error); }
        }

        private static bool ValidMeal(ICaptiveMeal meal) => meal != null &&
            !string.IsNullOrWhiteSpace(meal.ItemId) && !string.IsNullOrWhiteSpace(meal.ActivityId) &&
            double.IsFinite(meal.DurationSeconds) && meal.DurationSeconds > 0;

        public CaptivityCheckpoint Capture()
        {
            foreach (var captive in order) if (captive.Meal?.IsValid == false) captive.CancelMeal();
            var rows = new SavedCaptive[order.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var c = order[i];
                var skills = new string[c.Training.Ids.Count];
                for (int j = 0; j < skills.Length; j++) skills[j] = c.Training.Ids[j];
                rows[i] = new SavedCaptive
                {
                    id = c.Id, prison = c.Site.Id, cell = new SavedCell(c.Cell), skills = skills, objective = c.Objective, target = c.Target,
                    escortResident = c.Escort?.Guard?.Id, escortTogether = c.Escort?.Together ?? false,
                    awaitManualEscort = c.Escort?.AwaitingManual ?? false,
                    trust = c.Trust, consent = c.Consents, inTransit = c.Escort != null, interviewWait = c.InterviewWait,
                    intel = c.Revealed, completedWork = c.CompletedWork, workFraction = c.WorkFraction,
                    mealItem = c.Meal?.ItemId, mealActivity = c.Meal?.ActivityId, mealElapsed = c.MealElapsed, mealSerial = c.MealSerial
                };
            }
            var pending = new SavedReturningCaptive[returning.Count];
            int index = 0;
            foreach (var row in returning.Values)
                pending[index++] = new SavedReturningCaptive { id = row.id, prison = row.prison, fort = row.fort, escort = row.escort };
            return new CaptivityCheckpoint { prisoners = rows, returning = pending };
        }

        public void Restore(CaptivityCheckpoint saved, Predicate<string> validSkill, int version)
        {
            if (saved?.prisoners == null) throw new ArgumentException("Missing prisoner roster.");
            HashSet<string> releasedGuards = null;
            var returnEscorts = new HashSet<string>(StringComparer.Ordinal);
            if (version >= 60 && saved.returning == null) throw new ArgumentException("Missing returning prisoners.");
            foreach (var pending in saved.returning ?? Array.Empty<SavedReturningCaptive>())
            {
                if (pending == null || string.IsNullOrWhiteSpace(pending.id) || string.IsNullOrWhiteSpace(pending.fort) ||
                    string.IsNullOrWhiteSpace(pending.escort) || !returnEscorts.Add(pending.escort) ||
                    !access.TryGet(pending.prison, out var site) || Occupied(pending.prison) >= site.Terms.Places ||
                    !returning.TryAdd(pending.id, new SavedReturningCaptive { id = pending.id, prison = pending.prison, fort = pending.fort, escort = pending.escort }))
                    throw new ArgumentException("Invalid returning prisoner.");
                occupancy[pending.prison] = Occupied(pending.prison) + 1;
                OccupancyRevision++;
            }
            foreach (var row in saved.prisoners)
            {
                if (row == null || row.skills == null || row.trust < 0 || row.completedWork < 0 ||
                    row.mealSerial < 0 || !double.IsFinite(row.mealElapsed) || row.mealElapsed < 0 ||
                    string.IsNullOrEmpty(row.mealItem) != string.IsNullOrEmpty(row.mealActivity) ||
                    string.IsNullOrEmpty(row.mealItem) && row.mealElapsed != 0 ||
                    !string.IsNullOrEmpty(row.mealItem) && (row.inTransit || row.mealSerial == 0 ||
                        string.IsNullOrWhiteSpace(row.mealItem) || string.IsNullOrWhiteSpace(row.mealActivity)) ||
                    row.consent && row.trust == 0 ||
                    !double.IsFinite(row.workFraction) || row.workFraction < 0 || row.workFraction >= 1 ||
                    !double.IsFinite(row.interviewWait) || row.interviewWait < 0 ||
                    string.IsNullOrEmpty(row.objective) != string.IsNullOrEmpty(row.target) || row.intel && string.IsNullOrEmpty(row.objective))
                    throw new ArgumentException("Invalid prisoner record.");
                foreach (string skill in row.skills)
                    if (!validSkill(skill)) throw new ArgumentException("Unknown prisoner qualification: " + skill);
                if (string.IsNullOrWhiteSpace(row.id) || byId.ContainsKey(row.id) || returning.ContainsKey(row.id) ||
                    !access.TryGet(row.prison, out var site) ||
                    Occupied(row.prison) >= site.Terms.Places || !grid.Contains(row.cell.Coordinate) ||
                    row.inTransit == site.ContainsWorkCell(row.cell.Coordinate) ||
                    row.inTransit && (row.trust != 0 || row.intel || row.completedWork != 0 || row.interviewWait != 0 || row.workFraction != 0))
                    throw new ArgumentException("Invalid prison or escort position for " + row.id);
                var captive = new Captive(row.id, site, row.cell.Coordinate, new BuilderQualifications(row.skills),
                    string.IsNullOrEmpty(row.objective) ? null : row.objective, string.IsNullOrEmpty(row.target) ? null : row.target);
                bool hasGuard = !string.IsNullOrEmpty(row.escortResident);
                if ((hasGuard || row.awaitManualEscort) && !row.inTransit || row.escortTogether && !hasGuard ||
                    hasGuard && row.awaitManualEscort)
                    throw new ArgumentException("Invalid escort assignment: " + row.id);
                if (row.inTransit)
                {
                    // The visiting body is restored after the roster. Dispatch binds its current transport mode.
                    captive.Escort = new CaptiveEscort(site, false);
                    if (hasGuard)
                    {
                        CellCoord? joinedAt = row.escortTogether ? captive.Cell : (CellCoord?)null;
                        if (!access.TryRestoreEscort(row.escortResident, joinedAt, version < 50, out var guard))
                            throw new ArgumentException("Invalid escort resident or pickup position: " + row.id);
                        if (guard != null) captive.Escort.Assign(guard, row.escortTogether);
                        else if (!(releasedGuards ??= new HashSet<string>(StringComparer.Ordinal)).Add(row.escortResident))
                            throw new ArgumentException("Duplicate released escort resident: " + row.escortResident);
                    }
                    else if (row.awaitManualEscort) captive.Escort.Release(true);
                }
                RestoreMeal(captive, row);
                Add(captive);
                // Interview thresholds and intervals may have changed with the authored facility definition.
                captive.Trust = Math.Min(row.trust, captive.Workshop.InterviewsForConsent);
                captive.Consents = row.consent;
                captive.InterviewWait = Math.Min(row.interviewWait, captive.Workshop.InterviewInterval);
                captive.WorkFraction = row.workFraction;
                captive.CompletedWork = row.completedWork;
                captive.Revealed = row.intel;
            }
        }

        private void RestoreMeal(Captive captive, SavedCaptive row)
        {
            captive.MealSerial = row.mealSerial;
            if (string.IsNullOrEmpty(row.mealItem)) return;
            if (!captive.Site.IsOperational || mealSupply == null ||
                !mealSupply.TryRestore(captive.Id, captive.Site.Id, captive.Cell, row.mealItem, row.mealActivity, out var meal))
                throw new ArgumentException("Cannot restore captive meal: " + captive.Id);
            if (!ValidMeal(meal) || meal.ItemId != row.mealItem || meal.ActivityId != row.mealActivity ||
                row.mealElapsed >= meal.DurationSeconds)
            { meal?.Release(); throw new ArgumentException("Invalid saved captive meal: " + captive.Id); }
            captive.Meal = meal;
            captive.MealElapsed = row.mealElapsed;
        }
    }
}

namespace DungeonStory.World.Persistence
{
    [Serializable] public sealed class CaptivityCheckpoint { public SavedCaptive[] prisoners; public SavedReturningCaptive[] returning; }
    [Serializable] public sealed class SavedReturningCaptive { public string id, prison, fort, escort; }
    [Serializable] public sealed class SavedCaptive
    {
        public string id, prison, objective, target, escortResident;
        public bool escortTogether, awaitManualEscort;
        public SavedCell cell;
        public string[] skills;
        public int trust;
        public bool intel, consent, inTransit;
        public double interviewWait, workFraction;
        public long completedWork;
        public string mealItem, mealActivity;
        public double mealElapsed;
        public long mealSerial;
    }
}
