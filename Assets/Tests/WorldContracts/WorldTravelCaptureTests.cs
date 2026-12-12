using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Encounters;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using NUnit.Framework;
using DungeonStory.World.Content;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class WorldTravelCaptureTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        public static void WinningResidentsBringTheSameWoundedRaidersHomeAndAdmitOnce() { foreach (var step in Frames(true)) { } }
        public static void LosingResidentsRemainAwayWhileEnemyCarriesThemAndOtherCrewCanDepart() { foreach (var step in Frames(false)) { } }
        public static void CapturedReturningEscortKeepsItsPrisonerClaimAndAnotherCrewCannotCollectIt()
        {
            GridWorld NewGuardWorld()
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
                var game = catalog.CreateNewGame(20, 1, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111);
                Assert.That(game.Construction.Workforce.TryAdd(ResidentNeedTests.Person, new CellCoord(1, 0), 4), Is.True);
                Assert.That(game.Residents.TryEnroll(ResidentNeedTests.Person), Is.True);
                return game;
            }
            GridWorld world = null; string guard = null;
            foreach (var frame in GuardLifeTests.Frames(NewGuardWorld))
                if (frame.moment == "capture-reload") { world = frame.world; guard = frame.id; break; }
            Assert.That(world, Is.Not.Null); Assert.That(guard, Is.Not.Null);
            string fort = world.Campaign.FortId;
            Assert.That(world.Facilities.TryPlaceForSetup("escort-capture-store", "warehouse", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("escort-capture-store", "wood", 2), Is.True);
            Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            for (int i = 0; i < 2400 && world.Campaign.Phase == ExpeditionPhase.Siege; i++) world.Tick(.1, Air);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Returning));
            Assert.That(world.Defense.TryPlanRaid("warehouse-raid", "escort-capture-store", "invader:scout", new CellCoord(0, 0), 4, 2, 0, out reason), Is.True, reason);
            for (int i = 0; i < 4000 && !Captives(world).Any(); i++)
            {
                foreach (var contact in world.Encounters.Sessions.Where(e => e.CanChoose).ToArray())
                    Assert.That(world.Encounters.TryChoose(contact.Id, "fight", out reason), Is.True, reason);
                world.Tick(.1, Air);
            }
            Assert.That(Captives(world).Single().Members, Does.Contain(ResidentNeedTests.Person));
            Assert.That(world.Campaign.IsAccompanying(fort, ResidentNeedTests.Person), Is.True);
            world = HexCampaignTests.Reload(world);
            Assert.That(world.CaptureCheckpoint(false).captivity.returning.Single().id, Is.EqualTo(guard));
            Assert.That(world.Captivity.TryRead(guard, out _), Is.False);
            const string relief = "다른 귀환 원정대";
            Assert.That(world.Construction.Workforce.TryAdd(relief, new CellCoord(2, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(relief), Is.True);
            Assert.That(world.Campaign.TryDepart(fort, new[] { relief }, ExpeditionMode.Reconnaissance, out reason), Is.True, reason);
            for (int i = 0; i < 2400 && world.Campaign.Phase != ExpeditionPhase.Home; i++)
            {
                foreach (var contact in world.Encounters.Sessions.Where(e => e.CanChoose).ToArray())
                    Assert.That(world.Encounters.TryChoose(contact.Id, "retreat", out reason), Is.True, reason);
                world.Tick(.1, Air);
            }
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
            Assert.That(world.Captivity.TryRead(guard, out _), Is.False, "Another returning crew cannot collect a prisoner attached to the captured escort.");
            Assert.That(world.CaptureCheckpoint(false).captivity.returning.Single().id, Is.EqualTo(guard));
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Campaign.IsAccompanying(fort, ResidentNeedTests.Person), Is.True);
        }
        private static TravelPartyView[] Captives(GridWorld world)
        { var rows = new List<TravelPartyView>(); world.CollectCapturedParties(rows); return rows.ToArray(); }
        private static double Hunger(GridWorld world, string id)
        { Assert.That(world.Residents.TryReadNeed(id, "need:hunger", out double value), Is.True); return value; }
        public static IEnumerable<(GridWorld world, string moment, string encounter, string operation)> Frames(bool playerWins = true,
            Action<GridWorld, string> chooseFight = null)
        {
            var world = HexCampaignTests.NewGame(111);
            const string companion = "포획 원정 동료", spare = "본거지 구조대";
            foreach (var id in new[] { companion, spare })
            {
                Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(3, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
            }
            Assert.That(world.Facilities.TryPlaceForSetup("capture-store", "warehouse", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("capture-store", "wood", 2), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("capture-jail", "prison-workshop", new CellCoord(9, 0), 0, out reason), Is.True, reason);
            int raiders = playerWins ? 1 : 4;
            Assert.That(world.Defense.TryPlanRaid("warehouse-raid", "capture-store", "invader:scout", new CellCoord(0, 0), raiders, 2, 0, out reason), Is.True, reason);
            var crew = playerWins ? new[] { HexCampaignTests.Scout, companion } : new[] { HexCampaignTests.Scout };
            Assert.That(world.Campaign.TryDepart(HexCampaignTests.Fort, crew, ExpeditionMode.Direct, out reason), Is.True, reason);
            for (int i = 0; i < 2400 && !world.Encounters.Sessions.Any(e => e.CanChoose); i++) world.Tick(.1, Air);
            var contact = world.Encounters.Sessions.Single(e => e.CanChoose);
            yield return (world, "capture-contact", contact.Id, null);
            if (chooseFight == null) Assert.That(world.Encounters.TryChoose(contact.Id, "fight", out reason), Is.True, reason);
            else chooseFight(world, contact.Id);
            string operation = world.Encounters.Sessions.Single(e => e.Id == contact.Id).OperationId;
            yield return (world, "capture-battle-start", contact.Id, operation);
            for (int i = 0; i < 4000 && !Captives(world).Any(); i++)
            {
                world.Tick(.1, Air);
                if (i % 10 == 0) yield return (world, "capture-fighting-" + i, contact.Id, operation);
            }
            var captive = Captives(world).Single();
            Assert.That(captive.IsCaptive, Is.True);
            Assert.That(captive.Definition.PlayerControlled, Is.EqualTo(!playerWins));
            Assert.That(captive.Following, Is.Not.Null);
            Assert.That(captive.CaptureSite, Is.EqualTo(operation));
            var identities = captive.Members.ToArray();
            var wounds = identities.SelectMany(id => Enumerable.Range(0, world.Bodies.GetPartCount(id)).Select(slot =>
            { Assert.That(world.Bodies.TryReadPart(id, slot, out var p), Is.True); return (id, slot, p.Health); })).ToArray();
            var hunger = identities.Select(id => (id, value: Hunger(world, id))).ToArray();
            world = HexCampaignTests.Reload(world);
            foreach (var w in wounds) { Assert.That(world.Bodies.TryReadPart(w.id, w.slot, out var p), Is.True); Assert.That(p.Health, Is.EqualTo(w.Health).Within(1e-8)); }
            Assert.That(Captives(world).Single().Members, Is.EqualTo(identities));
            yield return (world, "capture-escort-restored", contact.Id, null);
            for (int i = 0; i < 2400 && Captives(world).Single().Following != null; i++)
            { world.Tick(.1, Air); if (i % 5 == 0) yield return (world, "capture-escort-" + i, contact.Id, null); }
            captive = Captives(world).Single();
            Assert.That(captive.Following, Is.Null, "The winning group must actually reach its origin.");
            Assert.That(captive.Arrived, Is.True);
            Assert.That(captive.Members, Is.EqualTo(identities));
            foreach (var h in hunger) Assert.That(Hunger(world, h.id), h.value > 0 ? Is.LessThan(h.value) : Is.EqualTo(0), "Satisfaction drains and stops at its minimum.");
            if (playerWins)
            {
                Assert.That(captive.Cell, Is.EqualTo(world.Campaign.Region.Home));
                Assert.That(world.Defense.Entered, Is.Zero);
                Assert.That(world.TryAdmitTravelCaptive(captive.Id, identities[0], "missing-jail", new CellCoord(0, 0), out _), Is.False);
                Assert.That(Captives(world).Single().Members, Is.EqualTo(identities));
                world = HexCampaignTests.Reload(world);
                Assert.That(world.TryAdmitTravelCaptive(captive.Id, identities[0], "capture-jail", new CellCoord(0, 0), out reason), Is.True, reason);
                Assert.That(world.TryAdmitTravelCaptive(captive.Id, identities[0], "capture-jail", new CellCoord(0, 0), out _), Is.False);
                Assert.That(world.Captivity.TryRead(identities[0], out var prisoner), Is.True);
                Assert.That(prisoner.MissionObjectiveId, Is.EqualTo("warehouse-raid"));
                Assert.That(Captives(world), Is.Empty);
                world = HexCampaignTests.Reload(world);
                Assert.That(world.Captivity.TryRead(identities[0], out _), Is.True);
                Assert.That(world.Captivity.Occupied("capture-jail"), Is.EqualTo(1));
                yield return (world, "capture-prison-admitted", contact.Id, null);
            }
            else
            {
                Assert.That(captive.Cell, Is.Not.EqualTo(world.Campaign.Region.Home));
                Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
                Assert.That(world.Campaign.CanDepart(HexCampaignTests.Scout), Is.False);
                var badMission = ResidentNeedTests.Save(world);
                badMission.campaign.capturedPartyForts[0] = world.Campaign.Forts.First(f => f.Id != HexCampaignTests.Fort).Id;
                Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(badMission, world, out _, out _), Is.False,
                    "A captured mission cannot reference a garrison that was never part of the expedition.");
                Assert.That(world.Campaign.TryDepart(HexCampaignTests.Fort, new[] { spare }, ExpeditionMode.Reconnaissance, out reason), Is.True, reason);
                world = HexCampaignTests.Reload(world);
                Assert.That(Captives(world).Single().Members.Single(), Is.EqualTo(HexCampaignTests.Scout));
                yield return (world, "capture-enemy-detention", contact.Id, null);
            }
        }
    }
}
