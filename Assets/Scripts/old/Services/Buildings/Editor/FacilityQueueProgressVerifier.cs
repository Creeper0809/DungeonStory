#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VContainer;

public static class FacilityQueueProgressVerifier
{
    internal static JObject VerifyActual(IObjectResolver services)
    {
        Facility facility = services.Resolve<IBuildingWorldQuery>().Buildings.OfType<Facility>()
            .First(value => value.BuildingData.id == 1057);
        Require(facility.CurrentUserCount == 0 && facility.ActiveVisitReservationCount == 0
            && facility.EffectiveCapacity == 1, "Queue fixture requires an unused actual one-place toilet.");
        IBuildingVisitorPort occupant = QueueVisitor.Create("occupant", out _);
        IBuildingVisitorPort first = QueueVisitor.Create("first", out _);
        IBuildingVisitorPort second = QueueVisitor.Create("second", out _);
        IBuildingVisitorPort visitor = QueueVisitor.Create("subject", out QueueVisitor probe);
        IEnumerator wait = null, nextWait = null;
        try
        {
            Require(facility.TryBeginUse(occupant, out string reason), reason);
            Require(facility.TryReserveVisit(first, out reason), reason);
            Require(facility.TryReserveVisit(second, out reason), reason);
            Require(facility.TryReserveVisit(visitor, out reason), reason);
            wait = facility.WaitForVisitAdmission(visitor, new object(), "QA queue", 60f);
            Require(wait.MoveNext() && probe.Activities.Count == 1, "Initial queue entry was not recorded once.");
            Require(wait.MoveNext() && probe.Activities.Count == 1, "Unchanged queue position repeated an activity.");
            facility.ReleaseVisitReservation(first);
            Require(wait.MoveNext() && probe.Activities.Count == 2, "Second queue position was not reported.");
            facility.ReleaseVisitReservation(second);
            Require(wait.MoveNext() && probe.Activities.Count == 3, "First queue position was not reported.");
            string[] outcomes = probe.Activities.Select(value => value.OutcomeId).ToArray();
            Require(outcomes.SequenceEqual(new[] { BuildingActivityOutcomes.Blocked,
                BuildingActivityOutcomes.Progress, BuildingActivityOutcomes.Progress }), "One continuous wait repeated its complaint.");
            Require(probe.Activities.Select(value => value.Value).SequenceEqual(new[] { 3f, 2f, 1f })
                && probe.Phases.SequenceEqual(new[] { "3번째", "2번째", "1번째" }) && probe.Heartbeats > 0,
                "Queue UI order or reservation heartbeat changed.");
            float[] sentiments = probe.Activities.Select(value => CharacterActivityEvent.Facility(
                value.KindId, value.OutcomeId, value.FactText, facility, value.ActionId,
                value.ReasonCode, value.Value).Sentiment).ToArray();
            Require(sentiments.SequenceEqual(new[] { -0.7f, 0f, 0f }), "Queue progress still carries negative social sentiment.");
            Require(probe.Activities.All(value => value.ActionId == "facility:queue" && value.ReasonCode == "capacity-queue"),
                "Queue activity identity or reason changed.");
            facility.EndUse(occupant);
            Require(!wait.MoveNext() && probe.Activities.Count == 3 && facility.CanVisit(visitor, out _),
                "Admission did not finish without a new complaint.");
            facility.ReleaseVisitReservation(visitor);

            Require(facility.TryBeginUse(occupant, out reason), reason);
            Require(facility.TryReserveVisit(visitor, out reason), reason);
            nextWait = facility.WaitForVisitAdmission(visitor, new object(), "QA queue", 60f);
            Require(nextWait.MoveNext() && probe.Activities.Count == 4
                && probe.Activities[3].OutcomeId == BuildingActivityOutcomes.Blocked,
                "A new wait lost its initial blocked event.");
            probe.CurrentAction = false;
            Require(!nextWait.MoveNext() && probe.Activities.Count == 4, "Replaced action kept its queue loop running.");
            return JObject.FromObject(new {
                passed = true, actualFacility = facility.BuildingData.id,
                positions = new[] { 3, 2, 1 }, outcomes, sentiments,
                repeatedPositionSuppressed = true, admissionCompleted = true,
                newWaitComplains = true, replacedActionStopped = true,
                scope = "Actual public queue coroutine and occupancy/reservation API, controlled visitor ports, paused time. Timeout and physical fixture use are unchanged and not exercised by this check. Normal300 operation follows."
            });
        }
        finally
        {
            (wait as IDisposable)?.Dispose(); (nextWait as IDisposable)?.Dispose();
            facility.EndUse(occupant);
            foreach (IBuildingVisitorPort port in new[] { first, second, visitor }) facility.ReleaseVisitReservation(port);
        }
    }

