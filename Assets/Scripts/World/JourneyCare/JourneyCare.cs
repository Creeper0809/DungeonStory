using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Travel;

namespace DungeonStory.World.JourneyCare
{
    public sealed partial class JourneyCare : IJourneyCare
    {
        private ItemInstances individualItems;
        private Func<string, (string Site, int X, int Y)?> localPosition;
        public void BindIndividualItems(ItemInstances items, Func<string, (string Site, int X, int Y)?> localPosition)
        {
            if (individualItems != null || personal.Count != 0 || items == null || localPosition == null) throw new InvalidOperationException("Journey item storage already bound or missing.");
            individualItems = items; this.localPosition = localPosition;
        }
        private static string PackContainer(string actor) => "journey-supply:" + actor;
        private void BindPack(StockInventory stock, string actor, SavedStockLot[] food)
        {
            individualItems?.RegisterContainer(PackContainer(actor), stock);
            bindStorage?.Invoke(stock, actor, food);
        }
        private bool RetirePack(string actor, StockInventory stock) =>
            (individualItems == null || individualItems.TryRetireContainer(PackContainer(actor))) && stock.TryRetire();
        private readonly TravelParties travel;
        private readonly IJourneyCareCharacters characters;
        private readonly Func<string, int> mass;
        private readonly Predicate<string> acceptsItem;
        private readonly Func<bool> acceptsCommands;
        private readonly Action<StockInventory, string, SavedStockLot[]> bindStorage;
        private readonly Dictionary<string, JourneyCareDefinition> definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PersonalPack> personal = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Camp> camps = new(StringComparer.Ordinal);
        private readonly Dictionary<string, double> checks = new(StringComparer.Ordinal);
        private readonly List<TravelPartyView> parties = new();
        private readonly List<string> recipients = new(), donors = new(), removed = new();
        private readonly List<string> clinicians = new();
        private uint random = 0x14c98ab1;
        public IReadOnlyList<JourneyCareDefinition> Definitions { get; private set; } = Array.Empty<JourneyCareDefinition>();

        public JourneyCare(TravelParties travel, IJourneyCareCharacters characters, Func<string, int> mass,
            Predicate<string> acceptsItem, Func<bool> acceptsCommands, Action<StockInventory, string, SavedStockLot[]> bindStorage = null)
        { this.travel = travel; this.characters = characters; this.mass = mass; this.acceptsItem = acceptsItem; this.acceptsCommands = acceptsCommands; this.bindStorage = bindStorage; }

        public void Configure(IReadOnlyList<JourneyCareDefinition> profiles)
        {
            if (camps.Count != 0 || personal.Count != 0 || profiles == null) throw new InvalidOperationException("Journey care is active.");
            var staged = new Dictionary<string, JourneyCareDefinition>(StringComparer.Ordinal);
            var copy = new JourneyCareDefinition[profiles.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                var row = profiles[i];
                if (row == null || !staged.TryAdd(row.PartyDefinition, row)) throw new ArgumentException("Duplicate journey care profile.");
                var starting = new StockInventory(row.PersonalCapacity, null, acceptsItem, mass);
                foreach (var supply in row.Supplies)
                {
                    if (!acceptsItem(supply.Item)) throw new ArgumentException("Unregistered journey item: " + supply.Item);
                    if (supply.UnitsPerPerson > 0 && !starting.TryAdd(supply.Item, supply.UnitsPerPerson)) throw new ArgumentException("Starting supplies exceed the journey pack capacity.");
                }
                copy[i] = row;
            }
            definitions.Clear(); foreach (var row in staged) definitions.Add(row.Key, row.Value);
            Definitions = Array.AsReadOnly(copy);
        }

