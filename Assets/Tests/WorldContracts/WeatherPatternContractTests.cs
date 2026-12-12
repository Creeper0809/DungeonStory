using System;
using DungeonStory.World.Environment;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WeatherPatternContractTests
    {
        private static WeatherDefinition Wet(int seed = 11) => new WeatherDefinition(seed, 120, 80, 80, 10, 1, 1, 1, .4f);

        [Test] public static void RainSnowClearAndSmoothBoundaries()
        {
            var weather = new WeatherPattern(Wet());
            int first = -1, last = -1;
            for (int minute = 0; minute <= 120; minute++)
            {
                var rain = weather.Read(minute, 10);
                Assert.That(rain.Intensity, Is.InRange(0f, 1f));
                Assert.That(rain.LightMultiplier, Is.InRange(.4f, 1f));
                if (rain.Kind == WeatherKind.Clear) continue;
                if (first < 0) first = minute;
                last = minute;
                Assert.That(rain.Kind, Is.EqualTo(WeatherKind.Rain));
                Assert.That(weather.Read(minute, 0).Kind, Is.EqualTo(WeatherKind.Snow));
                Assert.That(weather.Read(minute, -.01f).Kind, Is.EqualTo(WeatherKind.Snow));
                Assert.That(weather.Read(minute, .01f).Kind, Is.EqualTo(WeatherKind.Rain));
            }
            Assert.That(first, Is.GreaterThan(0));
            Assert.That(weather.Read(first - 1, 10).Intensity, Is.Zero);
            Assert.That(weather.Read(first, 10).Intensity, Is.LessThan(.1f));
            Assert.That(weather.Read(first + 9, 10).Intensity, Is.EqualTo(1));
            Assert.That(weather.Read(last, 10).Intensity, Is.LessThan(.1f));
            Assert.That(weather.Read(last + 1, 10).Kind, Is.EqualTo(WeatherKind.Clear));
            var dry = new WeatherPattern(new WeatherDefinition(1, precipitationProbability: 0));
            Assert.That(dry.Read(123456, -20).Kind, Is.EqualTo(WeatherKind.Clear));
            Assert.That(dry.Read(123456, -20).LightMultiplier, Is.EqualTo(1));
        }

        [Test] public static void RepeatedReadsSeedsAndSavedProfileRoundTrip()
        {
            var weather = new WeatherPattern(new WeatherDefinition(77));
            var saved = JsonUtility.FromJson<SavedWeatherProfile>(JsonUtility.ToJson(weather.Capture()));
            var restored = new WeatherPattern(saved.Restore());
            saved.seed = 123; // DTO mutation cannot modify either runtime definition.
            var other = new WeatherPattern(new WeatherDefinition(78));
            bool differs = false, sawWet = false, sawDry = false;
            for (long minute = 0; minute < 1440 * 30; minute += 7)
            {
                var reading = weather.Read(minute, 5);
                var replay = restored.Read(minute, 5);
                Assert.That(replay.Kind, Is.EqualTo(reading.Kind));
                Assert.That(replay.Intensity, Is.EqualTo(reading.Intensity));
                Assert.That(replay.LightMultiplier, Is.EqualTo(reading.LightMultiplier));
                weather.Read(minute + 100000, -5); // Arbitrary sampling order leaves the result unchanged.
                Assert.That(weather.Read(minute, 5).Intensity, Is.EqualTo(reading.Intensity));
                differs |= other.Read(minute, 5).Intensity != reading.Intensity;
                sawWet |= reading.Kind == WeatherKind.Rain; sawDry |= reading.Kind == WeatherKind.Clear;
            }
            Assert.That(differs && sawWet && sawDry, Is.True);
            Assert.That(weather.Read(long.MaxValue, 5).Intensity, Is.InRange(0f, 1f));
        }

        [Test] public static void InvalidParametersAndSavedDataAreRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherDefinition(1, cycleMinutes: 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherDefinition(1, minimumPrecipitationMinutes: 400));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherDefinition(1, transitionMinutes: 61));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherDefinition(1, precipitationProbability: float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherDefinition(1, precipitationProbability: 1.01f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherDefinition(1, minimumIntensity: .9f, maximumIntensity: .8f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherDefinition(1, overcastLightMultiplier: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherDefinition(1, snowTemperature: float.PositiveInfinity));
            Assert.Throws<ArgumentNullException>(() => new WeatherPattern(null));
            var weather = new WeatherPattern(Wet());
            Assert.Throws<ArgumentOutOfRangeException>(() => weather.Read(-1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => weather.Read(0, float.NaN));
            var invalid = weather.Capture(); invalid.transitionMinutes = 0;
            Assert.Throws<ArgumentOutOfRangeException>(() => invalid.Restore());
            Assert.That(weather.Definition.TransitionMinutes, Is.EqualTo(10));
        }
        public static void Verify()
        { RainSnowClearAndSmoothBoundaries(); RepeatedReadsSeedsAndSavedProfileRoundTrip(); InvalidParametersAndSavedDataAreRejected(); }
    }
}
