#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    public sealed partial class GridRenderedBenchmark
    {
        [Serializable] private sealed class ExpansionHealthState
        {
            public string actor;
            public double substanceAmount, tolerance, dependence, vaccineProgress, protection;
            public int contactIllnesses;
            public bool requested, operating;
        }
        [Serializable] private sealed class ExpansionHealthProof
        {
            public string fixture = "Explicit initial saved-body fixture, validated by full world restore; not intake or vaccination events.";
            public string comparison = "Optional active-health stress: compare with the same final build and flag off. Core-health baseline predates extra UI/policy, not all health implementation.";
            public int speed, initialDrugActors = 8, initialVaccineActors = 4, initialContactCases = 2, medicalRequests;
            public int medicalPatientsObservedOperating, medicalRequestsEndedAfterObservedOperation;
            public int medicalRepairsCompleted;
            public ExpansionHealthState[] before, after;
            public bool naturalDrugClearance, naturalImmunityFormation, valid;
        }
        private ExpansionHealthProof expansionHealth;
        private string[] expansionActors;
        private readonly bool[] expansionMedicalObserved = new bool[2];
        private double expansionNextMedicalSample;
        private bool ExpansionHealthEnabled => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_HEALTH_EXPANSION_LOAD") == "1";

        private void PrepareExpansionHealthLoad()
        {
            expansionHealth = null; expansionActors = null;
            Array.Clear(expansionMedicalObserved, 0, expansionMedicalObserved.Length);
            expansionNextMedicalSample = 0;
            if (!ExpansionHealthEnabled) return;
            Require(playHud && residentRoutines && defenseTrial && !healthTrial && !customerTrial,
                "Expansion health stress requires the standard resident-defense HUD without interaction profiles.");
            var world = host.World;
            var crew = world.Construction.Workforce.WorkerSnapshots;
            Require(crew.Count == 100, "Expansion health stress requires the unchanged 100-worker workload.");
            expansionActors = crew.Take(16).Select(worker => worker.Id).ToArray();
            // The crowd's existing floors contain orders and resident services at every
            // usable column. Add a connected ward below them without replacing that load.
            var wardFloor = new List<BoundaryEdit>();
            for (int x = 2; x <= 12; x++)
                wardFloor.Add(new BoundaryEdit(new BoundaryCoord(x, 13, BoundaryAxis.Horizontal),
                    new CellBoundary(BoundaryKind.Floor)));
            Require(world.TryChangeBoundaries(wardFloor, out _, out var wardReason), "Health ward floor: " + wardReason);
            Require(world.TryAddTraversalLink(new Navigation.TraversalLink("expansion-load-stairs",
                new CellCoord(12, 13), new CellCoord(12, 14), Navigation.TraversalKind.Stairs, 100), out wardReason),
                "Health ward stairs: " + wardReason);
            for (int i = 0; i < 2; i++)
                Require(world.Facilities.TryPlaceForSetup("expansion-load-bed-" + i, "medical-bed", new CellCoord(2 + i * 3, 13), 0, out var reason), "Health ward bed: " + reason);
            Require(world.Facilities.TryPlaceForSetup("expansion-load-stock", "warehouse", new CellCoord(8, 13), 0, out var storeReason), "Health ward stock: " + storeReason);
            Require(world.Facilities.TryDepositItem("expansion-load-stock", "item:wound-dressing", 4), "Missing authored wound dressings for health load.");
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            for (int i = 0; i < 14; i++)
            {
                var body = saved.construction.workers.Single(worker => worker.id == expansionActors[i]).body;
                if (i < 8)
                {
                    Require(body.substances == null || !body.substances.Any(row => row.id == "substance:stimulant"), "Health load must not overwrite an existing drug exposure.");
                    body.substances = (body.substances ?? Array.Empty<SavedBodySubstance>()).Concat(new[] {
                        new SavedBodySubstance { id = "substance:stimulant", amount = 1, tolerance = .2, dependence = .3 } }).ToArray();
                }
                else if (i < 12)
                {
                    Require(body.immunity == null || !body.immunity.Any(row => row.pathogen == "illness:contact-fever"), "Health load must not overwrite existing immunity.");
                    body.immunity = (body.immunity ?? Array.Empty<SavedBodyImmunity>()).Concat(new[] {
                        new SavedBodyImmunity { pathogen = "illness:contact-fever", vaccine = "vaccine:contact-fever", vaccineWork = 1 } }).ToArray();
                }
                else
                {
                    Require(body.illnesses == null || !body.illnesses.Any(row => row.id == "illness:contact-fever"), "Health load must not overwrite an infection.");
                    body.illnesses = (body.illnesses ?? Array.Empty<SavedIllness>()).Concat(new[] {
                        new SavedIllness { id = "illness:contact-fever", active = false, progress = 0 } }).ToArray();
                }
            }
            Require(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var error), error);
            host.ReplaceWorld(restored, host.Coordinates, host.EnvironmentInputs);
            Construction.WorkforceMovementSample.Track(restored.Construction.Workforce);
            host.SetSimulationSpeed(0);
            expansionHealth = new ExpansionHealthProof { speed = run.speed };
            expansionHealth.before = ReadExpansionHealth();
            Require(expansionHealth.before.Take(8).All(state => state.substanceAmount == 1) &&
                expansionHealth.before.Skip(8).Take(4).All(state => state.vaccineProgress > 0 && state.vaccineProgress < 1) &&
                expansionHealth.before.Skip(12).Take(2).All(state => state.contactIllnesses == 1), "Restored active health fixture is missing required definitions or states.");
            WriteExpansionHealthProof();
        }

        private void StartExpansionMedicalLoad()
        {
            if (expansionHealth == null) return;
            for (int i = 14; i < 16; i++)
            {
                string patient = expansionActors[i];
                Require(host.World.Bodies.TryReadPart(patient, "hand:left", out var hand) &&
                    host.World.Bodies.TryInjure(patient, hand.Id, hand.MaxHealth * .55), "Failed to prepare the two real wound-repair patients.");
                Require(host.World.Medicine.TryRequest("surgery:wound-repair", patient, hand.Id, out var reason), reason);
                expansionHealth.medicalRequests++;
            }
            WriteExpansionHealthProof();
        }

        private ExpansionHealthState[] ReadExpansionHealth()
        {
            var states = new List<ExpansionHealthState>();
            var substances = new List<BodySubstanceSnapshot>(); var immunity = new List<BodyImmunitySnapshot>();
            foreach (string actor in expansionActors)
            {
                var state = new ExpansionHealthState { actor = actor };
                host.World.Bodies.CollectSubstances(actor, substances);
                foreach (var substance in substances) if (substance.Id == "substance:stimulant")
                { state.substanceAmount = substance.Amount; state.tolerance = substance.Tolerance; state.dependence = substance.Dependence; }
                substances.Clear(); host.World.Bodies.CollectImmunity(actor, immunity);
                foreach (var memory in immunity) if (memory.Pathogen == "illness:contact-fever")
                { state.vaccineProgress = memory.VaccineProgress; state.protection = memory.Protection; }
                immunity.Clear();
                for (int i = 0; host.World.Bodies.TryReadIllness(actor, i, out var illness); i++)
                    if (illness.Id == "illness:contact-fever") state.contactIllnesses++;
                state.requested = host.World.Medicine.HasRequest(actor); state.operating = host.World.Medicine.TryRead(actor, out _);
                states.Add(state);
            }
            return states.ToArray();
        }
        private void ObserveExpansionMedicalLoad()
        {
            if (expansionHealth == null) return;
            double game = host.World.Facilities.SimulatedSeconds - initialWorkSeconds;
            if (game < expansionNextMedicalSample) return;
            expansionNextMedicalSample = game + 1;
            // The standard raid opens after all 100 residents finish its gas evacuation.
            // Begin the two medical jobs afterward so patients do not remove that prerequisite.
            if (expansionHealth.medicalRequests == 0)
            {
                if (host.World.Residents.EvacuationMetrics.Completed < GridCrowdConstructionTrial.WorkerCount) return;
                StartExpansionMedicalLoad();
            }
            for (int i = 0; i < 2; i++)
                if (host.World.Medicine.TryRead(expansionActors[14 + i], out _)) expansionMedicalObserved[i] = true;
        }
        private void FinishExpansionHealthLoad()
        {
            if (expansionHealth == null) return;
            expansionHealth.after = ReadExpansionHealth();
            for (int i = 0; i < 2; i++)
                if (expansionMedicalObserved[i])
                {
                    expansionHealth.medicalPatientsObservedOperating++;
                    string patient = expansionActors[14 + i];
                    if (!host.World.Medicine.HasRequest(patient))
                    {
                        expansionHealth.medicalRequestsEndedAfterObservedOperation++;
                        if (host.World.Bodies.TryReadPart(patient, "hand:left", out var hand) &&
                            (hand.Closed || hand.Health > hand.MaxHealth * .45 + 1e-6)) expansionHealth.medicalRepairsCompleted++;
                    }
                }
            expansionHealth.naturalDrugClearance = expansionHealth.after.Take(8).All(state => state.substanceAmount < 1);
            expansionHealth.naturalImmunityFormation = expansionHealth.after.Skip(8).Take(4).All(state => state.protection > 0);
            expansionHealth.valid = expansionHealth.medicalRequests == 2 && expansionHealth.medicalRepairsCompleted == 2 &&
                expansionHealth.naturalDrugClearance && expansionHealth.naturalImmunityFormation;
            WriteExpansionHealthProof();
            CheckRun(expansionHealth.valid, "Active health fixture did not naturally advance its drug or immune states.");
        }
        private void WriteExpansionHealthProof() => File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath),
            $"health-load-proof-{run.speed}x.json"), JsonUtility.ToJson(expansionHealth, true));
    }
}
#endif
