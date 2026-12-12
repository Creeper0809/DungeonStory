using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Research;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResearchContractTests
    {
        public const string Medicine = "research:field-medicine", Defense = "research:defense-engineering";
        public const string Bench = "research-table", BenchBlueprint = "research-bench";
        public const string Recipe = "field-dressing", Product = "item:wound-dressing";
        public const string Trap = "new-trap", TrapBlueprint = "burst-entry-trap";
        public const string First = ResidentNeedTests.Person, Second = "research-relief";
        public const int BenchX = 6, TrapX = 12;
        private const string Store = "research-materials";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [TestCase(ResidentWorkKinds.Research)]
        [TestCase(ResidentWorkKinds.Production)]
        public static void SavedStationClaimsRequireOneActiveMatchingDuty(string kind)
        {
            var row = new SavedResident { id = First, stationWorkKind = kind };
            var rows = new[] { row };
            Assert.DoesNotThrow(() => SavedResident.ValidateStationAssignments(new[] { First }, rows, kind, _ => false));
            Assert.Throws<ArgumentException>(() => SavedResident.ValidateStationAssignments(new[] { First, First }, rows, kind, _ => false));
            Assert.Throws<ArgumentException>(() => SavedResident.ValidateStationAssignments(new[] { First }, rows, kind, _ => true));
            Assert.Throws<ArgumentException>(() => SavedResident.ValidateStationAssignments(Array.Empty<string>(), rows, kind, _ => false));
            Assert.Throws<ArgumentException>(() => SavedResident.ValidateStationAssignments(new[] { First }, null, kind, _ => false));
            row.disabled = true;
            Assert.Throws<ArgumentException>(() => SavedResident.ValidateStationAssignments(new[] { First }, rows, kind, _ => false));
            row.disabled = false;
            row.stationWorkKind = "other-duty";
            Assert.Throws<ArgumentException>(() => SavedResident.ValidateStationAssignments(new[] { First }, rows, kind, _ => false));
        }

        [Test]
        public static void ResearchersHandOffAndUnlockRealConstructionAndProduction()
        {
            foreach (var _ in Frames()) { }
        }

        [Test]
        public static void StandaloneResearchProviderClaimsOnlyItsDeclaredDuty()
        {
            var simulation = new ResearchSimulation(() => true, () => 1, _ => new ResearchBench(Bench, 1),
                (_, _) => 1, (_, _, _) => { }, (_, _) => { });
            simulation.Configure(new[] { new ResearchDefinition(Medicine, "Field medicine", 2,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>()) }, null);
            IResidentStationWork provider = simulation;
            Assert.That(simulation.Research.TryQueue(Medicine, out var reason), Is.True, reason);
            var duty = provider.Duties.Single();
            Assert.That(duty.kind, Is.EqualTo(ResidentWorkKinds.Research));
            Assert.That(provider.TryClaimStation(First, ResidentWorkKinds.Production, _ => true), Is.False);
            Assert.That(provider.TryClaimStation(First, duty.kind, _ => true), Is.True);
            simulation.Advance(1);
            Assert.That(simulation.Research.TryRead(Medicine, out var pending), Is.True);
            Assert.That(pending.Work, Is.Zero);
            provider.ReportPresence(First, Bench, new CellCoord(BenchX, 0));
            simulation.Advance(2);
            Assert.That(simulation.Research.CompletionLog.Single().ResearcherId, Is.EqualTo(First));
        }

        [Test]
        public static void ResumeTokenKeepsExactQueuedResearchAndRejectsCancelledGeneration()
        {
            var simulation = new ResearchSimulation(() => true, () => 1, _ => new ResearchBench(Bench, 1),
                (_, _) => 1, (_, _, _) => { }, (_, _) => { });
            simulation.Configure(new[] { new ResearchDefinition(Medicine, "Medicine", 4,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>()),
                new ResearchDefinition(Defense, "Defense", 4, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>()) }, null);
            IResidentStationWork work = simulation;
            IResidentResumableStationWork resumable = simulation;
            Assert.That(simulation.Research.TryQueue(Medicine, out _), Is.True);
            Assert.That(work.TryClaimStation(First, ResidentWorkKinds.Research, _ => true), Is.True);
            work.ReportPresence(First, Bench, new CellCoord(0, 0)); simulation.Advance(1);
            Assert.That(resumable.TryCaptureWork(First, out var token), Is.True);
            work.ReleaseStationClaim(First);
            Assert.That(work.TryClaimStation(Second, ResidentWorkKinds.Research, _ => true), Is.True);
            Assert.That(resumable.HasWork(First, token), Is.True);
            Assert.That(resumable.TryResumeWork(First, token, _ => true), Is.False);
            work.ReleaseStationClaim(Second);
            Assert.That(resumable.TryResumeWork(First, token, _ => false), Is.False);
            Assert.That(resumable.TryResumeWork(First, token, _ => true), Is.True);
            Assert.That(simulation.Research.TryRead(Medicine, out var progress), Is.True);
            Assert.That(progress.Work, Is.EqualTo(1));
            work.ReleaseStationClaim(First);
            var restored = new ResearchSimulation(() => true, () => 1, _ => new ResearchBench(Bench, 1),
                (_, _) => 1, (_, _, _) => { }, (_, _) => { });
            simulation.CopyDefinitionsTo(restored);
            restored.Restore(simulation.Capture(), Array.Empty<SavedResident>(), _ => false);
            Assert.That(((IResidentResumableStationWork)restored).HasWork(First, token), Is.True);
            Assert.That(simulation.Research.TryQueue(Defense, out _), Is.True);
            Assert.That(simulation.Research.TryMove(Defense, 0), Is.True);
            Assert.That(resumable.HasWork(First, token), Is.True);
            Assert.That(resumable.TryResumeWork(First, token, _ => true), Is.False,
                "Resuming an old assignment must respect the first unassigned queued project.");
            Assert.That(simulation.Research.TryRemove(Defense), Is.True);
            Assert.That(simulation.Research.TryRemove(Medicine), Is.True);
            Assert.That(simulation.Research.TryQueue(Medicine, out _), Is.True);
            Assert.That(resumable.HasWork(First, token), Is.False);
            Assert.That(resumable.TryResumeWork(First, token, _ => true), Is.False);
        }

        [Test]
        public static void ResearchSampleIsSubmittedOnceAcrossCancellationAndRestore()
        {
            var materials = new SampleMaterials();
            var simulation = SampleSimulation(materials);
            Assert.That(simulation.Research.CanQueue(Medicine, out var reason), Is.False);
            Assert.That(reason, Does.Contain("희귀 종자").And.Contain("2"));
            Assert.That(simulation.Research.TryQueue(Medicine, out _), Is.False);
            Assert.That(materials.Submissions, Is.Zero);
            materials.Units = 2;
            Assert.That(simulation.Research.TryQueue(Medicine, out _), Is.True);
            Assert.That(materials.Units, Is.Zero);
            Assert.That(simulation.Research.TryQueue(Medicine, out _), Is.False);
            Assert.That(simulation.Research.TryRemove(Medicine), Is.True);
            var saved = simulation.Capture();
            Assert.That(saved.progress.Single().materialSubmitted, Is.True);
            Assert.That(saved.progress.Single().work, Is.Zero);
            var restored = SampleSimulation(materials);
            restored.Restore(saved, Array.Empty<SavedResident>(), _ => false);
            Assert.That(restored.Research.TryQueue(Medicine, out _), Is.True);
            Assert.That(restored.Research.TryRead(Medicine, out var view), Is.True);
            Assert.That(view.MaterialSubmitted, Is.True);
            IResidentStationWork worker = restored;
            Assert.That(worker.TryClaimStation(First, ResidentWorkKinds.Research, _ => true), Is.True);
            worker.ReportPresence(First, Bench, new CellCoord(0, 0));
            restored.Advance(4);
            Assert.That(restored.Research.HasKnowledge(Medicine), Is.True);
            Assert.That(materials.Submissions, Is.EqualTo(1));
            var complete = SampleSimulation(materials);
            complete.Restore(restored.Capture(), Array.Empty<SavedResident>(), _ => false);
            Assert.That(complete.Research.HasKnowledge(Medicine), Is.True);
            Assert.That(materials.Submissions, Is.EqualTo(1));
        }

        [Test]
        public static void SampleSubmissionRechecksInventoryAndRejectsInvalidProgressAtomically()
        {
            var materials = new SampleMaterials { Units = 2 };
            var simulation = SampleSimulation(materials);
            Assert.That(simulation.Research.CanQueue(Medicine, out _), Is.True);
            materials.RejectSubmission = true;
            Assert.That(simulation.Research.TryQueue(Medicine, out _), Is.False);
            Assert.That(materials.Units, Is.EqualTo(2));
            Assert.That(simulation.Research.Queue, Is.Empty);
            Assert.That(simulation.Research.TryRead(Medicine, out var view), Is.True);
            Assert.That(view.MaterialSubmitted, Is.False);
            materials.RejectSubmission = false;
            Assert.That(simulation.Research.TryQueue(Medicine, out _), Is.True);
            var saved = simulation.Capture();
            saved.progress.Single().materialSubmitted = false;
            Assert.Throws<ArgumentException>(() => simulation.Restore(saved, Array.Empty<SavedResident>(), _ => false));
            Assert.That(simulation.Research.Queue, Is.EqualTo(new[] { Medicine }));
            Assert.That(materials.Submissions, Is.EqualTo(1));
            saved.progress.Single().queued = false;
            saved.progress.Single().work = 1;
            Assert.Throws<ArgumentException>(() => simulation.Restore(saved, Array.Empty<SavedResident>(), _ => false));
            var plain = SampleSimulation(materials, false);
            saved.progress.Single().work = 0;
            saved.progress.Single().materialSubmitted = true;
            Assert.Throws<ArgumentException>(() => plain.Restore(saved, Array.Empty<SavedResident>(), _ => false));
            saved.progress.Single().materialSubmitted = false;
            saved.progress.Single().queueSequence = long.MaxValue;
            simulation.Restore(saved, Array.Empty<SavedResident>(), _ => false);
            materials.Units = 2;
            Assert.That(simulation.Research.TryQueue(Medicine, out _), Is.False);
            Assert.That(materials.Units, Is.EqualTo(2));
            Assert.That(materials.Submissions, Is.EqualTo(1));
        }

        private static ResearchSimulation SampleSimulation(SampleMaterials materials, bool sample = true)
        {
            var simulation = new ResearchSimulation(() => true, () => 1, _ => new ResearchBench(Bench, 1),
                (_, _) => 1, (_, _, _) => { }, (_, _) => { }, materials: materials);
            simulation.Configure(new[] { new ResearchDefinition(Medicine, "Cultivar", 4,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>(),
                sample ? new[] { new ResearchMaterialRequirement("rare-seed", "희귀 종자", 2) } : Array.Empty<ResearchMaterialRequirement>()) }, null);
            return simulation;
        }

        private sealed class SampleMaterials : IResearchMaterials
        {
            internal int Units, Submissions;
            internal bool RejectSubmission;
            public bool CanSubmit(IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing)
            {
                foreach (var row in requirements)
                    if (row.Item != "rare-seed" || Units < row.Units) { missing = row; return false; }
                missing = default;
                return true;
            }
            public bool TrySubmit(IReadOnlyList<ResearchMaterialRequirement> requirements, out ResearchMaterialRequirement missing)
            {
                if (!CanSubmit(requirements, out missing)) return false;
                if (RejectSubmission) { missing = requirements[0]; return false; }
                foreach (var row in requirements) Units -= row.Units;
                Submissions++;
                return true;
            }
        }

        public static IEnumerable<(GridWorld world, string moment, string project)> Frames(Action<string> queueInUi = null, Action removeInUi = null)
        {
            StandaloneResearchProviderClaimsOnlyItsDeclaredDuty();
            var world = ProductionOrderTests.WorkingWorld(height: 3);
            var site = new CellCoord(TrapX, 0);
            Assert.That(world.Construction.Workforce.TryAdd(Second, new CellCoord(9, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Second), Is.True);
            Priority(First, 1);
            Priority(Second, 0);
            Assert.That(world.Construction.TryAddSupply(Store, new CellCoord(10, 0), 64, out var reason), Is.True, reason);
            SupplyBuild(BenchBlueprint);
            Assert.That(world.Facilities.IsConstructionUnlocked(BenchBlueprint), Is.True);
            Assert.That(world.Construction.TryStart(Bench, BenchBlueprint, new CellCoord(BenchX, 0), 0, out reason), Is.True, reason);
            Until(() => world.Facilities.Contains(Bench), "The researchers could not build their research table.");
            Assert.That(ProductionOrderTests.Facility(world, Bench).Definition.Id, Is.EqualTo(BenchBlueprint));
            SupplyBuild(TrapBlueprint);

            ProductionOrderTests.Deposit(world, Bench, "wood", 1);
            ProductionOrderTests.Deposit(world, Bench, "drinking-water", 1);
            Assert.That(world.Research.TryQueue(Defense, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(world.Facilities.IsConstructionUnlocked(TrapBlueprint), Is.False);
            Assert.That(world.Construction.TryStart(Trap, TrapBlueprint, site, 0, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(world.Construction.SiteSnapshots.Any(s => s.Id == Trap), Is.False);
            Assert.That(world.Facilities.IsRecipeUnlocked(BenchBlueprint, Recipe), Is.False);
            Assert.That(world.Facilities.TryQueueProduction(Bench, Recipe, 1), Is.False);
            Assert.That(world.Facilities.TryQueueProduction(Bench, 1), Is.False);
            Assert.That(world.Facilities.ReadProductionQueue(Bench), Is.Empty);
            yield return (world, "locked", Medicine);

            Queue(Medicine);
            Assert.That(world.Research.TryQueue(Medicine, out _), Is.False);
            Until(() => Read(Medicine).Work >= 2, "First researcher did not start at the research table.");
            CheckResearcher(Medicine, First);
            yield return (world, "first", Medicine);

            Assert.That(Inventory("wood"), Is.EqualTo(1));
            Assert.That(Inventory("drinking-water"), Is.EqualTo(1));
            Assert.That(Inventory(Product), Is.Zero);
            Assert.That(ProductionOrderTests.Facility(world, Bench).Progress, Is.Zero,
                "A locked recipe must not start automatically when ingredients are present.");
            double saved = Read(Medicine).Work;
            var corrupt = ResidentNeedTests.Save(world);
            var claim = corrupt.research.progress.Single(p => p.project == Medicine);
            Assert.That(claim.worker, Is.EqualTo(First));
            claim.worker = Second;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(corrupt, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(Read(Medicine).Work, Is.EqualTo(saved));
            CheckResearcher(Medicine, First);
            world = ProductionOrderTests.Reload(world);
            Assert.That(Read(Medicine).Work, Is.EqualTo(saved).Within(1e-6));
            Assert.That(Read(Medicine).IsQueued, Is.True);
            yield return (world, "reloaded", Medicine);

            if (removeInUi == null) Assert.That(world.Research.TryRemove(Medicine), Is.True);
            else removeInUi();
            Assert.That(Read(Medicine).IsQueued, Is.False);
            Assert.That(Read(Medicine).Work, Is.EqualTo(saved).Within(1e-6));
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(Read(Medicine).Work, Is.EqualTo(saved).Within(1e-6));
            yield return (world, "paused", Medicine);

            Queue(Medicine);
            Until(() => Read(Medicine).Work >= saved + 1, "The original researcher did not resume the partial project.");
            CheckResearcher(Medicine, First);
            yield return (world, "resumed", Medicine);

            double handoff = Read(Medicine).Work;
            Priority(First, 0);
            Priority(Second, 1);
            Until(() => Read(Medicine).ResearcherId == Second && Read(Medicine).Work >= handoff + 1,
                "The new researcher did not take over the same queued project.");
            CheckResearcher(Medicine, Second);
            yield return (world, "handoff", Medicine);
            Until(() => Read(Medicine).IsCompleted, "Field medicine did not finish.");
            CheckCompletion(Medicine, Second);
            Assert.That(world.Facilities.IsRecipeUnlocked(BenchBlueprint, Recipe), Is.True);
            Assert.That(world.Facilities.IsConstructionUnlocked(TrapBlueprint), Is.False);
            yield return (world, "medicine", Medicine);

            Assert.That(world.Facilities.TryQueueProduction(Bench, Recipe, 1), Is.True);
            Until(() => ProductionOrderTests.Facility(world, Bench).Progress > 0, "The unlocked recipe did not consume its ingredients.");
            yield return (world, "crafting", Medicine);
            Until(() => Inventory(Product) == 1, "The dressing did not reach the bench inventory.");
            Assert.That(Inventory("wood"), Is.Zero);
            Assert.That(Inventory("drinking-water"), Is.Zero);
            Assert.That(world.Facilities.ReadProductionQueue(Bench), Is.Empty);
            yield return (world, "crafted", Medicine);

            Queue(Defense);
            Until(() => Read(Defense).Work >= 3, "The prerequisite was completed but defense research did not progress.");
            CheckResearcher(Defense, Second);
            yield return (world, "defense", Defense);
            Until(() => Read(Defense).IsCompleted, "Defense engineering did not finish.");
            CheckCompletion(Defense, Second);
            Assert.That(world.Facilities.IsConstructionUnlocked(TrapBlueprint), Is.True);
            yield return (world, "unlocked", Defense);

            Assert.That(world.Construction.TryStart(Trap, TrapBlueprint, site, 0, out reason), Is.True, reason);
            Until(() => world.Construction.SiteSnapshots.Any(s => s.Id == Trap && s.WorkDone > 0),
                "Workers did not deliver the materials and start building the trap.");
            yield return (world, "building", Defense);
            Until(() => world.Facilities.TryGetSnapshot(Trap, out _), "The trap was never installed.");
            Assert.That(ProductionOrderTests.Facility(world, Trap).Cell, Is.EqualTo(site));
            yield return (world, "built", Defense);

            world = ProductionOrderTests.Reload(world);
            for (int i = 0; i < 25; i++) world.Tick(.1, Ambient);
            Assert.That(world.Research.TryQueue(Medicine, out _), Is.False);
            Assert.That(world.Research.TryQueue(Defense, out _), Is.False);
            CheckCompletion(Medicine, Second);
            CheckCompletion(Defense, Second);
            Assert.That(world.Research.CompletionLog.Count, Is.EqualTo(2));
            Assert.That(world.Facilities.IsConstructionUnlocked(TrapBlueprint), Is.True);
            Assert.That(world.Facilities.IsRecipeUnlocked(BenchBlueprint, Recipe), Is.True);
            Assert.That(world.Facilities.TryGetSnapshot(Trap, out _), Is.True);
            Assert.That(Inventory(Product), Is.EqualTo(1));
            yield return (world, "restored", Defense);

            int Inventory(string item) => ProductionOrderTests.Facility(world, Bench).Inventory.Count(item);
            ResearchView Read(string id)
            {
                Assert.That(world.Research.TryRead(id, out var result), Is.True, id);
                return result;
            }
            void Queue(string id)
            {
                if (queueInUi == null) Assert.That(world.Research.TryQueue(id, out var error), Is.True, error);
                else queueInUi(id);
                Assert.That(Read(id).IsQueued, Is.True, id);
            }
            void Until(Func<bool> ready, string message)
            {
                for (int i = 0; i < 1200 && !ready(); i++) world.Tick(.1, Ambient);
                Assert.That(ready(), Is.True, message);
            }
            void SupplyBuild(string definitionId)
            {
                var build = world.Facilities.Definitions.Single(d => d.Id == definitionId).Construction;
                foreach (string item in build.Items)
                    Assert.That(world.Construction.TryDepositSupply(Store, item, build.Quantity(item)), Is.True, item);
            }
            void Priority(string id, int value) =>
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Research, value), Is.True);
            void CheckResearcher(string id, string actor)
            {
                var row = Read(id);
                Assert.That(row.StationId, Is.EqualTo(Bench));
                Assert.That(row.ResearcherId, Is.EqualTo(actor));
                Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var worker), Is.True);
                Assert.That(world.Facilities.TryGetSnapshot(Bench, out var bench), Is.True);
                Assert.That(world.Construction.Workforce.TryReadTraversalPolicy(actor, out var policy), Is.True);
                var approach = new WorkArea(bench.Cell, bench.Definition.ShapeAt(bench.Rotation))
                    .WithBodyHeightSideApproaches();
                Assert.That(approach.CanInteract(world.Navigation, policy, worker.Cell), Is.True,
                    actor + " must touch the authored research bench footprint at " + worker.Cell);
            }
            void CheckCompletion(string id, string actor)
            {
                Assert.That(Read(id).IsCompleted, Is.True);
                var events = world.Research.CompletionLog.Where(entry => entry.ProjectId == id).ToArray();
                Assert.That(events.Length, Is.EqualTo(1), id);
                Assert.That(events[0].ResearcherId, Is.EqualTo(actor));
                Assert.That(events[0].StationId, Is.EqualTo(Bench));
                var label = world.Research.Projects.Single(definition => definition.Id == id).Label;
                Assert.That(world.Residents.GetRecentActivity(actor).Where(e => e.Description.Contains("연구 완료") &&
                    e.Description.Contains(label)).Sum(e => e.Count), Is.EqualTo(1), label);
            }
        }
    }
}
