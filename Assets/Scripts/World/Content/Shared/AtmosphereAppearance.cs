using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [Serializable]
    public sealed class AtmosphereAppearance
    {
        [SerializeField] private bool enabled = true;
        [SerializeField, Range(0, .5f)] private float distantHaze = .24f;
        [SerializeField, Range(.5f, 1)] private float distantSaturation = .72f;
        public float DistantHaze => distantHaze;
        public float DistantSaturation => distantSaturation;
        [SerializeField] private Color sunlight = new Color(.88f, .80f, .59f, 1);
        [SerializeField] private Color moonlight = new Color(.49f, .63f, .87f, 1);
        [SerializeField, Range(0, .2f)] private float sunOpacity = .085f, moonOpacity = .03f;
        [SerializeField, Range(-2, 2), Tooltip("Horizontal cells travelled per cell descended.")] private float slope = -.65f;
        [SerializeField, Range(1, 12), Tooltip("Distance between canopy openings; each opening has a main ray and a narrow companion.")] private float spacing = 7.6f;
        [SerializeField, Range(.2f, 3)] private float width = 1.15f;
        [SerializeField, Range(0, 1), Tooltip("Variation in shaft spacing, width and brightness. Stable in world space.")] private float irregularity = .9f;
        [SerializeField, Range(0, 1)] private float leafBreakup = .65f;
        [SerializeField, Range(0, 1)] private float dustDensity = .22f, dustOpacity = .5f;
        [SerializeField, Range(.01f, .2f)] private float driftSpeed = .055f;
        public bool Enabled => enabled;
        public Color Sunlight => sunlight;
        public Color Moonlight => moonlight;
        public float SunOpacity => sunOpacity;
        public float MoonOpacity => moonOpacity;
        public float Slope => slope;
        [SerializeField, Range(0, .8f)] private float sunShadowOpacity = .48f, moonShadowOpacity = .24f;
        public float SunShadowOpacity => sunShadowOpacity;
        public float MoonShadowOpacity => moonShadowOpacity;
        public float Spacing => spacing;
        public float Width => width;
        public float Irregularity => irregularity;
        public float LeafBreakup => leafBreakup;
        public float DustDensity => dustDensity;
        public float DustOpacity => dustOpacity;
        public float DriftSpeed => driftSpeed;
        internal void Validate()
        {
            if (!In(sunShadowOpacity,0,.8f) || !In(moonShadowOpacity,0,.8f) ||
                !In(distantHaze,0,.5f) || !In(distantSaturation,.5f,1) ||
                !Finite(sunlight) || !Finite(moonlight) || !In(sunOpacity,0,.2f) || !In(moonOpacity,0,.2f) ||
                !In(slope,-2,2) || !In(spacing,1,12) || !In(width,.2f,3) || !In(irregularity,0,1) || !In(leafBreakup,0,1) ||
                !In(dustDensity,0,1) || !In(dustOpacity,0,1) || !In(driftSpeed,.01f,.2f))
                throw new InvalidOperationException("Invalid atmosphere appearance values.");
        }
        private static bool In(float v,float a,float b) => float.IsFinite(v) && v>=a && v<=b;
        private static bool Finite(Color c) => In(c.r,0,1) && In(c.g,0,1) && In(c.b,0,1) && In(c.a,0,1);
    }
}
