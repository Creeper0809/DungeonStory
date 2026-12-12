using System;
using DungeonStory.World.Content;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DungeonStory.World.Presentation
{
    // Owns only the world camera's temporary post-processing resources and restores camera settings.
    internal sealed class WorldSurfaceBloom : IDisposable
    {
        private readonly Camera camera;
        private readonly UniversalAdditionalCameraData data;
        private readonly GameObject root;
        private readonly Volume volume;
        private readonly VolumeProfile profile;
        private bool active, originalPost, originalHdr;
        private LayerMask originalMask;

        internal WorldSurfaceBloom(Camera camera, SurfaceLightingAppearance appearance)
        {
            this.camera = camera;
            data = camera.GetUniversalAdditionalCameraData();
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline == null || !pipeline.supportsHDR)
                throw new InvalidOperationException("Surface bloom requires the existing HDR URP pipeline.");
            root = new GameObject("World surface bloom") { hideFlags = HideFlags.HideAndDontSave };
            volume = root.AddComponent<Volume>();
            volume.isGlobal = true; volume.priority = 20; volume.enabled = false;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            volume.sharedProfile = profile;
            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.05f);
            bloom.intensity.Override(appearance.Enabled ? appearance.BloomIntensity : 0);
            bloom.scatter.Override(.25f);
            bloom.highQualityFiltering.Override(false);
        }
        internal void Begin()
        {
            if (active) return;
            active = true;
            originalPost = data.renderPostProcessing; originalHdr = camera.allowHDR; originalMask = data.volumeLayerMask;
            data.renderPostProcessing = true; camera.allowHDR = true;
            data.volumeLayerMask = originalMask | (1 << root.layer);
            volume.enabled = true;
        }
        internal void End()
        {
            if (!active) return;
            active = false; volume.enabled = false;
            data.renderPostProcessing = originalPost; camera.allowHDR = originalHdr; data.volumeLayerMask = originalMask;
        }
        public void Dispose()
        {
            End();
            // VolumeProfile owns its runtime component instances; release each explicitly.
            foreach (var component in profile.components) Destroy(component);
            Destroy(profile); Destroy(root);
        }
        private static void Destroy(UnityEngine.Object value)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
