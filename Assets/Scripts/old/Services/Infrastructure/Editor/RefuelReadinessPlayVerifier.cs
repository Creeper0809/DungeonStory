#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using UnityEngine;
using VContainer;

internal static class RefuelReadinessPlayVerifier
{
    internal static IEnumerator Run(IObjectResolver services, string output, Grid grid,
        CharacterActor worker, CharacterActor hauler, IReadOnlyList<BuildableObject> facilities)
    {
        var items = services.Resolve<IWorldItemStackRuntime>();
        var policies = services.Resolve<IWorkPolicyRegistry>();
        var plans = services.Resolve<ISurvivalRefuelSupplyQuery>();
        var speed = services.Resolve<IGameSpeedController>();
        BuildableObject light = facilities.First(f => f.BuildingData.GetAbility<BuildingFuelConsumerAbility>() != null);
        Require(plans.TryGetRefuelSupplyPlan(light, out var plan) && !light.HasFacilityFuelSupply,
            "Refuel control requires an actual unpowered fuel consumer.");
        var held = items.GetAllStacks().Where(s => s.ItemId == plan.ItemId)
            .Select(s => (s.StackId, s.Forbidden)).ToArray();
        var rows = new List<object>();
        bool passed = false;
        string stage = "remote-fuel-admission";
        int completions = 0;
        int Quantity() => items.GetAllStacks().Where(s => s.ItemId == plan.ItemId).Sum(s => s.Quantity);
        int Owned() => items.GetAllStacks().Where(s => s.ItemId == plan.ItemId && s.DestinationId == plan.DestinationId)
            .Sum(s => s.Quantity);
        int Delivered() => items.GetStacksAt(light.centerPos, true).Where(s => s.ItemId == plan.ItemId
            && s.DestinationId == plan.DestinationId && s.State == WorldItemStackState.FacilityBuffer).Sum(s => s.Quantity);
        void Save() => File.WriteAllText(Path.Combine(output, "refuel-readiness.json"),
            JsonConvert.SerializeObject(new { passed, stage, completions, rows,
                scope = "Actual work policy and physical delivery request at a distance; normal NPC haul and ordinary Refuel selection/work/commit. Finite source, healthy initial needs and other stock availability are controlled. No whole-world restore, natural300 or rendered FPS claim." }, Formatting.Indented));
        using var subscription = services.Resolve<IGameEventBus>().Subscribe<SurvivalFacilityWorkResultEvent>(e => {
            if (e.Kind == SurvivalFacilityWorkResultKind.Refueling && e.Facility == light) completions++;
        });
        try
        {
            VerifyAutonomousHaulAdmission(hauler, rows);
            foreach (var stock in held) Require(items.SetForbidden(stock.StackId, true), "Cannot hold unrelated fuel.");
            Vector2Int source = Enumerable.Range(0, grid.width).Select(x => new Vector2Int(x, light.centerPos.y))
                .Where(c => grid.IsWalkable(c) && Mathf.Abs(c.x - light.centerPos.x) >= 8
                    && items.GetStacksAt(c, true).All(s => s.ItemId != plan.ItemId))
                .OrderBy(c => Mathf.Abs(c.x - light.centerPos.x)).First();
            Require(items.SpawnItemAt(plan.ItemId, plan.RequiredQuantity, source, WorldItemStackState.Loose, "", out int spawned)
                && spawned == plan.RequiredQuantity, "Cannot prepare the finite remote fuel source.");
            worker.transform.position = grid.GetWorldPos(source);
            hauler.transform.position = grid.GetWorldPos(source);
            var work = worker.GetComponent<AbilityWork>();
            work.SetWorkPriority(BuiltInWorkTypeIds.Craft, WorkPriorityLevel.Off);
            work.SetWorkPriority(BuiltInWorkTypeIds.Refuel, WorkPriorityLevel.Priority1);
            var sourceStock = items.GetStacksAt(source, true).Single(s => s.ItemId == plan.ItemId && !s.Forbidden);
            Require(items.SetForbidden(sourceStock.StackId, true), "Cannot hold the controlled source.");
            Require(!policies.IsAvailable(BuiltInWorkTypeIds.Refuel, worker, light, out _) && Owned() == 0,
                "Unavailable fuel must not admit work or create an unbacked request.");
            Require(items.SetForbidden(sourceStock.StackId, false), "Cannot release the controlled source.");
            int before = Quantity();
            int sequence = light.FacilityState.nextFuelOperationSequence;
            bool available = policies.IsAvailable(BuiltInWorkTypeIds.Refuel, worker, light, out string reason);
            rows.Add(new { stage, available, reason, owned = Owned(), position = worker.GetNowXY(),
                total = Quantity(), powered = light.HasFacilityFuelSupply });
            Require(!available && reason == FailureCode.SurvivalFuelStockMissing.ToString()
                && Owned() == plan.RequiredQuantity && Delivered() == 0 && worker.GetNowXY() == source
                && Quantity() == before && !light.HasFacilityFuelSupply && completions == 0,
                "Remote fuel was admitted before delivery, or planning failed to request it: available=" + available
                    + "; reason=" + reason + "; owned=" + Owned());
            Require(!policies.IsAvailable(BuiltInWorkTypeIds.Refuel, worker, light, out _)
                && Owned() == plan.RequiredQuantity && Quantity() == before,
                "Repeated candidate selection duplicated or consumed a delivery.");
            stage = "normal-physical-delivery";
            var haul = AbilityHaul.Ensure(hauler);
            hauler.SetAiPaused(false); hauler.Brain.RequestImmediateReplan(clearFailures: true);
            services.Resolve<IGameCalendar>().Start(); speed.SetSpeed(1); speed.SetPaused(false);
            bool carried = false;
            double until = Time.realtimeSinceStartupAsDouble + 30d;
            while ((Delivered() < plan.RequiredQuantity || haul.HasBoundDeliveryIntent || haul.IsHauling)
                && Time.realtimeSinceStartupAsDouble < until)
            {
                carried |= items.GetCommittedHaulDeliveryQuantity(plan.DestinationId, plan.ItemId) > 0;
                yield return null;
            }
            speed.SetPaused(true); hauler.SetAiPaused(true);
            Require(carried && Delivered() == plan.RequiredQuantity && !haul.HasBoundDeliveryIntent && !haul.IsHauling
                && Quantity() == before && !light.HasFacilityFuelSupply && completions == 0,
                "Normal fuel delivery failed, leaked ownership or charged without work: " + haul.LastTerminalDiagnostics);
            Require(policies.IsAvailable(BuiltInWorkTypeIds.Refuel, worker, light, out string readyReason),
                "Delivered exact fuel did not admit refuelling: " + readyReason);
            rows.Add(new { stage, carried, delivered = Delivered(), total = Quantity(), powered = light.HasFacilityFuelSupply });
            stage = "normal-refuel-work";
            worker.SetAiPaused(false); worker.Brain.RequestImmediateReplan(clearFailures: true); speed.SetPaused(false);
            until = Time.realtimeSinceStartupAsDouble + 30d;
            while ((!light.HasFacilityFuelSupply || work.isWorking) && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true); worker.SetAiPaused(true);
            Require(light.HasFacilityFuelSupply && completions == 1 && Quantity() == before - plan.RequiredQuantity
                && light.FacilityState.nextFuelOperationSequence == sequence + 1,
                "Ordinary Refuel did not commit one physical supply/work cycle: " + worker.Brain.CurrentRuntimePhase.ToString());
            Require(!policies.IsAvailable(BuiltInWorkTypeIds.Refuel, worker, light, out _),
                "A powered facility remained a Refuel candidate.");
            rows.Add(new { stage, completions, total = Quantity(), powered = light.HasFacilityFuelSupply });
            stage = "completed"; passed = true;
        }
        finally
        {
            speed.SetPaused(true); worker.SetAiPaused(true); hauler.SetAiPaused(true);
            foreach (var stock in held) items.SetForbidden(stock.StackId, stock.Forbidden);
            Save();
        }
    }
    private static void VerifyAutonomousHaulAdmission(CharacterActor actor, List<object> rows)
    {
        var work = actor.GetComponent<AbilityWork>();
        Require(actor.GetComponent<AbilityHaul>()?.HasBoundDeliveryIntent != true,
            "Autonomous haul check requires no owned physical delivery.");
        float initialSleep = actor.stats[CharacterCondition.SLEEP];
        WorkPriorityLevel initialPriority = work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul);
        var action = ScriptableObject.CreateInstance<AIHaul>();
        try
        {
            var response = actor.Stats.GetNeedResponse(CharacterCondition.SLEEP);
            Require(response.routineStart > response.emergencyStart,
                "Haul recovery check requires distinct authored thresholds.");
            float routineSleep = (response.routineStart + response.emergencyStart) * 0.5f;
            actor.ChangesStat(CharacterCondition.SLEEP, routineSleep - actor.stats[CharacterCondition.SLEEP]);
            Require(FacilityCandidateScorer.HasImmediateCandidate(actor,
                    actor.Brain.GetPathSearch(actor), FacilityRole.Rest)
                    && AIHaul.ShouldDeferForRoutineRecovery(actor),
                "Haul recovery input needs an actual prepared rest candidate.");
            Check("disabled-prepared-care", WorkPriorityLevel.Off);
            Check("enabled-prepared-care", WorkPriorityLevel.Priority1);
            actor.ChangesStat(CharacterCondition.SLEEP, 100f - actor.stats[CharacterCondition.SLEEP]);
            Check("disabled-healthy", WorkPriorityLevel.Off);
        }
        finally
        {
            work.SetWorkPriority(BuiltInWorkTypeIds.Haul, initialPriority);
            actor.ChangesStat(CharacterCondition.SLEEP, initialSleep - actor.stats[CharacterCondition.SLEEP]);
            UnityEngine.Object.DestroyImmediate(action);
        }

        void Check(string name, WorkPriorityLevel priority)
        {
            work.SetWorkPriority(BuiltInWorkTypeIds.Haul, priority);
            bool canStart = action.CanStart(actor);
            float score = action.AdjustScore(actor, 0.8f);
            rows.Add(new { stage = name, priority = priority.ToString(), canStart, score });
            Require(!canStart && score == 0f, name + ": autonomous haul bypassed priority or prepared recovery.");
        }
    }

    private static void Require(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
}
#endif
