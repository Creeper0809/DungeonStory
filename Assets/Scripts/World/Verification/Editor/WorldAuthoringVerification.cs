using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
namespace DungeonStory.World.Editor
{
    public static class WorldAuthoringVerification
    {
        public static void PassageAssets()
        {
            WorldPassageAssetSetup.Generate();
            var grid = WorldPassageAssetSetup.Require<GridDefinitionSO>(WorldContentAssetSetup.GridAsset);
            var smoke = WorldPassageAssetSetup.Require<EnvironmentChannelSO>(WorldContentAssetSetup.Folder + "/Smoke.asset");
            var staffDoor = WorldPassageAssetSetup.Require<DoorAccessSO>(WorldContentAssetSetup.Folder + "/Staff passage.asset");
            var staff = WorldPassageAssetSetup.Require<TraversalProfileSO>(WorldContentAssetSetup.Folder + "/Staff resident.asset");
            var sensitive = WorldPassageAssetSetup.Require<TraversalProfileSO>(WorldContentAssetSetup.Folder + "/Smoke-sensitive resident.asset");
            var world = grid.CreateWorld();
            var member = staff.CreatePolicy(world.Environment);
            var visitor = sensitive.CreatePolicy(world.Environment);
            var step = new TraversalStep(default, new CellCoord(1, 0));
            var next = new TraversalStep(step.To, new CellCoord(2, 0));
            Assert.That(world.TryChangeBoundary(step.WalkBoundary, new CellBoundary(BoundaryKind.OpenDoor, staffDoor.RequiredAccess),
                out _, out _), Is.True);
            Assert.That(world.Navigation.IsStepCurrent(step, member), Is.True);
            Assert.That(world.Navigation.IsStepCurrent(step, visitor), Is.False);
            Assert.That(world.Navigation.IsStepCurrent(next, visitor), Is.True);
            world.Tick(.25, new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(next.To, smoke.Id, 80) }));
            Assert.That(world.Navigation.IsStepCurrent(next, visitor), Is.False);
            Assert.That(world.Navigation.IsStepCurrent(next, member), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("smoke-sensitive", next.From, 4, visitor), Is.True);
            OutdoorAndPassageTests.Verify();
            Debug.Log("Authored door rights, resident profiles, hazardous entry, outdoor gas and save compatibility verified.");
        }


        public static void ConstructionAssets()
        {
            WorldConstructionAssetSetup.Generate();
            var grid = WorldPassageAssetSetup.Require<GridDefinitionSO>(WorldContentAssetSetup.GridAsset);
            var fixture = WorldPassageAssetSetup.Require<FacilityBlueprintSO>(WorldContentAssetSetup.Folder + "/Wired worklight.asset");
            var electrician = WorldPassageAssetSetup.Require<BuilderProfileSO>(WorldContentAssetSetup.Folder + "/Electrician.asset");
            var world = grid.CreateWorld();
            var target = new CellCoord(3, 0);
            Assert.That(world.Construction.CanStart("light", fixture.Id, target, 0, out var failure), Is.False);
            Assert.That(failure, Does.Contain("Power"));
            Assert.That(world.Construction.TryStart("light", fixture.Id, target, 0, out _), Is.False);
            Assert.That(world.Facilities.TryPlaceForSetup("supply-wire", "wire", new CellCoord(2, 0), 0, out failure), Is.True, failure);
            Assert.That(world.Construction.CanStart("light", fixture.Id, target, 0, out failure), Is.True, failure);
            Assert.That(world.Construction.SiteSnapshots.Count, Is.Zero);
            Assert.That(world.Construction.TryStart("light", fixture.Id, target, 0, out failure), Is.True, failure);
            var plan = world.Construction.SiteSnapshots[0].Definition.Construction;
            Assert.That(plan.StageAt(0).Id, Is.EqualTo("footing"));
            var finish = plan.StageAt(2);
            Assert.That(finish.Id, Is.EqualTo("wiring"));
            Assert.That(electrician.CreateQualifications().Includes(finish.RequiredSkills[0]), Is.True);
            StagedConstructionTests.Verify();
            Debug.Log("Construction stage assets, compatible connection preview, builder qualifications and staged save/restore verified.");
        }


        public static void DefenseAssets()
        {
            WorldDefenseAssetSetup.Generate();
            DefenseContractTests.Verify();
            DefenseAreaContractTests.Verify();
            RaidObjectiveContractTests.Verify();
        }

        public static void InstallWorkAndPlay()
        {
            WorkPerformanceAssetSetup.GenerateForPilot();
            GridSandboxVerification.RequestPlay();
        }

        public static void InstallHealthAndPlay()
        {
            WorldHealthAssetSetup.Install();
            GridSandboxVerification.RequestPlay();
        }

        public static void InstallPerformanceAndPlay()
        {
            WorldPerformanceImport.InstallActions();
            GridSandboxVerification.RequestPlay();
        }

        public static void InstallSurvivalAndPlay()
        {
            WorldResidentAssetSetup.InstallSurvivalCare();
            GridSandboxVerification.RequestPlay();
        }
    }
}
