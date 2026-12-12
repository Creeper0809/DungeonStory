using DungeonStory.World.Simulation;
using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runtime
{
    // The shop owns the current transaction. Patronage owns the guest's relationship between visits.
    public sealed class PatronageRules
    {
        internal readonly double FavorPerPurchase, OfferThreshold, OfferChance, FavoriteBonus, ArrivalInterval;
        private readonly double baseWeight, favorWeight;
        private readonly string[] origins, favorites;
        private readonly HashSet<string> itemIds, knownOrigins;
        internal readonly int RecentCapacity;

        internal PatronageRules(double favorPerPurchase, int offerThreshold, double offerChance,
            double baseReturnWeight, double favorWeight, string[] originIds, IEnumerable<string> registeredOrigins,
            double favoriteBonus, string[] favoriteItems, IEnumerable<string> knownItems, double customerArrivalSeconds, int recentCapacity)
        {
            if (!double.IsFinite(favorPerPurchase) || favorPerPurchase <= 0 || offerThreshold <= 0 ||
                !double.IsFinite(offerChance) || offerChance < 0 || offerChance > 1 ||
                !double.IsFinite(baseReturnWeight) || baseReturnWeight < 0 || !double.IsFinite(favorWeight) || favorWeight < 0 ||
                !double.IsFinite(baseReturnWeight + favorWeight) || originIds == null || originIds.Length == 0 ||
                !double.IsFinite(favoriteBonus) || favoriteBonus < 0 || favoriteItems == null || knownItems == null ||
                !double.IsFinite(customerArrivalSeconds) || customerArrivalSeconds <= 0 || registeredOrigins == null || recentCapacity < 1)
                throw new ArgumentException("Invalid patronage rules.");
            knownOrigins = new HashSet<string>(registeredOrigins, StringComparer.Ordinal);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in originIds)
                if (string.IsNullOrWhiteSpace(id) || !knownOrigins.Contains(id) || !keys.Add(id))
                    throw new ArgumentException("Unregistered or repeated visiting dungeon: " + id);
            FavorPerPurchase = favorPerPurchase;
            OfferThreshold = offerThreshold;
            OfferChance = offerChance;
            FavoriteBonus = favoriteBonus;
            ArrivalInterval = customerArrivalSeconds;
            RecentCapacity = recentCapacity;
            baseWeight = baseReturnWeight;
            this.favorWeight = favorWeight;
            origins = (string[])originIds.Clone();
            favorites = (string[])favoriteItems.Clone();
            itemIds = new HashSet<string>(knownItems, StringComparer.Ordinal);
            keys.Clear();
            foreach (var item in favorites)
                if (!itemIds.Contains(item) || !keys.Add(item)) throw new ArgumentException("Unregistered or repeated favorite item: " + item);
        }

        internal bool KnowsOrigin(string id) => id != null && knownOrigins.Contains(id);
        internal string Origin(double roll) => origins[(int)(roll * origins.Length)];
        internal bool KnowsFavorite(string id) => id == null || itemIds.Contains(id);
        internal string Favorite(double roll) => favorites.Length == 0 ? null : favorites[(int)(roll * favorites.Length)];

        internal double ReturnChance(double favor)
        {
            // One available regular competes with a new arrival. The pool size never crowds out newcomers.
            double bonus = 1 / (1 + OfferThreshold / favor);
            double weight = baseWeight + favorWeight * bonus;
            return weight / (1 + weight);
        }
    }

    public readonly struct PatronView
    {
        public string OriginId { get; }
        public string FavoriteItemId { get; }
        public int Visits { get; }
        public double Favor { get; }
        public bool IsVisiting { get; }
        public bool HasOffer { get; }
        public string HomeSite { get; }
        public bool IsTravelling { get; }

        internal PatronView(string origin, string favorite, int visits, double favor, bool visiting, bool offer, string homeSite, bool booked)
        { OriginId = origin; FavoriteItemId = favorite; Visits = visits; Favor = favor; IsVisiting = visiting; HasOffer = offer; HomeSite = homeSite; IsTravelling = booked; }
    }

    [Serializable]
    public sealed class PatronageSave
    {
        [Serializable]
        public sealed class Patron
        {
            public string id, origin, favorite, homeSite;
            public int visits;
            public double favor;
            public bool visiting, served, offer, deferred, servedFavorite, rolledOffer, previouslyDeclined, booked;
            public string[] completedExperiences;
        }

        public uint randomState;
        public Patron[] patrons;
    }

    public sealed class Patronage
    {
        private readonly PatronVisits visits;
        internal Patronage(PatronVisits visits) => this.visits = visits;
        public IReadOnlyList<string> AvailableOffers => visits.AvailableOffers;
        public bool TryRead(string id, out PatronView view) => visits.TryRead(id, out view);
    }

    public sealed class PatronVisits
    {
        private sealed class Guest
        {
            internal string Id, Origin, Favorite, HomeSite;
            internal int Visits;
            internal int AwayIndex;
            internal LinkedListNode<Guest> RetentionNode;
            internal double Favor;
            internal bool Visiting, Served, Offer, Deferred, ServedFavorite, RolledOffer, PreviouslyDeclined, Booked;
            internal readonly HashSet<string> CompletedExperiences = new(StringComparer.Ordinal);
            internal PatronView View => new(Origin, Favorite, Visits, Favor, Visiting, Offer, HomeSite, Booked);
            internal bool MayExpire => Favor > 0 && Visits == 1 && !Offer && !PreviouslyDeclined;
        }

        private readonly Dictionary<string, Guest> guests = new(StringComparer.Ordinal);
        private readonly List<Guest> away = new();
        private readonly LinkedList<Guest> recent = new();
        private readonly LinkedList<Guest> protectedOnce = new();
        private readonly List<string> offers = new();
        internal IReadOnlyList<string> AvailableOffers { get; }
        private HashSet<string> awaitingVisit;
        // Visitor arrivals require authored patronage rules; an unconfigured world has no visitors.
        private PatronageRules rules;
        private PatronageRules Rules => rules ?? throw new InvalidOperationException("Patronage rules are not configured.");
        public bool IsConfigured => rules != null;
        private uint randomState = (uint)Guid.NewGuid().GetHashCode() | 1u;

        public Patronage Patrons { get; }
        public PatronVisits() { AvailableOffers = offers.AsReadOnly(); Patrons = new Patronage(this); }
        public double ArrivalInterval => Rules.ArrivalInterval;
        public void Configure(PatronageRules settings) => rules = settings ?? throw new ArgumentNullException(nameof(settings));
        public void CopyDefinitionTo(PatronVisits destination) { if (rules != null) destination.Configure(rules); }
        public bool IsKnown(string id) => id != null && guests.ContainsKey(id);
        public bool IsValidBackground(string origin, string favorite) => rules != null && rules.KnowsOrigin(origin) && rules.KnowsFavorite(favorite);
        public IEnumerable<string> AwayIds { get { foreach (var guest in away) yield return guest.Id; } }
        public IEnumerable<string> BookedIds { get { foreach (var guest in guests.Values) if (guest.Booked) yield return guest.Id; } }
        public bool IsJourneyBooked(string id) => id != null && guests.TryGetValue(id, out var guest) && guest.Booked;

        public string BookJourney(string freshId, string origin, string homeSite)
        {
            if (!Rules.KnowsOrigin(origin) || string.IsNullOrWhiteSpace(homeSite) || string.IsNullOrWhiteSpace(freshId) || guests.ContainsKey(freshId))
                throw new ArgumentException("Invalid patron journey identity or origin.");
            // Sample only this settlement's absent regulars; active travellers never enter the away pool.
            Guest selected = null; int candidates = 0;
            foreach (var guest in away)
                if (guest.Origin == origin && guest.HomeSite == homeSite &&
                    SimulationRandom.NextUnit(ref randomState) * ++candidates < 1) selected = guest;
            if (selected != null && SimulationRandom.NextUnit(ref randomState) < Rules.ReturnChance(selected.Favor))
            { RemoveAway(selected); selected.Booked = true; return selected.Id; }
            guests.Add(freshId, new Guest { Id = freshId, Origin = origin, HomeSite = homeSite, Booked = true,
                Favorite = Rules.Favorite(SimulationRandom.NextUnit(ref randomState)) });
            return freshId;
        }
        public bool BeginJourneyVisit(string id)
        {
            if (!IsJourneyBooked(id) || guests[id].Visiting || guests[id].Visits == int.MaxValue) return false;
            var guest = guests[id]; guest.Visiting = true; guest.Visits++;
            if (guest.Offer) offers.Add(id);
            return true;
        }
        public void CompleteJourney(string id, Func<string, bool> tryForgetAway)
        {
            if (!IsJourneyBooked(id) || guests[id].Visiting) throw new InvalidOperationException("Patron journey is not ready to finish: " + id);
            if (tryForgetAway == null) throw new ArgumentNullException(nameof(tryForgetAway));
            if (protectedOnce.Count > 0 && (recent.Count >= Rules.RecentCapacity || protectedOnce.Count >= Rules.RecentCapacity)) TryReclaim(protectedOnce.First, tryForgetAway);
            for (int checks = 0; recent.Count >= Rules.RecentCapacity && checks < 8; checks++) TryReclaim(recent.First, tryForgetAway);
            var guest = guests[id]; guest.Booked = false;
            guest.AwayIndex = away.Count; away.Add(guest);
            // Retention is bounded by the same capacity policy as ordinary visits. Returning travellers are now reclaimable.
            if (guest.MayExpire) guest.RetentionNode = recent.AddLast(guest);
            else if (guest.Visits <= 1 && guest.Favor == 0) guest.RetentionNode = protectedOnce.AddLast(guest);
        }

        public bool TryRead(string id, out PatronView view)
        {
            if (id != null && guests.TryGetValue(id, out var guest)) { view = guest.View; return true; }
            view = default;
            return false;
        }

        public bool HasOffer(string id) => id != null && guests.TryGetValue(id, out var guest) && guest.Visiting && guest.Offer;

        public bool TryDefer(string id)
        {
            if (!HasOffer(id)) return false;
            guests[id].Offer = false;
            guests[id].Deferred = true;
            guests[id].PreviouslyDeclined = true;
            offers.Remove(id);
            return true;
        }

        public string ChooseIdentity(string freshId)
        {
            if (away.Count > 0)
            {
                int slot = (int)(SimulationRandom.NextUnit(ref randomState) * away.Count);
                var candidate = away[slot];
                if (SimulationRandom.NextUnit(ref randomState) < Rules.ReturnChance(candidate.Favor))
                {
                    RemoveAway(candidate);
                    candidate.Visiting = true;
                    candidate.Visits++;
                    if (candidate.Offer) offers.Add(candidate.Id);
                    return candidate.Id;
                }
            }
            AddVisitor(freshId);
            return freshId;
        }

        private void AddVisitor(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || !guests.TryAdd(id, new Guest
                { Id = id, Origin = Rules.Origin(SimulationRandom.NextUnit(ref randomState)), Favorite = Rules.Favorite(SimulationRandom.NextUnit(ref randomState)), Visits = 1, Visiting = true }))
                throw new ArgumentException("Invalid new patron identity: " + id);
        }

        // Tills can split a basket. Credit service and the first favorite separately; roll once per visit.
        public bool Served(string id, IReadOnlyList<string> items, out bool firstService)
        {
            var guest = guests[id];
            if (!guest.Visiting || items == null || items.Count == 0) throw new InvalidOperationException("Service requires a visiting patron and a completed purchase.");
            firstService = !guest.Served;
            double gain = firstService ? Rules.FavorPerPurchase : 0;
            if (!guest.ServedFavorite && guest.Favorite != null)
                for (int i = 0; i < items.Count; i++)
                    if (items[i] == guest.Favorite)
                    {
                        guest.ServedFavorite = true;
                        gain += Rules.FavoriteBonus;
                        break;
                    }
            guest.Served = true;
            guest.Favor = Math.Min(double.MaxValue, guest.Favor + gain);
            return TryInvite(guest);
        }

        public bool HasCompletedExperience(string id, string experienceId) =>
            id != null && experienceId != null && guests.TryGetValue(id, out var guest) && guest.Visiting &&
            guest.CompletedExperiences.Contains(experienceId);

        public bool TryCompleteExperience(string id, string experienceId, double favorGain)
        {
            if (id == null || string.IsNullOrWhiteSpace(experienceId) || !double.IsFinite(favorGain) || favorGain < 0 ||
                !guests.TryGetValue(id, out var guest) || !guest.Visiting || !guest.CompletedExperiences.Add(experienceId)) return false;
            guest.Favor = Math.Min(double.MaxValue, guest.Favor + favorGain);
            TryInvite(guest);
            return true;
        }

        private bool TryInvite(Guest guest)
        {
            if (guest.Offer || guest.Deferred || guest.RolledOffer || guest.Favor < Rules.OfferThreshold) return false;
            guest.RolledOffer = true;
            if (SimulationRandom.NextUnit(ref randomState) >= Rules.OfferChance) return false;
            guest.Offer = true;
            offers.Add(guest.Id);
            return true;
        }

        public bool Depart(string id, Func<string, bool> tryForgetAway, Predicate<string> protectUnserved)
        {
            var guest = guests[id];
            if (!guest.Visiting) throw new InvalidOperationException("This patron has already left.");
            guest.CompletedExperiences.Clear();
            if (guest.Booked)
            {
                guest.Visiting = false; guest.Served = false; guest.ServedFavorite = false;
                guest.RolledOffer = false; guest.Deferred = false;
                if (guest.Offer) offers.Remove(id);
                return true;
            }
            // A witness record or injury may have cleared since the last capacity check.
            // Recheck at most one previously protected identity per departure, before adding new candidates.
            if (protectedOnce.Count > 0 && (recent.Count >= Rules.RecentCapacity || protectedOnce.Count >= Rules.RecentCapacity))
                TryReclaim(protectedOnce.First, tryForgetAway);
            if (guest.Favor == 0 && guest.Visits == 1 && !protectUnserved(id)) { guests.Remove(id); return false; }
            guest.Visiting = false;
            guest.Served = false;
            guest.ServedFavorite = false;
            guest.RolledOffer = false;
            guest.Deferred = false;
            if (guest.Offer) offers.Remove(id);
            if (guest.MayExpire)
            {
                // Old saves can exceed the current limit. Spread their catch-up over further departures.
                const int maxChecksPerDeparture = 8;
                for (int checks = 0; recent.Count >= Rules.RecentCapacity && checks < maxChecksPerDeparture; checks++)
                    TryReclaim(recent.First, tryForgetAway);
                guest.RetentionNode = recent.AddLast(guest);
            }
            else if (guest.Visits == 1 && guest.Favor == 0) guest.RetentionNode = protectedOnce.AddLast(guest);
            guest.AwayIndex = away.Count;
            away.Add(guest);
            return true;
        }

        private void TryReclaim(LinkedListNode<Guest> node, Func<string, bool> tryForgetAway)
        {
            if (tryForgetAway(node.Value.Id))
            {
                RemoveAway(node.Value);
                guests.Remove(node.Value.Id);
                return;
            }
            node.List.Remove(node);
            protectedOnce.AddLast(node);
        }

        private void RemoveAway(Guest guest)
        {
            if (guest.RetentionNode != null)
            {
                guest.RetentionNode.List.Remove(guest.RetentionNode);
                guest.RetentionNode = null;
            }
            var last = away[away.Count - 1];
            away[guest.AwayIndex] = last;
            last.AwayIndex = guest.AwayIndex;
            away.RemoveAt(away.Count - 1);
        }

        public void Joined(string id)
        {
            if (!HasOffer(id)) throw new InvalidOperationException("No current invitation to accept.");
            offers.Remove(id);
            guests.Remove(id);
        }

        public PatronageSave Capture()
        {
            var rows = new PatronageSave.Patron[guests.Count];
            int index = 0;
            // Order only the expirable records. Restore can rebuild FIFO without a second saved list or timestamps.
            foreach (var guest in guests.Values) if (guest.RetentionNode == null) Write(guest);
            foreach (var guest in protectedOnce) Write(guest);
            foreach (var guest in recent) Write(guest);
            return new PatronageSave { patrons = rows, randomState = randomState };

            void Write(Guest guest) =>
                rows[index++] = new PatronageSave.Patron { id = guest.Id, origin = guest.Origin, favorite = guest.Favorite, visits = guest.Visits,
                    favor = guest.Favor, visiting = guest.Visiting, served = guest.Served, offer = guest.Offer, deferred = guest.Deferred,
                    servedFavorite = guest.ServedFavorite, rolledOffer = guest.RolledOffer, previouslyDeclined = guest.PreviouslyDeclined,
                    homeSite = guest.HomeSite, booked = guest.Booked,
                    completedExperiences = new List<string>(guest.CompletedExperiences).ToArray() };
        }

        public void Restore(PatronageSave saved)
        {
            if (saved?.patrons == null || saved.randomState == 0) throw new ArgumentException("Missing patronage record.");
            randomState = saved.randomState;
            awaitingVisit = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in saved.patrons)
            {
                string favorite = string.IsNullOrEmpty(row?.favorite) ? null : row.favorite;
                if (row == null || string.IsNullOrWhiteSpace(row.id) || !IsValidBackground(row.origin, favorite) ||
                    row.visits < 0 || (row.visits == 0 && (row.visiting || row.favor != 0 || !row.booked && string.IsNullOrWhiteSpace(row.homeSite))) ||
                    (row.booked && string.IsNullOrWhiteSpace(row.homeSite)) || !double.IsFinite(row.favor) || row.favor < 0 ||
                    (row.servedFavorite && (!row.served || favorite == null)) ||
                    (row.rolledOffer && !row.served && (row.completedExperiences == null || row.completedExperiences.Length == 0)) ||
                    (!row.visiting && (row.served || row.deferred)) || (row.deferred && row.offer) ||
                    ((row.served || row.offer || row.deferred) && row.favor <= 0))
                    throw new ArgumentException("Invalid patronage record for " + row?.id);
                var guest = new Guest { Id = row.id, Origin = row.origin, Favorite = favorite, Visits = row.visits, Favor = row.favor,
                    Visiting = row.visiting, Served = row.served, Offer = row.offer, Deferred = row.deferred,
                    ServedFavorite = row.servedFavorite, RolledOffer = row.rolledOffer, PreviouslyDeclined = row.previouslyDeclined || row.deferred,
                    Booked = row.booked, HomeSite = string.IsNullOrEmpty(row.homeSite) ? null : row.homeSite };
                if (row.completedExperiences != null)
                    foreach (string experience in row.completedExperiences)
                        if (!row.visiting || string.IsNullOrWhiteSpace(experience) || !guest.CompletedExperiences.Add(experience))
                            throw new ArgumentException("Invalid or duplicate completed patron experience: " + row.id);
                if (!guests.TryAdd(row.id, guest)) throw new ArgumentException("Duplicate patron: " + row.id);
                if (guest.Visiting)
                {
                    awaitingVisit.Add(row.id);
                    if (guest.Offer) offers.Add(guest.Id);
                }
                else if (!guest.Booked)
                {
                    guest.AwayIndex = away.Count;
                    away.Add(guest);
                    if (guest.MayExpire) guest.RetentionNode = recent.AddLast(guest);
                    else if (guest.Visits <= 1 && guest.Favor == 0) guest.RetentionNode = protectedOnce.AddLast(guest);
                }
            }
        }

        public void ResumeVisit(string id, bool legacy)
        {
            if (legacy) { AddVisitor(id); return; }
            if (awaitingVisit == null || !awaitingVisit.Remove(id)) throw new ArgumentException("Shopper missing matching patron: " + id);
        }

        public void ValidateVisits()
        {
            if (awaitingVisit?.Count > 0) throw new ArgumentException("A saved visiting patron was missing from the shop.");
            awaitingVisit = null;
        }
    }
}
