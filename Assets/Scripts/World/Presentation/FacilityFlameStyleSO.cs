using System;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName="DungeonStory/World/Appearance/Facility Flame")]
    internal sealed class FacilityFlameStyleSO : ScriptableObject
    {
        [SerializeField] private Sprite[] frames=Array.Empty<Sprite>();
        [SerializeField] private Sprite glow;
        [SerializeField] private Vector2 basePixels=new(0,70);
        [SerializeField,Min(1)] private float framesPerSecond=12;
        [SerializeField,Min(.05f)] private float emberInterval=.17f,smokeInterval=.4f;
        [SerializeField,Range(0,1)] private float glowOpacity=.14f;
        [SerializeField,Range(0,.25f)] private float lightFlicker=.10f;
        [SerializeField,Min(.1f)] private float lightFlickerRadius=5;
        internal float LightFlicker=>lightFlicker;
        internal float LightFlickerRadius=>lightFlickerRadius;
        internal static int Seed(string id)
        {
            uint seed=2166136261;
            foreach(char c in id)seed=unchecked((seed^c)*16777619);
            return (int)(seed%1024);
        }
        internal static Vector4 Rhythm(double time)
        {
            float a=(float)(time*7.7%(Math.PI*2)),b=(float)(time*13.3%(Math.PI*2));
            return new Vector4(Mathf.Sin(a),Mathf.Cos(a),Mathf.Sin(b),Mathf.Cos(b));
        }
        internal static Vector4 Phase(int seed)
        {
            float p=seed*.17f;
            return new Vector4(Mathf.Cos(p)*2/3,Mathf.Sin(p)*2/3,Mathf.Cos(p*2)/3,Mathf.Sin(p*2)/3);
        }
        internal static float Pulse(double time,int seed)=>.91f+.09f*Vector4.Dot(Rhythm(time),Phase(seed));
        internal Sprite Glow=>glow;
        internal Vector2 BasePixels=>basePixels;
        internal float EmberInterval=>emberInterval;
        internal float SmokeInterval=>smokeInterval;
        internal float GlowOpacity=>glowOpacity;
        internal Sprite Frame(double time,int seed)=>frames[(int)((time*framesPerSecond+seed)%frames.Length)];
        internal void Validate()
        {
            if(frames.Length<2 || !glow || !float.IsFinite(framesPerSecond+emberInterval+smokeInterval+glowOpacity+basePixels.x+basePixels.y) ||
                framesPerSecond<=0 || emberInterval<=0 || smokeInterval<=0 || glowOpacity<0 || glowOpacity>1 ||
                !float.IsFinite(lightFlicker+lightFlickerRadius) || lightFlicker<0 || lightFlicker>.25f || lightFlickerRadius<=0)
                throw new InvalidOperationException("Incomplete facility flame artwork or timing: "+name);
            foreach(var frame in frames)if(!frame)throw new InvalidOperationException("Missing flame frame: "+name);
        }
    }
}
