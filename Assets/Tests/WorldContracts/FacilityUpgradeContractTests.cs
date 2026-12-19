using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Research;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityUpgradeContractTests
    {
        private const string Basic = "basic", First = "upgrade-iron", Second = "upgrade-medieval";
        private const string CoreA = "core-a", CoreB = "core-b", Desk = "desk", Worker = "worker";

        public static void Run()
        {
            OnlyTheNextUpgradeCanBeRequestedThroughAnEligibleBuilding();
            ResearchQueueCommandsCannotCancelOrReorderAnUpgrade();
            LegacyPreparationKeepsConditionsAcrossResaveAndNewWorldsUseCurrentRules();
            LegacySubmittedCancelledAndCompletedWorkKeepsCreditWithoutInventedKnowledge();
            CurrentFormatDoesNotInferLegacyOrAcceptBrokenHistory();
            PreparationRestoresOnlyTheOriginalBuildingRequestAndCancellationClearsIt();
            WorkersStayAtTheRequestedBuildingAndRecheckItsCapability();
            SubmittedWorkAndTargetSurviveJsonCancelAndRequeueWithoutDoubleConsumption();
            LegacySubmittedWorkUsesOnlyAnUnambiguousCompatibleBuilding();
            WorldsWithoutTheCapabilityKeepTheirExistingResearchCommands();
        }

        [Test]
        public static void OnlyTheNextUpgradeCanBeRequestedThroughAnEligibleBuilding()
        {
            var fixture = new Fixture(); var game = fixture.Create();
            var research = game.Research;
            Assert.That(research.IsUpgrade(First), Is.True);
            Assert.That(research.IsUpgrade(Second), Is.True);
            Assert.That(research.IsUpgrade(Basic), Is.False);
            Assert.That(research.NextUpgrade.Id, Is.EqualTo("iron"));
            Assert.That(research.FindUpgradeStage(First), Is.SameAs(research.NextUpgrade));
            Assert.That(research.FindUpgradeStage(Second).Id, Is.EqualTo("medieval"));
            Assert.That(research.FindUpgradeStage(Basic), Is.Null);
            Assert.That(research.FindUpgradeStage(null), Is.Null);
            Assert.That(research.FindUpgradeStage("not-registered"), Is.Null);
            Assert.That(research.CanUpgradeAt(First, CoreA, out _), Is.False, "The ordinary prerequisite is still required.");
            CompleteBasic(game);
            Assert.That(research.CanQueue(First, out var reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(research.TryQueueAt(First, CoreA, out _), Is.False);
            Assert.That(research.SupportsStation(First, CoreA), Is.False);
            Assert.That(research.TryUpgradeAt(First, Desk, out _), Is.False);
            Assert.That(research.TryUpgradeAt(First, "missing", out _), Is.False);
            Assert.That(research.TryUpgradeAt(Second, CoreA, out _), Is.False);
            Assert.That(research.TryUpgradeAt(Basic, CoreA, out _), Is.False);
            Assert.That(fixture.Delivery.Requests, Is.Empty);
            Assert.That(research.TryUpgradeAt(First, CoreA, out reason), Is.True, reason);
            Assert.That(research.TryUpgradeAt(First, CoreB, out _), Is.False);
            Assert.That(Read(game, First).MaterialStationId, Is.EqualTo(CoreA));
            Assert.That(fixture.Delivery.Requests.Values.Single(), Is.EqualTo(CoreA));
        }

        [Test]
        public static void ResearchQueueCommandsCannotCancelOrReorderAnUpgrade()
        {
            var fixture = new Fixture(); var game = fixture.Create(); CompleteBasic(game);
            var research = game.Research;
            Assert.That(research.TryQueueAt("study-a", Desk, out _), Is.True);
            Assert.That(research.TryUpgradeAt(First, CoreA, out _), Is.True);
            Assert.That(research.TryQueueAt("study-b", Desk, out _), Is.True);
            string[] before = research.Queue.ToArray();
            Assert.That(research.TryRemove(First), Is.False);
            Assert.That(research.TryMove(First, 0), Is.False);
            Assert.That(research.TryMove("study-b", 0), Is.False, "Moving another study across the upgrade must not reorder it indirectly.");
            Assert.That(research.TryCancelUpgrade(First, CoreB, out _), Is.False);
            Assert.That(research.Queue, Is.EqualTo(before));
            Assert.That(research.TryCancelUpgrade(First, CoreA, out var reason), Is.True, reason);
            Assert.That(fixture.Delivery.Requests, Is.Empty);
            Assert.That(research.TryMove("study-b", 0), Is.True);
            Assert.That(research.TryRemove("study-a"), Is.True);
        }

        [Test]
        public static void PreparationRestoresOnlyTheOriginalBuildingRequestAndCancellationClearsIt()
        {
            var fixture = new Fixture(); var game = fixture.Create(); CompleteBasic(game);
            Assert.That(game.Research.TryUpgradeAt(First, CoreA, out _), Is.True);
            var loaded = fixture.Create(); loaded.Restore(Json(game), Array.Empty<SavedResident>(), _ => false);
            Assert.That(Read(loaded, First).MaterialStationId, Is.EqualTo(CoreA));
            Assert.That(Read(loaded, First).MaterialSubmitted, Is.False);
            Assert.That(fixture.Delivery.Requests.Count, Is.EqualTo(1));
            Assert.That(fixture.Delivery.Requests.Values.Single(), Is.EqualTo(CoreA));
            Assert.That(loaded.Research.TryCancelUpgrade(First, CoreA, out _), Is.True);
            Assert.That(fixture.Delivery.Requests, Is.Empty);
            Assert.That(Read(loaded, First).Work, Is.Zero);
            Assert.That(fixture.Delivery.Consumed, Is.Zero);
            var cancelled = Json(loaded);
            loaded = fixture.Create(); loaded.Restore(cancelled, Array.Empty<SavedResident>(), _ => false);
            Assert.That(loaded.Research.TryUpgradeAt(First, CoreA, out var reason), Is.True, reason);
        }

        [Test]
        public static void WorkersStayAtTheRequestedBuildingAndRecheckItsCapability()
        {
            var fixture = new Fixture(); var game = fixture.Create(); CompleteBasic(game);
            Assert.That(game.Research.TryUpgradeAt(First, CoreA, out _), Is.True);
            Claim(game, First, CoreA);
            game.Advance(2);
            Assert.That(Read(game, First).Work, Is.EqualTo(2));
            Assert.That(Read(game, First).MaterialStationId, Is.EqualTo(CoreA));
            fixture.SupportsA = false;
            game.Advance(3);
            Assert.That(Read(game, First).Work, Is.EqualTo(2));
            Assert.That(Read(game, First).ResearcherId, Is.Null);
            Assert.That(((IResidentStationWork)game).TryClaimStation(Worker, ResidentWorkKinds.Research, _ => true), Is.False);
            fixture.SupportsA = true;
            Claim(game, First, CoreA);
            game.Advance(8);
            Assert.That(Read(game, First).IsCompleted, Is.True);
            Assert.That(game.Research.CurrentStage.Id, Is.EqualTo("iron"));
            Assert.That(game.Research.NextUpgrade.Id, Is.EqualTo("medieval"));
            Assert.That(game.Research.TryUpgradeAt(First, CoreA, out _), Is.False);
            Assert.That(game.Research.TryUpgradeAt(Second, CoreA, out var reason), Is.True, reason);
            Assert.That(fixture.Delivery.Consumed, Is.EqualTo(2));
            Assert.That(fixture.Recorded, Is.EqualTo(new[] { Basic, First }));
        }

        [Test]
        public static void SubmittedWorkAndTargetSurviveJsonCancelAndRequeueWithoutDoubleConsumption()
        {
            var fixture = new Fixture(); var game = fixture.Create(); CompleteBasic(game);
            Assert.That(game.Research.TryUpgradeAt(First, CoreA, out _), Is.True);
            Claim(game, First, CoreA); game.Advance(2);
            ((IResidentStationWork)game).ReleaseStationClaim(Worker);
            var saved = Json(game);
            Assert.That(saved.progress.Single(row => row.project == First).materialStation, Is.EqualTo(CoreA));
            var loaded = fixture.Create(); loaded.Restore(saved, Array.Empty<SavedResident>(), _ => false);
            Assert.That(Read(loaded, First).Work, Is.EqualTo(2));
            Assert.That(Read(loaded, First).MaterialSubmitted, Is.True);
            Assert.That(Read(loaded, First).MaterialStationId, Is.EqualTo(CoreA));
            Assert.That(fixture.Delivery.Requests, Is.Empty, "Do not recreate a delivery request after the materials were consumed.");
            Claim(loaded, First, CoreA);
            Assert.That(((IResidentResumableStationWork)loaded).TryCaptureWork(Worker, out var previous), Is.True);
            Assert.That(loaded.Research.TryCancelUpgrade(First, CoreA, out _), Is.True);
            Assert.That(Read(loaded, First).Work, Is.EqualTo(2));
            Assert.That(Read(loaded, First).MaterialSubmitted, Is.True);
            Assert.That(loaded.Research.TryUpgradeAt(First, CoreB, out _), Is.True);
            Assert.That(((IResidentResumableStationWork)loaded).HasWork(Worker, previous), Is.False);
            Claim(loaded, First, CoreB); loaded.Advance(8);
            Assert.That(fixture.Delivery.Consumed, Is.EqualTo(2));
            Assert.That(loaded.Research.CompletionLog.Count(row => row.ProjectId == First), Is.EqualTo(1));
            Assert.That(fixture.Recorded.Count(id => id == Basic), Is.EqualTo(1), "Restoration must not replay completed activity records.");
        }

        [Test]
        public static void LegacySubmittedWorkUsesOnlyAnUnambiguousCompatibleBuilding()
        {
            var fixture = new Fixture(); var game = fixture.Create(); CompleteBasic(game);
            Assert.That(game.Research.TryUpgradeAt(First, CoreA, out _), Is.True);
            Claim(game, First, CoreA); game.Advance(2);
            ((IResidentStationWork)game).ReleaseStationClaim(Worker);
            var saved = Json(game);
            saved.progress.Single(row => row.project == First).materialStation = null;
            var ambiguous = fixture.Create(); var unchanged = ambiguous.Research;
            Assert.Throws<ArgumentException>(() => ambiguous.Restore(saved, Array.Empty<SavedResident>(), _ => false));
            Assert.That(ambiguous.Research, Is.SameAs(unchanged));
            fixture.SupportsB = false;
            var loaded = fixture.Create(); loaded.Restore(saved, Array.Empty<SavedResident>(), _ => false);
            Assert.That(Read(loaded, First).MaterialStationId, Is.EqualTo(CoreA));
            Assert.That(Read(loaded, First).Work, Is.EqualTo(2));
            Assert.That(fixture.Delivery.Consumed, Is.EqualTo(2));
            saved.progress.Single(row => row.project == First).materialStation = Desk;
            unchanged = loaded.Research;
            Assert.Throws<ArgumentException>(() => loaded.Restore(saved, Array.Empty<SavedResident>(), _ => false));
            Assert.That(loaded.Research, Is.SameAs(unchanged));
            Assert.That(Read(loaded, First).MaterialStationId, Is.EqualTo(CoreA));
        }

        [Test]
        public static void WorldsWithoutTheCapabilityKeepTheirExistingResearchCommands()
        {
            var fixture = new Fixture { UpgradesEnabled = false }; var game = fixture.Create(); CompleteBasic(game);
            Assert.That(game.Research.IsUpgrade(First), Is.False);
            Assert.That(game.Research.NextUpgrade, Is.Null);
            Assert.That(game.Research.TryUpgradeAt(First, CoreA, out _), Is.False);
            Assert.That(game.Research.SupportsStation(First, Desk), Is.True);
            Assert.That(game.Research.TryQueueAt(First, Desk, out _), Is.True);
            Assert.That(game.Research.TryQueueAt("study-a", Desk, out _), Is.True);
            Assert.That(game.Research.TryMove(First, 1), Is.True);
            Assert.That(game.Research.TryRemove(First), Is.True);
        }

        private static ResearchCheckpoint OldJson(ResearchSimulation game)
        {
            var saved = Json(game); saved.formatVersion = 0; saved.legacyProjects = null; return saved;
        }

        [Test]
        public static void LegacyPreparationKeepsConditionsAcrossResaveAndNewWorldsUseCurrentRules()
        {
            var fixture = new Fixture(); var old = fixture.Create(); CompleteBasic(old);
            Assert.That(old.Research.TryUpgradeAt(First, CoreA, out _), Is.True);
            var saved = OldJson(old); fixture.Revised = true;
            var loaded = fixture.Create(); loaded.Restore(saved, Array.Empty<SavedResident>(), _ => false);
            Assert.That(Read(loaded, First).RequiredWork, Is.EqualTo(10));
            Assert.That(loaded.Research.Projects.Single(p => p.Id == First).Materials.Single().Units, Is.EqualTo(2));
            Assert.That(fixture.Delivery.RequestedUnits, Is.EqualTo(2));
            var again = Json(loaded);
            Assert.That(again.formatVersion, Is.EqualTo(1));
            Assert.That(again.legacyProjects, Is.EquivalentTo(new[] { First }));
            var replay = fixture.Create(); replay.Restore(again, Array.Empty<SavedResident>(), _ => false);
            Assert.That(replay.Research.TryCancelUpgrade(First, CoreA, out _), Is.True);
            Assert.That(replay.Research.TryUpgradeAt(First, CoreB, out _), Is.True);
            Assert.That(fixture.Delivery.RequestedUnits, Is.EqualTo(2));
            var blank = fixture.Create(); blank.Restore(OldJson(fixture.Create()), Array.Empty<SavedResident>(), _ => false);
            Assert.That(Read(blank, First).RequiredWork, Is.EqualTo(20));
            var copy = fixture.Create(false); loaded.CopyDefinitionsTo(copy); CompleteBasic(copy);
            Assert.That(Read(copy, First).RequiredWork, Is.EqualTo(20));
            Assert.That(copy.Research.CanUpgradeAt(First, CoreA, out _), Is.False, "A separate world must still require the added study.");
            loaded.Restore(Json(copy), Array.Empty<SavedResident>(), _ => false);
            Assert.That(Read(loaded, First).RequiredWork, Is.EqualTo(20), "Switching saves must use the configured current definitions.");
        }

        [Test]
        public static void LegacySubmittedCancelledAndCompletedWorkKeepsCreditWithoutInventedKnowledge()
        {
            var fixture = new Fixture(); var old = fixture.Create(); CompleteBasic(old);
            Assert.That(old.Research.TryUpgradeAt(First, CoreA, out _), Is.True);
            Claim(old, First, CoreA); old.Advance(2);
            ((IResidentStationWork)old).ReleaseStationClaim(Worker);
            Assert.That(old.Research.TryCancelUpgrade(First, CoreA, out _), Is.True);
            var saved = OldJson(old); fixture.Revised = true;
            var loaded = fixture.Create(); loaded.Restore(saved, Array.Empty<SavedResident>(), _ => false);
            Assert.That(Read(loaded, First).Work, Is.EqualTo(2));
            Assert.That(Read(loaded, First).MaterialSubmitted, Is.True);
            Assert.That(loaded.Research.TryUpgradeAt(First, CoreB, out _), Is.True);
            Claim(loaded, First, CoreB); loaded.Advance(8);
            Assert.That(Read(loaded, First).IsCompleted, Is.True);
            Assert.That(fixture.Delivery.Consumed, Is.EqualTo(2));
            Assert.That(Read(loaded, "study-a").IsCompleted, Is.False);
            var completed = Json(loaded); var replay = fixture.Create(); replay.Restore(completed, Array.Empty<SavedResident>(), _ => false);
            Assert.That(replay.Research.CurrentStage.Id, Is.EqualTo("iron"));
            Assert.That(Read(replay, First).RequiredWork, Is.EqualTo(10));
            var oldCompleted = OldJson(loaded); replay.Restore(oldCompleted, Array.Empty<SavedResident>(), _ => false);
            Assert.That(Read(replay, First).IsCompleted, Is.True);
            Assert.That(fixture.Recorded.Count(id => id == First), Is.EqualTo(1));
        }

        [Test]
        public static void CurrentFormatDoesNotInferLegacyOrAcceptBrokenHistory()
        {
            var fixture = new Fixture(); var old = fixture.Create(); CompleteBasic(old);
            Assert.That(old.Research.TryUpgradeAt(First, CoreA, out _), Is.True);
            var current = Json(old); fixture.Revised = true;
            var loaded = fixture.Create();
            Assert.Throws<ArgumentException>(() => loaded.Restore(current, Array.Empty<SavedResident>(), _ => false));
            Assert.That(loaded.Research.CompletionLog, Is.Empty, "A rejected restore must not replace the live ledger.");
            var invalid = OldJson(old); invalid.completed = Array.Empty<ResearchCheckpoint.Completion>();
            Assert.Throws<ArgumentException>(() => loaded.Restore(invalid, Array.Empty<SavedResident>(), _ => false));
            invalid = Json(fixture.Create()); invalid.legacyProjects = new[] { First };
            Assert.Throws<ArgumentException>(() => loaded.Restore(invalid, Array.Empty<SavedResident>(), _ => false));
            invalid = Json(old); invalid.legacyProjects = new[] { First, First };
            Assert.Throws<ArgumentException>(() => loaded.Restore(invalid, Array.Empty<SavedResident>(), _ => false));
            invalid = Json(old); invalid.formatVersion = 2;
            Assert.Throws<ArgumentException>(() => loaded.Restore(invalid, Array.Empty<SavedResident>(), _ => false));
        }

        private static ResearchCheckpoint Json(ResearchSimulation game) => JsonUtility.FromJson<ResearchCheckpoint>(JsonUtility.ToJson(game.Capture()));
        private static ResearchView Read(ResearchSimulation game, string project)
        { Assert.That(game.Research.TryRead(project, out var result), Is.True); return result; }
        private static void CompleteBasic(ResearchSimulation game)
        {
            Assert.That(game.Research.TryQueueAt(Basic, Desk, out var reason), Is.True, reason);
            Claim(game, Basic, Desk); game.Advance(1);
            Assert.That(Read(game, Basic).IsCompleted, Is.True);
        }
        private static void Claim(ResearchSimulation game, string project, string station)
        {
            var work = (IResidentStationWork)game;
            Assert.That(work.TryClaimStation(Worker, ResidentWorkKinds.Research, _ => true), Is.True);
            Assert.That(Read(game, project).StationId, Is.EqualTo(station));
            work.ReportPresence(Worker, station, new CellCoord(0, 0));
        }
        private sealed class Fixture
        {
            internal bool UpgradesEnabled = true, SupportsA = true, SupportsB = true, Revised;
            internal readonly Delivery Delivery = new();
            internal readonly List<string> Recorded = new();
            internal ResearchSimulation Create(bool configure = true)
            {
                var benches = new[] { new ResearchBench(Desk, 1, new[] { "core" }), new ResearchBench(CoreB, 1, new[] { "core" }), new ResearchBench(CoreA, 1, new[] { "core" }) };
                var game = new ResearchSimulation(() => true, () => benches.Length, i => benches[i], (_, _) => 1, (_, _, _) => { }, (_, label) => Recorded.Add(label),
                    delivery: Delivery, hasUpgradeDefinitions: () => UpgradesEnabled,
                    supportsUpgrade: (id, definition) => definition.Accepts(new[] { "core" }) && (id == CoreA && SupportsA || id == CoreB && SupportsB));
                ResearchDefinition Project(string id, double work, string[] before = null, bool materials = false) => new(id, id, work,
                    before ?? Array.Empty<string>(), Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>(),
                    materials ? new[] { new ResearchMaterialRequirement("wood", "Wood", 2) } : Array.Empty<ResearchMaterialRequirement>(), new[] { "core" }, ResearchMaterialSubmission.AtStation);
                var first = Project(First, 10, new[] { Basic }, true);
                if (Revised) first = new ResearchDefinition(First, First, 20, new[] { Basic, "study-a" },
                    Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>(), new[] { new ResearchMaterialRequirement("wood", "Wood", 3) },
                    new[] { "core" }, ResearchMaterialSubmission.AtStation, legacyDefinition: first);
                var definitions = new[] { Project(Basic, 1), first, Project(Second, 10), Project("study-a", 1), Project("study-b", 1) };
                var stages = new ResearchProgressionDefinition("primitive", new[] {
                    new ResearchStageDefinition("primitive", "Primitive", null, null, new[] { Basic, First, "study-a", "study-b" }),
                    new ResearchStageDefinition("iron", "Iron", "primitive", First, new[] { Second }),
                    new ResearchStageDefinition("medieval", "Medieval", "iron", Second, Array.Empty<string>()) });
                if (configure) game.Configure(definitions, "research-speed", stages); return game;
            }
        }
        private sealed class Delivery : IResearchMaterialDelivery
        {
            internal readonly Dictionary<string, string> Requests = new(StringComparer.Ordinal);
            internal int Consumed, RequestedUnits;
            public bool CanPrepare(string owner, string station, IReadOnlyList<ResearchMaterialRequirement> rows, out string reason) { reason = null; return true; }
            public void Require(string owner, string station, IReadOnlyList<ResearchMaterialRequirement> rows) { Requests[owner] = station; RequestedUnits = rows.Sum(row => row.Units); }
            public void Release(string owner, string station) => Requests.Remove(owner);
            public bool CanSubmit(string station, IReadOnlyList<ResearchMaterialRequirement> rows, out ResearchMaterialRequirement missing) { missing = default; return true; }
            public bool TrySubmit(string owner, string station, IReadOnlyList<ResearchMaterialRequirement> rows, out ResearchMaterialRequirement missing)
            { Consumed += rows.Sum(row => row.Units); missing = default; return true; }
        }
    }
}
