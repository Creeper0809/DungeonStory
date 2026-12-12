using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class WorldTravelMissionTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static GridWorld World()
        {
            var world = HexCampaignTests.NewGame(111);
            Assert.That(world.Facilities.TryPlaceForSetup("travel-store", "warehouse", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("travel-store", "wood", 6), Is.True);
            return world;
        }
        private static void Until(GridWorld world, Func<bool> ready)
        {
            for (int i = 0; i < 2400 && !ready(); i++) world.Tick(.1, Air);
            Assert.That(ready(), Is.True, "The actual mission must reach its destination or report a blocked state.");
        }
        [Test]
        public static void CaravanTravelsParksAndCancelsWithoutRecreatingItsPeopleOrTerms()
        {
            var world = World();
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(0, 0), out var reason), Is.True, reason);
            Assert.That(world.Trade.ActiveId, Is.Null);
            Assert.That(world.Trade.TryReadJourney(out var trip), Is.True);
            var id = trip.Party.Id; var members = trip.Party.Members.ToArray();
            Assert.That(trip.Phase, Is.EqualTo(CaravanJourneyPhase.Approaching));
            world.Tick(.5, Air); world = HexCampaignTests.Reload(world);
            Assert.That(world.Trade.TryReadJourney(out trip), Is.True);
            Assert.That(trip.Party.Id, Is.EqualTo(id)); Assert.That(trip.Party.Members, Is.EqualTo(members));
            Until(world, () => world.Trade.ActiveId != null);
            Assert.That(world.Trade.ActiveId, Is.EqualTo(CaravanTradeTests.Caravan));
            Assert.That(world.Trade.Available("ore", TradeDirection.Buy), Is.EqualTo(8));
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Trade.TryReadJourney(out trip), Is.True); Assert.That(trip.Party.Held, Is.True);
            Assert.That(trip.Party.Members, Is.EqualTo(members));
            Assert.That(world.Trade.TryDepart(out reason), Is.True, reason);
            world = HexCampaignTests.Reload(world);
            world.Tick(.1, Air); world = HexCampaignTests.Reload(world);
            Assert.That(world.Trade.TryReadJourney(out trip), Is.True); Assert.That(trip.Phase, Is.EqualTo(CaravanJourneyPhase.Returning));
            Until(world, () => !world.Trade.TryReadJourney(out _));
            var save = world.CaptureCheckpoint(false);
            Assert.That(save.travel.parties.Any(p => p.id == id), Is.False);
            Assert.That(save.fortBodies.Any(body => members.Contains(body.id)), Is.False);
            Assert.That(world.Trade.ActiveId, Is.Null); Assert.That(world.Trade.Balance, Is.Zero);
            world = HexCampaignTests.Reload(world);
        }
        [Test]
        public static void CancelBeforeArrivalReturnsTheSameGroupAndReleasesItsMembership()
        {
            var world = World();
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(0, 0), out var reason), Is.True, reason);
            world.Tick(.5, Air);
            Assert.That(world.Trade.TryReadJourney(out var trip), Is.True); string id = trip.Party.Id;
            Assert.That(world.Trade.TryDepart(out reason), Is.True, reason);
            world = HexCampaignTests.Reload(world); world.Tick(.1, Air);
            world = HexCampaignTests.Reload(world);
            Until(world, () => !world.Trade.TryReadJourney(out _));
            Assert.That(world.Trade.ActiveId, Is.Null); Assert.That(world.CaptureCheckpoint(false).travel.parties.Any(p => p.id == id), Is.False);
        }
        [Test]
        public static void CancelUnhandedShipmentPreservesCargoAndQuotesDuringReturnSave()
        {
            var world = World();
            Assert.That(world.Facilities.TryDepositItem("travel-store", "ingot", 4), Is.True);
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(0, 0), out var reason), Is.True, reason);
            Until(world, () => world.Trade.ActiveId != null);
            Assert.That(world.Trade.TrySell("ingot", 4, "travel-store", out reason), Is.True, reason);
            Assert.That(world.Trade.Available("ingot", TradeDirection.Sell), Is.EqualTo(6));
            Assert.That(world.Trade.TryDepart(out reason), Is.True, reason);
            Assert.That(world.Trade.Pending("ingot"), Is.Zero);
            Assert.That(world.Trade.Available("ingot", TradeDirection.Sell), Is.EqualTo(10));
            Assert.That(world.Trade.Balance, Is.Zero);
            world = HexCampaignTests.Reload(world); world.Tick(.1, Air); world = HexCampaignTests.Reload(world);
            Assert.That(world.Trade.TryReadJourney(out var journey), Is.True);
            Assert.That(journey.Phase, Is.EqualTo(CaravanJourneyPhase.Returning));
            Assert.That(world.Trade.Available("ingot", TradeDirection.Sell), Is.EqualTo(10));
        }
        [Test]
        public static void RaidMarchReloadAndSequentialAdmissionPreserveTheOriginalBodies()
        {
            var world = World();
            Assert.That(world.Defense.TryPlanRaid("warehouse-raid", "travel-store", "invader:scout", new CellCoord(0, 0), 3, 2, 1, out var reason), Is.True, reason);
            world.Tick(1.1, Air);
            Assert.That(world.Defense.Entered, Is.Zero); Assert.That(world.Defense.RaidInProgress, Is.False); Assert.That(world.Shops.IsEvacuating, Is.False);
            var saved = world.CaptureCheckpoint(false);
            var party = saved.travel.parties.Single(p => p.definition == "raid-march");
            var people = party.members.ToArray();
            Assert.That(people.Length, Is.EqualTo(3)); Assert.That(saved.fortBodies.Count(p => people.Contains(p.id)), Is.EqualTo(3));
            world = HexCampaignTests.Reload(world);
            Until(world, () => world.Defense.Entered == 1);
            Assert.That(world.Defense.ReadInvader(0).CharacterId, Is.EqualTo(people[0]));
            Assert.That(world.Shops.IsEvacuating, Is.True); Assert.That(world.Defense.RaidInProgress, Is.True);
            var afterFirst = world.CaptureCheckpoint(false);
            Assert.That(afterFirst.travel.parties.Single(p => p.id == party.id).members, Is.EqualTo(people.Skip(1)));
            world = HexCampaignTests.Reload(world);
            Until(world, () => world.Defense.Entered == 3);
            Assert.That(world.CaptureCheckpoint(false).travel.parties.Any(p => p.id == party.id), Is.False);
            var ids = Enumerable.Range(0, world.Defense.ActiveCount).Select(i => world.Defense.ReadInvader(i).CharacterId).ToArray();
            Assert.That(ids.All(people.Contains), Is.True);
            world = HexCampaignTests.Reload(world);
            Until(world, () => !world.Defense.RaidInProgress);
            Assert.That(world.Defense.Entered, Is.EqualTo(3));
        }
    }
}
