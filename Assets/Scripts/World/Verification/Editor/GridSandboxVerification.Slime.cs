using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureSlimeSpecies(VisualElement root)
        {
            CharacterAppearanceContractTests.Verify();
            host.SetSimulationSpeed(0);
            var world = host.World;
            var slime = world.Construction.Workforce.WorkerSnapshots.Single(w =>
                world.Appearance.TryRead(w.Id, out var look) && look.Species == "slime");
            string id = slime.Id;
            Assert.That(world.Bodies.ReadBodyPlan(id), Is.EqualTo("body:slime"));
            Assert.That(world.EquipmentQuery.ReadLoadout(id).Count, Is.EqualTo(5));
            // This fixture rewinds an adult to childhood. Keep the real garments in
            // the bag before changing age; a blob has no mature clothing mounts.
            foreach(var worn in world.EquipmentQuery.ReadLoadout(id).ToArray())
            {
                Assert.That(world.Equipment.TryUnequip(id,worn.Instance,out var why),Is.True,why);
                if(world.EquipmentQuery.TryReadTask(id,out _))
                    Assert.That(world.Equipment.TryCancelEquipOrder(id,out why),Is.True,why);
            }
            Assert.That(world.Appearance.TryRead(id, out var adult), Is.True);
            Assert.That(adult.Form, Does.StartWith("slime/adult-"));
            Assert.That(adult.AppearanceDyeLabel, Is.EqualTo("몸빛"));
            Assert.That(world.Appearance.TryDye(id, new CharacterDyes(0, 0, 0, 4), out _), Is.True);
            Assert.That(world.Bodies.TryInjure(id, "slime:pseudopods", 1), Is.True);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            var body = saved.construction.workers.Single(w => w.id == id).body;
            // Controlled age fixture just before maturity; growth itself uses the normal world clock.
            body.hasAge = true; body.ageYears = 18 - .5 / 21600;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var young, out var error), Is.True, error);
            Assert.That(young.Appearance.TryRead(id, out var juvenile), Is.True);
            Assert.That(juvenile.Form, Does.StartWith("slime/young-"));
            Assert.That(juvenile.Dyes.Hair, Is.EqualTo(4));
            host.ReplaceWorld(young, host.Coordinates);
            host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(slime.Cell.X, slime.Cell.Y + .6f, -10));
            host.WorldCamera.orthographicSize = 2;
            for (int i = 0; i < 12; i++) yield return null;
            SaveDemoGame("slime-young-game.png");
            string folder = Path.GetDirectoryName(EvidencePath("slime-play.txt"));
            CharacterAppearanceVisualVerification.CaptureRow(young, new[] { id }, Path.Combine(folder, "slime-young.png"));
            var checkpoint = GridWorldPersistence.Capture(young);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, young, out var resumed, out error), Is.True, error);
            var oldBody = checkpoint.construction.workers.Single(w => w.id == id).body;
            young.Tick(1, new EnvironmentStepInputs(20, 80));
            resumed.Tick(1, new EnvironmentStepInputs(20, 80));
            Assert.That(young.Appearance.TryRead(id, out var grown), Is.True);
            Assert.That(grown.Form, Does.StartWith("slime/adult-"));
            Assert.That(grown.Dyes, Is.EqualTo(juvenile.Dyes));
            Assert.That(resumed.Appearance.TryRead(id, out var restoredLook), Is.True);
            Assert.That(restoredLook.Form, Is.EqualTo(grown.Form));
            var newBody = GridWorldPersistence.Capture(young).construction.workers.Single(w => w.id == id).body;
            Assert.That(newBody.displayName, Is.EqualTo(oldBody.displayName));
            Assert.That(newBody.sex, Is.EqualTo(oldBody.sex));
            Assert.That(newBody.parts.Single(p => p.slot == "slime:pseudopods").health,
                Is.LessThan(30), "Growth does not reset the wound.");
            host.ReplaceWorld(resumed, host.Coordinates);
            for (int i = 0; i < 12; i++) yield return null;
            SaveDemoGame("slime-adult-game.png");
            CharacterAppearanceVisualVerification.CaptureRow(resumed, new[] { id }, Path.Combine(folder, "slime-adult.png"));
            var final = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(resumed)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(final, resumed, out var loaded, out error), Is.True, error);
            Assert.That(loaded.Appearance.TryRead(id, out var finalLook), Is.True);
            Assert.That(finalLook.Form, Is.EqualTo(grown.Form)); Assert.That(finalLook.Dyes, Is.EqualTo(grown.Dyes));
            File.WriteAllText(EvidencePath("slime-play.txt"),
                "PASS appearance public contracts; demo spawns slime with gel anatomy and five garments, unequipped before age rewind; juvenile/adult render; normal world tick crosses maturity; same identity/sex/dye and wound retained; JSON restore before/after maturity. Controlled age fixture: 0.5 seconds before 18 years.\n");
        }
    }
}
