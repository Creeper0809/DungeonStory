using System;
using System.IO;
using System.Linq;
using System.Text;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class PatronageTests
    {
        internal static GridWorld World(Action<SerializedObject> routine, int threshold = 1,
            Action<SerializedObject> configureCatalog = null, string favoriteAsset = null, float favoriteBonus = 0,
            Action<SerializedObject> configurePolicy = null, int height = 1)
        {
            Object settings = null;
            try
            {
                return ResidentNeedTests.World(routine, catalog =>
                {
                    var policy = catalog.FindProperty("patronage");
                    Assert.That(policy.objectReferenceValue, Is.Not.Null, "Install the sandbox's patronage content.");
                    settings = Object.Instantiate(policy.objectReferenceValue);
                    using var values = new SerializedObject(settings);
                    values.FindProperty("favorPerPurchase").floatValue = 1;
                    values.FindProperty("offerThreshold").intValue = threshold;
                    values.FindProperty("offerChance").floatValue = 1;
                    values.FindProperty("favoriteBonus").floatValue = favoriteBonus;
                    if (favoriteAsset != null)
                    {
                        var choices = values.FindProperty("favoriteItems");
                        choices.arraySize = 1;
                        var item = AssetDatabase.LoadAssetAtPath<Object>("Assets/Settings/World/SandboxContent/" + favoriteAsset + ".asset");
                        Assert.That(item, Is.Not.Null, favoriteAsset);
                        choices.GetArrayElementAtIndex(0).objectReferenceValue = item;
                    }
                    // Remove sampling variation in this test of the return, service and invitation lifecycle.
                    values.FindProperty("baseReturnWeight").floatValue = 1e20f;
                    configurePolicy?.Invoke(values);
                    values.ApplyModifiedPropertiesWithoutUndo();
                    policy.objectReferenceValue = settings;
                    configureCatalog?.Invoke(catalog);
                }, height: height);
            }
            finally { if (settings) Object.DestroyImmediate(settings); }
        }

        private static GridWorld StaffedShop(int capacity, string originAsset = null, int offerThreshold = 2)
        {
            var world = World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 1000000;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, offerThreshold, configurePolicy: values =>
            {
                values.FindProperty("recentSingleVisitCapacity").intValue = capacity;
                values.FindProperty("baseReturnWeight").floatValue = 0;
                values.FindProperty("favorWeight").floatValue = 0;
                if (originAsset == null) return;
                var origin = AssetDatabase.LoadAssetAtPath<Object>("Assets/Settings/World/SandboxContent/" + originAsset + ".asset");
                Assert.That(origin, Is.Not.Null, originAsset);
                var arrivals = values.FindProperty("origins");
                arrivals.arraySize = 1;
                arrivals.GetArrayElementAtIndex(0).objectReferenceValue = origin;
            });
            Assert.That(world.Facilities.TryPlaceForSetup("shelf", "shop-shelf", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("checkout", "shop-checkout", new CellCoord(12, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Shops.TryAssignCashier("checkout", ResidentNeedTests.Person), Is.True);
            return world;
        }

        private static string Admit(GridWorld world)
        {
            Assert.That(world.Facilities.TryDepositItem("shelf", "drinking-water", 1), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            return world.Shops.Customers.Single().CharacterId;
        }

        private static void AdvanceUntil(GridWorld world, Func<bool> done)
        {
            var air = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 600 && !done(); i++) world.Tick(.25, air);
            Assert.That(done(), Is.True, "Customer did not finish the expected shop action.");
        }

        [Test]
        public static void DepartedPatronKeepsPhysicalEquipmentAndCapacityAcrossJsonRestore()
        {
            var world = StaffedShop(2);
            string guest = Admit(world);
            Assert.That(world.TryGrantStartingEquipmentForSetup(guest, new[] { EquipmentWorldTests.Shirt }), Is.True);
            string instance = world.EquipmentQuery.ReadLoadout(guest).Single().Instance;
            string container = DungeonStory.World.Inventory.IndividualContainerKey.Character(guest);
            AdvanceUntil(world, () => world.Shops.TotalExited == 1);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            var saved = ResidentNeedTests.Save(world);
            Assert.That(saved.awayBodies.Count(row => row.id == guest), Is.EqualTo(1));
            var capacity = saved.equipmentCapacities.Single(row => row.actor == guest).capacity;
            Assert.That(capacity, Is.GreaterThan(0));
            Assert.That(saved.itemInstances.Count(row => row.id == instance && row.container == container), Is.EqualTo(1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            Assert.That(restored.EquipmentQuery.ReadLoadout(guest).Single().Instance, Is.EqualTo(instance));
            Assert.That(restored.IndividualItems.TryRead(instance, out var item), Is.True);
            Assert.That(item.Container, Is.EqualTo(container));
            var again = ResidentNeedTests.Save(restored);
            Assert.That(again.equipmentCapacities.Single(row => row.actor == guest).capacity, Is.EqualTo(capacity));
            Assert.That(again.awayBodies.Count(row => row.id == guest), Is.EqualTo(1));
            Assert.That(again.itemInstances.Count(row => row.id == instance), Is.EqualTo(1));
            Assert.That(again.itemInstances.Length, Is.EqualTo(saved.itemInstances.Length));
        }

        [Test]
        public static void RemovingAnArrivalOriginPreservesGuestsAndKin()
        {
            const string original = "dungeon:moon-cavern", incoming = "dungeon:ember-burrow";
            var source = StaffedShop(2, "Moon cavern", 1);
            string joined = Admit(source);
            AdvanceUntil(source, () => source.Patrons.AvailableOffers.Contains(joined));
            Assert.That(source.TryRecruitCharacter(joined), Is.True);
            string regular = Admit(source);
            AdvanceUntil(source, () => source.Shops.Customers.Count == 0);
            var newRules = StaffedShop(2, "Ember burrow");
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(source), newRules, out var restored,
                out var reason), Is.True, reason);
            Assert.That(restored.TryReadKinOrigin(joined, out var origin, out _), Is.True);
            Assert.That(origin, Is.EqualTo(original));
            Assert.That(restored.Patrons.TryRead(regular, out var patron), Is.True);
            Assert.That(patron.OriginId, Is.EqualTo(original));
            Assert.That(restored.Patrons.TryRead(Admit(restored), out var newcomer), Is.True);
            Assert.That(newcomer.OriginId, Is.EqualTo(incoming));
        }

        [Test]
        public static void RecentLimitKeepsSpecialGuestsAndRemovesTheOldestOrdinaryGuest()
        {
            var world = StaffedShop(1);
            string special = Admit(world);
            Assert.That(world.Residents.TryGainTrait(special, "trait:quartermaster"), Is.True);
            AdvanceUntil(world, () => world.Shops.TotalExited == 1);
            string old = Admit(world);
            AdvanceUntil(world, () => world.Shops.TotalExited == 2);
            Assert.That(world.Patrons.TryRead(special, out _), Is.True);
            Assert.That(world.Patrons.TryRead(old, out _), Is.True);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var reason), Is.True, reason);
            string latest = Admit(restored);
            AdvanceUntil(restored, () => restored.Shops.TotalExited == 3);
            Assert.That(restored.Patrons.TryRead(latest, out _), Is.True);
            Assert.That(restored.Residents.GetTraits(special).Any(trait => trait.Id == "trait:quartermaster"), Is.True);
            Assert.That(restored.Patrons.TryRead(old, out _), Is.False);
            Assert.That(restored.Residents.AffinityBetween(old, ResidentNeedTests.Person), Is.Zero);
            Assert.That(restored.Residents.AffinityBetween(special, ResidentNeedTests.Person), Is.EqualTo(1));
            Assert.That(ResidentNeedTests.Save(restored).awayBodies.Length, Is.EqualTo(2));
        }

        [Test]
        public static void DeferredOffersAndUnservedPersonalHistorySurviveDeparture()
        {
            var offered = StaffedShop(1, offerThreshold: 1);
            string deferred = Admit(offered);
            AdvanceUntil(offered, () => offered.Patrons.AvailableOffers.Contains(deferred));
            Assert.That(offered.TryDeclinePatronOffer(deferred, out var reason), Is.True, reason);
            AdvanceUntil(offered, () => offered.Shops.TotalExited == 1);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(offered), StaffedShop(1),
                out var world, out reason), Is.True, reason);
            for (int i = 2; i <= 4; i++)
            {
                Admit(world);
                AdvanceUntil(world, () => world.Shops.TotalExited == i);
            }
            Assert.That(world.Patrons.TryRead(deferred, out var prior), Is.True);
            Assert.That(prior.HasOffer, Is.False);
            string unserved = Admit(world);
            Assert.That(world.Residents.TryGainTrait(unserved, "trait:quartermaster"), Is.True);
            world.Shops.BeginEvacuation();
            AdvanceUntil(world, () => world.Shops.TotalExited == 5);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out reason),
                Is.True, reason);
            Assert.That(loaded.Patrons.TryRead(unserved, out var guest), Is.True);
            Assert.That(guest.Favor, Is.Zero);
            Assert.That(loaded.Residents.GetTraits(unserved).Any(trait => trait.Id == "trait:quartermaster"), Is.True);
        }

        // Run explicitly through Unity -executeMethod. Both arms execute 1,000 real checkout and departure cycles.
        public static void MeasureSandboxPatronRetention()
        {
            RemovingAnArrivalOriginPreservesGuestsAndKin();
            RecentLimitKeepsSpecialGuestsAndRemovesTheOldestOrdinaryGuest();
            DeferredOffersAndUnservedPersonalHistorySurviveDeparture();
            string folder = Path.GetDirectoryName(Path.GetFullPath(Application.consoleLogPath));
            var high = Measure(1000, "before");
            var low = Measure(128, "after");
            Assert.That(low.revenue, Is.EqualTo(high.revenue));
            string result = JsonUtility.ToJson(new RetentionComparison { before = high, after = low }, true);
            File.WriteAllText(Path.Combine(folder, "patron-retention-comparison.json"), result);
            Debug.Log("PATRON_RETENTION " + result);

            RetentionResult Measure(int capacity, string label)
            {
                var world = StaffedShop(capacity);
                const int visits = 1000;
                for (int i = 1; i <= visits; i++)
                {
                    Admit(world);
                    AdvanceUntil(world, () => world.Shops.TotalExited == i);
                }
                var data = new GridSandboxSaveData { version = 2, world = GridWorldPersistence.CaptureForSceneReload(world) };
                var saved = data.world;
                Assert.That(saved.shops.completedSales, Is.EqualTo(visits));
                Assert.That(saved.patrons.patrons.Length, Is.EqualTo(capacity));
                Assert.That(saved.awayBodies.Length, Is.EqualTo(capacity));
                Assert.That(saved.residents.visitors.Length, Is.EqualTo(capacity));
                Assert.That(saved.residents.relationships.Length, Is.EqualTo(capacity));
                string file = Path.Combine(folder, "patron-retention-" + label + ".grid.gz");
                GridSandboxSaveFile.Write(file, data);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridSandboxSaveFile.Read(file).world, world, out var loaded,
                    out var error), Is.True, error);
                Assert.That(loaded.Shops.CompletedSales, Is.EqualTo(visits));
                return new RetentionResult { capacity = capacity, completedSales = visits, revenue = saved.shops.revenue,
                    patrons = saved.patrons.patrons.Length, awayBodies = saved.awayBodies.Length, profiles = saved.residents.visitors.Length,
                    relationships = saved.residents.relationships.Length, utf8JsonBytes = Encoding.UTF8.GetByteCount(JsonUtility.ToJson(data)),
                    gzipBytes = new FileInfo(file).Length };
            }
        }

        [Serializable] private sealed class RetentionComparison { public RetentionResult before, after; }
        [Serializable] private sealed class RetentionResult
        {
            public int capacity, completedSales, patrons, awayBodies, profiles, relationships, utf8JsonBytes;
            public long revenue, gzipBytes;
        }

        [Test]
        public static void ReturningPatronKeepsIdentityAndDecidesOncePerVisit()
        {
            var world = World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, 2, height: 3);
            const string water = "drinking-water";
            var entrance = new CellCoord(0, 0);
            Assert.That(world.Facilities.TryPlaceForSetup("shelf", "shop-shelf", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("checkout", "shop-checkout", new CellCoord(12, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("shelf", water, 4), Is.True);
            Assert.That(world.Shops.TryAssignCashier("checkout", ResidentNeedTests.Person), Is.True);
            Assert.That(world.Shops.TryAdmit(entrance, 10, 1), Is.True);
            string id = world.Shops.Customers.Single().CharacterId;
            Assert.That(world.Residents.TryGainTrait(id, "trait:quartermaster"), Is.True);
            var initial = Patron();
            Assert.That(initial.OriginId, Is.Not.Empty);
            Assert.That(initial.FavoriteItemId, Is.Not.Empty);
            Assert.That(initial.Favor, Is.Zero);
            Assert.That(world.TryRecruitCharacter(id), Is.False);
            Pay(1);
            Assert.That(world.Residents.AffinityBetween(id, ResidentNeedTests.Person), Is.EqualTo(1));
            Assert.That(world.Residents.AffinityBetween(ResidentNeedTests.Person, id), Is.Zero);
            Assert.That(Patron().HasOffer, Is.False);
            Exit(1);
            Assert.That(Patron().IsVisiting, Is.False);
            Assert.That(world.Facilities.TryPlaceForSetup("spare-table", "table", new CellCoord(17, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryReserveSeat("spare-table", id, out _), Is.False);
            Reload();
            Revisit(2);
            Pay(2);
            Assert.That(world.Patrons.AvailableOffers, Does.Contain(id));
            Reload();
            Assert.That(Patron().Favor, Is.EqualTo(2));
            Assert.That(Patron().HasOffer, Is.True);
            Assert.That(History("journal:kin-history"), Is.EqualTo(1), "Reload must not replay the proposal.");
            Exit(2);
            Assert.That(world.Patrons.AvailableOffers, Is.Empty);
            Revisit(3);
            Assert.That(world.TryDeclinePatronOffer(id, out var declined), Is.True, declined);
            Reload();
            Pay(3);
            Assert.That(world.Patrons.AvailableOffers, Is.Empty);
            Assert.That(world.TryRecruitCharacter(id), Is.False);
            Exit(3);
            Revisit(4);
            Pay(4);
            Assert.That(world.TryRecruitCharacter(id), Is.True);
            Assert.That(world.TryRecruitCharacter(id), Is.False);
            Reload();
            Assert.That(world.Patrons.TryRead(id, out _), Is.False);
            Assert.That(world.TryReadKinOrigin(id, out var origin, out var favorite), Is.True);
            Assert.That(origin, Is.EqualTo(initial.OriginId));
            Assert.That(favorite, Is.EqualTo(initial.FavoriteItemId));
            Assert.That(world.Residents.AffinityBetween(id, ResidentNeedTests.Person), Is.EqualTo(4));
            Assert.That(world.Residents.AffinityBetween(ResidentNeedTests.Person, id), Is.Zero);
            Assert.That(world.Residents.GetTraits(id).Any(trait => trait.Id == "trait:quartermaster"), Is.True);
            Assert.That(History("journal:recruited"), Is.EqualTo(1));
            Assert.That(History("journal:kin-history"), Is.EqualTo(3), "Two proposals and one deferral.");

            int History(string kind) => world.Residents.GetRecentActivity(id).Where(e => e.KindId == kind).Sum(e => e.Count);

            PatronView Patron()
            {
                Assert.That(world.Patrons.TryRead(id, out var guest), Is.True);
                return guest;
            }
            void Reload()
            {
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out var error), Is.True, error);
                world = loaded;
            }
            void Revisit(int visit)
            {
                Assert.That(world.Shops.TryAdmit(entrance, 10, 1), Is.True);
                Assert.That(world.Shops.Customers.Single().CharacterId, Is.EqualTo(id));
                Assert.That(Patron().OriginId, Is.EqualTo(initial.OriginId));
                Assert.That(Patron().FavoriteItemId, Is.EqualTo(initial.FavoriteItemId));
                Assert.That(Patron().Visits, Is.EqualTo(visit));
            }
            void Pay(int expected) => Until(() => world.Shops.CompletedSales == expected);
            void Exit(int expected) => Until(() => world.Shops.TotalExited == expected);
            void Until(Func<bool> ready)
            {
                var air = new EnvironmentStepInputs(20, 70);
                for (int i = 0; i < 1500 && !ready(); i++) world.Tick(.1, air);
                Assert.That(ready(), Is.True, "Customer should complete the trip through the staffed checkout.");
            }
        }
    }
}
