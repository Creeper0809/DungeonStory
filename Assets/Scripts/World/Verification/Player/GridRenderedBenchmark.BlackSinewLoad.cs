#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Residents;
using DungeonStory.World.Persistence;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    public sealed partial class GridRenderedBenchmark
    {
        [Serializable] private sealed class BlackSinewLoadState
        {
            public string actor, mode, suppressionReason;
            public bool active, locked;
            public double burden, walking;
        }
        [Serializable] private sealed class BlackSinewLoadProof
        {
            public string fixture = "Explicit initial saved-body fixture, validated by full world restore; not surgical completion or activation-command evidence.";
            public string comparison = "Same final build, ordinary 100 residents and 200 invaders, flag off versus flag on; initial and final queries only.";
            public int speed, actors;
            public double initialGameSeconds, finalGameSeconds, elapsedGameSeconds;
            public bool initialWalkingBoost, allProtectivelyStopped, naturalRecovery, residualBurdenExpected, valid;
            public BlackSinewLoadState[] before, after;
        }
        private BlackSinewLoadProof blackSinewLoad;
        private string[] blackSinewActors;

        private void PrepareBlackSinewLoad()
        {
            blackSinewLoad = null; blackSinewActors = null;
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_BLACK_SINEW_LOAD") != "1") return;
            Require(playHud && residentRoutines && defenseTrial && !healthTrial && !customerTrial,
                "Black Sinew load requires the ordinary resident-defense HUD workload.");
            var world = host.World;
            var crew = world.Construction.Workforce.WorkerSnapshots;
            Require(crew.Count == 100, "Black Sinew load requires the unchanged 100-worker workload.");
            blackSinewActors = crew.Take(12).Select(worker => worker.Id).ToArray();
            blackSinewLoad = new BlackSinewLoadProof { speed = run.speed, actors = blackSinewActors.Length,
                initialGameSeconds = world.Facilities.SimulatedSeconds, initialWalkingBoost = true };
            var passiveWalking = new double[blackSinewActors.Length];
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            for (int i = 0; i < blackSinewActors.Length; i++)
            {
                string actor = blackSinewActors[i];
                Require(world.Bodies.TryReadCapacity(actor, "capacity:walking", out passiveWalking[i]), "Missing walking capacity: " + actor);
                var body = saved.construction.workers.Single(worker => worker.id == actor).body;
                Require(body != null && (body.implants == null || !body.implants.Any(row => row.slot == "arm:left")) &&
                    (body.implantExposures == null || !body.implantExposures.Any(row => row.profile == "exposure:black-sinew")),
                    "Black Sinew load must not overwrite an existing implant or exposure: " + actor);
                body.implants = (body.implants ?? Array.Empty<SavedBodyImplant>()).Concat(new[] {
                    new SavedBodyImplant { slot = "arm:left", implant = "implant:black-sinew", active = true, suppressionReason = 0 } }).ToArray();
                body.implantExposures = (body.implantExposures ?? Array.Empty<SavedImplantExposure>()).Concat(new[] {
                    new SavedImplantExposure { profile = "exposure:black-sinew", burden = 0, locked = false, warned = false } }).ToArray();
            }
            Require(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var error), error);
            host.ReplaceWorld(restored, host.Coordinates, host.EnvironmentInputs);
            Construction.WorkforceMovementSample.Track(restored.Construction.Workforce);
            host.SetSimulationSpeed(0);
            for (int i = 0; i < blackSinewActors.Length; i++)
            {
                Require(restored.Bodies.TryReadCapacity(blackSinewActors[i], "capacity:walking", out double active), "Missing active walking capacity: " + blackSinewActors[i]);
                blackSinewLoad.initialWalkingBoost &= passiveWalking[i] > 0 && Math.Abs(active / passiveWalking[i] - 1.6) < 1e-8;
            }
            blackSinewLoad.before = ReadBlackSinewLoad();
            Require(blackSinewLoad.initialWalkingBoost && blackSinewLoad.before.All(state => state.active && state.burden == 0),
                "Black Sinew initial load did not provide the authored 1.6 walking boost to all 12 actors.");
            WriteBlackSinewLoad();
        }

        private BlackSinewLoadState[] ReadBlackSinewLoad()
        {
            var result = new BlackSinewLoadState[blackSinewActors.Length];
            for (int i = 0; i < result.Length; i++)
            {
                string actor = blackSinewActors[i];
                Require(host.World.Bodies.TryReadImplantActivation(actor, "arm:left", out var activation), "Missing Black Sinew activation: " + actor);
                Require(host.World.Bodies.TryReadCapacity(actor, "capacity:walking", out double walking), "Missing Black Sinew walking capacity: " + actor);
                result[i] = new BlackSinewLoadState { actor = actor, mode = activation.Active ? "Open" : "Suppressed",
                    active = activation.Active, locked = activation.Locked, suppressionReason = activation.Reason.ToString(), burden = activation.Burden, walking = walking };
            }
            return result;
        }

        private void FinishBlackSinewLoad()
        {
            if (blackSinewLoad == null) return;
            blackSinewLoad.finalGameSeconds = host.World.Facilities.SimulatedSeconds;
            blackSinewLoad.elapsedGameSeconds = blackSinewLoad.finalGameSeconds - blackSinewLoad.initialGameSeconds;
            blackSinewLoad.after = ReadBlackSinewLoad();
            blackSinewLoad.allProtectivelyStopped = blackSinewLoad.after.All(state => !state.active && state.suppressionReason == ImplantSuppressionReason.BurdenLimit.ToString());
            // At rate 1, stop 100 and recovery .1, complete recovery needs at least 1100 game seconds.
            // Keep the ordinary benchmark's completion/time gates; a run ending too early fails this proof.
            blackSinewLoad.residualBurdenExpected = blackSinewLoad.elapsedGameSeconds < 1100;
            blackSinewLoad.naturalRecovery = blackSinewLoad.after.All(state => state.burden >= 0 && state.burden < 100 &&
                (!blackSinewLoad.residualBurdenExpected || state.burden > 0));
            blackSinewLoad.valid = blackSinewLoad.actors == 12 && blackSinewLoad.initialWalkingBoost &&
                blackSinewLoad.allProtectivelyStopped && blackSinewLoad.naturalRecovery;
            WriteBlackSinewLoad();
            CheckRun(blackSinewLoad.valid, "Black Sinew load did not show all 12 initially boosted actors protectively stopping and naturally recovering.");
        }
        private void WriteBlackSinewLoad() => File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath),
            $"black-sinew-load-proof-{run.speed}x.json"), JsonUtility.ToJson(blackSinewLoad, true));
    }
}
#endif
