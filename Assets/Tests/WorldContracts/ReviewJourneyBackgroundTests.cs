using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewJourneyBackgroundTests
    {
        private static GridWorld CaravanWorld()
        {
            var world = HexCampaignTests.NewGame(111);
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(0, 0), out var reason), Is.True, reason);
            return world;
        }

        [Test]
        public void JsonAbsentMissionAcceptsNullAndEmptyPairsAndCapturesNormalizedValues()
        {
            var world = CaravanWorld();
            foreach (string objective in new string[] { null, "" })
                foreach (string target in new string[] { null, "" })
                {
                    var saved = world.CaptureCheckpoint(false);
                    var origin = saved.journeyPopulation.origins.Single();
                    string party = origin.party;
                    origin.objective = objective; origin.target = target;
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out var directReason), Is.True, directReason);
                    saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                    var normalized = restored.CaptureCheckpoint(false).journeyPopulation.origins.Single(o => o.party == party);
                    Assert.That(normalized.objective, Is.Null);
                    Assert.That(normalized.target, Is.Null);
                    Assert.That(restored.Trade.TryReadJourney(out var journey), Is.True);
                    Assert.That(journey.Party.Id, Is.EqualTo(party));
                }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void IncompleteMissionRejectsAfterNormalizationAndKeepsSourceParty(bool hasObjective)
        {
            var world = CaravanWorld();
            var saved = world.CaptureCheckpoint(false);
            var origin = saved.journeyPopulation.origins.Single();
            string party = origin.party;
            origin.objective = hasObjective ? "warehouse-raid" : "";
            origin.target = hasObjective ? "" : "warehouse";
            var original = world.CaptureCheckpoint(false).journeyPopulation.origins.Single();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.False);
            Assert.That(restored, Is.Null);
            Assert.That(reason, Does.Contain("Incomplete travelling mission background"));
            Assert.That(world.Trade.TryReadJourney(out var journey), Is.True);
            Assert.That(journey.Party.Id, Is.EqualTo(party));
            var after = world.CaptureCheckpoint(false).journeyPopulation.origins.Single();
            Assert.That(after.objective, Is.EqualTo(original.objective));
            Assert.That(after.target, Is.EqualTo(original.target));
            Assert.That(after.training, Is.EqualTo(original.training));
        }

        [Test]
        public void CapturedRaidersKeepCompleteMissionBackgroundAcrossRestoreAndPrisonAdmission()
        {
            bool checkedBackground = false, admitted = false;
            // This is a capture/restore fixture, not a balance assertion for an unarmed company.
            foreach (var frame in WorldTravelCaptureTests.Frames(chooseFight:(world,contact)=>
            {
                foreach(var member in world.Campaign.Members)
                    Assert.That(world.TryGrantStartingEquipmentForSetup(member.Id,new[]{"equipment-item:weapon:longsword"}),Is.True,member.Id+" must carry the human-sized fixture weapon.");
                Assert.That(world.Encounters.TryChoose(contact,"fight",out var reason),Is.True,reason);
            }))
            {
                if (frame.moment == "capture-escort-restored")
                {
                    var saved = frame.world.CaptureCheckpoint(false);
                    var captive = saved.travel.parties.Single(p => p.captured);
                    var origin = saved.journeyPopulation.origins.Single(o => o.party == captive.id);
                    Assert.That(origin.objective, Is.EqualTo("warehouse-raid"));
                    Assert.That(origin.target, Is.EqualTo("capture-store"));
                    Assert.That(origin.training, Does.Contain("electrical-installation"));
                    checkedBackground = true;
                }
                if (frame.moment == "capture-prison-admitted")
                {
                    var prisoner = frame.world.CaptureCheckpoint(false).captivity;
                    Assert.That(prisoner, Is.Not.Null);
                    admitted = true;
                }
            }
            Assert.That(checkedBackground, Is.True);
            Assert.That(admitted, Is.True);
        }
    }
}