        private ITravelPack ReadPack(string actor)
        {
            if (characters.IsResident(actor)) return characters.TryReadResidentPack(actor, out var pack) ? pack : null;
            return personal.TryGetValue(actor, out var owned) ? owned : null;
        }
        private void Welcome(TravelPartyView party, JourneyCareDefinition definition)
        {
            foreach (var id in party.Members)
            {
                if (characters.IsResident(id) || personal.ContainsKey(id)) continue;
                var pack = new PersonalPack(definition?.PersonalCapacity ?? party.Definition.PersonalCapacity, acceptsItem, mass, id, characters.CarryingFactor);
                BindPack(pack.Stock, id, null);
                foreach (var supply in definition?.Supplies ?? Array.Empty<JourneySupply>())
                    if (supply.UnitsPerPerson > 0 && !pack.Stock.TryAdd(supply.Item, supply.UnitsPerPerson))
                        throw new ArgumentException("Starting journey supplies exceed personal capacity: " + id);
                personal.Add(id, pack);
            }
        }
        private static bool IncludeIndividual(ref InventoryAllowance allowance, string item, int count)
        { for (int i=0;i<count;i++) if(!allowance.TryIncludeInstance(item))return false;return true; }
        private bool Interrupted(TravelPartyView party)
        {
            if (party.Held || party.IsCaptive || party.Following != null) return true;
            foreach (var member in party.Members) if (characters.IsDeployed(member)) return true;
            return false;
        }
        private void CollectPeople(TravelPartyView carrier)
        {
            recipients.Clear(); donors.Clear();
            foreach (var id in carrier.Members) { recipients.Add(id); donors.Add(id); }
            foreach (var party in parties)
                if (party.Following == carrier.Id)
                    foreach (var id in party.Members) { recipients.Add(id); donors.Add(id); }
        }
        public void Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            parties.Clear(); travel.CollectParties(parties);
            foreach (var party in parties)
            {
                definitions.TryGetValue(party.Definition.Id, out var definition);
                Welcome(party, definition);
                if (definition == null) continue;
                if (Interrupted(party)) { if (camps.ContainsKey(party.Id)) EndCamp(party.Id, "야영을 중단했다."); continue; }
                CollectPeople(party);
                bool scan = !checks.TryGetValue(party.Id, out var wait) || wait <= seconds + 1e-9;
                checks[party.Id] = scan ? definition.CheckSeconds : wait - seconds;
                if (scan)
                {
                    foreach (var supply in definition.Supplies)
                    {
                        if (supply.Procedure != null) continue;
                        int donorIndex = 0;
                        foreach (var patient in recipients)
                        {
                            if (!characters.NeedsServing(patient, supply.Item)) continue;
                            var own = ReadPack(patient);
                            if (own != null && own.Available(supply.Item) > 0 && characters.TryServe(patient, own, supply.Item)) continue;
                            while (donorIndex < donors.Count)
                            {
                                var pack = ReadPack(donors[donorIndex]);
                                if (pack != null && pack.Available(supply.Item) > 0 && characters.TryServe(patient, pack, supply.Item)) break;
                                donorIndex++;
                            }
                        }
                    }
                    if (!camps.ContainsKey(party.Id) && definition.AutomaticCamp)
                        foreach (var id in recipients)
                            if (characters.SelectRest(id, false) != null) { BeginCamp(party, false, out _); break; }
                }
                if (!camps.TryGetValue(party.Id, out var camp)) continue;
                AdvanceCamp(party, definition, camp, seconds, scan);
            }
            // Removed missions no longer keep timers or active claims. A normal departing NPC takes its personal bag out of the world.
            removed.Clear();
            foreach (var row in camps) if (!HasParty(row.Key)) removed.Add(row.Key);
            foreach (var id in removed) EndCamp(id, null);
            removed.Clear(); foreach (var row in checks) if (!HasParty(row.Key)) removed.Add(row.Key);
            foreach (var id in removed) checks.Remove(id);
            removed.Clear(); foreach (var row in personal) if (!characters.Exists(row.Key)) removed.Add(row.Key);
            foreach (var id in removed)
            {
                if (!RetirePack(id, personal[id].Stock)) throw new InvalidOperationException("Departed traveller still owns supply reservations.");
                personal.Remove(id);
            }
        }
        private bool HasParty(string id) { foreach (var party in parties) if (party.Id == id) return true; return false; }

