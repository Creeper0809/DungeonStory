using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Fire.Work;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class MultiFireWorkItemContractTests
    {
        private const string Alternative = "contract:extinguishing-sand";

        [Test]
        public static void AllowedItemDefinitionCopiesOrderedInputAndRejectsInvalidLists()
        {
            var input = new[] { FireWorldTests.Water, Alternative };
            var definition = new FireWorkDefinition(input, 6, .5);
            input[0] = "wood";
            Assert.That(definition.AllowedItems, Is.EqualTo(new[] { FireWorldTests.Water, Alternative }));
            Assert.That(definition.CarryUnits, Is.EqualTo(6));
            Assert.That(definition.BurstSeconds, Is.EqualTo(.5));
            Assert.Throws<ArgumentException>(() => new FireWorkDefinition(Array.Empty<string>(), 6, .5));
            Assert.Throws<ArgumentException>(() => new FireWorkDefinition(new[] { FireWorldTests.Water, FireWorldTests.Water }, 6, .5));
            Assert.Throws<ArgumentException>(() => new FireWorkDefinition(new[] { "" }, 6, .5));
        }

        [Test]
        public static void SecondAllowedItemExtinguishesAndRecordsOnceAcrossLoadedJson()
        {
            using var fixture = new Fixture();
            var world = fixture.Create(0, 12);
            FireWorldTests.Ignite(world);
            FireWorldTests.AdvanceUntil(world, () => Carried(world, Alternative) > 0, "Second allowed supply was not collected.");
            Assert.That(Physical(world, Alternative), Is.EqualTo(12));
            AssertDuties(world, Alternative, true);
            world = FireWorldTests.Reload(world);
            AssertDuties(world, Alternative, true);
            FireWorldTests.AdvanceUntil(world, () => world.Fire.TryRead(FireWorldTests.Kitchen, out var fire) && !fire.Burning,
                "Alternative supply did not extinguish the actual fire.");
            Assert.That(Physical(world, Alternative), Is.EqualTo(8));
            Assert.That(Physical(world, FireWorldTests.Water), Is.Zero);
            Assert.That(Records(world), Is.EqualTo(1));
            world = FireWorldTests.Reload(world);
            for (int i = 0; i < 20; i++) world.Tick(.1, FireWorldTests.Ambient);
            Assert.That(Physical(world, Alternative), Is.EqualTo(8));
            Assert.That(Records(world), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void EqualCostUsesFirstAllowedItemAndCancellationPreservesPhysicalCargo(bool collected)
        {
            using var fixture = new Fixture();
            var world = fixture.Create(12, 12);
            FireWorldTests.Ignite(world);
            FireWorldTests.AdvanceUntil(world, () => collected ? Carried(world, FireWorldTests.Water) > 0 :
                world.Construction.SupplySnapshots.Single(row => row.Id == FireWorldTests.Stock).Inventory.Available(FireWorldTests.Water) < 12,
                "First allowed supply was not reserved.");
            AssertDuties(world, FireWorldTests.Water, collected);
            Assert.That(Carried(world, Alternative), Is.Zero, "One trip must not mix allowed kinds.");
            Assert.That(Physical(world, Alternative), Is.EqualTo(12));
            world = FireWorldTests.Reload(world);
            AssertDuties(world, FireWorldTests.Water, collected);
            foreach (var actor in new[] { ResidentNeedTests.Person, FireWorldTests.Other })
                Assert.That(world.Residents.TrySetWorkPriority(actor, ResidentWorkKinds.Firefighting, 0), Is.True);
            world.Tick(.1, FireWorldTests.Ambient);
            world = FireWorldTests.Reload(world);
            Assert.That(GridWorldPersistence.CaptureForSceneReload(world).fireDuties, Is.Empty);
            Assert.That(Physical(world, FireWorldTests.Water), Is.EqualTo(12));
            Assert.That(Physical(world, Alternative), Is.EqualTo(12));
            Assert.That(Records(world), Is.Zero);
            foreach (var actor in new[] { ResidentNeedTests.Person, FireWorldTests.Other })
                Assert.That(world.Residents.TrySetWorkPriority(actor, ResidentWorkKinds.Firefighting, 1), Is.True);
            FireWorldTests.AdvanceUntil(world, () => world.Fire.TryRead(FireWorldTests.Kitchen, out var fire) && !fire.Burning,
                "Cancelled supply duty did not retry.");
            Assert.That(Physical(world, FireWorldTests.Water) + Physical(world, Alternative), Is.EqualTo(20));
            Assert.That(Records(world), Is.EqualTo(1));
        }

        [TestCase(null)]
        [TestCase("wood")]
        public static void InvalidSavedDutyItemRejectsWithoutChangingLiveReservation(string item)
        {
            using var fixture = new Fixture();
            var world = fixture.Create(12, 12);
            FireWorldTests.Ignite(world);
            FireWorldTests.AdvanceUntil(world, () => GridWorldPersistence.CaptureForSceneReload(world).fireDuties.Length == 1,
                "No live fire duty.");
            var saved = ResidentNeedTests.Save(world);
            var duty = saved.fireDuties.Single();
            Assert.That(duty.item, Is.EqualTo(FireWorldTests.Water));
            var before = world.Construction.SupplySnapshots.Single(row => row.Id == FireWorldTests.Stock).Inventory;
            int available = before.Available(FireWorldTests.Water);
            duty.item = item;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out var reason), Is.False, reason);
            Assert.That(Physical(world, FireWorldTests.Water), Is.EqualTo(12));
            Assert.That(Physical(world, Alternative), Is.EqualTo(12));
            Assert.That(world.Construction.SupplySnapshots.Single(row => row.Id == FireWorldTests.Stock).Inventory.Available(FireWorldTests.Water), Is.EqualTo(available));
            AssertDuties(world, FireWorldTests.Water, false);
        }

        private static void AssertDuties(GridWorld world, string item, bool collected)
        {
            var duties = GridWorldPersistence.CaptureForSceneReload(world).fireDuties;
            Assert.That(duties.Length, Is.EqualTo(1));
            Assert.That(duties[0].item, Is.EqualTo(item));
            Assert.That(duties[0].collected, Is.EqualTo(collected));
        }
        private static int Physical(GridWorld world, string item) => world.Construction.SupplySnapshots.Sum(row => row.Inventory.Count(item)) + Carried(world, item);
        private static int Carried(GridWorld world, string item) => world.Construction.Workforce.WorkerSnapshots.Sum(row => row.Bag.Count(item));
        private static int Records(GridWorld world) => world.Construction.Workforce.WorkerSnapshots.Sum(worker =>
            world.Residents.GetRecentActivity(worker.Id).Where(row => row.Description.Contains("진화 · " + FireWorldTests.Kitchen)).Sum(row => row.Count));

        private sealed class Fixture : IDisposable
        {
            private FireResponseWorkSO response;
            private WorldItemSO sand;
            public GridWorld Create(int water, int alternative)
            {
                var world = FireWorldTests.Create(water, configureCatalog: catalog =>
                {
                    var items = catalog.FindProperty("items");
                    var waterItem = Enumerable.Range(0, items.arraySize).Select(i => (WorldItemSO)items.GetArrayElementAtIndex(i).objectReferenceValue).Single(row => row.Id == FireWorldTests.Water);
                    sand = Object.Instantiate(waterItem);
                    using (var input = new SerializedObject(sand))
                    {
                        input.FindProperty("id").stringValue = Alternative;
                        input.FindProperty("displayName").stringValue = "소화 모래";
                        input.ApplyModifiedPropertiesWithoutUndo();
                    }
                    int index = items.arraySize++;
                    items.GetArrayElementAtIndex(index).objectReferenceValue = sand;
                    response = Object.Instantiate((FireResponseWorkSO)catalog.FindProperty("fireResponse").objectReferenceValue);
                    using (var input = new SerializedObject(response))
                    {
                        input.FindProperty("water").objectReferenceValue = null;
                        var allowed = input.FindProperty("allowedItems");
                        allowed.arraySize = 2;
                        allowed.GetArrayElementAtIndex(0).objectReferenceValue = waterItem;
                        allowed.GetArrayElementAtIndex(1).objectReferenceValue = sand;
                        input.ApplyModifiedPropertiesWithoutUndo();
                    }
                    catalog.FindProperty("fireResponse").objectReferenceValue = response;
                });
                if (alternative > 0) Assert.That(world.Construction.TryDepositSupply(FireWorldTests.Stock, Alternative, alternative), Is.True);
                return world;
            }
            public void Dispose()
            {
                if (response) Object.DestroyImmediate(response);
                if (sand) Object.DestroyImmediate(sand);
            }
        }
    }
}
