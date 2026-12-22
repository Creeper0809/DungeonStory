using System;
using DungeonStory.World.Runtime;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Cosmetic residue only. Owned by the visible figure; resets on view/world teardown.
    // Does not alter inventory, protection, physiology or saved contamination state.
    internal sealed class CharacterConditionDetails
    {
        private double lastTime;
        private bool observed;
        private float dirt, blood;
        private double wetTime;
        private bool wetObserved;
        internal float Rain { get; private set; }
        internal float Elapsed { get; private set; }
        internal Vector3 Wetness { get; private set; }
        internal void ObserveWeather(GridWorld world, DungeonStory.World.Spatial.CellCoord cell, DungeonWaterView water, CharacterWetnessSO profile, string actor = null)
        {
            if(!profile) {Wetness=Vector3.zero;return;}
            double now=world.Facilities.SimulatedSeconds;
            float dt=wetObserved?(float)Math.Max(0,now-wetTime):0;
            wetTime=now;wetObserved=true;
            float rain=world.Weather.Kind==WeatherKind.Rain && water!=null && water.IsRainExposed(cell)?world.Weather.PrecipitationIntensity:0;
            // Keep the existing standing-water wetting response as well as exposed rain and #wet combat status.
            if(world.Liquids!=null && world.Liquids.DepthAt(cell)>.03f) rain=1;
            if(!string.IsNullOrEmpty(actor) && world.Bodies.ReadCombatStatus(actor, "#wet") > 0) rain = Mathf.Max(rain, 2.5f);
            Rain=rain;Elapsed=dt;
            var value=Wetness;
            for(int i=0;i<3;i+=2) value[i]=Mathf.Clamp01(value[i]+(rain>0?dt*rain/profile.Soaking[i]:-dt/profile.Drying[i]));
            Wetness=value;
        }
        private long lastInjury;
        private double lastBloodLoss;
        private bool observedBody;
        internal int Read(GridWorld world, string actor, DungeonWaterView water)
        {
            double now = world.Facilities.SimulatedSeconds;
            double elapsed = observed && now >= lastTime ? Math.Min(now - lastTime, 2) : 0;
            observed = true; lastTime = now;
            dirt = Mathf.Max(0, dirt - (float)elapsed / 300);
            blood = Mathf.Max(0, blood - (float)elapsed / 180);
            if (world.Bodies.TryReadVitals(actor, out var vitals))
            {
                long injury = world.Bodies.InjuryRevision(actor);
                if (observedBody && injury > lastInjury && vitals.BloodLoss > lastBloodLoss)
                    blood = Mathf.Min(1, blood + .6f);
                lastInjury = injury; lastBloodLoss = vitals.BloodLoss; observedBody = true;
            }
            else observedBody = false;
            if (world.Construction.Workforce.TryReadWorker(actor, out var worker) && !worker.ExternalDispatch)
            {
                if (worker.Stage == ConstructionWorkerStage.Building || worker.Stage == ConstructionWorkerStage.Harvesting)
                    dirt = Mathf.Min(1, dirt + (float)elapsed / 18);
            }
            return Tier(dirt) << 2 | Tier(blood) << 4;
        }
        private static int Tier(float value) => value < .15f ? 0 : value < .55f ? 1 : 2;
    }
}
