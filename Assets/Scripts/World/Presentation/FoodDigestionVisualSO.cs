using System;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Food Digestion Visual")]
    public sealed class FoodDigestionVisualSO : ScriptableObject
    {
        [SerializeField, Min(.1f)] private float seconds = 24;
        [SerializeField, Range(1,16)] private int fragments = 5;
        [SerializeField, Min(.1f)] private float fragmentPixels = 1.7f;
        [SerializeField] private Color primary = new(.72f,.48f,.24f);
        [SerializeField] private Color secondary = new(.44f,.62f,.32f);
        [SerializeField, Range(0,1)] private float opacity = .85f;
        [SerializeField, Range(0,1)] private float bodyTint = .28f;
        [SerializeField, Min(.1f)] private float fadePower = 2;
        [SerializeField, Min(0)] private float driftPixels = .7f;
        [SerializeField, Min(0)] private float sinkPixels = 2;

        internal readonly struct Definition
        {
            internal readonly float Seconds, Size, Opacity, BodyTint, FadePower, Drift, Sink;
            internal readonly int Fragments;
            internal readonly Color Primary, Secondary;
            internal Definition(FoodDigestionVisualSO source)
            {
                Seconds=source.seconds; Size=source.fragmentPixels; Fragments=source.fragments;
                Primary=source.primary; Secondary=source.secondary; Opacity=source.opacity;
                BodyTint=source.bodyTint; FadePower=source.fadePower; Drift=source.driftPixels; Sink=source.sinkPixels;
            }
        }
        internal Definition Compile()
        {
            bool Range(float v,float min,float max) => float.IsFinite(v)&&v>=min&&v<=max;
            bool ColorValid(Color c) => Range(c.r,0,1)&&Range(c.g,0,1)&&Range(c.b,0,1);
            if(!Range(seconds,.1f,float.MaxValue)||fragments<1||fragments>16||
                !Range(fragmentPixels,.1f,128)||!ColorValid(primary)||!ColorValid(secondary)||
                !Range(opacity,0,1)||!Range(bodyTint,0,1)||!Range(fadePower,.1f,16)||
                !Range(driftPixels,0,128)||!Range(sinkPixels,0,128))
                throw new ArgumentException("Invalid food digestion visual: "+name);
            return new Definition(this);
        }
    }
}
