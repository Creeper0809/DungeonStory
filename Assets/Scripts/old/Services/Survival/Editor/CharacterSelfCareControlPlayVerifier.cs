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

internal static class CharacterSelfCareControlPlayVerifier
{
    internal static IEnumerator Run(IObjectResolver services, string output, Grid grid, CharacterActor actor)
    {
        var runtime = (CharacterDeprivationRuntime)services.Resolve<ICharacterDeprivationRuntime>();
        var items = services.Resolve<IWorldItemStackRuntime>();
        var speed = services.Resolve<IGameSpeedController>();
        var clock = services.Resolve<IGameClock>();
        var balance = services.Resolve<ICharacterNeedBalanceRuntime>();
        var original = items.GetAllStacks().Select(value => (value.StackId, value.Forbidden)).ToArray();
        var rows = new List<object>(); bool passed = false; string stage = "setup";
        var needs = new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST, CharacterCondition.SLEEP,
            CharacterCondition.EXCRETION, CharacterCondition.HYGIENE, CharacterCondition.FUN };
        Vector2Int place = grid.SearchPath(actor.GetNowXY()).GetReachablePositions().Where(grid.IsWalkable)
            .Where(value => !items.GetStacksAt(value, true).Any()).First();
        void Need(CharacterCondition condition, float target) => actor.ChangesStat(condition, target - actor.stats[condition]);
        void Reset()
        {
            speed.SetPaused(true);
            runtime.DebugClearBreakdown(actor); runtime.DebugResetForDeterministicScenario(actor);
            if (actor.Brain.TryBeginExternallyDrivenAction("qa:control-boundary", CharacterActionIntentKind.ProtectedAction,
                    "QA", "QA", "QA", out var resetLease)) actor.Brain.EndExternallyDrivenAction(resetLease, true);
            actor.SetAiPaused(true);
            foreach (var need in needs) Need(need, 100f);
            actor.Stats.RemoveMoodFactor("qa:control:mood");
            for (int index = 0; index < 4; index++) actor.Stats.RemoveMoodFactor("qa:control:mood:" + index);
            actor.Stats.RemoveMoodFactor("survival:calmed");
            actor.Stats.RemoveMoodFactor("management:calmed");
            foreach (var stack in items.GetAllStacks().ToArray()) items.SetForbidden(stack.StackId, true);
            // Spawning merges into existing lots, including forbidden ones.
            // Each case owns a genuinely empty source cell.
            place = grid.SearchPath(actor.GetNowXY()).GetReachablePositions().Where(grid.IsWalkable)
                .Where(value => !items.GetStacksAt(value, true).Any()).First();
            actor.transform.position = grid.GetWorldPos(place);
        }
        void Spawn(string id, int count)
        { Require(items.SpawnItemAt(id, count, place, WorldItemStackState.Loose, "", out int admitted) && admitted == count, "Cannot add actual control-case stock."); }
        int Available(string id) => items.GetAllStacks().Where(value => value.ItemId == id && !value.Forbidden).Sum(value => value.Quantity);
        void Mood(float target)
        {
            for (int index = 0; index < 4 && Mathf.Abs(target - actor.Stats.Mood) > 0.01f; index++)
                actor.ApplyMoodFactor("qa:control:mood:" + index, "Independent controlled initial stress",
                    target - actor.Stats.Mood, 10000f, 1);
            Require(Mathf.Abs(target - actor.Stats.Mood) < 0.01f, "Controlled initial mood did not reach its requested value.");
        }
        void Burden(DeprivationKind cause)
        {
            Require(runtime.DebugForceBreakdown(actor, CharacterDeprivationRuntime.ResolveBreakdownKind(cause)), "Cannot create initial burden owner.");
            runtime.DebugClearBreakdown(actor);
            var payload = JsonConvert.DeserializeObject<DungeonDarkSurvivalSaveData>(JsonConvert.SerializeObject(runtime.Capture()));
            var state = payload.characters.Single(value => value.characterId == actor.Identity.PersistentId);
            foreach (var row in state.burdens)
            { row.burden = row.kind == cause ? 100f : 0f; row.maximumHeldSeconds = row.kind == cause ? balance.ForcedBreakdownDelaySeconds + 1f : 0f;
                row.nextBreakdownCheckAt = 0f; row.nextDamageAt = clock.Time; }
            runtime.PublishRestoreCandidate(runtime.BuildRestoreCandidate(payload));
        }
        void Resume() { actor.SetAiPaused(false); speed.SetSpeed(4); speed.SetPaused(false); }
        IEnumerator Wait(Func<bool> predicate, double seconds = 25d)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!predicate() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            speed.SetPaused(true);
            Require(predicate(), "Control boundary timed out: " + stage + "; " + actor.Brain.GetDebugSummary(4));
        }
        void Save() => File.WriteAllText(Path.Combine(output, "self-care-control-boundaries.json"),
            JsonConvert.SerializeObject(new { passed, stage, rows,
                scope = "Actual runtime ticks, Brain leases, physical consumption and need recovery. Controlled initial mood, debt and stock; natural selection/continuation observed without injected action results. No natural300 or FPS claim." }, Formatting.Indented));
        try
        {
            Reset(); stage = "stable-mood-historical-forced-timer";
            Need(CharacterCondition.HYGIENE, 0f); Burden(DeprivationKind.Contamination); Mood(100f); Spawn("resource:clean-water", 2);
            Resume(); yield return Wait(() => actor.stats[CharacterCondition.HYGIENE] >= 40f);
            Require(!runtime.HasActiveBreakdown(actor) && Available("resource:clean-water") == 1,
                "A stable resident lost control or consumed extra water under historical forced debt.");
            rows.Add(new { stage, hygiene = actor.stats[CharacterCondition.HYGIENE], remainingWater = Available("resource:clean-water") }); Save();

            Reset(); stage = "relieved-cause-does-not-reenter";
            Need(CharacterCondition.HYGIENE, 50f); Burden(DeprivationKind.Contamination); Mood(0f);
            float relievedStart = clock.Time; Resume();
            yield return Wait(() => clock.Time >= relievedStart + 4f);
            Require(!runtime.HasActiveBreakdown(actor), "Historical debt restarted a relieved physical cause.");
            rows.Add(new { stage, active = false, hygiene = actor.stats[CharacterCondition.HYGIENE] }); Save();

            Reset(); stage = "natural-low-mood-entry-and-stable-choice";
            Need(CharacterCondition.HYGIENE, 0f); Burden(DeprivationKind.Contamination); Mood(0f); Resume();
            yield return Wait(() => runtime.HasActiveBreakdown(actor));
            Require(Available("resource:clean-water") == 0, "Natural entry fixture unexpectedly has wash supply.");
            Spawn("resource:clean-water", 2); speed.SetPaused(false);
            yield return Wait(() => runtime.TryGetSnapshot(actor, out var selected) && selected.Breakdown.variant != CharacterBreakdownVariant.None);
            runtime.TryGetSnapshot(actor, out var firstChoice);
            var chosen = firstChoice.Breakdown.variant;
            Require(chosen == CharacterBreakdownVariant.CompulsiveWash, "Natural choice did not match the actual available capability.");
            speed.SetPaused(false); yield return null; yield return null; speed.SetPaused(true);
            runtime.TryGetSnapshot(actor, out var sameChoice);
            Require(sameChoice.Breakdown.variant == chosen, "The same episode rerolled its variant every frame.");
            speed.SetPaused(false); yield return Wait(() => !runtime.HasActiveBreakdown(actor));
            Require(Available("resource:clean-water") == 0 && actor.stats[CharacterCondition.HYGIENE] >= 65f,
                "Natural breakdown did not finish through actual repeated care.");
            rows.Add(new { stage, chosen = chosen.ToString(), hygiene = actor.stats[CharacterCondition.HYGIENE] }); Save();

            Reset(); stage = "lethal-hunger-preempts-mental-withdrawal";
            Need(CharacterCondition.FUN, 0f); Need(CharacterCondition.HUNGER, 0f); Mood(30f);
            Spawn("food:preserved-ration", 4); actor.SetAiPaused(false);
            Require(runtime.DebugSelectBreakdownVariant(actor, CharacterBreakdownVariant.SocialWithdrawal)
                && runtime.TryRunActiveBreakdown(actor, out _), "Cannot prepare mental episode with lethal physical hunger.");
            speed.SetSpeed(4); speed.SetPaused(false);
            yield return Wait(() => actor.stats[CharacterCondition.HUNGER] >= 30f);
            Require(Available("food:preserved-ration") < 4,
                "Mental episode did not actually consume food for its lethal hunger reflex.");
            rows.Add(new { stage, hunger = actor.stats[CharacterCondition.HUNGER], remainingFood = Available("food:preserved-ration") });

            Reset(); stage = "committed-calming-restores-controlled-care";
            Need(CharacterCondition.HYGIENE, 0f); Mood(19f); actor.SetAiPaused(false);
            Require(runtime.DebugSelectBreakdownVariant(actor, CharacterBreakdownVariant.CompulsiveWash)
                && runtime.TryRunActiveBreakdown(actor, out _), "Cannot prepare unmet wash episode.");
            var staff = services.Resolve<CharacterSceneRuntimeReferences>().StaffDiscontent;
            staff.ProcessStaff(actor, out _);
            Require(staff.TryCalmStaff(actor, null, out var calming) && actor.Stats.Mood >= 30f,
                "Existing committed staff calming command did not restore enough mood: " + calming.Message);
            Resume(); yield return Wait(() => !runtime.HasActiveBreakdown(actor));
            Require(actor.stats[CharacterCondition.HYGIENE] == 0f && Available("resource:clean-water") == 0,
                "Calming fabricated physical recovery.");
            Spawn("resource:clean-water", 1);
            Require(runtime.TryRunMostUrgentEmergencySelfCare(actor, out _), "Restored control did not admit ordinary urgent care.");
            speed.SetPaused(false); yield return Wait(() => actor.stats[CharacterCondition.HYGIENE] >= 40f);
            Require(!runtime.HasActiveBreakdown(actor) && Available("resource:clean-water") == 0,
                "Controlled care after calming did not consume its actual one unit.");
            rows.Add(new { stage, hygiene = actor.stats[CharacterCondition.HYGIENE], mood = actor.Stats.Mood, actualStaffCommand = true }); Save();

            Reset(); stage = "calming-releases-only-owned-food-cargo";
            Need(CharacterCondition.HUNGER, 0f); Mood(19f); Spawn("food:preserved-ration", 6); actor.SetAiPaused(false);
            Require(runtime.DebugSelectBreakdownVariant(actor, CharacterBreakdownVariant.FoodSecurityFixation)
                && runtime.TryRunActiveBreakdown(actor, out _), "Cannot prepare real food-security carry.");
            Resume(); yield return Wait(() => actor.CarryInventory.Items.Any(value => value.ownerOperationId.StartsWith("breakdown-food-reserve:", StringComparison.Ordinal)));
            int foodAtCalm = Available("food:preserved-ration");
            staff.ProcessStaff(actor, out _);
            Require(staff.TryCalmStaff(actor, null, out _) && actor.Stats.Mood >= 30f, "Cannot calm the carrying resident.");
            speed.SetPaused(false); yield return Wait(() => !runtime.HasActiveBreakdown(actor));
            Require(!actor.CarryInventory.Items.Any(value => value.ownerOperationId.StartsWith("breakdown-food-reserve:", StringComparison.Ordinal))
                && Available("food:preserved-ration") == foodAtCalm,
                "Calming lost, duplicated or stranded the episode's real carried food.");
            rows.Add(new { stage, foodBefore = foodAtCalm, foodAfter = Available("food:preserved-ration"), ownedCargoReleased = true }); Save();

            Reset(); stage = "calming-does-not-wake-unconscious-collapse";
            Need(CharacterCondition.SLEEP, 0f); Mood(19f); actor.SetAiPaused(false);
            Require(runtime.DebugSelectBreakdownVariant(actor, CharacterBreakdownVariant.ExhaustionCollapse)
                && runtime.TryRunActiveBreakdown(actor, out _), "Cannot prepare unconscious collapse.");
            staff.ProcessStaff(actor, out _);
            Require(staff.TryCalmStaff(actor, null, out _) && actor.Stats.Mood >= 30f, "Cannot apply real calming negative control.");
            float unconsciousStart = clock.Time; Resume(); yield return Wait(() => clock.Time >= unconsciousStart + 2f);
            Require(runtime.HasActiveBreakdown(actor) && actor.stats[CharacterCondition.SLEEP] == 0f,
                "Calming woke or healed the unconscious resident.");
            rows.Add(new { stage, active = true, sleep = actor.stats[CharacterCondition.SLEEP], mood = actor.Stats.Mood });
            passed = true; stage = "completed"; Save();
        }
        finally
        {
            speed.SetPaused(true); runtime.DebugClearBreakdown(actor); actor.SetAiPaused(true);
            actor.Stats.RemoveMoodFactor("qa:control:mood");
            for (int index = 0; index < 4; index++) actor.Stats.RemoveMoodFactor("qa:control:mood:" + index);
            foreach (var row in original)
                if (items.GetAllStacks().Any(value => value.StackId == row.StackId)) items.SetForbidden(row.StackId, row.Forbidden);
            Save();
        }
    }
    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
#endif
