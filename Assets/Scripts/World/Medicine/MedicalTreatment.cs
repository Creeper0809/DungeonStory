using System;
using DungeonStory.World.Residents;
using DungeonStory.World.Inventory;
using DungeonStory.World.Simulation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Medicine
{
    public enum TreatmentResult { InProgress, Interrupted, Failed, Completed }

    public sealed class MedicalTreatment
    {
        public MedicalProcedure Procedure { get; }
        public int Stage { get; }
        public MedicalStage StageDefinition => Procedure.GetStage(Stage);
        public string RequiredItemId => StageDefinition.RequiredItemId;
        public int RequiredItemCount => StageDefinition.RequiredItemCount;
        private readonly ActorPopulation actors;
        public string ClinicianId { get; }
        public string PatientId { get; }
        public CellCoord ClinicianCell => actors.TryReadParticipantHealth(ClinicianId, out var state) ? state.Cell : throw new InvalidOperationException("Missing clinician.");
        public CellCoord PatientCell => actors.TryReadParticipantHealth(PatientId, out var state) ? state.Cell : throw new InvalidOperationException("Missing patient.");
        public string Slot { get; }
        public double Work { get; private set; }
        public double Progress => Work / StageDefinition.Seconds;
        public long ClinicianInjury { get; }
        public long PatientInjury { get; }
        private readonly MedicalTarget target;
        private bool ended;

        internal MedicalTreatment(MedicalProcedure procedure, MedicalTarget target, ActorPopulation actors, string clinician, string patient,
            string slot, double work, long clinicianInjury, long patientInjury, int stage)
        {
            Stage = stage; Procedure = procedure; this.target = target; this.actors = actors; ClinicianId = clinician; PatientId = patient; Slot = slot;
            Work = work; ClinicianInjury = clinicianInjury; PatientInjury = patientInjury;
        }

        public TreatmentResult Advance(double seconds, Func<string, string, double> rate, ref uint randomState,
            StockReservation material)
        {
            if (ended) throw new InvalidOperationException("This treatment has ended.");
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            double speed = rate(ClinicianId, Procedure.Speed);
            if (!actors.TryReadParticipantHealth(ClinicianId, out var clinician) || !actors.TryReadParticipantHealth(PatientId, out var patient) || clinician.Down || speed <= 0 || clinician.InjuryRevision != ClinicianInjury ||
                patient.InjuryRevision != PatientInjury || !StageDefinition.Effect.Applicable(target))
            {
                ended = true;
                return TreatmentResult.Interrupted;
            }
            Work += seconds * speed;
            if (Work + 1e-9 < StageDefinition.Seconds) return TreatmentResult.InProgress;
            ended = true;
            return Resolve(rate(ClinicianId, Procedure.Success), ref randomState, material);
        }

        private TreatmentResult Resolve(double successRate, ref uint randomState, StockReservation material)
        {
            // Draw once when the procedure finishes. A failed attempt still spends its component.
            double chance = Math.Clamp(StageDefinition.BaseSuccess * successRate, 0, 1);
            bool succeeded = SimulationRandom.NextUnit(ref randomState) < chance;
            bool CommitOutcome() => !succeeded || StageDefinition.Effect.Apply(target);
            bool committed = RequiredItemId == null ? CommitOutcome() :
                material.TryConsumeIf(ClinicianId, RequiredItemId, RequiredItemCount, CommitOutcome);
            if (!committed) return TreatmentResult.Interrupted;
            return succeeded ? TreatmentResult.Completed : TreatmentResult.Failed;
        }
    }
}
