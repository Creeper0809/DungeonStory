using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class GridMoverPolicyTests
    {
        [Test]
        public static void SavedPolicyRoundTripsCapabilitiesAndUnboundedCosts()
        {
            var source = new TraversalPolicy(canOpenDoors: false, canSwim: true,
                allowedKinds: TraversalKind.Walk | TraversalKind.Portal, access: 0x80000001u,
                walkCost: 65, doorCost: 30, heatPenaltyPerDegree: 9, safeTemperature: 13,
                environmentCosts: new[]
                {
                    new TraversalCostBand(EnvironmentChannels.AirQuality, 85, float.PositiveInfinity, 2),
                    new TraversalCostBand(EnvironmentChannels.Smoke, float.NegativeInfinity, 15, 4)
                });
            var encoded = JsonUtility.ToJson(SavedTraversalPolicy.Capture(source));
            var saved = JsonUtility.FromJson<SavedTraversalPolicy>(encoded);
            var restored = saved.CreatePolicy();
            Assert.That(restored.CanOpenDoors, Is.False);
            Assert.That(restored.CanSwim, Is.True);
            Assert.That(restored.AllowedKinds, Is.EqualTo(source.AllowedKinds));
            Assert.That(restored.Access, Is.EqualTo(source.Access));
            Assert.That(restored.WalkCost, Is.EqualTo(65));
            Assert.That(restored.DoorCost, Is.EqualTo(30));
            Assert.That(restored.HeatPenaltyPerDegree, Is.EqualTo(9));
            Assert.That(restored.SafeTemperature, Is.EqualTo(13));
            Assert.That(restored.EnvironmentCosts.Length, Is.EqualTo(3));
            for (int i = 0; i < source.EnvironmentCosts.Length; i++)
            {
                var expected = source.EnvironmentCosts[i];
                var actual = restored.EnvironmentCosts[i];
                Assert.That(actual.Channel, Is.EqualTo(expected.Channel));
                Assert.That(actual.Minimum, Is.EqualTo(expected.Minimum));
                Assert.That(actual.Maximum, Is.EqualTo(expected.Maximum));
                Assert.That(actual.CostPerUnit, Is.EqualTo(expected.CostPerUnit));
            }
            saved.environmentCosts[0].costPerUnit = 0;
            Assert.Throws<ArgumentOutOfRangeException>(() => saved.CreatePolicy());
        }
    }
}
