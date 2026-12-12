using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentFacilityNeedTests
    {
        private const string Person = ResidentNeedTests.Person;
        private const string Other = "neighbour", Facility = "service", Sleep = "need:sleep", Fun = "need:fun";
        private const double Step = .1, Epsilon = 1e-6;
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        internal static void Verify()
        {
            FacilityUseRestoresTheAuthoredNeedOverTime(Sleep, "activity:sleep", "bed");
            FacilityUseRestoresTheAuthoredNeedOverTime("need:excretion", "activity:toilet", "toilet");
            FacilityUseRestoresTheAuthoredNeedOverTime("need:hygiene", "activity:wash", "wash-tub");
            PausingAResidentReleasesTheirBedToTheWaitingResident();
            NearestServiceUsesStableTiesAndSkipsBlockedOffers(false);
            NearestServiceUsesStableTiesAndSkipsBlockedOffers(true);
            FacilityTravelBudgetPreservesDistantCapacity();
            InterruptedWashingClosesTheTapWithoutRefundingWater();
            SharedTapClosesWhenItsLastUserLeaves();
            CompletingAPairedGameRelievesBothParticipantsOnce();
            AssignedWorkAddsSleepPressure();
        }

        internal static GridWorld NeedWorld(string need, string activity, out double seconds, out double relief,
            Action<SerializedObject> configureCatalog = null, bool supplyFree = false, float? maximumTravelSeconds = null)
        {
            double duration = 0, amount = 0;
            var owned = new List<Object>();
            try
            {
                var world = ResidentNeedTests.World(settings =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(settings, .8f);
                    ResidentNeedTests.ConfigureNeed(settings, need, 0, 0);
                    settings.FindProperty("maxBreakdownChance").floatValue = 0;
                    // These contracts isolate ordinary services; distress graphs are covered separately.
                    settings.FindProperty("sustainedNeeds").arraySize = 0;
                    settings.FindProperty("startingTraitGroups").arraySize = 0;
                    settings.FindProperty("workSeconds").floatValue = need == Fun ? 0 : 60;
                    settings.FindProperty("freeSeconds").floatValue = need == Fun ? 60 : 0;
                    var activities = settings.FindProperty("activities");
                    for (int i = 0; i < activities.arraySize; i++)
                    {
                        var reference = activities.GetArrayElementAtIndex(i);
                        using var entry = new SerializedObject(reference.objectReferenceValue);
                        if (entry.FindProperty("id").stringValue != activity) continue;
                        var executor = entry.FindProperty("action").objectReferenceValue;
                        if (executor is ResidentFacilityUseSO use)
                        {
                            var copy = Object.Instantiate((ResidentActivitySO)reference.objectReferenceValue); owned.Add(copy);
                            var actionCopy = Object.Instantiate(use); owned.Add(actionCopy);
                            ResidentNeedSO definition = null;
                            var needs = settings.FindProperty("needs");
                            for (int n = 0; n < needs.arraySize; n++)
                            {
                                var candidate = (ResidentNeedSO)needs.GetArrayElementAtIndex(n).FindPropertyRelative("definition").objectReferenceValue;
                                if (candidate.Id == need) definition = candidate;
                            }
                            Assert.That(definition, Is.Not.Null, need);
                            using (var actionData = new SerializedObject(actionCopy))
                            {
                                actionData.FindProperty("emergencyAlternative").boolValue = false;
                                if (maximumTravelSeconds.HasValue)
                                    actionData.FindProperty("maximumTravelSeconds").floatValue = maximumTravelSeconds.Value;
                                actionData.FindProperty("hygieneUse").enumValueIndex = (int)HygieneUse.None;
                                actionData.FindProperty("need").objectReferenceValue = definition;
                                if (need == "need:hygiene")
                                {
                                    var seats = AssetDatabase.LoadAssetAtPath<FacilitySeatsSO>("Assets/Settings/World/SandboxContent/Washbasin capacity.asset");
                                    using var service = new SerializedObject(seats);
                                    actionData.FindProperty("facilityTag").objectReferenceValue = service.FindProperty("serviceTag").objectReferenceValue;
                                }
                                if (supplyFree) actionData.FindProperty("supplyTag").objectReferenceValue = null;
                                actionData.ApplyModifiedPropertiesWithoutUndo();
                            }
                            var signal = UnityEngine.ScriptableObject.CreateInstance<ResidentScoreFactorSO>(); owned.Add(signal);
                            using (var signalData = new SerializedObject(signal))
                            {
                                signalData.FindProperty("need").objectReferenceValue = definition;
                                signalData.FindProperty("needWeight").floatValue = 1;
                                signalData.ApplyModifiedPropertiesWithoutUndo();
                            }
                            using (var activityData = new SerializedObject(copy))
                            {
                                activityData.FindProperty("action").objectReferenceValue = actionCopy;
                                activityData.FindProperty("factors").arraySize = 1;
                                activityData.FindProperty("factors").GetArrayElementAtIndex(0).objectReferenceValue = signal;
                                activityData.FindProperty("urgentSignal").objectReferenceValue = signal;
                                activityData.ApplyModifiedPropertiesWithoutUndo();
                            }
                            reference.objectReferenceValue = copy;
                            executor = actionCopy;
                        }
                        using var action = new SerializedObject(executor);
                        duration = action.FindProperty("seconds").floatValue;
                        amount = action.FindProperty("relief").floatValue;
                        break;
                    }
                }, configureCatalog, height: 4);
                Assert.That(duration, Is.GreaterThan(0), activity);
                Assert.That(amount, Is.GreaterThan(0).And.LessThanOrEqualTo(1), activity);
                seconds = duration;
                relief = amount;
                return world;
            }
            finally { foreach (var asset in owned) Object.DestroyImmediate(asset); }
        }

        private static ResidentSnapshot Resident(GridWorld world, string id = Person)
        {
            Assert.That(world.Residents.TryRead(id, out var resident), Is.True, id);
            return resident;
        }

        private static FacilitySnapshot Service(GridWorld world)
        {
            Assert.That(world.Facilities.TryGetSnapshot(Facility, out var service), Is.True);
            return service;
        }

        private static void Until(GridWorld world, Func<bool> reached, string reason)
        {
            for (int i = 0; i < 600 && !reached(); i++) world.Tick(Step, Ambient);
            Assert.That(reached(), Is.True, reason);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void NearestServiceUsesStableTiesAndSkipsBlockedOffers(bool wall)
        {
            var world = NeedWorld(Sleep, "activity:sleep", out _, out _);
            Assert.That(world.Construction.Workforce.SetPaused(Person, true), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(Other, new CellCoord(10, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Other), Is.True);
            void Bed(string id, int x) =>
                Assert.That(world.Facilities.TryPlaceForSetup(id, "bed", new CellCoord(x, 0), 0, out var reason), Is.True, reason);
            // The authored sleeping position is one cell right of the three-cell bed origin.
            // Positions x=8 and x=12 are equidistant from the worker at x=10.
            Bed("west", 7);
            Bed("far", 3);
            Bed("east", 11);
            if (wall)
                for(int y=0;y<world.Grid.Height;y++)
                    Assert.That(world.TryChangeBoundary(new BoundaryCoord(11,y,BoundaryAxis.Vertical),
                        new CellBoundary(BoundaryKind.Wall),out _,out _),Is.True);
            Until(world, () => Resident(world, Other).TargetId != null, "The resident must find a reachable bed.");
            string chosen = wall ? "west" : "east";
            Assert.That(Resident(world, Other).TargetId, Is.EqualTo(chosen));
            Assert.That(world.Facilities.TryGetSnapshot(chosen, out var bed), Is.True);
            Assert.That(bed.SeatHolder(0), Is.EqualTo(Other));
        }

        [Test]
        public static void FacilityTravelBudgetPreservesDistantCapacity()
        {
            var world = NeedWorld("need:excretion", "activity:toilet", out _, out _, maximumTravelSeconds: 4);
            Assert.That(world.Facilities.TryPlaceForSetup(Facility, "toilet", new CellCoord(15, 0), 0, out var reason), Is.True, reason);
            world.Tick(2, Ambient);
            Assert.That(Service(world).OccupiedSeats, Is.Zero);
            Assert.That(ResidentNeedTests.Read(world, Person, "need:excretion"), Is.Zero);
            Assert.That(world.Facilities.TryPlaceForSetup("local", "toilet", new CellCoord(3, 0), 0, out reason), Is.True, reason);
            Until(world, () => Resident(world).TargetId == "local", "A nearby toilet should become available on retry.");
            Assert.That(Service(world).OccupiedSeats, Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot("local", out var local), Is.True);
            Assert.That(local.SeatHolder(0), Is.EqualTo(Person));
        }

        private static void EnrollNeighbour(GridWorld world)
        {
            Assert.That(world.Construction.Workforce.TryAdd(Other, new CellCoord(3, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Other), Is.True);
        }

        [TestCase(Sleep, "activity:sleep", "bed")]
        [TestCase("need:excretion", "activity:toilet", "toilet")]
        [TestCase("need:hygiene", "activity:wash", "wash-tub")]
        public static void FacilityUseRestoresTheAuthoredNeedOverTime(string need, string activity, string blueprint)
        {
            var world = NeedWorld(need, activity, out double duration, out double relief);
            double Satisfaction() => ResidentNeedTests.Read(world, Person, need);
            Assert.That(world.Facilities.TryPlaceForSetup("ordinary-table", "table", new CellCoord(18, 0), 0, out var error), Is.True, error);
            world.Tick(2, Ambient);
            Assert.That(Satisfaction(), Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot("ordinary-table", out var unused), Is.True);
            Assert.That(unused.OccupiedSeats, Is.Zero);

            var destination = new CellCoord(15, 0);
            Assert.That(world.Facilities.TryPlaceForSetup(Facility, blueprint, destination, 0, out error), Is.True, error);
            bool needsWater = blueprint == "wash-tub";
            bool hasTap = Service(world).Definition.FindInteraction(FacilityInteractionKind.Tap) != null;
            bool completionRecovery = Service(world).Definition.ServiceResources != null;
            const string water = "drinking-water";
            if (needsWater)
            {
                world.Tick(2, Ambient);
                Assert.That(Service(world).OccupiedSeats, Is.Zero, "Washing needs water.");
                Assert.That(Satisfaction(), Is.Zero);
                Assert.That(world.Facilities.TryDepositItem(Facility, water, 1), Is.True);
            }
            Until(world, () => Resident(world).TargetId == Facility, activity + " must reserve its tagged facility.");
            Assert.That(Resident(world).ActivityId, Is.EqualTo(activity));
            Assert.That(Resident(world).UsingFacility, Is.False, "Reserving a destination must not start its interaction.");
            Assert.That(Service(world).IsTapOpen, Is.False);
            Assert.That(Service(world).SeatHolder(0), Is.EqualTo(Person));
            Assert.That(world.Facilities.TryReleaseSeat(Facility, Person), Is.False);
            if (needsWater)
            {
                Assert.That(Service(world).Inventory.Count(water), Is.EqualTo(1));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                    out var approaching, out error), Is.True, error);
                world = approaching;
                Assert.That(Service(world).SeatHolder(0), Is.EqualTo(Person));
                Assert.That(world.Facilities.TryWithdrawItem(Facility, water, 1), Is.False);
            }
            Assert.That(Satisfaction(), Is.Zero, "Booking cannot apply relief.");
            Until(world, () =>
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(Person, out var worker), Is.True);
                if (Math.Abs(destination.X - worker.Cell.X) > 1)
                    Assert.That(Satisfaction(), Is.Zero, "Walking cannot apply relief.");
                return completionRecovery ? Resident(world).FacilityUseProgress >= .35 : Satisfaction() >= relief * .35;
            }, "The resident must reach the facility and begin recovering.");
            double partial = Satisfaction();
            if (completionRecovery) Assert.That(partial, Is.Zero, "Physical service output and need recovery commit at completion.");
            Assert.That(Resident(world).UsingFacility, Is.True);
            Assert.That(Resident(world).FacilityUseProgress, Is.InRange(.34, .5));
            Assert.That(Service(world).IsTapOpen, Is.EqualTo(hasTap));
            Assert.That(partial, Is.LessThan(relief - Epsilon));
            if (needsWater) Assert.That(Service(world).Inventory.Count(water), Is.Zero);
            world.Tick(Step, Ambient);
            Assert.That(Satisfaction(), Is.EqualTo(completionRecovery ? partial : partial + relief * Step / duration).Within(Epsilon));
            partial = Satisfaction();
            double elapsed = Resident(world).FacilityUseSeconds;
            var save = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out error), Is.True, error);
            world = loaded;
            Assert.That(Service(world).IsTapOpen, Is.EqualTo(hasTap));
            Assert.That(Resident(world).UsingFacility, Is.True);
            Assert.That(world.Residents.GetRecentActivity(Person).Any(entry => entry.KindId == "journal:facility-use"), Is.False);
            Assert.That(Service(world).SeatHolder(0), Is.EqualTo(Person));
            Assert.That(Resident(world).TargetId, Is.EqualTo(Facility));
            Assert.That(Satisfaction(), Is.EqualTo(partial).Within(Epsilon));

            // A fresh session after loading would keep the seat too long or grant another full dose.
            double remaining = completionRecovery ? duration - elapsed : duration * (relief - partial) / relief;
            int steps = 0;
            int limit = (int)Math.Ceiling(remaining / Step) + 2;
            while (steps < limit && Satisfaction() < relief - Epsilon)
            {
                world.Tick(Step, Ambient);
                steps++;
            }
            Assert.That(steps * Step, Is.EqualTo(remaining).Within(2 * Step));
            Assert.That(Satisfaction(), Is.EqualTo(relief).Within(Epsilon));
            Assert.That(GridWorldPersistence.CaptureForSceneReload(world).residents.actors[0].usingFacility,
                Is.False, "The original visit must end after its remaining duration.");
            Assert.That(Service(world).IsTapOpen, Is.False);
            Assert.That(world.Residents.GetRecentActivity(Person).Single(entry => entry.KindId == "journal:facility-use").Count, Is.EqualTo(1));
            if (completionRecovery)
                Assert.That(Service(world).Inventory.Count("raw-feces"), Is.EqualTo(1), "The completed latrine visit creates one physical output.");
            if (needsWater)
            {
                Assert.That(Service(world).Inventory.Count(water), Is.Zero);
                Assert.That(Service(world).OccupiedSeats, Is.Zero);
            }
            for (int i = 0; i < world.Residents.NeedCount; i++)
            {
                string id = world.Residents.GetNeedId(i);
                if (id != need) Assert.That(ResidentNeedTests.Read(world, Person, id), Is.EqualTo(.8).Within(Epsilon), id);
            }
        }

        [Test]
        public static void InterruptedWashingClosesTheTapWithoutRefundingWater()
        {
            const string water = "drinking-water";
            var blueprint = CreateTapTub("interruptible-tap");
            try
            {
            var world = NeedWorld("need:hygiene", "activity:wash", out _, out _, catalog =>
            {
                var facilities = catalog.FindProperty("facilities");
                facilities.GetArrayElementAtIndex(facilities.arraySize++).objectReferenceValue = blueprint;
            });
            Assert.That(world.Facilities.TryPlaceForSetup(Facility, blueprint.Id, new CellCoord(12, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(Facility, water, 1), Is.True);
            Until(world, () => Service(world).OccupiedSeats > 0, "Reserve the supplied basin.");
            Assert.That(world.Construction.Workforce.SetPaused(Person, true), Is.True);
            Until(world, () => Service(world).OccupiedSeats == 0, "Cancel before arrival.");
            Assert.That(Service(world).IsTapOpen, Is.False);
            Assert.That(Service(world).Inventory.Count(water), Is.EqualTo(1));
            Assert.That(world.Construction.Workforce.SetPaused(Person, false), Is.True);
            Until(world, () => Service(world).IsTapOpen, "Start using the reserved dose of water.");
            Assert.That(Service(world).Inventory.Count(water), Is.Zero);
            Assert.That(world.Construction.Workforce.SetPaused(Person, true), Is.True);
            Until(world, () => Service(world).OccupiedSeats == 0, "Release the running tap on interruption.");
            Assert.That(Service(world).IsTapOpen, Is.False);
            Assert.That(Resident(world).UsingFacility, Is.False);
            Assert.That(Service(world).Inventory.Count(water), Is.Zero);
            Assert.That(world.Residents.GetRecentActivity(Person).Any(entry => entry.KindId == "journal:facility-use"), Is.False);
            }
            finally { Object.DestroyImmediate(blueprint); }
        }

        internal static FacilityBlueprintSO CreateTapTub(string id)
        {
            var blueprint = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/PlumbedHygiene/Wash tub.asset"));
            var basin = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/SandboxContent/Washbasin.asset");
            using var source = new SerializedObject(basin);
            var authored = source.FindProperty("features");
            FacilityInteractionSO tap = null;
            for (int i = 0; i < authored.arraySize; i++)
            {
                if (authored.GetArrayElementAtIndex(i).objectReferenceValue is not FacilityInteractionSO interaction) continue;
                using var data = new SerializedObject(interaction);
                if (data.FindProperty("kind").enumValueIndex == (int)FacilityInteractionKind.Tap) tap = interaction;
            }
            Assert.That(tap, Is.Not.Null, "The registered piped basin supplies the reusable tap interaction.");
            using var edit = new SerializedObject(blueprint);
            edit.FindProperty("id").stringValue = id;
            var features = edit.FindProperty("features");
            features.GetArrayElementAtIndex(features.arraySize++).objectReferenceValue = tap;
            edit.ApplyModifiedPropertiesWithoutUndo();
            return blueprint;
        }

        [Test]
        public static void SharedTapClosesWhenItsLastUserLeaves()
        {
            var blueprint = CreateTapTub("shared-basin");
            FacilitySeatsSO twinSeats = null;
            try
            {
                using var fields = new SerializedObject(blueprint);
                fields.FindProperty("id").stringValue = "shared-basin";
                var features = fields.FindProperty("features");
                for (int i = 0; i < features.arraySize; i++)
                {
                    var feature = features.GetArrayElementAtIndex(i);
                    if (!(feature.objectReferenceValue is FacilitySeatsSO seats)) continue;
                    twinSeats = Object.Instantiate(seats);
                    using var capacity = new SerializedObject(twinSeats);
                    capacity.FindProperty("count").intValue = 2;
                    capacity.ApplyModifiedPropertiesWithoutUndo();
                    feature.objectReferenceValue = twinSeats;
                    break;
                }
                fields.ApplyModifiedPropertiesWithoutUndo();
                var world = NeedWorld("need:hygiene", "activity:wash", out _, out _, catalog =>
                {
                    var list = catalog.FindProperty("facilities");
                    int index = list.arraySize++;
                    list.GetArrayElementAtIndex(index).objectReferenceValue = blueprint;
                });
                Assert.That(world.Facilities.TryPlaceForSetup(Facility, "shared-basin", new CellCoord(2, 0), 0, out var error), Is.True, error);
                Assert.That(world.Facilities.TryDepositItem(Facility, "drinking-water", 2), Is.True);
                EnrollNeighbour(world);
                Until(world, () => Resident(world).UsingFacility && Resident(world, Other).UsingFacility,
                    "Both residents should wash concurrently at the two-place basin.");
                Assert.That(Service(world).Inventory.Count("drinking-water"), Is.Zero);
                Assert.That(world.Construction.Workforce.SetPaused(Person, true), Is.True);
                Until(world, () => Service(world).OccupiedSeats == 1, "Interrupt just one user.");
                Assert.That(Service(world).IsTapOpen, Is.True);
                Assert.That(world.Construction.Workforce.SetPaused(Other, true), Is.True);
                Until(world, () => Service(world).OccupiedSeats == 0, "Interrupt the last user.");
                Assert.That(Service(world).IsTapOpen, Is.False);
            }
            finally
            {
                if (twinSeats) Object.DestroyImmediate(twinSeats);
                Object.DestroyImmediate(blueprint);
            }
        }

        [Test]
        public static void PausingAResidentReleasesTheirBedToTheWaitingResident()
        {
            var world = NeedWorld(Sleep, "activity:sleep", out _, out _);
            Assert.That(world.Facilities.TryPlaceForSetup(Facility, "bed", new CellCoord(10, 0), 0, out var error), Is.True, error);
            Until(world, () => Service(world).OccupiedSeats > 0, "The first resident must reserve the bed.");
            EnrollNeighbour(world);
            Until(world, () => ResidentNeedTests.Read(world, Person, Sleep) > 0, "The first resident must start sleeping.");
            Assert.That(Service(world).SeatHolder(0), Is.EqualTo(Person));
            Assert.That(Resident(world, Other).TargetId, Is.Not.EqualTo(Facility));
            Assert.That(ResidentNeedTests.Read(world, Other, Sleep), Is.Zero);

            var corrupt = ResidentNeedTests.Save(world);
            Array.Find(corrupt.industry.facilities, row => row.id == Facility).seats[0] = Other;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(corrupt, world, out var rejected, out error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(Service(world).SeatHolder(0), Is.EqualTo(Person));
            double stoppedAt = ResidentNeedTests.Read(world, Person, Sleep);
            Assert.That(world.Construction.Workforce.SetPaused(Person, true), Is.True);
            Until(world, () => Service(world).SeatHolder(0) == Other, "The neighbour must be able to claim the released bed.");
            Until(world, () => ResidentNeedTests.Read(world, Other, Sleep) > 0, "The new owner must reach the bed.");
            Assert.That(ResidentNeedTests.Read(world, Person, Sleep), Is.EqualTo(stoppedAt).Within(Epsilon));
        }

        [Test]
        public static void CompletingAPairedGameRelievesBothParticipantsOnce()
        {
            var world = NeedWorld(Fun, "activity:paired-play", out _, out double relief);
            world.Tick(5, Ambient);
            Assert.That(ResidentNeedTests.Read(world, Person, Fun), Is.Zero);
            EnrollNeighbour(world);
            Until(world, () => Resident(world).PartnerId == Other, "The neighbours must pair up.");
            Assert.That(ResidentNeedTests.Read(world, Person, Fun), Is.Zero);
            Assert.That(ResidentNeedTests.Read(world, Other, Fun), Is.Zero);
            Until(world, () =>
            {
                if (Resident(world).PlaySessions > 0) return true;
                Assert.That(ResidentNeedTests.Read(world, Person, Fun), Is.Zero);
                Assert.That(ResidentNeedTests.Read(world, Other, Fun), Is.Zero);
                return false;
            }, "A completed game must credit both participants.");
            foreach (var id in new[] { Person, Other })
            {
                Assert.That(Resident(world, id).PlaySessions, Is.EqualTo(1));
                Assert.That(ResidentNeedTests.Read(world, id, Fun), Is.EqualTo(relief).Within(Epsilon));
            }
        }

        [Test]
        public static void AssignedWorkAddsSleepPressure()
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, Sleep, .9f, .01f, .04f);
                settings.FindProperty("freeSeconds").floatValue = 0;
            });
            world.Tick(1, Ambient);
            double idle = ResidentNeedTests.Read(world, Person, Sleep);
            Assert.That(idle, Is.EqualTo(.89).Within(Epsilon));
            Assert.That(world.Construction.TryAddSupply("depot", new CellCoord(15, 0), 8, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("depot", "wood", 4), Is.True);
            Assert.That(world.Construction.TryStart("construction", "table", new CellCoord(18, 0), 0, out error), Is.True, error);
            Until(world, () => world.Construction.Workforce.AssignedUnits("construction", "wood") > 0, "The resident must have an actual delivery.");
            double working = ResidentNeedTests.Read(world, Person, Sleep);
            world.Tick(1, Ambient);
            Assert.That(world.Construction.Workforce.AssignedUnits("construction", "wood"), Is.GreaterThan(0));
            Assert.That(ResidentNeedTests.Read(world, Person, Sleep), Is.EqualTo(working - .05).Within(Epsilon));
        }
    }
}
