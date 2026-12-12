using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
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
    public static class CustomerRestContractTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        [Test]
        public static void OpenRoleActionExecutesOfferedHandlerWithoutEnumRegistration()
        {
            var action = ScriptableObject.CreateInstance<CharacterRoleActionSO>();
            var tree = ScriptableObject.CreateInstance<CharacterRoleTreeSO>();
            try
            {
                using (var data = new SerializedObject(action))
                {
                    data.FindProperty("actionKey").stringValue = "test:inspect-map";
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(tree))
                {
                    var behaviors = data.FindProperty("behaviors"); behaviors.arraySize = 1;
                    behaviors.GetArrayElementAtIndex(0).objectReferenceValue = action;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                int calls = 0;
                var compiled = tree.Compile();
                Assert.That(compiled.TryExecute(new[] { new CharacterActionOffer("test:inspect-map", () => calls++) }), Is.True);
                Assert.That(calls, Is.EqualTo(1));
                Assert.That(compiled.TryExecute(new[] { new CharacterActionOffer(CharacterActionKeys.VisitShop, () => calls++) }), Is.False);
                Assert.That(calls, Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(action); Object.DestroyImmediate(tree); }
        }

        [Test]
        public static void CustomerReachesClaimsAndResumesSleepingFacilityAcrossReload()
        {
            var world = Create();
            PlaceBed(world, "guest-bed", 8);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            string id = world.Shops.Customers.Single().CharacterId;
            double initial = ResidentNeedTests.Read(world, id, "need:sleep");
            Until(world, () => world.Shops.Customers.Single().RestServiceId == "guest-bed");
            Assert.That(world.Shops.Customers.Single().RestServiceId, Is.EqualTo("guest-bed"));
            Assert.That(world.Shops.Customers.Single().IsResting, Is.False);
            Assert.That(ResidentNeedTests.Read(world, id, "need:sleep"), Is.EqualTo(initial).Within(1e-6));
            Assert.That(world.Facilities.TryGetSnapshot("guest-bed", out var bed), Is.True);
            Assert.That(bed.SeatHolder(0), Is.EqualTo(id));
            Assert.That(world.Facilities.TryReserveSeat("guest-bed", "second-guest", out _), Is.False);
            var missingRestOwner = ResidentNeedTests.Save(world);
            missingRestOwner.shops.customers.Single().restService = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(missingRestOwner, world, out _, out var rejected), Is.False);
            Assert.That(rejected, Does.Contain("manual seat"), "A saved seat must be declared by the customer's rest owner.");
            world = Reload(world);
            Until(world, () => world.Shops.Customers.Single().IsResting);
            world.Tick(.2, Ambient);
            double rested = ResidentNeedTests.Read(world, id, "need:sleep");
            double elapsed = world.Shops.Customers.Single().RestElapsed;
            Assert.That(rested, Is.GreaterThan(initial));
            world = Reload(world);
            Assert.That(world.Shops.Customers.Single().IsResting, Is.True);
            Assert.That(world.Shops.Customers.Single().RestElapsed, Is.EqualTo(elapsed).Within(1e-6));
            Assert.That(ResidentNeedTests.Read(world, id, "need:sleep"), Is.EqualTo(rested).Within(1e-6));
            world.Tick(.1, Ambient);
            Assert.That(ResidentNeedTests.Read(world, id, "need:sleep"), Is.GreaterThan(rested));
            world.Shops.BeginEvacuation();
            world.Tick(.1, Ambient);
            Assert.That(world.Facilities.TryGetSnapshot("guest-bed", out bed), Is.True);
            Assert.That(bed.OccupiedSeats, Is.Zero);
            Assert.That(world.Shops.Customers.Single().RestServiceId, Is.Null);
        }

        [Test]
        public static void CustomerSkipsUnreachableSleepingFacilityAndReleasesRemovedBed()
        {
            var world = Create();
            PlaceBed(world, "blocked-bed", 8);
            Assert.That(world.TryChangeBoundaries(Enumerable.Range(0, world.Grid.Height).Select(y =>
                new BoundaryEdit(new BoundaryCoord(7, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall))).ToArray(), out _, out _), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            world.Tick(.1, Ambient);
            Assert.That(world.Shops.Customers.Single().RestServiceId, Is.Null);
            PlaceBed(world, "reachable-bed", 1);
            Until(world, () => world.Shops.Customers.Single().RestServiceId == "reachable-bed");
            Until(world, () => world.Shops.Customers.Single().IsResting);
            string id = world.Shops.Customers.Single().CharacterId;
            double sleep = ResidentNeedTests.Read(world, id, "need:sleep");
            Assert.That(world.TryRemove("reachable-bed", out _, out _), Is.False, "An occupied sleeping facility is protected from removal.");
            Assert.That(world.Facilities.TryGetSnapshot("reachable-bed", out var claimed), Is.True);
            Assert.That(claimed.SeatHolder(0), Is.EqualTo(id));
            world.Shops.BeginEvacuation();
            world.Tick(.1, Ambient);
            Assert.That(world.Shops.Customers.Single().RestServiceId, Is.Null);
            Assert.That(ResidentNeedTests.Read(world, id, "need:sleep"), Is.EqualTo(sleep).Within(1e-6));
            Assert.That(world.TryRemove("reachable-bed", out _, out _), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void SleepSupplyIsReservedAndConsumedOnceAcrossReload(bool assisted)
        {
            var world = Create(suppliedBed: true);
            const string bed = "supply-bed", item = "drinking-water";
            Assert.That(world.Facilities.TryPlaceForSetup(bed, "supply-bed-type", new CellCoord(8, 0), 0, out var error), Is.True, error);
            string subject;
            if (assisted)
            {
                subject = "sleep-dependent";
                const string parent = ResidentNeedTests.Person, other = "other-parent";
                foreach (string id in new[] { subject, other })
                {
                    Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(1, 0), 4), Is.True);
                    Assert.That(world.Residents.TryEnroll(id), Is.True);
                }
                Assert.That(world.Construction.Workforce.SetPaused(other, true), Is.True);
                Assert.That(world.Construction.Workforce.SetPaused(parent, false), Is.True);
                var save = ResidentNeedTests.Save(world);
                save.construction.workers.Single(w => w.id == subject).body.ageYears = 0;
                save.residents.parentage = new[] { new DungeonStory.World.Relationships.SavedParents
                    { child = subject, parent = parent, otherParent = other } };
                save.residents.actors.Single(row => row.id == parent).needs.Single(need => need.id == "need:sleep").value = 1;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out world, out error), Is.True, error);
            }
            else
            {
                Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
                subject = world.Shops.Customers.Single().CharacterId;
            }
            world.Tick(.2, Ambient);
            double initial = ResidentNeedTests.Read(world, subject, "need:sleep");
            Assert.That(world.Facilities.TryGetSnapshot(bed, out var empty), Is.True);
            Assert.That(empty.OccupiedSeats, Is.Zero);
            Assert.That(world.Facilities.TryDepositItem(bed, item, 1), Is.True);
            Until(world, () => world.Facilities.TryGetSnapshot(bed, out var stock) && stock.OccupiedSeats == 1);
            Assert.That(world.Facilities.TryWithdrawItem(bed, item, 1), Is.False, "A second worker cannot take the reserved supply.");
            Assert.That(ResidentNeedTests.Read(world, subject, "need:sleep"), Is.EqualTo(initial).Within(1e-6));
            world = Reload(world);
            double afterReload = ResidentNeedTests.Read(world, subject, "need:sleep");
            for (int i = 0; i < 1200 && ResidentNeedTests.Read(world, subject, "need:sleep") <= afterReload; i++)
                world.Tick(.1, Ambient);
            Assert.That(ResidentNeedTests.Read(world, subject, "need:sleep"), Is.GreaterThan(afterReload), State());

            string State()
            {
                world.Facilities.TryGetSnapshot(bed, out var facility);
                world.Construction.Workforce.TryReadWorker(subject, out var child);
                world.Construction.Workforce.TryReadWorker(ResidentNeedTests.Person, out var parent);
                world.Medicine.TryReadChildcare(subject, out var helper, out var task);
                return $"Assisted={assisted} child={child.Cell} parent={parent.Cell} helper={helper} task={task} stock={facility.Inventory.Count(item)} seats={facility.OccupiedSeats}";
            }
            double rested = ResidentNeedTests.Read(world, subject, "need:sleep");
            world = Reload(world);
            world.Tick(.2, Ambient);
            Assert.That(ResidentNeedTests.Read(world, subject, "need:sleep"), Is.GreaterThan(rested));
            Assert.That(world.Facilities.TryGetSnapshot(bed, out var after), Is.True);
            Assert.That(after.Inventory.Count(item), Is.Zero);
        }

        internal static GridWorld Create(bool suppliedBed = false, Action<SerializedObject> configureBed = null)
        {
            var tree = ScriptableObject.CreateInstance<CharacterRoleTreeSO>();
            var rest = ScriptableObject.CreateInstance<CharacterRoleActionSO>();
            var shop = ScriptableObject.CreateInstance<CharacterRoleActionSO>();
            const string folder = "Assets/Settings/World/SandboxContent/";
            var sleep = suppliedBed ? Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentActivitySO>(folder + "Sleep in a bed.asset")) : null;
            var use = suppliedBed ? Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentFacilityUseSO>(folder + "Bed use.asset")) : null;
            var bed = suppliedBed ? Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder + "Bed.asset")) : null;
            var stock = suppliedBed ? ScriptableObject.CreateInstance<FacilityInventorySO>() : null;
            var ownedDistress = new List<ResidentDistressSO>();
            var ownedBreakdowns = new Dictionary<ResidentBreakdownSO, ResidentBreakdownSO>();
            try
            {
                SetKey(rest, CharacterActionKeys.Rest); SetKey(shop, CharacterActionKeys.VisitShop);
                using (var data = new SerializedObject(tree))
                {
                    var behaviors = data.FindProperty("behaviors"); behaviors.arraySize = 2;
                    behaviors.GetArrayElementAtIndex(0).objectReferenceValue = rest;
                    behaviors.GetArrayElementAtIndex(1).objectReferenceValue = shop;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                if (suppliedBed)
                {
                    using var restSettings = new SerializedObject(use);
                    restSettings.FindProperty("supplyTag").objectReferenceValue = AssetDatabase.LoadAssetAtPath<WorldTagSO>(folder + "Drink.asset");
                    restSettings.ApplyModifiedPropertiesWithoutUndo();
                    using var action = new SerializedObject(sleep);
                    action.FindProperty("action").objectReferenceValue = use;
                    action.ApplyModifiedPropertiesWithoutUndo();
                    using var definition = new SerializedObject(bed);
                    definition.FindProperty("id").stringValue = "supply-bed-type";
                    var features = definition.FindProperty("features");
                    int index = Enumerable.Range(0, features.arraySize).Single(i =>
                        features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityInventorySO);
                    features.GetArrayElementAtIndex(index).objectReferenceValue = stock;
                    configureBed?.Invoke(definition);
                    definition.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(data =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(data, .8f);
                    ResidentNeedTests.ConfigureNeed(data, "need:sleep", 0, 0);
                    data.FindProperty("customerTree").objectReferenceValue = tree;
                    data.FindProperty("maxBreakdownChance").floatValue = 0;
                    if (!suppliedBed) return;
                    var activities = data.FindProperty("activities");
                    for (int i = 0; i < activities.arraySize; i++)
                        if (activities.GetArrayElementAtIndex(i).objectReferenceValue.name == "Sleep in a bed")
                            activities.GetArrayElementAtIndex(i).objectReferenceValue = sleep;
                    var distress = data.FindProperty("sustainedNeeds");
                    var originalSleep = AssetDatabase.LoadAssetAtPath<ResidentActivitySO>(folder + "Sleep in a bed.asset");
                    for (int i = 0; i < distress.arraySize; i++)
                    {
                        var original = (ResidentDistressSO)distress.GetArrayElementAtIndex(i).objectReferenceValue;
                        using var read = new SerializedObject(original);
                        var episodes = read.FindProperty("breakdowns");
                        bool affected = read.FindProperty("recoveryActivity").objectReferenceValue == originalSleep;
                        for (int j = 0; j < episodes.arraySize; j++)
                        {
                            var episode = (ResidentBreakdownSO)episodes.GetArrayElementAtIndex(j).objectReferenceValue;
                            using var episodeInput = new SerializedObject(episode);
                            if (episodeInput.FindProperty("recoveryActivity").objectReferenceValue != originalSleep &&
                                episodeInput.FindProperty("aftercareActivity").objectReferenceValue != originalSleep) continue;
                            affected = true;
                            if (ownedBreakdowns.ContainsKey(episode)) continue;
                            var episodeCopy = Object.Instantiate(episode);
                            ownedBreakdowns.Add(episode, episodeCopy);
                            using var episodeEdit = new SerializedObject(episodeCopy);
                            foreach (string field in new[] { "recoveryActivity", "aftercareActivity" })
                                if (episodeEdit.FindProperty(field).objectReferenceValue == originalSleep)
                                    episodeEdit.FindProperty(field).objectReferenceValue = sleep;
                            episodeEdit.ApplyModifiedPropertiesWithoutUndo();
                        }
                        if (!affected) continue;
                        var copy = Object.Instantiate(original);
                        ownedDistress.Add(copy);
                        using var edit = new SerializedObject(copy);
                        if (edit.FindProperty("recoveryActivity").objectReferenceValue == originalSleep)
                            edit.FindProperty("recoveryActivity").objectReferenceValue = sleep;
                        var copiedEpisodes = edit.FindProperty("breakdowns");
                        for (int j = 0; j < copiedEpisodes.arraySize; j++)
                            if (ownedBreakdowns.TryGetValue((ResidentBreakdownSO)copiedEpisodes.GetArrayElementAtIndex(j).objectReferenceValue, out var episodeCopy))
                                copiedEpisodes.GetArrayElementAtIndex(j).objectReferenceValue = episodeCopy;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                        distress.GetArrayElementAtIndex(i).objectReferenceValue = copy;
                    }
                }, catalog =>
                {
                    if (!suppliedBed) return;
                    var facilities = catalog.FindProperty("facilities");
                    int index = facilities.arraySize++;
                    facilities.GetArrayElementAtIndex(index).objectReferenceValue = bed;
                }, height: 3);
                Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup("guest-shelf", "shop-shelf", new CellCoord(4, 0), 0, out var error), Is.True, error);
                Assert.That(world.Facilities.TryDepositItem("guest-shelf", "drinking-water", 2), Is.True);
                return world;
            }
            finally
            {
                Object.DestroyImmediate(tree); Object.DestroyImmediate(rest); Object.DestroyImmediate(shop);
                Object.DestroyImmediate(sleep); Object.DestroyImmediate(use); Object.DestroyImmediate(bed); Object.DestroyImmediate(stock);
                foreach (var definition in ownedDistress) Object.DestroyImmediate(definition);
                foreach (var definition in ownedBreakdowns.Values) Object.DestroyImmediate(definition);
            }
        }
        private static void SetKey(CharacterRoleActionSO action, string key)
        {
            using var data = new SerializedObject(action);
            data.FindProperty("actionKey").stringValue = key;
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void PlaceBed(GridWorld world, string id, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, "bed", new CellCoord(x, 0), 0, out var error), Is.True, error);
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        private static void Until(GridWorld world, Func<bool> observed)
        {
            for (int i = 0; i < 800 && !observed(); i++) world.Tick(.1, Ambient);
            Assert.That(observed(), Is.True);
        }
    }
}
