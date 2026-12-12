using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Intelligence;
using DungeonStory.World.PatronJourneys;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class NeighborPatronTests
    {
        public const string Staff = "거점 접대 담당", Shelf = "neighbor-shelf", Till = "neighbor-checkout";
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        public static GridWorld NewGame(bool stocked = true, int retention = 128, bool attackableHome = false)
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            var copies = new List<Object> { catalog, routine };
            try
            {
                using (var r = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(r, .8f);
                    ResidentNeedTests.ConfigureNeed(r, "need:hunger", .65f, .0002f);
                    ResidentNeedTests.ConfigureNeed(r, "need:thirst", .45f, .0003f);
                    r.FindProperty("workSeconds").floatValue = 10000; r.FindProperty("freeSeconds").floatValue = 0;
                    r.ApplyModifiedPropertiesWithoutUndo();
                }
                using var c = new SerializedObject(catalog);
                var information = Object.Instantiate((InformationSettingsSO)c.FindProperty("information").objectReferenceValue); copies.Add(information);
                using (var settings = new SerializedObject(information))
                {
                    settings.FindProperty("initialRadius").intValue = 16;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                c.FindProperty("information").objectReferenceValue = information;
                var patronage = Object.Instantiate((PatronageSettingsSO)c.FindProperty("patronage").objectReferenceValue); copies.Add(patronage);
                using (var policy = new SerializedObject(patronage)) { policy.FindProperty("recentSingleVisitCapacity").intValue = retention; policy.ApplyModifiedPropertiesWithoutUndo(); }
                c.FindProperty("patronage").objectReferenceValue = patronage;
                c.FindProperty("residentRoutine").objectReferenceValue = routine;
                var map = Object.Instantiate((WorldMapGenerationSO)c.FindProperty("worldMapGeneration").objectReferenceValue); copies.Add(map);
                using (var m = new SerializedObject(map))
                {
                    var routes = m.FindProperty("patronRoutes"); Assert.That(routes.arraySize, Is.EqualTo(2));
                    for (int i = 0; i < routes.arraySize; i++)
                    {
                        var route = Object.Instantiate((PatronRouteSO)routes.GetArrayElementAtIndex(i).objectReferenceValue); copies.Add(route);
                        using var r = new SerializedObject(route);
                        r.FindProperty("interval").floatValue = 2 + i;
                        if (attackableHome && i == 0)
                        {
                            var original = (WorldSettlementSO)r.FindProperty("settlement").objectReferenceValue;
                            var settlement = Object.Instantiate(original); copies.Add(settlement);
                            using var home = new SerializedObject(settlement);
                            var country = home.FindProperty("country").objectReferenceValue;
                            using var nation = new SerializedObject(country);
                            home.FindProperty("attackTarget").boolValue = true;
                            home.FindProperty("allowsPatronHome").boolValue = true;
                            home.FindProperty("ownerFaction").objectReferenceValue = nation.FindProperty("faction").objectReferenceValue;
                            home.FindProperty("battlefieldTemplate").objectReferenceValue = CampaignContentCompiler.EnumerateFortSites(map).Single(f => f.Id == ExpeditionContractTests.Fort);
                            home.ApplyModifiedPropertiesWithoutUndo();
                            var placements = m.FindProperty("placements"); int replaced = 0;
                            for (int j = 0; j < placements.arraySize; j++)
                            {
                                var site = placements.GetArrayElementAtIndex(j).FindPropertyRelative("site");
                                if (site.objectReferenceValue != original) continue;
                                site.objectReferenceValue = settlement; replaced++;
                            }
                            Assert.That(replaced, Is.EqualTo(1));
                            r.FindProperty("settlement").objectReferenceValue = settlement;
                        }
                        r.ApplyModifiedPropertiesWithoutUndo();
                        routes.GetArrayElementAtIndex(i).objectReferenceValue = route;
                    }
                    m.ApplyModifiedPropertiesWithoutUndo();
                }
                var scenario = Object.Instantiate((CampaignScenarioSO)c.FindProperty("campaignScenario").objectReferenceValue); copies.Add(scenario);
                using (var campaign = new SerializedObject(scenario))
                {
                    campaign.FindProperty("map").objectReferenceValue = map;
                    campaign.ApplyModifiedPropertiesWithoutUndo();
                }
                c.FindProperty("campaignScenario").objectReferenceValue = scenario;
                c.FindProperty("worldMapGeneration").objectReferenceValue = map; c.ApplyModifiedPropertiesWithoutUndo();
                var world = catalog.CreateNewGame(32, 9, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111);
                Assert.That(world.PatronTraffic.Enabled, Is.True);
                Assert.That(world.Campaign.Region.Countries.Count, Is.EqualTo(1));
                Assert.That(world.Campaign.Region.Sites.Count(s => !s.IsAttackTarget), Is.EqualTo(attackableHome ? 1 : 2));
                Assert.That(world.Construction.Workforce.TryAdd(Staff, new CellCoord(5, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Staff), Is.True);
                foreach (string kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(Staff, kind, kind == ResidentWorkKinds.Checkout ? 1 : 0), Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup(Till, "shop-checkout", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryPlaceForSetup(Shelf, "shop-shelf", new CellCoord(11, 0), 0, out reason), Is.True, reason);
                if (stocked) Assert.That(world.Facilities.TryDepositItem(Shelf, "drinking-water", 12), Is.True);
                Assert.That(world.Shops.TryAssignCashier(Till, Staff), Is.True);
                Assert.That(world.TryOpenPatronEntrance(new CellCoord(1, 0), 100, out reason), Is.True, reason);
                foreach (var site in world.Campaign.Region.Sites)
                    Assert.That(world.Information.Knowledge.HasSite(site.Id), Is.True);
                return world;
            }
            finally { foreach (var copy in copies) Object.DestroyImmediate(copy); }
        }
        public static List<PatronTripView> Trips(GridWorld world)
        { var result = new List<PatronTripView>(); world.PatronTraffic.CollectTrips(result); return result; }
        private static void Until(GridWorld world, Func<bool> ready, string detail)
        { for (int i = 0; i < 6000 && !ready(); i++) world.Tick(.1, Air); Assert.That(ready(), Is.True, detail); }
        public static GridWorld Reload(GridWorld world)
        {
            var save = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var reason), Is.True, reason);
            return loaded;
        }
        private static void Unique(GridWorld world)
        {
            var trips = Trips(world); var members = trips.SelectMany(t => t.Members).ToArray();
            Assert.That(members.Distinct().Count(), Is.EqualTo(members.Length));
            Assert.That(world.Shops.Customers.Select(c => c.CharacterId).Distinct().Count(), Is.EqualTo(world.Shops.Customers.Count));
            var save = ResidentNeedTests.Save(world);
            Assert.That(save.patrons.patrons.Where(p => p.booked).Select(p => p.id).OrderBy(id => id), Is.EqualTo(members.OrderBy(id => id)));
            Assert.That(save.journeyPopulation.origins.Select(p => p.party), Is.EquivalentTo(save.travel.parties.Select(p => p.id)));
        }
        public static IEnumerable<(GridWorld world, string moment, string guest)> Frames(bool attackableHome = false)
        {
            var world = NewGame(attackableHome: attackableHome); yield return (world, "01-country-and-two-settlements", null);
            Until(world, () => Trips(world).Count == 2, "Both settlements must dispatch through the same Travel code.");
            var original = Trips(world).SelectMany(t => t.Members).ToArray(); string guest = original[0];
            Assert.That(original.Length, Is.EqualTo(3));
            Assert.That(world.TryApplyCombatHitForSetup(guest, 7, .04, out var hit), Is.True);
            string injured = hit.Id; double health = hit.Health;
            long injuryRevision = ResidentNeedTests.Save(world).fortBodies.Single(b => b.id == guest).body.injuryRevision;
            double hunger = ResidentNeedTests.Read(world, guest, "need:hunger");
            Unique(world); yield return (world, "02-original-customers-outbound", guest);
            world = Reload(world); Unique(world);
            Assert.That(world.Bodies.TryReadPart(guest, Enumerable.Range(0, world.Bodies.GetPartCount(guest)).First(i => { world.Bodies.TryReadPart(guest, i, out var p); return p.Id == injured; }), out var restoredPart), Is.True);
            Assert.That(restoredPart.Health, Is.EqualTo(health).Within(1e-8));
            Assert.That(ResidentNeedTests.Read(world, guest, "need:hunger"), Is.EqualTo(hunger).Within(1e-8));
            yield return (world, "03-outbound-json-restored", guest);
            for (int i = 0; i < 8; i++) { world.Tick(.5, Air); yield return (world, "outbound-motion-" + i.ToString("D2"), guest); }
            Until(world, () => world.Shops.Customers.Any(c => c.CharacterId == guest), "Travelled customer never entered the original shop.");
            Assert.That(world.Patrons.TryRead(guest, out var patron), Is.True); Assert.That(patron.Visits, Is.EqualTo(1));
            Assert.That(ResidentNeedTests.Read(world, guest, "need:hunger"), Is.LessThan(hunger));
            yield return (world, "04-same-character-enters-shop", guest);
            world = Reload(world); Unique(world);
            yield return (world, "05-visit-json-restored", guest);
            for (int i = 0; i < 16 && world.Patrons.TryRead(guest, out var buying) && buying.Favor == 0; i++)
            { world.Tick(.4, Air); yield return (world, "shopping-motion-" + i.ToString("D2"), guest); }
            Until(world, () => world.Patrons.TryRead(guest, out var p) && p.Favor > 0, "A real cashier sale must increase the customer's original favor.");
            Assert.That(world.Shops.CompletedSales, Is.GreaterThan(0));
            yield return (world, "06-served-and-favor-earned", guest);
            Until(world, () => Trips(world).Any(t => t.Members.Contains(guest) && t.Phase == PatronTripPhase.Returning), "Served customer never started return travel.");
            world.ClosePatronEntrance();
            double favor = world.Patrons.TryRead(guest, out var p1) ? p1.Favor : -1;
            double returningHunger = ResidentNeedTests.Read(world, guest, "need:hunger");
            yield return (world, "07-original-customers-returning", guest);
            world = Reload(world); Unique(world);
            Assert.That(world.Patrons.TryRead(guest, out var p2) && p2.Favor == favor, Is.True);
            Assert.That(ResidentNeedTests.Read(world, guest, "need:hunger"), Is.EqualTo(returningHunger).Within(1e-8));
            yield return (world, "08-return-json-restored", guest);
            for (int i = 0; i < 8 && Trips(world).Any(t => t.Members.Contains(guest)); i++)
            { world.Tick(.8, Air); yield return (world, "return-motion-" + i.ToString("D2"), guest); }
            Until(world, () => !Trips(world).Any(t => t.Members.Contains(guest)), "Original customer did not arrive home.");
            Assert.That(world.Patrons.TryRead(guest, out var home) && !home.IsTravelling && !home.IsVisiting, Is.True);
            Assert.That(home.Favor, Is.EqualTo(favor));
            var returned = ResidentNeedTests.Save(world);
            Assert.That(returned.awayBodies.Single(b => b.id == guest).body.injuryRevision, Is.GreaterThanOrEqualTo(injuryRevision));
            world = Reload(world); Unique(world);
            Assert.That(world.Patrons.TryRead(guest, out home) && home.Favor == favor, Is.True);
            yield return (world, "09-home-body-needs-favor-preserved", guest);
            Until(world, () => Trips(world).Count == 0, "Both settlements must finish their original parties.");
            Assert.That(world.PatronTraffic.CompletedTrips, Is.EqualTo(2));
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(3));
            world = Reload(world); Unique(world);
            foreach (string id in original)
            { Assert.That(world.Patrons.TryRead(id, out var returnedPatron) && !returnedPatron.IsTravelling && !returnedPatron.IsVisiting, Is.True); Assert.That(returnedPatron.Visits, Is.EqualTo(1)); }
            yield return (world, "10-both-settlements-returned", guest);
        }
        [Test] public static void FullJourneyKeepsTheSameCharactersAcrossAllReloadPhases()
        { foreach (var _ in Frames()) { } }
        [Test] public static void AttackablePatronHomeKeepsTheSameCharactersAcrossAllReloadPhases()
        {
            foreach (var frame in Frames(attackableHome: true))
            {
                var homeId = frame.world.PatronTraffic.Routes[0].HomeSite;
                Assert.That(frame.world.Campaign.Region.TryGetSite(homeId, out var home), Is.True);
                Assert.That(home.IsAttackTarget && home.AllowsPatronHome, Is.True);
            }
        }
        [Test] public static void UnstockedShopReturnsWithoutInventingAVisit()
        {
            var world = NewGame(false); Until(world, () => Trips(world).Count == 2, "No outbound patrons.");
            var ids = Trips(world).SelectMany(t => t.Members).ToArray();
            Until(world, () => Trips(world).Any(t => t.Phase == PatronTripPhase.Returning), "Unserved customers must return after authored waiting time.");
            world.ClosePatronEntrance(); world = Reload(world);
            Until(world, () => Trips(world).Count == 0, "Waiting and return journeys did not finish.");
            Assert.That(world.Shops.TotalAdmitted, Is.Zero);
            world = Reload(world);
            foreach (string id in ids) { Assert.That(world.Patrons.TryRead(id, out var p), Is.True); Assert.That(p.Visits, Is.Zero); Assert.That(p.Favor, Is.Zero); }
        }
        [Test] public static void Version68RejectsWithoutChangingTheSource()
        {
            var world = NewGame();
            string before = JsonUtility.ToJson(ResidentNeedTests.Save(world));
            var save = ResidentNeedTests.Save(world); save.version = 68; save.patronTraffic = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out var error), Is.False);
            Assert.That(error, Does.Contain("Unsupported"));
            Assert.That(JsonUtility.ToJson(ResidentNeedTests.Save(world)), Is.EqualTo(before));
        }
        [Test] public static void PlayerControlledPatronPartyIsRejectedDuringContentCompilation()
        {
            var route = Object.Instantiate(AssetDatabase.LoadAssetAtPath<PatronRouteSO>("Assets/Settings/World/SandboxContent/NeighborPatrons/Moon cavern patron route.asset"));
            TravelPartySO party = null;
            try
            {
                using var r = new SerializedObject(route);
                party = Object.Instantiate((TravelPartySO)r.FindProperty("party").objectReferenceValue);
                using var p = new SerializedObject(party); p.FindProperty("playerControlled").boolValue = true; p.ApplyModifiedPropertiesWithoutUndo();
                r.FindProperty("party").objectReferenceValue = party; r.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => CampaignContentCompiler.CompilePatronRoutes(new[] { route }));
            }
            finally { Object.DestroyImmediate(route); if (party) Object.DestroyImmediate(party); }
        }
        [Test] public static void RepeatedUnservedJourneysReclaimOrdinaryCustomersAtCapacity()
        {
            var world = NewGame(false, 2);
            for (int i = 0; i < 5000; i++) world.Tick(.1, Air);
            world.ClosePatronEntrance(); Until(world, () => Trips(world).Count == 0, "Pending visits did not return after reception closed.");
            Assert.That(world.PatronTraffic.CompletedTrips, Is.GreaterThan(6));
            var save = ResidentNeedTests.Save(world);
            Assert.That(save.awayBodies.Length, Is.LessThanOrEqualTo(2), "Ordinary journeys must not create permanent character histories that defeat retention.");
            world = Reload(world);
            Assert.That(ResidentNeedTests.Save(world).awayBodies.Length, Is.LessThanOrEqualTo(2));
        }
        [Test] public static void DuplicateJourneyAndMissingBookingRejectWithoutChangingTheSource()
        {
            var world = NewGame(); Until(world, () => Trips(world).Count == 2, "No outbound patrons.");
            var save = ResidentNeedTests.Save(world); save.patronTraffic.trips[1].party = save.patronTraffic.trips[0].party;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out _), Is.False);
            save = ResidentNeedTests.Save(world); save.patrons.patrons.First(p => p.booked).booked = false;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out _), Is.False);
            Unique(world);
        }
    }
}
