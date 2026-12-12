using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using DungeonStory.Rooms;
using Newtonsoft.Json;
using UnityEngine;
using VContainer;

internal static class LodgingCapacityPlayModeCheck
{
    internal static IEnumerator Run(DungeonRuntimeLifetimeScope scope, string output)
    {
        if (!Application.isBatchMode || !DungeonPersistencePaths.IsIsolatedVerification)
            throw new InvalidOperationException("Lodging fixture requires isolated PlayMode.");
        if (!StartPartyPreparationPlayModeVerifier.TryReconcileTierZeroForDirectGameplayFixture(scope, out string setup))
            throw new InvalidOperationException(setup);
        var services = scope.Container;
        var world = services.Resolve<IBuildingWorldQuery>();
        var residents = services.Resolve<ICharacterAiWorldRegistry>().Characters
            .Where(actor => actor != null && !actor.IsDead && actor.Brain != null && actor.TryGetAbility(out AbilityWork _))
            .OrderBy(actor => actor.Identity.PersistentId, StringComparer.Ordinal).Take(2).ToArray();
        if (residents.Length != 2) throw new InvalidOperationException("Lodging fixture needs two live residents.");
        var oldBeds = world.Buildings.OfType<Facility>()
            .Where(value => value.Facility != null && (value.Facility.roles & FacilityRole.Rest) != 0).ToArray();
        if (oldBeds.Length == 0) throw new InvalidOperationException("Normal GameplayScene has no rest facility to replace.");
        Vector2Int position = oldBeds[0].centerPos;
        BuildingSO definition = Resources.Load<BuildingSO>("SO/Building/Modular/R03_이층침대");
        if (definition == null || definition.Facility?.capacity != 2)
            throw new InvalidOperationException("Authored two-slot bunk bed is missing.");
        var speed = services.Resolve<IGameSpeedController>();
        int originalSpeed = speed.Speed;
        bool originalPaused = speed.IsPaused;
        var duties = residents.Select(actor => actor.GetAbility<AbilityWork>().CurrentDutyState).ToArray();
        var spawner = services.Resolve<ICharacterSpawnerProvider>();
        if (!spawner.TryGetSpawner(out var characterSpawner))
            throw new InvalidOperationException("Normal character spawner is unavailable.");
        bool originalSpawnerPaused = characterSpawner.DeterministicSimulationPausedForDiagnostics;
        try
        {
            speed.SetPaused(true);
            characterSpawner.ConfigureDeterministicSimulationForDiagnostics(paused: true);
            foreach (var actor in residents) actor.Brain.StopCurrentActionForReplan("lodging-capacity-fixture");
            foreach (var bed in oldBeds) bed.DestroySelf();
            yield return null;
            var controller = services.Resolve<IDungeonGridBuildingControllerProvider>().Controller;
            BuildingSO door = Resources.Load<BuildingSO>("SO/Building/InteriorDoor")
                ?? throw new InvalidOperationException("Authored interior door is missing.");
            if (!controller.TryPlaceInitialBuildings(new[] {
                new InitialBuildInfo { Building = door, Position = position + new Vector2Int(-2, 0) },
                new InitialBuildInfo { Building = door, Position = position + new Vector2Int(4, 0) }
            }, out string enclosure))
                throw new InvalidOperationException("Bunk room enclosure failed: " + enclosure);
            if (!controller.TryPlaceInitialBuildings(new[] { new InitialBuildInfo { Building = definition, Position = position } }, out string placement))
                throw new InvalidOperationException("Bunk bed placement failed: " + placement);
            yield return null;
            yield return null;
            services.Resolve<IRoomLayoutCache>().Clear();
            Facility bunk = world.Buildings.OfType<Facility>().Single(value => value.BuildingData == definition);
            var sessions = services.Resolve<IServiceSessionRuntime>();
            string hubId = bunk.RequirePersistentInstanceId().Value;
            if (bunk.EffectiveCapacity != 2 || sessions.GetHubSnapshot(bunk).Capacity != 2)
                throw new InvalidOperationException("Live bunk physical/service capacities disagree.");
            foreach (var actor in residents)
            {
                actor.GetAbility<AbilityWork>().SetDutyState(AbilityWork.DutyState.OffDuty);
                actor.ChangesStat(CharacterCondition.SLEEP, 25f - actor.Stats.GetConditionValue(CharacterCondition.SLEEP));
                actor.Brain.RequestImmediateReplanForAction<AIRest>();
            }
            object Eligibility()
            {
                bool roomAvailable = services.Resolve<IRoomFacilityPolicy>()
                    .IsFacilityRoleAvailable(bunk, FacilityRole.Rest, out string roomReason);
                return new { roomAvailable, roomReason, bunk.centerPos,
                    actors = residents.Select(actor => {
                        bool canQueue = bunk.CanQueueVisit(actor, out string queueReason);
                        return new { actor.Identity.PersistentId, canQueue, queueReason,
                            position = actor.GetNowXY(), actor.CanRunAi,
                            duty = actor.GetAbility<AbilityWork>().CurrentDutyState.ToString(),
                            sleep = actor.Stats.GetConditionValue(CharacterCondition.SLEEP),
                            failure = actor.Brain.FirstPreferredActionHardFailure.ToString(),
                            failureKind = actor.Brain.FirstPreferredActionHardFailure.Kind.ToString() };
                    }).ToArray() };
            }
            File.WriteAllText(Path.Combine(output, "lodging-capacity-eligibility.json"), JsonConvert.SerializeObject(Eligibility(), Formatting.Indented));
            var starts = residents.Select(actor => new { actor.Identity.PersistentId, position = actor.GetNowXY() }).ToArray();
            int usesBefore = bunk.FacilityState.completedUses;
            double deadline = Time.realtimeSinceStartupAsDouble + 90;
            speed.SetSpeed(4);
            speed.SetPaused(false);
            bool simultaneous = false;
            while (Time.realtimeSinceStartupAsDouble < deadline && bunk.FacilityState.completedUses < usesBefore + 2)
            {
                foreach (var actor in residents)
                    if (actor.Brain.FirstPreferredActionHardFailure.HasFailure)
                    {
                        File.WriteAllText(Path.Combine(output, "lodging-capacity-rejection.json"), JsonConvert.SerializeObject(Eligibility(), Formatting.Indented));
                        throw new InvalidOperationException("Actual rest rejected: " + actor.Brain.FirstPreferredActionHardFailure);
                    }
                if (bunk.FacilityState.activeUses.Count == 2)
                {
                    simultaneous |= bunk.FacilityState.activeUses.All(use => use.phase == FacilityUseExecutionPhase.Service && use.timerInitialized)
                        && residents.All(actor => bunk.FindActiveUse(actor.Identity.PersistentId) != null)
                        && sessions.ActiveSessions.Count(value => value.HubId == hubId) == 2;
                }
                yield return null;
            }
            var recovery = residents.Select(actor => actor.Stats.GetConditionValue(CharacterCondition.SLEEP)).ToArray();
            bool passed = simultaneous && bunk.FacilityState.completedUses == usesBefore + 2 && recovery.All(value => value > 25f);
            File.WriteAllText(Path.Combine(output, "lodging-capacity-play.json"), JsonConvert.SerializeObject(new {
                passed, simultaneous, usesBefore, usesAfter = bunk.FacilityState.completedUses, recovery, starts,
                physicalCapacity = bunk.EffectiveCapacity, serviceCapacity = sessions.GetHubSnapshot(bunk).Capacity,
                scope = "Two real GameplayScene residents; controlled initial placement/needs/off-duty/rest preference. Actual AI movement, service admission and effects. Deferred-model fixture; not natural selection/300-person/normal-model/FPS acceptance."
            }, Formatting.Indented));
            if (!passed) throw new InvalidOperationException("Two-resident bunk use did not overlap and complete with recovery.");
            Debug.Log("LODGING_ACTUAL_USE=PASS; two real residents; overlapping physical/service uses; both completed/recovered");
        }
        finally
        {
            for (int i = 0; i < residents.Length; i++)
                if (residents[i] != null) residents[i].GetAbility<AbilityWork>().SetDutyState(duties[i]);
            if (characterSpawner != null) characterSpawner.ConfigureDeterministicSimulationForDiagnostics(originalSpawnerPaused);
            speed.SetSpeed(originalSpeed);
            speed.SetPaused(originalPaused);
        }
    }
}
