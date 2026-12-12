#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using DungeonStory.Foundation.Facts;
using UnityEditor;
using Unity.Profiling;
using UnityEngine;

/// <summary>
/// B0 CON02/CON03 recovery boundaries for the consumables aggregate.  This is
/// intentionally standalone: it exercises the production runtime through
/// bounded ports and is not part of a broad Editor batch runner.
/// </summary>
public static class CharacterConsumablesEffectPublicationDebugScenarios
{
    internal static object VerifyMealChoiceReads()
    {
        Fixture fixture = CreateFixture(false, outcomeRejects: 0);
        var port = fixture.Port;
        var runtime = fixture.Runtime;
        var secondMeal = new ConsumableItemDefinitionId("food:qa-choice-lavish");
        port.ChoiceMeals = new()
        {
            [MealId] = new(MealId, "simple", MealDietClass.Vegan, MealQualityTier.Simple,
                30f, 4f, 1, false, false, false),
            [secondMeal] = new(secondMeal, "lavish", MealDietClass.Vegan, MealQualityTier.Lavish,
                30f, 4f, 1, false, true, true, MealQualityBand.Lavish)
        };
        port.ChoicePreference = id => id.Equals(MealId)
            ? CharacterCultureMealPreference.Preferred : CharacterCultureMealPreference.Neutral;
        var observedTags = new List<string[]>();
        port.ChoiceUtility = tags =>
        {
            observedTags.Add(tags.ToArray());
            return tags.Contains("food:unfamiliar") ? 2f : 1f;
        };
        port.ChoiceSpoilageDetection = 2f;
        port.ChoiceBaseMood = 0f;
        // This fixture's publisher handles meal outcomes, not policy commands.
        // Seed policy through the validated restore path used by existing tests.
        var policySeed = runtime.Capture();
        policySeed.policyRevision = 1;
        policySeed.mealQualityPolicies.Add(new CharacterMealQualityPolicyState
            { characterId = ActorId.Value, maximumQuality = CharacterMealQualityLimit.Lavish });
        runtime.PublishRestoreCandidate(runtime.BuildRestoreCandidate(policySeed));
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        object state = typeof(CharacterConsumablesRuntime).GetProperty("ReadState", flags).GetValue(runtime);
        var history = (System.Collections.IDictionary)state.GetType().GetField("CompletedOperations", flags).GetValue(state);
        void AddHistory(string id, string actor, ConsumableItemDefinitionId item, bool meal)
            => history.Add(new ConsumableOperationId(id), new CharacterConsumableOperationState
                { operationId = id, characterId = actor, itemDefinitionId = item.Value, meal = meal });
        void RestoreQuality(CharacterMealQualityLimit limit)
        {
            var candidate = CloneSave(policySeed);
            candidate.mealQualityPolicies[0].maximumQuality = limit;
            runtime.PublishRestoreCandidate(runtime.BuildRestoreCandidate(candidate));
            Require(runtime.GetMealQualityLimit(ActorId) == limit, "Quality restore did not publish policy.");
            state = typeof(CharacterConsumablesRuntime).GetProperty("ReadState", flags).GetValue(runtime);
            history = (System.Collections.IDictionary)state.GetType().GetField("CompletedOperations", flags).GetValue(state);
            AddHistory("qa:known-simple", ActorId.Value, MealId, true);
        }
        AddHistory("qa:known-simple", ActorId.Value, MealId, true);
        AddHistory("qa:other-actor", "character:other", secondMeal, true);
        AddHistory("qa:not-a-meal", ActorId.Value, secondMeal, false);
        for (int index = 0; index < 2000; index++)
            AddHistory("qa:history:" + index, "character:other:" + index, MealId, true);
        int initialHistoryRows = history.Count;

        CharacterConsumablesStackSnapshot Stack(string id, ConsumableItemDefinitionId item,
            float freshness = 1f, float contamination = 0f, bool forbidden = false,
            int reserved = 0, float remaining = 60f, int x = 0) => new(new ItemStackId("stack:" + id),
                item, 1, CharacterConsumablesStackState.Stored, "storage:qa", forbidden, reserved,
                contamination, freshness, remaining, false, new Vector2Int(x, 0));
        port.ChoiceStacks = new() { Stack("a", MealId, .5f), Stack("z", MealId),
            Stack("b", secondMeal), Stack("c", secondMeal, contamination: 1f),
            Stack("forbidden", MealId, forbidden: true), Stack("reserved", MealId, reserved: 1),
            Stack("rotten", MealId, remaining: 6f), Stack("far", MealId, x: 20) };
        for (int index = 0; index < 8; index++) port.ChoiceStacks.Add(Stack("e" + index.ToString("D2"), MealId));
        var method = typeof(CharacterConsumablesRuntime).GetMethod("GetMealCandidates", flags);
        List<(string Id, float Score)> Query(bool emergency = false, bool exactRoute = false)
        {
            port.TryGetActor(ActorId, out var actor);
            object[] args = { actor, FacilityId, false, emergency, false, exactRoute };
            var rows = (System.Collections.IEnumerable)method.Invoke(runtime, args);
            var result = new List<(string, float)>();
            foreach (object row in rows)
            {
                var stack = (CharacterConsumablesStackSnapshot)row.GetType().GetProperty("Stack", flags).GetValue(row);
                result.Add((stack.StackId.Value, (float)row.GetType().GetProperty("Score", flags).GetValue(row)));
            }
            if (exactRoute && port.MealRouteStatus == CharacterMealRouteStatus.Pending)
                Require((bool)args[4] && result.Count == 0, "Pending path lost its explicit result.");
            return result;
        }
        void Expect(List<(string Id, float Score)> rows, string[] ids)
            => Require(rows.Select(row => row.Id).SequenceEqual(ids.Select(id => "stack:" + id)),
                "Meal order/filter changed: " + string.Join(",", rows.Select(row => row.Id)));
        var routine = Query();
        Expect(routine, new[] { "b", "a", "e00", "e01", "e02", "e03", "e04" });
        Require(routine[0].Score == 20876f && routine[1].Score == 11198f,
            "Meal score arithmetic or familiarity changed: " + string.Join(",", routine.Select(row => row.Score)));
        Require(observedTags.Any(tags => tags.SequenceEqual(new[]
            { "consume:luxury", "food:sweet", "food:salted", "food:unfamiliar" })),
            "Lavish/sweet/salted/unfamiliar behavior tags changed.");
        port.ChoiceBaseMood = 50f;
        var highMood = Query();
        Require(highMood[0].Score == 19276f && highMood[1].Score == 10998f,
            "High base mood quality preference changed.");
        port.ChoiceBaseMood = 0f;
        var emergency = Query(emergency: true);
        Expect(emergency, new[] { "b", "c", "a", "e00", "e01", "e02", "e03" });
        Require(emergency[1].Score == 19876f, "Contamination penalty changed.");
        AddHistory("qa:now-familiar", ActorId.Value, secondMeal, true);
        Expect(Query(), new[] { "a", "e00", "e01", "e02", "e03", "e04", "e05" });
        history.Remove(new ConsumableOperationId("qa:now-familiar"));
        Expect(Query(), new[] { "b", "a", "e00", "e01", "e02", "e03", "e04" });
        port.ChoiceSpoilageDetection = 0f;
        Require(Query(emergency: true)[1].Score == 20876f, "Effect result leaked across calls.");
        RestoreQuality(CharacterMealQualityLimit.Simple);
        Expect(Query(), new[] { "a", "e00", "e01", "e02", "e03", "e04", "e05" });
        RestoreQuality(CharacterMealQualityLimit.Lavish);
        port.MealRouteStatus = CharacterMealRouteStatus.Pending;
        Query(exactRoute: true);
        port.MealRouteStatus = CharacterMealRouteStatus.Reachable;
        Require(Query(exactRoute: true)[0].Id == "stack:b", "Reachable route did not recover.");
        var utility = port.ChoiceUtility;
        port.ChoiceUtility = _ => throw new InvalidOperationException("qa-choice-read-failure");
        bool failed = false;
        try { Query(); }
        catch (System.Reflection.TargetInvocationException error)
            when (error.InnerException?.Message == "qa-choice-read-failure") { failed = true; }
        finally { port.ChoiceUtility = utility; }
        Require(failed && Query()[0].Id == "stack:b", "Read failure was hidden or poisoned retry.");
        return new { passed = true, historyRows = initialHistoryRows, stacks = port.ChoiceStacks.Count,
            scope = "Production candidate query: literal top-seven/score, foreign and nonmeal history, freshness/reservation/forbidden/ETA filters, emergency contamination, semantic tags, new consumption and policy/effect changes, pending/reachable route, failure/retry. Physical consumption is checked separately." };
    }

    internal static object VerifyPreparedMealServingCounts()
    {
        var response = DefaultCharacterNeedBalanceRuntime.Instance.GetResponse(CharacterCondition.HUNGER);
        Fixture fixture = CreateFixture(false, hunger: (response.routineStart + response.emergencyStart) * 0.5f,
            acceptsMealDelivery: true, outcomeRejects: 0);
        string destination = CharacterConsumablesRuntime.GetMealDestinationId(FacilityId, MealId);
        int cases = 0;
        fixture.Port.SetFieldMealStack(Stack(MealStackId, 5, reserved: 3));
        Check(1, true); Check(2, true); Check(3, false);
        fixture.Port.SetFieldMealStack(Stack(MealStackId, 1));
        fixture.Port.SetSubstanceStack(Stack((ItemStackId)"stack:qa:split-prepared-meal", 1));
        Check(2, true); Check(3, false);
        fixture.Port.SetSubstanceStack(Stack((ItemStackId)"stack:qa:split-prepared-meal", 10, forbidden: true));
        Check(2, false);
        fixture.Port.SetSubstanceStack(default);
        fixture.Port.SetFieldMealStack(Stack(MealStackId, 10, state: CharacterConsumablesStackState.Loose));
        Check(1, false); Check(2, false);
        bool legacyPending = fixture.Runtime.HasMealAvailable(ActorId, FacilityId, out var pending)
            && pending.Code == CharacterConsumablesFailureCode.DeliveryPending;
        bool multiPendingRejected = !fixture.Runtime.HasMealAvailable(ActorId, FacilityId, out _,
            requiredPreparedServings: 2);
        bool invalidRejected = !fixture.Runtime.HasMealAvailable(ActorId, FacilityId, out var invalid,
            requiredPreparedServings: 0) && invalid.Code == CharacterConsumablesFailureCode.InvalidCommand;
        Require(legacyPending && multiPendingRejected && invalidRejected
            && fixture.Port.MealPhysicalCommits == 0 && fixture.Port.MealEffectApplications == 0,
            "Prepared serving counts changed pending discovery or committed a read-only meal query.");
        return new { passed = true, cases, legacyPending, multiPendingRejected, invalidRejected };

        void Check(int required, bool expected)
        {
            bool actual = fixture.Runtime.HasMealAvailable(ActorId, FacilityId, out var failure,
                includeDeliveryPending: false, requiredPreparedServings: required);
            Require(actual == expected && (!actual || !failure.IsFailure),
                $"Prepared serving count {required} returned {actual}, expected {expected}.");
            cases++;
        }
        CharacterConsumablesStackSnapshot Stack(ItemStackId id, int quantity, int reserved = 0,
            bool forbidden = false, CharacterConsumablesStackState state = CharacterConsumablesStackState.FacilityBuffer) =>
            new(id, MealId, quantity, state, destination, forbidden, reserved,
                contamination: 0f, freshness01: 1f, remainingFreshnessSeconds: 60f, preserved: false);
    }

    internal static object VerifyMealStackProjection(ICharacterConsumablesInventoryPort inventory)
    {
        var all = inventory.GetAllStacks();
        int compared = 0;
        var selectedCounts = new Dictionary<string, int>();
        foreach (bool bufferOnly in new[] { true, false })
        {
            var expected = all.Where(stack => Eligible(stack, bufferOnly)).ToArray();
            var actual = inventory.GetMealStacks(bufferOnly);
            Require(Newtonsoft.Json.Linq.JToken.DeepEquals(
                Newtonsoft.Json.Linq.JArray.FromObject(expected), Newtonsoft.Json.Linq.JArray.FromObject(actual)),
                "Selected meal snapshot values or order differ from the full read.");
            compared += actual.Count;
            selectedCounts[bufferOnly ? "buffer" : "source"] = actual.Count;
            bool anyBefore = inventory.AnyStack(stack => Eligible(stack, bufferOnly));
            bool anyAfter = inventory.AnyMealStack(bufferOnly, stack => Eligible(stack, bufferOnly));
            Require(anyBefore == anyAfter && !inventory.AnyMealStack(bufferOnly, _ => false),
                "Selected meal existence differs from full inventory read.");
            if (actual.Count > 0)
            {
                var firstId = actual[0].StackId;
                Require(inventory.AnyMealStack(bufferOnly, stack => stack.StackId.Equals(firstId)),
                    "Selected meal existence lost a matching physical stack.");
            }
        }
        Require(compared > 0, "Meal projection comparison requires actual available food stacks.");
        double consumed = 0;
        for (int warmup = 0; warmup < 4; warmup++) { Measure(false); Measure(true); }
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double before, after;
            if ((pair & 1) == 0) { before = Measure(false); after = Measure(true); }
            else { after = Measure(true); before = Measure(false); }
            pairs.Add(new { pair, beforeMs = before, afterMs = after });
        }
        return new { passed = true, actualWorldStacks = all.Count, comparedMealStacks = compared,
            selectedCounts, existenceCompared = true, pairs, consumed, allocationMeasured = false,
            scope = "Actual inventory outside captured frames, full model snapshot values/order versus preselected meal snapshots, buffer/source modes and existence. Both timing paths run the same state/availability/food-definition prefix after reading; includes snapshot collection. Excludes actor diet/scoring/route/consumption and whole FPS. No byte-allocation claim." };

