using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using UnityEditor;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class ImmersionBodyContractTests
    {
        private static ActorPopulation People(Func<CellCoord, float> depth, List<string> records, Func<WorldActor,float> posture = null)
        {
            var people = new ActorPopulation();
            people.BindHealthProgress((id, formula) => 1, (id, text) => records.Add(text), gas => false, (gas, cell) => 0);
            people.BindImmersion(depth, posture);
            var rule = WoundIllnessRule.FromImmersion("immersion", "침수 호흡 장애", "breath", .85f, 2, 1, 0);
            var plan = new BodyPlan("human", new[] { "lung" }, new[] { "폐" }, new[] { -1 }, new[] { 10d },
                new[] { "walk", "breath" }, new[] { 1d, 1d }, new[] { new[] { 1d, 1d } },
                physiology: new BodyPhysiologyRule(new[] { "breath" }, .16, .005, .25, .4, .45, .6, .1, .3), illnesses: new[] { rule });
            people.ConfigureBodies(new[] { plan }, "human", "walk");
            return people;
        }

        [Test]
        public void SurfacePostureBreathesAndLosingSwimmingSupportRestoresSubmersion()
        {
            bool floating=true;
            var people=People(cell=>1,new List<string>(),actor=>floating?.55f:1);
            Assert.That(people.TrySpawn("swimmer",default,null,out var actor),Is.True);
            people.AdvancePhysiology(40);
            Assert.That(people.Bodies.GetIllnessCount(actor.Id),Is.Zero);
            floating=false;people.AdvancePhysiology(1);
            Assert.That(people.Bodies.TryReadIllness(actor.Id,0,out var dose),Is.True);
            Assert.That(dose.Progress,Is.EqualTo(1));
            floating=true;people.AdvancePhysiology(1);
            Assert.That(people.Bodies.GetIllnessCount(actor.Id),Is.Zero);
        }

        [Test]
        public void SubmersionUsesSharedVitalsPersistsDoseAndRecoversAfterDrainage()
        {
            float depth = .8f;
            var records = new List<string>();
            var people = People(cell => depth, records);
            Assert.That(people.TrySpawn("resident", default, null, out var actor), Is.True);
            people.AdvancePhysiology(3);
            Assert.That(people.Bodies.GetIllnessCount(actor.Id), Is.Zero);
            depth = 1;
            people.AdvancePhysiology(1);
            Assert.That(actor.IsDowned, Is.False);
            Assert.That(people.Bodies.TryReadIllness(actor.Id, 0, out var exposure), Is.True);
            Assert.That(exposure.Progress, Is.EqualTo(1));
            var saved = actor.CaptureBody();
            var restored = new ActorPopulation();
            people.CopyDefinitionsTo(restored);
            restored.BindHealthProgress((id, formula) => 1, (id, text) => records.Add(text), gas => false, (gas, cell) => 0);
            restored.BindImmersion(cell => depth);
            Assert.That(restored.TryRestore(actor.Id, default, saved, true, out var resumed), Is.True);
            restored.AdvancePhysiology(1);
            Assert.That(resumed.IsDowned, Is.True);
            Assert.That(restored.Bodies.TryReadCapacity(actor.Id, "breath", out double breathing), Is.True);
            Assert.That(breathing, Is.Zero);
            Assert.That(restored.Bodies.TryReadPart(actor.Id, "lung", out var lung), Is.True);
            Assert.That(lung.Health, Is.EqualTo(10));
            depth = 0;
            restored.AdvancePhysiology(2);
            Assert.That(resumed.IsDowned, Is.False);
            Assert.That(restored.Bodies.GetIllnessCount(actor.Id), Is.Zero);
            Assert.That(records.Count, Is.EqualTo(2));
        }

        [Test]
        public void DemoResidentUsesExistingEmergencyBehaviorToLeaveARealFloodedOrigin()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var origin = new CellCoord(1, 0);
            var setup = new DungeonStory.World.Runtime.NaturalEnvironmentSetup(new LiquidDefinition("water", 1000, 1, 1),
                Array.Empty<LiquidCellVolume>(), new[] { new ResourceSiteDefinition("flood-source", "water", 10000, true) },
                new[] { new ResourceSitePlacement("source", "flood-source", origin) });
            var world = catalog.CreateWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior), naturalEnvironment: setup);
            Assert.That(world.Construction.Workforce.TryAdd("flood-resident", origin, 4, new DungeonStory.World.Navigation.TraversalPolicy(canSwim:false)), Is.True);
            Assert.That(world.Residents.TryEnroll("flood-resident"), Is.True);
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 30 && world.Construction.Workforce.WorkerSnapshots[0].Cell == origin; i++) world.Tick(.1, ambient);
            Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Cell, Is.Not.EqualTo(origin));
            Assert.That(world.Residents.TryRead("flood-resident", out var resident), Is.True);
            Assert.That(resident.Evacuating, Is.True);
            Assert.That(world.Liquids.DepthAt(origin), Is.GreaterThanOrEqualTo(.65f));
        }

        [Test]
        public void UnconfiguredImmersionRuleDoesNotDamagePeopleInLegacyWorlds()
        {
            var bound = People(cell => 0, new List<string>());
            var people = new ActorPopulation();
            bound.CopyDefinitionsTo(people);
            Assert.That(people.TrySpawn("visitor", default, null, out var actor), Is.True);
            people.AdvancePhysiology(20);
            Assert.That(actor.IsDowned, Is.False);
            Assert.That(people.Bodies.GetIllnessCount(actor.Id), Is.Zero);
            Assert.Throws<InvalidOperationException>(() => bound.BindImmersion(cell => 0));
        }
    }
}
