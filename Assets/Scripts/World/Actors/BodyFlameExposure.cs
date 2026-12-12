using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentBodySystem
    {
        private Func<bool> hasFlames;
        private Func<CellCoord, (double damagePerSecond, double burningSeconds)> readFlames;
        internal void BindFlameExposure(Func<bool> active, Func<CellCoord, (double damagePerSecond, double burningSeconds)> read)
        {
            if (active == null || read == null || hasFlames != null) throw new InvalidOperationException("Bind body flame exposure once.");
            hasFlames = active; readFlames = read;
        }
        private void SampleFlames(double seconds)
        {
            bool flamesActive = hasFlames != null && hasFlames();
            if (!flamesActive && immersionDepth == null) return;
            foreach (var actor in population.Members)
            {
                var body = actor.Body;
                if (body == null || actor.OnExpedition) continue;
                SampleImmersion(actor, seconds);
                if (!flamesActive) continue;
                var exposure = readFlames(actor.Cell);
                if (!double.IsFinite(exposure.damagePerSecond) || exposure.damagePerSecond < 0 ||
                    !double.IsFinite(exposure.burningSeconds) || exposure.burningSeconds < 0)
                    throw new InvalidOperationException("Invalid flame exposure.");
                if (exposure.damagePerSecond == 0) continue;
                if (exposure.burningSeconds == 0) throw new InvalidOperationException("Flame damage requires a positive duration.");
                body.ApplyCombatStatus(0, 0, 0, exposure.burningSeconds, exposure.damagePerSecond);
                TrackRecovery(body);
            }
        }
        internal bool TrySuppressBurning(string id, double fraction)
        {
            var body = AttachmentBody(id);
            return body != null && body.SuppressBurning(fraction);
        }
    }
    public sealed partial class ActorPopulation
    {
        public void BindFlameExposure(Func<bool> active, Func<CellCoord, (double damagePerSecond, double burningSeconds)> read) =>
            Bodies.BindFlameExposure(active, read);
        public bool TrySuppressBurning(string id, double fraction) =>
            TryFindParticipant(id, out _) && Bodies.TrySuppressBurning(id, fraction);
    }
}
