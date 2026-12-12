using System;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Medicine
{
    public sealed class MedicalProcedure
    {
        public string Id { get; }
        public string Label { get; }
        private readonly MedicalStage[] stages;
        public int StageCount => stages.Length;
        public MedicalStage GetStage(int stage)
        {
            if ((uint)stage >= (uint)stages.Length) throw new ArgumentOutOfRangeException(nameof(stage));
            return stages[stage];
        }
        public string RequiredItemId => stages[0].RequiredItemId;
        public int RequiredItemCount => stages[0].RequiredItemCount;
        public string Speed { get; }
        internal string Success { get; }
        internal double Seconds => stages[0].Seconds;
        internal double BaseSuccess => stages[0].BaseSuccess;
        internal MedicalEffect Effect => stages[0].Effect;
        public bool FieldAid { get; }
        public bool BedsideCare { get; }

        internal MedicalProcedure(string id, string label, string material, double seconds, double baseSuccess,
            string speed, string success, MedicalEffect effect, bool fieldAid, bool bedsideCare, int materialCount)
            : this(id, label, speed, success,
                new[] { new MedicalStage(label, material, materialCount, seconds, baseSuccess, effect) }, fieldAid, bedsideCare) { }

        internal MedicalProcedure(string id, string label, string speed, string success,
            MedicalStage[] stages, bool fieldAid, bool bedsideCare)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || stages == null || stages.Length == 0)
                throw new ArgumentException("Invalid medical procedure: " + id);
            this.stages = (MedicalStage[])stages.Clone();
            foreach (var stage in this.stages)
                if (stage == null) throw new ArgumentException("Missing medical stage on " + id);
            Id = id; Label = label; Speed = speed; Success = success; FieldAid = fieldAid; BedsideCare = bedsideCare;
        }

        public bool IsApplicable(ActorPopulation actors, string patient, string slot, int stage = 0, MedicalTissueExchange exchange = null) =>
            (uint)stage < (uint)stages.Length && stages[stage].Effect.Applicable(new MedicalTarget(actors, patient, slot, exchange));

        public bool TryFindSlot(ActorPopulation actors, string patient, out string slot, int stage = 0)
        {
            int count = actors.Bodies.GetPartCount(patient);
            for (int i = 0; i < count; i++)
                if (actors.Bodies.TryReadPart(patient, i, out var part) && IsApplicable(actors, patient, part.Id, stage))
                {
                    slot = part.Id;
                    return true;
                }
            slot = null;
            return false;
        }

        public bool TryPrepare(ActorPopulation actors, string clinicianId, string patientId, string slot,
            double work, long clinicianInjury, long patientInjury, out MedicalTreatment treatment, int stage = 0, MedicalTissueExchange exchange = null)
        {
            treatment = null;
            if ((uint)stage >= (uint)stages.Length || clinicianId == patientId || !actors.TryReadParticipantHealth(clinicianId, out var clinician) || !actors.TryReadParticipantHealth(patientId, out var patient) ||
                !actors.Bodies.TryReadPart(patientId, slot, out _) || !double.IsFinite(work) || work < 0 || work >= stages[stage].Seconds ||
                clinicianInjury < 0 || clinicianInjury > clinician.InjuryRevision || patientInjury < 0 || patientInjury > patient.InjuryRevision)
                return false;
            var definition = stages[stage];
            bool requiresTissue = definition.IndividualInput != null || definition.IndividualOutput != null;
            if (requiresTissue ? exchange == null || !exchange.Matches(actors, clinicianId, patientId, slot, definition) : exchange != null) return false;
            treatment = new MedicalTreatment(this, new MedicalTarget(actors, patientId, slot, exchange), actors, clinicianId, patientId,
                slot, work, clinicianInjury, patientInjury, stage);
            return true;
        }
    }
}
