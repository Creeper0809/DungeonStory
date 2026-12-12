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

internal static class CharacterBreakdownVariantPlayVerifier
{
    internal static IEnumerator Run(IObjectResolver services, string output, Grid grid,
        CharacterActor actor, CharacterActor helper)
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
            "Breakdown variants require isolated persistence.");
        var runtime = (CharacterDeprivationRuntime)services.Resolve<ICharacterDeprivationRuntime>();
        var items = services.Resolve<IWorldItemStackRuntime>();
        var speed = services.Resolve<IGameSpeedController>();
        var clock = services.Resolve<IGameClock>();
        var original = items.GetAllStacks().Select(value => (value.StackId, value.Forbidden)).ToArray();
        var rows = new List<object>();
        string stage = "setup";
        bool passed = false;
        var needs = new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST, CharacterCondition.SLEEP,
            CharacterCondition.EXCRETION, CharacterCondition.HYGIENE, CharacterCondition.FUN };
        Vector2Int place = grid.SearchPath(actor.GetNowXY()).GetReachablePositions()
            .Where(grid.IsWalkable).Where(cell => !items.GetStacksAt(cell, true).Any())
            .OrderByDescending(cell => Mathf.Abs(cell.x - helper.GetNowXY().x)).First();
        void Need(CharacterCondition condition, float amount) => actor.ChangesStat(condition, amount - actor.stats[condition]);
        void Reset()
        {
            speed.SetPaused(true);
            runtime.DebugClearBreakdown(actor);
            actor.Brain.StopCurrentActionForReplan("breakdown-variant-case-boundary");
            actor.SetAiPaused(true);
            foreach (var need in needs) Need(need, 100f);
            actor.transform.position = grid.GetWorldPos(place);
        }
        void Spawn(string id, int amount)
        { Require(items.SpawnItemAt(id, amount, place, WorldItemStackState.Loose, "", out int added) && added == amount, "Physical fixture spawn failed: " + id); }
        int Quantity(string id) => items.GetAllStacks().Where(value => value.ItemId == id && !value.Forbidden).Sum(value => value.Quantity);
        void Save() => File.WriteAllText(Path.Combine(output, "breakdown-variants-basic.json"),
            JsonConvert.SerializeObject(new { passed, stage, rows,
                scope = "Actual GameplayScene NPC/Brain, public consumption and physical carry/drop, deprivation-owner JSON restore and game-clock episode timers. Controlled needs, starts and sources; first four resource/ownership cases, remaining variants require additional Play cases. No natural300, whole-world restore or rendered FPS claim." }, Formatting.Indented));
        void Start(CharacterBreakdownVariant variant)
        {
            actor.SetAiPaused(false);
            Require(runtime.DebugSelectBreakdownVariant(actor, variant), "Cannot select actual episode: " + variant);
            Require(runtime.TryRunActiveBreakdown(actor, out _), "Cannot dispatch actual episode: " + variant);
            speed.SetSpeed(4); speed.SetPaused(false);
        }
        IEnumerator Wait(Func<bool> until, double seconds)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!until() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            speed.SetPaused(true);
            Require(until(), "Timed out: " + stage + "; " + actor.Brain.GetDebugSummary(4));
        }
        try
        {
            foreach (var row in original) Require(items.SetForbidden(row.StackId, true), "Cannot isolate baseline resources.");
            Reset();
            stage = "compulsive-wash-two-real-units";
            Spawn("resource:clean-water", 2); Need(CharacterCondition.HYGIENE, 0f);
            actor.SetAiPaused(false);
            Require(runtime.DebugSelectBreakdownVariant(actor, CharacterBreakdownVariant.CompulsiveWash), "Cannot prepare wash.");
            var saved = JsonConvert.DeserializeObject<DungeonDarkSurvivalSaveData>(JsonConvert.SerializeObject(runtime.Capture()));
            runtime.PublishRestoreCandidate(runtime.BuildRestoreCandidate(saved));
            Require(runtime.TryGetSnapshot(actor, out var restored)
                && restored.Breakdown.variant == CharacterBreakdownVariant.CompulsiveWash, "Selected variant lost on owner restore.");
            Require(runtime.TryRunActiveBreakdown(actor, out _), "Cannot resume wash.");
            speed.SetSpeed(4); speed.SetPaused(false);
            yield return Wait(() => !runtime.HasActiveBreakdown(actor), 20d);
            Require(Quantity("resource:clean-water") == 0 && actor.stats[CharacterCondition.HYGIENE] >= 65f,
                "Compulsive wash did not perform the extra actual water/time use.");
            rows.Add(new { stage, hygiene = actor.stats[CharacterCondition.HYGIENE], waterRemaining = Quantity("resource:clean-water"), ownerRestore = true }); Save();

            Reset(); stage = "missing-wash-water"; Need(CharacterCondition.HYGIENE, 0f);
            Start(CharacterBreakdownVariant.CompulsiveWash);
            float missingStart = clock.Time;
            yield return Wait(() => clock.Time >= missingStart + 4f, 8d);
            Require(runtime.HasActiveBreakdown(actor) && actor.stats[CharacterCondition.HYGIENE] == 0f,
                "Missing water fabricated recovery or ended the episode.");
            runtime.TryGetSnapshot(actor, out var missing);
            rows.Add(new { stage, active = true, hygiene = actor.stats[CharacterCondition.HYGIENE], reason = missing.Breakdown.lastReplanReason }); Save();

            Reset(); stage = "food-binge-actual-extra-meals";
            Spawn("food:preserved-ration", 6); Need(CharacterCondition.HUNGER, 0f);
            int foodBefore = Quantity("food:preserved-ration");
            Start(CharacterBreakdownVariant.FoodBinge);
            yield return Wait(() => !runtime.HasActiveBreakdown(actor), 20d);
            int meals = foodBefore - Quantity("food:preserved-ration");
            Require(meals > 1 && actor.stats[CharacterCondition.HUNGER] >= 90f,
                "Binge did not actually consume additional permitted food.");
            rows.Add(new { stage, meals, hunger = actor.stats[CharacterCondition.HUNGER] }); Save();

            Reset(); stage = "food-security-pickup-carry-drop"; Need(CharacterCondition.HUNGER, 0f);
            Spawn("food:preserved-ration", 4);
            bool carrySeen = false;
            Start(CharacterBreakdownVariant.FoodSecurityFixation);
            double carryDeadline = Time.realtimeSinceStartupAsDouble + 20d;
            while (runtime.HasActiveBreakdown(actor) && Time.realtimeSinceStartupAsDouble < carryDeadline)
            {
                carrySeen |= actor.CarryInventory.Items.Any(value => value.ownerOperationId.StartsWith("breakdown-food-reserve:", StringComparison.Ordinal));
                yield return null;
            }
            speed.SetPaused(true);
            Require(carrySeen && !runtime.HasActiveBreakdown(actor)
                && !actor.CarryInventory.Items.Any(value => value.ownerOperationId.StartsWith("breakdown-food-reserve:", StringComparison.Ordinal)),
                "Food security did not actually pick up, carry, drop and release ownership.");
            rows.Add(new { stage, carrySeen, hunger = actor.stats[CharacterCondition.HUNGER] }); Save();

            Reset(); stage = "collapse-location-time-and-control"; Need(CharacterCondition.SLEEP, 0f);
            float collapseStart = clock.Time;
            Start(CharacterBreakdownVariant.ExhaustionCollapse);
            bool ordinaryRejected = !actor.Brain.TryBeginExternallyDrivenAction("qa:ordinary-work",
                CharacterActionIntentKind.ProtectedAction, "QA", "QA", "QA", out _);
            bool stayed = true;
            double collapseDeadline = Time.realtimeSinceStartupAsDouble + 48d;
            while (runtime.HasActiveBreakdown(actor) && Time.realtimeSinceStartupAsDouble < collapseDeadline)
            { stayed &= actor.GetNowXY() == place; yield return null; }
            speed.SetPaused(true);
            float elapsed = clock.Time - collapseStart;
            Require(!runtime.HasActiveBreakdown(actor) && stayed && ordinaryRejected && elapsed >= 89f,
                "Collapse moved, accepted ordinary work or recovered faster than controlled floor rest.");
            rows.Add(new { stage, stayed, ordinaryRejected, gameSeconds = elapsed, sleep = actor.stats[CharacterCondition.SLEEP] });
            passed = true; stage = "basic-cases-completed"; Save();
        }
        finally
        {
            speed.SetPaused(true);
            runtime.DebugClearBreakdown(actor);
            actor.SetAiPaused(true);
            foreach (var row in original)
                if (items.GetAllStacks().Any(value => value.StackId == row.StackId)) items.SetForbidden(row.StackId, row.Forbidden);
            Save();
        }
    }
    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
#endif
