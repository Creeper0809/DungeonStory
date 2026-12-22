using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Navigation;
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
    public static class AuditResidentQueryTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        public static void Verify()
        {
            FailedDiningQueriesReportAllocationAndKeepTheirWorldOwner();
            DiningQueryClearsAfterExceptionAndRejectsSameWorldReentry();
            DeferredDiningDecisionsPreserveQueriesAndNeeds();
            RumorTopicsKeepIndependentRadiiAndOcclusion(false);
            RumorTopicsKeepIndependentRadiiAndOcclusion(true);
        }

        [Test]
        public static void FailedDiningQueriesReportAllocationAndKeepTheirWorldOwner()
        {
            var first = Create();
            var second = Create();
            first.Dining.OnOrder = () => second.Simulation.Advance(1);
            for (int i = 0; i < 8; i++) first.Simulation.Advance(1);
            Assert.That(first.Dining.Errors + second.Dining.Errors, Is.Zero);
            Assert.That(first.Dining.Requests, Is.GreaterThan(0));
            Assert.That(second.Dining.Requests, Is.GreaterThan(0));
            first.Dining.OnOrder = null;
            int requests = first.Dining.Requests;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < 1000; i++) first.Simulation.Advance(1);
            long ticks = Stopwatch.GetTimestamp() - started;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            requests = first.Dining.Requests - requests;
            Assert.That(requests, Is.GreaterThan(0));
            Assert.That(first.Dining.Errors, Is.Zero);
            Assert.That(first.Simulation.Capture().actors.All(row => !row.restaurantMeal), Is.True);
            Assert.That(first.Simulation.Residents.TryRead("hungry", out var resident), Is.True);
            Assert.That(resident.RestaurantMeal, Is.False);
            Assert.Throws<InvalidOperationException>(() => first.Dining.LastRoute(Array.Empty<ServiceLocation>(), new List<long?>()));
            TestContext.Progress.WriteLine($"AUDIT_B03 queries={requests} bytes={allocated} bytesPerQuery={(double)allocated / requests:F3} ticks={ticks} frequency={Stopwatch.Frequency}");
        }

        [Test]
        public static void DeferredDiningDecisionsPreserveQueriesAndNeeds()
        {
            var normal = Create(); var deferred = Create();
            for (int tick = 0; tick < 8; tick++)
            {
                normal.Simulation.Advance(1);
                int before = deferred.Dining.Requests;
                deferred.Simulation.Advance(1, true);
                Assert.That(deferred.Dining.Requests, Is.EqualTo(before));
                int visits = 0;
                while (deferred.Simulation.HasPendingDecisions)
                {
                    deferred.Simulation.ContinueDecisions(1);
                    Assert.That(++visits, Is.LessThanOrEqualTo(4));
                }
                Assert.That(deferred.Dining.Requests, Is.EqualTo(normal.Dining.Requests));
                Assert.That(deferred.Dining.Errors + normal.Dining.Errors, Is.Zero);
                var expected = normal.Simulation.Capture().actors;
                var actual = deferred.Simulation.Capture().actors;
                Assert.That(actual.SelectMany(a => a.needs).Select(n => (n.id, n.value)),
                    Is.EqualTo(expected.SelectMany(a => a.needs).Select(n => (n.id, n.value))));
            }
            var pending = Create(); var completed = Create();
            pending.Simulation.Advance(1, true);
            completed.Simulation.Advance(1);
            pending.Simulation.Advance(1, true);
            completed.Simulation.Advance(1, true);
            Assert.That(pending.Dining.Requests, Is.EqualTo(completed.Dining.Requests));
            int reentries = 0;
            pending.Dining.OnOrder = () =>
            {
                Assert.Throws<InvalidOperationException>(() => pending.Simulation.ContinueDecisions(1));
                reentries++;
            };
            for (int tick = 0; tick < 8; tick++)
            {
                pending.Simulation.Advance(1, true);
                while (pending.Simulation.HasPendingDecisions) pending.Simulation.ContinueDecisions(1);
            }
            Assert.That(reentries, Is.GreaterThan(0));
        }

        [Test]
        public static void DiningQueryClearsAfterExceptionAndRejectsSameWorldReentry()
        {
            var fixture = Create();
            fixture.Dining.ThrowNext = true;
            Assert.Throws<InvalidOperationException>(() => fixture.Simulation.Advance(1));
            fixture.Simulation.Advance(1);
            int blocked = 0;
            fixture.Dining.OnOrder = () =>
            {
                try { fixture.Simulation.Advance(1); }
                catch (InvalidOperationException) { blocked++; }
            };
            for (int i = 0; i < 8; i++) fixture.Simulation.Advance(1);
            Assert.That(blocked, Is.GreaterThan(0));
            Assert.That(fixture.Dining.Errors, Is.Zero);
            Assert.That(fixture.Simulation.Capture().actors.All(row => !row.restaurantMeal), Is.True);
            fixture.Dining.OnOrder = null;
            fixture.Simulation.Advance(1);
            Assert.Throws<InvalidOperationException>(() => fixture.Dining.LastCooks(_ => true));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void RumorTopicsKeepIndependentRadiiAndOcclusion(bool reverse)
        {
            var journal = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentJournalCatalogSO>(Folder + "Resident journal.asset"));
            var topics = new ResidentRumorTopicSO[2];
            var witnesses = new ResidentWitnessRuleSO[2];
            try
            {
                using (var settings = new SerializedObject(journal))
                {
                    var original = (ResidentRumorTopicSO)settings.FindProperty("topics").GetArrayElementAtIndex(0).objectReferenceValue;
                    for (int i = 0; i < 2; i++)
                    {
                        topics[i] = Object.Instantiate(original);
                        witnesses[i] = ScriptableObject.CreateInstance<ResidentWitnessRuleSO>();
                        using var topic = new SerializedObject(topics[i]);
                        topic.FindProperty("id").stringValue = i == 0 ? "rumor:audit-near" : "rumor:audit-far";
                        topic.FindProperty("source").objectReferenceValue = settings.FindProperty("harvestCompleted").objectReferenceValue;
                        topic.FindProperty("witnesses").objectReferenceValue = witnesses[i];
                        topic.ApplyModifiedPropertiesWithoutUndo();
                        using var witness = new SerializedObject(witnesses[i]);
                        witness.FindProperty("includeLocalWitnesses").boolValue = true;
                        witness.FindProperty("witnessRadius").intValue = i == 0 ? 2 : 10;
                        witness.ApplyModifiedPropertiesWithoutUndo();
                    }
                    settings.FindProperty("topics").arraySize = 2;
                    settings.FindProperty("topics").GetArrayElementAtIndex(0).objectReferenceValue = topics[reverse ? 1 : 0];
                    settings.FindProperty("topics").GetArrayElementAtIndex(1).objectReferenceValue = topics[reverse ? 0 : 1];
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                var fixture = Create(journal);
                Assert.That(fixture.World.TryChangeBoundary(new BoundaryCoord(8, 0, BoundaryAxis.Vertical),
                    new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                fixture.Simulation.RecordHarvest("hungry", "wood", 1, new CellCoord(1, 0));
                Assert.That(fixture.Simulation.Residents.GetRumors("hungry").Select(row => row.TopicId), Is.EquivalentTo(new[] { "rumor:audit-near", "rumor:audit-far" }));
                Assert.That(fixture.Simulation.Residents.GetRumors("cook").Select(row => row.TopicId), Is.EquivalentTo(new[] { "rumor:audit-near", "rumor:audit-far" }));
                Assert.That(fixture.Simulation.Residents.GetRumors("far").Single().TopicId, Is.EqualTo("rumor:audit-far"));
                Assert.That(fixture.Simulation.Residents.GetRumors("hidden"), Is.Empty);
                Assert.That(fixture.Simulation.Residents.JournalMetrics.WitnessCandidates, Is.EqualTo(4));
                for (int i = 0; i < 32; i++) fixture.Simulation.RecordHarvest("hungry", "wood", 1, new CellCoord(1, 0));
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long started = Stopwatch.GetTimestamp();
                for (int i = 0; i < 1000; i++) fixture.Simulation.RecordHarvest("hungry", "wood", 1, new CellCoord(1, 0));
                long ticks = Stopwatch.GetTimestamp() - started;
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                TestContext.Progress.WriteLine($"AUDIT_B13 events=1000 topics=2 observers=3 bytes={allocated} ticks={ticks} frequency={Stopwatch.Frequency}");
            }
            finally
            {
                foreach (var topic in topics) Object.DestroyImmediate(topic);
                foreach (var witness in witnesses) Object.DestroyImmediate(witness);
                Object.DestroyImmediate(journal);
            }
        }

        private sealed class Fixture
        {
            internal GridWorld World;
            internal ResidentSimulation Simulation;
            internal DiningProbe Dining;
        }

        [Test]
        public static void LegacySharedHomeUpgradesBothDirectionsInResidentCheckpoint()
        {
            var data = Create().Simulation.Capture();
            data.households = null;
            data.relationships = new[] { new SavedResidentAffinity {
                first = "cook", second = "hungry", affinity = 12, stage = (DungeonStory.World.Relationships.PartnershipStage)3 } };
            var simulation = Create(enroll: false).Simulation;
            simulation.Restore(data, 44);
            var residents = simulation.Residents;
            Assert.That(residents.TryReadPartnership("cook", out var partner, out var stage), Is.True);
            Assert.That(partner, Is.EqualTo("hungry"));
            Assert.That(stage, Is.EqualTo(DungeonStory.World.Relationships.PartnershipStage.Married));
            Assert.That(residents.AffinityBetween("cook", "hungry"), Is.EqualTo(12));
            Assert.That(residents.AffinityBetween("hungry", "cook"), Is.EqualTo(12));
            Assert.That(residents.TryReadHousehold("cook", out var home), Is.True);
            Assert.That(residents.GetHouseholdMembers(home), Is.EquivalentTo(new[] { "cook", "hungry" }));
        }

        private static Fixture Create(ResidentJournalCatalogSO journal = null, bool enroll = true)
        {
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(Folder + "Daily resident routine.asset"));
            try
            {
                using (var data = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(data);
                    ResidentNeedTests.ConfigureNeed(data, "need:hunger", 0, 0);
                    data.FindProperty("hazards").ClearArray();
                    data.FindProperty("sustainedNeeds").ClearArray();
                    data.FindProperty("traits").ClearArray();
                    data.FindProperty("startingTraitGroups").ClearArray();
                    data.FindProperty("journal").objectReferenceValue = journal;
                    var activities = data.FindProperty("activities");
                    activities.arraySize = 1;
                    activities.GetArrayElementAtIndex(0).objectReferenceValue = AssetDatabase.LoadAssetAtPath<ResidentActivitySO>(Folder + "Eat a meal.asset");
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var definition = routine.Compile(_ => true, _ => throw new InvalidOperationException("No fixture hazards."),
                    Array.Empty<KeyValuePair<string, ResidentNeedSO>>(), hasPerformance: _ => true);
                var world = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Folder + "WorldCatalog.asset")
                    .CreateWorld(20, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                var work = new WorkProbe();
                var dining = new DiningProbe(work);
                var simulation = new ResidentSimulation(work, new EmptyServices(), world.Grid, null, (_, _, _) => null, dining: dining);
                simulation.Configure(definition);
                if (enroll)
                    foreach (var worker in work.Workers) Assert.That(simulation.Residents.TryEnroll(worker.Id), Is.True);
                return new Fixture { World = world, Simulation = simulation, Dining = dining };
            }
            finally { Object.DestroyImmediate(routine); }
        }

        private sealed class DiningProbe : IResidentDining
        {
            public bool TryShortenPickup(string resident, CellCoord start, ReadResidentDiningRoutes routes, out string table, out string item)
            { table = item = null; return false; }
            public bool TryReadSeat(string resident, out CellCoord cell) { cell = default; return false; }
            private readonly WorkProbe work;
            private readonly Predicate<string> canCook = id => id == "cook";
            private readonly List<long?> costs = new();
            private readonly ServiceLocation[] locations = { new("table", new CellCoord(2, 0)), new("missing", new CellCoord(3, 0)), new("table", new CellCoord(2, 0)) };
            internal ReadResidentDiningRoutes LastRoute;
            internal Func<Predicate<string>, bool> LastCooks;
            internal Action OnOrder;
            internal int Requests, Errors;
            internal bool ThrowNext;
            internal DiningProbe(WorkProbe work) => this.work = work;
            public bool TryOrder(string resident, CellCoord start, string filter, ReadResidentDiningRoutes route,
                Func<Predicate<string>, bool> cooks, long travelLimit, out string table, out string item)
            {
                table = item = null;
                Requests++;
                LastRoute = route; LastCooks = cooks;
                if (ThrowNext) { ThrowNext = false; throw new InvalidOperationException("Fixture order interruption."); }
                OnOrder?.Invoke();
                costs.Add(-1);
                int batches = work.BatchRequests;
                route(locations, costs);
                if (work.BatchRequests != batches + 1 || costs.Count != 3 || costs[0] != 42 || costs[1].HasValue || costs[2] != 42 || work.LastPlanned != resident || cooks(canCook) != (resident != "cook")) Errors++;
                return false;
            }
            public DiningProgress AdvanceMeal(string resident, CellCoord cell, bool arrived, double seconds) => DiningProgress.Cancelled;
            public bool TryReadPickup(string resident, out string facility) { facility = null; return false; }
            public bool IsCarryingMeal(string resident) => false;
            public void CancelMeal(string resident) { }
            public bool ExpectRestoredMeal(string resident, string table, string item, string filter) => false;
        }

        private sealed class Worker : IRoutineWorker
        {
            public void PauseForItemHandling() { }
            public string Id { get; }
            public CellCoord Cell { get; }
            internal Worker(string id, int x) { Id = id; Cell = new CellCoord(x, 0); }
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

        private sealed class WorkProbe : IResidentWork
        {
            public bool TryPlanActivityPositionAvoiding(string actor, CellCoord destination, Predicate<CellCoord> allowed, out long cost, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) =>
                throw new NotSupportedException("This query fixture has no restricted-path navigation.");
            internal readonly Worker[] Workers = { new("hungry", 1), new("cook", 2), new("far", 6), new("hidden", 9) };
            internal string LastPlanned;
            internal int BatchRequests;
            public bool ContainsWorker(string id) => Array.Exists(Workers, worker => worker.Id == id);
            public bool HasWork => false;
            public long ExpandedNodes => 0;
            public bool TryObserveForRoutine(string id, out IRoutineWorker view) { view = Array.Find(Workers, worker => worker.Id == id); return view != null; }
            public bool ClaimForRoutine(string id, bool restoring, Func<bool> accepts, Func<bool> mayBuild) => true;
            public bool ReleaseFromRoutine(string id) => true;
            public bool InterruptForRoutine(string id) => true;
            public bool TryAssignAvailableWork(string id, FieldWork allowed) => false;
            public void ClearEvacuationRoutes() { }
            public bool TryPlanEvacuation(string id, Predicate<CellCoord> safe, bool allowSearch, out CellCoord destination, out bool deferred) { destination = default; deferred = false; return false; }
            public MovementResult MoveForEvacuation(string id, CellCoord destination, double seconds) => MovementResult.Unreachable;
            public bool TryFindActivityPosition(string actor, Predicate<CellCoord> matches, out CellCoord cell, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cell = default; return false; }
            public MovementResult TryMoveForActivity(string id, CellCoord destination, double seconds, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) => MovementResult.Unreachable;
            public bool TryPlanActivityFacility(string worker, string facility, out long cost, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { LastPlanned = worker; cost = 42; return facility != "missing"; }
            public void ReadActivityFacilityCosts(string workerId, IReadOnlyList<string> facilities, IList<long?> costs, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {
                BatchRequests++;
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
            public bool TryBeginActivityFacility(string worker, string facility, out long cost, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cost = 0; return false; }
            public MovementResult TryApproachFacilityForActivity(string id, string facility, double seconds, bool acceptHeldCargo = false, bool requireSameRoom = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) => MovementResult.Unreachable;
            public MovementResult ApproachStationInRoom(string id, string facility, double seconds) => MovementResult.Unreachable;
            public void StopActivityMovement(string id) { }
        }

        private sealed class EmptyServices : IResidentServices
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
