using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [Serializable]
    public sealed class WaterAppearance
    {
        [SerializeField, InspectorName("Wet footprint tint")] private Color shallow = new Color(.20f, .40f, .44f, .76f);
        [SerializeField, HideInInspector] private Color deep = new Color(.07f, .17f, .25f, .88f);
        [SerializeField] private Color daylightGlint = new Color(.65f, .78f, .70f, 1);
        [SerializeField] private Color moonlightGlint = new Color(.53f, .67f, .81f, 1);
        [SerializeField, Range(.1f, 4)] private float depthFade = 1.8f;
        [SerializeField, Range(0, 1)] private float glintStrength = .48f;
        [SerializeField, Range(.1f, 2)] private float rippleLifetime = .8f;
        [SerializeField, Range(.05f, .5f)] private float rainRadius = .17f;
        [SerializeField, Range(.1f, .8f)] private float footRadius = .38f;
        [SerializeField, Range(0, 3)] private float refractionPixels = 1.5f;
        [SerializeField, Range(0, 2)] private float wavePixels = 1;
        [SerializeField, Range(.1f, 2)] private float waveSpeed = .65f;
        [SerializeField, Range(0, 1)] private float causticStrength = .18f;
        public float RefractionPixels => refractionPixels;
        public float WavePixels => wavePixels;
        public float WaveSpeed => waveSpeed;
        public float CausticStrength => causticStrength;
        public Color WetFootprintTint => shallow;
        public Color DaylightGlint => daylightGlint;
        public Color MoonlightGlint => moonlightGlint;
        public float DepthFade => depthFade;
        public float GlintStrength => glintStrength;
        public float RippleLifetime => rippleLifetime;
        public float RainRadius => rainRadius;
        public float FootRadius => footRadius;

        public void Validate()
        {
            if (!Valid(shallow) || !Valid(daylightGlint) || !Valid(moonlightGlint) ||
                !In(depthFade, .1f, 4) || !In(glintStrength, 0, 1) || !In(rippleLifetime, .1f, 2) ||
                !In(rainRadius, .05f, .5f) || !In(footRadius, .1f, .8f) ||
                !In(refractionPixels, 0, 3) || !In(wavePixels, 0, 2) ||
                !In(waveSpeed, .1f, 2) || !In(causticStrength, 0, 1))
                throw new InvalidOperationException("Invalid water appearance settings.");
        }
        private static bool In(float v, float min, float max) => float.IsFinite(v) && v >= min && v <= max;
        private static bool Valid(Color c) => In(c.r, 0, 1) && In(c.g, 0, 1) && In(c.b, 0, 1) && In(c.a, 0, 1);
    }
}
