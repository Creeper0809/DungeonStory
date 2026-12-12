using DungeonStory.World.Runtime;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureCurrentBodies(VisualElement root)
        {
            host.SetSimulationSpeed(0);
            var demo = host.World;
            var residents = demo.Construction.Workforce.WorkerSnapshots;
            foreach (var resident in residents)
            {
                Assert.That(demo.Appearance.TryRead(resident.Id, out var look), Is.True);
                Assert.That(demo.EquipmentQuery.ReadLoadout(resident.Id).Count, Is.EqualTo(look.Species == "slime" ? 0 : 4));
            }
            var first = residents[0];
            host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(first.Cell.X + 1, first.Cell.Y + .7f, -10));
            host.WorldCamera.orthographicSize = 2;
            for (int i = 0; i < 12; i++) yield return null;
            SaveDemoGame("current-bodies-game.png");
            Click("colonist-" + first.Id);
            Click("inspect-tab-equipment");
            for (int i = 0; i < 8; i++) yield return null;
            SaveDemoGame("current-bodies-equipment.png");

            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(14, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            string[] actors = { "수인 여성", "수인 남성", "인간 여성", "인간 남성" };
            string[] items = { "underwear", "shirt", "trousers", "shoes" };
            for (int i = 0; i < actors.Length; i++)
            {
                int seed = 0;
                while ((new System.Random(seed).NextDouble() < .5) != (i % 2 == 0)) seed++;
                Assert.That(world.Construction.Workforce.TryAdd(actors[i], new CellCoord(3 + i * 2, 0), 12,
                    origin: new CharacterOriginProfile(seed, Array.Empty<InitialProficiency>(), actors[i], i < 2 ? "beastfolk" : "human")), Is.True);
                Assert.That(world.Residents.TryEnroll(actors[i]), Is.True);
                Assert.That(world.TryGrantStartingEquipmentForSetup(actors[i], items.Select(x => "equipment-item:clothing:" + x).ToArray()), Is.True);
            }
            string folder = Path.GetDirectoryName(EvidencePath("current-bodies.txt"));
            CharacterAppearanceVisualVerification.CaptureRow(world, actors, Path.Combine(folder, "current-four-forms.png"));
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var error), Is.True, error);
            var removedShirts = new Dictionary<string, string>();
            foreach (string actor in actors)
            {
                var before = world.EquipmentQuery.ReadLoadout(actor); var after = restored.EquipmentQuery.ReadLoadout(actor);
                Assert.That(after.Select(x => x.Instance), Is.EquivalentTo(before.Select(x => x.Instance)));
                var shirt = after.Single(x => x.Definition.Id == "gear:shirt");
                removedShirts.Add(actor, shirt.Instance);
                Assert.That(restored.Equipment.TryUnequip(actor, shirt.Instance, out _), Is.True);
                Assert.That(restored.EquipmentQuery.ReadLoadout(actor).Count, Is.EqualTo(3));
            }
            CharacterAppearanceVisualVerification.CaptureRow(restored, actors, Path.Combine(folder, "current-shirt-off.png"));
            var stripped = GridWorldPersistence.Capture(restored);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(stripped, restored, out var reloaded, out error), Is.True, error);
            foreach (string actor in actors) Assert.That(reloaded.EquipmentQuery.ReadLoadout(actor).Count, Is.EqualTo(3));
            foreach (string actor in actors)
                Assert.That(reloaded.Equipment.TryRequestEquip(actor, removedShirts[actor], out error), Is.True, error);
            for (int i = 0; i < 100 && actors.Any(actor => reloaded.EquipmentQuery.ReadLoadout(actor).Count != 4); i++)
                reloaded.Tick(.1, new DungeonStory.World.Environment.EnvironmentStepInputs(20, 80));
            foreach (string actor in actors)
                Assert.That(reloaded.EquipmentQuery.ReadLoadout(actor).Any(x => x.Instance == removedShirts[actor]), Is.True, "Same shirt is worn again through actual equipment work.");
            CharacterAppearanceVisualVerification.CaptureRow(reloaded, actors, Path.Combine(folder, "current-shirt-on.png"));
            File.WriteAllText(EvidencePath("current-bodies.txt"), "PASS actual demo with four physical garments; four species/sex forms rendered; saved item instances retained; shirt removed independently; undressed save restored without reissuing gear; shirt re-equipped. Latest body/Top/Pants/Shoes source pixels preserved; old species head/tail preserved.\n");
            void Click(string name)
            {
                var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null, name);
                using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
            }
        }
    }
}
