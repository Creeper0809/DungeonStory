using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewCapabilityRateTests
    {
        [Test]
        public void RequiredCapacityLossIsZeroButMissingConfigurationStillThrows()
        {
            var actors=new ActorPopulation();
            actors.ConfigureBodies(new[]{new BodyPlan("body",new[]{"eye"},new[]{"eye"},new[]{-1},new[]{10d},
                new[]{"aim"},new[]{1d},new[]{new[]{1d}})},"body","aim");
            var performance=new ActorPerformance(actors);
            var factor=new BodyCapacityFactor(new[]{new CapacityInput("aim",CapacityRole.Required|CapacityRole.Contribution,1,.1)});
            performance.Configure(new Dictionary<string,CharacterPerformance>{
                ["aim"]=new(factor,1,PerformanceChannel.Factor,null,null,0),
                ["context"]=new(factor,1,PerformanceChannel.Factor,"selector:weapon",null,0)},Array.Empty<string>(),null);
            Assert.That(actors.TrySpawn("person",default,null,out _),Is.True);
            Assert.That(performance.ReadAvailableRate("person","aim"),Is.EqualTo(1));
            Assert.That(actors.Bodies.TryInjure("person","eye",9.5),Is.True);
            Assert.That(performance.TryRead("person","aim",out _),Is.False);
            Assert.That(performance.ReadAvailableRate("person","aim"),Is.Zero);
            Assert.Throws<InvalidOperationException>(()=>performance.ReadAvailableRate("person","missing"));
            Assert.Throws<InvalidOperationException>(()=>performance.ReadAvailableRate("missing","aim"));
            Assert.Throws<InvalidOperationException>(()=>performance.ReadAvailableRate("person","context"));
            Assert.That(actors.Bodies.TryTreat("person","eye",9.5),Is.True);
            Assert.That(performance.ReadAvailableRate("person","aim"),Is.EqualTo(1));
        }
    }
}
