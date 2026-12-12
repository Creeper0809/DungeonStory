using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using DungeonStory.World.Content;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class WorldTransferTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        public const string Fort = HexCampaignTests.Fort, Prison = "transfer-prison";
        public const string Scout = WorldJourneySupplyTests.First;
        public static void DefeatUnlocksTransfersAndSameWoundedCrewBagsAndCaptiveSurviveReload()
        { foreach (var step in Frames()) { } }

        private static GridWorld ContactWorld()
        {
            var copies = new List<Object>();
            try
            {
                return WorldJourneySupplyTests.NewGame(catalog =>
                {
                    var content = new SerializedObject(catalog);
                    var information = Object.Instantiate((InformationSettingsSO)content.FindProperty("information").objectReferenceValue);
                    copies.Add(information);
                    using (var setup = new SerializedObject(information))
                    {
                        setup.FindProperty("initialRadius").intValue = 16;
                        setup.ApplyModifiedPropertiesWithoutUndo();
                    }
                    content.FindProperty("information").objectReferenceValue = information;
                    var region = Object.Instantiate((WorldMapGenerationSO)content.FindProperty("worldMapGeneration").objectReferenceValue);
                    copies.Add(region);
                    var settings = new SerializedObject(region); var sites = settings.FindProperty("placements");
                    for (int i = 0; i < sites.arraySize; i++)
                    {
                        var reference = sites.GetArrayElementAtIndex(i).FindPropertyRelative("site");
                        if (((FortressSiteSO)reference.objectReferenceValue).Id != Fort) continue;
                        var fort = Object.Instantiate((FortressSiteSO)reference.objectReferenceValue); copies.Add(fort);
                        var definition = new SerializedObject(fort); var entries = definition.FindProperty("entrances");
                        for (int j = 0; j < entries.arraySize; j++)
                        {
                            var entry = entries.GetArrayElementAtIndex(j);
                            if (!entry.FindPropertyRelative("requiresGate").boolValue)
                                entry.FindPropertyRelative("guardCell").vector2IntValue = entry.FindPropertyRelative("cell").vector2IntValue;
                        }
                        definition.ApplyModifiedPropertiesWithoutUndo(); reference.objectReferenceValue = fort;
                    }
                    settings.ApplyModifiedPropertiesWithoutUndo(); content.FindProperty("worldMapGeneration").objectReferenceValue = region;
                    content.ApplyModifiedPropertiesWithoutUndo();
                });
            }
            finally { foreach (var copy in copies) Object.DestroyImmediate(copy); }
        }

        public static void ActualEncounterAndFieldBattleRejectTransfers()
        {
            foreach (var step in WorldTravelCaptureTests.Frames())
            {
                if (step.moment != "capture-contact" && step.moment != "capture-battle-start") continue;
                var before = step.world.Campaign.TravelCell;
                Assert.That(step.world.Campaign.CanTransferHome(out var reason), Is.False);
                Assert.That(step.world.Campaign.TryTransferHome(out reason), Is.False);
                Assert.That(reason, Does.Contain("조우"));
                Assert.That(step.world.Campaign.TravelCell, Is.EqualTo(before));
                if (step.moment == "capture-battle-start") break;
            }
        }

        public static IEnumerable<(GridWorld world, string moment, string captive)> Frames(
            Action<GridWorld> prepare = null, Action<GridWorld> depart = null, Action<GridWorld> transferHome = null,
            Action<GridWorld, string> revisit = null)
        {
            var world = ContactWorld();
            foreach (var site in world.Campaign.Region.Sites)
                Assert.That(world.Information.Knowledge.HasSite(site.Id), Is.True);
            Assert.That(world.Facilities.TryDepositItem(WorldJourneySupplyTests.Store, "wood", 3), Is.True);
            ProductionOrderTests.Place(world, Prison, "prison-workshop", 14);
            Assert.That(world.Campaign.IsTransferUnlocked(Fort), Is.False);
            Assert.That(world.Campaign.TryDepart(Fort, WorldJourneySupplyTests.Crew, ExpeditionMode.Direct, out var reason, Fort), Is.False);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
            yield return (world, "locked-before-defeat", null);
            if (prepare == null)
                Assert.That(world.Outfitting.TryPrepare(Fort, WorldJourneySupplyTests.Crew, ExpeditionMode.Direct,
                    new[] { new ProvisionRequest(WorldJourneySupplyTests.Store, "wood", 3) }, WorldJourneySupplyTests.Rally, out reason), Is.True, reason);
            else prepare(world);
            for (int i = 0; i < 3000 && !world.Outfitting.View.Ready; i++) world.Tick(.1, Air);
            Assert.That(world.Outfitting.View.Ready, Is.True);
            yield return (world, "original-hauling-ready", null);
            if (depart == null) Assert.That(world.Outfitting.TryDepart(out reason), Is.True, reason); else depart(world);
            for (int i = 0; i < 3000 && world.Campaign.Phase == ExpeditionPhase.Outbound; i++) world.Tick(.1, Air);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Siege));
            Assert.That(world.Campaign.TryTransferHome(out reason), Is.False);
            Assert.That(reason, Does.Contain("전장"));
            var entry = world.Campaign.Forts.Single(f => f.Id == Fort).Entrances.First(e => !e.RequiresGate && world.Campaign.Guards.Any(g => g.EntryId == e.Id));
            Assert.That(world.Campaign.TryDeploy(entry.Id, WorldJourneySupplyTests.Crew, ExpeditionOrder.Assault, out reason), Is.True, reason);
            yield return (world, "siege-transfer-rejected", null);
            string captive = null;
            // Controlled boundary fixture: actual shared-body injuries make one nearby guard capturable.
            // Combat balance is covered separately; no capture/unlock state is assigned by this fixture.
            for (int i = 0; i < 1400 && world.Campaign.Phase == ExpeditionPhase.Siege && captive == null; i++)
            {
                foreach (var guard in world.Campaign.Guards)
                {
                    if (guard.Captured || guard.Recruited) continue;
                    if (i == 0)
                        for (uint seed = 1; seed <= 24 && !world.Campaign.CanCaptureGuard(guard.Id, Prison); seed++)
                            Assert.That(world.TryApplyCombatHitForSetup(guard.Id, seed, .2, out _), Is.True);
                    if (!world.Campaign.CanCaptureGuard(guard.Id, Prison)) continue;
                    Assert.That(world.Campaign.TryCaptureGuard(guard.Id, Prison, out reason), Is.True, reason);
                    captive = guard.Id; break;
                }
                if (captive != null) break;
                world.Tick(.1, Air);
                if (i % 25 == 0) yield return (world, "approach-" + i, null);
            }
            Assert.That(captive, Is.Not.Null, "A real guard must enter the existing captive/escort reservation. Phase=" + world.Campaign.Phase +
                " crew=" + string.Join(";", world.Campaign.Members.Select(m => m.Id + "@" + m.Cell + " down=" + m.Down)) +
                " guards=" + string.Join(";", world.Campaign.Guards.Select(g => g.Id + "@" + g.Cell + " down=" + g.Down + " wound=" + g.Wounded)));
            yield return (world, "same-guard-captured", captive);
            // Incapacitate the other guards through the real body damage API to isolate the transfer boundary.
            foreach (var guard in world.Campaign.Guards)
                if (!guard.Captured && !guard.Recruited)
                    for (uint seed = 1; seed <= world.Bodies.GetPartCount(guard.Id); seed++) world.TryApplyCombatHitForSetup(guard.Id, seed, 1, out _);
            for (int i = 0; i < 2000 && !world.Campaign.IsCaptured(Fort); i++)
            {
                world.Tick(.1, Air);
                if (i % 30 == 0) yield return (world, "capture-progress-" + i, captive);
            }
            Assert.That(world.Campaign.IsCaptured(Fort), Is.True);
            Assert.That(world.Campaign.IsTransferUnlocked(Fort), Is.True);
            Assert.That(world.Campaign.AwaitingTransfer, Is.True);
            Assert.That(world.TryApplyCombatHitForSetup(Scout, 7, .08, out _), Is.True);
            var beforeParts = Health(world, Scout); var captiveParts = Health(world, captive);
            var beforeStock = Bags(world);
            Assert.That(beforeStock.Values.Sum(), Is.EqualTo(3));
            yield return (world, "defeated-portal-unlocked", captive);
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Campaign.IsTransferUnlocked(Fort) && world.Campaign.AwaitingTransfer, Is.True);
            Assert.That(world.CaptureCheckpoint(false).captivity.returning.Single().id, Is.EqualTo(captive));
            Assert.That(Health(world, Scout), Is.EqualTo(beforeParts).Within(1e-8));
            Assert.That(Health(world, captive), Is.EqualTo(captiveParts).Within(1e-8));
            Assert.That(Bags(world), Is.EquivalentTo(beforeStock));
            var invalid = ResidentNeedTests.Save(world);
            var lockedFort = world.Campaign.Forts.First(f => f.Id != Fort).Id;
            world.Campaign.Region.TryGetSite(lockedFort, out var lockedSite);
            var badRoute = invalid.travel.parties.Single(p => p.id == world.Campaign.TravelPartyId);
            badRoute.targetQ = lockedSite.Cell.Q; badRoute.targetR = lockedSite.Cell.R;
            Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False);
            Assert.That(world.Campaign.AwaitingTransfer, Is.True);
            yield return (world, "unlock-and-captive-restored", captive);
            string party = world.Campaign.TravelPartyId;
            if (transferHome == null) Assert.That(world.Campaign.TryTransferHome(out reason), Is.True, reason); else transferHome(world);
            Assert.That(world.Campaign.TravelPartyId, Is.EqualTo(party));
            Assert.That(world.Campaign.TravelCell, Is.EqualTo(world.Campaign.Region.Home));
            Assert.That(Health(world, Scout), Is.EqualTo(beforeParts).Within(1e-8));
            Assert.That(Health(world, captive), Is.EqualTo(captiveParts).Within(1e-8));
            Assert.That(Bags(world), Is.EquivalentTo(beforeStock));
            Assert.That(world.Campaign.TryTransferHome(out _), Is.False, "An already completed transfer cannot repeat.");
            yield return (world, "same-party-home-transfer", captive);
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Campaign.TravelPartyId, Is.EqualTo(party));
            Assert.That(Bags(world), Is.EquivalentTo(beforeStock));
            world.Tick(.1, Air);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
            for (int i = 0; i < 1200 && (!world.Captivity.TryRead(captive, out var prisoner) || prisoner.InTransit); i++) world.Tick(.1, Air);
            Assert.That(world.Captivity.TryRead(captive, out var admitted) && !admitted.InTransit, Is.True);
            Assert.That(world.Residents.GetRecentActivity(Scout).Where(e => e.Description.Contains("본거지로 전이")).Sum(e => e.Count), Is.EqualTo(1));
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Campaign.IsTransferUnlocked(Fort), Is.True);
            Assert.That(world.Captivity.TryRead(captive, out _), Is.True);
            yield return (world, "returned-and-admitted-once", captive);
            var target = world.Campaign.Forts.First(f => f.Id != Fort && !world.Campaign.IsCaptured(f.Id)).Id;
            // A prepared departure uses the old hauling/pack path and persists its chosen transfer origin.
            Assert.That(world.Facilities.TryDepositItem(WorldJourneySupplyTests.Store, "wood", 1), Is.True);
            for (int i = 0; i < 1200 && !world.Campaign.CanDepart(Scout); i++) world.Tick(.1, Air);
            if (revisit == null)
            {
                Assert.That(world.Outfitting.TryPrepare(target, new[] { Scout }, ExpeditionMode.Direct,
                    new[] { new ProvisionRequest(WorldJourneySupplyTests.Store, "wood", 1) }, WorldJourneySupplyTests.Rally, out reason, Fort), Is.True, reason);
                world = HexCampaignTests.Reload(world);
                Assert.That(world.Outfitting.View.TransferSite, Is.EqualTo(Fort));
                for (int i = 0; i < 3000 && !world.Outfitting.View.Ready; i++) world.Tick(.1, Air);
                Assert.That(world.Outfitting.TryDepart(out reason), Is.True, reason);
            }
            else revisit(world, target);
            world.Campaign.Region.TryGetSite(Fort, out var portal);
            Assert.That(world.Campaign.TravelCell, Is.EqualTo(portal.Cell));
            yield return (world, "new-mission-via-unlocked-point", captive);
            world.Tick(.1, Air);
            Assert.That(world.Campaign.TravelFraction, Is.GreaterThan(0));
            var cell = world.Campaign.TravelCell; var fraction = world.Campaign.TravelFraction;
            Assert.That(world.Campaign.TryTransferHome(out reason), Is.False);
            Assert.That(world.Campaign.TravelCell, Is.EqualTo(cell)); Assert.That(world.Campaign.TravelFraction, Is.EqualTo(fraction));
            yield return (world, "mid-edge-return-rejected", captive);
            Assert.That(world.Campaign.TryReturnViaTransfer(Fort, out reason), Is.True, reason);
            for (int i = 0; i < 3000 && !world.Campaign.AwaitingTransfer; i++) world.Tick(.1, Air);
            Assert.That(world.Campaign.AwaitingTransfer, Is.True);
            yield return (world, "walked-back-to-transfer-point", captive);
            if (transferHome == null) Assert.That(world.Campaign.TryTransferHome(out reason), Is.True, reason); else transferHome(world);
            world.Tick(.1, Air);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
            yield return (world, "second-return-completed", captive);
        }

        private static double[] Health(GridWorld world, string id) => Enumerable.Range(0, world.Bodies.GetPartCount(id)).Select(slot =>
        { Assert.That(world.Bodies.TryReadPart(id, slot, out var part), Is.True); return part.Health; }).ToArray();
        private static Dictionary<string, int> Bags(GridWorld world)
        {
            var result = new Dictionary<string, int>();
            foreach (var worker in world.CaptureCheckpoint(false).construction.workers.Where(w => WorldJourneySupplyTests.Crew.Contains(w.id)))
                foreach (var stack in worker.bag) result[worker.id + ":" + stack.item] = stack.count;
            return result;
        }
    }
}
