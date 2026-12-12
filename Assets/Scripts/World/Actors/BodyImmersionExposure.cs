using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentBodySystem
    {
        private Func<CellCoord, float> immersionDepth;
        private Func<WorldActor, float> immersionPosture;
        internal void BindImmersion(Func<CellCoord, float> readDepth, Func<WorldActor, float> readPosture = null)
        {
            if (readDepth == null) throw new ArgumentNullException(nameof(readDepth));
            if (immersionDepth != null) throw new InvalidOperationException("Body immersion exposure is already bound.");
            immersionDepth = readDepth;
            immersionPosture = readPosture;
        }
        private void SampleImmersion(WorldActor actor, double seconds)
        {
            var body = actor.Body;
            if (immersionDepth == null || !body.Plan.UsesImmersion) return;
            float depth = immersionPosture != null ? immersionPosture(actor) : immersionDepth(actor.Cell);
            if (!float.IsFinite(depth) || depth < 0) throw new InvalidOperationException("Invalid body immersion depth.");
            body.AbsorbImmersion(depth, seconds, RecordHealthEvent);
            TrackRecovery(body);
        }
    }
    public sealed partial class ActorPopulation
    {
        public void BindImmersion(Func<CellCoord, float> readDepth, Func<WorldActor, float> readPosture = null) => Bodies.BindImmersion(readDepth, readPosture);
    }
}
