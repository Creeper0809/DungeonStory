using System;
using System.Collections.Generic;
using DungeonStory.Tests.WorldContracts;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class HaulReservationVerification
    {
        public static void RunForBatch()
        {
            var failures = new List<Exception>();
            int passed = 0;

            Check("first line, source rejection", HaulBookingContractTests.FirstPickupRejectionReleasesDestination);
            Check("mixed restore, second source rejection",
                () => HaulBookingContractTests.RejectedSecondRestoreLineReleasesAllClaims(false));
            Check("mixed restore, second destination rejection",
                () => HaulBookingContractTests.RejectedSecondRestoreLineReleasesAllClaims(true));
            Check("loaded restore, incoming claims only", HaulBookingContractTests.RestoredCargoKeepsOnlyItsDestinationClaims);
            Check("warehouse withdrawal respects outgoing claims",
                WorldPublicContractTests.CommissionedWarehouseTracksOneReservedStockThroughBothCommands);
            Check("cancel before pickup", StagedConstructionTests.CancellingBeforePickupReleasesWarehouseStockAndFootprint);
            Check("cancel after pickup and reload", OperationsAuditTests.CancellingLoadedDeliveryReturnsOnlyItsPhysicalCargoAfterReload);
            Check("retry after source receives stock",
                () => RestockBeltTests.RestockRetriesWhenSourceOrDestinationBecomesAvailable(false));
            Check("retry after destination gains space",
                () => RestockBeltTests.RestockRetriesWhenSourceOrDestinationBecomesAvailable(true));
            Check("ground haul claims the last slot first", () => RestockBeltTests.LastStorageSlotGoesToTheFirstWorker(true));
            Check("facility restock claims the last slot first", () => RestockBeltTests.LastStorageSlotGoesToTheFirstWorker(false));
            foreach (RestockBeltTests.MixedRoute route in Enum.GetValues(typeof(RestockBeltTests.MixedRoute)))
                Check("mixed load across reload, " + route, () => RestockBeltTests.MixedDestinationsKeepTheirOwnReservations(route));

            if (failures.Count > 0)
                throw new AggregateException($"Haul reservations: {passed} passed, {failures.Count} failed.", failures);
            Debug.Log($"HAUL_RESERVATIONS=PASS cases={passed}");

            void Check(string name, Action verify)
            {
                try
                {
                    verify();
                    passed++;
                    Debug.Log("Haul reservations PASS: " + name);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Haul reservations FAIL: {name}\n{ex}");
                    failures.Add(new InvalidOperationException(name, ex));
                }
            }
        }
    }
}
