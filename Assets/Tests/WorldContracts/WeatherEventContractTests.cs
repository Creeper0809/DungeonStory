using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WeatherEventContractTests
    {
        private static WeatherDefinition Mixed()
        {
            var clear = new WeatherEventDefinition("weather:fair", "갠 하늘", WeatherKind.Clear);
            var mist = new WeatherEventDefinition("weather:mist", "독안개", WeatherKind.Clear,
                .5f, -4, .8f, new Color32(60, 130, 90, 255), 2,
                new[] { new OutdoorGas("gas.mist", 40) });
            var rain = new WeatherEventDefinition("weather:colored-rain", "유색 비", WeatherKind.Rain, .6f, 2, .1f);
            var snow = new WeatherEventDefinition("weather:colored-snow", "유색 눈", WeatherKind.Snow, .4f);
            return new WeatherDefinition(37, clear, new[] {
                new WeatherWeightedChoice(mist, mist, 3), new WeatherWeightedChoice(rain, snow, 1) },
                cycleMinutes: 120, minimumPrecipitationMinutes: 120, maximumPrecipitationMinutes: 120,
                transitionMinutes: 2, precipitationProbability: 1, minimumIntensity: 1, maximumIntensity: 1);
        }

        [Test]
        public static void PhysicalPrecipitationAndWeatherOutputsRemainSeparate()
        {
            AssertReading(default, WeatherReading.Clear);
            var pattern = new WeatherPattern(Mixed());
            var mist = pattern.Read(121, 10);
            Assert.That(mist.Id, Is.EqualTo("weather:mist"));
            Assert.That(mist.DisplayName, Is.EqualTo("독안개"));
            Assert.That(mist.Kind, Is.EqualTo(WeatherKind.Clear));
            Assert.That(mist.Intensity, Is.EqualTo(.5f));
            Assert.That(mist.PrecipitationIntensity, Is.Zero);
            Assert.That(mist.LightMultiplier, Is.EqualTo(.75f));
            Assert.That(mist.TemperatureOffset, Is.EqualTo(-2));
            Assert.That(mist.FogOpacity, Is.EqualTo(.4f));
            Assert.That(mist.FogColor, Is.EqualTo(new Color32(60, 130, 90, 255)));
            Assert.That(mist.WindMultiplier, Is.EqualTo(1.5f));
            Assert.That(mist.OutdoorGases[0].Channel, Is.EqualTo("gas.mist"));
            Assert.That(mist.OutdoorGases[0].Concentration * mist.Intensity, Is.EqualTo(20));
            var rain = pattern.Read(1, 10);
            Assert.That(rain.Id, Is.EqualTo("weather:colored-rain"));
            Assert.That(rain.Kind, Is.EqualTo(WeatherKind.Rain));
            Assert.That(rain.PrecipitationIntensity, Is.EqualTo(rain.Intensity).And.GreaterThan(0));
            Assert.That(rain.OutdoorGases, Is.Empty);
            var clear = pattern.Read(120, 10);
            Assert.That(clear.Id, Is.EqualTo("weather:fair"));
            Assert.That(clear.Intensity, Is.Zero);
            Assert.That(clear.LightMultiplier, Is.EqualTo(1));
        }

        [Test]
        public static void WeightedChoiceIsStableWithinCycleAndTemperatureOnlySelectsItsAlternative()
        {
            var pattern = new WeatherPattern(Mixed());
            int fogCycles = 0;
            for (int cycle = 0; cycle < 64; cycle++)
            {
                long minute = cycle * 120L;
                var warm = pattern.Read(minute + 60, 10);
                var cold = pattern.Read(minute + 60, -10);
                Assert.That(pattern.Read(minute + 20, 10).Id, Is.EqualTo(warm.Id));
                Assert.That(pattern.Read(minute + 100, 10).Id, Is.EqualTo(warm.Id));
                Assert.That(cold.Id, Is.EqualTo(warm.Id == "weather:mist" ? "weather:mist" : "weather:colored-snow"));
                pattern.Read(long.MaxValue, -30);
                AssertReading(pattern.Read(minute + 60, 10), warm);
                if (warm.Id == "weather:mist") fogCycles++;
            }
            Assert.That(fogCycles, Is.EqualTo(44)); // Seed 37, weights 3:1, independent selection channel.
        }

        [Test]
        public static void DefinitionsAndJsonRoundTripOwnTheirListsAndRelations()
        {
            var inputGases = new[] { new OutdoorGas("gas.mist", 40) };
            var fog = new WeatherEventDefinition("weather:fog", "안개", WeatherKind.Clear, outdoorGases: inputGases);
            var clear = new WeatherEventDefinition("weather:clear", "맑음", WeatherKind.Clear);
            var inputChoices = new[] { new WeatherWeightedChoice(fog, fog) };
            var owned = new WeatherDefinition(9, clear, inputChoices);
            inputGases[0] = new OutdoorGas("gas.other", 1);
            inputChoices[0] = new WeatherWeightedChoice(clear, clear);
            Assert.That(owned.Choices[0].Warm, Is.SameAs(fog));
            Assert.That(fog.OutdoorGases[0].Channel, Is.EqualTo("gas.mist"));
            Assert.That(fog.OutdoorGases, Is.Not.InstanceOf<OutdoorGas[]>());
            Assert.Throws<NotSupportedException>(() => ((IList<OutdoorGas>)fog.OutdoorGases)[0] = new OutdoorGas("gas.other", 1));
            Assert.Throws<NotSupportedException>(() => ((IList<WeatherWeightedChoice>)owned.Choices)[0] = inputChoices[0]);
            Assert.Throws<NotSupportedException>(() => ((IList<WeatherEventDefinition>)owned.Events)[0] = fog);

            var original = new WeatherPattern(Mixed());
            var dto = JsonUtility.FromJson<SavedWeatherProfile>(JsonUtility.ToJson(original.Capture()));
            var restored = new WeatherPattern(dto.Restore());
            dto.events[0].displayName = "Changed DTO";
            dto.events[1].outdoorGases[0].concentration = 1;
            dto.choices[0].weight = 100;
            for (long minute = 0; minute < 120 * 12; minute += 7)
            {
                AssertReading(restored.Read(minute, 10), original.Read(minute, 10));
                AssertReading(restored.Read(minute, -10), original.Read(minute, -10));
            }
        }

        [Test]
        public static void InvalidDefinitionsWeightsAndSavedRelationsAreRejected()
        {
            var fair = new WeatherEventDefinition("weather:fair", "맑음", WeatherKind.Clear);
            var rain = new WeatherEventDefinition("weather:rain", "비", WeatherKind.Rain);
            foreach (string id in new[] { "", " bad", "bad ", "#reserved" })
                Assert.Throws<ArgumentException>(() => new WeatherEventDefinition(id, "날씨", WeatherKind.Clear));
            Assert.Throws<ArgumentException>(() => new WeatherEventDefinition("weather:x", "", WeatherKind.Clear));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherEventDefinition("weather:x", "날씨", (WeatherKind)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherEventDefinition("weather:x", "날씨", WeatherKind.Clear, lightMultiplier: float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherEventDefinition("weather:x", "날씨", WeatherKind.Clear, temperatureOffset: float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherEventDefinition("weather:x", "날씨", WeatherKind.Clear, fogOpacity: 1.1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherEventDefinition("weather:x", "날씨", WeatherKind.Clear, windMultiplier: -1));
            Assert.Throws<ArgumentException>(() => new WeatherEventDefinition("weather:x", "날씨", WeatherKind.Clear,
                outdoorGases: new[] { new OutdoorGas("gas.x", 1), new OutdoorGas("gas.x", 2) }));
            foreach (double weight in new[] { 0, -1, double.NaN, double.PositiveInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherWeightedChoice(rain, rain, weight));
            Assert.Throws<ArgumentException>(() => new WeatherDefinition(1, fair, Array.Empty<WeatherWeightedChoice>()));
            Assert.Throws<ArgumentException>(() => new WeatherDefinition(1, fair, new[] { new WeatherWeightedChoice(rain,
                new WeatherEventDefinition(rain.Id, "다른 정의", WeatherKind.Snow)) }));
            Assert.Throws<ArgumentException>(() => new WeatherDefinition(1, fair, new[] {
                new WeatherWeightedChoice(rain, rain, double.MaxValue), new WeatherWeightedChoice(rain, rain, double.MaxValue) }));
            var invalid = JsonCopy(); invalid.clearWeatherId = "weather:missing";
            Assert.Throws<ArgumentException>(() => invalid.Restore());
            invalid = JsonCopy(); invalid.choices[0].coldWeatherId = "weather:missing";
            Assert.Throws<ArgumentException>(() => invalid.Restore());
            invalid = JsonCopy(); invalid.events[1].id = invalid.events[0].id;
            Assert.Throws<ArgumentException>(() => invalid.Restore());
            invalid = JsonCopy(); invalid.choices[0].weight = double.NaN;
            Assert.Throws<ArgumentOutOfRangeException>(() => invalid.Restore());
            invalid = JsonCopy(); invalid.events[1].outdoorGases = null;
            Assert.Throws<ArgumentException>(() => invalid.Restore());
            invalid = JsonCopy(); invalid.events = null;
            Assert.Throws<ArgumentException>(() => invalid.Restore());
        }

        [Test]
        public static void LegacyConstructorPreservesPinnedOccurrenceAndTransitionSamples()
        {
            var legacy = new WeatherPattern(new WeatherDefinition(11, 120, 80, 80, 10, 1, 1, 1, .4f));
            long[] minutes = { 6, 7, 11, 16, 76, 85, 86, 122, 123, 132 };
            float[] intensities = { 0, .028f, .5f, 1, 1, .028f, 0, 0, .028f, 1 };
            for (int i = 0; i < minutes.Length; i++)
            {
                var sample = legacy.Read(minutes[i], 5);
                Assert.That(sample.Intensity, Is.EqualTo(intensities[i]).Within(.000001f), "minute " + minutes[i]);
                Assert.That(sample.Kind, Is.EqualTo(intensities[i] == 0 ? WeatherKind.Clear : WeatherKind.Rain));
                Assert.That(sample.LightMultiplier, Is.EqualTo(1 - .6f * intensities[i]).Within(.000001f));
                Assert.That(legacy.Read(minutes[i], 0).Kind, Is.EqualTo(intensities[i] == 0 ? WeatherKind.Clear : WeatherKind.Snow));
            }
            Assert.That(new WeatherPattern(new WeatherDefinition(11, precipitationProbability: 0)).Read(1000, -20).Id, Is.EqualTo("weather:clear"));
            var scheduled = new WeatherPattern(new WeatherDefinition(77));
            Assert.That(scheduled.Read(557, 5).Intensity, Is.Zero);
            Assert.That(scheduled.Read(558, 5).Intensity, Is.GreaterThan(0));
            Assert.That(scheduled.Read(649, 5).Intensity, Is.EqualTo(.45270651f).Within(.000001f));
            Assert.That(scheduled.Read(741, 5).Intensity, Is.GreaterThan(0));
            Assert.That(scheduled.Read(742, 5).Intensity, Is.Zero);
            Assert.That(scheduled.Read(1895, 5).Kind, Is.EqualTo(WeatherKind.Clear));
            Assert.That(scheduled.Read(7025, 5).Intensity, Is.EqualTo(.72590279f).Within(.000001f));
        }

        private static SavedWeatherProfile JsonCopy() => JsonUtility.FromJson<SavedWeatherProfile>(JsonUtility.ToJson(SavedWeatherProfile.Capture(Mixed())));
        private static void AssertReading(WeatherReading actual, WeatherReading expected)
        {
            Assert.That(actual.Id, Is.EqualTo(expected.Id)); Assert.That(actual.DisplayName, Is.EqualTo(expected.DisplayName));
            Assert.That(actual.Kind, Is.EqualTo(expected.Kind)); Assert.That(actual.Intensity, Is.EqualTo(expected.Intensity));
            Assert.That(actual.PrecipitationIntensity, Is.EqualTo(expected.PrecipitationIntensity));
            Assert.That(actual.LightMultiplier, Is.EqualTo(expected.LightMultiplier)); Assert.That(actual.TemperatureOffset, Is.EqualTo(expected.TemperatureOffset));
            Assert.That(actual.FogOpacity, Is.EqualTo(expected.FogOpacity)); Assert.That(actual.FogColor, Is.EqualTo(expected.FogColor));
            Assert.That(actual.WindMultiplier, Is.EqualTo(expected.WindMultiplier));
            Assert.That(actual.OutdoorGases.Count, Is.EqualTo(expected.OutdoorGases.Count));
            for (int i = 0; i < actual.OutdoorGases.Count; i++)
            {
                Assert.That(actual.OutdoorGases[i].Channel, Is.EqualTo(expected.OutdoorGases[i].Channel));
                Assert.That(actual.OutdoorGases[i].Concentration, Is.EqualTo(expected.OutdoorGases[i].Concentration));
            }
        }
        public static void Verify()
        {
            PhysicalPrecipitationAndWeatherOutputsRemainSeparate();
            WeightedChoiceIsStableWithinCycleAndTemperatureOnlySelectsItsAlternative();
            DefinitionsAndJsonRoundTripOwnTheirListsAndRelations();
            InvalidDefinitionsWeightsAndSavedRelationsAreRejected();
            LegacyConstructorPreservesPinnedOccurrenceAndTransitionSamples();
        }
    }
}
