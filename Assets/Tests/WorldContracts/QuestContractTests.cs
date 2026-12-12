using System;
using System.Collections.Generic;
using DungeonStory.World.Quests;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class QuestContractTests
    {
        [Test]
        public void SeparateBindings_KeepEventProgressIndependent_AndRestoreDoesNotRecount()
        {
            var events = new EventObjective();
            var definition = Definition(events, QuestObjectiveMode.AccumulatedEvent, 6, null, true);
            using (var simulation = QuestSimulation.Create())
            {
                Assert.That(simulation.TryOffer(definition, new QuestBinding("first", "one"), out _), Is.True);
                Assert.That(simulation.TryOffer(definition, new QuestBinding("second", "two"), out _), Is.True);
                Assert.That(simulation.Commands.TryAccept("first", out _), Is.True);
                Assert.That(simulation.Commands.TryAccept("second", out _), Is.True);
                events.Emit("first", 3); simulation.RequestEvaluation("first"); simulation.Advance(1);
                Assert.That(Read(simulation, "first").Objectives[0].Progress, Is.EqualTo(3));
                Assert.That(Read(simulation, "second").Objectives[0].Progress, Is.Zero);
                var checkpoint = simulation.Capture();
                using (var restored = QuestSimulation.Create())
                {
                    Assert.That(restored.TryRestore(checkpoint, key => definition, out _), Is.True);
                    restored.Advance(1);
                    Assert.That(Read(restored, "first").Objectives[0].Progress, Is.EqualTo(3));
                    events.Emit("first", 3); restored.RequestEvaluation("first"); restored.Advance(2);
                    Assert.That(Read(restored, "first").Status, Is.EqualTo(QuestStatus.Claimable));
                    Assert.That(restored.Commands.TryClaimRewards("first", out _), Is.True);
                    Assert.That(restored.Commands.TryClaimRewards("first", out _), Is.False);
                }
            }
        }

        [Test]
        public void Claim_RechecksCurrentState_AndRetriesOnlyPendingRewardAfterRestore()
        {
            var state = new StateObjective { Quantity = 2 };
            int firstPaid = 0, secondPaid = 0;
            bool capacity = false;
            var rewards = new[]
            {
                new QuestRewardDefinition("first", "First", new Reward(() => { firstPaid++; return true; })),
                new QuestRewardDefinition("second", "Second", new Reward(() => { if (!capacity) return false; secondPaid++; return true; }))
            };
            var definition = Definition(state, QuestObjectiveMode.CurrentState, 2, rewards);
            using (var simulation = QuestSimulation.Create())
            {
                simulation.TryOffer(definition, new QuestBinding("quest"), out _); simulation.Commands.TryAccept("quest", out _);
                state.Quantity = 1;
                Assert.That(simulation.Commands.TryClaimRewards("quest", out _), Is.False);
                Assert.That(firstPaid, Is.Zero);
                state.Quantity = 2; simulation.RequestEvaluation("quest"); simulation.Advance(1);
                Assert.That(simulation.Commands.TryClaimRewards("quest", out _), Is.False);
                Assert.That(firstPaid, Is.EqualTo(1));
                Assert.That(Read(simulation, "quest").Rewards[0].Status, Is.EqualTo(QuestRewardStatus.Paid));
                using (var restored = QuestSimulation.Create())
                {
                    Assert.That(restored.TryRestore(simulation.Capture(), key => definition, out _), Is.True);
                    state.Quantity = 0; capacity = true;
                    Assert.That(restored.Commands.TryClaimRewards("quest", out _), Is.True);
                    Assert.That(firstPaid, Is.EqualTo(1)); Assert.That(secondPaid, Is.EqualTo(1));
                }
            }
        }

        [Test]
        public void Reward_ReentrancyAndCaptureAreRejected_AndAmbiguousFailureCannotRetry()
        {
            var state = new StateObjective { Quantity = 1 };
            QuestSimulation simulation = null;
            int calls = 0;
            var reward = new Reward(() =>
            {
                calls++;
                Assert.That(simulation.Commands.TryClaimRewards("quest", out _), Is.False);
                Assert.Throws<InvalidOperationException>(() => simulation.Capture());
                throw new InvalidOperationException("Owner result is unknown.");
            });
            var definition = Definition(state, QuestObjectiveMode.CurrentState, 1, new[] { new QuestRewardDefinition("award", "Award", reward) });
            using (simulation = QuestSimulation.Create())
            {
                simulation.TryOffer(definition, new QuestBinding("quest"), out _); simulation.Commands.TryAccept("quest", out _);
                Assert.That(simulation.Commands.TryClaimRewards("quest", out _), Is.False);
                Assert.That(Read(simulation, "quest").Rewards[0].Status, Is.EqualTo(QuestRewardStatus.Ambiguous));
                using (var restored = QuestSimulation.Create())
                {
                    Assert.That(restored.TryRestore(simulation.Capture(), key => definition, out _), Is.True);
                    Assert.That(restored.Commands.TryClaimRewards("quest", out _), Is.False);
                    Assert.That(calls, Is.EqualTo(1));
                }
            }
        }

        [Test]
        public void InvalidRestore_IsAtomic_AndDeadlineFailsWithoutNewEvents()
        {
            var events = new EventObjective();
            var definition = Definition(events, QuestObjectiveMode.AccumulatedEvent, 2, null, false, 5);
            using (var simulation = QuestSimulation.Create())
            {
                simulation.TryOffer(definition, new QuestBinding("quest"), out _); simulation.Commands.TryAccept("quest", out _);
                events.Emit("quest", 1); simulation.RequestEvaluation("quest"); simulation.Advance(1);
                var invalid = simulation.Capture(); invalid.Instances[0].Objectives[0].Progress = -1;
                Assert.That(simulation.TryRestore(invalid, key => definition, out _), Is.False);
                Assert.That(Read(simulation, "quest").Objectives[0].Progress, Is.EqualTo(1));
                simulation.Advance(5);
                Assert.That(Read(simulation, "quest").Status, Is.EqualTo(QuestStatus.Failed));
                Assert.That(simulation.Commands.TryClaimRewards("quest", out _), Is.False);
            }
        }

        [Test]
        public void AnyStage_ActivatesNextSubscription_AndTargetRebindResetsOnlyCurrentStage()
        {
            var first = new StateObjective { Quantity = 1 };
            var second = new EventObjective();
            var definition = new QuestDefinition("staged", "Staged", new[]
            {
                new QuestStageDefinition("prepare", QuestStagePolicy.Any, new[]
                {
                    new QuestObjectiveDefinition("ready", "Ready", QuestObjectiveMode.CurrentState, 1, first),
                    new QuestObjectiveDefinition("alternative", "Alternative", QuestObjectiveMode.CurrentState, 9, first)
                }),
                new QuestStageDefinition("deliver", QuestStagePolicy.All, new[] { new QuestObjectiveDefinition("delivered", "Delivered", QuestObjectiveMode.AccumulatedEvent, 2, second) })
            });
            using (var simulation = QuestSimulation.Create())
            {
                simulation.TryOffer(definition, new QuestBinding("quest", "issuer", "old"), out _);
                Assert.That(second.BindCount, Is.Zero);
                simulation.Commands.TryAccept("quest", out _);
                Assert.That(second.BindCount, Is.EqualTo(1));
                second.Emit("quest", 1); simulation.RequestEvaluation("quest"); simulation.Advance(1);
                Assert.That(simulation.Commands.TryRebindTarget("quest", "new", out _), Is.True);
                Assert.That(Read(simulation, "quest").StageKey, Is.EqualTo("deliver"));
                Assert.That(Read(simulation, "quest").Objectives[0].Progress, Is.Zero);
                Assert.That(Read(simulation, "quest").TargetKey, Is.EqualTo("new"));
            }
        }

        [Test]
        public void Revision_ChangesOnlyWhenViewsChange_AndAllEvaluationDoesNotCreateSnapshots()
        {
            var state = new StateObjective { Quantity = 1 };
            var definition = Definition(state, QuestObjectiveMode.CurrentState, 2);
            using (var simulation = QuestSimulation.Create())
            {
                Assert.That(simulation.Query.Revision, Is.Zero);
                simulation.TryOffer(definition, new QuestBinding("quest"), out _);
                simulation.Commands.TryAccept("quest", out _);
                int revision = simulation.Query.Revision;
                simulation.Advance(1); simulation.RequestAllEvaluations(); simulation.Advance(2);
                Assert.That(simulation.Query.Revision, Is.EqualTo(revision));
                state.Quantity = 2; simulation.RequestAllEvaluations(); simulation.Advance(3);
                Assert.That(simulation.Query.Revision, Is.GreaterThan(revision));
                revision = simulation.Query.Revision;
                simulation.RequestAllEvaluations(); simulation.Advance(4);
                Assert.That(simulation.Query.Revision, Is.EqualTo(revision));
                Assert.That(simulation.TryRestore(simulation.Capture(), key => definition, out _), Is.True);
                Assert.That(simulation.Query.Revision, Is.EqualTo(revision));
            }
        }

        [Test]
        public void TransitionObservers_RunAfterCommit_ContinueAfterErrors_AndDoNotReplayOnRestore()
        {
            var state = new StateObjective { Quantity = 1 };
            var definition = Definition(state, QuestObjectiveMode.CurrentState, 1,
                new[] { new QuestRewardDefinition("reward", "Reward", new Reward(() => true)) });
            using (var simulation = QuestSimulation.Create())
            {
                var transitions = new List<QuestTransitionKind>();
                simulation.Transitioned += _ => throw new InvalidOperationException("Journal unavailable.");
                simulation.Transitioned += transition =>
                {
                    transitions.Add(transition.Kind);
                    Assert.That(simulation.Commands.TryClaimRewards("quest", out _), Is.False);
                    if (transition.Kind == QuestTransitionKind.Accepted)
                        Assert.That(Read(simulation, "quest").Status, Is.EqualTo(QuestStatus.Claimable));
                };
                Assert.That(simulation.Query, Is.Not.InstanceOf<IQuestCommands>());
                simulation.TryOffer(definition, new QuestBinding("quest", "issuer"), out _);
                simulation.Commands.TryAccept("quest", out _);
                Assert.That(simulation.Commands.TryClaimRewards("quest", out _), Is.True);
                Assert.That(transitions, Is.EqualTo(new[] { QuestTransitionKind.Accepted, QuestTransitionKind.RewardPaid, QuestTransitionKind.Completed }));
                Assert.That(simulation.LastObserverError, Does.Contain("Journal unavailable"));
                Assert.That(simulation.TryRestore(simulation.Capture(), key => definition, out _), Is.True);
                Assert.That(transitions.Count, Is.EqualTo(3));
            }
        }

        private static QuestDefinition Definition(IQuestObjectiveDefinition objective, QuestObjectiveMode mode, double required,
            IEnumerable<QuestRewardDefinition> rewards = null, bool repeatable = false, double duration = 0)
            => new QuestDefinition("definition", "Quest", new[] { new QuestStageDefinition("stage", QuestStagePolicy.All,
                new[] { new QuestObjectiveDefinition("objective", "Objective", mode, required, objective) }) }, rewards, repeatable, duration);
        private static QuestView Read(QuestSimulation simulation, string key)
        { Assert.That(simulation.Query.TryRead(key, out var view), Is.True); return view; }
        private sealed class StateObjective : IQuestObjectiveDefinition
        {
            internal double Quantity;
            public IQuestObjectiveRuntime Bind(QuestBinding binding) => new ObjectiveRuntime(() => Quantity);
        }
        private sealed class EventObjective : IQuestObjectiveDefinition
        {
            private readonly Dictionary<string, ObjectiveRuntime> targets = new Dictionary<string, ObjectiveRuntime>();
            internal int BindCount;
            internal void Emit(string key, double amount) { targets[key].Pending += amount; }
            public IQuestObjectiveRuntime Bind(QuestBinding binding)
            {
                BindCount++;
                var runtime = new ObjectiveRuntime(null); targets[binding.InstanceKey] = runtime; return runtime;
            }
        }
        private sealed class ObjectiveRuntime : IQuestObjectiveRuntime
        {
            private readonly Func<double> read;
            internal double Pending;
            internal ObjectiveRuntime(Func<double> read) { this.read = read; }
            public double Read(double worldTime) { if (read != null) return read(); double value = Pending; Pending = 0; return value; }
            public void Dispose() { }
        }
        private sealed class Reward : IQuestRewardDefinition
        {
            private readonly Func<bool> grant;
            internal Reward(Func<bool> grant) { this.grant = grant; }
            public IQuestRewardRuntime Bind(QuestBinding binding) => new RewardRuntime(grant);
        }
        private sealed class RewardRuntime : IQuestRewardRuntime
        {
            private readonly Func<bool> grant;
            internal RewardRuntime(Func<bool> grant) { this.grant = grant; }
            public bool TryGrant(out string reason) { reason = "Capacity unavailable."; return grant(); }
            public void Dispose() { }
        }
    }
}
