using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Runtime
{
    // Connects physical armories to the existing non-resident journey lifecycle.
    internal sealed class FortSupplyTransport : IFortSupplyTransport
    {
        private readonly ItemInstances items;
        private readonly JourneyPopulation people;
        private readonly TravelParties travel;
        private readonly Action<string, int> ensureBag;
        private readonly Func<string, double> carrying;

        internal FortSupplyTransport(ItemInstances items, JourneyPopulation people, TravelParties travel,
            Action<string, int> ensureBag, Func<string, double> carrying)
        {
            this.items = items ?? throw new ArgumentNullException(nameof(items));
            this.people = people ?? throw new ArgumentNullException(nameof(people));
            this.travel = travel ?? throw new ArgumentNullException(nameof(travel));
            this.ensureBag = ensureBag ?? throw new ArgumentNullException(nameof(ensureBag));
            this.carrying = carrying ?? throw new ArgumentNullException(nameof(carrying));
        }
        private static string Depot(string site) => "fort-armory:" + site;
        private static string Owner(string party) => "fort-supply:" + party;

        public bool TryDispatch(FortSupplyRouteDefinition route, string identity, HexCoord from, HexCoord to,
            out string party, out string reason)
        {
            party = null;
            var stock = new List<ItemInstanceView>();
            items.Collect(Depot(route.Source), stock);
            var selected = new List<string>();
            foreach (var item in stock)
                if (item.Item == route.Item && item.Condition > 0 && !item.Reserved)
                { selected.Add(item.Id); if (selected.Count == route.Units) break; }
            if (selected.Count != route.Units || !items.HasContainer(Depot(route.Destination)))
            { reason = "보급할 실제 무기 또는 목적지 무기고가 없습니다."; return false; }
            if (!people.TryDepart(route.TravelDefinition, identity, 1, CharacterAllegiance.Hostile,
                Array.Empty<string>(), from, to, out var started, out reason, species: route.EscortSpecies)) return false;
            bool completed = false;
            try
            {
                if (!travel.TryRead(started, out var journey) || journey.Members.Count != 1)
                    throw new InvalidOperationException("Supply departure lost its travelling character.");
                string actor = journey.Members[0], bag = IndividualContainerKey.Character(actor), owner = Owner(started);
                ensureBag(actor, journey.Definition.PersonalCapacity);
                foreach (string id in selected)
                {
                    if (!items.TryReserve(id, owner, bag, out var loading, carrying(actor)))
                    { reason = "호송 인물의 운반 한도로 보급품을 확보할 수 없습니다."; return false; }
                    if (!loading.TransferTo(bag, carrying(actor)))
                    { reason = "확보한 보급품을 호송 가방으로 옮길 수 없습니다."; return false; }
                    if (!loading.Release()) throw new InvalidOperationException("Cannot release loaded supply item: " + id);
                    if (!items.TryReserve(id, owner, Depot(route.Destination), out _))
                    { reason = "목적지 무기고에 보급품을 받을 공간이 없습니다."; return false; }
                }
                completed = true; party = started; reason = null; return true;
            }
            finally
            {
                if (!completed) Rollback(route, started, selected, from);
            }
        }

        private void Rollback(FortSupplyRouteDefinition route, string party, List<string> selected, HexCoord from)
        {
            string owner = Owner(party), depot = Depot(route.Source);
            foreach (string id in selected)
                if (items.TryResumeReservation(id, owner, out var claim) && !claim.Release())
                    throw new InvalidOperationException("Cannot release refused supply reservation: " + id);
            foreach (string id in selected)
            {
                if (!items.TryRead(id, out var item)) throw new InvalidOperationException("Refused supply item disappeared: " + id);
                if (item.Container == depot) continue;
                if (!items.TryReserve(id, owner, depot, out var claim) || !claim.TransferTo(depot) || !claim.Release())
                    throw new InvalidOperationException("Cannot return refused physical supply: " + id);
            }
            if (!travel.TryRedirect(party, from, out var reason) || !people.TryEndJourney(party, out reason))
                throw new InvalidOperationException("Cannot end refused supply departure: " + reason);
        }

        private bool TryReadCargo(FortSupplyRouteDefinition route, string party, out TravelPartyView journey,
            out List<ItemInstanceReservation> claims, out string reason)
        {
            claims = null;
            if (!travel.TryRead(party, out journey) || journey.Definition.Id != route.TravelDefinition || journey.Members.Count != 1)
            { reason = "보급 경로의 실제 호송 인물이 없습니다."; return false; }
            var cargo = new List<ItemInstanceView>();
            items.Collect(IndividualContainerKey.Character(journey.Members[0]), cargo);
            if (cargo.Count != route.Units)
            { reason = "호송 가방의 실제 보급품 수량이 다릅니다."; return false; }
            var result = new List<ItemInstanceReservation>(cargo.Count);
            foreach (var item in cargo)
            {
                if (item.Item != route.Item || item.Condition <= 0 ||
                    !items.TryResumeReservation(item.Id, Owner(party), out var claim) || !claim.ExpectsDestination(Depot(route.Destination)))
                { reason = "실제 보급품의 종류·상태 또는 목적지 예약이 다릅니다."; return false; }
                result.Add(claim);
            }
            claims = result; reason = null; return true;
        }

        public bool TryDeliver(FortSupplyRouteDefinition route, string party, out string reason)
        {
            if (!TryReadCargo(route, party, out var journey, out var claims, out reason)) return false;
            if (!journey.Arrived || journey.Held || journey.Resting || journey.IsCaptive || journey.Following != null || journey.CaptureSite != null)
            { reason = "호송 부대가 보급품을 인계할 수 있는 도착 상태가 아닙니다."; return false; }
            // Every physical item already holds destination space; ordinary contention cannot reject this handoff.
            foreach (var claim in claims)
                if (!claim.TransferTo(Depot(route.Destination)) || !claim.Release())
                    throw new InvalidOperationException("Prepared physical supply delivery lost its destination reservation.");
            if (!people.TryEndJourney(party, out reason))
                throw new InvalidOperationException("Delivered supply character could not end its journey: " + reason);
            reason = null; return true;
        }

        public void ReleaseCaptured(string party)
        {
            if (!travel.TryRead(party, out var journey)) return;
            foreach (string actor in journey.Members)
            {
                var cargo = new List<ItemInstanceView>();
                items.Collect(IndividualContainerKey.Character(actor), cargo);
                foreach (var item in cargo)
                    if (items.TryResumeReservation(item.Id, Owner(party), out var claim) && !claim.Release())
                        throw new InvalidOperationException("Cannot release captured supply cargo: " + item.Id);
            }
        }

        public void ValidateRestored(FortSupplyRouteDefinition route, string party)
        {
            if (!TryReadCargo(route, party, out _, out _, out var reason))
                throw new ArgumentException("Invalid saved supply journey: " + reason);
        }
    }
}
