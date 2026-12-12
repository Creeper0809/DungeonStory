using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentScheduleContractTests
    {
        private const string Person = ResidentNeedTests.Person;
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private static GridWorld World(float sleep = .8f, float hunger = .8f, Action<SerializedObject> authored = null)
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings, .8f);
                ResidentNeedTests.ConfigureNeed(settings, "need:sleep", sleep, 0);
                ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, hunger, 0);
                settings.FindProperty("maxBreakdownChance").floatValue = 0;
                authored?.Invoke(settings);
            });
            var data = ResidentNeedTests.Save(world);
            data.calendar = GridWorldPersistence.Capture(WorldCalendarContractTests.At(0)).calendar;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var enabled, out var error), Is.True, error);
            Assert.That(enabled.Calendar.Enabled, Is.True);
            return enabled;
        }
        private static ResidentSnapshot Read(GridWorld world)
        { Assert.That(world.Residents.TryRead(Person, out var value), Is.True); return value; }
        private static void Until(GridWorld world, Func<bool> reached, string reason)
        {
            for (int i = 0; i < 300 && !reached(); i++) world.Tick(.1, Ambient);
            Assert.That(reached(), Is.True, reason);
        }

        [Test] public static void DefaultDayBoundariesMidnightEditsAndIndependentResidents()
        {
            var world = World();
            for (int hour = 0; hour < 24; hour++)
            {
                var expected = hour < 6 || hour >= 22 ? ResidentScheduleSlot.Sleep :
                    hour >= 8 && hour < 18 ? ResidentScheduleSlot.Work : ResidentScheduleSlot.Leisure;
                Assert.That(world.Residents.ScheduleAt(Person, hour), Is.EqualTo(expected), "hour " + hour);
            }
            Assert.That(world.Construction.Workforce.TryAdd("other", new CellCoord(3, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll("other"), Is.True);
            var revision = world.Residents.WorkSettingsRevision;
            Assert.That(world.Residents.TrySetSchedule(Person, 23, 3, ResidentScheduleSlot.Work), Is.True);
            Assert.That(world.Residents.WorkSettingsRevision, Is.GreaterThan(revision));
            foreach (int hour in new[] { 23, 0, 1 })
            {
                Assert.That(world.Residents.ScheduleAt(Person, hour), Is.EqualTo(ResidentScheduleSlot.Work));
                Assert.That(world.Residents.ScheduleAt("other", hour), Is.EqualTo(ResidentScheduleSlot.Sleep));
            }
            Assert.That(world.Residents.ScheduleAt(Person, 2), Is.EqualTo(ResidentScheduleSlot.Sleep));
            revision = world.Residents.WorkSettingsRevision;
            Assert.That(world.Residents.TrySetSchedule(Person, 24, 1, ResidentScheduleSlot.Work), Is.False);
            Assert.That(world.Residents.TrySetSchedule(Person, -1, 1, ResidentScheduleSlot.Work), Is.False);
            Assert.That(world.Residents.TrySetSchedule(Person, 0, 0, ResidentScheduleSlot.Work), Is.False);
            Assert.That(world.Residents.TrySetSchedule(Person, 0, 25, ResidentScheduleSlot.Work), Is.False);
            Assert.That(world.Residents.TrySetSchedule(Person, 0, 1, (ResidentScheduleSlot)99), Is.False);
            Assert.That(world.Residents.TrySetSchedule("missing", 0, 1, ResidentScheduleSlot.Work), Is.False);
            Assert.That(world.Residents.WorkSettingsRevision, Is.EqualTo(revision));
            Assert.That(world.Residents.ScheduleAt(Person, 2), Is.EqualTo(ResidentScheduleSlot.Sleep));
            Assert.That(world.Residents.ScheduleAt(Person, 0), Is.EqualTo(ResidentScheduleSlot.Work));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.Residents.ScheduleAt(Person, 24));
        }

        [Test] public static void AuthoredScheduleAndJsonRestoreRejectMalformedSlots()
        {
            var world = World(authored: settings =>
            {
                var schedule = settings.FindProperty("dailySchedule"); schedule.arraySize = 24;
                for (int h = 0; h < 24; h++) schedule.GetArrayElementAtIndex(h).intValue = (int)ResidentScheduleSlot.Leisure;
            });
            Assert.That(world.Residents.ScheduleAt(Person, 0), Is.EqualTo(ResidentScheduleSlot.Leisure));
            Assert.That(world.Residents.ScheduleAt(Person, 12), Is.EqualTo(ResidentScheduleSlot.Leisure));
            Assert.That(world.Residents.TrySetSchedule(Person, 22, 4, ResidentScheduleSlot.Sleep), Is.True);
            var data = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out var error), Is.True, error);
            for (int h = 0; h < 24; h++)
                Assert.That(restored.Residents.ScheduleAt(Person, h), Is.EqualTo(world.Residents.ScheduleAt(Person, h)));
            var row = Array.Find(data.residents.actors, actor => actor.id == Person);
            row.schedule[0] = ResidentScheduleSlot.Work;
            Assert.That(restored.Residents.ScheduleAt(Person, 0), Is.EqualTo(ResidentScheduleSlot.Sleep));
            row.schedule = new ResidentScheduleSlot[23];
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out _, out error), Is.False);
            row.schedule = new ResidentScheduleSlot[24]; row.schedule[7] = (ResidentScheduleSlot)99;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out _, out error), Is.False);
            row.schedule = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out _, out error), Is.False);
            Assert.That(world.Residents.ScheduleAt(Person, 0), Is.EqualTo(ResidentScheduleSlot.Sleep));
        }

        [Test] public static void SleepScheduleSelectsActualBedAndRecoversFatigue()
        {
            var world = World(sleep: .5f);
            Assert.That(world.Residents.TrySetSchedule(Person, 0, 24, ResidentScheduleSlot.Sleep), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("bed", "bed", new CellCoord(4, 0), 0, out var error), Is.True, error);
            Until(world, () => Read(world).UsingFacility, "Scheduled sleep must reach and use the bed.");
            Assert.That(Read(world).ActivityId, Is.EqualTo("activity:sleep"));
            Assert.That(Read(world).TargetId, Is.EqualTo("bed"));
            double before = ResidentNeedTests.Read(world, Person, "need:sleep");
            world.Tick(.1, Ambient);
            Assert.That(ResidentNeedTests.Read(world, Person, "need:sleep"), Is.GreaterThan(before));
        }

        [Test] public static void UrgentHungerOverridesSleepScheduleAndConsumesActualMeal()
        {
            var world = World(sleep: .5f, hunger: 0);
            Assert.That(world.Residents.TrySetSchedule(Person, 0, 24, ResidentScheduleSlot.Sleep), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("bed", "bed", new CellCoord(4, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup("canteen", "table", new CellCoord(8, 0), 0, out error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem("canteen", "meal", 1), Is.True);
            Until(world, () => Read(world).ActivityId == "activity:eat", "Urgent food care must outrank scheduled sleep.");
            Until(world, () => ResidentNeedTests.Read(world, Person, ResidentNeedTests.Hunger) > 0,
                "Eating must consume real stock and relieve hunger.");
            Assert.That(world.Facilities.TryGetSnapshot("canteen", out var table), Is.True);
            Assert.That(table.Inventory.Count("meal"), Is.Zero);
            Assert.That(world.Residents.ScheduleAt(Person, world.Calendar.Hour), Is.EqualTo(ResidentScheduleSlot.Sleep));
        }
        [Test] public static void ScheduleChangeKeepsCarriedConstructionMaterialsAcrossReload()
        {
            var world = World();
            Assert.That(world.Residents.TrySetSchedule(Person, 0, 24, ResidentScheduleSlot.Work), Is.True);
            Assert.That(world.Construction.TryAddSupply("wood-store", new CellCoord(2, 0), 4, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("wood-store", "wood", 4), Is.True);
            Assert.That(world.Construction.TryStart("site", "table", new CellCoord(16, 0), 0, out error), Is.True, error);
            Until(world, () => world.Construction.Workforce.TryReadWorker(Person, out var carrier) && carrier.Bag.Count("wood") == 4,
                "The resident must physically collect the construction materials before the schedule changes.");
            Assert.That(world.Construction.Workforce.AssignedUnits("site", "wood"), Is.EqualTo(4));
            Assert.That(world.Residents.TrySetSchedule(Person, 0, 24, ResidentScheduleSlot.Sleep), Is.True);
            var saved = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out error), Is.True, error);
            world = loaded;
            Assert.That(world.Construction.Workforce.TryReadWorker(Person, out var carrying), Is.True);
            Assert.That(carrying.Bag.Count("wood"), Is.EqualTo(4), "Reload must retain the real carried items.");
            Assert.That(world.Construction.SupplySnapshots.Single().Inventory.Count("wood"), Is.Zero);
            Assert.That(world.Construction.Workforce.AssignedUnits("site", "wood"), Is.EqualTo(4));
            Until(world, () => world.Construction.SiteSnapshots.Single().RemainingNeed("wood") == 0,
                "A sleep schedule must allow the already committed delivery to finish.");
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            var site = world.Construction.SiteSnapshots.Single();
            Assert.That(site.Delivered.Count("wood"), Is.EqualTo(4));
            Assert.That(site.WorkDone, Is.Zero, "New construction work must wait for an allowed work period.");
            Assert.That(world.Construction.Workforce.AssignedUnits("site", "wood"), Is.Zero);
            Assert.That(world.Construction.Workforce.TryReadWorker(Person, out carrying), Is.True);
            Assert.That(carrying.Bag.Count("wood"), Is.Zero);
            Assert.That(world.Construction.SupplySnapshots.Single().Inventory.Count("wood"), Is.Zero);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out loaded, out error), Is.True, error);
            Assert.That(loaded.Construction.SiteSnapshots.Single().Delivered.Count("wood"), Is.EqualTo(4));
            Assert.That(loaded.Construction.Workforce.TryReadWorker(Person, out carrying), Is.True);
            Assert.That(carrying.Bag.Count("wood"), Is.Zero);
            Assert.That(loaded.Residents.ScheduleAt(Person, loaded.Calendar.Hour), Is.EqualTo(ResidentScheduleSlot.Sleep));
        }
        public static void Verify()
        {
            DefaultDayBoundariesMidnightEditsAndIndependentResidents();
            AuthoredScheduleAndJsonRestoreRejectMalformedSlots();
            SleepScheduleSelectsActualBedAndRecoversFatigue();
            UrgentHungerOverridesSleepScheduleAndConsumesActualMeal();
            ScheduleChangeKeepsCarriedConstructionMaterialsAcrossReload();
        }
    }
}

