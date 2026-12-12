namespace DungeonStory.World.Residents
{
    public readonly struct ResidentEquipmentTransport
    {
        public string Container { get; }
        public bool Returning { get; }
        public ResidentEquipmentTransport(string container, bool returning)
        { Container = container; Returning = returning; }
    }

    // Equipment owns intent and physical reservations. This action owns only execution.
    public interface IResidentEquipment
    {
        bool HasOrder(string actor);
        bool Begin(string actor, out string reason);
        bool TryReadTask(string actor, out long taskId, out ResidentEquipmentTransport? transport);
        void Failed(string actor, string reason);
        MovementResult ApproachTransport(string actor, ResidentEquipmentTransport transport, double seconds);
        bool Collect(string actor, long taskId, out string reason);
        bool AdvanceWear(string actor, long taskId, double seconds, out bool completed, out string reason);
    }

    internal sealed class ResidentEquipmentExecutor : ResidentExecutor
    {
        private const string TransportAction = "장비 운반";
        private const string WearAction = "장비 정리";

        internal override bool YieldsToCommittedWork => false;
        internal override bool IsAvailable(ResidentSystem system, ResidentAgent actor) => system.EquipmentWork?.HasOrder(actor.Id) == true;
        internal override bool Start(ResidentSystem system, ResidentAgent actor)
        {
            if (!IsAvailable(system, actor) || !actor.Worker.CanMoveForActivity) return false;
            if (!system.EquipmentWork.Begin(actor.Id, out var reason)) { actor.CareStatus = reason; return false; }
            if (!system.EquipmentWork.TryReadTask(actor.Id, out _, out var transport))
                return Fail(system, actor, "장비 작업이 만료됐습니다.");
            actor.CareStatus = null;
            actor.Phase = transport.HasValue ? TransportAction : WearAction;
            return true;
        }
        internal override bool Step(ResidentSystem system, ResidentAgent actor, double elapsed)
        {
            var work = system.EquipmentWork;
            if (work == null || !work.TryReadTask(actor.Id, out long taskId, out var transport)) return false;
            if (transport.HasValue)
            {
                actor.Phase = TransportAction;
                var movement = work.ApproachTransport(actor.Id, transport.Value, elapsed);
                if (movement == MovementResult.Moving) return true;
                if (movement != MovementResult.Arrived) return Fail(system, actor, "장비 운반 위치에 접근할 수 없습니다.");
                if (!work.Collect(actor.Id, taskId, out var error)) return Fail(system, actor, error);
                actor.Worker.PauseForItemHandling();
                system.Workers.StopActivityMovement(actor.Id);
            }
            actor.Phase = WearAction;
            if (!work.AdvanceWear(actor.Id, taskId, elapsed, out bool complete, out var reason))
                return Fail(system, actor, reason);
            if (complete) actor.Worker.PauseForItemHandling();
            return !complete;
        }
        private static bool Fail(ResidentSystem system, ResidentAgent actor, string reason)
        {
            actor.CareStatus = reason;
            system.EquipmentWork.Failed(actor.Id, reason);
            return false;
        }
        internal override void Stop(ResidentSystem system, ResidentAgent actor) => system.Workers.StopActivityMovement(actor.Id);
        // Intent is saved by Equipment; the next ordinary decision resumes its remaining work.
    }
}
