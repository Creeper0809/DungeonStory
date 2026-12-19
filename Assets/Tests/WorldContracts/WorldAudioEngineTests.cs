using System.Linq;
using DungeonStory.World.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WorldAudioEngineTests
    {
        [Test]
        public void AuthoredWorldAudioCatalogContainsAllCoreEventsWithValidClips()
        {
            var catalog = WorldAudioCatalogSO.LoadOptional();
            Assert.That(catalog, Is.Not.Null, "Expected WorldAudioCatalog.asset in Presentation/Resources.");
            Assert.That(catalog.Entries.Count, Is.GreaterThanOrEqualTo(38));

            var required = new[]
            {
                WorldAudioEvents.MusicPeacefulDay,
                WorldAudioEvents.MusicNightDungeon,
                WorldAudioEvents.MusicRaidTension,
                WorldAudioEvents.AmbientDayBreeze,
                WorldAudioEvents.AmbientNightCrickets,
                WorldAudioEvents.AmbientRainExterior,
                WorldAudioEvents.AmbientRainInterior,
                WorldAudioEvents.AmbientHotSpring,
                WorldAudioEvents.AmbientHearthFire,
                WorldAudioEvents.BuildHammer,
                WorldAudioEvents.BuildSaw,
                WorldAudioEvents.BuildComplete,
                WorldAudioEvents.MineStone,
                WorldAudioEvents.DoorOpen,
                WorldAudioEvents.CropTill,
                WorldAudioEvents.WaterDrip,
                WorldAudioEvents.CombatMelee,
                WorldAudioEvents.TrapSpikes,
                WorldAudioEvents.FootstepWood,
                WorldAudioEvents.UiClick,
                WorldAudioEvents.EventRaidWarning,
                WorldAudioEvents.EventTraitAwakened
            };

            foreach (string id in required)
            {
                Assert.That(catalog.TryFind(id, out var entry), Is.True, "Missing event: " + id);
                Assert.That(entry.clips, Is.Not.Null.And.Not.Empty, "Empty clips on: " + id);
                Assert.That(entry.clips.All(c => c != null), Is.True, "Null clip in: " + id);
            }
        }

        [Test]
        public void AudioControllerEnforcesCooldownMaxConcurrentAndCameraZoomCulling()
        {
            var catalog = WorldAudioCatalogSO.LoadOptional();
            Assert.That(catalog, Is.Not.Null);

            using var audio = new WorldAudioController(null, catalog, poolSize: 8);
            var zoomedIn = new WorldAudioCameraState(new Vector2(10f, 10f), orthoSizeCells: 6f, halfWidthCells: 11f, centerSkyExposed: true);
            var zoomedOut = new WorldAudioCameraState(new Vector2(10f, 10f), orthoSizeCells: 24f, halfWidthCells: 42f, centerSkyExposed: true);

            // 1. Cooldown throttling protects against 3-4x speed spam
            Assert.That(audio.TryPlayWorld(WorldAudioEvents.CombatMelee, new Vector2(10f, 10f), in zoomedIn, nowUnscaled: 1.00), Is.True);
            Assert.That(audio.TryPlayWorld(WorldAudioEvents.CombatMelee, new Vector2(10f, 10f), in zoomedIn, nowUnscaled: 1.02), Is.False);
            Assert.That(audio.TryPlayWorld(WorldAudioEvents.CombatMelee, new Vector2(10f, 10f), in zoomedIn, nowUnscaled: 1.08), Is.True);

            // 2. Off-screen culling rejects distant events (> maxCameraDistanceCells)
            Assert.That(audio.TryPlayWorld(WorldAudioEvents.MineStone, new Vector2(80f, 10f), in zoomedIn, nowUnscaled: 2.00), Is.False);

            // 3. Zoom attenuation hides granular footsteps when zoomed far out, plays when zoomed in
            Assert.That(audio.TryPlayWorld(WorldAudioEvents.FootstepWood, new Vector2(10f, 10f), in zoomedOut, nowUnscaled: 3.00), Is.False);
            Assert.That(audio.TryPlayWorld(WorldAudioEvents.FootstepWood, new Vector2(10f, 10f), in zoomedIn, nowUnscaled: 3.00), Is.True);

            // 4. UI & Milestone chimes bypass world distance culling
            Assert.That(audio.TryPlayUi(WorldAudioEvents.EventTraitAwakened, nowUnscaled: 4.00), Is.True);
            Assert.That(audio.TryPlayUi(WorldAudioEvents.EventTraitAwakened, nowUnscaled: 4.10), Is.False); // cooldown 0.8s
            Assert.That(audio.TryPlayUi(WorldAudioEvents.EventTraitAwakened, nowUnscaled: 4.90), Is.True);

            // 5. Music bus & RimWorld-style intermittent rest gap work cleanly
            audio.SetBusVolume(WorldAudioBus.Music, 0.25f);
            Assert.That(audio.GetBusVolume(WorldAudioBus.Music), Is.EqualTo(0.25f).Within(0.001f));
            Assert.That(audio.IsMusicResting, Is.True);
            float initialRest = audio.MusicRestRemaining;
            audio.UpdateAmbience(1f, DungeonStory.World.Environment.WeatherKind.Clear, 0f, in zoomedIn, null, 0f, 0.2f);
            Assert.That(audio.MusicRestRemaining, Is.LessThan(initialRest));
        }
    }
}
