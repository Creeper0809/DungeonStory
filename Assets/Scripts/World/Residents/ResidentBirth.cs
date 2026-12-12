namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        public bool TryReadParents(string child, out string parent, out string otherParent) =>
            relationships.TryReadParents(child, out parent, out otherParent);

        internal bool TryWelcomeNewborn(string child, string parent, string other)
        {
            if (advancing || !IsAlliedResident(parent) || !IsAlliedResident(other) || profiles.ContainsKey(child) ||
                !Enroll(child, false)) return false;
            var infant = agents[child];
            relationships.RecordBirth(child, parent, other);
            var cell = infant.Worker.Cell;
            RecordHealthOutcome(child, $"출생 · 부모 {parent}, {other}", cell);
            RecordHealthOutcome(parent, $"자녀 출생 · {child}", cell);
            RecordHealthOutcome(other, $"자녀 출생 · {child}", cell);
            return true;
        }
    }
}
