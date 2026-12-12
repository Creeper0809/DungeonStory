namespace DungeonStory.World.Simulation
{
    public static class SimulationRandom
    {
        // Each simulation owns and persists its own nonzero xorshift32 state.
        public static double NextUnit(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state / 4294967296.0;
        }
    }
}
