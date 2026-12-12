using System;
using System.Collections;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ShelfOfferSceneTests
    {
        [UnitySetUp] public IEnumerator EnterSandbox() => new GridHostPublicContractTests().EnterSandbox();
        [UnityTearDown] public IEnumerator ExitSandbox() => new GridHostPublicContractTests().ExitSandbox();

        [Test]
        public void TwoShelfSelectionsControlHaulingAndThePurchasedBasket() =>
            Verify(UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>());

        public static void Verify(GridWorldBehaviour host)
        {
            const string woodShelf = "timber-rack", mealShelf = "food-rack", warehouse = "depot", checkout = "till";
            const string person = ResidentNeedTests.Person;
            var original = host.World;
            var mapping = host.Coordinates;
            var inputs = host.EnvironmentInputs;
            var selected = host.Selection.SelectedCell;
            bool enabled = host.enabled;
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var toolbar = root.Q("toolbar");
            bool wasOpen = toolbar.ClassListContains("industry-active");
            var air = new EnvironmentStepInputs(20, 70);
            var world = ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            });
            try
            {
                host.SetEnvironmentInputs(air);
                host.ReplaceWorld(world, mapping);
                Place(woodShelf, "shop-shelf", 3);
                Place(mealShelf, "shop-shelf", 9);
                Place(checkout, "shop-checkout", 11);
                Place(warehouse, "warehouse", 18);
                if (!wasOpen) Submit("facility-panel");
                AssertOffer(woodShelf, "drinking-water", 8);
                AssertOffer(mealShelf, "drinking-water", 8);
                Apply(3, "wood", 1);
                AssertOffer(mealShelf, "drinking-water", 8);
                Apply(9, "meal", 2);
                Inspect(3);
                Assert.That(root.Q<DropdownField>("shelf-item").value, Is.EqualTo("wood"));
                Assert.That(root.Q<IntegerField>("shelf-target").value, Is.EqualTo(1));
                AssertOffer(mealShelf, "meal", 2);
                Assert.That(world.Facilities.CanOfferOnShelf(warehouse, "wood"), Is.False);
                Assert.That(world.Facilities.CanOfferOnShelf(woodShelf, "unknown-item"), Is.False);
                Assert.That(root.Q<DropdownField>("shelf-item").choices, Does.Not.Contain("equipment-item:weapon:longsword"));
                Reject(woodShelf, "unknown-item", 1);
                Reject(woodShelf, "meal", -1);
                Reject(woodShelf, "wood", int.MaxValue);
                AssertOffer(woodShelf, "wood", 1);

                Assert.That(world.Facilities.TryDepositItem(warehouse, "wood", 6), Is.True);
                Assert.That(world.Facilities.TryDepositItem(warehouse, "meal", 4), Is.True);
                Until(() => Worker().Stage == ConstructionWorkerStage.ToRestockSupply, "The resident must reserve warehouse goods.");
                var pickup = Worker();
                Assert.That(pickup.SourceId, Is.EqualTo(warehouse));
                string replacement = pickup.Item == "wood" ? "meal" : "wood";
                int goal = pickup.Item == "wood" ? 1 : 2;
                Reject(pickup.SiteId, replacement, 7);
                AssertOffer(pickup.SiteId, pickup.Item, goal);
                Assert.That(world.Facilities.IncomingUnits(pickup.SiteId, pickup.Item), Is.EqualTo(goal));
                Until(() => Worker().Stage == ConstructionWorkerStage.ToRestockDestination, "The resident must carry the reserved offer.");
                Assert.That(Worker().Bag.Count(pickup.Item), Is.EqualTo(goal));
                Reject(pickup.SiteId, replacement, 7);
                Reload(ResidentNeedTests.Save(world));
                AssertOffer(woodShelf, "wood", 1);
                AssertOffer(mealShelf, "meal", 2);
                Until(() => Stock(woodShelf, "wood") == 1 && Stock(mealShelf, "meal") == 2, "Both rack-specific shipments must arrive.");
                Assert.That(Stock(warehouse, "wood"), Is.EqualTo(5));
                Assert.That(Stock(warehouse, "meal"), Is.EqualTo(2));
                Reject(woodShelf, "meal", 0);
                AssertOffer(woodShelf, "wood", 1);
                Apply(3, "wood", 0);
                Apply(9, "meal", 0);
                Assert.That(world.Shops.TryAssignCashier(checkout, person), Is.True);
                Assert.That(world.Shops.TryAdmit(new CellCoord(2, 0), 10, 1), Is.True);
                Until(() => world.Shops.Customers[0].BasketUnits == 1, "The visitor must lift the timber from its shelf.");
                Assert.That(Stock(woodShelf, "wood"), Is.Zero);
                Assert.That(Stock(mealShelf, "meal"), Is.EqualTo(2));
                // This shelf can sell a new product once it is empty. The visitor still owns an unpaid timber unit.
                Apply(3, "meal", 0);
                var save = ResidentNeedTests.Save(world);
                var line = save.shops.customers.Single().basket.Single();
                Assert.That(line.shelf, Is.EqualTo(woodShelf));
                Assert.That(line.item, Is.EqualTo("wood"));
                Assert.That(line.unitPrice, Is.EqualTo(3));
                Reload(save);
                AssertOffer(woodShelf, "meal", 0);
                AssertOffer(mealShelf, "meal", 0);
                Assert.That(ResidentNeedTests.Save(world).shops.customers.Single().basket.Single().item, Is.EqualTo("wood"));
                Until(() => world.Shops.TotalExited == 1, "The visitor must pay for the original timber unit after reload.");
                Assert.That(world.Shops.TryAdmit(new CellCoord(8, 0), 10, 1), Is.True);
                Until(() => world.Shops.TotalExited == 2, "The second visitor must buy a meal.");
                Assert.That(world.Shops.CompletedSales, Is.EqualTo(2));
                Assert.That(world.Shops.Revenue, Is.EqualTo(6));
                Assert.That(world.Shops.ReturnedUnits, Is.Zero);
                Assert.That(Stock(mealShelf, "meal"), Is.EqualTo(1));
                Assert.That(Stock(woodShelf, "meal"), Is.Zero);
                Assert.That(Stock(warehouse, "wood"), Is.EqualTo(5));
                Assert.That(Stock(warehouse, "meal"), Is.EqualTo(2));
            }
            finally
            {
                if (toolbar.ClassListContains("industry-active") != wasOpen) Submit("facility-panel");
                host.ReplaceWorld(original, mapping);
                host.SetEnvironmentInputs(inputs);
                if (selected.HasValue) host.Selection.TrySelect(mapping.GetCellCenterWorld(selected.Value));
                host.enabled = enabled;
            }

            void Place(string id, string definition, int x) =>
                Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var reason), Is.True, reason);

            void Inspect(int x)
            {
                Assert.That(host.Selection.TrySelect(mapping.GetCellCenterWorld(new CellCoord(x, 0))), Is.True);
                Submit("facility-inspect");
            }

            void Apply(int x, string item, int target)
            {
                Inspect(x);
                var field = root.Q<DropdownField>("shelf-item");
                Assert.That(field.choices, Does.Contain(item));
                field.value = item;
                root.Q<IntegerField>("shelf-target").value = target;
                Submit("shelf-apply");
                AssertOffer(x == 3 ? woodShelf : mealShelf, item, target);
            }

            void Submit(string name)
            {
                var button = root.Q<Button>(name);
                Assert.That(button, Is.Not.Null, name);
                Assert.That(button.enabledInHierarchy, Is.True, name);
                using var submit = NavigationSubmitEvent.GetPooled();
                submit.target = button;
                button.SendEvent(submit);
            }

            void AssertOffer(string id, string item, int units)
            {
                Assert.That(world.Facilities.TryReadShelfOffer(id, out string actualItem, out int actualTarget), Is.True, id);
                Assert.That(actualItem, Is.EqualTo(item), id);
                Assert.That(actualTarget, Is.EqualTo(units), id);
            }

            void Reject(string id, string item, int units)
            {
                Assert.That(world.Facilities.TryConfigureShelf(id, item, units, out var reason), Is.False);
                Assert.That(reason, Is.Not.Null.And.Not.Empty);
            }

            int Stock(string id, string item)
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var facility), Is.True);
                return facility.Inventory.Count(item);
            }

            ConstructionWorkerSnapshot Worker()
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(person, out var worker), Is.True);
                return worker;
            }

            void Until(Func<bool> condition, string expectation)
            {
                for (int step = 0; step < 1200 && !condition(); step++) world.Tick(.1, air);
                Assert.That(condition(), Is.True, expectation);
            }

            void Reload(GridWorldSaveData data)
            {
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out var error), Is.True, error);
                world = restored;
                host.ReplaceWorld(world, mapping);
            }
        }
    }
}