        bool Eligible(CharacterConsumablesStackSnapshot stack, bool bufferOnly) =>
            (bufferOnly ? stack.State == CharacterConsumablesStackState.FacilityBuffer
                : stack.State is CharacterConsumablesStackState.Stored or CharacterConsumablesStackState.Loose)
            && stack.AvailableQuantity > 0 && !stack.Forbidden && inventory.TryGetMeal(stack.ItemId, out _);
        double Measure(bool current)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (bool bufferOnly in new[] { true, false })
                foreach (var stack in current ? inventory.GetMealStacks(bufferOnly) : inventory.GetAllStacks())
                    if (Eligible(stack, bufferOnly)) consumed += stack.Quantity + stack.RemainingFreshnessSeconds;
            watch.Stop(); return watch.Elapsed.TotalMilliseconds;
        }
    }

    internal const string FieldMealRankedMarkerName = "Audit.FieldMeal.Ranked";
    internal const string FieldMealAvailableMarkerName = "Audit.FieldMeal.Available";
    internal const string MealBufferRankedMarkerName = "Audit.MealBuffer.Ranked";
    internal const string MealBufferAvailableMarkerName = "Audit.MealBuffer.Available";
    internal const string MealWithDeliveryMarkerName = "Audit.MealAvailability.WithDelivery";
    internal const string MealImmediateMarkerName = "Audit.MealAvailability.Immediate";

    internal readonly struct RitualMealExecutionAudit
    {
        internal RitualMealExecutionAudit(
            bool completed,
            int physicalCommits,
            int effectApplications,
            int acknowledgements,
            int fastingNotifications,
            int replayMutations)
        {
            Completed = completed;
            PhysicalCommits = physicalCommits;
            EffectApplications = effectApplications;
            Acknowledgements = acknowledgements;
            FastingNotifications = fastingNotifications;
            ReplayMutations = replayMutations;
        }

        internal bool Completed { get; }
        internal int PhysicalCommits { get; }
        internal int EffectApplications { get; }
        internal int Acknowledgements { get; }
        internal int FastingNotifications { get; }
        internal int ReplayMutations { get; }
    }

    private static readonly CharacterId ActorId = new("character:qa-b0-con");
    private static readonly BuildingInstanceId FacilityId =
        new("building:qa-b0-con-meal");
    private static readonly ConsumableItemDefinitionId MealId =
        new("food:qa-b0-con-meal");
    private static readonly ConsumableItemDefinitionId SubstanceId =
        new("drug:qa-b0-con-substance");
    private static readonly ItemStackId MealStackId = new("stack:qa-b0-con-meal");
    private static readonly ItemStackId SubstanceStackId =
        new("stack:qa-b0-con-substance");

    [MenuItem("Tools/Dungeon Story/QA/Character Consumables Effect Publication")]
    public static void RunFromMenu()
    {
        RunAll();
        Debug.Log("CHARACTER_CONSUMABLES_EFFECT_PUBLICATION_B0_CON02_CON03_PASS");
    }

    public static void RunAll()
    {
        VerifyMealDeliveryProbeFairness();
        VerifyInterruptedHungerRecoveryAdmission();
        VerifyFieldMealPendingOperationSurvivesRestore();
        VerifyMissingMealOutcomeIdentityRetainsPlan();
        VerifyMealEffectsPrecedeRejectedParentAndCancelRetainsPlan();
        VerifyContaminationResultSurvivesJsonRestore();
        VerifySubstanceEffectsAndResolvedValuesSurviveRestore();
        VerifyMealRestoreUsesDurableTimelineForPublicationAndCooldown();
        VerifyFutureConsumableTimesAndMissingTimelineAreRejectedAtomically();
        VerifyPrephysicalMealFailureSurvivesRestoreAndBlocksReplay();
        VerifyMealFailurePayloadValidationAndDurableHistory();
    }

    public static string RunSharedOperationOwnershipForArchitectureBatch()
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
            "Shared operation verification requires isolated batch persistence.");
        Fixture source = CreateFixture(false, mealStackState: CharacterConsumablesStackState.Loose,
            outcomeRejects: 0);
        Require(source.Runtime.TryConsumeFieldMeal(ActorId, MealStackId, out var meal)
                && meal.Success
                && source.Runtime.TryConsumeSubstance(ActorId, SubstanceId.Value,
                    medicalContext: true, combatContext: false, out var substance)
                && substance.Success,
            "Shared operation fixture did not complete a field meal followed by a substance.");
        DungeonCharacterConsumablesSaveData saved = CloneSave(source.Runtime.Capture());
        WriteOwnershipCheckpoint("shared-operation-completed.json", saved);
        Require(saved.completedOperations.Count == 2
                && saved.nextOperationSequence == 3L
                && saved.completedOperations[0].meal && !saved.completedOperations[1].meal
                && saved.completedOperations[0].operationId == CharacterConsumableIdForSequence(1)
                && saved.completedOperations[1].operationId == CharacterConsumableIdForSequence(2)
                && saved.substanceStates.Count == 1 && saved.toxicityStates.Count == 1,
            "Meal and substance owners did not share one operation watermark and completion journal.");
        BoundedOutcomePort outcomes = new(source.Port);
        CharacterConsumablesRuntime restored = CreateRuntime(source.Port, source.Clock, outcomes);
        Require(restored.GetSubstanceState(ActorId, SubstanceId.Value).activeSeconds == 0f,
            "Fresh substance owner started with another root's state.");
        restored.PublishRestoreCandidate(restored.BuildRestoreCandidate(saved));
        Require(JsonUtility.ToJson(restored.Capture()) == JsonUtility.ToJson(saved)
                && restored.GetSubstanceState(ActorId, SubstanceId.Value).activeSeconds > 0f,
            "Fresh owners did not restore the common journal and substance state together.");
        restored.ReconcilePersistentActorReferences(Array.Empty<CharacterId>());
        DungeonCharacterConsumablesSaveData retired = restored.Capture();
        WriteOwnershipCheckpoint("shared-operation-retired.json", retired);
        Require(retired.completedOperations.Count == 0 && retired.substanceStates.Count == 0
                && retired.toxicityStates.Count == 0 && retired.nextOperationSequence == 3L,
            "Retirement did not route completion/substance/toxicity cleanup to their owners or lost its watermark.");
        restored.ValidateRestorePayload(retired, requireWorldReferences: true);
        restored.PublishRestoreCandidate(restored.BuildRestoreCandidate(saved));
        Require(JsonUtility.ToJson(restored.Capture()) == JsonUtility.ToJson(saved)
                && restored.TryGetMealOperationResult(meal.OperationId, out var completedMeal)
                && completedMeal.Success
                && source.Port.MealPhysicalCommits == 1 && source.Port.SubstancePhysicalCommits == 1
                && source.Port.MealEffectApplications == 1 && source.Port.SubstanceEffectApplications == 1
                && outcomes.ParentCommitAttempts == 0,
            "Repeated root replacement wrote stale owner state or replayed committed effects.");
        return "shared-operation-owner=PASS; meal/substance IDs=auto1/auto2; watermark=3; "
            + "JSON fresh root=exact; retirement=completion/substance/toxicity; repeated root=exact; replay=0";
    }

    private static string CharacterConsumableIdForSequence(long sequence) =>
        "consumable-operation:auto:v1:" + sequence.ToString("D16", CultureInfo.InvariantCulture);

    private static void WriteOwnershipCheckpoint(string name, DungeonCharacterConsumablesSaveData save)
    {
        string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
        Require(!string.IsNullOrWhiteSpace(output) && Path.IsPathRooted(output),
            "Shared operation verification requires the launcher's evidence directory.");
        using var stream = new FileStream(Path.Combine(output, name), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream);
        writer.Write(JsonUtility.ToJson(save));
    }

    internal static object VerifyAutomaticSubstanceAvailability(
        ICharacterConsumablesInventoryPort liveInventory, IReadOnlyList<CharacterId> liveActors)
    {
        int rawFilterCases = ConsumableSnapshotOptimizationVerifier.VerifyItemQualifiedAny();
        Fixture fixture = CreateFixture(false, outcomeRejects: 0);
        fixture.Port.Health = 70f;
        Require(fixture.Runtime.GetSubstancePolicy(ActorId, SubstanceId.Value).mode
            == SubstancePolicyMode.MedicalOnly, "Automatic-use fixture has no medical policy.");
        int cases = 0;
        Check(Make(CharacterConsumablesStackState.Loose), true);
        Check(Make(CharacterConsumablesStackState.Stored), true);
        Check(Make(CharacterConsumablesStackState.Carried, ActorId.Value), true);
        Check(Make(CharacterConsumablesStackState.Carried, "character:other"), false);
        Check(Make(CharacterConsumablesStackState.FacilityBuffer), false);
        Check(Make(CharacterConsumablesStackState.Loose, reserved: 1), false);
        Check(Make(CharacterConsumablesStackState.Loose, forbidden: true), false);
        Check(Make(CharacterConsumablesStackState.Loose, validId: false), false);
        Check(Make(CharacterConsumablesStackState.Loose, quantity: 0), false);
        Check(Make(CharacterConsumablesStackState.Loose), true); // Fresh read after rejection.
        Require(!fixture.Runtime.TryGetAutomaticUseRequest(default, out _),
            "Missing character received an automatic substance request.");
        cases++;
        Require(fixture.Port.SubstancePhysicalCommits == 0 && fixture.Port.SubstanceEffectApplications == 0,
            "Availability lookup consumed stock or applied effects.");

        if (liveInventory == null) return new { passed = true, requestBoundaryCases = cases, rawFilterCases };

        var definitions = liveInventory.GetSubstances();
        string[] expected = Read(false), actual = Read(true);
        Require(expected.SequenceEqual(actual), "Live automatic substance availability changed.");
        for (int warmup = 0; warmup < 4; warmup++) { Read(false); Read(true); }
        var pairs = new List<object>();
        for (int pair = 0; pair < 8; pair++)
        {
            double before, after;
            if ((pair & 1) == 0) { before = Time(false); after = Time(true); }
            else { after = Time(true); before = Time(false); }
            pairs.Add(new { pair, beforeMs = before, afterMs = after });
        }
        return new { passed = true, requestBoundaryCases = cases, rawFilterCases, actorQueries = liveActors.Count,
            substanceDefinitions = definitions.Count, stockStacks = liveInventory.GetAllStacks().Count,
            available = actual, pairs, allocationMeasured = false,
            scope = "Replaced availability fragment on the same paused world; no rendered FPS or whole-phase claim." };

        CharacterConsumablesStackSnapshot Make(CharacterConsumablesStackState state,
            string destination = "", int reserved = 0, bool forbidden = false, bool validId = true, int quantity = 1) =>
            new(validId ? SubstanceStackId : default, SubstanceId, quantity, state, destination,
                forbidden, reserved, 0f, 1f, 60f, false);
        void Check(CharacterConsumablesStackSnapshot stack, bool accepted)
        {
            fixture.Port.SetSubstanceStack(stack);
            bool found = fixture.Runtime.TryGetAutomaticUseRequest(ActorId, out var request);
            Require(found == accepted && (!found || request.Substance.Id.Equals(SubstanceId)
                && request.Reason == "medical-support" && Mathf.Approximately(request.Urgency, 0.734f)),
                "Automatic substance request changed for " + stack.State + "/" + cases);
            cases++;
        }
        string[] Read(bool narrow)
        {
            var result = new List<string>();
            foreach (CharacterId actor in liveActors)
            {
                IReadOnlyList<CharacterConsumablesStackSnapshot> stock = null;
                foreach (var definition in definitions)
                {
                    if (!narrow && stock == null) stock = liveInventory.GetAllStacks();
                    bool found = false;
                    if (narrow) found = liveInventory.AnyStack(definition.Id, Matches);
                    else
                        for (int index = 0; index < stock.Count; index++)
                            if (Matches(stock[index])) { found = true; break; }
                    if (found) result.Add(actor.Value + "/" + definition.Id.Value);
                    bool Matches(CharacterConsumablesStackSnapshot stack) => stack.ItemId.Equals(definition.Id)
                        && stack.StackId.IsValid && stack.AvailableQuantity > 0 && !stack.Forbidden
                        && (stack.State is CharacterConsumablesStackState.Loose or CharacterConsumablesStackState.Stored
                            || stack.State == CharacterConsumablesStackState.Carried
                                && string.Equals(stack.DestinationId, actor.Value, StringComparison.Ordinal));
                }
            }
            return result.ToArray();
        }
        double Time(bool narrow)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string[] result = Read(narrow);
            watch.Stop();
            Require(expected.SequenceEqual(result), "Measured automatic availability changed.");
            return watch.Elapsed.TotalMilliseconds;
        }
    }

    public static void RunAutomaticSubstanceAvailabilityForBatch()
    {
        try
        {
            Require(Application.isBatchMode, "Automatic substance boundaries require batch mode.");
            Debug.Log("AUTOMATIC_SUBSTANCE_BOUNDARIES=" + Newtonsoft.Json.JsonConvert.SerializeObject(
                VerifyAutomaticSubstanceAvailability(null, Array.Empty<CharacterId>())));
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorApplication.Exit(1);
        }
    }

    internal static Action VerifyFieldMealAvailability(ICharacterConsumablesInventoryPort liveInventory)
    {
        CharacterNeedResponseProfile response = DefaultCharacterNeedBalanceRuntime.Instance
            .GetResponse(CharacterCondition.HUNGER);
        float routineHunger = (response.emergencyStart + response.routineStart) * 0.5f;
        Fixture routine = CreateFixture(false, hunger: routineHunger,
            mealStackState: CharacterConsumablesStackState.Loose, outcomeRejects: 0);
        int cases = 0;
        Check(routine, ActorId, true, CharacterConsumablesFailureCode.None);
        Check(routine, default, false, CharacterConsumablesFailureCode.CharacterMissing);
        Check(CreateFixture(false, hunger: 100f, mealStackState: CharacterConsumablesStackState.Loose),
            ActorId, false, CharacterConsumablesFailureCode.PolicyForbidden);
        routine.Port.IsFasting = true;
        Check(routine, ActorId, false, CharacterConsumablesFailureCode.PolicyForbidden);
        routine.Port.IsFasting = false;
        routine.Port.MealPreference = CharacterCultureMealPreference.Forbidden;
        Check(routine, ActorId, false, CharacterConsumablesFailureCode.ItemStackMissing);
        routine.Port.MealPreference = CharacterCultureMealPreference.Neutral;
        var original = routine.Runtime.Capture();
        var limited = routine.Runtime.Capture();
        limited.policyRevision = 1;
        limited.mealQualityPolicies.Add(new CharacterMealQualityPolicyState {
            characterId = ActorId.Value, maximumQuality = CharacterMealQualityLimit.Poor });
        routine.Runtime.PublishRestoreCandidate(routine.Runtime.BuildRestoreCandidate(limited));
        Check(routine, ActorId, false, CharacterConsumablesFailureCode.ItemStackMissing);
        routine.Runtime.PublishRestoreCandidate(routine.Runtime.BuildRestoreCandidate(original));

        CheckStock(CharacterConsumablesStackState.FacilityBuffer);
        CheckStock(reserved: 1);
        CheckStock(forbidden: true);
        CheckStock(freshness: 4.25f);
        CheckStock(contamination: 0.02f);
        CheckStock(validId: false);
        routine.Port.SetFieldMealStack(MakeStack(CharacterConsumablesStackState.Stored));
        Check(routine, ActorId, true, CharacterConsumablesFailureCode.None);
        Check(CreateFixture(true, mealStackState: CharacterConsumablesStackState.Loose),
            ActorId, true, CharacterConsumablesFailureCode.None);
        Check(CreateFixture(false, hunger: routineHunger, mealServingRole: MealServingRole.EmergencyOnly,
                mealStackState: CharacterConsumablesStackState.Loose),
            ActorId, false, CharacterConsumablesFailureCode.ItemStackMissing);
        Check(CreateFixture(false, mealServingRole: MealServingRole.EmergencyOnly,
                mealStackState: CharacterConsumablesStackState.Loose),
            ActorId, true, CharacterConsumablesFailureCode.None);
        VerifyInterruptedHungerRecoveryAdmission();

        // Both reads share the actual stock owner and a fixed hungry actor; the
        // running population receives no stat or item commands from this probe.
        Fixture probeActor = CreateFixture(false, outcomeRejects: 0);
        CharacterConsumablesRuntime live = CreateRuntime(probeActor.Port, probeActor.Clock, probeActor.Outcomes, liveInventory);
        bool ranked = live.TryFindFieldMeal(ActorId, out _, out _, out var rankedFailure);
        bool available = live.HasFieldMeal(ActorId, out var availableFailure);
        Require(ranked == available && rankedFailure.Code == availableFailure.Code,
            "Live stock lookup and availability disagree at setup.");
        for (int warmup = 0; warmup < 10; warmup++)
        {
            live.TryFindFieldMeal(ActorId, out _, out _, out _);
            live.HasFieldMeal(ActorId, out _);
        }
        var rankedMarker = new ProfilerMarker(FieldMealRankedMarkerName);
        var availableMarker = new ProfilerMarker(FieldMealAvailableMarkerName);
        Debug.Log($"FIELD_MEAL_AVAILABILITY_PASS; cases={cases}; liveOwner=true; setupAvailable={available}; interruptedRecovery=true");
        bool reverse = false;
        return () => {
            int availabilityHits = reverse ? MeasureAvailable() : 0;
            int rankedHits = MeasureRanked();
            if (!reverse) availabilityHits = MeasureAvailable();
            Require(availabilityHits == rankedHits, "Live stock lookup and availability disagree during comparison.");
            reverse = !reverse;
        };

        int MeasureRanked()
        {
            using var sample = rankedMarker.Auto();
            int hits = 0;
            for (int repeat = 0; repeat < 20; repeat++)
                if (live.TryFindFieldMeal(ActorId, out _, out _, out _)) hits++;
            return hits;
        }

        int MeasureAvailable()
        {
            using var sample = availableMarker.Auto();
            int hits = 0;
            for (int repeat = 0; repeat < 20; repeat++)
                if (live.HasFieldMeal(ActorId, out _)) hits++;
            return hits;
        }

        void Check(Fixture fixture, CharacterId actor, bool expected, CharacterConsumablesFailureCode code)
        {
            bool found = fixture.Runtime.TryFindFieldMeal(actor, out var stack, out _, out var rankedFailure);
            bool available = fixture.Runtime.HasFieldMeal(actor, out var availabilityFailure);
            Require(found == expected && available == expected && stack.IsValid == expected
                && rankedFailure.Code == code && availabilityFailure.Code == code,
                $"Field meal case {cases} differs: ranked={found}, available={available}, failure={availabilityFailure.Code}.");
            cases++;
        }

        void CheckStock(CharacterConsumablesStackState state = CharacterConsumablesStackState.Loose,
            int reserved = 0, bool forbidden = false, float freshness = 60f, float contamination = 0f, bool validId = true)
        {
            routine.Port.SetFieldMealStack(MakeStack(state, reserved, forbidden, freshness, contamination, validId));
            Check(routine, ActorId, false, CharacterConsumablesFailureCode.ItemStackMissing);
        }

        static CharacterConsumablesStackSnapshot MakeStack(CharacterConsumablesStackState state,
            int reserved = 0, bool forbidden = false, float freshness = 60f, float contamination = 0f, bool validId = true) =>
            new(validId ? MealStackId : default, MealId, 1, state, string.Empty,
                forbidden, reserved, contamination, 1f, freshness, false);
    }

    internal static Action VerifyMealBufferAvailability(
        ICharacterConsumablesInventoryPort liveInventory, IReadOnlyList<BuildableObject> dining,
        bool measureImmediateOnly = false)
    {
        CharacterNeedResponseProfile response = DefaultCharacterNeedBalanceRuntime.Instance
            .GetResponse(CharacterCondition.HUNGER);
        float routineHunger = (response.emergencyStart + response.routineStart) * 0.5f;
        Fixture routine = CreateFixture(false, hunger: routineHunger, outcomeRejects: 0);
        string exactDestination = CharacterConsumablesRuntime.GetMealDestinationId(FacilityId, MealId);
        var denied = CharacterConsumablesFailureCode.PolicyForbidden;
        var pending = CharacterConsumablesFailureCode.DeliveryPending;
        int cases = 0;
        Check(routine, true, CharacterConsumablesFailureCode.None, buffered: true);
        routine.Port.MealRouteStatus = CharacterMealRouteStatus.Pending;
        Check(routine, true, CharacterConsumablesFailureCode.None, buffered: true);
        Require(routine.Port.MealRouteReads == 0, "An exact buffer check requested a path.");
        CheckStack("qa:wrong-destination", denied);
        CheckStack(exactDestination, denied, reserved: 1);
        CheckStack(exactDestination, denied, forbidden: true);
        CheckStack(exactDestination, denied, freshness: 5f);
        CheckStack(exactDestination, denied, contamination: 0.02f);
        routine.Port.SetFieldMealStack(Stack(exactDestination));
        routine.Port.MealPreference = CharacterCultureMealPreference.Forbidden;
        Check(routine, false, denied, buffered: false);
        routine.Port.MealPreference = CharacterCultureMealPreference.Neutral;
        var saved = routine.Runtime.Capture();
        var limited = routine.Runtime.Capture();
        limited.policyRevision = 1;
        limited.mealQualityPolicies.Add(new CharacterMealQualityPolicyState {
            characterId = ActorId.Value, maximumQuality = CharacterMealQualityLimit.Poor });
        routine.Runtime.PublishRestoreCandidate(routine.Runtime.BuildRestoreCandidate(limited));
        Check(routine, false, denied, buffered: false);
        routine.Runtime.PublishRestoreCandidate(routine.Runtime.BuildRestoreCandidate(saved));
        Check(CreateFixture(true), true, CharacterConsumablesFailureCode.None, buffered: true);
        Check(CreateFixture(false, hunger: routineHunger, mealServingRole: MealServingRole.EmergencyOnly),
            false, denied, buffered: false);

        routine.Port.SetFieldMealStack(Stack(string.Empty, state: CharacterConsumablesStackState.Loose));
        Check(routine, true, pending, buffered: false);
        routine.Port.MealRouteStatus = CharacterMealRouteStatus.Reachable;
        Check(routine, true, pending, buffered: false);
        routine.Port.MealRouteStatus = CharacterMealRouteStatus.Unreachable;
        Check(routine, false, denied, buffered: false);
        VerifyInterruptedHungerRecoveryAdmission();

        Fixture probe = CreateFixture(false, hunger: routineHunger, outcomeRejects: 0);
        CharacterConsumablesRuntime live = CreateRuntime(probe.Port, probe.Clock, probe.Outcomes, liveInventory);
        if (measureImmediateOnly)
        {
            Require(dining.Count > 0, "Missing authored dining facilities for the meal stock probe.");
            probe.Port.MealFacilityPosition = dining[0].centerPos;
            Require(!Ranked(), "The isolated probe destination unexpectedly owns live food.");
            for (int warmup = 0; warmup < 10; warmup++) { Available(); Immediate(); }
            var deliveryMarker = new ProfilerMarker(MealWithDeliveryMarkerName);
            var immediateMarker = new ProfilerMarker(MealImmediateMarkerName);
            Debug.Log($"MEAL_IMMEDIATE_AVAILABILITY_PASS; cases={cases}; liveInventory=true; separateProbeDestination=true; deliveryRouteFree=true");
            bool reverseImmediate = false;
            return () => {
                int immediate = reverseImmediate ? Measure(immediateMarker, Immediate) : 0;
                int withDelivery = Measure(deliveryMarker, Available);
                if (!reverseImmediate) immediate = Measure(immediateMarker, Immediate);
                Require(withDelivery == 0 && immediate == withDelivery,
                    "Both probes must report no immediate meal for the isolated destination.");
                reverseImmediate = !reverseImmediate;
            };
        }
        Require(SelectBufferedFacility(), "Live test stock has no exact buffered meal.");
        for (int warmup = 0; warmup < 10; warmup++) { Ranked(); Available(); }
        var rankedMarker = new ProfilerMarker(MealBufferRankedMarkerName);
        var availableMarker = new ProfilerMarker(MealBufferAvailableMarkerName);
        Debug.Log($"MEAL_BUFFER_AVAILABILITY_PASS; cases={cases}; liveOwner=true; routeFreeBuffer=true; recoveryConsumption=true");
        bool reverse = false;
        return () => {
            Require(SelectBufferedFacility(), "No populated live buffer remained for the native comparison.");
            int available = reverse ? Measure(availableMarker, Available) : 0;
            int ranked = Measure(rankedMarker, Ranked);
            if (!reverse) available = Measure(availableMarker, Available);
            Require(ranked == 20 && available == ranked, "Ranked and narrow live buffer reads disagree.");
            reverse = !reverse;
        };

        bool Ranked() => live.HasRankedMealBufferForDiagnostics(ActorId, probe.Port.MealFacilityId);
        bool Available() => live.HasMealAvailable(ActorId, probe.Port.MealFacilityId, out var failure)
            && failure.Code == CharacterConsumablesFailureCode.None;
        bool Immediate() => live.HasMealAvailable(ActorId, probe.Port.MealFacilityId, out _, includeDeliveryPending: false);

        bool SelectBufferedFacility()
        {
            foreach (BuildableObject facility in dining)
            {
                probe.Port.MealFacilityId = facility.RequirePersistentInstanceId();
                probe.Port.MealFacilityPosition = facility.centerPos;
                if (Ranked()) return true;
            }
            return false;
        }

        static int Measure(ProfilerMarker marker, Func<bool> read)
        {
            using var sample = marker.Auto();
            int found = 0;
            for (int repeat = 0; repeat < 20; repeat++)
                if (read()) found++;
            return found;
        }

        void Check(Fixture fixture, bool available, CharacterConsumablesFailureCode failure, bool buffered)
        {
            bool actual = fixture.Runtime.HasMealAvailable(ActorId, FacilityId, out var result);
            Require(actual == available && result.Code == failure
                && fixture.Runtime.HasRankedMealBufferForDiagnostics(ActorId, FacilityId) == buffered,
                $"Meal buffer case {cases} changed: available={actual}, failure={result.Code}.");
            int routeReads = fixture.Port.MealRouteReads;
            bool immediate = fixture.Runtime.HasMealAvailable(ActorId, FacilityId, out var readiness,
                includeDeliveryPending: false);
            Require(immediate == buffered && immediate == (actual && !result.IsFailure)
                && (immediate ? readiness.Code == CharacterConsumablesFailureCode.None
                    : readiness.IsFailure && readiness.Code != CharacterConsumablesFailureCode.DeliveryPending)
                && fixture.Port.MealRouteReads == routeReads,
                $"Immediate meal case {cases} changed: available={immediate}, failure={readiness.Code}.");
            cases++;
        }

        void CheckStack(string destination, CharacterConsumablesFailureCode failure, int reserved = 0,
            bool forbidden = false, float freshness = 60f, float contamination = 0f)
        {
            routine.Port.SetFieldMealStack(Stack(destination, reserved, forbidden, freshness, contamination));
            Check(routine, false, failure, buffered: false);
        }

        static CharacterConsumablesStackSnapshot Stack(string destination, int reserved = 0,
            bool forbidden = false, float freshness = 60f, float contamination = 0f,
            CharacterConsumablesStackState state = CharacterConsumablesStackState.FacilityBuffer) =>
            new(MealStackId, MealId, 1, state, destination, forbidden, reserved, contamination, 1f, freshness, false);
    }

    internal static void VerifyInterruptedHungerRecoveryAdmission()
    {
        CharacterNeedResponseProfile response = DefaultCharacterNeedBalanceRuntime
            .Instance.GetResponse(CharacterCondition.HUNGER);
        float partialRecovery = (response.routineStart + response.resumeTarget) * 0.5f;
        Fixture healthy = CreateFixture(false, hunger: partialRecovery,
            mealStackState: CharacterConsumablesStackState.Loose, outcomeRejects: 0);
        Require(!healthy.Runtime.TryFindFieldMeal(ActorId, out _, out _, out _)
            && !healthy.Runtime.TryConsumeFieldMeal(ActorId, MealStackId, out _)
            && healthy.Port.MealPhysicalCommits == 0
            && healthy.Port.MealEffectApplications == 0,
            "Uninterrupted worker above routineStart was allowed to eat.");

        Fixture recovering = CreateFixture(false, hunger: partialRecovery,
            mealStackState: CharacterConsumablesStackState.Loose, outcomeRejects: 0,
            requiresHungerRecovery: true);
        Require(recovering.Runtime.TryFindFieldMeal(ActorId, out ItemStackId stack,
                out _, out _) && stack.Equals(MealStackId)
            && recovering.Runtime.TryConsumeFieldMeal(ActorId, stack, out var result)
            && result.Success && recovering.Port.MealPhysicalCommits == 1
            && recovering.Port.MealEffectApplications == 1
            && Mathf.Approximately(recovering.Port.MealHungerRecovered, 30f),
            "Interrupted worker could not finish recovery through the physical field meal.");

        Fixture satisfied = CreateFixture(false, hunger: response.resumeTarget,
            mealStackState: CharacterConsumablesStackState.Loose, outcomeRejects: 0,
            requiresHungerRecovery: true);
        Require(!satisfied.Runtime.TryFindFieldMeal(ActorId, out _, out _, out _)
            && !satisfied.Runtime.TryConsumeFieldMeal(ActorId, MealStackId, out _)
            && satisfied.Port.MealPhysicalCommits == 0,
            "Stale recovery projection allowed another meal at resumeTarget.");

        Fixture registered = CreateFixture(false, hunger: partialRecovery,
            outcomeRejects: 0, requiresHungerRecovery: true);
        Require(!registered.Runtime.TryConsumeMeal(ActorId, FacilityId, out var pending)
            && pending.IsAcceptedPending,
            "Registered meal rejected the interrupted worker's recovery need.");
        registered.Clock.Advance(4f);
        registered.Runtime.Tick();
        Require(registered.Port.MealPhysicalCommits == 1
            && registered.Port.MealEffectApplications == 1
            && registered.Port.MealAcknowledgements == 1,
            $"Registered recovery meal did not commit physical/effects exactly once: physical={registered.Port.MealPhysicalCommits}; effects={registered.Port.MealEffectApplications}; ack={registered.Port.MealAcknowledgements}; fasting={registered.Port.RitualMealNotifications}.");
    }

    internal static void VerifyFieldMealPendingOperationSurvivesRestore()
    {
        Fixture source = CreateFixture(false,
            mealStackState: CharacterConsumablesStackState.Loose);
        Require(!source.Runtime.TryConsumeFieldMeal(ActorId, MealStackId, out var pending)
            && pending.IsAcceptedPending && pending.OperationId.IsValid
            && pending.Meal.Id.Equals(MealId) && pending.ItemStackId.Equals(MealStackId),
            "Post-physical field meal did not retain its accepted operation and actual meal/stack.");
        ConsumableOperationId operation = pending.OperationId;
        Require(source.Runtime.TryGetMealOperationResult(operation, out var tracked)
            && tracked.IsAcceptedPending && tracked.OperationId.Equals(operation)
            && source.Port.MealPhysicalCommits == 1 && source.Port.MealEffectApplications == 1
            && source.Outcomes.ParentCommitAttempts == 1,
            "Pending field meal could not be tracked by its returned operation after one physical/effect commit.");

        DungeonCharacterConsumablesSaveData saved = CloneSave(source.Runtime.Capture());
        BoundedOutcomePort outcomes = new(source.Port);
        CharacterConsumablesRuntime restored = CreateRuntime(source.Port, source.Clock, outcomes);
        restored.PublishRestoreCandidate(restored.BuildRestoreCandidate(saved));
        Require(restored.TryGetMealOperationResult(operation, out var restoredPending)
            && restoredPending.IsAcceptedPending && restoredPending.OperationId.Equals(operation),
            "Field meal JSON restore lost the caller's pending operation.");
        restored.Tick();
        Require(restored.TryGetMealOperationResult(operation, out var completed)
            && completed.Success && completed.OperationId.Equals(operation)
            && completed.Meal.Id.Equals(MealId) && completed.ItemStackId.Equals(MealStackId)
            && !string.IsNullOrWhiteSpace(completed.OutcomeResultKey),
            "Same field meal operation did not resolve after publication recovery.");
        restored.Tick();
        Require(restored.TryGetMealOperationResult(operation, out var replay)
            && replay.Success && replay.OutcomeResultKey == completed.OutcomeResultKey
            && restored.Capture().activeMealPlans.Count == 0
            && restored.Capture().completedOperations.Count == 1
            && source.Port.MealPhysicalCommits == 1 && source.Port.MealEffectApplications == 1
            && source.Port.MealAcknowledgements == 1 && outcomes.ParentCommitAttempts == 1,
            "Field meal recovery/query replay consumed or applied effects twice.");
    }

    private static void VerifyMissingMealOutcomeIdentityRetainsPlan()
    {
        Fixture fixture = CreateFixture(contaminatedMeal: false, outcomeRejects: 0);
        fixture.Outcomes.OmitAcceptedResultKey = true;
        ConsumableOperationId operation = new("consumable-operation:qa-missing-result-key");
        ConsumeMealCommand command = new(operation, ActorId, FacilityId, MealStackId);
        Require(!fixture.Runtime.TryConsumeMeal(command, out var pending)
            && pending.IsAcceptedPending, "Missing-result fixture did not start a meal.");
        fixture.Clock.Advance(4f);
        fixture.Runtime.Tick();
        fixture.Runtime.Tick();
        DungeonCharacterConsumablesSaveData saved = fixture.Runtime.Capture();
        Require(saved.activeMealPlans.Count == 1
            && saved.activeMealPlans[0].phase == CharacterMealPlanPhase.EffectsApplied
            && saved.activeMealPlans[0].factAbsoluteDay == 0
            && string.IsNullOrEmpty(saved.activeMealPlans[0].publicationKey)
            && !saved.activeMealPlans[0].publicationPending
            && !saved.activeMealPlans[0].ritualFastingConsequenceDelivered
            && saved.completedOperations.Count == 0
            && fixture.Port.MealPhysicalCommits == 1
            && fixture.Port.MealEffectApplications == 1
            && fixture.Port.MealAcknowledgements == 0
            && fixture.Port.RitualMealNotifications == 0
            && fixture.Outcomes.ParentCommitAttempts == 0,
            "Missing meal publication identity was not rejected before publication, or repeated physical/effects.");
        Debug.Log("CON02_MISSING_MEAL_RESULT_IDENTITY_RETAINED_PASS");
    }

    internal static RitualMealExecutionAudit RunRitualFastingMealAudit(
        ICharacterRitualFastingMealPort ritualFasting,
        string operationId)
    {
        if (ritualFasting == null)
            throw new ArgumentNullException(nameof(ritualFasting));
        Fixture fixture = CreateFixture(
            contaminatedMeal: false,
            ritualFasting: ritualFasting,
            outcomeRejects: 0);
        ConsumeMealCommand command = new(
            new ConsumableOperationId(operationId),
            ActorId,
            FacilityId,
            MealStackId);
        Require(!fixture.Runtime.TryConsumeMeal(
                command,
                out CharacterConsumablesMealResult pending)
            && pending.IsAcceptedPending,
            "Ritual meal did not begin through the production consumables runtime.");
        fixture.Clock.Advance(4f);
        fixture.Runtime.Tick();
        bool completed = fixture.Runtime.TryGetMealOperationResult(
                command.OperationId,
                out CharacterConsumablesMealResult terminal)
            && terminal.Success;
        int physical = fixture.Port.MealPhysicalCommits;
        int effects = fixture.Port.MealEffectApplications;
        int acknowledgements = fixture.Port.MealAcknowledgements;
        int notifications = fixture.Port.RitualMealNotifications;
        fixture.Runtime.TryConsumeMeal(command, out _);
        int replayMutations = fixture.Port.MealPhysicalCommits - physical
            + fixture.Port.MealEffectApplications - effects
            + fixture.Port.MealAcknowledgements - acknowledgements
            + fixture.Port.RitualMealNotifications - notifications;
        return new RitualMealExecutionAudit(
            completed,
            physical,
            effects,
            acknowledgements,
            notifications,
            replayMutations);
    }

    private static void VerifyMealEffectsPrecedeRejectedParentAndCancelRetainsPlan()
    {
        Fixture fixture = CreateFixture(contaminatedMeal: false);
        ConsumableOperationId operationId =
            new("consumable-operation:qa-b0-con02-meal");
        ConsumeMealCommand command = new(
            operationId,
            ActorId,
            FacilityId,
            MealStackId);

        Require(
            !fixture.Runtime.TryConsumeMeal(command, out CharacterConsumablesMealResult pending)
            && pending.IsAcceptedPending,
            "B0 CON02 fixture did not begin the authored meal plan.");
        fixture.Clock.Advance(4f);
        fixture.Runtime.Tick();

        DungeonCharacterConsumablesSaveData rejected = fixture.Runtime.Capture();
        Require(
            rejected.activeMealPlans.Count == 1
            && rejected.activeMealPlans[0].phase
                == CharacterMealPlanPhase.EffectsApplied
            && fixture.Port.MealPhysicalCommits == 1
            && fixture.Port.MealEffectApplications == 1
            && Mathf.Approximately(fixture.Port.MealHungerRecovered, 30f)
            && fixture.Outcomes.ParentCommitAttempts == 1
            && fixture.Outcomes.AllParentsObservedEffects,
            "Meal parent publication did not follow one durable physical/effect application.");

        int cancelled = fixture.Runtime.CancelActiveMealOperations(
            ActorId,
            "qa-cancel-after-physical");
        DungeonCharacterConsumablesSaveData afterCancel = fixture.Runtime.Capture();
        Require(
            cancelled == 0
            && afterCancel.activeMealPlans.Count == 1
            && afterCancel.activeMealPlans[0].phase
                == CharacterMealPlanPhase.EffectsApplied
            && afterCancel.failedMealOperations.Count == 1
            && afterCancel.failedMealOperations[0].operationId == operationId.Value
            && afterCancel.failedMealOperations[0].characterId == ActorId.Value
            && afterCancel.failedMealOperations[0].facilityInstanceId == FacilityId.Value
            && afterCancel.failedMealOperations[0].failureCode
                == CharacterConsumablesFailureCode.PhysicalConsumptionFailed
            && afterCancel.failedMealOperations[0].detail != null
            && afterCancel.failedMealOperations[0].detail.Contains(
                "qa-cancel-after-physical")
            && afterCancel.failedMealOperations[0].recoveryPending,
            "Cancelling a post-physical meal removed its recovery plan.");

        fixture.Runtime.Tick();
        DungeonCharacterConsumablesSaveData completed = fixture.Runtime.Capture();
        Require(
            completed.activeMealPlans.Count == 0
            && completed.completedOperations.Count == 1
            && fixture.Port.MealPhysicalCommits == 1
            && fixture.Port.MealEffectApplications == 1
            && fixture.Port.MealAcknowledgements == 1
            && fixture.Outcomes.ParentCommitAttempts == 2
            && fixture.Outcomes.AllParentsObservedEffects,
            "Meal retry duplicated a physical/effect application or failed to publish its parent outcome.");
        Require(
            completed.failedMealOperations.Count == 0,
            "Meal acknowledgement retained a post-physical recovery failure after completion.");
    }

    private static void VerifyContaminationResultSurvivesJsonRestore()
    {
        Fixture source = CreateFixture(contaminatedMeal: true);
        ConsumableOperationId operationId =
            new("consumable-operation:qa-b0-con02-contamination");
        ConsumeMealCommand command = new(
            operationId,
            ActorId,
            FacilityId,
            MealStackId);

        Require(
            !source.Runtime.TryConsumeMeal(command, out CharacterConsumablesMealResult pending)
            && pending.IsAcceptedPending,
            "Contamination fixture did not begin the emergency meal plan.");
        source.Clock.Advance(4f);
        source.Runtime.Tick();

        DungeonCharacterConsumablesSaveData saved = JsonUtility.FromJson<
            DungeonCharacterConsumablesSaveData>(
            JsonUtility.ToJson(source.Runtime.Capture()));
        Require(
            saved.activeMealPlans.Count == 1
            && saved.activeMealPlans[0].phase
                == CharacterMealPlanPhase.EffectsApplied
            && saved.activeMealPlans[0].contaminationRollFrozen
            && saved.activeMealPlans[0].resolvedContaminationDamage,
            "Contaminated meal did not persist its one-time resolved roll before parent publication.");

        BoundedOutcomePort restoredOutcomes = new(source.Port);
        CharacterConsumablesRuntime restored = CreateRuntime(
            source.Port,
            source.Clock,
            restoredOutcomes);
        restored.PublishRestoreCandidate(restored.BuildRestoreCandidate(saved));
        DungeonCharacterConsumablesSaveData restoredSave = restored.Capture();
        Require(
            restoredSave.activeMealPlans.Count == 1
            && restoredSave.activeMealPlans[0].phase
                == CharacterMealPlanPhase.EffectsApplied
            && restoredSave.activeMealPlans[0].contaminationRollFrozen
                == saved.activeMealPlans[0].contaminationRollFrozen
            && restoredSave.activeMealPlans[0].resolvedContaminationDamage
                == saved.activeMealPlans[0].resolvedContaminationDamage,
            "Contaminated meal JSON restore changed the frozen roll/result.");

        restored.Tick();
        Require(
            restored.Capture().activeMealPlans.Count == 0
            && source.Port.MealPhysicalCommits == 1
            && source.Port.MealEffectApplications == 1
            && source.Port.MealAcknowledgements == 1
            && restoredOutcomes.ParentCommitAttempts == 1
            && restoredOutcomes.AllParentsObservedEffects,
            "Contaminated meal restore retried physical/effects instead of only its parent outcome.");
    }

    private static void VerifySubstanceEffectsAndResolvedValuesSurviveRestore()
    {
        Fixture source = CreateFixture(contaminatedMeal: false);
        ConsumableOperationId operationId =
            new("consumable-operation:qa-b0-con03-substance");
        ConsumeSubstanceByIdCommand command = new(
            operationId,
            ActorId,
            SubstanceId,
            SubstanceStackId,
            medicalContext: true,
            combatContext: false);

        Require(
            !source.Runtime.TryConsumeSubstance(
                command,
                out CharacterConsumablesSubstanceResult pending)
            && pending.FailureCode == CharacterConsumablesFailureCode.DeliveryPending,
            "B0 CON03 fixture did not retain a rejected substance parent outcome.");

        DungeonCharacterConsumablesSaveData saved = JsonUtility.FromJson<
            DungeonCharacterConsumablesSaveData>(
            JsonUtility.ToJson(source.Runtime.Capture()));
        Require(
            saved.activeSubstanceUsePlans.Count == 1
            && saved.activeSubstanceUsePlans[0].phase
                == CharacterSubstanceUsePlanPhase.EffectsApplied
            && Mathf.Approximately(saved.activeSubstanceUsePlans[0].resolvedEffectMood, 8f)
            && saved.activeSubstanceUsePlans[0].resolvedOverdosed
            && Mathf.Approximately(saved.activeSubstanceUsePlans[0].resolvedOverdoseDamage, 12f)
            && source.Port.SubstancePhysicalCommits == 1
            && source.Port.SubstanceEffectApplications == 1
            && Mathf.Approximately(source.Port.SubstanceMoodApplied, 8f)
            && Mathf.Approximately(source.Port.SubstanceDamageApplied, 12f)
            && source.Outcomes.ParentCommitAttempts == 1
            && source.Outcomes.AllParentsObservedEffects,
            "Substance effects were not applied before its rejected parent outcome.");

        BoundedOutcomePort restoredOutcomes = new(source.Port);
        CharacterConsumablesRuntime restored = CreateRuntime(
            source.Port,
            source.Clock,
            restoredOutcomes);
        restored.PublishRestoreCandidate(restored.BuildRestoreCandidate(saved));
        DungeonCharacterConsumablesSaveData restoredSave = restored.Capture();
        Require(
            restoredSave.activeSubstanceUsePlans.Count == 1
            && restoredSave.activeSubstanceUsePlans[0].phase
                == CharacterSubstanceUsePlanPhase.EffectsApplied
            && Mathf.Approximately(
                restoredSave.activeSubstanceUsePlans[0].resolvedEffectMood,
                saved.activeSubstanceUsePlans[0].resolvedEffectMood)
            && restoredSave.activeSubstanceUsePlans[0].resolvedOverdosed
                == saved.activeSubstanceUsePlans[0].resolvedOverdosed
            && Mathf.Approximately(
                restoredSave.activeSubstanceUsePlans[0].resolvedOverdoseDamage,
                saved.activeSubstanceUsePlans[0].resolvedOverdoseDamage),
            "Substance JSON restore changed resolved mood or overdose damage.");

        restored.Tick();
        Require(
            restored.Capture().activeSubstanceUsePlans.Count == 0
            && source.Port.SubstancePhysicalCommits == 1
            && source.Port.SubstanceEffectApplications == 1
            && source.Port.SubstanceAcknowledgements == 1
            && restoredOutcomes.ParentCommitAttempts == 1
            && restoredOutcomes.AllParentsObservedEffects,
            "Substance parent retry duplicated physical/effects after restore.");
    }

    private static void VerifyMealRestoreUsesDurableTimelineForPublicationAndCooldown()
    {
        Fixture source = CreateFixture(
            contaminatedMeal: false,
            hunger: 40f,
            mealServingRole: MealServingRole.Snack);
        source.Clock.Set(100f);
        ConsumableOperationId operationId =
            new("consumable-operation:qa-b0-con-timeline-meal");
        ConsumeMealCommand command = new(
            operationId,
            ActorId,
            FacilityId,
            MealStackId);

        Require(
            !source.Runtime.TryConsumeMeal(command, out CharacterConsumablesMealResult pending)
            && pending.IsAcceptedPending,
            "Timeline fixture did not begin its snack meal plan.");
        source.Clock.Advance(1f);
        DungeonCharacterConsumablesSaveData saved = CloneSave(source.Runtime.Capture());
        Require(
            Mathf.Approximately(saved.timelineTime, 101f)
            && saved.activeMealPlans.Count == 1
            && Math.Abs(saved.activeMealPlans[0].createdAt - 100d) < 0.0001d,
            "Meal capture did not preserve the raw-start timestamp and durable timeline.");

        MutableClock restoredClock = new();
        BoundedOutcomePort restoredOutcomes = new(source.Port) { RejectsRemaining = 1 };
        CharacterConsumablesRuntime restored = CreateRuntime(
            source.Port,
            restoredClock,
            restoredOutcomes);
        restored.PublishRestoreCandidate(restored.BuildRestoreCandidate(saved));
        DungeonCharacterConsumablesSaveData rebound = restored.Capture();
        Require(
            Mathf.Approximately(rebound.timelineTime, 101f)
            && rebound.activeMealPlans.Count == 1
            && Math.Abs(rebound.activeMealPlans[0].createdAt - 100d) < 0.0001d,
            "Restored meal did not bind raw time zero to its saved logical timeline.");

        restoredClock.Advance(2.9f);
        restored.Tick();
        Require(
            source.Port.MealPhysicalCommits == 0
            && source.Port.MealEffectApplications == 0,
            "Restored meal committed before its remaining logical action time elapsed.");

        // Use a tiny positive margin because the production comparison is at
        // the exact four-second authored action boundary.
        restoredClock.Advance(0.11f);
        restored.Tick();
        Require(
            source.Port.MealPhysicalCommits == 1
            && source.Port.MealEffectApplications == 1
            && restoredOutcomes.ParentCommitAttempts == 1
            && restored.Capture().activeMealPlans.Count == 1,
            "Restored meal did not commit once before retaining its rejected parent outcome.");

        restored.Tick();
        DungeonCharacterConsumablesSaveData completed = restored.Capture();
        Require(
            completed.activeMealPlans.Count == 0
            && completed.completedOperations.Count == 1
            && source.Port.MealPhysicalCommits == 1
            && source.Port.MealEffectApplications == 1
            && source.Port.MealAcknowledgements == 1
            && completed.mealFollowupCooldowns.Count == 1
            && Mathf.Approximately(
                completed.mealFollowupCooldowns[0].untilGameSeconds,
                completed.timelineTime + 15f),
            "Snack completion did not retain its cooldown on the restored logical timeline.");

        Require(
            !restored.HasMealAvailable(ActorId, FacilityId, out CharacterConsumablesFailure blocked)
            && blocked.Code == CharacterConsumablesFailureCode.PolicyForbidden,
            "Restored snack cooldown was not active at its logical completion time.");
        restoredClock.Advance(14.89f);
        Require(
            !restored.HasMealAvailable(ActorId, FacilityId, out blocked)
            && blocked.Code == CharacterConsumablesFailureCode.PolicyForbidden,
            "Restored snack cooldown elapsed against the raw clock instead of the logical timeline.");
        restoredClock.Advance(0.12f);
        Require(
            restored.HasMealAvailable(ActorId, FacilityId, out _),
            "Restored snack cooldown did not expire after its remaining logical duration.");
    }

    private static void VerifyFutureConsumableTimesAndMissingTimelineAreRejectedAtomically()
    {
        Fixture meal = CreateFixture(contaminatedMeal: false);
        meal.Clock.Set(100f);
        ConsumableOperationId operationId =
            new("consumable-operation:qa-b0-con-invalid-time-meal");
        Require(
            !meal.Runtime.TryConsumeMeal(
                new ConsumeMealCommand(operationId, ActorId, FacilityId, MealStackId),
                out CharacterConsumablesMealResult pending)
            && pending.IsAcceptedPending,
            "Invalid-time fixture did not begin its meal plan.");
        meal.Clock.Advance(1f);
        DungeonCharacterConsumablesSaveData active = CloneSave(meal.Runtime.Capture());

        DungeonCharacterConsumablesSaveData missingTimeline = DungeonSaveJson.Deserialize<
            DungeonCharacterConsumablesSaveData>(
            RemoveTimelineTime(JsonUtility.ToJson(active)));
        Require(
            Mathf.Approximately(missingTimeline.timelineTime, -1f),
            "Omitted timelineTime did not decode to its required invalid sentinel.");
        RequireRestoreRejectedWithoutMutation(
            meal.Runtime,
            missingTimeline,
            "missing timelineTime");

        DungeonCharacterConsumablesSaveData negativeTimeline = CloneSave(active);
        negativeTimeline.timelineTime = -1f;
        RequireRestoreRejectedWithoutMutation(
            meal.Runtime,
            negativeTimeline,
            "negative timelineTime");

        DungeonCharacterConsumablesSaveData nonFiniteTimeline = CloneSave(active);
        nonFiniteTimeline.timelineTime = float.NaN;
        RequireRestoreRejectedWithoutMutation(
            meal.Runtime,
            nonFiniteTimeline,
            "non-finite timelineTime");

        DungeonCharacterConsumablesSaveData futureCreatedAt = CloneSave(active);
        futureCreatedAt.activeMealPlans[0].createdAt = futureCreatedAt.timelineTime + 0.1f;
        RequireRestoreRejectedWithoutMutation(
            meal.Runtime,
            futureCreatedAt,
            "meal createdAt beyond timelineTime");

        meal.Clock.Advance(3.1f);
        meal.Runtime.Tick();
        meal.Runtime.Tick();
        DungeonCharacterConsumablesSaveData completed = CloneSave(meal.Runtime.Capture());
        Require(
            completed.completedOperations.Count == 1,
            "Invalid completedAt fixture did not complete its meal operation.");
        DungeonCharacterConsumablesSaveData futureCompletedAt = CloneSave(completed);
        futureCompletedAt.completedOperations[0].completedAt =
            futureCompletedAt.timelineTime + 0.1f;
        RequireRestoreRejectedWithoutMutation(
            meal.Runtime,
            futureCompletedAt,
            "operation completedAt beyond timelineTime");

        Fixture delivery = CreateFixture(
            contaminatedMeal: false,
            mealStackState: CharacterConsumablesStackState.Stored,
            acceptsMealDelivery: true);
        delivery.Clock.Set(100f);
        delivery.Clock.Advance(0.1f);
        delivery.Runtime.Tick();
        DungeonCharacterConsumablesSaveData pendingDelivery = CloneSave(delivery.Runtime.Capture());
        Require(
            pendingDelivery.pendingMealDeliveries.Count == 1,
            "Invalid requestedAt fixture did not author an actual pending meal delivery.");
        DungeonCharacterConsumablesSaveData futureRequestedAt = CloneSave(pendingDelivery);
        futureRequestedAt.pendingMealDeliveries[0].requestedAt =
            futureRequestedAt.timelineTime + 0.1f;
        RequireRestoreRejectedWithoutMutation(
            delivery.Runtime,
            futureRequestedAt,
            "delivery requestedAt beyond timelineTime");
    }

    private static void VerifyPrephysicalMealFailureSurvivesRestoreAndBlocksReplay()
    {
        const string CancellationReason = "qa-prephysical-cancel";
        Fixture source = CreateFixture(contaminatedMeal: false);
        ConsumableOperationId operationId =
            new("consumable-operation:qa-b0-con-prephysical-cancel");
        ConsumeMealCommand command = new(
            operationId,
            ActorId,
            FacilityId,
            MealStackId);

        Require(
            !source.Runtime.TryConsumeMeal(command, out CharacterConsumablesMealResult pending)
            && pending.IsAcceptedPending,
            "Prephysical failure fixture did not begin its meal plan.");
        Require(
            source.Runtime.CancelActiveMealOperations(ActorId, CancellationReason) == 1,
            "Prephysical cancellation did not remove its active meal plan.");
        DungeonCharacterConsumablesSaveData saved = CloneSave(source.Runtime.Capture());
        Require(
            saved.activeMealPlans.Count == 0
            && saved.failedMealOperations.Count == 1
            && IsFailure(
                saved.failedMealOperations[0],
                operationId,
                CharacterConsumablesFailureCode.PhysicalConsumptionFailed,
                CancellationReason,
                recoveryPending: false)
            && source.Port.MealPhysicalCommits == 0
            && source.Port.MealEffectApplications == 0,
            "Prephysical cancellation did not persist its exact terminal failure row.");

        MutableClock restoredClock = new();
        CharacterConsumablesRuntime restored = CreateRuntime(
            source.Port,
            restoredClock,
            new BoundedOutcomePort(source.Port));
        restored.PublishRestoreCandidate(restored.BuildRestoreCandidate(saved));
        DungeonCharacterConsumablesSaveData restoredSave = restored.Capture();
        Require(
            restoredSave.failedMealOperations.Count == 1
            && IsFailure(
                restoredSave.failedMealOperations[0],
                operationId,
                CharacterConsumablesFailureCode.PhysicalConsumptionFailed,
                CancellationReason,
                recoveryPending: false),
            "Prephysical terminal row changed across JSON capture and fresh-runtime restore.");

        Require(
            !restored.TryGetMealOperationResult(
                operationId,
                out CharacterConsumablesMealResult terminal)
            && terminal.OperationId.Equals(operationId)
            && terminal.FailureCode == CharacterConsumablesFailureCode.PhysicalConsumptionFailed
            && terminal.Parameters.Contains(CancellationReason),
            "Known terminal meal failure did not return its original ID, code, and detail.");
        Require(
            !restored.TryConsumeMeal(command, out CharacterConsumablesMealResult replay)
            && replay.OperationId.Equals(operationId)
            && replay.FailureCode == CharacterConsumablesFailureCode.PhysicalConsumptionFailed
            && replay.Parameters.Contains(CancellationReason)
            && source.Port.MealPhysicalCommits == 0
            && source.Port.MealEffectApplications == 0,
            "Replaying an aborted meal regenerated work or lost its terminal result.");

        ConsumableOperationId unknownId =
            new("consumable-operation:qa-b0-con-terminal-unknown");
        Require(
            !restored.TryGetMealOperationResult(
                unknownId,
                out CharacterConsumablesMealResult unknown)
            && !unknown.OperationId.IsValid,
            "Unknown meal operation returned a terminal operation identity.");
    }

    private static void VerifyMealFailurePayloadValidationAndDurableHistory()
    {
        Fixture source = CreateFixture(contaminatedMeal: false);
        ConsumableOperationId failureId =
            new("consumable-operation:qa-b0-con-failure-validation");
        ConsumeMealCommand command = new(
            failureId,
            ActorId,
            FacilityId,
            MealStackId);
        Require(
            !source.Runtime.TryConsumeMeal(command, out CharacterConsumablesMealResult pending)
            && pending.IsAcceptedPending
            && source.Runtime.CancelActiveMealOperations(ActorId, "qa-failure-validation") == 1,
            "Failure validation fixture did not create a terminal meal row.");
        DungeonCharacterConsumablesSaveData valid = CloneSave(source.Runtime.Capture());
        Require(
            valid.failedMealOperations.Count == 1,
            "Failure validation fixture did not capture its terminal meal row.");

        DungeonCharacterConsumablesSaveData nullRow = CloneSave(valid);
        nullRow.failedMealOperations[0] = null;
        RequireRestoreRejectedWithoutMutation(source.Runtime, nullRow, "null meal failure row");

        DungeonCharacterConsumablesSaveData duplicate = CloneSave(valid);
        duplicate.failedMealOperations.Add(CloneFailure(duplicate.failedMealOperations[0]));
        RequireRestoreRejectedWithoutMutation(
            source.Runtime,
            duplicate,
            "duplicate meal failure operation ID");

        DungeonCharacterConsumablesSaveData unknownCode = CloneSave(valid);
        unknownCode.failedMealOperations[0].failureCode =
            (CharacterConsumablesFailureCode)999;
        RequireRestoreRejectedWithoutMutation(
            source.Runtime,
            unknownCode,
            "unknown meal failure code");

        DungeonCharacterConsumablesSaveData deliveryPending = CloneSave(valid);
        deliveryPending.failedMealOperations[0].failureCode =
            CharacterConsumablesFailureCode.DeliveryPending;
        RequireRestoreRejectedWithoutMutation(
            source.Runtime,
            deliveryPending,
            "delivery-pending terminal meal failure");

        DungeonCharacterConsumablesSaveData blankOperationId = CloneSave(valid);
        blankOperationId.failedMealOperations[0].operationId = string.Empty;
        RequireRestoreRejectedWithoutMutation(
            source.Runtime,
            blankOperationId,
            "blank meal failure operation ID");

        DungeonCharacterConsumablesSaveData wrongActor = CloneSave(valid);
        wrongActor.failedMealOperations[0].characterId = "character:qa-b0-con-other";
        RequireRestoreRejectedWithoutMutation(
            source.Runtime,
            wrongActor,
            "meal failure actor outside the live world");

        Fixture active = CreateFixture(contaminatedMeal: false);
        ConsumableOperationId activeId =
            new("consumable-operation:qa-b0-con-failure-overlap");
        Require(
            !active.Runtime.TryConsumeMeal(
                new ConsumeMealCommand(activeId, ActorId, FacilityId, MealStackId),
                out CharacterConsumablesMealResult activePending)
            && activePending.IsAcceptedPending,
            "Failure-overlap fixture did not begin its active meal plan.");
        DungeonCharacterConsumablesSaveData overlapping = CloneSave(active.Runtime.Capture());
        CharacterMealOperationFailureState overlap = CloneFailure(valid.failedMealOperations[0]);
        overlap.operationId = activeId.Value;
        overlap.characterId = ActorId.Value;
        overlap.facilityInstanceId = FacilityId.Value;
        overlap.recoveryPending = false;
        overlapping.failedMealOperations.Add(overlap);
        RequireRestoreRejectedWithoutMutation(
            active.Runtime,
            overlapping,
            "prephysical meal failure overlapping an active plan");

        Fixture history = CreateFixture(contaminatedMeal: false);
        ConsumableOperationId firstFailure = default;
        for (int index = 0; index < 65; index++)
        {
            ConsumableOperationId operationId = new(
                "consumable-operation:qa-b0-con-history-"
                + index.ToString("D2", CultureInfo.InvariantCulture));
            if (index == 0)
                firstFailure = operationId;
            Require(
                !history.Runtime.TryConsumeMeal(
                    new ConsumeMealCommand(operationId, ActorId, FacilityId, MealStackId),
                    out CharacterConsumablesMealResult historyPending)
                && historyPending.IsAcceptedPending
                && history.Runtime.CancelActiveMealOperations(
                    ActorId,
                    "qa-history-cancel-" + index.ToString("D2", CultureInfo.InvariantCulture))
                    == 1,
                "Meal failure history fixture did not record a distinct prephysical cancellation.");
        }
        DungeonCharacterConsumablesSaveData durableHistory = history.Runtime.Capture();
        Require(
            durableHistory.failedMealOperations.Count == 65
            && durableHistory.failedMealOperations.Exists(
                value => value != null && value.operationId == firstFailure.Value)
            && !history.Runtime.TryGetMealOperationResult(
                firstFailure,
                out CharacterConsumablesMealResult firstTerminal)
            && firstTerminal.OperationId.Equals(firstFailure),
            "Meal failure history evicted its first durable terminal row after 65 cancellations.");
    }

    internal static object VerifyMealDeliveryProbeFairness()
    {
        CharacterId a = new("character:qa-meal-prime:a"), b = new("character:qa-meal-prime:b"),
            c = new("character:qa-meal-prime:c"), d = new("character:qa-meal-prime:d");
        int cases = 0;
        Fixture New() => CreateFixture(false, mealStackState: CharacterConsumablesStackState.Stored,
            acceptsMealDelivery: true, outcomeRejects: 0);
        CharacterConsumablesActorSnapshot Actor(CharacterId id, float hunger = 0f, bool active = true) =>
            new(id, active, 100f, 100f, 50f, hunger, combatStance: false);
        void Step(Fixture fixture) { fixture.Clock.Advance(1.1f); fixture.Runtime.Tick(); }
        string[] Pending(Fixture fixture) => fixture.Runtime.Capture().pendingMealDeliveries
            .Select(row => row.characterId).OrderBy(id => id, StringComparer.Ordinal).ToArray();

        Fixture fair = New();
        fair.Port.ProbeActors = new[] { Actor(c), Actor(a), Actor(b) };
        Step(fair);
        int firstProbeActorSnapshots = fair.Port.ActorSnapshotReads;
        Require(Pending(fair).SequenceEqual(new[] { a.Value }) && fair.Port.ActorSnapshotReads == 1,
            "Meal priming did not select by ID before projecting actors.");
        var original = CloneSave(fair.Runtime.Capture()).pendingMealDeliveries.Single();
        Step(fair); Step(fair); Step(fair);
        Require(Pending(fair).SequenceEqual(new[] { a.Value, b.Value, c.Value })
            && fair.Port.MealDeliveryRequests == 3,
            "An existing delivery monopolized priming or authored a duplicate route.");
        var retained = fair.Runtime.Capture().pendingMealDeliveries.Single(row => row.characterId == a.Value);
        Require(retained.deliveryId == original.deliveryId && retained.retryAfter == original.retryAfter,
            "A round-robin revisit replaced an unexpired delivery.");
        cases++;

        var restored = CreateRuntime(fair.Port, fair.Clock, fair.Outcomes);
        restored.PublishRestoreCandidate(restored.BuildRestoreCandidate(CloneSave(fair.Runtime.Capture())));
        fair.Clock.Advance(1.1f); restored.Tick();
        Require(restored.Capture().pendingMealDeliveries.Count == 3 && fair.Port.MealDeliveryRequests == 3,
            "Fresh JSON restore and an ephemeral cursor duplicated a pending route.");
        cases++;

        foreach (var blocked in new[] { CharacterMealRouteStatus.Pending, CharacterMealRouteStatus.Unreachable })
        {
            Fixture retry = New();
            retry.Port.ProbeActors = new[] { Actor(a), Actor(b) };
            retry.Port.MealRouteForActor = id => id.Equals(a) ? blocked : CharacterMealRouteStatus.Reachable;
            Step(retry); Step(retry);
            Require(Pending(retry).SequenceEqual(new[] { b.Value }), "Blocked first actor starved the next actor.");
            retry.Port.MealRouteForActor = null;
            Step(retry);
            Require(Pending(retry).SequenceEqual(new[] { a.Value, b.Value }), "Deferred actor did not retry on its next turn.");
            cases++;
        }

        Fixture eligible = New();
        eligible.Port.ProbeActors = new[] { Actor(a, active: false), Actor(b), Actor(c, hunger: 100f), Actor(d) };
        eligible.Port.FastingActors.Add(b);
        Step(eligible);
        Require(Pending(eligible).SequenceEqual(new[] { d.Value }), "Inactive, fasting or satisfied actor was primed.");
        cases++;

        Fixture removed = New();
        removed.Port.ProbeActors = new[] { Actor(a), Actor(b), Actor(c) };
        Step(removed);
        removed.Port.ProbeActors = new[] { Actor(c), Actor(b) };
        Step(removed); Step(removed); Step(removed);
        Require(removed.Runtime.LastMealDeliveryProbeDetail.Contains("actor=" + b.Value)
            && removed.Port.MealDeliveryRequests == 3, "Removed cursor or wrap starved a remaining actor.");
        cases++;

        Fixture satisfied = New();
        satisfied.Port.ProbeActors = new[] { Actor(a, hunger: 100f), Actor(b, active: false) };
        Step(satisfied);
        Require(satisfied.Runtime.LastMealDeliveryProbeDetail == "no-hungry-actor"
            && satisfied.Port.MealDeliveryRequests == 0, "No eligible actor authored a delivery.");
        cases++;
        return new { passed = true, cases, existingDeliveryDoesNotMonopolize = true,
            blockedAndPendingRetry = true, fastingAndInactiveSkipped = true, removedCursorAndWrap = true,
            freshJsonPreservesPendingRoutes = true, firstProbeActorSnapshots,
            scope = "Controlled delivery authoring and scheduler selection; physical hauling and natural population behavior require the actual operational run." };
    }

    private static Fixture CreateFixture(
        bool contaminatedMeal,
        float hunger = 0f,
        MealServingRole mealServingRole = MealServingRole.FullMeal,
        CharacterConsumablesStackState mealStackState =
            CharacterConsumablesStackState.FacilityBuffer,
        bool acceptsMealDelivery = false,
        ICharacterRitualFastingMealPort ritualFasting = null,
        int outcomeRejects = 1,
        bool requiresHungerRecovery = false)
    {
        BoundedConsumablesPort port = new(
            contaminatedMeal,
            hunger,
            mealServingRole,
            mealStackState,
            acceptsMealDelivery,
            ritualFasting,
            requiresHungerRecovery);
        MutableClock clock = new();
        BoundedOutcomePort outcomes = new(port)
        {
            RejectsRemaining = outcomeRejects
        };
        return new Fixture(
            port,
            clock,
            outcomes,
            CreateRuntime(port, clock, outcomes));
    }

    private static CharacterConsumablesRuntime CreateRuntime(
        BoundedConsumablesPort port,
        MutableClock clock,
        BoundedOutcomePort outcomes,
        ICharacterConsumablesInventoryPort inventory = null) => new(
        port,
        inventory ?? port,
        port,
        clock,
        new FixedRandomStreams(),
        new DungeonRuntimeAggregateRootStore(),
        DefaultCharacterNeedBalanceRuntime.Instance,
        domainFacts: outcomes,
        calendar: new EditorFixedGameCalendar(1));

    private static DungeonCharacterConsumablesSaveData CloneSave(
        DungeonCharacterConsumablesSaveData source) =>
        JsonUtility.FromJson<DungeonCharacterConsumablesSaveData>(
            JsonUtility.ToJson(source));

    private static string RemoveTimelineTime(string json)
    {
        var payload = Newtonsoft.Json.Linq.JObject.Parse(json);
        payload.Remove(nameof(DungeonCharacterConsumablesSaveData.timelineTime));
        return payload.ToString(Newtonsoft.Json.Formatting.None);
    }

    private static CharacterMealOperationFailureState CloneFailure(
        CharacterMealOperationFailureState source) => new()
    {
        operationId = source?.operationId ?? string.Empty,
        characterId = source?.characterId ?? string.Empty,
        facilityInstanceId = source?.facilityInstanceId ?? string.Empty,
        failureCode = source?.failureCode ?? CharacterConsumablesFailureCode.None,
        detail = source?.detail ?? string.Empty,
        recoveryPending = source?.recoveryPending ?? false
    };

    private static bool IsFailure(
        CharacterMealOperationFailureState failure,
        ConsumableOperationId operationId,
        CharacterConsumablesFailureCode failureCode,
        string detail,
        bool recoveryPending) =>
        failure != null
        && failure.operationId == operationId.Value
        && failure.characterId == ActorId.Value
        && failure.facilityInstanceId == FacilityId.Value
        && failure.failureCode == failureCode
        && failure.detail == detail
        && failure.recoveryPending == recoveryPending;

    private static void RequireRestoreRejectedWithoutMutation(
        CharacterConsumablesRuntime runtime,
        DungeonCharacterConsumablesSaveData invalid,
        string description)
    {
        string before = JsonUtility.ToJson(runtime.Capture());
        bool rejected = false;
        try
        {
            runtime.BuildRestoreCandidate(invalid);
        }
        catch (ArgumentException)
        {
            rejected = true;
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        Require(rejected, $"Consumables restore accepted {description}.");
        Require(
            string.Equals(before, JsonUtility.ToJson(runtime.Capture()), StringComparison.Ordinal),
            $"Rejected {description} mutated the live consumables aggregate.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class Fixture
    {
        internal Fixture(
            BoundedConsumablesPort port,
            MutableClock clock,
            BoundedOutcomePort outcomes,
            CharacterConsumablesRuntime runtime)
        {
            Port = port;
            Clock = clock;
            Outcomes = outcomes;
            Runtime = runtime;
        }

        internal BoundedConsumablesPort Port { get; }
        internal MutableClock Clock { get; }
        internal BoundedOutcomePort Outcomes { get; }
        internal CharacterConsumablesRuntime Runtime { get; }
    }

    private sealed class MutableClock : IGameClock
    {
        public float DeltaTime { get; private set; }
        public float Time { get; private set; }
        public int FrameCount { get; private set; }
        public bool IsPaused => false;

        internal void Advance(float seconds)
        {
            DeltaTime = Mathf.Max(0f, seconds);
            Time += DeltaTime;
            FrameCount++;
        }

        internal void Set(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            DeltaTime = 0f;
            Time = seconds;
            FrameCount++;
        }
    }

    private sealed class FixedRandomStreams : IRandomStreamProvider
    {
        private readonly FixedRandomStream stream = new();

        public int RootSeed => 1;
        public IRandomStream Get(string streamId) => stream;
        public void Reseed(int rootSeed) { }
        public IReadOnlyList<RandomStreamStateSnapshot> CaptureStates() =>
            Array.Empty<RandomStreamStateSnapshot>();
        public RandomStreamRestoreCandidate BuildRestoreStates(
            int rootSeed,
            IEnumerable<RandomStreamStateSnapshot> snapshots) =>
            throw new NotSupportedException();
        public void RestoreStates(RandomStreamRestoreCandidate candidate) =>
            throw new NotSupportedException();
        public void RestoreStates(
            int rootSeed,
            IEnumerable<RandomStreamStateSnapshot> snapshots) =>
            throw new NotSupportedException();
    }

    private sealed class FixedRandomStream : IRandomStream
    {
        public ulong State => 1UL;
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        public float NextFloat() => 0f;
        public bool Chance(float probability) => probability > 0f;
        public void Restore(ulong state) { }
    }

    private sealed class BoundedOutcomePort :
        IDomainFactPublisher,
        IDomainFactRecoveryPublisher
    {
        private readonly BoundedConsumablesPort port;
        private readonly DomainFactDispatcher dispatcher = new();
        private readonly BoundedCommitGroup commits;

        internal BoundedOutcomePort(BoundedConsumablesPort port)
        {
            this.port = port ?? throw new ArgumentNullException(nameof(port));
            commits = new BoundedCommitGroup(this);
            Subscribe<CharacterMealConsumedFact>(
                "fixture:bounded-consumables-meal",
                "meal",
                fact => fact.OperationId.Value);
            Subscribe<CharacterSubstanceConsumedFact>(
                "fixture:bounded-consumables-substance",
                "substance",
                fact => fact.OperationId.Value);
            Subscribe<CharacterDetoxAppliedFact>(
                "fixture:bounded-consumables-detox",
                "detox",
                fact => fact.OperationId.Value);
            Subscribe<CharacterPrimitiveMealCompletedFact>(
                "fixture:bounded-consumables-primitive-meal",
                "primitive-meal",
                fact => fact.OperationId.Value);
        }

        internal int RejectsRemaining { get; set; }
        internal bool OmitAcceptedResultKey { get; set; }
        internal int ParentCommitAttempts { get; private set; }
        internal bool AllParentsObservedEffects { get; private set; } = true;

        public bool TryReserve<TFact>(
            in TFact proposed,
            out DomainFactLease lease,
            out string failure) => dispatcher.TryReserve(
            proposed,
            out lease,
            out failure);

        public DomainFactDelivery Publish<TFact>(
            in DomainFactLease lease,
            in TFact actual) => dispatcher.Publish(lease, actual);

        public bool PublishBatch(
            IReadOnlyList<DomainFactEmission> facts,
            DomainFactDelivery[] results,
            out string failure) => dispatcher.PublishBatch(
            facts,
            results,
            out failure);

        public DomainFactDelivery Replay<TFact>(in TFact fact) =>
            dispatcher.Replay(fact);

        public bool ReplayBatch(
            IReadOnlyList<DomainFactReplay> facts,
            DomainFactDelivery[] results,
            out string failure) => dispatcher.ReplayBatch(
            facts,
            results,
            out failure);

        public void Cancel(in DomainFactLease lease) => dispatcher.Cancel(lease);

        private void Subscribe<TFact>(
            string observerId,
            string kind,
            Func<TFact, string> operationId) => dispatcher.Subscribe(
            observerId,
            new BoundedObserver<TFact>(this, kind, operationId));

        private string PublicationKey(string kind, string operationId) =>
            OmitAcceptedResultKey
                ? string.Empty
                : new GameplayResultKey(
                    "qa-bounded-consumables:" + kind,
                    new GameplayOperationId(operationId),
                    1L,
                    0).ToString();

        private sealed class BoundedObserver<TFact> :
            IDurableDomainFactObserver<TFact>,
            IDurableDomainFactRecoveryObserver<TFact>
        {
            private readonly BoundedOutcomePort owner;
            private readonly string kind;
            private readonly Func<TFact, string> operationId;

            internal BoundedObserver(
                BoundedOutcomePort owner,
                string kind,
                Func<TFact, string> operationId)
            {
                this.owner = owner;
                this.kind = kind;
                this.operationId = operationId;
            }

            public bool TryReserve(
                in TFact proposed,
                out object reservation,
                out string failure)
            {
                string operation = operationId(proposed);
                if (string.IsNullOrWhiteSpace(operation))
                {
                    reservation = null;
                    failure = "qa-consumption-operation-id-missing";
                    return false;
                }
                reservation = new Reservation(
                    operation,
                    owner.PublicationKey(kind, operation));
                failure = string.Empty;
                return true;
            }

            public bool TryPrepare(
                in TFact actual,
                object reservation,
                out IDomainFactPreparedPublication prepared,
                out string failure)
            {
                if (reservation is not Reservation value
                    || !string.Equals(
                        value.OperationId,
                        operationId(actual),
                        StringComparison.Ordinal))
                {
                    prepared = null;
                    failure = "qa-consumption-reservation-mismatch";
                    return false;
                }
                prepared = new Publication(
                    owner.commits,
                    value.PublicationKey,
                    value.OperationId,
                    isReplay: false);
                failure = string.Empty;
                return true;
            }

            public DomainFactDelivery Replay(in TFact fact) =>
                DomainFactDelivery.Reject(
                    "qa-consumption-replay-requires-publication-key");

            public bool TryPrepareReplay(
                string publicationKey,
                in TFact fact,
                out IDomainFactPreparedPublication prepared,
                out string failure)
            {
                string operation = operationId(fact);
                if (string.IsNullOrWhiteSpace(publicationKey)
                    || string.IsNullOrWhiteSpace(operation)
                    || !string.Equals(
                        publicationKey,
                        owner.PublicationKey(kind, operation),
                        StringComparison.Ordinal))
                {
                    prepared = null;
                    failure = "qa-consumption-replay-identity-invalid";
                    return false;
                }
                prepared = new Publication(
                    owner.commits,
                    publicationKey,
                    operation,
                    isReplay: true);
                failure = string.Empty;
                return true;
            }

            public void Cancel(object reservation) { }
        }

        private sealed class Reservation : IDomainFactReservedIdentity
        {
            internal Reservation(string operationId, string publicationKey)
            {
                OperationId = operationId;
                PublicationKey = publicationKey;
            }

            internal string OperationId { get; }
            public string PublicationKey { get; }
        }

        private sealed class Publication :
            IDomainFactPreparedPublication,
            IDomainFactPreparedIdentity
        {
            internal Publication(
                BoundedCommitGroup commits,
                string operationKey,
                string operationId,
                bool isReplay)
            {
                CommitGroup = commits;
                OperationKey = operationKey;
                OperationId = operationId;
                IsReplay = isReplay;
            }

            public IDomainFactCommitGroup CommitGroup { get; }
            public string OperationKey { get; }
            public long OwnerRevision => 1L;
            public bool IsReplay { get; }
            internal string OperationId { get; }
            public void Cancel() { }
        }

        private sealed class BoundedCommitGroup : IDomainFactCommitGroup
        {
            private readonly BoundedOutcomePort owner;

            internal BoundedCommitGroup(BoundedOutcomePort owner) =>
                this.owner = owner;

            public bool Commit(
                IReadOnlyList<IDomainFactPreparedPublication> publications,
                DomainFactDelivery[] results,
                out string failure)
            {
                owner.ParentCommitAttempts++;
                Publication[] bounded = publications
                    .Cast<Publication>()
                    .ToArray();
                if (bounded.Any(value =>
                        !owner.port.HasAppliedEffect(value.OperationId)))
                {
                    owner.AllParentsObservedEffects = false;
                }
                if (owner.RejectsRemaining > 0)
                {
                    owner.RejectsRemaining--;
                    failure = "qa-parent-rejected";
                    for (int index = 0; index < results.Length; index++)
                        results[index] = DomainFactDelivery.Reject(failure);
                    return false;
                }
                failure = string.Empty;
                for (int index = 0; index < results.Length; index++)
                {
                    results[index] = new DomainFactDelivery(
                        DomainFactDeliveryPhase.Delivered,
                        bounded[index].OperationKey,
                        bounded[index].OperationKey,
                        string.Empty,
                        "qa-parent-accepted");
                }
                return true;
            }
        }
    }

    private sealed class BoundedConsumablesPort :
        ICharacterConsumablesWorldPort,
        ICharacterConsumablesInventoryPort,
        ICharacterConsumablesEventPort,
        ICharacterConsumablesEffectTransactionPort,
        ICharacterRitualFastingMealPort
    {
        private readonly CharacterConsumablesMealDefinitionSnapshot meal;
        private readonly CharacterConsumablesSubstanceDefinitionSnapshot substance;
        private readonly List<CharacterConsumablesStackSnapshot> stacks;
        private readonly float hunger;
        private readonly bool requiresHungerRecovery;
        private readonly bool acceptsMealDelivery;
        private readonly ICharacterRitualFastingMealPort ritualFasting;
        private readonly Dictionary<string, ItemStackId> mealStacksByLease =
            new(StringComparer.Ordinal);
        private readonly Dictionary<string, CharacterMealPhysicalCommitSnapshot>
            pendingMeals = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CharacterSubstancePhysicalCommitSnapshot>
            pendingSubstances = new(StringComparer.Ordinal);
        private readonly HashSet<string> appliedOperationIds =
            new(StringComparer.Ordinal);

        internal BoundedConsumablesPort(
            bool contaminatedMeal,
            float hunger = 0f,
            MealServingRole mealServingRole = MealServingRole.FullMeal,
            CharacterConsumablesStackState mealStackState =
                CharacterConsumablesStackState.FacilityBuffer,
            bool acceptsMealDelivery = false,
            ICharacterRitualFastingMealPort ritualFasting = null,
            bool requiresHungerRecovery = false)
        {
            this.hunger = hunger;
            this.requiresHungerRecovery = requiresHungerRecovery;
            this.acceptsMealDelivery = acceptsMealDelivery;
            this.ritualFasting = ritualFasting;
            meal = new CharacterConsumablesMealDefinitionSnapshot(
                MealId,
                "QA B0 meal",
                MealDietClass.Vegan,
                MealQualityTier.Simple,
                nutrition: 30f,
                mood: 4f,
                unitPrice: 1,
                forbiddenIngredient: false,
                sweet: false,
                salted: false,
                servingRole: mealServingRole);
            substance = new CharacterConsumablesSubstanceDefinitionSnapshot(
                SubstanceId,
                new SubstanceDefinitionView(
                    "substance:qa-b0-con",
                    SubstanceId.Value,
                    "QA B0 substance",
                    SubstanceUseClass.Medicine,
                    addictionChance: 0f,
                    overdoseChance: 1f,
                    toleranceGain: 10f,
                    withdrawalPerHour: 0f,
                    moodEffect: 8f,
                    workSpeedEffect: 0f,
                    combatEffect: 0f,
                    fatigueAccumulationReduction: 0f,
                    researchSpeedEffect: 0f,
                    suppressesPerceivedPain: false,
                    durationSeconds: 60f,
                    requiredResearchId: string.Empty));
            stacks = new List<CharacterConsumablesStackSnapshot>
            {
                new CharacterConsumablesStackSnapshot(
                    MealStackId,
                    MealId,
                    quantity: 1,
                    mealStackState,
                    mealStackState == CharacterConsumablesStackState.FacilityBuffer
                        ? CharacterConsumablesRuntime.GetMealDestinationId(
                            FacilityId,
                            MealId)
                        : "storage:qa-b0-con-meal",
                    forbidden: false,
                    reservedQuantity: 0,
                    contamination: contaminatedMeal ? 1f : 0f,
                    freshness01: 1f,
                    remainingFreshnessSeconds: 60f,
                    preserved: false),
                new CharacterConsumablesStackSnapshot(
                    SubstanceStackId,
                    SubstanceId,
                    quantity: 1,
                    CharacterConsumablesStackState.Carried,
                    ActorId.Value,
                    forbidden: false,
                    reservedQuantity: 0,
                    contamination: 0f,
                    freshness01: 1f,
                    remainingFreshnessSeconds: 60f,
                    preserved: false)
            };
        }

        internal int MealPhysicalCommits { get; private set; }
        internal int SubstancePhysicalCommits { get; private set; }
        internal int MealEffectApplications { get; private set; }
        internal int SubstanceEffectApplications { get; private set; }
        internal int MealAcknowledgements { get; private set; }
        internal int SubstanceAcknowledgements { get; private set; }
        internal float Health { get; set; } = 100f;
        internal float MealHungerRecovered { get; private set; }
        internal float SubstanceMoodApplied { get; private set; }
        internal float SubstanceDamageApplied { get; private set; }
        internal int RitualMealNotifications { get; private set; }
        internal bool IsFasting { get; set; }
        internal Dictionary<ConsumableItemDefinitionId, CharacterConsumablesMealDefinitionSnapshot> ChoiceMeals;
        internal List<CharacterConsumablesStackSnapshot> ChoiceStacks;
        internal Func<ConsumableItemDefinitionId, CharacterCultureMealPreference> ChoicePreference;
        internal Func<IReadOnlyCollection<string>, float> ChoiceUtility;
        internal float? ChoiceSpoilageDetection;
        internal float? ChoiceBaseMood;
        internal CharacterCultureMealPreference MealPreference { get; set; }
        internal BuildingInstanceId MealFacilityId { get; set; } = FacilityId;
        internal Vector2Int MealFacilityPosition { get; set; }
        internal CharacterMealRouteStatus MealRouteStatus { get; set; } = CharacterMealRouteStatus.Reachable;
        internal int MealRouteReads { get; private set; }
        internal void SetFieldMealStack(CharacterConsumablesStackSnapshot stack) => stacks[0] = stack;
        internal void SetSubstanceStack(CharacterConsumablesStackSnapshot stack) => stacks[1] = stack;
        internal bool HasAppliedEffect(string operationId) =>
            appliedOperationIds.Contains(operationId ?? string.Empty);

        internal IReadOnlyList<CharacterConsumablesActorSnapshot> ProbeActors { get; set; }
        internal Func<CharacterId, CharacterMealRouteStatus> MealRouteForActor { get; set; }
        internal HashSet<CharacterId> FastingActors { get; } = new();
        internal int ActorSnapshotReads { get; private set; }
        internal int MealDeliveryRequests { get; private set; }

        public IReadOnlyList<CharacterId> CharacterIds => ProbeActors == null ? new[] { ActorId }
            : ProbeActors.Select(actor => actor.Id).ToArray();
        public IReadOnlyList<BuildingInstanceId> FacilityIds => new[] { MealFacilityId };

        public bool IsRitualFasting(CharacterId characterId) =>
            IsFasting || FastingActors.Contains(characterId) || ritualFasting?.IsRitualFasting(characterId) == true;

        public bool RecordMealConsumed(
            CharacterId characterId,
            bool directPlayerOrder,
            CharacterMealConsumedFact meal,
            string mealResultKey,
            out string failureReason)
        {
            RitualMealNotifications++;
            failureReason = string.Empty;
            return ritualFasting == null || ritualFasting.RecordMealConsumed(
                characterId, directPlayerOrder, meal, mealResultKey, out failureReason);
        }

        public bool TryGetActor(
            CharacterId id,
            out CharacterConsumablesActorSnapshot actor)
        {
            ActorSnapshotReads++;
            if (ProbeActors != null)
            {
                actor = ProbeActors.FirstOrDefault(value => value.Id.Equals(id));
                return actor.Id.IsValid;
            }
            actor = id.Equals(ActorId)
                ? new CharacterConsumablesActorSnapshot(
                    ActorId,
                    active: true,
                    health: Health,
                    maxHealth: 100f,
                    mood: 0f,
                    hunger: hunger,
                    combatStance: false,
                    requiresHungerRecovery: requiresHungerRecovery)
                : default;
            return actor.Id.IsValid;
        }

        public bool TryGetFacility(
            BuildingInstanceId id,
            out CharacterConsumablesFacilitySnapshot facility)
        {
            facility = id.Equals(MealFacilityId)
                ? new CharacterConsumablesFacilitySnapshot(
                    MealFacilityId,
                    mealFacility: true,
                    recreationalSubstanceFacility: false,
                    MealFacilityPosition)
                : default;
            return facility.Id.IsValid;
        }

        public CharacterCultureMealPreference GetCultureMealPreference(
            CharacterId characterId,
            ConsumableItemDefinitionId itemId) =>
            ChoicePreference?.Invoke(itemId) ?? MealPreference;

        public CharacterMealRouteStatus GetMealRouteStatus(CharacterId characterId, Vector2Int from,
            Vector2Int to, out float travelSeconds)
        {
            MealRouteReads++;
            travelSeconds = Mathf.Abs(from.x - to.x) + Mathf.Abs(from.y - to.y);
            return MealRouteForActor?.Invoke(characterId) ?? MealRouteStatus;
        }

        public float ProjectGameplayEffect(
            CharacterId characterId,
            string targetId,
            float baseValue) => targetId == "food:spoilage-detection" && ChoiceSpoilageDetection.HasValue
                ? ChoiceSpoilageDetection.Value : baseValue;

        public float GetBehaviorUtilityMultiplier(
            CharacterId characterId,
            IReadOnlyCollection<string> semanticTags) => ChoiceUtility?.Invoke(semanticTags) ?? 1f;

        public float GetBaseMoodForMealChoice(CharacterId characterId) => ChoiceBaseMood ?? 50f;

        public bool TryReserveMealFacilitySlot(
            ConsumableOperationId operationId,
            CharacterId characterId,
            BuildingInstanceId facilityId) => true;

        public void ReleaseMealFacilitySlot(
            ConsumableOperationId operationId,
            BuildingInstanceId facilityId) { }

        public void RecoverHunger(CharacterId id, float amount) =>
            MealHungerRecovered += amount;

        public void ApplyMood(
            CharacterId id,
            string sourceId,
            string label,
            float value,
            float durationSeconds) => SubstanceMoodApplied += value;

        public void ApplyDamage(CharacterId id, float amount, string reason) =>
            SubstanceDamageApplied += amount;

        public void RecordNeedNarrative(
            CharacterId id,
            string factId,
            string subjectId,
            string outcome,
            float value) { }

        public bool TryApplyMealEffects(
            in CharacterMealEffectCommand command,
            out CharacterConsumablesEffectEvidence evidence,
            out string failureReason)
        {
            MealEffectApplications++;
            MealHungerRecovered += command.Nutrition;
            appliedOperationIds.Add(command.OperationId.Value);
            evidence = new CharacterConsumablesEffectEvidence(
                0f,
                MealHungerRecovered,
                100f,
                command.ApplyContaminationDamage ? 97f : 100f,
                0f,
                command.Mood);
            failureReason = string.Empty;
            return true;
        }

        public bool TryApplySubstanceEffects(
            in CharacterSubstanceEffectCommand command,
            out string failureReason)
        {
            SubstanceEffectApplications++;
            SubstanceMoodApplied += command.Mood;
            if (command.Overdosed)
                SubstanceDamageApplied += command.OverdoseDamage;
            appliedOperationIds.Add(command.OperationId.Value);
            failureReason = string.Empty;
            return true;
        }

        public IReadOnlyList<CharacterConsumablesStackSnapshot> GetAllStacks() =>
            ChoiceStacks ?? stacks;

        public IReadOnlyList<CharacterConsumablesSubstanceDefinitionSnapshot>
            GetSubstances() => new[] { substance };

        public bool TryGetMeal(
            ConsumableItemDefinitionId id,
            out CharacterConsumablesMealDefinitionSnapshot value)
        {
            if (ChoiceMeals != null) return ChoiceMeals.TryGetValue(id, out value);
            value = id.Equals(MealId) ? meal : default;
            return value.Id.IsValid;
        }

        public bool TryResolveSubstance(
            string substanceOrItemId,
            out CharacterConsumablesSubstanceDefinitionSnapshot value)
        {
            value = string.Equals(
                    substanceOrItemId,
                    SubstanceId.Value,
                    StringComparison.Ordinal)
                || string.Equals(
                    substanceOrItemId,
                    substance.Definition.SubstanceId,
                    StringComparison.Ordinal)
                ? substance
                : default;
            return value.Id.IsValid;
        }

        public bool TryResolveSubstance(
            ConsumableItemDefinitionId id,
            out CharacterConsumablesSubstanceDefinitionSnapshot value)
        {
            value = id.Equals(SubstanceId) ? substance : default;
            return value.Id.IsValid;
        }

        public bool TryConsume(ItemStackId stackId, int quantity) => true;

        public bool TryReserveMealQuantity(
            ConsumableOperationId operationId,
            CharacterId characterId,
            BuildingInstanceId facilityId,
            ItemStackId stackId,
            out string leaseId)
        {
            leaseId = "lease:" + operationId.Value;
            mealStacksByLease[leaseId] = stackId;
            return true;
        }

        public bool RevalidateMealQuantity(string leaseId, ItemStackId stackId) =>
            mealStacksByLease.TryGetValue(leaseId, out ItemStackId reserved)
            && reserved.Equals(stackId);

        public bool TryRebindMealQuantityLease(
            ConsumableOperationId operationId,
            out string leaseId,
            out ItemStackId stackId)
        {
            leaseId = "lease:" + operationId.Value;
            return mealStacksByLease.TryGetValue(leaseId, out stackId);
        }

        public bool TryResolveMealQuantityStack(
            string leaseId,
            out ItemStackId stackId) =>
            mealStacksByLease.TryGetValue(leaseId, out stackId);

        public bool TryCommitReservedMealQuantityPending(
            ConsumableOperationId operationId,
            string leaseId,
            int quantity,
            out CharacterMealPhysicalCommitSnapshot commit,
            out string failureReason)
        {
            if (!mealStacksByLease.TryGetValue(leaseId, out ItemStackId stackId))
            {
                commit = default;
                failureReason = "qa-meal-lease-missing";
                return false;
            }
            MealPhysicalCommits++;
            commit = new CharacterMealPhysicalCommitSnapshot(
                operationId.Value,
                CharacterConsumablesRuntime.MealPhysicalSinkReason,
                "physical-batch-disposition:qa-meal:"
                    + operationId.Value,
                new[] { stackId.Value },
                quantity,
                inputMassGrams: 100L);
            pendingMeals[operationId.Value] = commit;
            failureReason = string.Empty;
            return true;
        }

        public bool TryGetPendingMealConsumption(
            ConsumableOperationId operationId,
            out CharacterMealPhysicalCommitSnapshot commit) =>
            pendingMeals.TryGetValue(operationId.Value, out commit);

        public bool TryAcknowledgeMealConsumption(
            string commitId,
            out string failureReason)
        {
            string acknowledgedOperationId = string.Empty;
            foreach (KeyValuePair<string, CharacterMealPhysicalCommitSnapshot> pair
                     in pendingMeals)
            {
                if (!string.Equals(pair.Value.CommitId, commitId, StringComparison.Ordinal))
                    continue;
                acknowledgedOperationId = pair.Key;
                break;
            }
            if (!string.IsNullOrWhiteSpace(acknowledgedOperationId))
            {
                pendingMeals.Remove(acknowledgedOperationId);
                MealAcknowledgements++;
                failureReason = string.Empty;
                return true;
            }
            failureReason = "qa-meal-commit-missing";
            return false;
        }

        public bool TryCommitSubstanceConsumptionPending(
            ConsumableOperationId operationId,
            CharacterId characterId,
            ItemStackId stackId,
            out CharacterSubstancePhysicalCommitSnapshot commit,
            out string failureReason)
        {
            SubstancePhysicalCommits++;
            commit = new CharacterSubstancePhysicalCommitSnapshot(
                operationId.Value,
                CharacterConsumablesRuntime.SubstancePhysicalSinkReason,
                "physical-batch-disposition:qa-substance:"
                    + operationId.Value,
                new[] { stackId.Value },
                quantity: 1,
                inputMassGrams: 10L);
            pendingSubstances[operationId.Value] = commit;
            failureReason = string.Empty;
            return true;
        }

        public bool TryGetPendingSubstanceConsumption(
            ConsumableOperationId operationId,
            out CharacterSubstancePhysicalCommitSnapshot commit) =>
            pendingSubstances.TryGetValue(operationId.Value, out commit);

        public bool TryAcknowledgeSubstanceConsumption(
            string commitId,
            out string failureReason)
        {
            string acknowledgedOperationId = string.Empty;
            foreach (KeyValuePair<string, CharacterSubstancePhysicalCommitSnapshot>
                     pair in pendingSubstances)
            {
                if (!string.Equals(pair.Value.CommitId, commitId, StringComparison.Ordinal))
                    continue;
                acknowledgedOperationId = pair.Key;
                break;
            }
            if (!string.IsNullOrWhiteSpace(acknowledgedOperationId))
            {
                pendingSubstances.Remove(acknowledgedOperationId);
                SubstanceAcknowledgements++;
                failureReason = string.Empty;
                return true;
            }
            failureReason = "qa-substance-commit-missing";
            return false;
        }

        public bool TryRequestDelivery(
            ConsumableItemDefinitionId itemId,
            int quantity,
            Vector2Int position,
            string destinationId,
            out int requested,
            out string failureReason)
        {
            if (acceptsMealDelivery && itemId.Equals(MealId) && quantity == 1)
            {
                MealDeliveryRequests++;
                requested = 1;
                failureReason = string.Empty;
                return true;
            }
            requested = 0;
            failureReason = "qa-delivery-not-required";
            return false;
        }

        public void Publish(CharacterConsumablesMealConsumedEvent consumedEvent) { }
    }
}
#endif
