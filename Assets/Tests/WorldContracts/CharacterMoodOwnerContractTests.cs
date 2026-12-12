using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CharacterMoodOwnerContractTests
    {
        private const string Guest = "guest", Source = "dining:observation:one";
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        [TestCase(CharacterAllegiance.Neutral)]
        [TestCase(CharacterAllegiance.Hostile)]
        public void VisitorEffect_AppliesOnce_PersistsRemainingTime_ExpiresOnVisitorNeeds(CharacterAllegiance side)
        {
            var simulation = CreateSimulation();
            simulation.RegisterVisitor(Guest, side);
            var effect = new MoodEffectDefinition("mood:observed", -.12, 2);
            Assert.That(simulation.Residents.TryApplyMoodEffect(Guest, Source, effect, out _), Is.True);
            simulation.AdvanceVisitingNeeds(Guest, .75, false);
            Assert.That(simulation.Residents.TryApplyMoodEffect(Guest, Source, effect, out _), Is.True);
            Assert.That(simulation.Residents.TryApplyMoodEffect(Guest, Source,
                new MoodEffectDefinition("mood:different", .1, 2), out _), Is.False);
            Assert.That(simulation.Residents.TryApplyMoodEffect("missing", Source, effect, out _), Is.False);
            Assert.That(simulation.Residents.TryApplyMoodEffect(Guest, "", effect, out _), Is.False);
            ReadContribution(simulation, -.12);
            Assert.That(simulation.NeedsGuestProfile(Guest), Is.True);
            var saved = RoundTrip(simulation.Capture());
            Assert.That(saved.visitors[0].impressions.Length, Is.EqualTo(1));
            Assert.That(saved.visitors[0].impressions[0].remaining, Is.EqualTo(1.25).Within(1e-9));

            var loaded = CreateSimulation();
            loaded.Restore(saved, GridWorldPersistence.CurrentVersion);
            Assert.That(loaded.BindSavedVisit(Guest, side), Is.True);
            ReadContribution(loaded, -.12);
            loaded.Advance(.25);
            Assert.That(loaded.Capture().visitors[0].impressions[0].remaining, Is.EqualTo(1.25).Within(1e-9),
                "Local resident time must not age a visitor whose location owns elapsed time.");
            loaded.AdvanceVisitingNeeds(Guest, 1.25, false);
            ReadContribution(loaded, 0);
            Assert.That(loaded.Capture().visitors[0].impressions, Is.Null.Or.Empty);
            if (side == CharacterAllegiance.Neutral) Assert.That(loaded.NeedsGuestProfile(Guest), Is.False);
        }

        [Test]
        public void Recruitment_PreservesSharedEffectAndPersonalHistory_ExpeditionAgesSameOwner()
        {
            var simulation = CreateSimulation(hasWorker: true);
            simulation.RegisterVisitor(Guest, CharacterAllegiance.Neutral);
            Assert.That(simulation.Residents.TryApplyMoodEffect(Guest, Source,
                new MoodEffectDefinition("mood:satisfied", .1, 2), out _), Is.True);
            simulation.AdvanceVisitingNeeds(Guest, .5, false);
            simulation.RecordCharacterExperience(Guest, "식사를 지켜봤다.", new CellCoord(1, 0));
            Assert.That(simulation.Residents.GetRecentActivity(Guest).Count, Is.EqualTo(1));
            var experience = simulation.Residents.GetRecentActivity(Guest)[0];
            Assert.That(experience.Description, Does.Contain("식사를 지켜봤다."));
            Assert.That(simulation.TryPrepareRecruitment(Guest, new CellCoord(1, 0), out var join, out var reason), Is.True, reason);
            join();
            ReadContribution(simulation, .1);
            var baseline = CreateSimulation(hasWorker: true);
            Assert.That(baseline.Residents.TryEnroll(Guest), Is.True);
            Assert.That(baseline.Residents.TryRead(Guest, out var unaffected), Is.True);
            Assert.That(simulation.Residents.TryRead(Guest, out var joined), Is.True);
            Assert.That(joined.Mood, Is.EqualTo(Math.Clamp(unaffected.Mood + .1, 0, 1)).Within(1e-9));
            Assert.That(simulation.SetExpeditionAway(Guest, true), Is.True);
            simulation.AdvanceExpeditionNeeds(Guest, .25, false);
            var saved = RoundTrip(simulation.Capture());
            Assert.That(saved.visitors, Is.Empty);
            Assert.That(saved.actors[0].impressions[0].remaining, Is.EqualTo(1.25).Within(1e-9));
            AssertExperiencePreservedOnce(simulation, experience);

            var loaded = CreateSimulation(hasWorker: true);
            loaded.Restore(saved, GridWorldPersistence.CurrentVersion);
            ReadContribution(loaded, .1);
            AssertExperiencePreservedOnce(loaded, experience);
            Assert.That(loaded.SetExpeditionAway(Guest, true), Is.True);
            loaded.AdvanceExpeditionNeeds(Guest, 1.25, false);
            ReadContribution(loaded, 0);
        }

        [Test]
        public void ResidentNeedsTick_AgesSharedEffectExactlyOnce_ExistingSaveFieldRemains()
        {
            var world = ResidentNeedTests.World(data => ResidentNeedTests.HoldNeedsAtFraction(data));
            Assert.That(world.Residents.TryApplyMoodEffect(ResidentNeedTests.Person, Source,
                new MoodEffectDefinition("mood:satisfied", .1, 2), out _), Is.True);
            // Resident needs advance on completed work steps, not the render-frame remainder.
            world.Tick(.1, new EnvironmentStepInputs(20, 70));
            var row = Array.Find(ResidentNeedTests.Save(world).residents.actors, actor => actor.id == ResidentNeedTests.Person);
            Assert.That(row.impressions.Length, Is.EqualTo(1));
            Assert.That(row.impressions[0].remaining, Is.EqualTo(1.9).Within(1e-9));
            world.Tick(.1, new EnvironmentStepInputs(20, 70));
            row = Array.Find(ResidentNeedTests.Save(world).residents.actors, actor => actor.id == ResidentNeedTests.Person);
            Assert.That(row.impressions[0].remaining, Is.EqualTo(1.8).Within(1e-9));
        }

        [Test]
        public void VisitorRestore_RejectsInvalidRemainingTime()
        {
            var simulation = CreateSimulation();
            simulation.RegisterVisitor(Guest, CharacterAllegiance.Hostile);
            Assert.That(simulation.Residents.TryApplyMoodEffect(Guest, Source,
                new MoodEffectDefinition("mood:observed", -.12, 2), out _), Is.True);
            var saved = simulation.Capture();
            saved.visitors[0].impressions[0].remaining = -1;
            Assert.Throws<ArgumentException>(() => CreateSimulation().Restore(saved, GridWorldPersistence.CurrentVersion));
            ReadContribution(simulation, -.12);
        }

        private static void ReadContribution(ResidentSimulation simulation, double expected)
        {
            Assert.That(simulation.Residents.TryReadMoodEffectContribution(Guest, out double actual), Is.True);
            Assert.That(actual, Is.EqualTo(expected).Within(1e-9));
        }

        private static void AssertExperiencePreservedOnce(ResidentSimulation simulation, ResidentJournalEntryView expected)
        {
            int originalIds = 0, descriptions = 0;
            foreach (var record in simulation.Residents.GetRecentActivity(Guest))
            {
                if (record.Description == expected.Description) descriptions++;
                if (record.EventId != expected.EventId) continue;
                originalIds++;
                Assert.That(record.Description, Is.EqualTo(expected.Description));
                Assert.That(record.KindId, Is.EqualTo(expected.KindId));
                Assert.That(record.Count, Is.EqualTo(expected.Count));
            }
            Assert.That(originalIds, Is.EqualTo(1));
            Assert.That(descriptions, Is.EqualTo(1));
        }

        private static ResidentCheckpoint RoundTrip(ResidentCheckpoint saved) =>
            JsonUtility.FromJson<ResidentCheckpoint>(JsonUtility.ToJson(saved));

        private static ResidentSimulation CreateSimulation(bool hasWorker = false)
        {
            var routine = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(Folder + "Daily resident routine.asset"));
            try
            {
                using var data = new SerializedObject(routine);
                ResidentNeedTests.HoldNeedsAtFraction(data);
                data.FindProperty("hazards").ClearArray();
                data.FindProperty("sustainedNeeds").ClearArray();
                data.FindProperty("traits").ClearArray();
                data.FindProperty("startingTraitGroups").ClearArray();
                var activities = data.FindProperty("activities");
                activities.arraySize = 1;
                activities.GetArrayElementAtIndex(0).objectReferenceValue = AssetDatabase.LoadAssetAtPath<ResidentActivitySO>(Folder + "Eat a meal.asset");
                data.ApplyModifiedPropertiesWithoutUndo();
                var definition = routine.Compile(_ => true, _ => throw new InvalidOperationException("No fixture hazards."),
                    Array.Empty<KeyValuePair<string, ResidentNeedSO>>(), hasPerformance: _ => true);
                var grid = new WorldGridSimulation(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                    ContractFacilityContent.CompileGases()).Grid;
                var simulation = new ResidentSimulation(new Work(hasWorker), new Services(), grid, null, (_, _, _) => null);
                simulation.Configure(definition);
                return simulation;
            }
            finally { UnityEngine.Object.DestroyImmediate(routine); }
        }

        private sealed class Worker : IRoutineWorker
        {
            public void PauseForItemHandling() { }
            public string Id => Guest;
            public CellCoord Cell => new(1, 0);
            public ResidentAutonomy Autonomy => ResidentAutonomy.Move | ResidentAutonomy.Eat | ResidentAutonomy.Sleep | ResidentAutonomy.Play | ResidentAutonomy.Work;
            public float TravelFraction => 0;
            public string WorkTarget => null;
            public bool HasCargo => false;
            public bool Paused => false;
            public bool AwaitsDispatch => true;
            public bool HasAssignedWork => false;
            public bool CanResumeWork => true;
            public bool CanMoveForActivity => true;
            public bool CanYieldForCare => true;
            public bool CanYieldForSurvivalCare => true;
            public bool CanResumeLocalActivity(bool acceptHeldCargo) => true;
            public bool CanApproachActivity(bool holdingCargo) => true;
            public bool CanTraverse(TraversalStep step) => true;
            public bool TryGetStepDuration(TraversalStep step, out double duration) { duration = 1; return true; }
            public void LearnProficiency(string skill, double xp, double ceiling) { }
        }

        private sealed class Work : IResidentWork
        {
            public bool TryPlanActivityPositionAvoiding(string actor, CellCoord destination, Predicate<CellCoord> allowed, out long cost, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) =>
                throw new NotSupportedException("This mood fixture has no restricted-path navigation.");
            private readonly Worker worker = new();
            private readonly bool hasWorker;
            internal Work(bool hasWorker) => this.hasWorker = hasWorker;
            public bool ContainsWorker(string id) => hasWorker && id == Guest;
            public bool HasWork => false;
            public long ExpandedNodes => 0;
            public bool TryObserveForRoutine(string id, out IRoutineWorker view) { view = ContainsWorker(id) ? worker : null; return view != null; }
            public bool ClaimForRoutine(string id, bool restoring, Func<bool> acceptsCommands, Func<bool> mayBuildAfterDelivery) => id == Guest;
            public bool ReleaseFromRoutine(string id) => true;
            public bool InterruptForRoutine(string id) => true;
            public bool TryAssignAvailableWork(string id, FieldWork allowed) => false;
            public void ClearEvacuationRoutes() { }
            public bool TryPlanEvacuation(string id, Predicate<CellCoord> safe, bool allowSearch, out CellCoord destination, out bool deferred) { destination = default; deferred = false; return false; }
            public MovementResult MoveForEvacuation(string id, CellCoord destination, double seconds) => MovementResult.Unreachable;
            public bool TryFindActivityPosition(string actor, Predicate<CellCoord> matches, out CellCoord cell, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cell = default; return false; }
            public MovementResult TryMoveForActivity(string id, CellCoord destination, double seconds, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) => MovementResult.Unreachable;
            public bool TryPlanActivityFacility(string id, string facility, out long cost, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cost = 0; return false; }
            public void ReadActivityFacilityCosts(string workerId, IReadOnlyList<string> facilities, IList<long?> costs, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {
                costs.Clear();
                for (int i = 0; i < facilities.Count; i++)
                    costs.Add(TryPlanActivityFacility(workerId, facilities[i], out long cost, requireSameRoom, acceptHeldCargo) ? cost : (long?)null);
            }
            public bool TrySelectActivityFacility(string workerId, IReadOnlyList<string> facilities, out int selected, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {
                selected = -1;
                long best = long.MaxValue;
                for (int i = 0; i < facilities.Count; i++)
                    if (TryPlanActivityFacility(workerId, facilities[i], out long cost, acceptHeldCargo: acceptHeldCargo) && cost < best)
                    { selected = i; best = cost; }
                return selected >= 0;
            }
            public bool TryBeginActivityFacility(string id, string facility, out long cost, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cost = 0; return false; }
            public MovementResult TryApproachFacilityForActivity(string id, string facility, double seconds, bool acceptHeldCargo = false, bool requireSameRoom = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) => MovementResult.Unreachable;
            public MovementResult ApproachStationInRoom(string id, string facility, double seconds) => MovementResult.Unreachable;
            public void StopActivityMovement(string id) { }
        }

        private sealed class Services : IResidentServices
        {
            public long LayoutRevision => 0;
            public long AvailabilityRevision => LayoutRevision;
            public void ReadLocations(string tag, List<ServiceLocation> locations) => locations.Clear();
            public bool HoldsSeat(string actor) => false;
            public string SeatHolder(string service, int slot) => null;
            public bool TrySwitchVisit(string actor, Func<bool> replacement) => replacement();
            public bool TryOffer(string service, ResidentServiceRequest request, out string item) { item = null; return false; }
            public bool TryBook(string service, string actor, ResidentServiceRequest request, string item, bool restoring = false, bool resumingUse = false) => false;
            public bool TryBeginUse(string service, string actor) => false;
            public bool EndVisit(string service, string actor, bool consume) => false;
        }
    }
}
