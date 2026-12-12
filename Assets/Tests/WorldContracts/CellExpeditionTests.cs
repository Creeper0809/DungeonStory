using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CellExpeditionTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        public static GridWorld NewGame() => WorldJourneySupplyTests.NewGame(catalog =>
        {
            using var content = new SerializedObject(catalog);
            using var routine = new SerializedObject(content.FindProperty("residentRoutine").objectReferenceValue);
            ResidentNeedTests.ConfigureNeed(routine, "need:hunger", .65f, .0002f);
            routine.ApplyModifiedPropertiesWithoutUndo();
        });
        public static HexCoord HiddenCell(GridWorld world) => world.Campaign.Region.Cells.First(c =>
            c.Terrain.Passable && !world.Information.Knowledge.IsKnown(c.Cell) &&
            !world.Campaign.Region.Sites.Any(s => s.Cell == c.Cell) &&
            world.Campaign.Region.TryFindPath(world.Campaign.Region.Home, c.Cell, out _)).Cell;
        public static void Until(GridWorld world, Func<bool> ready, string why)
        { for (int i = 0; i < 5000 && !ready(); i++) world.Tick(.1, Air); Assert.That(ready(), Is.True, why); }
        public static void Step(GridWorld world, double seconds) => world.Tick(seconds, Air);
        public static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var error), Is.True, error);
            return restored;
        }
        private static int CarriedWood(GridWorld world) => world.CaptureCheckpoint(false).construction.workers
            .Where(w => WorldJourneySupplyTests.Crew.Contains(w.id)).Sum(w => w.bag.Where(s => s.item == "wood").Sum(s => s.count));
        [Test] public static void CoordinatesReusePhysicalSuppliesCrewAndNeedsAcrossAllJourneyPhases()
        {
            var world = NewGame(); var target = HiddenCell(world); var crew = WorldJourneySupplyTests.Crew;
            Assert.That(world.Facilities.TryDepositItem(WorldJourneySupplyTests.Store, "wood", 3), Is.True);
            Assert.That(world.Outfitting.TryPrepare(ExpeditionDestination.ForCell(target), crew, ExpeditionMode.Travel,
                new[] { new ProvisionRequest(WorldJourneySupplyTests.Store, "wood", 3) }, WorldJourneySupplyTests.Rally, out var reason), Is.True, reason);
            world = Reload(world); Assert.That(world.Outfitting.View.Destination.Cell, Is.EqualTo(target));
            Until(world, () => world.Outfitting.View.Ready, "Physical cell-destination supply delivery stalled.");
            Assert.That(world.Outfitting.TryDepart(out reason), Is.True, reason);
            string party = world.Campaign.TravelPartyId;
            Assert.That(CarriedWood(world), Is.EqualTo(3));
            Assert.That(world.TryApplyCombatHitForSetup(crew[0], 7, .04, out _), Is.True);
            double hunger = ResidentNeedTests.Read(world, crew[0], "need:hunger");
            world.Tick(.6, Air); world = Reload(world);
            Assert.That(world.Campaign.Destination.Value.IsCell, Is.True); Assert.That(world.Campaign.Destination.Value.Cell, Is.EqualTo(target));
            Assert.That(world.Campaign.TravelPartyId, Is.EqualTo(party));
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Waiting, "Cell destination did not remain waiting.");
            Assert.That(world.Campaign.FortId, Is.Null); Assert.That(world.Campaign.BattlefieldGrid, Is.Null);
            Assert.That(world.Campaign.TravelCell, Is.EqualTo(target));
            Assert.That(world.Information.Knowledge.IsKnown(target), Is.True);
            Assert.That(ResidentNeedTests.Read(world, crew[0], "need:hunger"), Is.LessThan(hunger));
            world.Tick(5, Air); Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Waiting));
            world = Reload(world); Assert.That(CarriedWood(world), Is.EqualTo(3));
            var next = world.Campaign.Region.Cells.First(c => c.Terrain.Passable && c.Cell != target && c.Cell != world.Campaign.Region.Home &&
                world.Campaign.Region.TryFindPath(target, c.Cell, out _)).Cell;
            Assert.That(world.Campaign.TryContinueTravel(next, out reason), Is.True, reason);
            Assert.That(world.Campaign.TravelPartyId, Is.EqualTo(party)); world = Reload(world);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Waiting, "Same company did not reach its second coordinate.");
            Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason); world = Reload(world);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "Original residents did not return.");
            Assert.That(CarriedWood(world), Is.EqualTo(3));
            foreach (string id in crew) Assert.That(world.Campaign.CanDepart(id), Is.True);
            Assert.That(world.Residents.GetRecentActivity(crew[0]).Any(e => e.Description.Contains("귀환")), Is.True);
        }
        [Test] public static void ArrivalDiscoversTheFortButOnlyAnExplicitCommandEntersSiege()
        {
            var world = NewGame(); var fort = world.Campaign.Forts.First(f => !world.Information.Knowledge.HasSite(f.Id));
            world.Campaign.Region.TryGetSite(fort.Id, out var site);
            Assert.That(world.Campaign.TryDepart(ExpeditionDestination.ForCell(site.Cell), new[] { WorldJourneySupplyTests.First }, ExpeditionMode.Travel, out var reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Waiting, "Unknown fortress coordinate was not reached.");
            Assert.That(world.Information.Knowledge.HasSite(fort.Id), Is.True);
            Assert.That(world.Campaign.BattlefieldGrid, Is.Null); world = Reload(world);
            Assert.That(world.Campaign.TryEnterFort(fort.Id, ExpeditionMode.Direct, out reason), Is.True, reason);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Siege)); Assert.That(world.Campaign.BattlefieldGrid, Is.Not.Null);
            world = Reload(world); Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "Site withdrawal did not reuse normal return.");
        }
        [Test] public static void WaitingPartyCanCampRestoreAndResumeWithTheSameTravelOwner()
        {
            var world = NewGame(); var target = HiddenCell(world);
            Assert.That(world.Campaign.TryDepart(ExpeditionDestination.ForCell(target), new[] { WorldJourneySupplyTests.First }, ExpeditionMode.Travel, out var reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Waiting, "No waiting party.");
            string party = world.Campaign.TravelPartyId;
            Assert.That(world.JourneyCare.TryCamp(party, out reason), Is.True, reason); world.Tick(.2, Air);
            world = Reload(world);
            Assert.That(world.JourneyCare.TryRead(party, out var care) && care.Camping, Is.True);
            Assert.That(world.Campaign.TryContinueTravel(world.Campaign.Region.Home, out _), Is.False);
            Assert.That(world.JourneyCare.TryResume(party, out reason), Is.True, reason);
            Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home, "Camped party did not return after resuming.");
        }
        [Test] public static void OutsideCoordinatesAndMismatchedWaitingCheckpointRejectWithoutMovingResidents()
        {
            var world = NewGame(); var target = HiddenCell(world); var outsider = new HexCoord(world.Campaign.Region.Radius * 3, 0);
            Assert.That(world.Campaign.TryDepart(ExpeditionDestination.ForCell(outsider), new[] { WorldJourneySupplyTests.First }, ExpeditionMode.Travel, out _), Is.False);
            Assert.That(world.Campaign.CanDepart(WorldJourneySupplyTests.First), Is.True);
            Assert.That(world.Campaign.TryDepart(ExpeditionDestination.ForCell(target), new[] { WorldJourneySupplyTests.First }, ExpeditionMode.Travel, out var reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Waiting, "No waiting checkpoint.");
            var invalid = ResidentNeedTests.Save(world); invalid.campaign.targetQ = outsider.Q;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False);
            invalid = ResidentNeedTests.Save(world); invalid.campaign.cellDestination = false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False);
            Assert.That(world.Campaign.TravelCell, Is.EqualTo(target));
        }
    }
}
