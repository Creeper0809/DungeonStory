#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using DungeonStory.Foundation;
using UnityEngine;

public static class MemoryErasureIdleRecoveryVerifier
{
    private static readonly FieldInfo State = typeof(CharacterProgression).GetField(
        "acquiredTraitState", BindingFlags.Instance | BindingFlags.NonPublic);

    public static string Verify()
    {
        var root = new GameObject("N16 owner-query fixture");
        CharacterProgression owner = root.AddComponent<CharacterProgression>();
        try
        {
            var cases = new CharacterAcquiredTraitAggregateState[]
            {
                null,
                new() { instances = null, processedMilestones = null, pendingRequests = null },
                new(),
                new() { instances = new() { null, null } },
                new() { instances = new() { new() { instanceId = null } } },
                new() { instances = new() { new() { instanceId = "", erased = true } } },
                new() { instances = new() { null, new() { instanceId = "  " }, null } },
                new() { instances = new() { new() { instanceId = "same" }, new() { instanceId = "same", erased = true } } },
                LargePendingState()
            };
            foreach (CharacterAcquiredTraitAggregateState input in cases)
            {
                State.SetValue(owner, CopyFixture(input));
                bool expected = owner.CaptureAcquiredTraitState().instances.Any(value => value != null);
                string expectedState = JsonUtility.ToJson(State.GetValue(owner));
                State.SetValue(owner, CopyFixture(input));
                bool actual = owner.HasAcquiredTraitInstancesForRecovery();
                Require(actual == expected && expectedState == JsonUtility.ToJson(State.GetValue(owner)),
                    "N16 query changed existence or owner initialization.");
            }
            foreach (string fieldName in new[] { "traitReactionRollbackPending", "memoryErasureRollbackPending" })
            {
                var field = typeof(CharacterProgression).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
                field.SetValue(owner, true);
                try { VerifyBlocked(owner); }
                finally { field.SetValue(owner, false); }
            }
            var inference = new CharacterTraitInferenceTransaction(owner);
            typeof(CharacterProgression).GetField("traitInference", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(owner, inference);
            typeof(CharacterTraitInferenceTransaction).GetField("traitInferenceRollbackPending", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(inference, true);
            VerifyBlocked(owner);
            typeof(CharacterProgression).GetField("traitInference", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(owner, null);

            var output = new StringBuilder("N16_IDLE_QUERY=PASS\ncases=9; rollback_gates=3; owner initialization/nonnull/erased/duplicate/raw IDs preserved\n");
            output.AppendLine("measurement=8 alternating samples; 100 queries per method; 0 instances/50 pending requests/20 fact IDs each; elapsed only");
            State.SetValue(owner, LargePendingState());
            int Run(bool scalar)
            {
                int count = 0;
                for (int i = 0; i < 100; ++i)
                    if (scalar ? owner.HasAcquiredTraitInstancesForRecovery()
                        : owner.CaptureAcquiredTraitState().instances.Any(value => value != null)) count++;
                return count;
            }
            Run(false); Run(true);
            for (int sample = 0; sample < 8; ++sample)
            {
                var times = new double[2];
                for (int order = 0; order < 2; ++order)
                {
                    int mode = (sample + order) % 2;
                    var watch = Stopwatch.StartNew();
                    Require(Run(mode == 1) == 0, "N16 benchmark result changed.");
                    watch.Stop(); times[mode] = watch.Elapsed.TotalMilliseconds;
                }
                output.AppendLine($"sample={sample};full_ms={times[0]:R};query_ms={times[1]:R}");
            }
            return output.ToString();
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    public static string VerifyRuntime(CharacterActor actor, IWorldItemStackRuntime items,
        IMemoryErasureSealTransactionService transaction, IItemQuantityReservationService reservations,
        IGameClock clock, MemoryErasurePublicationRuntime publications, IGameCalendar calendar)
    {
        Require(actor?.Progression != null && !publications.IsBusy && !publications.IsRestoring,
            "N16 actual actor and idle publication runtime required.");
        Require(actor.CarryInventory == null || !actor.CarryInventory.Items.Any(value => value != null
            && value.quantity > 0 && value.itemId == MemoryErasureSealItemRules.ItemId),
            "N16 runtime fixture requires no existing seal cargo.");
        object saved = State.GetValue(actor.Progression);
        ICharacterAiWorldRegistry registry = DispatchProxy.Create<ICharacterAiWorldRegistry, RegistryProxy>();
        ((RegistryProxy)registry).Actors = new[] { actor };
        using var command = new MemoryErasureSealCommandService(items, transaction, reservations, registry,
            new GameEventBus(), clock, publications, calendar);
        int orders = 0, completions = 0;
        command.OrderChanged += _ => orders++;
        command.UseCompleted += _ => completions++;
        try
        {
            foreach (CharacterAcquiredTraitAggregateState state in new CharacterAcquiredTraitAggregateState[]
            {
                new CharacterAcquiredTraitAggregateState(),
                new() { instances = new() { null, null } },
                LargePendingState(),
                new() { instances = new() { new() { instanceId = "qa:n16:idle-runtime", erased = true } } }
            })
            {
                State.SetValue(actor.Progression, state);
                string before = JsonUtility.ToJson(state);
                command.Start(); command.Tick(); command.Tick();
                Require(before == JsonUtility.ToJson(State.GetValue(actor.Progression)) && orders == 0 && completions == 0,
                    "N16 idle/nonnull slow path changed state or emitted an order.");
            }
            command.Dispose(); command.Start(); command.Tick();
            Require(orders == 0 && completions == 0, "N16 disposed service emitted a result.");
            return "N16_RUNTIME=PASS; actual actor/dependencies; empty/null rows/large pending/erased nonempty; Start/Tick/repeated Tick/disposed; no state change/order/completion; reserved/cargo recovery stays on original full path";
        }
        finally
        {
            try { command.Dispose(); }
            finally { State.SetValue(actor.Progression, saved); }
        }
    }

    private static CharacterAcquiredTraitAggregateState CopyFixture(CharacterAcquiredTraitAggregateState input)
    {
        var copy = input?.Clone();
        if (copy == null) return null;
        if (input.instances == null) copy.instances = null;
        if (input.processedMilestones == null) copy.processedMilestones = null;
        if (input.pendingRequests == null) copy.pendingRequests = null;
        return copy;
    }

    private static CharacterAcquiredTraitAggregateState LargePendingState() => new()
    {
        pendingRequests = Enumerable.Range(0, 50).Select(i => new CharacterAcquiredTraitPendingRequestState
        {
            requestId = "qa:n16:" + i,
            evidenceFactIds = Enumerable.Range(0, 20).Select(j => "fact:" + i + ":" + j).ToList(),
            moduleSelectionLocalFacts = new() { new() }
        }).ToList()
    };

    private static void VerifyBlocked(CharacterProgression owner)
    {
        string Failure(Action action)
        {
            try { action(); }
            catch (InvalidOperationException exception) { return exception.Message; }
            throw new InvalidOperationException("N16 expected rollback guard did not throw.");
        }
        string before = JsonUtility.ToJson(State.GetValue(owner));
        Require(Failure(() => owner.CaptureAcquiredTraitState())
            == Failure(() => owner.HasAcquiredTraitInstancesForRecovery())
            && before == JsonUtility.ToJson(State.GetValue(owner)), "N16 rollback guard/state differed.");
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }

    public class RegistryProxy : DispatchProxy
    {
        public IReadOnlyList<CharacterActor> Actors;
        protected override object Invoke(MethodInfo method, object[] args) => method.Name == "get_AllCharacters"
            ? Actors : throw new InvalidOperationException("Unexpected N16 registry operation: " + method.Name);
    }
}
#endif
