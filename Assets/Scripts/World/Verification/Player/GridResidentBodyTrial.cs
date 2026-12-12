#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Runtime;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridResidentBodyTrial
    {
        // Run after the gas evacuation. Both runs follow the same workers over the same game-time windows.
        private const double InjuryAt = 35, TreatAt = 60, EndAt = 85;
        private const int CohortStride = 5;
        private const string Part = "leg:left", Walking = "capacity:walking";

        [Serializable] public sealed class GaitWindow
        {
            public int samples;
            public double distanceInCells, activeGameSeconds, cellsPerActiveGameSecond;
            public long completedSteps, deliveredUnits;
            public double labourSeconds;
        }

        [Serializable] public sealed class Outcome
        {
            public bool injuryTrial;
            public int cohortSize, injured, treated;
            public double onsetGameSeconds = -1, treatmentGameSeconds = -1, endGameSeconds = -1;
            public double meanInitialHp, meanHpAfterInjury, meanHpBeforeTreatment, meanHpAfterTreatment;
            public double meanInitialWalking, meanWalkingAfterInjury, meanWalkingAfterTreatment;
            public GaitWindow firstWindow = new GaitWindow(), secondWindow = new GaitWindow();
        }

        internal Outcome Results { get; } = new Outcome();
        private ConstructionWorkerSnapshot[] previous;
        private double previousGameSeconds;
        private long previousWorkStep;

        internal GridResidentBodyTrial(bool injury) => Results.injuryTrial = injury;

        internal void Observe(GridWorld world, double game)
        {
            if (game < InjuryAt || Results.endGameSeconds >= 0) return;
            var workers = world.Construction.Workforce.WorkerSnapshots;
            if (previous == null)
            {
                Results.onsetGameSeconds = game;
                previous = new ConstructionWorkerSnapshot[(workers.Count + CohortStride - 1) / CohortStride];
                Results.cohortSize = previous.Length;
                ReadBody(world, out Results.meanInitialHp, out Results.meanInitialWalking);
                if (Results.injuryTrial) Apply(world, true);
                ReadBody(world, out Results.meanHpAfterInjury, out Results.meanWalkingAfterInjury);
                for (int i = 0; i < previous.Length; i++) previous[i] = workers[i * CohortStride];
            }
            else
            {
                if (world.CompletedWorkSteps == previousWorkStep) return;
                var window = Results.treatmentGameSeconds < 0 ? Results.firstWindow : Results.secondWindow;
                for (int i = 0; i < previous.Length; i++)
                {
                    var current = workers[i * CohortStride];
                    var prior = previous[i];
                    if (current.Id != prior.Id) throw new InvalidOperationException("Body trial cohort changed during measurement.");
                    window.completedSteps += current.WalkedSteps - prior.WalkedSteps;
                    window.deliveredUnits += current.DeliveredUnits - prior.DeliveredUnits;
                    window.labourSeconds += current.LabourSeconds - prior.LabourSeconds;
                    // Same horizontal edge, already walking at both observations, with no intervening arrival.
                    if (world.CompletedWorkSteps == previousWorkStep + 1 && prior.TravelFraction > 0 &&
                        current.TravelFraction > prior.TravelFraction && current.Cell == prior.Cell &&
                        current.WalkedSteps == prior.WalkedSteps && current.NextCell.HasValue &&
                        current.NextCell == prior.NextCell && current.NextCell.Value.Y == current.Cell.Y)
                    {
                        window.samples++;
                        window.distanceInCells += current.TravelFraction - prior.TravelFraction;
                        window.activeGameSeconds += game - previousGameSeconds;
                    }
                    previous[i] = current;
                }
                if (Results.treatmentGameSeconds < 0 && game >= TreatAt)
                {
                    Results.treatmentGameSeconds = game;
                    ReadBody(world, out Results.meanHpBeforeTreatment, out _);
                    if (Results.injuryTrial) Apply(world, false);
                    ReadBody(world, out Results.meanHpAfterTreatment, out Results.meanWalkingAfterTreatment);
                }
                if (game >= EndAt) Results.endGameSeconds = game;
            }
            previousGameSeconds = game;
            previousWorkStep = world.CompletedWorkSteps;
        }

        private void ReadBody(GridWorld world, out double health, out double walking)
        {
            health = walking = 0;
            var workers = world.Construction.Workforce.WorkerSnapshots;
            for (int i = 0; i < previous.Length; i++)
            {
                string id = workers[i * CohortStride].Id;
                if (!world.Bodies.TryReadPart(id, Part, out var part) || part.Missing ||
                    !world.Bodies.TryReadCapacity(id, Walking, out double value))
                    throw new InvalidOperationException("Missing leg or walking capacity for " + id);
                health += part.Health;
                walking += value;
            }
            health /= previous.Length;
            walking /= previous.Length;
        }

        private void Apply(GridWorld world, bool injury)
        {
            var workers = world.Construction.Workforce.WorkerSnapshots;
            for (int i = 0; i < previous.Length; i++)
            {
                string id = workers[i * CohortStride].Id;
                const double hp = 80;
                if (injury && world.Bodies.TryInjure(id, Part, hp)) Results.injured++;
                else if (!injury && world.Bodies.TryTreat(id, Part, hp)) Results.treated++;
                else throw new InvalidOperationException($"Body trial {(injury ? "injury" : "treatment")} rejected for {id}.");
            }
        }

        internal void Complete(List<string> errors)
        {
            var r = Results;
            foreach (var window in new[] { r.firstWindow, r.secondWindow })
            {
                if (window.activeGameSeconds > 0) window.cellsPerActiveGameSecond = window.distanceInCells / window.activeGameSeconds;
                if (window.samples == 0 || window.completedSteps == 0) errors.Add("Missing observed horizontal travel or arrivals in body trial.");
            }
            if (r.endGameSeconds < EndAt || r.cohortSize != GridCrowdConstructionTrial.WorkerCount / CohortStride)
                errors.Add("Body observation did not cover the expected cohort and game-time windows.");
            if (r.injuryTrial && (r.injured != r.cohortSize || r.treated != r.cohortSize ||
                r.meanHpAfterInjury >= r.meanInitialHp || r.meanHpAfterTreatment <= r.meanHpBeforeTreatment ||
                r.meanWalkingAfterInjury >= r.meanInitialWalking || Math.Abs(r.meanWalkingAfterTreatment - r.meanInitialWalking) > 1e-6 ||
                r.firstWindow.cellsPerActiveGameSecond >= r.secondWindow.cellsPerActiveGameSecond))
                errors.Add("Injury and treatment must lower and restore HP and walking capacity, with slower observed horizontal movement while injured.");
        }
    }
}
#endif
