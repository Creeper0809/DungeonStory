using System;
using DungeonStory.World.Relationships;
using DungeonStory.World.Simulation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public readonly struct ResidentIntimacySnapshot
    {
        public int SharedNights { get; }
        public bool HasAffair { get; }
        public double NextAffairChance { get; }
        internal ResidentIntimacySnapshot(int nights, bool affair, double chance)
        { SharedNights = nights; HasAffair = affair; NextAffairChance = chance; }
    }

    public sealed partial class ResidentSystem
    {
        private uint affairRandom;
        internal Func<CellCoord, CellCoord, bool> InSameRoom { private get; set; }
        internal Func<string, double?> ReadAge { private get; set; }
        internal Func<string, bool> AwakeForWitness { private get; set; }

        private CourtshipParticipant CourtshipFacts(ResidentAgent resident) =>
            new(ReadSex?.Invoke(resident.Id) ?? CharacterSex.Unknown, ReadAge?.Invoke(resident.Id),
                resident.Traits.RomanticPreference, resident.Traits.FlirtsOutsidePartnership);

        public ResidentIntimacySnapshot ReadIntimacy(string first, string second)
        {
            if (first == null || second == null || first == second) return default;
            var (nights, affair) = relationships.ReadIntimacy(first, second);
            double chance = 0;
            if (!affair && relationships.HasOutsideCommitment(first, second) && agents.TryGetValue(first, out var a) &&
                agents.TryGetValue(second, out var b))
                chance = routine.Romance.NextAffairChance(CourtshipFacts(a), CourtshipFacts(b), relationships.AreImmediateFamily(a.Id, b.Id), nights);
            return new ResidentIntimacySnapshot(nights, affair, chance);
        }

        private void CompleteNonpartnerRest(ResidentAgent a, ResidentAgent b, CellCoord bedCell)
        {
            var before = ReadIntimacy(a.Id, b.Id);
            bool begins = before.NextAffairChance > 0 && SimulationRandom.NextUnit(ref affairRandom) < before.NextAffairChance;
            relationships.CompleteUnpartneredRest(a.Id, b.Id, begins);
            if (before.HasAffair) return;
            bool uncomfortableA = !a.Traits.FlirtsOutsidePartnership, uncomfortableB = !b.Traits.FlirtsOutsidePartnership;
            if (uncomfortableA) a.Mood.MarkUncomfortableRest();
            if (uncomfortableB) b.Mood.MarkUncomfortableRest();
            if (uncomfortableA || uncomfortableB)
            {
                var subject = uncomfortableA ? a : b;
                var companion = uncomfortableA ? b : a;
                Publish(routine.RomanticIncidentEvent, subject.Id, $"불편한 잠자리 · {companion.Id}", bedCell,
                    subject, uncomfortableA && uncomfortableB ? companion : null);
            }
            if (!begins) return;
            Incident(a, b, "불륜 시작", bedCell);
            Witness(a, b, bedCell);
            Witness(b, a, bedCell);
        }

        private void TryFlirtAfterPlay(ResidentAgent a, ResidentAgent b, CourtshipParticipant first, CourtshipParticipant second,
            (bool First, bool Second) interest)
        {
            if (!first.FlirtsOutsidePartnership && !second.FlirtsOutsidePartnership) return;
            bool partneredTogether = TryReadPartnership(a.Id, out var partner, out _) && partner == b.Id;
            if (!routine.Romance.TryChooseFlirtInitiator(first, second, interest, partneredTogether, ref affairRandom, out bool aInitiates)) return;
            var initiator = aInitiates ? a : b;
            var target = aInitiates ? b : a;
            bool accepts = aInitiates ? interest.Second : interest.First;
            if (!accepts) relationships.RecordRomanticSetback(a.Id, b.Id, routine.Romance.RejectionLoss);
            Incident(initiator, target, accepts ? "추파 수락" : "추파 거절", initiator.Worker.Cell);
            Witness(initiator, target, initiator.Worker.Cell);
            if (accepts) Witness(target, initiator, target.Worker.Cell);
        }

        private void Incident(ResidentAgent first, ResidentAgent second, string label, CellCoord cell) =>
            Publish(routine.RomanticIncidentEvent, first.Id, $"{label} · {second.Id}", cell, first, second);

        private void Witness(ResidentAgent participant, ResidentAgent other, CellCoord to)
        {
            if (!TryReadPartnership(participant.Id, out var spouse, out var stage) || stage != PartnershipStage.Married ||
                spouse == other.Id || !agents.TryGetValue(spouse, out var witness) ||
                AwakeForWitness?.Invoke(spouse) != true || (witness.UsingFacility && witness.Activity?.Executor is IResidentFacilityUse use && use.SleepingPlaceTag != null)) return;
            var from = witness.Worker.Cell;
            if (InSameRoom?.Invoke(from, to) != true ||
                !CanWitnessPosition(from, to, routine.Romance.WitnessRadius, out _)) return;
            relationships.RecordRomanticSetback(spouse, participant.Id, routine.Romance.WitnessLoss);
            Publish(routine.RomanticIncidentEvent, spouse, $"배우자 목격 · {participant.Id} · {other.Id}", to, witness, participant);
        }
    }
}
