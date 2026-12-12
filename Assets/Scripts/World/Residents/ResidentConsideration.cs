namespace DungeonStory.World.Residents
{
    internal readonly struct ResidentDecisionContext
    {
        private readonly ResidentNeeds needs;
        internal readonly bool FreeTime, WorkAvailable;

        internal ResidentDecisionContext(ResidentNeeds needs, bool freeTime, bool workAvailable)
        { this.needs = needs; FreeTime = freeTime; WorkAvailable = workAvailable; }
        internal double NeedDeficit(int index) => needs.DeficitFraction(index);
        internal HygieneReading Hygiene => needs.Hygiene;
    }

    internal abstract class ResidentConsideration
    {
        internal abstract double Evaluate(in ResidentDecisionContext state);
    }

    internal sealed class HygieneConsideration : ResidentConsideration
    {
        private readonly bool hands;
        internal HygieneConsideration(bool hands = false) => this.hands = hands;
        internal override double Evaluate(in ResidentDecisionContext state) => !state.Hygiene.Enabled ? 0 : hands ? (state.Hygiene.DirtyHands ? 1 : 0) :
            state.Hygiene.Body == BodyCleanliness.Foul ? 1 : state.Hygiene.Body == BodyCleanliness.Dusty ? .45 : 0;
    }

    internal sealed class ResidentLinearConsideration : ResidentConsideration
    {
        private readonly int needSlot;
        private readonly double needWeight, freeTimeWeight, workAvailableWeight;

        internal ResidentLinearConsideration(int needSlot, double needWeight, double freeTimeWeight, double workAvailableWeight)
        {
            this.needSlot = needSlot;
            this.needWeight = needWeight;
            this.freeTimeWeight = freeTimeWeight;
            this.workAvailableWeight = workAvailableWeight;
        }

        internal override double Evaluate(in ResidentDecisionContext state) =>
            (needSlot >= 0 ? needWeight * state.NeedDeficit(needSlot) : 0) + (state.FreeTime ? freeTimeWeight : 0) + (state.WorkAvailable ? workAvailableWeight : 0);
    }
}
