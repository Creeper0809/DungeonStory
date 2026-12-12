using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class HealthBodyContractTests
    {
        public static void Verify()
        {
            TreatingBeforeOnsetPreventsFeverAndActiveIllnessRecoversOnce();
            ProsthesisAndAugmentChangeOnlyTheirOwnPartAndSurviveCapture();
            ARealGasCellLeavesARecoverableBodyDoseAfterVentilation();
        }

        [Test]
        public static void TreatingBeforeOnsetPreventsFeverAndActiveIllnessRecoversOnce()
        {
            var people = new ActorPopulation();
            var records = new List<string>();
            people.BindHealthProgress((id, formula) => .5, (id, text) => records.Add(text), gas => false, (gas, cell) => 0);
            var fever = new WoundIllnessRule("fever", "상처열", "walk", .5, 2, 3, .8, "recovery");
            var plan = new BodyPlan("walker", new[] { "leg" }, new[] { "다리" }, new[] { -1 }, new[] { 10d },
                new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } }, illnesses: new[] { fever });
            people.ConfigureBodies(new[] { plan }, "walker", "walk");
            Assert.That(people.TrySpawn("patient", default, null, out var actor), Is.True);
            var bodies = people.Bodies;
            Assert.That(bodies.TryInjure(actor.Id, "leg", 5), Is.True);
            Assert.That(bodies.TryTreat(actor.Id, "leg", 5), Is.True);
            people.AdvancePhysiology(3);
            Assert.That(bodies.GetIllnessCount(actor.Id), Is.Zero);
            Assert.That(records, Is.Empty);
            Assert.That(bodies.TryInjure(actor.Id, "leg", 5), Is.True);
            people.AdvancePhysiology(2);
            Assert.That(actor.Walking, Is.EqualTo(.4).Within(1e-9));
            Assert.That(bodies.TryTreat(actor.Id, "leg", 5), Is.True);
            Assert.That(actor.Walking, Is.EqualTo(.8).Within(1e-9));
            people.AdvancePhysiology(5);
            Assert.That(bodies.GetIllnessCount(actor.Id), Is.EqualTo(1));
            people.AdvancePhysiology(1);
            Assert.That(bodies.GetIllnessCount(actor.Id), Is.Zero);
            Assert.That(actor.Walking, Is.EqualTo(1));
            Assert.That(records, Is.EqualTo(new[] { "상처열 발병", "상처열 회복" }));
        }

        [Test]
        public static void ProsthesisAndAugmentChangeOnlyTheirOwnPartAndSurviveCapture()
        {
            var replacement = new BodyImplantRule("work-hand", "의수", new[] { "hand" }, true, "grip", .8);
            var upgrade = new BodyImplantRule("grip-assist", "보조기", new[] { "other" }, false, "grip", 1.2);
            var plan = new BodyPlan("artisan", new[] { "arm", "hand", "finger", "other" }, new[] { "팔", "손", "손가락", "반대손" },
                new[] { -1, 0, 1, -1 }, new double[] { 10, 10, 10, 10 }, new[] { "walk", "grip" }, new double[] { 1, 2 },
                new[] { new double[] { 1, 0 }, new double[] { 0, 1 }, new double[] { 0, 0 }, new double[] { 0, 1 } },
                implants: new[] { replacement, upgrade });
            var people = new ActorPopulation();
            people.ConfigureBodies(new[] { plan }, "artisan", "walk");
            Assert.That(people.TrySpawn("patient", default, null, out var actor), Is.True);
            Assert.That(people.TryInstallImplant(actor.Id, "hand", "work-hand"), Is.False);
            Assert.That(people.Bodies.TrySever(actor.Id, "hand"), Is.True);
            long trauma = actor.InjuryRevision;
            Assert.That(people.TryInstallImplant(actor.Id, "hand", "work-hand"), Is.True);
            Assert.That(people.TryInstallImplant(actor.Id, "hand", "work-hand"), Is.False);
            Assert.That(people.Bodies.TryReadPart(actor.Id, "finger", out var finger) && finger.Missing, Is.True);
            Assert.That(actor.TryReadCapacity("grip", out var grip), Is.True);
            Assert.That(grip, Is.EqualTo(.9).Within(1e-9));
            Assert.That(people.TryInstallImplant(actor.Id, "other", "grip-assist"), Is.True);
            var restored = new ActorPopulation();
            people.CopyDefinitionsTo(restored);
            Assert.That(restored.TryRestore(actor.Id, default, actor.CaptureBody(), true, out var resumed), Is.True);
            Assert.That(resumed.TryReadCapacity("grip", out grip), Is.True);
            Assert.That(grip, Is.EqualTo(1).Within(1e-9));
            Assert.That(resumed.InjuryRevision, Is.EqualTo(trauma));
            Assert.That(resumed.Walking, Is.EqualTo(1));
            Assert.That(restored.Bodies.TryReadPart(actor.Id, "hand", out var hand) && hand.ImplantId == "work-hand", Is.True);
            Assert.That(restored.Bodies.TrySever(actor.Id, "arm"), Is.True);
            Assert.That(restored.CanInstallImplant(actor.Id, "hand", "work-hand"), Is.False);
            Assert.That(restored.Bodies.TryReadPart(actor.Id, "hand", out hand) && hand.ImplantId == null && hand.Missing, Is.True);
        }

        [Test]
        public static void ARealGasCellLeavesARecoverableBodyDoseAfterVentilation()
        {
            const string patient = "fume-patient", respiratory = "capacity:respiratory-exchange";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(1, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            var tile = new CellCoord(0, 0);
            Assert.That(world.Construction.Workforce.TryAdd(patient, tile, 4), Is.True);
            Assert.That(world.Residents.TryEnroll(patient), Is.True);
            var emission = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(tile, EnvironmentChannels.ToxicGas, 100) });
            world.Tick(3, emission);
            Assert.That(world.Bodies.TryReadIllness(patient, 0, out var dose) && dose.Active, Is.True);
            Assert.That(dose.Id, Is.EqualTo("illness:dungeon-fume"));
            Assert.That(world.Bodies.TryReadCapacity(patient, respiratory, out var impaired), Is.True);
            Assert.That(impaired, Is.EqualTo(.8).Within(1e-6));
            var ventilation = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(tile, EnvironmentChannels.Ventilation, 100) });
            world.Tick(3, ventilation);
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.ToxicGas, tile, out var gas), Is.True);
            Assert.That(gas, Is.Zero);
            Assert.That(world.Bodies.TryReadIllness(patient, 0, out dose) && dose.Active, Is.True);
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var resumed, out var error), Is.True, error);
            var clean = new EnvironmentStepInputs(20, 70);
            resumed.Tick(dose.Progress + 1, clean);
            Assert.That(resumed.Bodies.GetIllnessCount(patient), Is.Zero);
            Assert.That(resumed.Bodies.TryReadCapacity(patient, respiratory, out var healthy) && healthy > impaired, Is.True);
            var activity = resumed.Residents.GetRecentActivity(patient);
            Assert.That(activity.Count(entry => entry.Description.Contains("독기 축적 발병")), Is.EqualTo(1));
            Assert.That(activity.Count(entry => entry.Description.Contains("독기 축적 회복")), Is.EqualTo(1));
        }
    }
}