        // Execution ports used only by world composition while the same traveller is in a shop.
        public InventoryAllowance? PurchaseAllowance(string actor) => personal.TryGetValue(actor, out var pack)
            ? pack.Stock.RemainingLoad(characters.CarryingFactor(actor)) : (InventoryAllowance?)null;
        public void RestoreUnassistedVisitorPack(string actor, string partyDefinition)
        {
            if (personal.ContainsKey(actor) || definitions.ContainsKey(partyDefinition)) return;
            if (!characters.Exists(actor) || characters.IsResident(actor) || !travel.TryReadDefinition(partyDefinition, out var definition))
                throw new ArgumentException("Unknown returning customer's pack owner: " + actor);
            var pack = new PersonalPack(definition.PersonalCapacity, acceptsItem, mass, actor, characters.CarryingFactor);
            BindPack(pack.Stock, actor, Array.Empty<SavedStockLot>()); personal.Add(actor, pack);
        }
        public bool ReceivePurchases(string actor, StockInventory purchases, bool returning)
        {
            if (!personal.TryGetValue(actor, out var pack))
            {
                if (returning) throw new InvalidOperationException("Returning customer has no personal pack: " + actor);
                return true; // A local visitor leaves the simulated world.
            }
            var contents = purchases.Snapshot;
            var identities = new List<ItemInstanceView>();
            purchases.CollectIndividualItems(identities);
            // These are already-owned goods. Injury may reduce new pickup allowance while a rescuer carries the owner out.
            var allowance = pack.Stock.RemainingLoad();
            for (int i = 0; i < contents.StackCount; i++)
            {
                var row = contents.GetStack(i);
                if (row.Available != row.Usable || purchases.Available(row.Item, StockUse.Disposal) != row.Count - row.Usable ||
                    !allowance.TryInclude(row.Item, row.Count)) return false;
            }
            foreach (var identity in identities)
                if (individualItems == null || identity.Reserved || !allowance.TryIncludeInstance(identity.Item)) return false;
            var claims = new List<ItemInstanceReservation>(identities.Count);
            try
            {
                foreach (var identity in identities)
                {
                    if (!individualItems.TryReserve(identity.Id, "receive-purchases:" + actor, PackContainer(actor), out var claim,
                        use: identity.Spoiled ? StockUse.Disposal : StockUse.Usable)) return false;
                    claims.Add(claim);
                }
                for (int i = 0; i < contents.StackCount; i++)
                {
                    var row = contents.GetStack(i);
                    if (row.Usable > 0 && !purchases.Transfers.TryTransferProductTo(pack.Stock.Transfers, row.Item, row.Usable) ||
                        row.Count > row.Usable && !purchases.TryTransferTo(pack.Stock, row.Item, row.Count - row.Usable, use: StockUse.Disposal))
                        throw new InvalidOperationException("Validated returning purchases could not be transferred: " + actor);
                }
                foreach (var claim in claims)
                    if (!claim.TransferTo(PackContainer(actor)))
                        throw new InvalidOperationException("Reserved individual purchase could not be transferred: " + actor);
                return true;
            }
            finally
            {
                foreach (var claim in claims)
                    if (!claim.Release()) throw new InvalidOperationException("Lost individual purchase transfer claim.");
            }
        }

        private bool BeginCamp(TravelPartyView party, bool force, out string reason)
        {
            if (camps.ContainsKey(party.Id) || !definitions.ContainsKey(party.Definition.Id) || Interrupted(party)) { reason = "이 부대는 지금 야영할 수 없습니다."; return false; }
            if (!travel.TryRest(party.Id, out reason)) return false;
            var camp = new Camp();
            foreach (var member in party.Members) AddSleeper(camp, member, force);
            foreach (var follower in parties) if (follower.Following == party.Id) foreach (var member in follower.Members) AddSleeper(camp, member, force);
            camps.Add(party.Id, camp);
            foreach (var member in party.Members) characters.Record(member, "원정 중 야영을 시작했다.");
            return true;
        }
        private void AddSleeper(Camp camp, string member, bool force)
        { var activity = characters.SelectRest(member, force); if (activity != null) camp.Sleepers.Add(member, new Sleeper(activity)); }

