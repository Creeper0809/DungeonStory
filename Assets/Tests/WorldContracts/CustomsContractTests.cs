using System;
using System.Collections.Generic;
using DungeonStory.World.Customs;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CustomsContractTests
    {
        private const string Actor = "visitor", Captive = "captive", Hall = "dining-hall", Activity = "activity:eat";
        private const string Custom = "custom:grace", Observation = "observation:meal", Knowledge = "knowledge:dining", Body = "body:human";
        private static readonly CellCoord MealCell = new(2, 0), Origin = new(0, 0), Place = new(4, 0);
        private static readonly RoomArrangementRequirements Room = new(new[] {
            new RoomArrangementRequirement("table", 1, definitionId: "dining-table", minimumUsableSeats: 1) });

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void Practice_RequiresLearnedKnowledgeAndMatchingRoom(bool learned, bool matchingRoom)
        {
            var world = new World { Learned = learned, MatchingRoom = matchingRoom };
            var simulation = Create(world);
            var practice = (IResidentActivityCustoms)simulation;
            Assert.That(practice.Advance(ResidentActivityKind.Consumption, Actor, Activity, Hall, "meal", MealCell, 2, out _), Is.False);
            Assert.That(simulation.Customs.TryReadPractice(Actor, out _), Is.False);
            practice.Complete(Actor, MealCell);
            NoRewards(world);
        }

        [Test]
        public void Practice_WaitsThenRewardsOnlyActualCompletion_AndRepeatedCompleteDoesNothing()
        {
            var world = new World(); var simulation = Create(world); var practice = (IResidentActivityCustoms)simulation;
            Assert.That(practice.Advance(ResidentActivityKind.Consumption, Actor, Activity, Hall, "meal", MealCell, 1, out string label), Is.True);
            Assert.That(label, Is.EqualTo("식사 인사"));
            Assert.That(simulation.Customs.TryReadPractice(Actor, out var pending), Is.True);
            Assert.That(pending.Elapsed, Is.EqualTo(1)); Assert.That(pending.Duration, Is.EqualTo(2));
            NoRewards(world);
            Assert.That(practice.Advance(ResidentActivityKind.Consumption, Actor, Activity, Hall, "meal", MealCell, 1, out _), Is.False);
            Assert.That(simulation.Customs.TryReadPractice(Actor, out _), Is.True);
            NoRewards(world);
            practice.Complete(Actor, MealCell);
            Assert.That(world.Moods.Count, Is.EqualTo(1));
            Assert.That(world.Moods[(Actor, "custom/" + Custom)], Is.EqualTo(.1));
            Assert.That(world.Records, Is.EqualTo(new[] { (Actor, "식사 인사를 마쳤다.", MealCell) }));
            Assert.That(simulation.Customs.TryReadPractice(Actor, out _), Is.False);
            practice.Complete(Actor, MealCell);
            Assert.That(world.MoodCalls, Is.EqualTo(1)); Assert.That(world.Records.Count, Is.EqualTo(1));
        }

        [TestCase("cancel")]
        [TestCase("room-break")]
        [TestCase("unfinished")]
        public void Practice_InterruptedOrUnfinishedMealHasNoEffects(string interruption)
        {
            var world = new World(); var simulation = Create(world); var practice = (IResidentActivityCustoms)simulation;
            practice.Advance(ResidentActivityKind.Consumption, Actor, Activity, Hall, "meal", MealCell, interruption == "unfinished" ? .5 : 2, out _);
            if (interruption == "cancel") practice.Cancel(Actor);
            if (interruption == "room-break") world.MatchingRoom = false;
            practice.Complete(Actor, MealCell);
            NoRewards(world);
            Assert.That(simulation.Customs.TryReadPractice(Actor, out _), Is.False);
        }

        [Test]
        public void Practice_CheckpointResumesRemainingDuration_WithoutReplayingCompletion()
        {
            var world = new World(); var first = Create(world);
            ((IResidentActivityCustoms)first).Advance(ResidentActivityKind.Consumption, Actor, Activity, Hall, "meal", MealCell, .75, out _);
            var loaded = Create(world); loaded.Restore(RoundTrip(first.Capture()));
            Assert.That(loaded.Customs.TryReadPractice(Actor, out var pending), Is.True);
            Assert.That(pending.Elapsed, Is.EqualTo(.75)); NoRewards(world);
            var practice = (IResidentActivityCustoms)loaded;
            Assert.That(practice.Advance(ResidentActivityKind.Consumption, Actor, Activity, Hall, "meal", MealCell, 1.25, out _), Is.False);
            practice.Complete(Actor, MealCell);
            var completed = Create(world); completed.Restore(RoundTrip(loaded.Capture()));
            ((IResidentActivityCustoms)completed).Complete(Actor, MealCell);
            Assert.That(world.MoodCalls, Is.EqualTo(1)); Assert.That(world.Records.Count, Is.EqualTo(1));
        }

        [TestCase(false, 2)]
        [TestCase(true, 1)]
        public void Observation_RequiresArrivalAndFullWatchingTime(bool arrived, double seconds)
        {
            var world = new World(); var simulation = Create(world); var offer = Start(simulation);
            if (arrived) world.Locations[Actor] = offer.Cell;
            simulation.AdvanceObservation(Actor, arrived ? offer.Cell : Origin, arrived, seconds);
            FinishMeal(simulation, world);
            NoRewards(world);
        }

        [Test]
        public void Observation_RewardsActualMealOnce_AndCannotRepeatWithinSameVisit()
        {
            var world = new World(); var simulation = Create(world); var offer = Start(simulation);
            int completed = 0;
            simulation.ObservationCompleted += (actor, facility, definition) => {
                Assert.That(actor, Is.EqualTo(Actor)); Assert.That(facility, Is.EqualTo(Hall));
                Assert.That(definition, Is.EqualTo(Observation)); completed++;
            };
            world.Locations[Actor] = offer.Cell;
            simulation.AdvanceObservation(Actor, offer.Cell, true, 2);
            NoRewards(world);
            simulation.CompleteActivity(ResidentActivityKind.Consumption, world.Meal.ActivityId, Captive, Hall, world.Meal.Serial + 1, MealCell);
            NoRewards(world);
            FinishMeal(simulation, world);
            Assert.That(world.Favor, Is.EqualTo(3)); Assert.That(world.Experiences.Count, Is.EqualTo(1));
            string source = "observation/" + ResidentActivityKind.Consumption + "/" + Captive + "/" + world.Meal.Serial + "/" + Observation;
            Assert.That(world.Moods[(Actor, source)], Is.EqualTo(.1));
            Assert.That(world.Moods[(Captive, source)], Is.EqualTo(-.15));
            Assert.That(world.Records, Is.EquivalentTo(new[] { (Actor, "식사를 지켜봤다.", offer.Cell), (Captive, "식사 중 시선을 느꼈다.", MealCell) }));
            Assert.That(completed, Is.EqualTo(1));
            simulation.CompleteActivity(ResidentActivityKind.Consumption, world.Meal.ActivityId, Captive, Hall, world.Meal.Serial, MealCell);
            Assert.That(world.MoodCalls, Is.EqualTo(2)); Assert.That(world.Records.Count, Is.EqualTo(2));
            world.Meal = new ObservedActivity(Captive, Hall, MealCell, world.Meal.Serial + 1, 20, Activity, ResidentActivityKind.Consumption); world.MealLive = true;
            Assert.That(simulation.TryOfferObservation(Actor, Origin, _ => 1, out _), Is.False);
        }

        [Test]
        public void Observation_CancelDiscardsEvenFinishedWatching()
        {
            var world = new World(); var simulation = Create(world); var offer = Start(simulation);
            world.Locations[Actor] = offer.Cell; simulation.AdvanceObservation(Actor, offer.Cell, true, 2);
            simulation.CancelObservation(Actor); FinishMeal(simulation, world);
            Assert.That(simulation.Customs.TryReadObservation(Actor, out _), Is.False); NoRewards(world);
        }

        [TestCase("room-break")]
        [TestCase("downed")]
        [TestCase("body-mismatch")]
        public void Observation_CompletionRechecksCurrentWorldEligibility(string boundary)
        {
            var world = new World(); var simulation = Create(world); var offer = Start(simulation);
            world.Locations[Actor] = offer.Cell; simulation.AdvanceObservation(Actor, offer.Cell, true, 2);
            Invalidate(world, boundary); FinishMeal(simulation, world); NoRewards(world);
        }

        [TestCase("room-break")]
        [TestCase("body-mismatch")]
        [TestCase("unlearned")]
        public void Observation_RejectsOfferForIneligibleMeal(string boundary)
        {
            var world = new World(); Invalidate(world, boundary);
            Assert.That(Create(world).TryOfferObservation(Actor, Origin, _ => 1, out _), Is.False); NoRewards(world);
        }

        [Test]
        public void Observation_DownedDuringWatchingDropsProgress()
        {
            var world = new World(); var simulation = Create(world); var offer = Start(simulation);
            world.Locations[Actor] = offer.Cell; simulation.AdvanceObservation(Actor, offer.Cell, true, 1);
            world.WatchAllowed = false; simulation.AdvanceObservation(Actor, offer.Cell, true, 1);
            Assert.That(simulation.Customs.TryReadObservation(Actor, out _), Is.False);
            FinishMeal(simulation, world); NoRewards(world);
        }

        [Test]
        public void Observation_StaleOfferCannotExceedCapacity_AndCancellationReleasesSlot()
        {
            var world = new World(); var simulation = Create(world, capacity: 1);
            Assert.That(simulation.TryOfferObservation(Actor, Origin, _ => 1, out var first), Is.True);
            Assert.That(simulation.TryOfferObservation("second", Origin, _ => 1, out var second), Is.True);
            Assert.That(simulation.TryStartObservation(Actor, first.Id), Is.True);
            Assert.That(simulation.TryStartObservation("second", second.Id), Is.False);
            Assert.That(simulation.TryOfferObservation("second", Origin, _ => 1, out _), Is.False);
            simulation.CancelObservation(Actor);
            Assert.That(simulation.TryOfferObservation("second", Origin, _ => 1, out second), Is.True);
            Assert.That(simulation.TryStartObservation("second", second.Id), Is.True); NoRewards(world);
        }

        [Test]
        public void Observation_SelectsAvailablePlacePastReservedNearestCell()
        {
            var world = new World { SharedNearestPlace = true }; var simulation = Create(world);
            var first = Start(simulation);
            Assert.That(simulation.TryOfferObservation("second", Origin, cell => cell.X, out var second), Is.True);
            Assert.That(second.Cell, Is.Not.EqualTo(first.Cell));
            Assert.That(second.Cell, Is.EqualTo(new CellCoord(5, 0)));
            Assert.That(simulation.TryStartObservation("second", second.Id), Is.True); NoRewards(world);
        }

        [TestCase(2)]
        [TestCase(7)]
        public void Observation_PassesAuthoredRangeToPlaceSearchAndWatching(int maximumDistance)
        {
            var world = new World(); var simulation = Create(world, maximumDistance: maximumDistance);
            var offer = Start(simulation);
            Assert.That(world.LastSearchDistance, Is.EqualTo(maximumDistance));
            world.Locations[Actor] = offer.Cell; simulation.AdvanceObservation(Actor, offer.Cell, true, 2);
            Assert.That(world.LastWatchDistance, Is.EqualTo(maximumDistance));
            world.LastWatchDistance = -1;
            FinishMeal(simulation, world);
            Assert.That(world.LastWatchDistance, Is.EqualTo(maximumDistance));
            Assert.That(world.Experiences.Count, Is.EqualTo(1));
        }

        [Test]
        public void Observation_TwoActualWatchersShareOneCaptiveMoodSourceAndOneCaptiveRecord()
        {
            var world = new World(); var simulation = Create(world);
            foreach (string actor in new[] { Actor, "second" })
            {
                var offer = Start(simulation, actor); world.Locations[actor] = offer.Cell;
                simulation.AdvanceObservation(actor, offer.Cell, true, 2);
            }
            FinishMeal(simulation, world);
            Assert.That(world.Experiences.Count, Is.EqualTo(2)); Assert.That(world.Favor, Is.EqualTo(6));
            Assert.That(world.Moods.Count, Is.EqualTo(3), "Two observer effects share a single captive effect source.");
            int captiveRecords = 0;
            foreach (var record in world.Records) if (record.actor == Captive) captiveRecords++;
            Assert.That(captiveRecords, Is.EqualTo(1)); Assert.That(world.Records.Count, Is.EqualTo(3));
        }

        [Test]
        public void Observation_MidMealCheckpointResumesAndDoesNotReplayRewards()
        {
            var world = new World(); var first = Create(world); var offer = Start(first);
            world.Locations[Actor] = offer.Cell; first.AdvanceObservation(Actor, offer.Cell, true, .75);
            var loaded = Create(world); loaded.Restore(RoundTrip(first.Capture()));
            Assert.That(loaded.Customs.TryReadObservation(Actor, out var pending), Is.True);
            Assert.That(pending.Elapsed, Is.EqualTo(.75)); NoRewards(world);
            loaded.AdvanceObservation(Actor, offer.Cell, true, 1.25); FinishMeal(loaded, world);
            Assert.That(world.Experiences.Count, Is.EqualTo(1)); Assert.That(world.MoodCalls, Is.EqualTo(2));
            var completed = Create(world); completed.Restore(RoundTrip(loaded.Capture()));
            completed.CompleteActivity(ResidentActivityKind.Consumption, world.Meal.ActivityId, Captive, Hall, world.Meal.Serial, MealCell);
            Assert.That(world.Experiences.Count, Is.EqualTo(1)); Assert.That(world.MoodCalls, Is.EqualTo(2)); Assert.That(world.Records.Count, Is.EqualTo(2));
        }

        [Test]
        public void Observation_RestoreRejectsStaleMealWithoutReplacingCurrentProgress()
        {
            var world = new World(); var simulation = Create(world); var offer = Start(simulation);
            world.Locations[Actor] = offer.Cell; simulation.AdvanceObservation(Actor, offer.Cell, true, .75);
            var invalid = RoundTrip(simulation.Capture()); invalid.observations[0].serial++;
            Assert.Throws<ArgumentException>(() => simulation.Restore(invalid));
            Assert.That(simulation.Customs.TryReadObservation(Actor, out var pending), Is.True);
            Assert.That(pending.Elapsed, Is.EqualTo(.75)); NoRewards(world);
        }

        [TestCase("capacity")]
        [TestCase("same-place")]
        public void Observation_RestoreRejectsConflictingWatchersWithoutReplacingProgress(string conflict)
        {
            var world = new World(); var simulation = Create(world, capacity: conflict == "capacity" ? 1 : 2);
            var offer = Start(simulation); world.Locations[Actor] = offer.Cell;
            simulation.AdvanceObservation(Actor, offer.Cell, true, .75);
            var invalid = RoundTrip(simulation.Capture()); var first = invalid.observations[0];
            var secondCell = conflict == "capacity" ? new CellCoord(5, 0) : offer.Cell;
            world.Locations["second"] = secondCell;
            invalid.observations = new[] { first, new SavedObservation {
                actor = "second", definition = first.definition, subject = first.subject, kind = first.kind, activity = first.activity, facility = first.facility,
                serial = first.serial, x = secondCell.X, y = secondCell.Y, elapsed = .75 } };
            Assert.Throws<ArgumentException>(() => simulation.Restore(invalid));
            Assert.That(simulation.Customs.TryReadObservation(Actor, out var pending), Is.True);
            Assert.That(pending.Elapsed, Is.EqualTo(.75));
            Assert.That(simulation.Customs.TryReadObservation("second", out _), Is.False); NoRewards(world);
        }

        [Test]
        public void Observation_ActivityDefinitionRejectsDrinkingAndAcceptsEating()
        {
            var world = new World { Meal = new ObservedActivity(Captive, Hall, MealCell, 10, 20, "activity:drink", ResidentActivityKind.Consumption) };
            var simulation = Create(world, activity: Activity);
            Assert.That(simulation.TryOfferObservation(Actor, Origin, _ => 1, out _), Is.False);
            world.Meal = new ObservedActivity(Captive, Hall, MealCell, 11, 20, Activity, ResidentActivityKind.Consumption);
            Assert.That(simulation.TryOfferObservation(Actor, Origin, _ => 1, out _), Is.True);
        }

        [Test]
        public void FacilityObservationRequiresItsKindAndMatchingOccurrenceAndDropsCancelledProgress()
        {
            var world = new World();
            var simulation = Create(world, activity: Activity, kind: ResidentActivityKind.FacilityUse);
            Assert.That(simulation.TryOfferObservation(Actor, Origin, _ => 1, out _), Is.False);
            world.Meal = new ObservedActivity(Captive, Hall, MealCell, 10, 20, Activity, ResidentActivityKind.FacilityUse);
            var offer = Start(simulation);
            world.Locations[Actor] = offer.Cell;
            simulation.AdvanceObservation(Actor, offer.Cell, true, .75);
            var captured = simulation.Capture();
            Assert.That(captured.observations.Length, Is.EqualTo(1));
            Assert.That(captured.observations[0].serial, Is.EqualTo(10));
            Assert.That(captured.observations[0].kind, Is.EqualTo(ResidentActivityKind.FacilityUse));
            var saved = RoundTrip(captured);
            Assert.That(saved.observations.Length, Is.EqualTo(1));
            Assert.That(saved.observations[0].serial, Is.EqualTo(10));
            Assert.That(saved.observations[0].kind, Is.EqualTo(ResidentActivityKind.FacilityUse));
            Assert.That(saved.observations[0].activity, Is.EqualTo(Activity));
            world.Meal = new ObservedActivity(Captive, Hall, MealCell, 11, 20, Activity, ResidentActivityKind.FacilityUse);
            Assert.Throws<ArgumentException>(() => simulation.Restore(saved));
            simulation.CompleteActivity(ResidentActivityKind.FacilityUse, Activity, Captive, Hall, 11, MealCell);
            NoRewards(world);
            simulation.CancelObservation(Actor);
            Assert.That(simulation.Customs.TryReadObservation(Actor, out _), Is.False);
            offer = Start(simulation);
            simulation.AdvanceObservation(Actor, offer.Cell, true, 2);
            simulation.CompleteActivity(ResidentActivityKind.Consumption, Activity, Captive, Hall, 11, MealCell);
            NoRewards(world);
            simulation.CompleteActivity(ResidentActivityKind.FacilityUse, Activity, Captive, Hall, 11, MealCell);
            Assert.That(world.Favor, Is.EqualTo(3));
            simulation.CompleteActivity(ResidentActivityKind.FacilityUse, Activity, Captive, Hall, 11, MealCell);
            Assert.That(world.Favor, Is.EqualTo(3));
        }

        private static CustomsSimulation Create(World world, int capacity = 2, int maximumDistance = 3, string activity = null, ResidentActivityKind kind = ResidentActivityKind.Consumption)
        {
            var simulation = new CustomsSimulation(world);
            simulation.Configure(new[] { new DiningCustomDefinition(Custom, "식사 인사", Knowledge, Activity, Room, 2,
                new MoodEffectDefinition("mood:grace", .1, 30), "식사 인사를 마쳤다.", kind) },
                new[] { new ObservationDefinition(Observation, "식사 관찰", Knowledge, Body, Room, "observe-meal", 2, capacity, 3,
                    new MoodEffectDefinition("mood:watching", .1, 30), new MoodEffectDefinition("mood:watched", -.15, 30), "식사를 지켜봤다.", "식사 중 시선을 느꼈다.", maximumDistance, activity, kind) });
            return simulation;
        }
        private static ObservationOffer Start(CustomsSimulation simulation, string actor = Actor)
        {
            Assert.That(simulation.TryOfferObservation(actor, Origin, _ => 1, out var offer), Is.True);
            Assert.That(offer.ActionKey, Is.EqualTo("observe-meal"));
            Assert.That(simulation.TryStartObservation(actor, offer.Id), Is.True);
            return offer;
        }
        private static void FinishMeal(CustomsSimulation simulation, World world)
        { world.MealLive = false; simulation.CompleteActivity(ResidentActivityKind.Consumption, world.Meal.ActivityId, Captive, Hall, world.Meal.Serial, MealCell); }
        private static void Invalidate(World world, string boundary)
        {
            if (boundary == "room-break") world.MatchingRoom = false;
            else if (boundary == "body-mismatch") world.MatchingBody = false;
            else if (boundary == "downed") world.WatchAllowed = false;
            else if (boundary == "unlearned") world.Learned = false;
            else Assert.Fail("Unknown boundary: " + boundary);
        }
        private static void NoRewards(World world)
        {
            Assert.That(world.MoodCalls, Is.Zero); Assert.That(world.Moods, Is.Empty);
            Assert.That(world.Records, Is.Empty); Assert.That(world.Experiences, Is.Empty); Assert.That(world.Favor, Is.Zero);
        }
        private static CustomsCheckpoint RoundTrip(CustomsCheckpoint saved) => JsonUtility.FromJson<CustomsCheckpoint>(JsonUtility.ToJson(saved));

        private sealed class World : ICustomsWorld
        {
            internal bool Learned = true, MatchingRoom = true, MatchingBody = true, WatchAllowed = true, MealLive = true;
            internal bool SharedNearestPlace;
            internal int LastSearchDistance = -1, LastWatchDistance = -1;
            internal ObservedActivity Meal = new(Captive, Hall, MealCell, 10, 20, Activity, ResidentActivityKind.Consumption);
            internal readonly Dictionary<string, CellCoord> Locations = new(StringComparer.Ordinal);
            internal readonly HashSet<(string actor, string experience)> Experiences = new();
            internal readonly Dictionary<(string actor, string source), double> Moods = new();
            internal readonly List<(string actor, string text, CellCoord cell)> Records = new();
            internal int MoodCalls; internal double Favor;
            public bool Knows(string knowledge) => Learned && knowledge == Knowledge;
            public bool RoomMatches(string facility, RoomArrangementRequirements requirements) => MatchingRoom && facility == Hall && ReferenceEquals(requirements, Room);
            public bool UsesBody(string character, string bodyPlan) => MatchingBody && character == Captive && bodyPlan == Body;
            public int ActivityCount => MealLive ? 1 : 0;
            public bool TryReadActivity(int index, out ObservedActivity meal) { meal = Meal; return MealLive && index == 0; }
            public bool TryReadActivity(string character, out ObservedActivity meal) { meal = Meal; return MealLive && character == Captive; }
            public bool TryFindWatchingPlace(string character, CellCoord origin, in ObservedActivity meal, int maximumDistance, Func<CellCoord, long?> routeCost,
                Predicate<CellCoord> available, out CellCoord cell, out long cost)
            {
                LastSearchDistance = maximumDistance;
                var candidates = SharedNearestPlace ? new[] { Place, new CellCoord(5, 0) } :
                    new[] { character == Actor ? Place : new CellCoord(5, 0) };
                foreach (var candidate in candidates)
                {
                    if (!available(candidate)) continue;
                    var route = routeCost(candidate);
                    if (!route.HasValue) continue;
                    cell = candidate; cost = route.Value; return true;
                }
                cell = default; cost = long.MaxValue; return false;
            }
            public bool CanWatch(string observer, CellCoord cell, in ObservedActivity meal, int maximumDistance)
            {
                LastWatchDistance = maximumDistance;
                return WatchAllowed && Locations.TryGetValue(observer, out var actual) && actual == cell;
            }
            public bool HasExperienced(string actor, string experience) => Experiences.Contains((actor, experience));
            public bool CreditExperience(string actor, string experience, double favor)
            { if (!Experiences.Add((actor, experience))) return false; Favor += favor; return true; }
            public bool ApplyMood(string actor, string source, MoodEffectDefinition effect)
            {
                MoodCalls++;
                if (Moods.TryGetValue((actor, source), out double value)) return value == effect.Amount;
                Moods.Add((actor, source), effect.Amount); return true;
            }
            public void Record(string actor, string text, CellCoord cell) => Records.Add((actor, text, cell));
        }
    }
}
