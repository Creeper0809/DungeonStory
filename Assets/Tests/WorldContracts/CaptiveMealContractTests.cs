using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CaptiveMealContractTests
    {
        [Test]
        public void ExpiredFoodIsReleasedBeforeCaptureWithoutIntakeOrCompletion()
        {
            var fixture = new Fixture();
            fixture.Custody.Advance(.5);
            var reserved=fixture.Supply.Last;
            reserved.Expired=true;
            Assert.That(fixture.Custody.TryRead("captive",out var view),Is.True);
            Assert.That(view.IsEating,Is.False);
            var saved=fixture.Custody.Capture();
            Assert.That(saved.prisoners[0].mealItem,Is.Null);
            Assert.That(saved.prisoners[0].mealElapsed,Is.Zero);
            Assert.That(reserved.Releases,Is.EqualTo(1));
            Assert.That(fixture.Supply.Intakes,Is.Zero);
        }
        [Test]
        public void MealRetainsStockPausesWorkAndCompletesExactlyOnce()
        {
            var fixture = new Fixture();
            var events = new List<CaptiveMealCompletion>();
            int observerErrors = 0;
            fixture.Custody.BindMovementErrorReporter(_ => observerErrors++);
            fixture.Custody.MealCompleted += _ => throw new InvalidOperationException("observer");
            fixture.Custody.MealCompleted += events.Add;
            fixture.Custody.Advance(.75);
            Assert.That(fixture.Supply.Stock, Is.EqualTo(1));
            Assert.That(fixture.Place.Worked, Is.Zero);
            Assert.That(fixture.Custody.TryRead("captive", out var eating), Is.True);
            Assert.That(eating.IsEating, Is.True);
            Assert.That(eating.MealElapsed, Is.EqualTo(.75));
            Assert.That(eating.MealDuration, Is.EqualTo(2));
            fixture.Custody.Advance(1.75);
            Assert.That(fixture.Supply.Stock, Is.Zero);
            Assert.That(fixture.Supply.Intakes, Is.EqualTo(1));
            Assert.That(fixture.Place.Worked, Is.EqualTo(.5));
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].CharacterId, Is.EqualTo("captive"));
            Assert.That(events[0].PrisonId, Is.EqualTo("prison"));
            Assert.That(events[0].Serial, Is.EqualTo(1));
            Assert.That(events[0].ItemId, Is.EqualTo("meal"));
            Assert.That(events[0].ActivityId, Is.EqualTo("eat-meal"));
            Assert.That(observerErrors, Is.EqualTo(1));
            fixture.Custody.Advance(1);
            Assert.That(events.Count, Is.EqualTo(1));
        }

        [TestCase("downed")]
        [TestCase("unconscious")]
        [TestCase("care")]
        [TestCase("destroyed")]
        [TestCase("conversion")]
        public void InvalidStateReleasesMealWithoutConsumptionOrCompletion(string state)
        {
            var fixture = new Fixture();
            int completions = 0;
            fixture.Custody.MealCompleted += _ => completions++;
            fixture.Custody.Advance(.5);
            var reserved = fixture.Supply.Last;
            if (state == "conversion") fixture.Custody.CompleteConversion("captive");
            else
            {
                fixture.Downed = state == "downed";
                fixture.Conscious = state != "unconscious";
                fixture.InCare = state == "care";
                fixture.Place.IsOperational = state != "destroyed";
                fixture.Custody.Advance(3);
            }
            Assert.That(reserved.Releases, Is.EqualTo(1));
            Assert.That(fixture.Supply.Stock, Is.EqualTo(1));
            Assert.That(fixture.Supply.Intakes, Is.Zero);
            Assert.That(completions, Is.Zero);
            if (state != "conversion")
            {
                Assert.That(fixture.Custody.TryRead("captive", out var view), Is.True);
                Assert.That(view.IsEating, Is.False);
            }
        }

        [Test]
        public void FailedIntakeReleasesStockAndDoesNotReportCompletion()
        {
            var fixture = new Fixture();
            fixture.Supply.AcceptIntake = false;
            int completions = 0;
            fixture.Custody.MealCompleted += _ => completions++;
            fixture.Custody.Advance(2);
            Assert.That(fixture.Supply.Last.CompleteAttempts, Is.EqualTo(1));
            Assert.That(fixture.Supply.Last.Releases, Is.EqualTo(1));
            Assert.That(fixture.Supply.Stock, Is.EqualTo(1));
            Assert.That(fixture.Supply.Intakes, Is.Zero);
            Assert.That(completions, Is.Zero);
        }

        [Test]
        public void ReloadResumesExactMealAndPreservesMonotonicSerial()
        {
            var prior = new Fixture();
            prior.Custody.Advance(.75);
            var saved = prior.Custody.Capture();
            var loaded = new Fixture(false);
            loaded.Custody.Restore(saved, _ => true, 60);
            Assert.That(loaded.Supply.RestoredItem, Is.EqualTo("meal"));
            Assert.That(loaded.Supply.RestoredActivity, Is.EqualTo("eat-meal"));
            Assert.That(loaded.Custody.TryRead("captive", out var view), Is.True);
            Assert.That(view.IsEating, Is.True);
            Assert.That(view.MealElapsed, Is.EqualTo(.75));
            Assert.That(view.MealSerial, Is.EqualTo(1));
            int completions = 0;
            loaded.Custody.MealCompleted += _ => completions++;
            loaded.Custody.Advance(1.25);
            Assert.That(completions, Is.EqualTo(1));
            loaded.Supply.Stock = 1;
            loaded.Custody.Advance(.25);
            Assert.That(loaded.Custody.TryRead("captive", out view), Is.True);
            Assert.That(view.MealSerial, Is.EqualTo(2));
            Assert.That(view.MealElapsed, Is.EqualTo(.25));
        }

        [Test]
        public void CompletedMealJsonRestoresWithoutReservationOrDuplicateConsumption()
        {
            var prior = new Fixture();
            prior.Custody.Advance(2);
            var saved = UnityEngine.JsonUtility.FromJson<CaptivityCheckpoint>(UnityEngine.JsonUtility.ToJson(prior.Custody.Capture()));
            var loaded = new Fixture(false);
            loaded.Supply.Stock = 0;
            loaded.Custody.Restore(saved, _ => true, 60);
            Assert.That(loaded.Custody.TryRead("captive", out var view), Is.True);
            Assert.That(view.IsEating, Is.False);
            Assert.That(view.MealSerial, Is.EqualTo(1));
            Assert.That(loaded.Supply.Last, Is.Null);
            loaded.Custody.Advance(1);
            Assert.That(loaded.Supply.Intakes, Is.Zero);
            saved.prisoners[0].mealElapsed = .5;
            Assert.Throws<ArgumentException>(() => new Fixture(false).Custody.Restore(saved, _ => true, 60));
        }

        [Test]
        public void ReloadRejectsInvalidElapsedAndReplacementMeal()
        {
            var prior = new Fixture();
            prior.Custody.Advance(.5);
            var saved = prior.Custody.Capture();
            saved.prisoners[0].mealElapsed = 2;
            var invalidElapsed = new Fixture(false);
            Assert.Throws<ArgumentException>(() => invalidElapsed.Custody.Restore(saved, _ => true, 60));
            Assert.That(invalidElapsed.Supply.Last.Releases, Is.EqualTo(1));
            saved.prisoners[0].mealElapsed = .5;
            var replacement = new Fixture(false);
            replacement.Supply.Item = "replacement";
            Assert.Throws<ArgumentException>(() => replacement.Custody.Restore(saved, _ => true, 60));
            Assert.That(replacement.Supply.Last.Releases, Is.EqualTo(1));
        }

        private sealed class Fixture
        {
            internal readonly Place Place = new();
            internal readonly Supply Supply = new();
            internal readonly CustodySimulation Custody;
            internal bool Downed, InCare, Conscious = true;
            internal Fixture(bool admit = true)
            {
                var geometry = WorldGridSimulation.CreateGeometryQueries(1, 1,
                    new[] { new CellData(TerrainKind.Ground, CellArea.Interior) },
                    Array.Empty<BoundaryEdit>(), Array.Empty<TraversalLink>());
                Custody = new CustodySimulation(new Access(Place), geometry.Grid, geometry.Navigation,
                    _ => true, () => true, () => 0, _ => 1, _ => Downed, _ => Conscious,
                    (_, _, _) => { }, (_, _, _) => { }, (_, _, _) => 1, _ => InCare, (_, _, _) => { });
                Custody.ConfigureMeals(Supply);
                if (!admit) return;
                Assert.That(Custody.TryPrepareCapturedArrival("captive", "prison", new CellCoord(0, 0),
                    BuilderQualifications.None, null, null, out var commit, out var why), Is.True, why);
                commit();
            }
        }

        private sealed class Supply : ICaptiveMealSupply
        {
            internal int Stock = 1, Intakes;
            internal bool AcceptIntake = true;
            internal string Item = "meal", RestoredItem, RestoredActivity;
            internal Meal Last;
            public bool TryReserve(string captive, string prison, CellCoord cell, out ICaptiveMeal meal)
            {
                meal = null;
                if (Stock == 0 || Last != null && !Last.Finished) return false;
                meal = Last = new Meal(this);
                return true;
            }
            public bool TryRestore(string captive, string prison, CellCoord cell, string item, string activity, out ICaptiveMeal meal)
            { RestoredItem = item; RestoredActivity = activity; return TryReserve(captive, prison, cell, out meal); }
        }

        private sealed class Meal : ICaptiveMeal
        {
            private readonly Supply supply;
            internal int Releases, CompleteAttempts;
            internal bool Finished;
            internal Meal(Supply supply) => this.supply = supply;
            public string ItemId => supply.Item;
            public string ActivityId => "eat-meal";
            public double DurationSeconds => 2;
            public bool IsValid => !Finished && !Expired;
            internal bool Expired;
            public bool TryComplete()
            {
                CompleteAttempts++;
                if (Finished || !supply.AcceptIntake || supply.Stock == 0) return false;
                Finished = true;
                supply.Stock--;
                supply.Intakes++;
                return true;
            }
            public bool Release() { Releases++; if (Finished) return false; Finished = true; return true; }
        }

        private sealed class Place : IPrisonPlace, IPrisonTerms
        {
            public string Id => "prison";
            public bool IsOperational { get; set; } = true;
            public IPrisonTerms Terms => this;
            public int Places => 1;
            public int InterviewsForConsent => 1;
            public double InterviewInterval => 1;
            public double SurrenderHealth => 1;
            public string FormId => "form";
            public string WorkPerformance => null;
            public string SecondaryWorkSkill => null;
            public string CarryPerformance => null;
            public string Product => "product";
            internal double Worked;
            public bool ContainsWorkCell(CellCoord cell) => cell == new CellCoord(0, 0);
            public PathResult FindApproach(CellCoord cell, NavigationService navigation, TraversalPolicy policy) => throw new NotSupportedException();
            public int AdvancePrisonWork(double seconds, ref double fraction, out double workedSeconds)
            { Worked += seconds; workedSeconds = seconds; return 0; }
        }

        private sealed class Access : ICustodyAccess
        {
            private readonly Place place;
            internal Access(Place place) => this.place = place;
            public bool TryGet(string prisonId, out IPrisonPlace prison) { prison = place; return prisonId == place.Id; }
            public bool TryReserveEscort(string id, CellCoord pickup, out ICustodyGuard guard, Predicate<TraversalPolicy> canDeliver)
            { guard = null; return false; }
            public bool TryReserveAvailableEscort(CellCoord pickup, out ICustodyGuard guard, Predicate<string> available, Predicate<TraversalPolicy> canDeliver)
            { guard = null; return false; }
            public bool TryRestoreEscort(string id, CellCoord? joinedAt, bool allowObsoleteAssignment, out ICustodyGuard guard)
            { guard = null; return false; }
        }
    }
}
