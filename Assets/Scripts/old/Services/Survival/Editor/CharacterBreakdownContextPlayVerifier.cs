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

internal static class CharacterBreakdownContextPlayVerifier
{
    internal static IEnumerator Run(IObjectResolver services, string output, Grid grid,
        CharacterActor actor, CharacterActor helper)
    {
        var runtime = (CharacterDeprivationRuntime)services.Resolve<ICharacterDeprivationRuntime>();
        var items = services.Resolve<IWorldItemStackRuntime>();
        var water = (WorldWaterRuntime)services.Resolve<IWorldWaterQuery>();
        var filth = services.Resolve<IWorldFilthQuery>();
        var world = services.Resolve<ICharacterAiWorldRegistry>();
        var speed = services.Resolve<IGameSpeedController>();
        var clock = services.Resolve<IGameClock>();
        var rows = new List<object>();
        var completed = new List<CharacterBreakdownVariant>();
        var original = items.GetAllStacks().Select(value => (value.StackId, value.Forbidden)).ToArray();
        string stage = "setup";
        bool passed = false;
        bool remainingOnly = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_BREAKDOWN_REMAINING") == "1";
        bool comfortOnly = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_BREAKDOWN_COMFORT_ONLY") == "1";
        Vector2Int place = grid.SearchPath(actor.GetNowXY()).GetReachablePositions()
            .Where(grid.IsWalkable).Where(cell => !items.GetStacksAt(cell, true).Any())
            .OrderByDescending(cell => Mathf.Abs(cell.x - helper.GetNowXY().x)).First();
        var needs = new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST, CharacterCondition.SLEEP,
            CharacterCondition.EXCRETION, CharacterCondition.HYGIENE, CharacterCondition.FUN };
        void Need(CharacterCondition condition, float amount) => actor.ChangesStat(condition, amount - actor.stats[condition]);
        void Reset()
        {
            speed.SetPaused(true);
            runtime.DebugClearBreakdown(actor);
            actor.Brain.StopCurrentActionForReplan("context-case-boundary");
            actor.SetAiPaused(true);
            helper.SetAiPaused(true);
            foreach (var need in needs) Need(need, 100f);
            actor.Stats.RemoveMoodFactor("qa:variant:mood");
            actor.Stats.RemoveMoodFactor("survival:calmed");
            actor.Stats.RemoveMoodFactor("survival:public-accident");
            actor.transform.position = grid.GetWorldPos(place);
            foreach (var dirt in filth.GetAll().ToArray())
                Require(filth.Clean(dirt.FilthId, dirt.RequiredCleaningWork, out _), "Cannot clean preceding controlled fixture.");
        }
        void Mood(float target) => actor.ApplyMoodFactor("qa:variant:mood", "Controlled starting mood",
            target - actor.Stats.Mood, 10000f, 1);
        void Spawn(string id, int amount, Vector2Int position, string destination = "")
        { Require(items.SpawnItemAt(id, amount, position, destination.Length == 0 ? WorldItemStackState.Loose : WorldItemStackState.FacilityBuffer,
            destination, out int added) && added == amount, "Cannot prepare finite actual stock: " + id); }
        Facility Venue(FacilityRole role) => world.Buildings.OfType<Facility>()
            .Where(value => value != null && !value.IsGridDestroyed && value.SupportsFacilityRole(role))
            .OrderBy(value => Mathf.Abs(value.centerPos.x - place.x) + Mathf.Abs(value.centerPos.y - place.y)).First();
        Vector2Int Stand(Facility facility) => grid.SearchPath(actor.GetNowXY()).GetReachablePositions()
            .Where(grid.IsWalkable).OrderBy(value => Mathf.Abs(value.x - facility.centerPos.x) + Mathf.Abs(value.y - facility.centerPos.y)).First();
        void SetPlace(Vector2Int value) { place = value; actor.transform.position = grid.GetWorldPos(value); }
        void Save() => File.WriteAllText(Path.Combine(output, "breakdown-context-variants.json"),
            JsonConvert.SerializeObject(new { passed, stage, remainingOnly, comfortOnly, completed = completed.Select(value => value.ToString()).ToArray(), rows,
                scope = "Actual GameplayScene sources, finite physical facility water buffers, admission/use, filth cleaning, movement and social commands. Initial needs, mood, position, trust and episode selection are controlled. Independent context variants; no natural300, whole-world restore, rendered FPS or inference claim." }, Formatting.Indented));
        void Record(CharacterBreakdownVariant variant, object result)
        { completed.Add(variant); rows.Add(new { variant = variant.ToString(), result }); Save(); }
        void Start(CharacterBreakdownVariant variant)
        {
            actor.SetAiPaused(false);
            Require(runtime.DebugSelectBreakdownVariant(actor, variant), "Cannot select " + variant);
            Require(runtime.TryRunActiveBreakdown(actor, out _), "Cannot dispatch " + variant);
            speed.SetSpeed(4); speed.SetPaused(false);
        }
        IEnumerator Wait(Func<bool> until, double seconds = 50d)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!until() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            speed.SetPaused(true);
            runtime.TryGetSnapshot(actor, out var snapshot);
            Require(until(), "Timed out: " + stage + "; episode=" + JsonConvert.SerializeObject(snapshot.Breakdown)
                + "; brain=" + actor.Brain.GetDebugSummary(4));
        }
        IEnumerator End(double seconds = 50d) => Wait(() => !runtime.HasActiveBreakdown(actor), seconds);
        try
        {
            if (!remainingOnly && !comfortOnly) CharacterConsumablesEffectPublicationDebugScenarios.VerifyFieldMealPendingOperationSurvivesRestore();
            foreach (var row in original) Require(items.SetForbidden(row.StackId, true), "Cannot isolate old stock.");
            if (!remainingOnly && !comfortOnly)
            {
            Reset(); stage = "impulsive-nearest-foul-water"; Need(CharacterCondition.THIRST, 0f);
            Require(water.DebugCreateSource(place, WorldWaterQuality.Foul, 16f, GridCellTerrainType.ShallowWater, out string near), "No near source.");
            Vector2Int farPlace = grid.SearchPath(place).GetReachablePositions().Where(grid.IsWalkable)
                .Where(value => value.y == place.y && Mathf.Abs(value.x - place.x) >= 4)
                .OrderBy(value => Mathf.Abs(value.x - place.x)).First();
            Require(water.DebugCreateSource(farPlace, WorldWaterQuality.Clean, 16f, GridCellTerrainType.ShallowWater, out string far), "No far source.");
            Start(CharacterBreakdownVariant.ImpulsiveDrink); yield return End();
            water.TryGetSource(near, out var nearAfter); water.TryGetSource(far, out var farAfter);
            runtime.TryGetSnapshot(actor, out var dirtyDrink);
            Require(nearAfter.Remaining < 16f && farAfter.Remaining == 16f && actor.stats[CharacterCondition.THIRST] >= 30f,
                "Impulsive drink did not use the nearest actual foul source.");
            Record(CharacterBreakdownVariant.ImpulsiveDrink, new { nearAfter.Remaining, untouchedClean = farAfter.Remaining, dirtyDrink.InfectionBurden });

            Reset(); stage = "source-attachment-after-real-drink"; Need(CharacterCondition.THIRST, 0f);
            Require(water.DebugSetSource(near, WorldWaterQuality.Clean, 16f, 16f), "Cannot refill near source.");
            float attachmentStart = clock.Time;
            Start(CharacterBreakdownVariant.WaterSourceAttachment); yield return End();
            water.TryGetSource(near, out nearAfter);
            Require(clock.Time - attachmentStart >= 29f && nearAfter.Remaining < 16f
                && Mathf.Abs(actor.GetNowXY().x - place.x) + Mathf.Abs(actor.GetNowXY().y - place.y) <= 1,
                "Source attachment did not remain at the actual supplied source.");
            Record(CharacterBreakdownVariant.WaterSourceAttachment, new { gameSeconds = clock.Time - attachmentStart, nearAfter.Remaining });

            Reset(); stage = "empty-source-panic-and-real-alternative"; Need(CharacterCondition.THIRST, 0f);
            Require(water.DebugSetSource(near, WorldWaterQuality.Clean, 16f, 0f)
                && water.DebugSetSource(far, WorldWaterQuality.Clean, 16f, 16f), "Cannot prepare source change.");
            Start(CharacterBreakdownVariant.WaterSearchPanic); yield return End();
            water.TryGetSource(far, out farAfter);
            Require(farAfter.Remaining < 16f && actor.stats[CharacterCondition.THIRST] >= 30f,
                "Panic did not find and consume actual alternative water.");
            Record(CharacterBreakdownVariant.WaterSearchPanic, new { farAfter.Remaining, position = actor.GetNowXY() });

            Reset(); stage = "meal-protest-unmet-then-physical-food"; Need(CharacterCondition.HUNGER, 0f);
            foreach (var stack in items.GetAllStacks().Where(value => value.ItemId.StartsWith("food:", StringComparison.Ordinal)).ToArray())
                items.SetForbidden(stack.StackId, true);
            Facility dining = Venue(FacilityRole.Meal); SetPlace(Stand(dining));
            Start(CharacterBreakdownVariant.MealProtest);
            float protestStart = clock.Time;
            yield return Wait(() => clock.Time >= protestStart + 12f);
            Require(runtime.HasActiveBreakdown(actor) && actor.stats[CharacterCondition.HUNGER] == 0f,
                "Protest created food or recovered hunger without supply.");
            Spawn("food:preserved-ration", 4, place);
            speed.SetPaused(false); yield return End();
            Require(actor.stats[CharacterCondition.HUNGER] >= 30f, "Protest did not lead to an actual meal.");
            Record(CharacterBreakdownVariant.MealProtest, new { unmetBeforeSupply = true, hunger = actor.stats[CharacterCondition.HUNGER] });

            Reset(); stage = "bed-fixation-actual-occupancy"; Need(CharacterCondition.SLEEP, 0f);
            Facility bed = Venue(FacilityRole.Rest); SetPlace(Stand(bed));
            bool bedUse = false; float observedServiceSeconds = 0f;
            Start(CharacterBreakdownVariant.BedFixation);
            double bedDeadline = Time.realtimeSinceStartupAsDouble + 70d;
            while (runtime.HasActiveBreakdown(actor) && Time.realtimeSinceStartupAsDouble < bedDeadline)
            {
                foreach (var facility in world.Buildings.OfType<Facility>())
                {
                    var use = facility.FindActiveUse(actor.Identity.PersistentId);
                    if (use?.IsExternalBreakdownUse == true)
                    { bedUse = true; observedServiceSeconds = Mathf.Max(observedServiceSeconds, use.serviceSeconds);
                        Require(use.externalVariant == (int)CharacterBreakdownVariant.BedFixation, "Facility owner variant mismatch."); }
                }
                yield return null;
            }
            speed.SetPaused(true);
            Require(!runtime.HasActiveBreakdown(actor) && bedUse && actor.stats[CharacterCondition.SLEEP] >= 30f,
                "Bed fixation did not complete real facility use.");
            Record(CharacterBreakdownVariant.BedFixation, new { bedUse, observedServiceSeconds, sleep = actor.stats[CharacterCondition.SLEEP] });

            Reset(); stage = "hypervigilant-actual-interruption"; Need(CharacterCondition.SLEEP, 0f);
            bed = Venue(FacilityRole.Rest); SetPlace(Stand(bed));
            CharacterActor[] crowd = world.Characters.Where(value => value != null && value != actor && !value.IsDead).Take(2).ToArray();
            Require(crowd.Length == 2, "Noise test needs two actual nearby residents.");
            var crowdPositions = crowd.Select(value => value.transform.position).ToArray();
            for (int index = 0; index < crowd.Length; index++) crowd[index].transform.position = grid.GetWorldPos(place);
            Start(CharacterBreakdownVariant.HypervigilantSleep);
            yield return Wait(() => runtime.TryGetSnapshot(actor, out var episode) && episode.Breakdown.progress > 0, 20d);
            Require(runtime.HasActiveBreakdown(actor), "Stimulation immediately ended the unresolved sleep episode.");
            for (int index = 0; index < crowd.Length; index++) crowd[index].transform.position = crowdPositions[index];
            speed.SetPaused(false); yield return End(80d);
            Require(actor.stats[CharacterCondition.SLEEP] >= 30f, "Quiet alternative did not restore sleep.");
            Record(CharacterBreakdownVariant.HypervigilantSleep, new { interruptedByActualCrowd = true, sleep = actor.stats[CharacterCondition.SLEEP] });

            Reset(); stage = "relief-actual-accident"; Need(CharacterCondition.EXCRETION, 0f); Mood(40f);
            Start(CharacterBreakdownVariant.ReliefPanic); yield return End(60d);
            Require(filth.GetAll().Any(value => value.SourceCharacterId == actor.Identity.PersistentId && value.Type == WorldFilthType.Waste)
                && actor.stats[CharacterCondition.EXCRETION] >= 30f && actor.stats[CharacterCondition.HYGIENE] < 100f,
                "Relief did not produce an actual local accident and hygiene cost.");
            Record(CharacterBreakdownVariant.ReliefPanic, new { excretion = actor.stats[CharacterCondition.EXCRETION], hygiene = actor.stats[CharacterCondition.HYGIENE] });
            }

            if (!comfortOnly)
            {
            Reset(); stage = "accident-aftermath-from-this-episode"; Need(CharacterCondition.EXCRETION, 0f); Mood(40f);
            Start(CharacterBreakdownVariant.ReliefPanic);
            yield return Wait(() => runtime.TryGetSnapshot(actor, out var liveAccident) && liveAccident.Breakdown.hadAccident, 10d);
            Require(runtime.TryGetSnapshot(actor, out var accident) && accident.Breakdown.hadAccident,
                "Aftermath needs this episode's actual accident.");
            actor.Brain.EndExternallyDrivenAction("survival:breakdown", true);
            Start(CharacterBreakdownVariant.AccidentWithdrawal); yield return End(60d);
            Require(actor.Stats.Mood >= 30f && actor.CurrentLifecycleState == CharacterLifecycleState.Active
                && filth.GetAll().Any(value => value.SourceCharacterId == actor.Identity.PersistentId),
                "Aftermath did not calm locally while preserving actual accident contamination.");
            Record(CharacterBreakdownVariant.AccidentWithdrawal, new { actor.Stats.Mood, position = actor.GetNowXY(), actualAccident = true });

            Reset(); stage = "toilet-fixation-real-water-and-use"; Need(CharacterCondition.EXCRETION, 0f);
            Facility toilet = Venue(FacilityRole.Toilet); SetPlace(Stand(toilet));
            Spawn("resource:clean-water", 2, toilet.centerPos, "plumbing:manual-water:" + IndustrialInfrastructureIdentity.GetNodeId(toilet));
            Require(toilet.CanStartWaterDependentUse(out _), "Actual toilet water buffer not ready.");
            Start(CharacterBreakdownVariant.ToiletFixation); yield return End(70d);
            Require(actor.stats[CharacterCondition.EXCRETION] >= 30f, "Toilet fixation did not actually relieve the need.");
            Record(CharacterBreakdownVariant.ToiletFixation, new { excretion = actor.stats[CharacterCondition.EXCRETION] });

            Reset(); stage = "contamination-avoidance-and-real-wash"; Need(CharacterCondition.HYGIENE, 0f);
            var dirtAtStart = filth.AddFilth(WorldFilthType.Stain, place, 2f, actor.Identity.PersistentId, 0f);
            Vector2Int cleanWater = grid.SearchPath(place).GetReachablePositions().Where(grid.IsWalkable)
                .Where(value => value != place && filth.GetCleanlinessPenalty(value, 1) == 0f)
                .OrderBy(value => Mathf.Abs(value.x - place.x) + Mathf.Abs(value.y - place.y)).First();
            Spawn("resource:clean-water", 3, cleanWater);
            Start(CharacterBreakdownVariant.ContaminationAvoidance); yield return End(80d);
            Require(actor.stats[CharacterCondition.HYGIENE] >= 65f && actor.GetNowXY() != place
                && filth.GetAll().Any(value => value.FilthId == dirtAtStart.FilthId),
                "Avoidance did not move away and wash without erasing the original dirt.");
            Record(CharacterBreakdownVariant.ContaminationAvoidance, new { hygiene = actor.stats[CharacterCondition.HYGIENE], position = actor.GetNowXY() });

            Reset(); stage = "cleaning-fixation-actual-work-then-wash"; Need(CharacterCondition.HYGIENE, 0f);
            var dirt = filth.AddFilth(WorldFilthType.Stain, place, 0.1f, actor.Identity.PersistentId, 0f);
            Spawn("resource:clean-water", 3, place);
            Start(CharacterBreakdownVariant.CleaningFixation); yield return End(70d);
            Require(!filth.GetAll().Any(value => value.FilthId == dirt.FilthId)
                && actor.stats[CharacterCondition.HYGIENE] >= 65f, "Cleaning did not remove actual filth and separately wash.");
            Record(CharacterBreakdownVariant.CleaningFixation, new { actualFilthRemoved = true, hygiene = actor.stats[CharacterCondition.HYGIENE] });

            Reset(); stage = "leisure-fixation-real-provider"; Need(CharacterCondition.FUN, 0f); Mood(30f);
            Facility leisure = Venue(FacilityRole.Entertainment); SetPlace(Stand(leisure));
            Start(CharacterBreakdownVariant.LeisureFixation); yield return End(90d);
            Require(actor.stats[CharacterCondition.FUN] >= 30f && actor.Stats.Mood >= 30f,
                "Leisure did not recover through an actual provider and calming event.");
            Record(CharacterBreakdownVariant.LeisureFixation, new { fun = actor.stats[CharacterCondition.FUN], actor.Stats.Mood });

            Reset(); stage = "social-withdrawal-actual-calm"; Need(CharacterCondition.FUN, 0f); Mood(30f);
            float calmStart = clock.Time;
            Start(CharacterBreakdownVariant.SocialWithdrawal); yield return End(70d);
            Require(actor.Stats.Mood >= 30f && clock.Time - calmStart >= 59f && actor.CurrentLifecycleState == CharacterLifecycleState.Active,
                "Withdrawal did not spend actual calming time in the map.");
            Record(CharacterBreakdownVariant.SocialWithdrawal, new { actor.Stats.Mood, gameSeconds = clock.Time - calmStart, position = actor.GetNowXY() });
            }

            Reset(); stage = "comfort-real-helper-consent-and-social-result"; Need(CharacterCondition.FUN, 0f); Mood(30f);
            foreach (var need in needs) helper.ChangesStat(need, 100f - helper.stats[need]);
            helper.GetAbility<AbilityWork>().SetDutyState(AbilityWork.DutyState.OffDuty);
            foreach (var definition in WorkTypeCatalog.All) helper.GetAbility<AbilityWork>().SetWorkPriority(definition.WorkTypeId, WorkPriorityLevel.Off);
            helper.Brain.StopCurrentActionForReplan("available-comfort-helper");
            helper.transform.position = grid.GetWorldPos(place);
            actor.SocialMemory.RememberCharacterExperience(helper, 0.5f, "Earlier actual help");
            helper.SocialMemory.RememberCharacterExperience(actor, 0.5f, "Earlier actual help");
            helper.SetAiPaused(false);
            Start(CharacterBreakdownVariant.SeekComfort);
            yield return Wait(() => runtime.TryGetSnapshot(actor, out var requesting) && requesting.Breakdown.focusId.Length > 0, 10d);
            runtime.TryGetSnapshot(actor, out var conversation);
            var selectedHelper = world.Characters.Single(value => value != null && value.Identity.PersistentId == conversation.Breakdown.focusId);
            float relationshipBefore = actor.SocialMemory.GetRelationshipSentiment(selectedHelper);
            speed.SetPaused(false); yield return End(70d);
            float relationshipAfter = actor.SocialMemory.GetRelationshipSentiment(selectedHelper);
            var comfortResult = new { relationshipBefore, relationshipAfter, actor.Stats.Mood,
                selectedHelper = selectedHelper.Identity.PersistentId, helperOwner = selectedHelper.Brain.ExternalIntentOwnerId };
            rows.Add(new { variant = CharacterBreakdownVariant.SeekComfort.ToString(), result = comfortResult }); Save();
            Require(actor.Stats.Mood >= 30f && relationshipAfter > relationshipBefore
                && selectedHelper.Brain.ExternalIntentOwnerId != "survival:comfort-helper",
                "Comfort lacked real social result or left helper ownership stuck: " + JsonConvert.SerializeObject(comfortResult));
            completed.Add(CharacterBreakdownVariant.SeekComfort); Save();
            int expected = comfortOnly ? 1 : remainingOnly ? 7 : 14;
            Require(completed.Distinct().Count() == expected, "Not all selected context variants completed.");
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_BREAKDOWN_SAVE") == "1")
            {
                stage = "official-whole-world-mid-facility-restore"; Save();
                yield return CharacterBreakdownSavePlayVerifier.Run(services, output, grid, actor, helper,
                    (restoredActor, restoredHelper) => { actor = restoredActor; helper = restoredHelper; });
            }
            passed = true; stage = "context-cases-completed"; Save();
        }
        finally
        {
            speed.SetPaused(true);
            if (actor != null) { runtime.DebugClearBreakdown(actor); actor.SetAiPaused(true); }
            if (helper != null) helper.SetAiPaused(true);
            foreach (var row in original)
                if (items.GetAllStacks().Any(value => value.StackId == row.StackId)) items.SetForbidden(row.StackId, row.Forbidden);
            Save();
        }
    }
    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
#endif