    internal static JObject VerifyApproachAdmission(BuildableObject facility, CharacterActor approaching)
    {
        Require(facility.CurrentUserCount == 0 && facility.ActiveVisitReservationCount == 0,
            "Approach admission requires an unused authored facility.");
        var action = ScriptableObject.CreateInstance<AIRest>();
        var near = QueueVisitor.Create("near", out _);
        var extras = new List<IBuildingVisitorPort>();
        var queued = new List<IBuildingVisitorPort>();
        try
        {
            Require(action.TryReserveDestination(approaching, facility, out var failure), failure.ToString());
            Require(facility.TryReserveVisit(near, out string reason), reason);
            bool nearCanVisit = facility.CanVisit(near, out string nearReason);
            Debug.Log("APPROACH_ADMISSION_BASELINE=" + JObject.FromObject(new {
                capacity = facility.EffectiveCapacity, nearCanVisit, nearReason,
                approachPosition = facility.GetVisitQueuePosition(approaching),
                nearPosition = facility.GetVisitQueuePosition(near) }).ToString(Newtonsoft.Json.Formatting.None));
            Require(nearCanVisit, "APPROACH_HEAD_BLOCKS_ARRIVED: " + nearReason);
            Require(facility.GetVisitQueuePosition(approaching) == 0 && facility.GetVisitQueuePosition(near) == 1,
                "Approaching intention entered the actual service queue.");
            facility.RefreshVisitReservation(approaching);
            Require(facility.GetVisitQueuePosition(approaching) == 0, "Approach heartbeat changed arrival status.");
            Require(facility.TryBeginUse(near, out reason), reason);
            for (int i = 1; i < facility.EffectiveCapacity; i++)
            {
                var extra = QueueVisitor.Create("occupant-" + i, out _); extras.Add(extra);
                Require(facility.TryBeginUse(extra, out reason), reason);
            }
            Require(facility.CurrentUserCount == facility.EffectiveCapacity && !facility.CanVisit(approaching, out _),
                "Approach policy exceeded actual active-user capacity.");
            facility.EndUse(near);
            foreach (var extra in extras) facility.EndUse(extra);
            for (int i = 0; i <= facility.EffectiveCapacity; i++)
            {
                var waiter = QueueVisitor.Create("arrived-" + i, out _); queued.Add(waiter);
                Require(facility.TryReserveVisit(waiter, out reason), reason);
            }
            Require(!facility.CanVisit(queued[^1], out _) && facility.CanVisit(queued[0], out _),
                "Actual arrived FIFO was bypassed.");
            Require(facility.TryReserveVisit(approaching, out reason), reason);
            int arrivedPosition = facility.GetVisitQueuePosition(approaching);
            facility.RefreshVisitReservation(approaching);
            Require(arrivedPosition == queued.Count + 1 && facility.GetVisitQueuePosition(approaching) == arrivedPosition,
                "Arrival did not join behind existing arrived visitors or heartbeat reordered it.");
            Require(action.TryReserveDestination(approaching, facility, out failure)
                && facility.GetVisitQueuePosition(approaching) == arrivedPosition,
                "Approach refresh downgraded an already arrived visitor.");
            facility.ReleaseVisitReservation(queued[0]);
            Require(facility.CanVisit(queued[^1], out _) && !facility.CanVisit(approaching, out _),
                "Queue cancellation or multi-slot admission order changed.");
            foreach (var waiter in queued) facility.ReleaseVisitReservation(waiter);
            Require(facility.CanVisit(approaching, out _), "Arrived approach did not become eligible.");
            action.ReleaseDestinationReservation(approaching, facility);
            Require(facility.ActiveVisitReservationCount == 0 && facility.CurrentUserCount == 0,
                "Cancelled approach left occupancy or reservation state.");
            return JObject.FromObject(new { passed = true, capacity = facility.EffectiveCapacity,
                approachDoesNotBlockArrival = true, arrivedFifo = true, activeCapacity = true,
                arrivalUpgrade = true, heartbeatPreservesPhase = true, cancellation = true,
                scope = "Actual AI pre-movement reservation adapter and authored occupancy. Other visitors use controlled ports; no natural movement/use effects asserted." });
        }
        finally
        {
            facility.EndUse(near); facility.ReleaseVisitReservation(near);
            foreach (var extra in extras) facility.EndUse(extra);
            foreach (var waiter in queued) facility.ReleaseVisitReservation(waiter);
            action.ReleaseDestinationReservation(approaching, facility);
            UnityEngine.Object.DestroyImmediate(action);
        }
    }

    public class QueueVisitor : DispatchProxy
    {
        private CharacterId id;
        internal bool CurrentAction = true;
        internal readonly List<BuildingActivitySnapshot> Activities = new();
        internal readonly List<string> Phases = new();
        internal int Heartbeats;
        internal static IBuildingVisitorPort Create(string name, out QueueVisitor probe)
        {
            var visitor = DispatchProxy.Create<IBuildingVisitorPort, QueueVisitor>();
            probe = (QueueVisitor)(object)visitor;
            probe.id = new CharacterId("character:qa:queue-progress:" + name);
            return visitor;
        }
        protected override object Invoke(MethodInfo method, object[] args)
        {
            switch (method.Name)
            {
                case "get_BuildingCharacterId": return id;
                case "get_BuildingDisplayName": return id.Value;
                case "get_IsBuildingInteractionAvailable":
                case "get_IsRuntimeActive":
                case "get_CanMove": return true;
                case "IsCurrentAction": return CurrentAction;
                case "get_IsCurrentActionEnded": return false;
                case "SetActionPhase": Phases.Add((string)args[2]); return null;
                case "NotifyFacilityQueueHeartbeat": Heartbeats++; return null;
                case "RecordActivity": Activities.Add((BuildingActivitySnapshot)args[1]); return null;
                case "get_VisitorSnapshot":
                    return new BuildingVisitorSnapshot(persistentId: id.Value, displayName: id.Value,
                        position: Vector3.zero, isRuntimeActive: true, isInternalStaff: true, canMove: true,
                        stayDurationMultiplier: 1f, revenueMultiplier: 1f, personalityPatience: 1f,
                        modelPatience: 1f, crimeRiskMultiplier: 1f, productionOutputMultiplier: 1f,
                        stockProductionBonus: 0, expeditionStress: 0f, mood: 0f, hunger: 0f, fun: 0f,
                        sleep: 0f, excretion: 0f, hygiene: 0f);
                default: throw new InvalidOperationException("Unexpected queue visitor call: " + method.Name);
            }
        }
    }
    private static void Require(bool condition, string detail)
    { if (!condition) throw new InvalidOperationException(detail); }
}
#endif
