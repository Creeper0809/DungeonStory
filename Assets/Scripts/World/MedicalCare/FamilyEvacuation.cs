using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    public sealed partial class MedicalOperations
    {
        // A walking child already participates in the resident evacuation tree.
        private void AdvanceFamilyEvacuation(ChildCare child, double seconds)
        {
            var body = child.Patient;
            if ((body.Autonomy & ResidentAutonomy.Move) != 0 || !CanHelpChild(child))
            {
                if (child.Evacuating) ReleaseEvacuation(child);
                return;
            }
            if (!child.Evacuating)
            {
                if (!bedsideIntake.IsDangerous(body.Cell)) return;
                if (child.Delivery is { } route)
                {
                    route.Remove(child);
                    if (route.Stops.Count == 0) FinishDelivery(route);
                }
                EndChildTask(child);
                child.Evacuating = true;
            }
            if (bedsideIntake.IsClear(body.Cell))
            {
                if (child.Carry?.Carrying == true && body.Cell == child.Refuge) RecordFamilyArrival(child);
                ReleaseEvacuation(child);
                return;
            }
            if (child.Carry != null && (!actors.TryFind(child.Helper, out var guardian) || guardian.IsDowned ||
                !CanCareFor(child, child.Helper)))
                ReleaseGuardian(child);

            child.EvacuationRetry = Math.Max(0, child.EvacuationRetry - seconds);
            if (child.EvacuationRetry > 0) return;
            if (child.Carry == null)
            {
                if (!AssignWorker(child, worker => workforce.TryCarryToRefuge(worker.Id, body.Id,
                    bedsideIntake.IsClear, bedsideIntake.InterruptForFamilyEvacuation, out child.Refuge, out child.Carry),
                    urgentEvacuation: true))
                { child.EvacuationRetry = 1; return; }
            }
            if (!bedsideIntake.IsClear(child.Refuge))
            {
                // The environment may have changed during the approach or while the world was saved.
                if (!workforce.TryGet(child.Helper, out var worker) ||
                    workforce.Navigation.FindNearest(body.Cell, worker.Policy, bedsideIntake.IsClear,
                        out child.Refuge).Status != PathStatus.Success)
                { ReleaseGuardian(child); child.EvacuationRetry = 1; return; }
            }
            var move = child.Carry.Advance(child.Refuge, ref seconds);
            if (move == MovementResult.Moving) return;
            if (move == MovementResult.Arrived)
            {
                RecordFamilyArrival(child);
                ReleaseEvacuation(child);
                return;
            }
            ReleaseGuardian(child);
            child.EvacuationRetry = 1;
        }

        private void RecordFamilyArrival(ChildCare child)
        {
            record(child.Patient.Id, "보호자 동반 대피 · " + child.Helper, child.Patient.Cell);
            record(child.Helper, "보호자 동반 대피 · " + child.Patient.Id, child.Patient.Cell);
        }

        private static void ReleaseGuardian(ChildCare child)
        {
            child.Carry?.Release();
            child.Carry = null;
            child.Helper = null;
        }

        private static void ReleaseEvacuation(ChildCare child)
        {
            ReleaseGuardian(child);
            child.Evacuating = false;
            child.EvacuationRetry = 0;
        }
    }
}
