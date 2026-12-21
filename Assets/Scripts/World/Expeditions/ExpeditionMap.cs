using DungeonStory.World.Combat;
using DungeonStory.World.Tactics;
using DungeonStory.World.WorldMap;
using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Expeditions
{
    public sealed partial class ExpeditionMap
    {
        private readonly IExpeditionRoster roster;
        private readonly IExpeditionGuards guardActors;
        private readonly Action<StockInventory, Func<double>, SavedStockLot[]> bindStorage;
        private readonly Dictionary<string, FortGarrison> garrisons = new(StringComparer.Ordinal);
        private readonly Func<bool> acceptsCommands;
        private readonly List<SiegeMember> troops = new();
        private readonly List<ExpeditionMemberView> views = new();
        private readonly HashSet<string> captured = new(StringComparer.Ordinal);
        private Dictionary<string, FortBattlefield> sites = new(StringComparer.Ordinal);
        private FortDefinition active;
        public ExpeditionDestination? Destination { get; private set; }
        private FortBattlefield field;
        private FortGarrison garrison;
        private Func<CellCoord, bool> patrolSight;

        public IReadOnlyList<FortDefinition> Forts { get; private set; } = Array.Empty<FortDefinition>();
        public IReadOnlyList<ExpeditionMemberView> Members { get; }
        public IReadOnlyList<ExpeditionGuardView> Guards => garrison?.Views ?? Array.Empty<ExpeditionGuardView>();
        // Only existing local maps contribute positions; remote actor placeholders are not map cells.
        public void CollectCharacterLocations(List<ExpeditionCharacterLocation> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            foreach (var pair in garrisons)
                foreach (var guard in pair.Value.Views)
                    if (!guard.Away && !guard.Recruited && !guard.Captured)
                        destination.Add(new ExpeditionCharacterLocation(guard.Id, pair.Key, guard.Cell));
            if (Phase == ExpeditionPhase.Siege)
                foreach (var member in views)
                    if (member.EntryId != null)
                        destination.Add(new ExpeditionCharacterLocation(member.Id, FortId, member.Cell));
        }
        public bool HasLineOfContact(string site, CellCoord from, CellCoord to) =>
            site != null && sites.TryGetValue(site, out var battlefield) && battlefield.Grid.HasLineOfSight(from, to);
        public int RationsRemaining => garrison?.Rations ?? 0;
        private ExpeditionPhase phase;
        public ExpeditionPhase Phase
        {
            get => phase == ExpeditionPhase.Outbound && Region != null && ReadJourney(out var journey) && journey.Destination == Region.Home
                ? ExpeditionPhase.Returning : phase;
            private set => phase = value;
        }
        public ExpeditionMode Mode { get; private set; }
        public string FortId => active?.Id;
        internal bool TryPull(string site, string actor, CellCoord toward)
        {
            if (Phase != ExpeditionPhase.Siege || active?.Id != site) return false;
            foreach (var member in troops) if (member.Id == actor) {
                var next = new CellCoord(member.Cell.X + Math.Sign(toward.X - member.Cell.X), member.Cell.Y);
                if (!field.Terrain.CanStep(member.Cell, next)) return false;
                member.Cell = next; return true;
            }
            return garrison.TryPull(actor, toward);
        }
        public event Action<HexCoord> TravelCellReached;
        public event Action<string, string, HexCoord> ReconnaissanceCompleted;
        public Grid BattlefieldGrid => Phase == ExpeditionPhase.Siege ? field.Grid : null;
        private readonly TravelSimulation travel;
        private readonly bool ownsTravel;
        private string travelParty;
        public string ReturnTransferSite
        {
            get
            {
                if (Region == null || Phase != ExpeditionPhase.Returning || !ReadJourney(out var route) || route.Destination == Region.Home) return null;
                foreach (var id in captured) if (Region.TryGetSite(id, out var site) && site.Cell == route.Destination) return id;
                return null;
            }
        }
        public bool AwaitingTransfer => ReturnTransferSite != null && ReadJourney(out var waiting) && waiting.Arrived && !waiting.Held;
        public string TravelPartyId => travelParty;
        private readonly HashSet<string> capturedParties = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> capturedPartyForts = new(StringComparer.Ordinal);
        private readonly Predicate<string> currentEscort;
        private bool IsCurrentMember(string id) { foreach (var member in troops) if (member.Id == id) return true; return false; }
        internal bool OwnsParty(string id) => id != null && (travelParty == id || capturedParties.Contains(id) || OwnsSupplyParty(id));
        internal bool HasRecordedGarrison(string site) => site != null && garrisons.ContainsKey(site);
        private TravelHold fieldTravelHold;
        // The catalog supplies the player expedition party; a map without expedition sites has none.
        private TravelPartyDefinition expeditionTravel;
        private TravelPartyDefinition[] ExpeditionParties => expeditionTravel == null ? Array.Empty<TravelPartyDefinition>() : new[] { expeditionTravel };
        public HexWorld Region { get; private set; }
        public bool HasHexTravel => travelParty != null && (Phase == ExpeditionPhase.Outbound || Phase == ExpeditionPhase.Returning || Phase == ExpeditionPhase.Waiting);
        public HexCoord TravelCell => ReadJourney(out var view) ? view.Cell : Region?.Home ?? default;
        public HexCoord NextTravelCell => ReadJourney(out var view) ? view.Next : TravelCell;
        public double TravelFraction => ReadJourney(out var view) ? view.Fraction : 0;
        public IReadOnlyList<HexCoord> TravelPath => ReadJourney(out var view) ? view.Path : Array.Empty<HexCoord>();
        public double TravelRemaining => ReadJourney(out var view) ? view.Remaining : 0;
        private bool ReadJourney(out TravelPartyView view) => travel.Parties.TryRead(travelParty, out view);
        public double GateProgress => field == null ? 0 : active.Layout.Gates.Count == 1 ? field.Progress(active.Layout.Gates[0])
            : throw new InvalidOperationException("A single-gate query requires exactly one fortress gate.");
        public double ReadGateProgress(FortGate gate) =>
            field != null && gate != null && active.Layout.TryGetGate(gate.Id, out var current) && current == gate
                ? field.Progress(gate) : 0;
        private bool OpenFor(FortEntrance entry) => active.Layout.TryGetGateFor(entry, out var gate) && field.IsOpen(gate);
        public bool GateOpen => GateProgress >= 1;
        public double ObjectiveProgress { get; private set; }
        public bool IsWithdrawing { get; private set; }
        public bool PatrolActive => garrison != null && garrison.PatrolActive;
        public CellCoord PatrolCell => garrison?.PatrolCell ?? default;
        public int PatrolFacing => garrison?.Facing ?? 0;
        public int PatrolSight => garrison?.PatrolSight ?? 0;
        public bool AlarmRaised => garrison != null && garrison.Alarm;
        public string LastFortId { get; private set; }
        public int LastPartySize { get; private set; }
        public int LastWounded { get; private set; }
        public bool LastCaptured { get; private set; }

        internal ExpeditionMap(IExpeditionRoster roster, Func<bool> acceptsCommands, IExpeditionGuards guards, TravelSimulation sharedTravel,
            Action<StockInventory, Func<double>, SavedStockLot[]> bindStorage, IFortRecruitmentEquipment trainingEquipment)
        {
            this.roster = roster ?? throw new ArgumentNullException(nameof(roster));
            guardActors = guards ?? throw new ArgumentNullException(nameof(guards));
            this.bindStorage = bindStorage; this.trainingEquipment = trainingEquipment;
            this.acceptsCommands = acceptsCommands ?? throw new ArgumentNullException(nameof(acceptsCommands));
            currentEscort = IsCurrentMember;
            ownsTravel = sharedTravel == null;
            travel = sharedTravel ?? new TravelSimulation(roster.Walking, IsTransferPoint);
            travel.Parties.CellReached += arrival => { if (arrival.PartyId == travelParty && troops.Count > 0 && arrival.CharacterId == troops[0].Id) TravelCellReached?.Invoke(arrival.Cell); };
            Members = views.AsReadOnly();
        }

        internal void Configure(IReadOnlyList<FortDefinition> forts, HexWorld region, TravelPartyDefinition travelDefinition)
        {
            if (Phase != ExpeditionPhase.Home || captured.Count != 0 || garrisons.Count > 0 || OpenedSites().Length > 0)
                throw new InvalidOperationException("Campaign already started.");
            if (travelDefinition == null ? forts.Count > 0 || region != null : !travelDefinition.PlayerControlled)
                throw new ArgumentException("Expedition sites require a player-controlled expedition party.");
            var copy = new FortDefinition[forts.Count];
            var locations = new Dictionary<string, FortBattlefield>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            {
                var fort = forts[i];
                if (fort != null)
                {
                    bool staffed = fort.GarrisonUnits.Count > 0 || fort.Recruitments.Count > 0;
                    foreach (var entry in fort.Entrances) staffed |= entry.GuardStrength > 0;
                    if (staffed && (ownsTravel || !travel.Parties.HasFaction(fort.OwnerFaction)))
                        throw new ArgumentException("A staffed fortress requires shared travel with its registered owner faction: " + fort.Id);
                }
                if (fort == null || !locations.TryAdd(fort.Id, new FortBattlefield(fort.Layout))) throw new ArgumentException("Missing or duplicate fortress.");
                copy[i] = fort;
            }
            if (region != null)
            {
                foreach (var site in region.Sites) if (site.IsAttackTarget && !locations.ContainsKey(site.Id)) throw new ArgumentException("Missing fortress definition: " + site.Id);
                foreach (var fort in copy)
                    if (!region.TryGetSite(fort.Id, out var site) || site.OwnerFactionId != fort.OwnerFaction)
                        throw new ArgumentException("Fortress identity/owner must match its regional site: " + fort.Id);
            }
            Region = region;
            expeditionTravel = travelDefinition;
            if (ownsTravel) travel.Configure(region, ExpeditionParties);
            sites = locations;
            farmingSites.Clear();
            Forts = Array.AsReadOnly(copy);
        }

        public bool IsCaptured(string fortId) => captured.Contains(fortId);
        public bool IsTransferUnlocked(string fortId) => Region != null && captured.Contains(fortId ?? "") && Region.TryGetSite(fortId, out _);
        public bool IsTransferPoint(HexCoord cell)
        {
            if (Region == null) return false;
            if (cell == Region.Home) return true;
            foreach (var id in captured) if (Region.TryGetSite(id, out var site) && site.Cell == cell) return true;
            return false;
        }
        public bool CanPlanDeparture(string fortId, ExpeditionMode mode, string transferSite, out string reason)
        {
            if (string.IsNullOrWhiteSpace(fortId)) return Reject("원정 목적지를 선택하세요.", out reason);
            return CanPlanDeparture(ExpeditionDestination.ForFort(fortId), mode, transferSite, out reason);
        }
        public bool CanPlanDeparture(ExpeditionDestination destination, ExpeditionMode mode, string transferSite, out string reason)
        {
            if (Region == null || expeditionTravel == null)
                return Reject("월드맵이 있는 시뮬레이션에서 원정을 시작할 수 있습니다.", out reason);
            if (!acceptsCommands() || Phase != ExpeditionPhase.Home || !Enum.IsDefined(typeof(ExpeditionMode), mode) ||
                (destination.IsCell ? mode != ExpeditionMode.Travel || Region == null : mode == ExpeditionMode.Travel || FindFort(destination.FortId) == null) ||
                mode == ExpeditionMode.Reconnaissance && Region == null)
                return Reject("현재 이 목적지로 출발할 수 없습니다.", out reason);
            if (!destination.IsCell && (!Region.TryGetSite(destination.FortId, out var site) || !site.IsAttackTarget))
                return Reject("공략할 수 있는 거점이 아닙니다.", out reason);
            if (destination.IsCell && (destination.Cell == Region.Home || !Region.TryFindPath(Region.Home, destination.Cell, out _)))
                return Reject("이 목적지까지 이동할 수 없습니다.", out reason);
            if (transferSite != null && !IsTransferUnlocked(transferSite))
                return Reject("공략을 완료한 전이 지점을 선택하세요.", out reason);
            if (!destination.IsCell && IsCaptured(destination.FortId) && transferSite != destination.FortId && mode != ExpeditionMode.Reconnaissance)
                return Reject("공략한 거점은 해당 전이 지점으로 방문할 수 있습니다.", out reason);
            reason = null; return true;
        }
        public bool IsGateOpen(string fortId)
        {
            return TryReadGateSummary(fortId, out var summary) && summary.AnyOpen;
        }
        public bool TryReadGateSummary(string fortId, out FortGateSummary summary)
        {
            summary = default;
            var fort = FindFort(fortId);
            if (fort == null) return false;
            int open = 0;
            foreach (var gate in fort.Layout.Gates) if (sites[fortId].IsOpen(gate)) open++;
            summary = new FortGateSummary(fort.Layout.Gates.Count, open);
            return true;
        }
        private string[] OpenedSites()
        {
            var ids = new List<string>();
            foreach (var fort in Forts) if (fort.Layout.UsesLegacyGate && sites[fort.Id].GateOpen) ids.Add(fort.Id);
            return ids.ToArray();
        }
        public double GuardRemaining(string entranceId) => garrison?.GuardRemaining(entranceId) ?? 0;
        public bool CanPatrolSee(CellCoord cell) => garrison != null && garrison.CanSee(cell);
        public bool CanDepart(string resident) => Region != null && expeditionTravel != null && Phase == ExpeditionPhase.Home && acceptsCommands() &&
            !string.IsNullOrWhiteSpace(resident) && roster.CanLeave(resident);

        private FortDefinition FindFort(string id)
        {
            foreach (var fort in Forts) if (fort.Id == id) return fort;
            return null;
        }
        private FortEntrance FindEntry(string id)
        {
            foreach (var e in active.Entrances) if (e.Id == id) return e;
            return null;
        }
        private static bool Reject(string message, out string reason) { reason = message; return false; }
        private void RefreshViews()
        {
            views.Clear();
            foreach (var m in troops) views.Add(new ExpeditionMemberView(m));
        }
        private FortGarrison LoadGarrison(FortDefinition fort, bool expectExisting, SavedFortGarrison saved = null)
        {
            var value = new FortGarrison(fort, sites[fort.Id], guardActors, expectExisting, bindStorage, saved, trainingEquipment, !restoredCampaign || saved?.hasRecruitment == true || saved?.hasEconomy == true);
            var unique=new HashSet<string>(StringComparer.Ordinal);
            foreach(var previous in garrisons.Values)previous.CopyIdentities(unique);
            value.CopyIdentities(unique);
            garrisons.Add(fort.Id, value);
            return value;
        }
        private void Begin(FortDefinition fort, bool expectExisting = false, SavedFortGarrison saved = null)
        {
            active = fort;
            
            field = sites[fort.Id];
            if (!garrisons.TryGetValue(fort.Id, out garrison)) garrison = LoadGarrison(fort, expectExisting, saved);
            patrolSight = garrison.CanSee;
        }

        public bool HasGuard(string actorId)
        {
            foreach (var site in garrisons.Values)
                if (site.ContainsGuard(actorId)) return true;
            return false;
        }
        public bool HasGuard(string fortId, string actorId)
        {
            if (fortId == null || !garrisons.TryGetValue(fortId, out var site)) return false;
            return site.ContainsGuard(actorId);
        }
        private string CaptureEscort(string actorId, string prisonId) =>
            acceptsCommands() && Phase == ExpeditionPhase.Siege && Mode == ExpeditionMode.Direct && !IsWithdrawing
                ? garrison.CaptureEscort(actorId, prisonId, troops) : null;
        public bool CanCaptureGuard(string actorId, string prisonId) => CaptureEscort(actorId, prisonId) != null;
        public bool TryCaptureGuard(string actorId, string prisonId, out string reason)
        {
            var escort = CaptureEscort(actorId, prisonId);
            if (escort == null) return Reject("감옥의 빈자리를 확인하고 대원을 항복한 경비 곁으로 보내세요.", out reason);
            return garrison.TryCapture(actorId, escort, prisonId, out reason);
        }
        public bool IsAccompanying(string fortId, string escort)
        {
            if (Phase != ExpeditionPhase.Home && FortId == fortId && IsCurrentMember(escort)) return true;
            foreach (var row in capturedPartyForts)
                if (row.Value == fortId && travel.Parties.TryRead(row.Key, out var party) && Contains(party.Members, escort)) return true;
            return false;
        }
        public string ReturnProblem { get; private set; }

        public bool TryDepart(string fortId, IReadOnlyList<string> residents, out string reason) =>
            TryDepart(fortId, residents, ExpeditionMode.Direct, out reason);

        public bool TryDepart(string fortId, IReadOnlyList<string> residents, ExpeditionMode mode, out string reason, string transferSite = null)
        {
            if (!CanPlanDeparture(fortId, mode, transferSite, out reason)) return false;
            return TryDepart(ExpeditionDestination.ForFort(fortId), residents, mode, out reason, transferSite);
        }
        public bool TryDepart(ExpeditionDestination destination, IReadOnlyList<string> residents, ExpeditionMode mode, out string reason, string transferSite = null)
        {
            if (!CanPlanDeparture(destination, mode, transferSite, out reason)) return false;
            var fort = destination.IsCell ? null : FindFort(destination.FortId);
            if (residents == null || residents.Count == 0) return Reject("출발할 주민을 선택하세요.", out reason);
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in residents)
                if (!CanDepart(id) || !unique.Add(id)) return Reject("출발할 수 없는 주민입니다. " + id, out reason);
            foreach (string id in residents)
            {
                if (!roster.TryLeave(id))
                {
                    foreach (var m in troops) roster.Return(m.Id);
                    troops.Clear();
                    return Reject("주민이 다른 일을 맡았습니다. " + id, out reason);
                }
                troops.Add(new SiegeMember(id, roster));
            }
            if (Region != null)
            {
                HexCoord target;
                if (destination.IsCell) target = destination.Cell;
                else { Region.TryGetSite(destination.FortId, out var site); target = site.Cell; }
                if (!travel.Parties.TryStart(expeditionTravel.Id, residents, Region.Home, target, out travelParty, out reason))
                {
                    foreach (var member in troops) roster.Return(member.Id);
                    troops.Clear(); return Reject("목적지까지 여행을 시작할 수 없습니다.", out reason);
                }
            }
            if (transferSite != null)
            {
                Region.TryGetSite(transferSite, out var portal);
                if (!travel.Parties.TryTransfer(travelParty, portal.Cell, out reason))
                {
                    if (!travel.Parties.TryRedirect(travelParty, Region.Home, out _) || !travel.Parties.TryFinish(travelParty, out _))
                        throw new InvalidOperationException("Cannot roll back rejected departure transfer.");
                    travelParty = null; foreach (var member in troops) roster.Return(member.Id);
                    troops.Clear(); return false;
                }
            }
            if (fort != null) Begin(fort);
            Destination = destination;
            Mode = mode; Phase = ExpeditionPhase.Outbound;
            if (fort != null && IsCaptured(fort.Id)) { ObjectiveProgress = 1; Phase = ExpeditionPhase.Returning; }
            if (transferSite != null) foreach (var member in troops) roster.Record(member.Id, FindFort(transferSite).Label + "의 전이 지점을 이용했다.", null);
            foreach (var m in troops) roster.Record(m.Id, fort != null ? fort.Label + " 원정에 출발했다." : destination.Cell + " 칸으로 출발했다.", null);
            RefreshViews();
            reason = null; return true;
        }

        public bool CanContinueTravel(HexCoord destination, out string reason)
        {
            if (!acceptsCommands() || Mode != ExpeditionMode.Travel ||
                Phase != ExpeditionPhase.Outbound && Phase != ExpeditionPhase.Waiting || !ReadJourney(out var journey) ||
                journey.Held || journey.IsCaptive || journey.Resting || journey.Following != null)
                return Reject("현재는 이 부대의 이동 목적지를 바꿀 수 없습니다.", out reason);
            if (journey.Arrived && journey.Cell == destination) return Reject("이미 이 칸에 도착했습니다.", out reason);
            if (!Region.TryFindPath(journey.Cell, destination, out _)) return Reject("이 목적지까지 이동할 수 없습니다.", out reason);
            reason = null; return true;
        }
        public bool TryContinueTravel(HexCoord destination, out string reason)
        {
            if (!CanContinueTravel(destination, out reason) || !travel.Parties.TryRedirect(travelParty, destination, out reason)) return false;
            if (destination == Region.Home) Phase = ExpeditionPhase.Returning;
            else { Destination = ExpeditionDestination.ForCell(destination); Phase = ExpeditionPhase.Outbound; }
            foreach (var m in troops) roster.Record(m.Id, destination + " 칸으로 이동 명령을 받았다.", null);
            return true;
        }
        public bool CanEnterFort(string fortId, ExpeditionMode mode, out string reason)
        {
            if (!acceptsCommands() || Mode != ExpeditionMode.Travel || Phase != ExpeditionPhase.Waiting ||
                mode != ExpeditionMode.Direct && mode != ExpeditionMode.Automatic || FindFort(fortId) == null || IsCaptured(fortId) ||
                !ReadJourney(out var journey) || !journey.Arrived || journey.Held || journey.IsCaptive || journey.Resting ||
                !Region.TryGetSite(fortId, out var site) || site.Cell != journey.Cell)
                return Reject("도착한 칸의 요새를 선택해야 작전을 시작할 수 있습니다.", out reason);
            reason = null; return true;
        }
        public bool TryEnterFort(string fortId, ExpeditionMode mode, out string reason)
        {
            if (!CanEnterFort(fortId, mode, out reason)) return false;
            if (!travel.Parties.TryHoldParty(travelParty, "expedition:" + travelParty, out fieldTravelHold, out reason)) return false;
            Begin(FindFort(fortId)); Destination = ExpeditionDestination.ForFort(fortId); Mode = mode; Phase = ExpeditionPhase.Siege;
            if (mode == ExpeditionMode.Automatic) DeployMainForce();
            foreach (var member in troops) roster.Record(member.Id, active.Label + " 도착 후 요새 작전을 시작했다.", null);
            RefreshViews(); return true;
        }

        public bool TryDeploy(string entranceId, IReadOnlyList<string> residents, out string reason) =>
            TryDeploy(entranceId, residents, ExpeditionOrder.Assault, out reason);

        public bool TryDeploy(string entranceId, IReadOnlyList<string> residents, ExpeditionOrder order, out string reason)
        {
            if (!acceptsCommands() || Phase != ExpeditionPhase.Siege || Mode != ExpeditionMode.Direct || IsWithdrawing)
                return Reject("현재 직접 지시를 내릴 수 없습니다.", out reason);
            var entry = FindEntry(entranceId);
            if (entry == null || (entry.RequiresGate && !OpenFor(entry)) || !Enum.IsDefined(typeof(ExpeditionOrder), order) ||
                order == ExpeditionOrder.TakeFromContainer ||
                (order == ExpeditionOrder.OpenGateQuietly && (!entry.TargetsGate || OpenFor(entry))))
                return Reject("이 진입로에서 수행할 수 없는 임무입니다.", out reason);
            var destination = order == ExpeditionOrder.Hold ? entry.Cell : entry.TargetsGate && !OpenFor(entry) ? active.Layout.GateFor(entry).Lever : active.Layout.Objective;
            if (field.Route(entry.Cell, destination) == null) return Reject("현재 이 진입로에서 임무 지점으로 갈 수 없습니다.", out reason);
            if (residents == null || residents.Count == 0) return Reject("투입할 예비대를 선택하세요.", out reason);
            var chosen = new HashSet<SiegeMember>();
            foreach (string id in residents)
            {
                var m = troops.Find(unit => unit.Id == id);
                if (m == null || m.Down || m.Entry != null || !chosen.Add(m))
                    return Reject("투입 가능한 예비대원이 아닙니다. " + id, out reason);
            }
            foreach (var m in chosen) m.Deploy(entry, active.Layout.EntranceCell(entry.Id), order);
            RefreshViews(); reason = null; return true;
        }

        private void DeployMainForce()
        {
            FortEntrance best = null;
            int bestRank = int.MaxValue, bestDistance = int.MaxValue;
            foreach (var entry in active.Entrances)
            {
                if (entry.RequiresGate && !OpenFor(entry)) continue;
                var goal = entry.TargetsGate && !OpenFor(entry) ? active.Layout.GateFor(entry).Lever : active.Layout.Objective;
                var path = field.Route(active.Layout.EntranceCell(entry.Id), goal);
                if (path == null) continue;
                // Use a secured breach first. Otherwise a lever assault can open a route for the entire force.
                int rank = OpenFor(entry) && entry.RequiresGate ? 0 : !OpenFor(entry) && entry.TargetsGate ? 1 : 2;
                if (rank > bestRank || rank == bestRank && path.Count >= bestDistance) continue;
                best = entry; bestRank = rank; bestDistance = path.Count;
            }
            if (best == null) throw new InvalidOperationException("No reachable assault objective in " + active.Id);
            foreach (var m in troops) m.Deploy(best, active.Layout.EntranceCell(best.Id), ExpeditionOrder.Assault);
        }

        public bool TryWithdraw(out string reason)
        {
            if (!acceptsCommands() || IsWithdrawing || (Phase != ExpeditionPhase.Siege && Phase != ExpeditionPhase.Outbound && Phase != ExpeditionPhase.Waiting))
                return Reject("철수할 원정대가 없습니다.", out reason);
            if (Phase != ExpeditionPhase.Siege && ReadJourney(out var resting) && resting.Resting)
                return Reject("야영을 끝낸 뒤 귀환 명령을 내리세요.", out reason);
            if (Phase != ExpeditionPhase.Siege && ReadJourney(out var journey) && (journey.Held || journey.IsCaptive))
                return Reject("현재 조우에서 철수 여부를 선택하세요.", out reason);
            if (Phase != ExpeditionPhase.Siege) StartReturn();
            else
            {
                foreach (var member in troops) if (member.Order == ExpeditionOrder.TakeFromContainer) member.StopInteraction("수거 지시를 취소하고 철수한다.");
                IsWithdrawing = true;
            }
            reason = null; return true;
        }

        private void StartReturn()
        {
            IsWithdrawing = false;
            if (travelParty != null)
            {
                if (fieldTravelHold != null && !travel.Parties.TryRelease(fieldTravelHold, out var releaseError))
                    throw new InvalidOperationException(releaseError);
                fieldTravelHold = null;
                if (!travel.Parties.TryRedirect(travelParty, Region.Home, out var reason)) throw new InvalidOperationException(reason);
            }
            else throw new InvalidOperationException("A returning expedition requires its actual travel party.");
            Phase = ExpeditionPhase.Returning;
        }

        public bool CanTransferHome(out string reason)
        {
            if (!acceptsCommands() || Region == null || travelParty == null || Phase == ExpeditionPhase.Home || Phase == ExpeditionPhase.Siege || IsWithdrawing)
                return Reject("전장에서 철수하고 전이 지점에 도착해야 합니다.", out reason);
            return travel.Parties.CanTransfer(travelParty, Region.Home, out reason);
        }
        public bool TryTransferHome(out string reason)
        {
            if (!CanTransferHome(out reason)) return false;
            if (!travel.Parties.TryRedirect(travelParty, Region.Home, out reason) || !travel.Parties.TryTransfer(travelParty, Region.Home, out reason))
                throw new InvalidOperationException("Prepared return transfer changed: " + reason);
            Phase = ExpeditionPhase.Returning;
            foreach (var member in troops) roster.Record(member.Id, "전이 지점에서 본거지로 전이했다.", null);
            reason = null; return true;
        }
        public bool TryReturnViaTransfer(string fortId, out string reason)
        {
            if (!acceptsCommands()) return Reject("현재는 귀환 경로를 바꿀 수 없습니다.", out reason);
            return RouteToTransfer(fortId, out reason);
        }
        private bool RouteToTransfer(string fortId, out string reason)
        {
            if (!IsTransferUnlocked(fortId) || travelParty == null ||
                Phase != ExpeditionPhase.Outbound && Phase != ExpeditionPhase.Returning && Phase != ExpeditionPhase.Waiting)
                return Reject("전장에서 철수한 뒤 해금한 전이 지점으로 이동할 수 있습니다.", out reason);
            Region.TryGetSite(fortId, out var portal);
            if (!travel.Parties.TryRedirect(travelParty, portal.Cell, out reason)) return false;
            Phase = ExpeditionPhase.Returning;
            reason = null; return true;
        }

        internal void Advance(double seconds)
        {
            AdvanceRecruitment(seconds);
            AdvanceSupply(seconds);
            AdvanceCapturedParties(seconds);
            foreach (var site in garrisons.Values)
            {
                if (site == garrison && (Phase == ExpeditionPhase.Siege || Phase == ExpeditionPhase.Outbound)) continue;
                site.Advance(seconds, Array.Empty<SiegeMember>());
            }
            if (Phase == ExpeditionPhase.Home) return;
            foreach (var member in troops)
            {
                member.ReadBody(roster);
                bool working = Phase == ExpeditionPhase.Siege && member.Entry != null && !member.Down && !member.Waiting;
                roster.AdvanceNeeds(member.Id, seconds, working);
            }
            if (Phase == ExpeditionPhase.Siege)
            {
                AdvanceField(seconds);
                RefreshViews(); return;
            }
            if (travelParty != null)
            {
                if (ownsTravel) travel.Advance(seconds);
                if (!ReadJourney(out var currentJourney)) throw new InvalidOperationException("The expedition lost its travel party.");
                if (currentJourney.IsCaptive)
                {
                    FinishCapture(null);
                    return;
                }
                if (!currentJourney.Arrived || currentJourney.Held) return;
            }
            else throw new InvalidOperationException("An active expedition requires its actual travel party.");
            if (Phase == ExpeditionPhase.Waiting) { RefreshViews(); return; }
            if (Phase == ExpeditionPhase.Outbound)
            {
                if (Mode == ExpeditionMode.Travel)
                {
                    Phase = ExpeditionPhase.Waiting;
                    foreach (var member in troops) roster.Record(member.Id, TravelCell + " 칸에 도착해 대기한다.", null);
                    RefreshViews(); return;
                }
                if (IsCaptured(FortId))
                {
                    StartReturn();
                    if (!RouteToTransfer(FortId, out var portalError)) throw new InvalidOperationException(portalError);
                    RefreshViews(); return;
                }
                if (Mode == ExpeditionMode.Reconnaissance)
                {
                    foreach (var member in troops) ReconnaissanceCompleted?.Invoke(active.Id, member.Id, TravelCell);
                    StartReturn(); RefreshViews(); return;
                }
                Phase = ExpeditionPhase.Siege;
                if (travelParty != null && !travel.Parties.TryHoldParty(travelParty, "expedition:" + travelParty, out fieldTravelHold, out var holdError))
                    throw new InvalidOperationException(holdError);
                if (Mode == ExpeditionMode.Automatic) DeployMainForce();
                RefreshViews(); return;
            }
            if (ReturnTransferSite != null) return;
            if (garrison != null && !garrison.ReturnCaptives(currentEscort))
            { ReturnProblem = "포로를 인계할 수 없습니다. 본거지 귀환 위치에서 감옥까지의 길을 확인하세요."; return; }
            ReturnProblem = null;
            if (active != null) { LastPartySize = troops.Count; LastWounded = 0; LastCaptured = IsCaptured(FortId); LastFortId = FortId; }
            foreach (var m in troops)
            {
                m.ReadBody(roster);
                roster.Return(m.Id);
                if (active != null && m.Wounded) LastWounded++;
                roster.Record(m.Id, (active == null ? "지도 이동에서 " : active.Label + (LastCaptured ? " 점령 후 " : " 원정에서 ")) +
                    (m.Wounded ? "부상을 입은 채 귀환했다." : "귀환했다."), null);
            }
            field?.AbandonUnfinishedWork();
            troops.Clear(); views.Clear(); field = null; garrison = null; patrolSight = null; active = null;
            if (travelParty != null && !travel.Parties.TryFinish(travelParty, out var finishError)) throw new InvalidOperationException(finishError);
            travelParty = null; Destination = null;
            ObjectiveProgress = 0; Phase = ExpeditionPhase.Home; Mode = ExpeditionMode.Direct;
        }

        private void AdvanceCapturedParties(double seconds)
        {
            if (capturedParties.Count == 0) return;
            if (Phase == ExpeditionPhase.Home) ReturnProblem = null;
            var released = new List<string>();
            foreach (var id in capturedParties)
            {
                if (!travel.Parties.TryRead(id, out var party)) throw new InvalidOperationException("Missing captured expedition: " + id);
                foreach (var member in party.Members) roster.AdvanceNeeds(member, seconds, false);
                if (party.IsCaptive || party.Following != null || !party.Arrived || party.Cell != Region.Home) continue;
                if (capturedPartyForts.TryGetValue(id, out var originalFort) && originalFort != null &&
                    !garrisons[originalFort].ReturnCaptives(escort => Contains(party.Members, escort)))
                { ReturnProblem = "구조된 원정의 포로를 인계할 수 없습니다. 감옥까지의 길을 확인하세요."; continue; }
                foreach (var member in party.Members)
                {
                    if (!travel.Parties.TryTransferArrivedMember(id, member, () => { roster.Return(member); return true; }, out var reason))
                        throw new InvalidOperationException("Cannot return rescued expedition member: " + reason);
                    roster.Record(member, "구조되어 본거지로 돌아왔다.", null);
                }
                released.Add(id);
            }
            foreach (var id in released) { capturedParties.Remove(id); capturedPartyForts.Remove(id); }
        }

        private void AdvanceField(double seconds)
        {
            garrison.Advance(seconds, troops);
            var layout = active.Layout;
            int objective = 0;
            workingGates.Clear();
            bool extracted = true;
            foreach (var m in troops)
            {
                if (m.Entry == null || m.Down) continue;
                bool collecting = m.Order == ExpeditionOrder.TakeFromContainer;
                bool holding = m.Order == ExpeditionOrder.Hold;
                bool quiet = m.Order != ExpeditionOrder.Assault;
                layout.TryGetGateFor(m.Entry, out var gate);
                bool operate = m.Order == ExpeditionOrder.OpenGateQuietly || m.Order == ExpeditionOrder.Assault && m.Entry.TargetsGate && !field.IsOpen(gate);
                CellCoord goal = IsWithdrawing ? layout.EntranceCell(m.Entry.Id) : collecting ? garrison.FindContainer(m.Container).Cell : holding ? m.Cell : operate ? gate.Lever : layout.Objective;
                if (!IsWithdrawing && garrison.TryFindOpponent(m, out var opponent))
                {
                    if(roster is ICharacterWeaponUse weapons && weapons.TryReadWeapon(m.Id,out var weapon))
                    {
                        bool Search(Predicate<CellCoord> matches,out CellCoord cell)=>field.Terrain.TryFindPosition(m.Cell,matches,out cell);
                        var position=m.FiringPosition.Resolve(m.Cell,opponent,weapon.Definition.EffectiveRange,weapon.Definition,field.Grid.Revision,Search,field.Grid.HasLineOfSight,out var shootingCell);
                        if(position==EngagementPositionState.Travelling)m.Advance(field,layout,shootingCell,seconds,false,patrolSight);
                    }
                    else if (!garrison.InContact(m.Cell, opponent))m.Advance(field, layout, opponent, seconds, false, patrolSight);
                    continue;
                }
                if(!IsWithdrawing&&!quiet&&!operate&&ObjectiveProgress>=1&&garrison.TryFindRemainingOpponent(m,out var resistance))goal=resistance;
                m.Advance(field, layout, goal, seconds, quiet && !AlarmRaised, patrolSight,
                    pauseForEncounter: !IsWithdrawing && !quiet);
                if (m.Cell != goal) { extracted = false; continue; }
                if (!IsWithdrawing && !garrison.TryFindOpponent(m, out _))
                {
                    if (collecting) WorkContainer(m, seconds);
                    else if (operate && !field.IsOpen(gate))
                    {
                        workingGates.TryGetValue(gate, out var workers);
                        workingGates[gate] = workers + 1;
                    }
                    else if (!quiet && m.Cell == layout.Objective) objective++;
                }
            }
            garrison.Encounter(troops, seconds, roster);
            bool defeated = troops.Count > 0;
            foreach (var member in troops)
            {
                member.ReadCondition(roster);
                if (!member.Down) defeated = false;
            }
            if (defeated && garrison.HasResistance)
            {
                if (travelParty == null || Region == null)
                    throw new InvalidOperationException("Fortress defeat requires an actual world-map travel party.");
                if (capturedParties.Contains(travelParty)) throw new InvalidOperationException("The active expedition is already registered as captive.");
                if (!travel.Parties.TryDetainAtSite(fieldTravelHold, travelParty, FortId, active.OwnerFaction, out var detentionError))
                    throw new InvalidOperationException("Could not detain the defeated expedition: " + detentionError);
                FinishCapture(active.Label);
                return;
            }
            if (IsWithdrawing)
            {
                if (extracted) StartReturn();
                return;
            }
            foreach (var work in workingGates)
                if (field.WorkGate(work.Key, seconds * work.Value / active.GateWork))
                    foreach (var m in troops)
                        if (m.Entry != null && !m.Down && m.Cell == work.Key.Lever && layout.TryGetGateFor(m.Entry, out var gate) && gate == work.Key)
                            roster.Record(m.Id, active.Label + "의 성문을 열었다.", (FortId, m.Cell));
            ObjectiveProgress = Math.Min(1, ObjectiveProgress + seconds * objective / active.CaptureWork);
            if (ObjectiveProgress >= 1 && !garrison.HasResistance)
            {
                bool firstCapture = captured.Add(FortId);
                foreach (var member in troops) roster.Record(member.Id, active.Label + "을 제압하고 전이 지점을 해금했다.", (FortId, member.Cell));
                RecoverDetainedParties();
                StartReturn();
                if (Region != null && !RouteToTransfer(FortId, out var portalError)) throw new InvalidOperationException(portalError);
                if (firstCapture) AwardFarmingSite(FortId);
            }
        }

        private void FinishCapture(string siteLabel)
        {
            if ((Mode == ExpeditionMode.Direct || Mode == ExpeditionMode.Automatic) &&
                FortId != null && farmingSites.TryGetValue(FortId, out var site) && site.stageRewards)
                pendingRuneDrops.Clear();
            capturedParties.Add(travelParty);
            capturedPartyForts.Add(travelParty, active?.Id);
            foreach (var member in troops)
                roster.Record(member.Id, siteLabel == null ? "전투에서 쓰러져 적 부대의 포로가 됐다." : siteLabel + "에서 쓰러져 포로가 됐다.",
                    siteLabel == null ? null : (FortId, member.Cell));
            field?.AbandonUnfinishedWork();
            fieldTravelHold = null;
            troops.Clear(); views.Clear(); field = null; garrison = null; patrolSight = null; active = null;
            travelParty = null; Destination = null; ObjectiveProgress = 0; IsWithdrawing = false;
            Phase = ExpeditionPhase.Home; Mode = ExpeditionMode.Direct;
        }

        private void RecoverDetainedParties()
        {
            foreach (string partyId in capturedParties)
            {
                if (!travel.Parties.TryRead(partyId, out var party) || !party.IsCaptive || party.Following != null || party.CaptureSite != FortId) continue;
                if (!travel.Parties.TryRecoverAtSite(partyId, travelParty, FortId, out var reason))
                    throw new InvalidOperationException("Could not recover the detained expedition: " + reason);
                foreach (string actor in party.Members) roster.Record(actor, active.Label + "에서 구조되어 귀환 부대와 합류했다.", (FortId, active.Layout.Objective));
            }
        }

        public int CaptivesAt(string fortId)
        {
            int count = 0;
            foreach (string party in capturedParties)
                if (travel.Parties.TryRead(party, out var view) && view.IsCaptive && view.CaptureSite == fortId) count = checked(count + view.Members.Count);
            return count;
        }

        private readonly Dictionary<FortGate, int> workingGates = new();
        private SavedGateWork[] CaptureGateWork()
        {
            var saved = new List<SavedGateWork>();
            foreach (var fort in Forts)
            {
                if (fort.Layout.UsesLegacyGate) continue;
                foreach (var gate in fort.Layout.Gates)
                {
                    double progress = sites[fort.Id].Progress(gate);
                    if (progress > 0) saved.Add(new SavedGateWork { fort = fort.Id, gateId = gate.Id, progress = progress });
                }
            }
            return saved.ToArray();
        }

        internal ExpeditionCheckpoint Capture()
        {
            var s = new ExpeditionCheckpoint { supplyRoutes = CaptureSupply(), hasRegion = Region != null, region = Region?.Capture(), travelState = ownsTravel ? travel.Capture() : null, travelParty = travelParty, phase = Phase, mode = Mode, fort = FortId, travel = 0,
                layoutRevision = active?.Layout.Revision ?? 0, gate = active?.Layout.UsesLegacyGate == true ? GateProgress : 0, objective = ObjectiveProgress, lastFort = LastFortId, lastParty = LastPartySize,
                lastWounded = LastWounded, lastCaptured = LastCaptured, captured = new string[captured.Count],
                openedGates = OpenedSites(), gateWork = CaptureGateWork(), withdrawing = IsWithdrawing, guards = Array.Empty<SavedFortGuard>(),
                members = new SavedExpeditionMember[troops.Count], cellDestination = Destination?.IsCell == true,
                targetQ = Destination?.IsCell == true ? Destination.Value.Cell.Q : 0,
                targetR = Destination?.IsCell == true ? Destination.Value.Cell.R : 0 };
            var others = new List<SavedFortGarrison>();
            s.capturedParties = new string[capturedParties.Count]; capturedParties.CopyTo(s.capturedParties);
            s.capturedPartyForts = new string[s.capturedParties.Length];
            for (int i = 0; i < s.capturedParties.Length; i++) capturedPartyForts.TryGetValue(s.capturedParties[i], out s.capturedPartyForts[i]);
            foreach (var site in garrisons.Values)
            {
                if (site == garrison) continue;
                var saved = new SavedFortGarrison();
                site.Capture(saved);
                others.Add(saved);
            }
            s.otherGarrisons = others.ToArray();
            captured.CopyTo(s.captured);
            s.pendingRuneDrops = CaptureRuneDrops();
            garrison?.Capture(s);
            for (int i = 0; i < troops.Count; i++)
            {
                var m = troops[i];
                s.members[i] = new SavedExpeditionMember { id = m.Id, entry = m.Entry?.Id, x = m.Cell.X, y = m.Cell.Y,
                    order = m.Order, crossedGate = m.CrossedGate, container = m.Container, item = m.Item, units = m.RequestedUnits };
            }
            return s;
        }

        internal void Restore(ExpeditionCheckpoint s, int version, TravelCheckpoint sharedTravel)
        {
            initializeRecruitment = false; restoredCampaign = true;
            pendingSupplyRestore = version >= 86 ? s.supplyRoutes ?? throw new ArgumentException("Missing supply route records.") : null;
            bool legacy = version == 55;
            void Require(bool ok) { if (!ok) throw new ArgumentException("Invalid fortress expedition checkpoint."); }
            Require(s != null && (s.mode != ExpeditionMode.Reconnaissance || s.hasRegion && s.phase != ExpeditionPhase.Siege) && s.members != null && s.guards != null && s.captured != null && Phase == ExpeditionPhase.Home &&
                Enum.IsDefined(typeof(ExpeditionPhase), s.phase) && Enum.IsDefined(typeof(ExpeditionMode), s.mode) && s.travel == 0 &&
                (s.phase == ExpeditionPhase.Home || s.hasRegion));
            var runeDrops = ReadRuneDrops(s);
            if (s.hasRegion)
            {
                var restoredRegion = HexWorld.Restore(s.region);
                foreach (var site in restoredRegion.Sites) if (site.IsAttackTarget) Require(FindFort(site.Id) != null);
                Region = restoredRegion;
            }
            else Region = null;
            if(!string.IsNullOrEmpty(s.fort))Require(HasCampaignSite(s.fort));
            Require(Region == null || expeditionTravel != null);
            if (ownsTravel) travel.Configure(Region, ExpeditionParties);
            if (version >= 63)
            {
                travel.Restore(ownsTravel ? s.travelState : sharedTravel, Region);
                travelParty = string.IsNullOrEmpty(s.travelParty) ? null : s.travelParty;
                Require((s.phase == ExpeditionPhase.Home || Region == null) == (travelParty == null));
                if (travelParty != null)
                {
                    Require(ReadJourney(out var savedTravel) && savedTravel.Definition.Id == expeditionTravel.Id && savedTravel.Members.Count == s.members.Length);
                    foreach (var member in s.members) Require(member != null && Contains(savedTravel.Members, member.id));
                    HexCoord target;
                    if (s.cellDestination)
                    {
                        Require(version >= 70 && s.mode == ExpeditionMode.Travel && string.IsNullOrEmpty(s.fort) && Region.TryGetCell(new HexCoord(s.targetQ, s.targetR), out _));
                        target = new HexCoord(s.targetQ, s.targetR);
                    }
                    else { if (!Region.TryGetSite(s.fort, out var destination)) throw new ArgumentException("Missing expedition destination."); target = destination.Cell; }
                    bool correctDestination = savedTravel.Destination == (s.phase == ExpeditionPhase.Returning ? Region.Home : target);
                    if (!correctDestination && s.phase == ExpeditionPhase.Returning && version >= 68)
                        foreach (var id in s.captured)
                            if (Region.TryGetSite(id, out var portal) && portal.Cell == savedTravel.Destination) correctDestination = true;
                    Require(savedTravel.IsCaptive || correctDestination);
                }
                if (ownsTravel) Require(s.travelState.parties.Length == (travelParty == null ? 0 : 1));
            }
            else if (!ownsTravel) travel.BindWorld(Region);
            if (version >= 65)
            {
                Require(s.capturedParties != null);
                if (version >= 66) Require(s.capturedPartyForts != null && s.capturedPartyForts.Length == s.capturedParties.Length);
                for (int i = 0; i < s.capturedParties.Length; i++)
                {
                    var id = s.capturedParties[i];
                    Require(id != null && id != travelParty && capturedParties.Add(id) && travel.Parties.TryRead(id, out var savedGroup) &&
                        savedGroup.Definition.Id == expeditionTravel.Id && savedGroup.CaptureSite != null);
                    travel.Parties.TryRead(id, out var group);
                    string originalFort = version >= 66 && !string.IsNullOrEmpty(s.capturedPartyForts[i]) ? s.capturedPartyForts[i] : null;
                    Require(originalFort == null || FindFort(originalFort) != null);
                    capturedPartyForts.Add(id, originalFort);
                    foreach (var member in group.Members) Require(roster.TryRestoreAway(member));
                }
            }
            foreach (var id in s.captured) Require(HasCampaignSite(id) && captured.Add(id));
            if (runeDrops != null) pendingRuneDrops.AddRange(runeDrops);
            if (legacy)
            {
                if (s.gate == 1 && FindFort(s.fort) != null) sites[s.fort].OpenGate(FindFort(s.fort).Layout.Gates[0]);
            }
            else
            {
                Require(s.openedGates != null);
                foreach (var id in s.openedGates)
                {
                    Require(id != null && sites.ContainsKey(id) && FindFort(id).Layout.UsesLegacyGate && !IsGateOpen(id));
                    sites[id].OpenGate(FindFort(id).Layout.Gates[0]);
                }
            }
            if (!legacy && s.gateWork != null)
            {
                foreach (var row in s.gateWork)
                {
                    var owner = FindFort(row?.fort);
                    if (owner == null || owner.Layout.UsesLegacyGate || row.gateId == null ||
                        !owner.Layout.TryGetGate(row.gateId, out var gate) || !(row.progress > 0 && row.progress <= 1) ||
                        row.progress < 1 && (s.fort != owner.Id || s.phase == ExpeditionPhase.Outbound) ||
                        sites[owner.Id].Progress(gate) != 0)
                        throw new ArgumentException("Invalid saved fortress gate.");
                    sites[owner.Id].WorkGate(gate, row.progress);
                }
            }
            Require(s.lastParty >= 0 && s.lastWounded >= 0 && s.lastWounded <= s.lastParty);
            Require(string.IsNullOrEmpty(s.lastFort) ? s.lastParty == 0 && !s.lastCaptured :
                FindFort(s.lastFort) != null && s.lastParty > 0 && (!s.lastCaptured || IsCaptured(s.lastFort)));
            LastPartySize = s.lastParty; LastWounded = s.lastWounded; LastCaptured = s.lastCaptured;
            LastFortId = string.IsNullOrEmpty(s.lastFort) ? null : s.lastFort;
            if (version >= 57)
            {
                Require(s.otherGarrisons != null);
                foreach (var saved in s.otherGarrisons)
                {
                    Require(saved != null && saved.fort != s.fort && HasCampaignSite(saved.fort) && !garrisons.ContainsKey(saved.fort));
                    LoadGarrison(FindFort(saved.fort), true, saved).Restore(saved, version);
                }
            }
            if (s.phase == ExpeditionPhase.Home)
            {
                foreach (var source in capturedPartyForts.Values) Require(source == null || garrisons.ContainsKey(source));
                Require(string.IsNullOrEmpty(s.fort) && s.members.Length == 0 && s.guards.Length == 0 &&
                    s.travel == 0 && s.gate == 0 && s.objective == 0 && !s.withdrawing && !s.alarm && !s.cellDestination);
                return;
            }
            if (s.cellDestination)
            {
                Require(version >= 70 && Region != null && s.mode == ExpeditionMode.Travel &&
                    s.phase != ExpeditionPhase.Siege && s.members.Length > 0 && s.guards.Length == 0 &&
                    s.gate == 0 && s.objective == 0 && s.travel == 0 && !s.withdrawing && !s.alarm &&
                    ReadJourney(out var moving) && (s.phase != ExpeditionPhase.Waiting || moving.Arrived));
                Destination = ExpeditionDestination.ForCell(new HexCoord(s.targetQ, s.targetR));
                var unique = new HashSet<string>(StringComparer.Ordinal);
                foreach (var row in s.members)
                {
                    Require(row != null && !string.IsNullOrWhiteSpace(row.id) && unique.Add(row.id) &&
                        string.IsNullOrEmpty(row.entry) && row.x == 0 && row.y == 0 && !row.crossedGate && roster.TryRestoreAway(row.id));
                    troops.Add(new SiegeMember(row.id, roster));
                }
                foreach (var source in capturedPartyForts.Values) Require(source == null || garrisons.ContainsKey(source));
                Mode = s.mode; Phase = s.phase; RefreshViews(); return;
            }
            var fort = FindFort(s.fort);
            Require(fort != null && s.mode != ExpeditionMode.Travel && s.phase != ExpeditionPhase.Waiting && s.members.Length > 0 && s.travel >= 0 && double.IsFinite(s.travel) && (Region != null || s.travel <= fort.TravelSeconds) &&
                FortDefinition.Unit(s.gate) && FortDefinition.Unit(s.objective) && (s.phase != ExpeditionPhase.Siege || s.travel == 0) &&
                (fort.Layout.UsesLegacyGate ? sites[fort.Id].GateOpen == (s.gate == 1) : s.gate == 0 && s.gateWork != null) && (version >= 84 ? !IsCaptured(fort.Id) || s.objective == 1 : IsCaptured(fort.Id) == (s.objective == 1)) &&
                (!IsCaptured(fort.Id) || s.phase == ExpeditionPhase.Returning || s.mode == ExpeditionMode.Reconnaissance) && (!s.withdrawing || s.phase == ExpeditionPhase.Siege));
            Begin(fort, version >= 57, s);
            Destination = ExpeditionDestination.ForFort(fort.Id);
            if (s.gate > 0 && s.gate < 1) field.WorkGate(fort.Layout.Gates[0], s.gate);
            ObjectiveProgress = s.objective; Mode = s.mode; IsWithdrawing = s.withdrawing;
            garrison.Restore(s, version);
            foreach (var source in capturedPartyForts.Values) Require(source == null || garrisons.ContainsKey(source));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in s.members)
            {
                Require(m != null && !string.IsNullOrWhiteSpace(m.id) && seen.Add(m.id) && Enum.IsDefined(typeof(ExpeditionOrder), m.order));
                FortEntrance entry = string.IsNullOrEmpty(m.entry) ? null : FindEntry(m.entry);
                Require(entry != null || string.IsNullOrEmpty(m.entry));
                var cell = new CellCoord(m.x, m.y);
                if (entry != null && !legacy) cell = fort.Layout.RestorePosition(cell, s.layoutRevision);
                if (entry == null) Require(cell == default && !m.crossedGate);
                else
                {
                    Require(s.phase != ExpeditionPhase.Outbound && (!entry.RequiresGate || OpenFor(entry)) &&
                        (!m.crossedGate || IsGateOpen(fort.Id)) && (m.order != ExpeditionOrder.OpenGateQuietly || entry.TargetsGate));
                    var origin = fort.Layout.EntranceCell(entry.Id);
                    if (legacy)
                    {
                        Require(FortDefinition.Unit(m.progress));
                        var path = field.Route(origin, entry.TargetsGate && !OpenFor(entry) ? fort.Layout.GateFor(entry).Lever : fort.Layout.Objective);
                        Require(path != null);
                        int steps = Math.Min(path.Count, (int)Math.Floor(path.Count * m.progress));
                        cell = steps == 0 ? origin : path[steps - 1];
                    }
                    Require(fort.Layout.IsFloor(cell) && field.Route(origin, cell) != null);
                }
                Require(roster.TryRestoreAway(m.id));
                var unit = new SiegeMember(m.id, roster) { CrossedGate = m.crossedGate };
                if (entry != null) unit.Deploy(entry, cell, m.order);
                if (m.order == ExpeditionOrder.TakeFromContainer)
                {
                    var container = garrison.FindContainer(m.container);
                    Require(version >= 87 && entry != null && s.phase == ExpeditionPhase.Siege && !s.withdrawing && s.mode == ExpeditionMode.Direct &&
                        container != null && container.Offers(m.item) && m.units > 0);
                    unit.Container = m.container; unit.Item = m.item; unit.RequestedUnits = m.units;
                }
                else Require(string.IsNullOrEmpty(m.container) && string.IsNullOrEmpty(m.item) && m.units == 0);
                troops.Add(unit);
            }
            if (s.phase == ExpeditionPhase.Outbound) Require((s.gate == 0 || GateOpen) && s.objective == 0 && (version >= 57 || !s.alarm));
            if (Region != null && version < 63)
            {
                if (s.journey == null || !Region.TryGetSite(s.fort, out var destination)) throw new ArgumentException("Missing legacy expedition journey.");
                var target = s.phase == ExpeditionPhase.Returning ? Region.Home : destination.Cell;
                var ids = new string[troops.Count]; for (int i = 0; i < ids.Length; i++) ids[i] = troops[i].Id;
                Require(travel.Parties.TryStart(expeditionTravel.Id, ids, new HexCoord(s.journey.q, s.journey.r), target, out travelParty, out _));
                if (s.phase == ExpeditionPhase.Siege)
                    Require(travel.Parties.TryHoldParty(travelParty, "expedition:" + travelParty, out fieldTravelHold, out _));
            }
            if (Region != null && version >= 63 && s.phase == ExpeditionPhase.Siege)
                Require(travel.Parties.TryReadHold("expedition:" + travelParty, out fieldTravelHold) && travel.Parties.HoldsParty(fieldTravelHold, travelParty));
            Phase = s.phase;
            RefreshViews();
        }

        private static bool Contains(IReadOnlyList<string> values, string id)
        { foreach (var value in values) if (value == id) return true; return false; }
    }

    public sealed class ExpeditionSimulation
    {
        public ExpeditionMap Map { get; }
        public IFortCampaignQuery CampaignQuery => Map.CampaignQuery;
        public IGarrisonMobilization Mobilization => Map.Mobilization;
        public IRaidOriginSupply RaidSupply => Map.RaidSupply;
        public IFortRecruitment Recruitment => Map.Recruitment;
        public bool RequiresAdvance => Map.RequiresAdvance;
        public void PrepareCapture() => Map.PrepareCapture();
        public void RestoreLegacy() => Map.RestoreLegacy();
        public void FinishRecruitmentRestore() => Map.FinishRecruitmentRestore();
        public void BindSupplyTransport(IFortSupplyTransport transport) => Map.BindSupplyTransport(transport);
        public ExpeditionSimulation(IExpeditionRoster roster, Func<bool> acceptsCommands, IExpeditionGuards guards, TravelSimulation sharedTravel = null,
            Action<StockInventory, Func<double>, SavedStockLot[]> bindStorage = null, IFortRecruitmentEquipment trainingEquipment = null)
        { Map = new ExpeditionMap(roster, acceptsCommands, guards, sharedTravel, bindStorage, trainingEquipment); }
        public void Configure(IReadOnlyList<FortDefinition> forts, HexWorld region = null, TravelPartyDefinition travelDefinition = null) =>
            Map.Configure(forts, region, travelDefinition);
        public void Advance(double seconds) => Map.Advance(seconds);
        public bool TryPull(string site, string actor, CellCoord toward) => Map.TryPull(site, actor, toward);
        public bool OwnsParty(string id) => Map.OwnsParty(id);
        public bool HasRecordedGarrison(string site) => Map.HasRecordedGarrison(site);
        public ExpeditionCheckpoint Capture() => Map.Capture();
        public void Restore(ExpeditionCheckpoint state, int version, TravelCheckpoint sharedTravel = null) => Map.Restore(state, version, sharedTravel);
    }
}