        private void AdvanceCamp(TravelPartyView party, JourneyCareDefinition definition, Camp camp, double seconds, bool scan)
        {
            if (scan && camp.Treatment == null) StartTreatment(party, definition, camp);
            bool clinicianBusy = camp.Treatment != null;
            if (camp.Treatment != null && !camp.Treatment.Advance(seconds, ref random)) { camp.Treatment.End(); camp.Treatment = null; }
            bool sleeping = false;
            foreach (var row in camp.Sleepers)
            {
                var sleeper = row.Value;
                if (sleeper.Done) continue;
                if (clinicianBusy && row.Key == camp.Clinician) { sleeping = true; continue; }
                if (!characters.AdvanceRest(row.Key, sleeper.Activity, seconds * definition.RestEfficiency, ref sleeper.Elapsed, out bool done))
                { EndCamp(party.Id, "수면을 이어갈 수 없어 야영을 중단했다."); return; }
                sleeper.Done = done; sleeping |= !done;
                if (done) characters.Record(row.Key, "야영에서 수면을 마쳤다.");
            }
            if (!sleeping && camp.Treatment == null && scan) EndCamp(party.Id, "야영을 마치고 이동을 재개했다.");
        }
        private void StartTreatment(TravelPartyView party, JourneyCareDefinition definition, Camp camp)
        {
            foreach (var supply in definition.Supplies)
            {
                if (supply.Procedure == null) continue;
                clinicians.Clear();
                foreach (var member in party.Members) if (characters.CanTreat(member, supply.Procedure)) clinicians.Add(member);
                if (clinicians.Count == 0) continue;
                foreach (var patient in recipients)
                {
                    if (!characters.NeedsTreatment(patient, supply.Procedure)) continue;
                    bool tried = false;
                    foreach (var clinician in clinicians)
                    {
                        if (clinician == patient) continue;
                        tried = true;
                        foreach (var donor in donors)
                        {
                            var pack = ReadPack(donor);
                            if (pack == null || pack.Available(supply.Item) == 0) continue;
                            camp.Treatment = characters.TryBeginTreatment(clinician, patient, pack, supply.Procedure);
                            if (camp.Treatment == null) continue;
                            camp.Clinician = clinician; return;
                        }
                        break;
                    }
                    // Every eligible operator uses the same procedure/material claim; another patient cannot create missing stock.
                    if (tried) break;
                }
            }
        }
        public bool TryCamp(string party, out string reason)
        {
            if (!acceptsCommands() || !travel.TryRead(party, out var view)) { reason = "야영할 부대가 없습니다."; return false; }
            parties.Clear(); travel.CollectParties(parties); return BeginCamp(view, true, out reason);
        }
        public bool TryResume(string party, out string reason)
        {
            if (!acceptsCommands() || party == null || !camps.ContainsKey(party)) { reason = "야영 중인 부대가 없습니다."; return false; }
            EndCamp(party, "야영을 끝내고 이동을 재개했다."); reason = null; return true;
        }
        private void EndCamp(string party, string detail)
        {
            if (!camps.Remove(party, out var camp)) return;
            camp.Treatment?.End();
            if (travel.TryRead(party, out var view))
            {
                if (view.Resting && !travel.TryEndRest(party, out var reason)) throw new InvalidOperationException(reason);
                if (detail != null) foreach (var id in view.Members) characters.Record(id, detail);
            }
        }
        public bool TryRead(string party, out JourneyCareView view)
        {
            view = default;
            if (!travel.TryRead(party, out var current)) return false;
            parties.Clear(); travel.CollectParties(parties); CollectPeople(current);
            var total = new Dictionary<string, int>(StringComparer.Ordinal);
            if (definitions.TryGetValue(current.Definition.Id, out var definition))
                foreach (var supply in definition.Supplies)
                { int count = 0; foreach (var id in donors) count += ReadPack(id)?.Available(supply.Item) ?? 0; total.Add(supply.Item, count); }
            var items = new InventoryStack[total.Count]; int index = 0;
            foreach (var row in total) items[index++] = new(row.Key, row.Value);
            camps.TryGetValue(party, out var camp); int sleepers = 0;
            if (camp != null) foreach (var sleeper in camp.Sleepers.Values) if (!sleeper.Done) sleepers++;
            view = new(party, camp != null, sleepers, camp?.Treatment != null, items); return true;
        }
        public bool CanUnloadPersonalPack(string actor, Func<string, int, bool> canReceive)
        {
            if (!personal.TryGetValue(actor, out var pack)) return true;
            var view = pack.Stock.Snapshot;
            if (view.IndividualCount > 0)
            {
                if (individualItems == null || localPosition?.Invoke(actor) == null) return false;
                var identities = new List<ItemInstanceView>();
                pack.Stock.CollectIndividualItems(identities);
                foreach (var identity in identities) if (identity.Reserved) return false;
            }
            for (int i = 0; i < view.StackCount; i++)
            {
                var row = view.GetStack(i);
                if (row.Available != row.Usable || pack.Stock.Available(row.Item, StockUse.Disposal) != row.Count - row.Usable ||
                    !canReceive(row.Item, row.Count)) return false;
            }
            return true;
        }
        public bool UnloadPersonalPack(string actor, Func<string, int, StockReservation, bool> receive)
        {
            if (!personal.TryGetValue(actor, out var pack)) return true;
            var view = pack.Stock.Snapshot;
            var identities = new List<ItemInstanceView>();
            pack.Stock.CollectIndividualItems(identities);
            var position = identities.Count > 0 ? localPosition?.Invoke(actor) : null;
            if (identities.Count > 0 && (individualItems == null || !position.HasValue)) return false;
            foreach (var identity in identities) if (identity.Reserved) return false;
            for (int i = 0; i < view.StackCount; i++)
            {
                var row = view.GetStack(i);
                if (row.Available != row.Usable || pack.Stock.Available(row.Item, StockUse.Disposal) != row.Count - row.Usable) return false;
            }
            var claims = new List<ItemInstanceReservation>(identities.Count);
            try
            {
                foreach (var identity in identities)
                {
                    if (!individualItems.TryReserve(identity.Id, "unload-purchases:" + actor, null, out var claim,
                        use: identity.Spoiled ? StockUse.Disposal : StockUse.Usable)) return false;
                    claims.Add(claim);
                }
                for (int i = 0; i < view.StackCount; i++)
                {
                    var row = view.GetStack(i);
                    if (!UnloadPersonalStock(pack.Stock, actor, row.Item, row.Usable, StockUse.Usable, receive) ||
                        !UnloadPersonalStock(pack.Stock, actor, row.Item, row.Count - row.Usable, StockUse.Disposal, receive)) return false;
                }
                foreach (var claim in claims)
                {
                    var cell = position.Value;
                    if (!claim.DropAt(cell.Site, cell.X, cell.Y)) return false;
                }
            }
            finally
            {
                foreach (var claim in claims)
                    if (!claim.Release()) throw new InvalidOperationException("Lost unloaded purchase claim.");
            }
            if (pack.Stock.Total != 0) throw new InvalidOperationException("Unloaded personal pack still owns items.");
            if (!RetirePack(actor, pack.Stock)) throw new InvalidOperationException("Unloaded personal pack still owns reservations.");
            personal.Remove(actor); return true;
        }
        private static bool UnloadPersonalStock(StockInventory stock, string actor, string item, int units, StockUse use,
            Func<string, int, StockReservation, bool> receive)
        {
            if (units == 0) return true;
            if (!stock.TryReserve(actor, item, units, use, out var claim)) return false;
            if (!receive(item, units, claim))
            { if (!claim.Release()) throw new InvalidOperationException("Lost personal supply claim."); return false; }
            if (claim.State != StockReservationState.Closed) throw new InvalidOperationException("Personal supply unload did not transfer its stock.");
            return true;
        }

