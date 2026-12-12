using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Medicine;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    [Serializable] public sealed class SavedMedicalTissueReturn
    { public string actor, instance, destination; public int x, y; }

    public sealed partial class MedicalOperations
    {
        private sealed class TissueReturn
        {
            internal string Actor, Instance, Destination;
            internal CellCoord Stand;
            internal ItemInstanceReservation Claim;
            internal EscortWorker Traveler;
            internal double Retry;
        }
        private readonly List<TissueReturn> tissueReturns = new();
        private readonly List<CellCoord> returnStands = new();
        private readonly List<string> returnStores = new();
        private readonly List<ItemInstanceView> selectableTissues = new();

        public void ReadTissueChoices(string procedure, int stage, string patient, string slot, List<MedicalTissueChoiceView> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            result.Clear();
            if (tissueBank == null || procedure == null || rules == null || !rules.TryGetValue(procedure, out var rule) ||
                stage < 0 || stage >= rule.StageCount || rule.GetStage(stage).IndividualInput == null) return;
            var step = rule.GetStage(stage);
            tissueBank.CollectCompatible(step, patient, slot, selectableTissues);
            foreach (var physical in selectableTissues)
                if (IsStoredTissue(physical) && tissueBank.TryReadChoice(step, patient, slot, physical.Id, out var choice)) result.Add(new MedicalTissueChoiceView(choice));
            selectableTissues.Clear();
        }
        private bool IsStoredTissue(ItemInstanceView item)
        {
            foreach (var source in workforce.Supplies)
                if (item.Container == IndividualContainerKey.Facility(source.Id)) return true;
            return false;
        }
        private bool CheckTissueSelections(MedicalProcedure rule, string patient, string slot, IReadOnlyList<MedicalTissueSelection> selections)
        {
            if (selections == null) return true;
            for (int i = 0; i < selections.Count; i++)
            {
                var selected = selections[i];
                if (selected.Stage < 0 || selected.Stage >= rule.StageCount || tissueBank == null ||
                    !tissueBank.TryReadChoice(rule.GetStage(selected.Stage), patient, slot, selected.Instance, out var view) ||
                    view.Item.Reserved || !IsStoredTissue(view.Item)) return false;
                for (int j = 0; j < i; j++)
                    if (selections[j].Stage == selected.Stage || selections[j].Instance == selected.Instance) return false;
            }
            return true;
        }

        private static string SelectedTissue(Rescue row, int stage)
        {
            if (row.TissueSelections != null)
                foreach (var choice in row.TissueSelections) if (choice.Stage == stage) return choice.Instance;
            return null;
        }
        private static SavedMedicalTissueSelection[] CaptureTissueSelections(Rescue row)
        {
            if (row.TissueSelections == null) return null;
            var result = new List<SavedMedicalTissueSelection>();
            foreach (var choice in row.TissueSelections)
                if (choice.Stage >= row.Stage) result.Add(new SavedMedicalTissueSelection { stage = choice.Stage, instance = choice.Instance });
            return result.ToArray();
        }
        private void RestoreTissueSelections(Rescue row, SavedMedicalTissueSelection[] saved)
        {
            if (saved == null || saved.Length == 0) return;
            if (row.RequestedProcedure == null) throw new ArgumentException("Organ selections have no medical request.");
            row.TissueSelections = new MedicalTissueSelection[saved.Length];
            for (int i = 0; i < saved.Length; i++)
            {
                var choice = saved[i];
                if (choice == null || choice.stage < row.Stage || choice.stage >= row.RequestedProcedure.StageCount ||
                    tissueBank == null || !tissueBank.TryReadChoice(row.RequestedProcedure.GetStage(choice.stage), row.Patient.Id,
                        row.RequestedSlot, choice.instance, out _)) throw new ArgumentException("Invalid selected surgical organ.");
                for (int j = 0; j < i; j++)
                    if (saved[j].stage == choice.stage || saved[j].instance == choice.instance) throw new ArgumentException("Duplicated surgical organ selection.");
                row.TissueSelections[i] = new MedicalTissueSelection(choice.stage, choice.instance);
            }
        }

        private bool CanRequestStages(MedicalProcedure rule, string patient, string slot)
        {
            if (!IsStageApplicable(rule, patient, slot, 0)) return false;
            for (int i = 1; i < rule.StageCount; i++)
            {
                var stage = rule.GetStage(i);
                // Later stages can require the missing slot created by an earlier extraction.
                // Validate the first physical transition now; every subsequent stage is checked on dispatch.
                if (stage.IndividualInput != null || stage.IndividualOutput != null) return tissueBank?.CanApply(stage, patient, slot) == true;
            }
            return true;
        }
        private bool IsStageApplicable(MedicalProcedure rule, string patient, string slot, int stage,
            MedicalTissueExchange exchange = null, bool requireCollected = true)
        {
            var step = rule.GetStage(stage);
            if (exchange != null && !requireCollected) return exchange.IsUsable;
            if (step.IndividualInput != null && exchange == null) return tissueBank?.CanApply(step, patient, slot) == true;
            return rule.IsApplicable(actors, patient, slot, stage, exchange);
        }
        private void ReturnTissue(string actor, MedicalTissueExchange exchange)
        {
            string id = exchange.Instance;
            exchange.Release();
            if (id == null || !individualItems.TryRead(id, out var view) || view.Container != IndividualContainerKey.Character(actor)) return;
            foreach (var pending in tissueReturns) if (pending.Instance == id) return;
            tissueReturns.Add(new TissueReturn { Actor = actor, Instance = id });
        }
        private void StopTissueReturn(TissueReturn row)
        {
            row.Traveler?.Release(); row.Traveler = null;
            if (row.Claim.State == StockReservationState.Held && !row.Claim.Release()) throw new InvalidOperationException("Lost medical return claim.");
            row.Claim = default; row.Destination = null; row.Retry = 1;
        }
        private void AdvanceTissueReturns(double seconds)
        {
            for (int i = tissueReturns.Count - 1; i >= 0; i--)
            {
                var row = tissueReturns[i];
                if (!individualItems.TryRead(row.Instance, out var physical) || physical.Container != IndividualContainerKey.Character(row.Actor))
                { StopTissueReturn(row); tissueReturns.RemoveAt(i); continue; }
                if (row.Traveler != null)
                {
                    if (row.Claim.State != StockReservationState.Held || !workforce.TryGet(row.Actor, out var worker))
                    { StopTissueReturn(row); continue; }
                    double elapsed = seconds;
                    var move = row.Traveler.MoveTo(row.Stand, ref elapsed);
                    if (move == MovementResult.Moving) continue;
                    if (move != MovementResult.Arrived || !workforce.TryGetSupply(row.Destination, out var store) ||
                        !store.Area.CanInteract(workforce.Navigation, worker.Policy, row.Stand) ||
                        !new ReservedIndividualDelivery(row.Actor, physical.Item, row.Claim)
                            .TryCollect(row.Actor, IndividualContainerKey.Facility(row.Destination), 1))
                    { StopTissueReturn(row); continue; }
                    worker.PauseForItemHandling();
                    StopTissueReturn(row); tissueReturns.RemoveAt(i);
                    record(row.Actor, "장기 보관", row.Stand); continue;
                }
                row.Retry = Math.Max(0, row.Retry - seconds);
                if (row.Retry > 0 || physical.Reserved || !workforce.TryGet(row.Actor, out var carrier) || !carrier.CanDispatchForCare || !available(row.Actor)) continue;
                row.Retry = 1;
                // Expired tissue remains a physical waste item at the carrier's location.
                if (physical.Spoiled)
                {
                    if (individualItems.TryReserve(row.Instance, row.Actor, null, out var disposal, use: StockUse.Disposal))
                    {
                        if (!disposal.DropAt(WorldSites.Local, carrier.Cell.X, carrier.Cell.Y)) { disposal.Release(); continue; }
                        carrier.PauseForItemHandling();
                        if (!disposal.Release()) throw new InvalidOperationException("Lost spoiled organ drop claim.");
                        tissueReturns.RemoveAt(i); record(row.Actor, "보존 기한이 지난 장기 내려놓음", carrier.Cell);
                    }
                    continue;
                }
                returnStands.Clear(); returnStores.Clear();
                foreach (var source in workforce.Supplies)
                {
                    if (!individualItems.CanReceive(IndividualContainerKey.Facility(source.Id), physical.Item)) continue;
                    var area = source.Area;
                    for (int s = 0; s < area.StandCount; s++)
                        if (area.AccessibleFrom(workforce.Navigation, carrier.Policy, s, area.Stand(s)))
                        { returnStands.Add(area.Stand(s)); returnStores.Add(source.Id); }
                }
                int selected = workforce.Navigation.CheapestWaypoint(carrier.Cell, carrier.Cell, carrier.Policy, returnStands);
                if (selected < 0) continue;
                string destination = returnStores[selected]; CellCoord stand = returnStands[selected];
                if (!individualItems.TryReserve(row.Instance, row.Actor, IndividualContainerKey.Facility(destination), out var claim)) continue;
                if (!workforce.TryReserveMedicalTravel(row.Actor, stand, out var traveler)) { claim.Release(); continue; }
                row.Claim = claim; row.Traveler = traveler; row.Stand = stand; row.Destination = destination;
            }
        }
        private SavedMedicalTissueReturn[] CaptureTissueReturns()
        {
            var rows = new SavedMedicalTissueReturn[tissueReturns.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var row = tissueReturns[i];
                if (row.Traveler != null && row.Claim.State != StockReservationState.Held) StopTissueReturn(row);
                rows[i] = new SavedMedicalTissueReturn { actor = row.Actor, instance = row.Instance,
                    destination = row.Destination, x = row.Traveler == null ? 0 : row.Stand.X, y = row.Traveler == null ? 0 : row.Stand.Y };
            }
            return rows;
        }
        private void RestoreTissueReturns(SavedMedicalTissueReturn[] rows, SavedMedicalTissue[] validatedTissues)
        {
            if (rows == null) return;
            var medicalInstances = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tissue in validatedTissues ?? Array.Empty<SavedMedicalTissue>()) medicalInstances.Add(tissue.instance);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var saved in rows)
            {
                if (saved == null || !medicalInstances.Contains(saved.instance) || !seen.Add(saved.instance) || !workforce.ContainsWorker(saved.actor) ||
                    !individualItems.TryRead(saved.instance, out var view) || view.Container != IndividualContainerKey.Character(saved.actor))
                    throw new ArgumentException("Invalid medical tissue return.");
                var row = new TissueReturn { Actor = saved.actor, Instance = saved.instance };
                if (!string.IsNullOrEmpty(saved.destination))
                {
                    row.Destination = saved.destination; row.Stand = new CellCoord(saved.x, saved.y);
                    if (!workforce.TryGetSupply(saved.destination, out var destination) || !workforce.ContainsCell(row.Stand) ||
                        !IsReturnApproach(destination, row.Stand) ||
                        !individualItems.TryResumeReservation(saved.instance, saved.actor, out row.Claim) ||
                        !row.Claim.ExpectsDestination(IndividualContainerKey.Facility(saved.destination)) ||
                        !workforce.TryRestoreMedicalTravel(saved.actor, out row.Traveler)) throw new ArgumentException("Invalid medical return journey.");
                }
                else if (view.Reserved || saved.x != 0 || saved.y != 0) throw new ArgumentException("Unbound medical return has a reservation.");
                tissueReturns.Add(row);
            }
        }
        private static bool IsReturnApproach(IMedicalSupply supply, CellCoord stand)
        {
            for (int i = 0; i < supply.Area.StandCount; i++)
                if (supply.Area.Stand(i) == stand) return true;
            return false;
        }
    }
}
