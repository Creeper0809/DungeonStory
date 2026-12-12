namespace DungeonStory.World.Residents
{
    // Equipment owns intent and physical reservations. This action owns only execution.
    public interface IResidentEquipment
    {
        bool HasOrder(string actor);
        bool Begin(string actor,out string reason);
        void Failed(string actor,string reason);
        MovementResult ApproachPickup(string actor, double seconds);
        bool Collect(string actor, out string reason);
        bool AdvanceWear(string actor, double seconds, out bool completed, out string reason);
    }

    internal sealed class ResidentEquipmentExecutor : ResidentExecutor
    {
        internal override bool YieldsToCommittedWork => false;
        internal override bool IsAvailable(ResidentSystem system, ResidentAgent actor) => system.EquipmentWork?.HasOrder(actor.Id) == true;
        internal override bool Start(ResidentSystem system, ResidentAgent actor)
        {
            if (!IsAvailable(system, actor) || !actor.Worker.CanMoveForActivity) return false;
            if(!system.EquipmentWork.Begin(actor.Id,out var reason)){actor.CareStatus=reason;return false;}
            actor.CareStatus=null;
            actor.Phase = "장비 운반";
            return true;
        }
        internal override bool Step(ResidentSystem system, ResidentAgent actor, double elapsed)
        {
            if (!IsAvailable(system, actor)) return false;
            if (actor.Phase != "장비 정리")
            {
                var movement = system.EquipmentWork.ApproachPickup(actor.Id, elapsed);
                if (movement == MovementResult.Moving) return true;
                if (movement != MovementResult.Arrived) { actor.CareStatus = "장비 운반 위치에 접근할 수 없습니다.";system.EquipmentWork.Failed(actor.Id,actor.CareStatus); return false; }
                if (!system.EquipmentWork.Collect(actor.Id, out var error)) { actor.CareStatus = error;system.EquipmentWork.Failed(actor.Id,error); return false; }
                actor.Worker.PauseForItemHandling();
                system.Workers.StopActivityMovement(actor.Id);
                actor.Phase = "장비 정리";
            }
            if (!system.EquipmentWork.AdvanceWear(actor.Id, elapsed, out bool complete, out var reason))
            { actor.CareStatus = reason;system.EquipmentWork.Failed(actor.Id,reason); return false; }
            if (complete) actor.Worker.PauseForItemHandling();
            return !complete;
        }
        internal override void Stop(ResidentSystem system, ResidentAgent actor) => system.Workers.StopActivityMovement(actor.Id);
        // Intent is saved by Equipment; the next ordinary decision resumes its remaining work.
    }
}
