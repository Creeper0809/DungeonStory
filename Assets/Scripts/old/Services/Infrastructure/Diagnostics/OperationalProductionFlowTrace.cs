#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using VContainer;

// Opt-in QA observation only. No delivery/assignment commands, availability
// checks that request supplies, reservation getters that expire owners, or FPS verdict.
internal sealed class OperationalProductionFlowTrace : IDisposable
{
    private readonly IGameClock clock;
    private readonly IProductionBillQuery bills;
    private readonly IWorldItemStackRuntime items;
    private readonly BuildableObject[] facilities;
    private readonly HashSet<string> targetIds;
    private readonly CharacterActor[] actors;
    private readonly List<object> records = new();
    private readonly List<IDisposable> subscriptions = new();
    private readonly Action<CharacterActor, BuildableObject, WorkTargetCandidate, WorkTargetCandidate> previousCandidate;
    private readonly Dictionary<(string Actor, string Target), (bool Valid, string Reason)> lastCandidate = new();

    internal OperationalProductionFlowTrace(IObjectResolver services,
        IEnumerable<BuildableObject> facilities, CharacterActor[] actors)
    {
        clock = services.Resolve<IGameClock>();
        bills = services.Resolve<IProductionBillQuery>();
        items = services.Resolve<IWorldItemStackRuntime>();
        this.facilities = facilities.ToArray();
        this.actors = actors;
        targetIds = this.facilities.Select(f => f.RequirePersistentInstanceId().Value).ToHashSet(StringComparer.Ordinal);
        var events = services.Resolve<IGameEventBus>();
        subscriptions.Add(events.Subscribe<WorkControlChangedEvent>(e => {
            if (targetIds.Contains(e.TargetId)) Add("work-control", new {
                actor = e.Character.Value, target = e.TargetId, work = e.WorkTypeId.Value,
                transition = e.Transition.ToString(), e.Detail });
        }));
        subscriptions.Add(events.Subscribe<WorkExecutionChangedEvent>(e => {
            if (targetIds.Contains(e.TargetId)) Add("work-execution", new {
                actor = e.Character.Value, target = e.TargetId, work = e.WorkTypeId.Value,
                transition = e.Transition.ToString(), e.Detail, e.Progress, e.Quantity });
        }));
        previousCandidate = WorkTargetSelector.CandidateObservedForDiagnostics;
        WorkTargetSelector.CandidateObservedForDiagnostics = ObserveCandidate;
        Add("scope", "Normal live candidate/control/execution events, passive bill projections, exact local material buffers and existing actor assignments. Queries issue no supply/assignment command; no worker-reservation getter is used. Initial supply, needs and scheduler remain unchanged. No FPS verdict.");
    }

    private void ObserveCandidate(CharacterActor actor, BuildableObject target,
        WorkTargetCandidate best, WorkTargetCandidate rejected)
    {
        previousCandidate?.Invoke(actor, target, best, rejected);
        if (actor == null || target == null || !targetIds.Contains(target.PersistentInstanceId.Value)) return;
        var key = (actor.Identity.PersistentId, target.PersistentInstanceId.Value);
        var state = (best.IsValid, best.IsValid ? string.Empty : rejected.FailureReason);
        if (lastCandidate.TryGetValue(key, out var before) && before == state) return;
        lastCandidate[key] = state;
        Add("candidate-transition", new { actor = key.Item1, target = key.Item2,
            valid = best.IsValid, reason = state.Item2, failure = rejected.FailureKind.ToString(),
            work = best.IsValid ? best.WorkTypeId.Value : rejected.WorkTypeId.Value });
    }

    internal void Sample(int scale)
    {
        foreach (var facility in facilities)
        {
            // GetBills projects current state and physical readiness; it does not
            // request delivery or take/release a production worker reservation.
            var current = bills.GetBills(facility);
            var local = items.GetStacksAt(facility.centerPos, includeStored: true);
            var owners = actors.Where(a => a != null && a.TryGetAbility(out AbilityWork work)
                    && work.assignedShop == facility)
                .Select(a => {
                    var work = a.GetComponent<AbilityWork>();
                    return new { actor = a.Identity.PersistentId, position = a.GetNowXY(), work.isWorking,
                        work = work.AssignedWorkTypeId.Value, action = a.Brain?.bestAction?.actionset?.GetType().Name,
                        phase = a.Brain?.CurrentRuntimePhase.ToString(),
                        blockedNeed = work.RoutineNeedBlockingCondition?.ToString(),
                        pending = a.Brain?.CandidatePendingDetailForDiagnostics };
                }).ToArray();
            Add("facility-snapshot", new { scale, target = facility.RequirePersistentInstanceId().Value,
                definition = facility.BuildingData.id, facility.centerPos, owners,
                orders = current.Select(b => new {
                    bill = b.BillId.Value, b.RecipeId, status = b.Status.ToString(),
                    b.CompletedWork, b.RequiredWork, b.RemainingCycles, b.MaterialsConsumed,
                    b.ReservedWorkerId, failure = b.BlockedFailure.Code.ToString(), b.MaterialDestinationId,
                    inputs = b.Inputs.Select(i => new { i.ItemId, i.Amount }).ToArray(),
                    local = local.Where(s => s.DestinationId == b.MaterialDestinationId)
                        .Select(s => new { s.ItemId, state = s.State.ToString(), s.Quantity,
                            s.AvailableQuantity, s.ReservedQuantity, s.ReservedByPersistentId, s.Position }).ToArray()
                }).ToArray() });
        }
    }

    private void Add(string kind, object value) => records.Add(new { kind, frame = clock.FrameCount, gameTime = clock.Time, value });
    internal object[] Drain() { object[] result = records.ToArray(); records.Clear(); return result; }
    public void Dispose()
    {
        WorkTargetSelector.CandidateObservedForDiagnostics = previousCandidate;
        foreach (var subscription in subscriptions) subscription.Dispose();
    }
}
#endif
