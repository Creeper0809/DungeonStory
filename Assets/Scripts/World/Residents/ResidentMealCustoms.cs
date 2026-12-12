using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    // The actual activity retains its movement, supplies and completion authority.
    public enum ResidentActivityKind { Consumption = 0, FacilityUse = 1 }

    public interface IResidentActivityCustoms
    {
        bool Advance(ResidentActivityKind kind, string actor, string activity, string facility, string item, CellCoord cell, double seconds, out string label);
        void Complete(string actor, CellCoord cell);
        void Cancel(string actor);
    }

    public sealed partial class ResidentSystem
    {
        public event System.Action<ResidentActivityKind, string, string, string, long, CellCoord> ActivityCompleted;
        internal void NotifyActivityCompleted(ResidentAgent actor, ResidentActivityKind kind) =>
            ActivityCompleted?.Invoke(kind, actor.Id, actor.Activity.Id, actor.Target, actor.ActivitySerial, actor.Worker.Cell);
        internal IResidentActivityCustoms ActivityCustoms { get; private set; }
        internal void BindActivityCustoms(IResidentActivityCustoms value) => ActivityCustoms = value;
    }
}
