using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Inventory;
using DungeonStory.World.JourneyCare;
using DungeonStory.World.Medicine;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    internal sealed class ExpeditionProvisions : IExpeditionProvisions
    {
        private readonly WorkforceSimulation workforce;
        private readonly IConstructionItemRules items;
        private readonly Predicate<CellCoord> canRally;
        internal ExpeditionProvisions(WorkforceSimulation workforce, IConstructionItemRules items, Predicate<CellCoord> canRally)
        { this.workforce = workforce; this.items = items; this.canRally = canRally; }
        public bool Accepts(string item) => items.AcceptsCountedItem(item);
        public int Available(string source, string item) => workforce.Shipments.AvailableToShip(source, item);
        public bool TryReadAllowance(string resident, out InventoryAllowance allowance) => workforce.TryReadDepartureAllowance(resident, out allowance);
        public bool HasResident(string resident) => workforce.ContainsWorker(resident);
        public ITravelPack Pack(string resident) => workforce.TryReadExpeditionPack(resident, out var pack) ? pack : null;
        public bool Open(string id, ProvisionRequest request, CellCoord rally, Func<int, StockReservation, bool> receive) => canRally(rally) &&
            workforce.Shipments.TryOpen(id, request.Source, request.Item, request.Units, rally, (_, units, cargo) => receive(units, cargo));
        public bool Bind(string id, Func<int, StockReservation, bool> receive) => workforce.Shipments.BindRestoredSettlement(id, (_, units, cargo) => receive(units, cargo));
        public bool CanBind(string id) => workforce.Shipments.CanBindRestoredSettlement(id);
        public int OpenUnits(string id) => workforce.Shipments.OpenUnits(id);
        public bool Cancel(string id) => workforce.Shipments.Cancel(id);
        public bool CanDrop(CellCoord cell, string item, int units) => canRally(cell) && workforce.CanDrop(cell, item, units);
        public bool Drop(CellCoord cell, string item, int units, StockReservation contents) => workforce.Construction.Ground.TryDrop(cell, item, units, contents);
    }

    internal sealed class JourneyCareCharacters : IJourneyCareCharacters
    {
        private readonly ActorPopulation actors;
        private readonly ResidentSimulation residents;
        private readonly WorkforceSimulation workforce;
        private readonly MedicalOperations medicine;
        private readonly Predicate<string> deployed;
        private readonly Func<string, string, bool> matches;
        private readonly Func<string, string, double> rate;
        private readonly Func<string, double> carryingFactor;
        private readonly Action<string, IReadOnlyList<FoodExposureDose>> consumeFood;
        internal JourneyCareCharacters(ActorPopulation actors, ResidentSimulation residents, WorkforceSimulation workforce,
            MedicalOperations medicine, Predicate<string> deployed, Func<string, string, bool> matches, Func<string, string, double> rate, Func<string, double> carryingFactor,
            Action<string, IReadOnlyList<FoodExposureDose>> consumeFood)
        { this.consumeFood = consumeFood ?? throw new ArgumentNullException(nameof(consumeFood)); this.actors = actors; this.residents = residents; this.workforce = workforce; this.medicine = medicine; this.deployed = deployed; this.matches = matches; this.rate = rate; this.carryingFactor = carryingFactor; }
        public bool Exists(string actor) => actors.TryReadParticipantHealth(actor, out _);
        public bool IsResident(string actor) => actors.TryReadExpeditionWalking(actor, out _) || workforce.ContainsWorker(actor);
        public bool IsDeployed(string actor) => deployed(actor);
        public bool CanAct(string actor) => actors.TryReadParticipantHealth(actor, out var health) && !health.Down;
        public double CarryingFactor(string actor) => carryingFactor(actor);
        public bool TryReadResidentPack(string actor, out ITravelPack pack) => workforce.TryReadExpeditionPack(actor, out pack);
        public bool NeedsServing(string actor, string item) => CanAct(actor) && residents.TrySelectServing(actor, item, matches, true, out _);
        public bool TryServe(string actor, ITravelPack donor, string item)
        {
            if (!CanAct(actor) || !residents.TrySelectServing(actor, item, matches, true, out var activity) ||
                !donor.TryReserve("journey-intake:" + actor, item, 1, out var claim)) return false;
            var exposures = claim.ReadFoodExposures();
            bool consumed = claim.TryConsumeIf(() => residents.ConsumeSelectedServing(actor, item, activity, matches));
            if (!consumed && !claim.Release()) throw new InvalidOperationException("Cannot release unused journey meal.");
            if (consumed && exposures.Count > 0) consumeFood(actor, exposures);
            return consumed;
        }
        public string SelectRest(string actor, bool force) => CanAct(actor) ? residents.VisitingRest(actor, force) : null;
        public bool CanResumeRest(string activity, double elapsed, bool completed) => residents.CanResumePortableRest(activity, elapsed, completed);
        public bool AdvanceRest(string actor, string activity, double seconds, ref double elapsed, out bool completed)
        { completed = false; return CanAct(actor) && residents.AdvanceVisitingRest(actor, activity, seconds, ref elapsed, out completed); }
        public void Record(string actor, string detail) => residents.RecordExpeditionOutcome(actor, detail, null);
        public bool NeedsTreatment(string patient, string procedure) => medicine.TryFindFieldAid(procedure, out var rule) && rule.TryFindSlot(actors, patient, out _);
        public bool CanTreat(string clinician, string procedure) => CanAct(clinician) && medicine.TryFindFieldAid(procedure, out var rule) && rate(clinician, rule.Speed) > 0;
        public IJourneyTreatment TryBeginTreatment(string clinician, string patient, ITravelPack donor, string procedure)
        {
            if (!CanAct(clinician) || !actors.TryReadParticipantHealth(clinician, out var first) ||
                !actors.TryReadParticipantHealth(patient, out var second) || !medicine.TryFindFieldAid(procedure, out var rule) ||
                !rule.TryFindSlot(actors, patient, out var slot) ||
                !rule.TryPrepare(actors, clinician, patient, slot, 0, first.InjuryRevision, second.InjuryRevision, out var treatment)) return null;
            StockReservation claim = default;
            if (rule.RequiredItemId != null && !donor.TryReserve(clinician, rule.RequiredItemId, rule.RequiredItemCount, out claim)) return null;
            return new JourneyTreatment(treatment, claim, rate, Record);
        }
        private sealed class JourneyTreatment : IJourneyTreatment
        {
            private readonly MedicalTreatment treatment;
            private readonly StockReservation claim;
            private readonly Func<string, string, double> rate;
            private readonly Action<string, string> record;
            private bool ended;
            internal JourneyTreatment(MedicalTreatment treatment, StockReservation claim, Func<string, string, double> rate, Action<string, string> record)
            { this.treatment = treatment; this.claim = claim; this.rate = rate; this.record = record; }
            public bool Advance(double seconds, ref uint random)
            {
                if (ended) throw new InvalidOperationException("Journey treatment already ended.");
                var result = treatment.Advance(seconds, rate, ref random, claim);
                if (result == TreatmentResult.InProgress) return true;
                if (result == TreatmentResult.Interrupted) { End(); return false; }
                ended = true;
                string detail = "야영 치료 · " + treatment.Procedure.Label + (result == TreatmentResult.Completed ? " 완료" : " 실패");
                record(treatment.ClinicianId, detail); record(treatment.PatientId, detail); return false;
            }
            public void End()
            {
                if (ended) return;
                ended = true;
                if (treatment.Procedure.RequiredItemId != null && !claim.Release()) throw new InvalidOperationException("Cannot release interrupted journey treatment material.");
            }
        }
    }
}
