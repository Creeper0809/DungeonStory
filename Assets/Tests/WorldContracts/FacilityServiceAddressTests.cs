using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityServiceAddressTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        public static void Verify() => ANewTapPreservesLegacyCashiersCustomersAndReceipts();

        [Test]
        public static void ANewTapPreservesLegacyCashiersCustomersAndReceipts()
        {
            var blueprint = Object.Instantiate(Load<FacilityBlueprintSO>("Shop checkout"));
            try
            {
                var basin = Features(Load<FacilityBlueprintSO>("Washbasin"));
                var tap = basin.OfType<FacilityInteractionSO>().Single();
                var original = Features(blueprint).Where(feature => feature is not FacilitySeatsSO)
                    .Concat(basin.Where(feature => feature != tap)).ToArray();
                Configure(original);
                var world = World();
                Assert.That(world.Facilities.TryPlaceForSetup("fixture", blueprint.Id, new CellCoord(5, 0), 0, out var error), Is.True, error);
                Assert.That(world.Facilities.TryPlaceForSetup("rack", "shop-shelf", new CellCoord(9, 0), 0, out error), Is.True, error);
                Assert.That(world.Facilities.TryDepositItem("rack", "drinking-water", 2), Is.True);
                Assert.That(world.Shops.TryAssignCashier("fixture", ResidentNeedTests.Person), Is.True);
                Assert.That(world.Facilities.TryGetSnapshot("fixture", out var oldFixture), Is.True);
                string checkout = oldFixture.Definition.InteractionStationId("fixture", FacilityInteractionKind.Checkout);
                Assert.That(world.Shops.TryAdmit(new CellCoord(7, 0), 10, 1), Is.True);
                Until(world, () => world.Shops.TotalExited == 1);
                Assert.That(world.Shops.TryAdmit(new CellCoord(7, 0), 10, 1), Is.True);
                Until(world, () => world.Shops.Customers.Any(row => row.Phase == ShopPhase.Paying && row.Progress > 0));
                var saved = ResidentNeedTests.Save(world);
                // Recreate the addresses emitted by the pre-qualified save format.
                saved.shops.cashiers.Single().checkout = "fixture";
                saved.shops.tills.Single().checkout = "fixture";
                foreach (var customer in saved.shops.customers)
                {
                    if (!string.IsNullOrEmpty(customer.checkout)) customer.checkout = "fixture";
                    if (!string.IsNullOrEmpty(customer.shelf)) customer.shelf = "rack";
                    foreach (var line in customer.basket) line.shelf = "rack";
                }
                Configure(original.Concat(new FacilityFeatureSO[] { tap }).ToArray());
                var reference = World();
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, reference, out world, out error), Is.True, error);
                Assert.That(world.Facilities.TryGetSnapshot("fixture", out var current), Is.True);
                Assert.That(current.Definition.InteractionStationId("fixture", FacilityInteractionKind.Checkout), Is.EqualTo(checkout));
                Assert.That(current.Definition.FindInteraction(FacilityInteractionKind.Tap), Is.Not.Null);
                Assert.That(world.Shops.TryReadAssignedCheckout(ResidentNeedTests.Person, out var assigned), Is.True);
                Assert.That(assigned, Is.EqualTo(checkout));
                Assert.That(world.Shops.Customers.Single().CheckoutId, Is.EqualTo(checkout));
                Assert.That(world.Shops.TryReadFixedStaff("fixture", out var fixedStaff), Is.True);
                Assert.That(fixedStaff, Is.EqualTo(ResidentNeedTests.Person));
                Assert.That(world.Shops.TryAssignCashier("fixture", ResidentNeedTests.Person), Is.False, "The physical alias resolves to the already pinned assignment.");
                Assert.That(world.Construction.Workforce.TryAdd("other", new CellCoord(2, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll("other"), Is.True);
                Assert.That(world.Shops.TryAssignCashier("fixture", "other"), Is.False);
                Assert.That(world.Shops.TryAssignCashier(checkout, "other"), Is.False);
                Until(world, () => world.Shops.TotalExited == 2);
                Assert.That(world.Shops.CompletedSales, Is.EqualTo(2));
                Assert.That(world.Shops.Revenue, Is.EqualTo(6));
                Assert.That(world.Shops.TryReadShopRoom("fixture", out var room), Is.True);
                Assert.That(room.CheckoutCount, Is.EqualTo(1));
                Assert.That(room.CashierCount, Is.EqualTo(1));
                Assert.That(room.CompletedSales, Is.EqualTo(2));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                    out var twice, out error), Is.True, error);
                Assert.That(twice.Shops.TryReadAssignedCheckout(ResidentNeedTests.Person, out assigned), Is.True);
                Assert.That(assigned, Is.EqualTo(checkout));

                GridWorld World() => ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine);
                    routine.FindProperty("workSeconds").floatValue = 120;
                    routine.FindProperty("freeSeconds").floatValue = 0;
                }, catalog =>
                {
                    var facilities = catalog.FindProperty("facilities");
                    int index = facilities.arraySize++;
                    facilities.GetArrayElementAtIndex(index).objectReferenceValue = blueprint;
                });
                void Configure(FacilityFeatureSO[] features)
                {
                    using var edit = new SerializedObject(blueprint);
                    edit.FindProperty("id").stringValue = "contract-expand-checkout";
                    var list = edit.FindProperty("features");
                    list.arraySize = features.Length;
                    for (int i = 0; i < features.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = features[i];
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            finally { Object.DestroyImmediate(blueprint); }
        }

        private static FacilityFeatureSO[] Features(FacilityBlueprintSO blueprint)
        {
            using var edit = new SerializedObject(blueprint);
            var list = edit.FindProperty("features");
            return Enumerable.Range(0, list.arraySize).Select(i => (FacilityFeatureSO)list.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
        }
        private static T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + name + ".asset");
        private static void Until(GridWorld world, Func<bool> ready)
        {
            for (int i = 0; i < 1200 && !ready(); i++) world.Tick(.1, Ambient);
            Assert.That(ready(), Is.True, "The expanded service must keep its live worker and customer progression.");
        }
    }
}
