using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [Serializable]
    public sealed class SurfaceLightingAppearance
    {
        [SerializeField] private bool enabled = true;
        [SerializeField] private Color moonTint = new(.55f, .7f, .94f, 1);
        [SerializeField] private Color warmTint = new(1, .73f, .4f, 1);
        [SerializeField] private Color sunTint = new(1, .88f, .65f, 1);
        [SerializeField, Range(0, 1)] private float sunStrength = .24f;
        [SerializeField, Range(0, .3f)] private float daylightWarmth = .09f;
        [SerializeField, Range(0, .3f)] private float daylightContrast = .08f;
        [SerializeField, Range(0, .5f)] private float bloomIntensity = .16f;
        [SerializeField, Range(1, 3)] private float metalPeak = 1.8f;
        public Color SunTint => sunTint;
        public float SunStrength => sunStrength;
        public float DaylightWarmth => daylightWarmth;
        public float DaylightContrast => daylightContrast;
        public float BloomIntensity => bloomIntensity;
        public float MetalPeak => metalPeak;
        [SerializeField, Range(0, 1)] private float moonStrength = .30f, lampStrength = .22f, metalStrength = .24f;
        [SerializeField, Range(2, 20)] private float glintSeconds = 7;
        public bool Enabled => enabled;
        public Color MoonTint => moonTint;
        public Color WarmTint => warmTint;
        public float MoonStrength => moonStrength;
        public float LampStrength => lampStrength;
        public float MetalStrength => metalStrength;
        public float GlintSeconds => glintSeconds;
        internal void Validate()
        {
            if (!Finite(sunTint) || !In(sunStrength, 0, 1) || !In(daylightWarmth, 0, .3f) ||
                !In(daylightContrast, 0, .3f) || !In(bloomIntensity, 0, .5f) || !In(metalPeak, 1, 3) ||
                !Finite(moonTint) || !Finite(warmTint) || !In(moonStrength, 0, 1) ||
                !In(lampStrength, 0, 1) || !In(metalStrength, 0, 1) || !In(glintSeconds, 2, 20))
                throw new InvalidOperationException("Invalid surface lighting appearance.");
        }
        private static bool In(float v, float lo, float hi) => float.IsFinite(v) && v >= lo && v <= hi;
        private static bool Finite(Color c) => In(c.r, 0, 1) && In(c.g, 0, 1) && In(c.b, 0, 1) && In(c.a, 0, 1);
    }
}
