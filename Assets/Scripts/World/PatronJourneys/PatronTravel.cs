using System;
using System.Collections.Generic;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.PatronJourneys
{
    public sealed partial class PatronTravel : IPatronTraffic
    {
        private sealed class Schedule { internal PatronRouteDefinition Definition; internal double UntilNext; }
        private sealed class Trip
        {
            internal string Id, Party;
            internal Schedule Route;
            internal PatronTripPhase Phase;
            internal double Waited;
            internal IReadOnlyList<string> Members;
        }
        private readonly TravelParties travel;
        private readonly IPatronJourneyCharacters characters;
        private readonly Func<HexWorld> region;
        private readonly List<Schedule> schedules = new();
        private readonly List<Trip> trips = new();
        private long nextTrip;
        public bool Enabled { get; private set; }
        public long Revision { get; private set; }
        public int CompletedTrips { get; private set; }
        public IReadOnlyList<PatronRouteDefinition> Routes { get; private set; } = Array.Empty<PatronRouteDefinition>();
        public PatronTravel(TravelParties travel, IPatronJourneyCharacters characters, Func<HexWorld> region)
        { this.travel = travel ?? throw new ArgumentNullException(nameof(travel)); this.characters = characters ?? throw new ArgumentNullException(nameof(characters)); this.region = region ?? throw new ArgumentNullException(nameof(region)); }

        public void Configure(IReadOnlyList<PatronRouteDefinition> definitions)
        {
            if (trips.Count != 0) throw new InvalidOperationException("Patron trips are active.");
            var copy = new PatronRouteDefinition[definitions?.Count ?? throw new ArgumentNullException(nameof(definitions))];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            { copy[i] = definitions[i]; if (copy[i] == null || !ids.Add(copy[i].Id)) throw new ArgumentException("Duplicate patron route."); }
            schedules.Clear(); foreach (var value in copy) schedules.Add(new Schedule { Definition = value, UntilNext = value.Interval });
            Routes = Array.AsReadOnly(copy); Enabled = copy.Length > 0; Revision++;
        }
        public void CollectTrips(List<PatronTripView> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            foreach (var trip in trips) destination.Add(new PatronTripView(trip.Id, trip.Route.Definition.Id, trip.Party, trip.Phase, trip.Members,
                travel.TryRead(trip.Party, out var party) ? party : null));
        }
        public bool OwnsParty(string party)
        { foreach (var trip in trips) if (trip.Party != null && trip.Party == party) return true; return false; }
        public bool OwnsWaitingCharacter(string member)
        {
            foreach (var trip in trips)
                foreach (string id in trip.Members)
                    if (id == member && characters.IsBooked(id) && characters.IsRemote(id) && !InParty(trip, id)) return true;
            return false;
        }
        private bool InParty(Trip trip, string member)
        { if (trip.Party == null || !travel.TryRead(trip.Party, out var party)) return false; foreach (string id in party.Members) if (id == member) return true; return false; }
        public void ValidateBookings(IEnumerable<string> booked)
        {
            var pending = new HashSet<string>(booked, StringComparer.Ordinal);
            foreach (var trip in trips) foreach (string id in trip.Members) if (characters.IsBooked(id) && !pending.Remove(id)) throw new ArgumentException("Duplicate patron journey booking: " + id);
            if (pending.Count != 0) throw new ArgumentException("Patron booking has no owning journey.");
        }
        public void Advance(double seconds)
        {
            if (!Enabled) return;
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            var map = region() ?? throw new InvalidOperationException("Patron routes require a world map.");
            for (int i = trips.Count - 1; i >= 0; i--)
            {
                var trip = trips[i]; var route = trip.Route.Definition;
                if (trip.Phase == PatronTripPhase.Outbound)
                {
                    if (!travel.TryRead(trip.Party, out var arriving)) throw new InvalidOperationException("Missing outbound patron party: " + trip.Id);
                    if (!arriving.Arrived || arriving.Held || arriving.IsCaptive) continue;
                    trip.Waited += seconds;
                    // Transfer only accepted customers. A closed/unstocked shop does not count as a visit.
                    foreach (var member in arriving.Members)
                    {
                        if (travel.TryTransferArrivedMember(trip.Party, member, () => characters.TryAdmit(member, route.Wallet, route.MaxItems), out _)) Revision++;
                        else if (trip.Waited >= route.AdmissionWaitSeconds &&
                            !travel.TryTransferArrivedMember(trip.Party, member, () => true, out var refusal)) throw new InvalidOperationException(refusal);
                    }
                    if (travel.TryRead(trip.Party, out _)) continue;
                    characters.CompleteParty(trip.Party);
                    trip.Party = null; trip.Phase = PatronTripPhase.Visiting; Revision++;
                }
                if (trip.Phase == PatronTripPhase.Visiting)
                {
                    bool visiting = false; var returning = new List<string>();
                    foreach (var member in trip.Members)
                    {
                        if (!characters.IsBooked(member)) continue; // Recruitment has its own owner.
                        if (characters.IsVisiting(member)) { visiting = true; break; }
                        if (!characters.IsRemote(member)) throw new InvalidOperationException("Patron body has no location: " + member);
                        returning.Add(member);
                    }
                    if (visiting) continue;
                    if (returning.Count == 0) { trips.RemoveAt(i); Revision++; continue; }
                    RequireSite(map, route, out var home);
                    if (!characters.TryDepart(route, returning, map.Home, home, out trip.Party, out var reason)) throw new InvalidOperationException(reason);
                    trip.Phase = PatronTripPhase.Returning; Revision++;
                }
                if (trip.Phase == PatronTripPhase.Returning)
                {
                    if (!travel.TryRead(trip.Party, out var returning)) throw new InvalidOperationException("Missing returning patron party.");
                    if (!returning.Arrived || returning.Held || returning.IsCaptive) continue;
                    if (!travel.TryFinish(trip.Party, out var reason)) throw new InvalidOperationException(reason);
                    characters.CompleteParty(trip.Party);
                    foreach (string id in returning.Members) characters.CompleteReturn(id);
                    trips.RemoveAt(i); CompletedTrips++; Revision++;
                }
            }
            if (!characters.ReceptionOpen) return;
            foreach (var schedule in schedules)
            {
                int active = 0; foreach (var trip in trips) if (trip.Route == schedule) active++;
                if (active >= schedule.Definition.MaxActiveParties) continue;
                schedule.UntilNext = Math.Max(0, schedule.UntilNext - seconds);
                if (schedule.UntilNext > 0) continue;
                Dispatch(map, schedule);
                schedule.UntilNext = schedule.Definition.Interval;
            }
        }
        // Run before local shops. Someone leaving a shop later in this tick has already advanced there.
        public void AdvanceWaitingNeeds(double seconds)
        {
            if (!Enabled) return;
            foreach (var trip in trips) foreach (var member in trip.Members)
                if (characters.IsBooked(member) && characters.IsRemote(member) && !InParty(trip, member)) characters.AdvanceWaitingNeeds(member, seconds);
        }
        private void Dispatch(HexWorld map, Schedule schedule)
        {
            RequireSite(map, schedule.Definition, out var from);
            if (nextTrip == long.MaxValue) throw new InvalidOperationException("Patron trip identity exhausted.");
            string key = "patron-trip:" + (++nextTrip).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!characters.TryPrepare(schedule.Definition, key, out var members, out var failure)) throw new InvalidOperationException(failure);
            if (!characters.TryDepart(schedule.Definition, members, from, map.Home, out var party, out failure))
            { characters.AbortPreparation(members); throw new InvalidOperationException(failure); }
            trips.Add(new Trip { Id = key, Route = schedule, Party = party, Phase = PatronTripPhase.Outbound, Members = members }); Revision++;
        }
        private static void RequireSite(HexWorld map, PatronRouteDefinition route, out HexCoord coordinate)
        {
            if (!map.TryGetSite(route.HomeSite, out var site) || !site.AllowsPatronHome) throw new ArgumentException("Site does not allow patron departures: " + route.HomeSite);
            coordinate = site.Cell;
        }
        public PatronTrafficSave Capture()
        {
            var save = new PatronTrafficSave { enabled = Enabled, nextTrip = nextTrip, completed = CompletedTrips,
                routes = new PatronTrafficSave.Route[schedules.Count], trips = new PatronTrafficSave.Trip[trips.Count] };
            for (int i = 0; i < schedules.Count; i++) save.routes[i] = new PatronTrafficSave.Route { id = schedules[i].Definition.Id, untilNext = schedules[i].UntilNext };
            for (int i = 0; i < trips.Count; i++) { var t = trips[i]; var members = new string[t.Members.Count]; for (int m = 0; m < members.Length; m++) members[m] = t.Members[m];
                save.trips[i] = new PatronTrafficSave.Trip { id = t.Id, route = t.Route.Definition.Id, party = t.Party, phase = (int)t.Phase, waited = t.Waited, members = members }; }
            return save;
        }
        public void Restore(PatronTrafficSave save, bool legacy)
        {
            if (legacy) { Enabled = false; return; }
            if (save?.routes == null || save.trips == null || save.nextTrip < 0 || save.completed < 0 || save.routes.Length != schedules.Count ||
                !save.enabled && save.trips.Length != 0) throw new ArgumentException("Invalid patron traffic checkpoint.");
            var routeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in save.routes)
            {
                var schedule = schedules.Find(s => s.Definition.Id == row?.id);
                if (schedule == null || !routeIds.Add(row.id) || !double.IsFinite(row.untilNext) || row.untilNext < 0 || row.untilNext > schedule.Definition.Interval)
                    throw new ArgumentException("Invalid patron route schedule.");
                schedule.UntilNext = row.untilNext;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal); var identities = new HashSet<string>(StringComparer.Ordinal); var partyIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in save.trips)
            {
                var route = schedules.Find(s => s.Definition.Id == row?.route);
                if (row == null || route == null || !seen.Add(row.id ?? "") || string.IsNullOrWhiteSpace(row.id) || row.members == null || row.members.Length < 1 ||
                    row.phase < 0 || row.phase > 2 || !double.IsFinite(row.waited) || row.waited < 0) throw new ArgumentException("Invalid patron trip.");
                RequireSite(region(), route.Definition, out var home);
                var t = new Trip { Id = row.id, Route = route, Party = string.IsNullOrEmpty(row.party) ? null : row.party, Phase = (PatronTripPhase)row.phase, Waited = row.waited, Members = Array.AsReadOnly((string[])row.members.Clone()) };
                foreach (string id in t.Members)
                    if (string.IsNullOrWhiteSpace(id) || !identities.Add(id) || !characters.IsBooked(id) && !characters.IsResident(id) || characters.IsBooked(id) && !characters.IsRemote(id) && !characters.IsVisiting(id)) throw new ArgumentException("Invalid patron trip member: " + id);
                if (t.Phase == PatronTripPhase.Visiting ? t.Party != null : !travel.TryRead(t.Party, out _)) throw new ArgumentException("Missing patron travel phase.");
                if (t.Party != null)
                {
                    if (!partyIds.Add(t.Party)) throw new ArgumentException("A patron travel party has multiple owners.");
                    travel.TryRead(t.Party, out var p);
                    if (p.Definition.Id != route.Definition.PartyDefinition || !p.IsCaptive && p.Destination != (t.Phase == PatronTripPhase.Returning ? home : region().Home)) throw new ArgumentException("Patron travel route mismatch.");
                    var ownMembers = new HashSet<string>(t.Members, StringComparer.Ordinal);
                    foreach (string id in p.Members) if (!ownMembers.Contains(id) || !characters.IsBooked(id) || !characters.IsRemote(id)) throw new ArgumentException("Patron travel membership mismatch.");
                }
                trips.Add(t);
            }
            foreach (var schedule in schedules) { int active = 0; foreach (var t in trips) if (t.Route == schedule) active++; if (active > schedule.Definition.MaxActiveParties) throw new ArgumentException("Too many patron trips."); }
            nextTrip = save.nextTrip; CompletedTrips = save.completed; Enabled = save.enabled; Revision++;
        }
    }
}
