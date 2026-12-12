#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using UnityEngine;
using VContainer;

internal static class CharacterBreakdownSavePlayVerifier
{
    internal static IEnumerator Run(IObjectResolver services, string output, Grid grid,
        CharacterActor actor, CharacterActor helper, Action<CharacterActor, CharacterActor> publishRestoredActors)
    {
        var speed = services.Resolve<IGameSpeedController>();
        var runtime = (CharacterDeprivationRuntime)services.Resolve<ICharacterDeprivationRuntime>();
        var world = services.Resolve<ICharacterAiWorldRegistry>();
        var saves = services.Resolve<IDungeonGameSaveService>();
        var outcomes = services.Resolve<IGameplayOutcomeQuery>();
        speed.SetPaused(true);
        helper.SetAiPaused(true);
        runtime.DebugClearBreakdown(actor);
        actor.Brain.StopCurrentActionForReplan("breakdown-save-case");
        foreach (var need in new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST, CharacterCondition.EXCRETION,
                     CharacterCondition.HYGIENE, CharacterCondition.FUN }) actor.ChangesStat(need, 100f - actor.stats[need]);
        actor.ChangesStat(CharacterCondition.SLEEP, -actor.stats[CharacterCondition.SLEEP]);
        Facility bed = world.Buildings.OfType<Facility>().First(value => value != null && value.SupportsFacilityRole(FacilityRole.Rest));
        Vector2Int stand = grid.SearchPath(actor.GetNowXY()).GetReachablePositions().Where(grid.IsWalkable)
            .OrderBy(value => Mathf.Abs(value.x - bed.centerPos.x) + Mathf.Abs(value.y - bed.centerPos.y)).First();
        actor.transform.position = grid.GetWorldPos(stand);
        string actorId = actor.Identity.PersistentId, helperId = helper.Identity.PersistentId;
        actor.SetAiPaused(false);
        Require(runtime.DebugSelectBreakdownVariant(actor, CharacterBreakdownVariant.BedFixation)
            && runtime.TryRunActiveBreakdown(actor, out _), "Cannot begin saved bed episode.");
        speed.SetSpeed(4); speed.SetPaused(false);
        Facility selected = null; FacilityUseExecutionState use = null;
        double deadline = Time.realtimeSinceStartupAsDouble + 30d;
        while (Time.realtimeSinceStartupAsDouble < deadline)
        {
            selected = world.Buildings.OfType<Facility>().FirstOrDefault(value => value != null
                && value.FindActiveUse(actorId)?.phase == FacilityUseExecutionPhase.Service);
            use = selected?.FindActiveUse(actorId);
            if (use?.IsExternalBreakdownUse == true && use.timerInitialized && use.remainingSeconds > 0f
                && use.remainingSeconds < use.serviceSeconds - 1f) break;
            yield return null;
        }
        speed.SetPaused(true);
        Require(use?.IsExternalBreakdownUse == true && use.phase == FacilityUseExecutionPhase.Service,
            "No actual mid-service external facility execution to save.");
        string facilityId = selected.PersistentInstanceId.Value, operationId = use.operationId;
        int generation = use.externalGeneration;
        float savedRemaining = use.remainingSeconds;
        CharacterActor oldActor = actor; Facility oldFacility = selected;
        string serialized = saves.ToJson(saves.Capture());
        File.WriteAllText(Path.Combine(output, "breakdown-mid-facility-world.json"), serialized);
        bool applied = saves.TryRestore(saves.FromJson(serialized), out var restored);
        if (!applied)
            File.WriteAllText(Path.Combine(output, "breakdown-whole-world-restore.json"),
                JsonConvert.SerializeObject(new { passed = false, stage = "restore", restored.Errors,
                    outcome = restored.Outcome.ToString(), operationId }, Formatting.Indented));
        Require(applied,
            "Official whole-world breakdown restore failed: " + string.Join(" | ", restored.Errors));
        actor = world.Characters.Single(value => value != null && value.Identity.PersistentId == actorId);
        helper = world.Characters.Single(value => value != null && value.Identity.PersistentId == helperId);
        publishRestoredActors(actor, helper);
        selected = world.Buildings.OfType<Facility>().Single(value => value != null && value.PersistentInstanceId.Value == facilityId);
        var continued = selected.FindActiveUse(actorId);
        bool freshActor = !ReferenceEquals(actor, oldActor), freshFacility = !ReferenceEquals(selected, oldFacility);
        Require(freshActor && freshFacility && continued != null && continued.operationId == operationId
            && continued.externalGeneration == generation && Mathf.Approximately(continued.remainingSeconds, savedRemaining)
            && actor.Brain.ExternalIntentOwnerId == "survival:breakdown",
            "Official restore did not automatically bind the same saved breakdown facility operation.");
        float restoredRemaining = continued.remainingSeconds;
        speed.SetSpeed(4); speed.SetPaused(false);
        deadline = Time.realtimeSinceStartupAsDouble + 70d;
        while ((runtime.HasActiveBreakdown(actor) || selected.FindActiveUse(actorId) != null)
               && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
        speed.SetPaused(true);
        int completed = 0;
        OutcomeCursor cursor = OutcomeCursor.FirstPage(200);
        while (true)
        {
            var page = outcomes.GetGlobal(cursor, OutcomeFilter.All);
            if (page.Items.Count == 0) break;
            completed += page.Items.Count(value => value.Exact?.outcomeTypeId == "service.facility-visited"
                && value.Exact.facts.Any(fact => fact.factId == MigratedProducerOutcomeIds.OperationFact.Value && fact.value == operationId));
            cursor = page.NextCursor;
        }
        bool passed = !runtime.HasActiveBreakdown(actor) && selected.FindActiveUse(actorId) == null
            && actor.stats[CharacterCondition.SLEEP] >= actor.Stats.GetNeedResponse(CharacterCondition.SLEEP).resumeTarget
            && completed == 1;
        File.WriteAllText(Path.Combine(output, "breakdown-whole-world-restore.json"),
            JsonConvert.SerializeObject(new { passed, freshActor, freshFacility, operationId, generation,
                savedRemaining, restoredRemaining, completionCount = completed, sleep = actor.stats[CharacterCondition.SLEEP],
                scope = "Official full-world serialized restore during real external breakdown facility service. Automatic owner binding, same operation/timer, fresh actor/facility and one canonical facility completion. No natural300 or rendered FPS claim." }, Formatting.Indented));
        Require(passed, "Restored breakdown facility use did not finish once and release its real owners.");
    }
    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
#endif
