using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class QuestMoodRewardOwnerContractTests
    {
        [Test]
        public void MoodOwner_AppliesOncePerActiveSource_RestoresAndExpires()
        {
            var world = ResidentNeedTests.World(settings => ResidentNeedTests.HoldNeedsAtFraction(settings, .8f));
            string actor = ResidentNeedTests.Person;
            Assert.That(world.Residents.TryRead(actor, out var baseline), Is.True);
            var effect = new MoodEffectDefinition("mood:quest-thanks", .1, .5);
            Assert.That(world.Residents.TryApplyMoodEffect(actor, "quest:one/reward:mood", effect, out _), Is.True);
            Assert.That(world.Residents.TryRead(actor, out var applied), Is.True);
            Assert.That(applied.Mood, Is.EqualTo(Math.Clamp(baseline.Mood + .1, 0, 1)).Within(1e-6));
            Assert.That(world.Residents.TryApplyMoodEffect(actor, "quest:one/reward:mood", effect, out _), Is.True);
            Assert.That(world.Residents.TryApplyMoodEffect(actor, "quest:one/reward:mood", new MoodEffectDefinition("mood:other", .2, .5), out _), Is.False);
            Assert.That(world.Residents.TryApplyMoodEffect("missing", "quest:other", effect, out _), Is.False);
            var saved = ResidentNeedTests.Save(world);
            var row = Array.Find(saved.residents.actors, value => value.id == actor);
            Assert.That(row.impressions.Length, Is.EqualTo(1));
            Assert.That(row.impressions[0].remaining, Is.EqualTo(.5));
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Residents.TryRead(actor, out var restored), Is.True);
            Assert.That(restored.Mood, Is.EqualTo(applied.Mood).Within(1e-6));
            for (int i = 0; i < 6; i++) world.Tick(.1, new EnvironmentStepInputs(20, 70));
            var expired = Array.Find(ResidentNeedTests.Save(world).residents.actors, value => value.id == actor);
            Assert.That(expired.impressions, Is.Null.Or.Empty);
        }
    }
}
