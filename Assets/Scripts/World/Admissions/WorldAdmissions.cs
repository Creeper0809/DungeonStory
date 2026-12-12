using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    // Transfers one identity between active roles. Stock, custody rules and character memories
    // are committed by their owners after all three sides have accepted the transfer.
    public sealed class WorldAdmissions
    {
        private enum Stay { Patron, Raider, Prisoner }
        private Func<string, CharacterOriginProfile> originForSpecies;
        public void ConfigureOrigins(Func<string, CharacterOriginProfile> origin)
        {
            if (present.Count != 0 || originForSpecies != null) throw new InvalidOperationException("Configure origins before visits begin.");
            originForSpecies = origin ?? throw new ArgumentNullException(nameof(origin));
        }
        private RaidTravel raidReturns;
        private Func<string,bool> releaseResidentDeparture;
        public void BindResidentCaptiveDeparture(Func<string,bool> release)
        {
            if(releaseResidentDeparture!=null)throw new InvalidOperationException("Resident departure cleanup is already bound.");
            releaseResidentDeparture=release??throw new ArgumentNullException(nameof(release));
        }
        public void ConfigureRaidReturns(RaidTravel travel) => raidReturns=travel;
        internal void RecordRaidJourney(string id,string detail)
        {
            if(!actors.HasIdentity(id))throw new InvalidOperationException("Missing travelling character: "+id);
            residents.RecordExpeditionOutcome(id,detail,null);
        }
        private readonly Dictionary<string, Stay> present = new(StringComparer.Ordinal);
        private readonly ActorPopulation actors;
        private readonly WorkforceSimulation workers;
        private readonly Predicate<string> holdsSeat;
        private readonly Action<string> releaseManualVisitorSeat;
        private readonly PatronVisits patrons;
        private readonly CustodySimulation prison;
        private readonly DungeonKin kin;
        private ShopSimulation shops;
        private DefenseSimulation defense;
        private ResidentSimulation residents;
        private Dictionary<string, SavedBody> savedBodies;
        private int restoreVersion;
        public CellCoord? Entrance { get; private set; }
        private int guestBudget;
        private double nextGuestSeconds;
        private readonly Predicate<CellCoord> accessibleEntrance;
        private readonly Func<string, string, bool> matchesItem;
        private readonly Predicate<string> canEndPossessions;
        private readonly Action<string> endPossessions;
        private int recruitedWorkerCapacity = 4;
        private bool recruitmentCapacityConfigured;
        public int RecruitedWorkerCapacity => recruitedWorkerCapacity;

        public void ConfigureRecruitmentCapacity(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (recruitmentCapacityConfigured || present.Count != 0)
                throw new InvalidOperationException("Configure recruitment capacity once before visits begin.");
            recruitedWorkerCapacity = capacity;
            recruitmentCapacityConfigured = true;
        }

        public bool OpenEntrance(CellCoord entrance, int budget, out string reason)
        {
            if (budget <= 0 || !accessibleEntrance(entrance))
            { reason = "Select a reachable entrance and a positive visitor budget."; return false; }
            if (shops.Shops.IsEvacuating) { reason = "Evacuation is still in effect."; return false; }
            if (!patrons.IsConfigured) { reason = "This world has no patronage rules for visitors."; return false; }
            if (!Entrance.HasValue) nextGuestSeconds = patrons.ArrivalInterval;
            Entrance = entrance;
            guestBudget = budget;
            reason = null;
            return true;
        }
        public void CloseEntrance()
        {
            Entrance = null;
            nextGuestSeconds = 0;
            guestBudget = 0;
        }
        public void AdvanceReception(double seconds)
        {
            if (!Entrance.HasValue || shops.Shops.IsEvacuating || !shops.Shops.CanAdmitNewCustomers) return;
            nextGuestSeconds -= seconds;
            if (nextGuestSeconds > 1e-9) return;
            nextGuestSeconds = patrons.ArrivalInterval;
            // An empty shop, blocked entrance or unavailable service skips this arrival opportunity.
            shops.Shops.TryAdmit(Entrance.Value, guestBudget);
        }
        public IVisitingPatrons PatronVisits { get; }
        public IVisitingRaiders RaiderVisits { get; }

        public WorldAdmissions(ActorPopulation actors, WorkforceSimulation workers, Predicate<string> holdsSeat,
            Action<string> releaseManualVisitorSeat,
            PatronVisits patrons, CustodySimulation prison, DungeonKin kin, Predicate<CellCoord> accessibleEntrance,
            Predicate<string> canEndPossessions, Action<string> endPossessions,
            Func<string, string, bool> matchesItem = null)
        {
            this.accessibleEntrance = accessibleEntrance;
            this.matchesItem = matchesItem;
            this.canEndPossessions = canEndPossessions ?? throw new ArgumentNullException(nameof(canEndPossessions));
            this.endPossessions = endPossessions ?? throw new ArgumentNullException(nameof(endPossessions));
            this.actors = actors; this.workers = workers; this.holdsSeat = holdsSeat;
            this.releaseManualVisitorSeat = releaseManualVisitorSeat;
            this.patrons = patrons; this.prison = prison; this.kin = kin;
            PatronVisits = new PatronRole(this);
            RaiderVisits = new RaiderRole(this);
        }

        // Both simulations need their visit ports at construction. Connect their commands
        // once in the composition root, before any character can enter.
        public void Connect(ShopSimulation shops, DefenseSimulation defense, ResidentSimulation residents)
        { this.shops = shops; this.defense = defense; this.residents = residents; }

        public bool IsRaider(string id) => Is(id, Stay.Raider);
        public bool IsPresent(string id) => id != null && present.ContainsKey(id);
        internal bool TryReceiveJourneyRaider(string id, Func<CellCoord> location)
        {
            if (id == null || present.ContainsKey(id) || !residents.Residents.TryReadAllegiance(id, out var side) ||
                side != CharacterAllegiance.Hostile || !actors.TryReceiveRemoteVisit(id, location)) return false;
            present.Add(id, Stay.Raider); return true;
        }
        internal bool TryReceiveTravelCaptive(string id, CellCoord arrival, string prisonId, BuilderQualifications training,
            string objective, string target, out string reason)
        {
            if (id == null || present.ContainsKey(id) || !accessibleEntrance(arrival) || !TryFindPrisonerCandidate(id, out _))
            { reason = "도착한 포로와 본거지 입구를 확인할 수 없습니다."; return false; }
            if (!prison.TryPrepareCapturedArrival(id, prisonId, arrival, training, objective, target, out var admit, out reason)) return false;
            if (!actors.TryReceiveRemoteVisit(id, () => arrival)) throw new InvalidOperationException("Prepared travelling prisoner disappeared: " + id);
            admit();
            if (!actors.TakeIntoCustody(id, prison.BindLocation(id))) throw new InvalidOperationException("Lost travelling prisoner admission: " + id);
            present.Add(id, Stay.Prisoner);
            Log(id, "평지 교전에서 생포되어 귀환 후 감옥 호송 절차에 인계됐다 · " + prisonId);
            return true;
        }
        private bool Is(string id, Stay role) => id != null && present.TryGetValue(id, out var actual) && actual == role;

        public bool AcceptOffer(string id, out string reason)
        {
            if (!Is(id, Stay.Patron) || !patrons.HasOffer(id))
            { reason = "A visiting monster must offer to join first."; return false; }
            if (!shops.TryPrepareRecruitment(id, out var settle, out reason)) return false;
            if (!patrons.TryRead(id, out var patron)) throw new InvalidOperationException("Missing patron.");
            if (!Enroll(id, null, out var finish, out reason)) return false;
            settle();
            PatronVisits.EndEvacuationCarry(id);
            patrons.Joined(id);
            kin.AdmitPatron(id, patron.OriginId, patron.FavoriteItemId);
            finish();
            return true;
        }

        public bool DeferOffer(string id, out string reason)
        {
            if (!Is(id, Stay.Patron) || !patrons.TryDefer(id))
            { reason = "There is no current offer to defer."; return false; }
            Log(id, "이번 방문의 권속 합류 제안을 보류했다.");
            reason = null;
            return true;
        }

        public bool Capture(string id, string prisonId, out string reason)
        {
            if (!Is(id, Stay.Raider) || !actors.TryFind(id, out var actor))
            { reason = "Select an active invader."; return false; }
            if (!actor.HasCombatBody)
            { reason = "This invader has no shared body physiology for custody."; return false; }
            if (!defense.TryPrepareCapture(id, out var skills, out var objective, out var target,
                out var settle, out reason)) return false;
            if (!prison.TryPrepareAdmission(id, prisonId, actor.Cell, skills, objective, target, actor.CombatReadiness, out var admit, out reason)) return false;
            admit();
            if (!prison.TryRead(id, out var captive) || !actors.TakeIntoCustody(id, prison.BindLocation(id)))
                throw new InvalidOperationException("Lost prepared prison admission.");
            settle();
            present[id] = Stay.Prisoner;
            Log(id, (captive.InTransit ? "포획되어 감옥으로 호송 중 · " : "감옥에 수감됐다 · ") + prisonId);
            return true;
        }

        public bool Convert(string id, out string reason)
        {
            if (!prison.CanConvert(id, out reason)) return false;
            if (!prison.TryRead(id, out var captive) || !kin.KnowsForm(captive.FormId))
            { reason = "The transformation has no registered monster form."; return false; }
            if (!Enroll(id, new BuilderQualifications(captive.HumanSkills), out var finish, out reason)) return false;
            prison.CompleteConversion(id);
            kin.AdmitConverted(id, captive.FormId);
            finish();
            Log(id, "기존 숙련을 간직한 채 변이했다 · " + captive.FormId);
            return true;
        }
        private bool TryFindPrisonerCandidate(string id, out WorldActor actor) =>
            actors.TryFindRemote(id, out actor) && !actor.CapturedAway && actor.HasCombatBody;

        public bool CaptureFortGuard(string id, string fort, string escort, CellCoord cell, string prisonId, out string reason)
        {
            if (!TryFindPrisonerCandidate(id, out var actor) ||
                !actors.TryReadExpeditionWalking(escort, out double walking) || walking <= 0)
            { reason = "이 요새 경비의 신체를 확인할 수 없습니다."; return false; }
            if (!prison.TryReserveReturn(id, prisonId, fort, escort, actor.CombatReadiness, out reason)) return false;
            residents.RecordExpeditionOutcome(escort, id + " 경비를 생포해 귀환을 준비했다.", (fort, cell));
            return true;
        }
        public bool CanCaptureFortGuard(string id, string prisonId, string escort) => TryFindPrisonerCandidate(id, out var actor) &&
            actors.TryReadExpeditionWalking(escort, out double walking) && walking > 0 &&
            prison.CanReserveReturn(id, prisonId, escort, actor.CombatReadiness, out _);
        public bool IsCapturedGuard(string id) => prison.IsAwaitingReturn(id) || prison.TryRead(id, out _);
        public bool ReturnFortGuard(string id, Predicate<string> returningEscort)
        {
            if (!prison.TryReadReturningEscort(id, out var escort)) return true;
            if (returningEscort == null) throw new ArgumentNullException(nameof(returningEscort));
            if (!returningEscort(escort)) return true;
            return actors.TryReceivePrisoner(id, escort, arrival =>
            {
                if (!prison.TryPrepareReturn(id, arrival, out var admit, out _)) return false;
                admit();
                if (!actors.TakeIntoCustody(id, prison.BindLocation(id))) throw new InvalidOperationException("Lost returning prisoner: " + id);
                present.Add(id, Stay.Prisoner);
                Log(id, "원정대와 귀환해 감옥 호송 절차에 인계됐다.");
                return true;
            });
        }
        public void ValidateReturningGuards(Func<string, string, string, bool> accompanying) =>
            prison.ValidateReturning(accompanying);

        private bool Enroll(string id, BuilderQualifications skills, out Action finish, out string reason)
        {
            finish = null;
            if (!actors.TryFind(id, out var actor) || !actors.CanCompleteRecruitment(id))
            { reason = "This character has left."; return false; }
            if (!residents.TryPrepareRecruitment(id, actor.Cell, out var enroll, out reason)) return false;
            if (!workers.TryRecruitVisitor(id, recruitedWorkerCapacity, skills))
            { reason = "The character cannot join the dungeon at this location."; return false; }
            if (!actors.CompleteRecruitment(id)) throw new InvalidOperationException("Lost prepared character.");
            finish = () => { present.Remove(id); enroll(); };
            return true;
        }

        private void Log(string id, string detail)
        {
            if (actors.TryFind(id, out var actor)) residents.RecordAdmissionOutcome(id, detail, actor.Cell);
        }

        public void WriteMembership(WorldMembershipSave data)
        {
            data.receptionOpen = Entrance.HasValue;
            data.entrance = new SavedCell(Entrance.GetValueOrDefault());
            data.guestBudget = guestBudget;
            data.nextGuestSeconds = nextGuestSeconds;
            data.kin = kin.Capture();
            data.captivity = prison.Capture();
            data.patrons = patrons.Capture();
            var away = new List<SavedVisitingBody>();
            actors.CaptureAway((id, body) => away.Add(new SavedVisitingBody { id = id, body = body }));
            data.awayBodies = away.ToArray();
        }

        public void RestoreMembership(WorldMembershipSave data, Predicate<string> registeredSkill)
        {
            restoreVersion = data.version;
            if (data.version < 27) return;
            if (!double.IsFinite(data.nextGuestSeconds) || data.nextGuestSeconds < 0 ||
                (data.receptionOpen ? data.guestBudget <= 0 : data.guestBudget != 0 || data.nextGuestSeconds != 0))
                throw new ArgumentException("Invalid visitor arrival schedule.");
            if (data.receptionOpen)
            {
                Entrance = data.entrance.Coordinate;
                guestBudget = data.guestBudget;
                nextGuestSeconds = Math.Min(data.nextGuestSeconds, patrons.ArrivalInterval);
            }
            patrons.Restore(data.patrons);
            prison.Restore(data.captivity, registeredSkill, data.version);
            kin.Restore(data.kin, workers.ContainsWorker, patrons.IsValidBackground);
            var awayIds = new HashSet<string>(patrons.AwayIds, StringComparer.Ordinal);
            if (data.awayBodies == null || data.awayBodies.Length != awayIds.Count) throw new ArgumentException("Missing absent patrons.");
            foreach (var row in data.awayBodies)
            {
                if (row == null || !awayIds.Remove(row.id) || !actors.RestoreAway(row.id, row.body, data.version) ||
                    !residents.BindSavedVisit(row.id, CharacterAllegiance.Neutral))
                    throw new ArgumentException("Invalid absent patron.");
            }
            foreach (var captive in prison.Prisoners)
            {
                Bind(captive.CharacterId, prison.BindLocation(captive.CharacterId), Stay.Prisoner);
            }
        }

        public void ExpectBodies(SavedVisitingBody[] saved)
        {
            if (saved == null) throw new ArgumentException("Missing visitor body records.");
            savedBodies = new Dictionary<string, SavedBody>(saved.Length, StringComparer.Ordinal);
            foreach (var row in saved)
                if (row == null || string.IsNullOrWhiteSpace(row.id) || !savedBodies.TryAdd(row.id, row.body))
                    throw new ArgumentException("Invalid or duplicate visitor body.");
        }
        public bool FinishRestore()
        {
            patrons.ValidateVisits();
            if (!residents.AllVisitsBound || savedBodies?.Count > 0) return false;
            savedBodies = null;
            restoreVersion = 0;
            return true;
        }

        private string Arrive(int serial, Func<CellCoord> location, Stay role, string species = null)
        {
            bool guest = role == Stay.Patron;
            string stem = (guest ? "customer:" : "invader:") + serial, id = stem;
            for (int n = 1; actors.HasIdentity(id) || holdsSeat(id); n++) id = stem + "-" + n;
            if (guest) id = patrons.ChooseIdentity(id);
            if (!guest || !actors.ReturnFromAway(id, location))
            {
                if (!actors.BeginVisit(id, location, false, originForSpecies?.Invoke(species))) throw new InvalidOperationException("Cannot create visitor " + id);
                residents.RegisterVisitor(id, guest ? CharacterAllegiance.Neutral : CharacterAllegiance.Hostile);
            }
            present.Add(id, role);
            return id;
        }
        private string Bind(string id, Func<CellCoord> location, Stay role, string restoredRestService = null)
        {
            if (savedBodies != null && (!savedBodies.Remove(id, out var body) || !actors.TryRestore(id, location(), body, restoreVersion, out _)))
                throw new ArgumentException("Missing or invalid visitor body: " + id);
            if (workers.ContainsWorker(id) || !actors.BeginVisit(id, location, true) ||
                !residents.BindSavedVisit(id, role == Stay.Patron ? CharacterAllegiance.Neutral : CharacterAllegiance.Hostile))
                throw new ArgumentException("Visitor role mismatch: " + id);
            present.Add(id, role);
            if (restoreVersion < 26) releaseManualVisitorSeat(id);
            else if (holdsSeat(id) && (role != Stay.Patron || string.IsNullOrWhiteSpace(restoredRestService) ||
                !residents.HoldsVisitingRest(id, restoredRestService)))
                throw new ArgumentException("Visitor also holds a manual seat: " + id);
            if (role == Stay.Patron) patrons.ResumeVisit(id, restoreVersion < 27);
            return id;
        }
        public bool TryDepartWithResidentCaptive(string captor,string victim,string captiveTravelDefinition,out string reason)
        {
            if(raidReturns==null || releaseResidentDeparture==null || !Is(captor,Stay.Raider) || !actors.TryFind(captor,out var raider) || !raider.IsVisiting ||
                !workers.Construction.Workforce.CanSendHostileCaptive(captor,victim) || !residents.CanSendCapturedResident(victim))
            {reason="The carrier and its physically carried resident are not ready for departure.";return false;}
            return raidReturns.TryBeginCapturedReturn(captor,victim,captiveTravelDefinition,()=>
            {
                // All owners were validated before the Travel command publishes either new party.
                if(!releaseResidentDeparture(victim))return false;
                if(!residents.SetCapturedResidentAway(victim))throw new InvalidOperationException("Prepared resident routine disappeared.");
                if(!workers.Construction.Workforce.TrySendHostileCaptive(captor,victim))throw new InvalidOperationException("Prepared captive ownership disappeared.");
                if(!actors.TrySendVisitOnJourney(captor))throw new InvalidOperationException("Prepared captor disappeared.");
                present.Remove(captor);return true;
            },out reason);
        }
        private bool TryDepartRaider(string id) {
            if(raidReturns==null||!raidReturns.OwnsCharacter(id)) {Depart(id,Stay.Raider);return true;}
            if(!Is(id,Stay.Raider)||!actors.TryFind(id,out var actor))throw new InvalidOperationException("Missing departing raider.");
            var cell=actor.Cell;
            if(!actors.TrySendVisitOnJourney(id))return false;
            if(!raidReturns.TryBeginReturn(id,out var problem)) {
                if(!actors.TryReceiveRemoteVisit(id,()=>cell))throw new InvalidOperationException("Cannot roll back raid departure: "+problem);
                return false;
            }
            present.Remove(id);Log(id,"전장에서 철수하여 살아 있는 주둔 거점으로 귀환한다.");return true;
        }
        private void Depart(string id, Stay role)
        {
            if (!Is(id, role)) throw new InvalidOperationException("Missing departing visitor: " + id);
            if (role == Stay.Patron && patrons.IsJourneyBooked(id))
            {
                patrons.Depart(id, TryForgetAway, ProtectUnserved);
                if (!actors.TrySendVisitOnJourney(id)) throw new InvalidOperationException("Cannot resume patron journey: " + id);
            }
            else if (role == Stay.Patron && patrons.Depart(id, TryForgetAway, ProtectUnserved))
            {
                if (!actors.SuspendVisit(id)) throw new InvalidOperationException("Cannot retain returning patron: " + id);
            }
            else
            {
                // Retiring a local visitor has the same possession lifetime as a remote journey.
                if (!canEndPossessions(id)) throw new InvalidOperationException("Departing possessions are still reserved: " + id);
                if (!residents.EndVisit(id)) throw new InvalidOperationException("Missing departing profile: " + id);
                endPossessions(id);
                if (!actors.EndVisit(id)) throw new InvalidOperationException("Missing departing character: " + id);
            }
            present.Remove(id);
        }

        private bool ProtectUnserved(string id) =>
            actors.HasPersistentPersonalState(id) || residents.NeedsGuestProfile(id);

        public void CompletePatronJourney(string id)
        {
            if (!patrons.TryRead(id, out var patron) || !patron.IsTravelling || patron.IsVisiting ||
                !actors.TryRetainRemoteVisitor(id)) throw new InvalidOperationException("Cannot retain returning patron: " + id);
            patrons.CompleteJourney(id, TryForgetAway);
        }

        private bool TryForgetAway(string id)
        {
            if (!actors.CanForgetAbsentVisitor(id) || !residents.TryForgetOrdinaryGuest(id)) return false;
            if (!actors.TryForgetAbsentVisitor(id)) throw new InvalidOperationException("Lost prepared absent patron: " + id);
            return true;
        }

        private abstract class VisitRole : IVisitingCharacters
        {
            protected readonly WorldAdmissions owner;
            private readonly Stay stay;
            protected VisitRole(WorldAdmissions owner, Stay stay) { this.owner = owner; this.stay = stay; }
            public string Arrive(int serial, Func<CellCoord> location) => owner.Arrive(serial, location, stay);
            protected string ResumeVisit(int serial, Func<CellCoord> location, string savedId, string restoredRestService = null) =>
                string.IsNullOrEmpty(savedId) ? Arrive(serial, location) : owner.Bind(savedId, location, stay, restoredRestService);
            public void Depart(string id) => owner.Depart(id, stay);
            public bool IsDowned(string id) => owner.actors.TryFind(id, out var actor) && actor.IsDowned;
            public double Walking(string id) => owner.actors.TryFind(id, out var actor) ? actor.Walking :
                throw new InvalidOperationException("Missing visitor: " + id);
            public void AdvanceNeeds(string id, double elapsed, bool working) =>
                owner.residents.AdvanceVisitingNeeds(id, elapsed, working);
            public string SelectAction(IReadOnlyList<string> available) =>
                owner.residents.SelectRoleAction(stay == Stay.Patron ? CharacterRoleKind.Customer : CharacterRoleKind.Invader, available);
            public bool ExecuteRoleAction(IReadOnlyList<CharacterActionOffer> offers) =>
                owner.residents.ExecuteRoleAction(stay == Stay.Patron ? CharacterRoleKind.Customer : CharacterRoleKind.Invader, offers);
            public bool SupportsServing(string item, string activityId = null) => owner.residents.SupportsServing(item, owner.matchesItem, activityId);
            public bool TrySelectServing(string id, string item, bool urgent, out string activityId)
            {
                activityId = null;
                return owner.actors.TryFind(id, out var actor) && !actor.IsDowned && (actor.Autonomy & ResidentAutonomy.Eat) != 0 &&
                    owner.residents.TrySelectServing(id, item, owner.matchesItem, urgent, out activityId);
            }
            public bool ConsumeSelectedServing(string id, string item, string activityId) =>
                owner.actors.TryFind(id, out var actor) && !actor.IsDowned && (actor.Autonomy & ResidentAutonomy.Eat) != 0 &&
                owner.residents.ConsumeSelectedServing(id, item, activityId, owner.matchesItem);
        }
        private sealed class PatronRole : VisitRole, IVisitingPatrons, IVisitingIntake
        {
            internal PatronRole(WorldAdmissions owner) : base(owner, Stay.Patron) { }
            public bool TryBeginIntake(string id, Func<CellCoord, long?> routeCost, out IVisitingIntakeSession session)
            {
                session = null;
                return owner.present.ContainsKey(id) && owner.actors.TryFind(id, out var actor) && !actor.IsDowned &&
                    (actor.Autonomy & (ResidentAutonomy.Move | ResidentAutonomy.Eat)) == (ResidentAutonomy.Move | ResidentAutonomy.Eat) &&
                    owner.residents.TryBeginVisitingIntake(id, routeCost, out session);
            }
            public bool ReceiveTraveller(string id, Func<CellCoord> currentCell)
            {
                if (!owner.patrons.TryRead(id, out var patron) || !patron.IsTravelling || patron.IsVisiting ||
                    !owner.actors.TryFindRemote(id, out _) || owner.present.ContainsKey(id)) return false;
                if (!owner.actors.TryReceiveRemoteVisit(id, currentCell)) return false;
                if (!owner.patrons.BeginJourneyVisit(id)) throw new InvalidOperationException("Lost patron journey booking: " + id);
                owner.present.Add(id, Stay.Patron);
                return true;
            }
            public string Resume(int serial, Func<CellCoord> currentCell, string savedId, string restoredRestService = null) =>
                ResumeVisit(serial, currentCell, savedId, restoredRestService);
            public bool TryOfferRest(string id, Func<ServiceLocation,long?> routeCost, out string activity, out ServiceLocation place)
            {
                activity = null; place = default;
                return owner.actors.TryFind(id, out var actor) && !actor.IsDowned &&
                    (actor.Autonomy & (ResidentAutonomy.Move | ResidentAutonomy.Sleep)) == (ResidentAutonomy.Move | ResidentAutonomy.Sleep) &&
                    owner.residents.TryOfferVisitingRest(id, routeCost, out activity, out place);
            }
            public bool TryBookRest(string id, string activity, ServiceLocation place, out string supply)
            {
                supply = null;
                return !string.IsNullOrWhiteSpace(id) && owner.actors.TryFind(id, out var actor) && !actor.IsDowned &&
                    (actor.Autonomy & (ResidentAutonomy.Move | ResidentAutonomy.Sleep)) == (ResidentAutonomy.Move | ResidentAutonomy.Sleep) &&
                    owner.residents.TryBookVisitingRest(id, activity, place, out supply);
            }
            public bool TryReadRestLocation(string service, out ServiceLocation place) => owner.residents.TryReadVisitingRestLocation(service, out place);
            public bool IsRestPlaceSafe(string service) => owner.residents.IsRestPlaceSafe(service);
            public bool HoldsRest(string id, string service) => owner.residents.HoldsVisitingRest(id, service);
            public bool RestoreRest(string id, string activity, string service, string supply, bool arrived) =>
                owner.residents.RestoreVisitingRest(id, activity, service, supply, arrived);
            public bool ConsumeRestSupply(string id, string service) => owner.residents.ConsumeRestSupply(id, service);
            public bool EndRest(string id, string service) => owner.residents.EndVisitingRest(id, service);
            public bool AdvanceRest(string id, string activity, double seconds, ref double elapsed, out bool completed)
            {
                completed = false;
                return owner.actors.TryFind(id, out var actor) && !actor.IsDowned &&
                    (actor.Autonomy & ResidentAutonomy.Sleep) != 0 &&
                    owner.residents.AdvanceVisitingRest(id, activity, seconds, ref elapsed, out completed);
            }
            private readonly Dictionary<string, ResidentRescueCarry> evacuationCarries = new(StringComparer.Ordinal);

            public MovementResult EvacuateInjured(string id, CellCoord exit, double seconds, out CellCoord position)
            {
                if (!owner.actors.TryFind(id, out var patron)) throw new InvalidOperationException("Missing patron: " + id);
                position = patron.Cell;
                if (!evacuationCarries.TryGetValue(id, out var carry))
                {
                    if (!owner.workers.TryReserveVisitorRescue(id, exit, owner.residents.CanTakeEscort, out carry))
                        return MovementResult.Unreachable;
                    evacuationCarries.Add(id, carry);
                }
                var result = carry.Advance(exit, ref seconds);
                if (carry.Carrying) position = carry.CarrierCell;
                if (result == MovementResult.Arrived)
                    owner.residents.RecordHealthOutcome(id, "구조자가 던전 입구까지 옮겼다", position);
                if (result != MovementResult.Moving) EndEvacuationCarry(id);
                return result;
            }

            public void EndEvacuationCarry(string id)
            {
                if (evacuationCarries.Remove(id, out var carry)) carry.Release();
            }

            public void Served(string id, string staffId, IReadOnlyList<string> items)
            {
                bool offer = owner.patrons.Served(id, items, out bool first);
                if (first) owner.residents.CreditHospitality(id, staffId);
                if (offer) owner.Log(id, "접대에 만족해 던전 권속으로 합류하고 싶다고 했다.");
            }
        }
        private sealed class RaiderRole : VisitRole, IVisitingRaiders, IRaidDeparture
        {
            internal RaiderRole(WorldAdmissions owner) : base(owner, Stay.Raider) { }
            public bool TryDepart(string id) => owner.TryDepartRaider(id);
            public string ArriveArmed(int serial, Func<CellCoord> location, IReadOnlyList<string> equippedItems, string species = null)
            {
                string id = owner.Arrive(serial, location, Stay.Raider, species);
                if (equippedItems.Count > 0 && !owner.actors.ReceiveEquipment(id, equippedItems))
                    throw new InvalidOperationException("Initial raid equipment was rejected for " + id + "; check registered equipment, existing possessions and actual bag mass capacity.");
                return id;
            }
            public double WorkRate(string id, string taskId) => owner.residents.WorkRate(id, taskId);
            public double Readiness(string id) => owner.actors.TryFind(id, out var actor) ? actor.CombatReadiness :
                throw new InvalidOperationException("Missing visitor: " + id);
            public bool ReceiveHit(string id, uint seed, double damageFraction)
            {
                bool standing = !IsDowned(id);
                if (!owner.actors.TryApplyCombatHit(id, seed, damageFraction, out var hit)) return false;
                if (standing && IsDowned(id)) owner.Log(id, "공격을 받고 쓰러졌다 · " + hit.Label);
                return true;
            }
            public string Resume(int serial, Func<CellCoord> currentCell, string savedId, double healthRatio)
            {
                string id = ResumeVisit(serial, currentCell, savedId);
                if (owner.restoreVersion < 29 && healthRatio < 1 &&
                    !owner.actors.ApplyLegacyCombatWounds(id, healthRatio))
                    throw new ArgumentException("Cannot restore legacy invader injuries: " + id);
                return id;
            }
            public void RecordPlunder(string id, string warehouse, CellCoord cell, int units) =>
                owner.residents.RecordVisitingPlunder(id, warehouse, cell, units);
        }
    }
}

