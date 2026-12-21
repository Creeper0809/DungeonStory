namespace DungeonStory.World.Industry
{
    public abstract class DefenseEligibility
    {
        public abstract bool Allows(bool hostile, bool unauthorized);
        public virtual bool AllowsDummy => false;
        public static DefenseEligibility Hostile { get; } = new HostilePolicy();
        public static DefenseEligibility Unauthorized { get; } = new UnauthorizedPolicy();
        public static DefenseEligibility Any { get; } = new AnyPolicy();
        private sealed class HostilePolicy : DefenseEligibility
        { public override bool Allows(bool hostile, bool unauthorized) => hostile; }
        private sealed class UnauthorizedPolicy : DefenseEligibility
        { public override bool Allows(bool hostile, bool unauthorized) => unauthorized; }
        private sealed class AnyPolicy : DefenseEligibility
        { public override bool Allows(bool hostile, bool unauthorized) => true; }
    }
}