        private sealed class Camp
        { internal readonly Dictionary<string, Sleeper> Sleepers = new(StringComparer.Ordinal); internal IJourneyTreatment Treatment; internal string Clinician; }
        private sealed class Sleeper
        { internal readonly string Activity; internal double Elapsed; internal bool Done; internal Sleeper(string activity) => Activity = activity; }
        private sealed class PersonalPack : ITravelPack
        {
            internal readonly StockInventory Stock;
            private readonly string actor;
            private readonly Func<string, double> carryingFactor;
            internal PersonalPack(int capacity, Predicate<string> accepts, Func<string, int> mass, string actor, Func<string, double> carryingFactor, StockInventory restored = null)
            { Stock = restored ?? new(capacity, null, accepts, mass); this.actor = actor; this.carryingFactor = carryingFactor; }
            public int Available(string item) => Stock.ProductAvailable(item);
            public int FreeUnits(string item) => Stock.FreeProductUnits(item, carryingFactor(actor));
            public bool TryReceive(StockInventory.TransferPort source, string item, int units) => source.TryTransferProductTo(Stock.Transfers, item, units, carryingFactor(actor));
            public bool TryGiveTo(StockInventory.TransferPort destination, string item, int units) => Stock.Transfers.TryTransferProductTo(destination, item, units);
            public bool TryReserve(string owner, string item, int units, out StockReservation claim) => Stock.TryReserve(owner, item, units, out claim);
        }
    }
}
