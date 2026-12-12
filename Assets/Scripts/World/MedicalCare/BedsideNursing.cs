using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Medicine;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    public sealed partial class MedicalOperations
    {
        private readonly IResidentCare bedsideIntake;
        private readonly Func<string, string, bool> matchesItem;
        private readonly HashSet<string> wardStock = new(StringComparer.Ordinal);
        private readonly List<IntakeOffer> wardOffers = new();
        private double intakeReviewIn;
        private Action<string, IReadOnlyList<FoodExposureDose>> consumeFood;

        internal void BindFoodSafety(Action<string, IReadOnlyList<FoodExposureDose>> consume)
        {
            if (consumeFood != null) throw new InvalidOperationException("Medical food safety is already bound.");
            consumeFood = consume ?? throw new ArgumentNullException(nameof(consume));
        }
#if DUNGEONSTORY_GRID_RENDERED_QA
        private long intakeSearches;
        public long TakeIntakeSearchesForQa() { long value = intakeSearches; intakeSearches = 0; return value; }
#endif

        private readonly struct IntakeOffer : IComparable<IntakeOffer>
        {
            internal readonly CareRecipient Patient;
            private readonly BedsideIntakePriority priority;
            internal string Item => priority.Item;

            internal IntakeOffer(CareRecipient row, string item, double urgency)
            { Patient = row; priority = new BedsideIntakePriority(row.Patient.Id, item, urgency); }

            public int CompareTo(IntakeOffer other) => priority.CompareTo(other.priority);
        }

        private bool CanTakeIntake(CareRecipient row) => row is Rescue rescue ? rescue.Admitted && rescue.Vitals.IsConscious :
            row is ChildCare child && !child.Evacuating && CanHelpChild(row) && NeedsHelp(row, ResidentAutonomy.Eat);
        private bool CanAssignIntake(CareRecipient row) =>
            row.SupplyTrip == null && row.Traveler == null && row.Delivery == null && CanTakeIntake(row) &&
            (row is not ChildCare child || child.Carry == null) && !Occupies(row.Patient.Id);

        // Triage has already assigned transport and field aid. Compare the remaining
        // patients together before reserving the last available serving for any one of them.
        private void DispatchBedsideIntake(double seconds)
        {
            intakeReviewIn = Math.Max(0, intakeReviewIn - seconds);
            if (intakeReviewIn > 0) return;
            intakeReviewIn = 1;
            bool readStock = false;
            foreach (var row in careRecipients)
            {
                if (!CanAssignIntake(row)) continue;
                if (!readStock)
                {
                    foreach (var source in workforce.Supplies)
                    {
                        var inventory = source.Inventory;
                        for (int i = 0; i < inventory.StackCount; i++)
                        {
                            var stack = inventory.GetStack(i);
                            if (stack.Available > 0) wardStock.Add(stack.Item);
                        }
                    }
                    readStock = true;
                }
                foreach (string item in wardStock)
                    if (bedsideIntake.TryAssessBedsideIntake(row.Patient.Id, item, matchesItem, out double urgency))
                        wardOffers.Add(new IntakeOffer(row, item, urgency));
            }

            wardOffers.Sort();
#if DUNGEONSTORY_GRID_RENDERED_QA
            var navigation = workforce.Navigation;
            long before = navigation.RouteCpu.Searches;
#endif
            foreach (var offer in wardOffers)
            {
                var row = offer.Patient;
                if (!CanAssignIntake(row)) continue;
                AssignWorker(row, worker =>
                {
                    if (!supplyDispatch.TryDispatch(workforce, offer.Item, 1, worker, row.Patient.Cell, out var trip, out var traveler))
                        return false;
                    row.SupplyTrip = trip;
                    row.Traveler = traveler;
                    return true;
                });
            }
#if DUNGEONSTORY_GRID_RENDERED_QA
            intakeSearches += navigation.RouteCpu.Searches - before;
#endif
            wardOffers.Clear();
            wardStock.Clear();
            foreach (var child in children.Values) TryDispatchRest(child);
        }

        private void FinishBedsideIntake(CareRecipient row, WardDelivery delivery, string item)
        {
            var worker = delivery.Worker;
            if (!CanTakeIntake(row) || Occupies(row.Patient.Id) ||
                !AtBedside(worker, row.Patient.Cell) || !worker.CanServeFromCareBag(delivery.Carrier, item) ||
                !worker.ReserveFieldMaterial(item, 1, out var serving)) return;
            try
            {
                var exposures = serving.ReadFoodExposures();
                if (exposures.Count > 0 && consumeFood == null)
                    throw new InvalidOperationException("Medical food safety is not bound.");
                if (!serving.TryConsumeIf(() => bedsideIntake.TryCompleteBedsideIntake(row.Patient.Id, item, matchesItem))) return;
                if (exposures.Count > 0) consumeFood(row.Patient.Id, exposures);
                worker.ReturnRemainingCargo();
                if (row is ChildCare)
                {
                    record(row.Patient.Id, "보호자 급식 · " + worker.Id + " · " + item, row.Patient.Cell);
                    record(worker.Id, "보호자 급식 · " + row.Patient.Id + " · " + item, worker.Cell);
                }
                else record(worker.Id, row.Patient.Id + " · 병상 섭취 보조 · " + item, worker.Cell);
            }
            finally { serving.Release(); }
        }
    }
}
