using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class MonsterAppearanceTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        [Test]
        public static void PrisonFormUsesAuthoredPartsAcrossReload()
        {
            var world = ConvertedMarshWarden();
            var id = world.Construction.Workforce.WorkerSnapshots.Single(worker => world.TryReadKinAppearance(worker.Id, out _)).Id;
            Assert.That(world.TryReadKinAppearance(id, out var form), Is.True);
            Assert.That(form.FormId, Is.EqualTo("form:marsh-warden"));
            Assert.That(form.Parts.Count, Is.EqualTo(4));
            Assert.That(form.Parts[1].End.x, Is.EqualTo(-form.Parts[0].End.x));
            Assert.That(form.Parts[0].Color, Is.EqualTo(new Color32(64, 219, 177, 255)));
            Assert.That(form.Parts[2].Color, Is.Not.EqualTo(form.Parts[0].Color));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out var why), Is.True, why);
            Assert.That(loaded.TryReadKinAppearance(id, out var restored), Is.True);
            Assert.That(restored.Parts[0].End, Is.EqualTo(form.Parts[0].End));
        }

        [Test]
        public static void MigratedMothMatchesLegacyShape()
        {
            var moth = AssetDatabase.LoadAssetAtPath<ScriptableObject>(Folder + "Moth warden.asset");
            using var authored = new SerializedObject(moth);
            Assert.That(authored.FindProperty("adornments").arraySize, Is.Positive);
            Assert.That(authored.FindProperty("legacyCrestScale").floatValue, Is.Zero);
            var expected = Appearance(Convert(moth));
            var legacy = Object.Instantiate(moth);
            try
            {
                using var old = new SerializedObject(legacy);
                old.FindProperty("adornments").ClearArray();
                old.FindProperty("legacyCrestScale").floatValue = 1.15f;
                old.ApplyModifiedPropertiesWithoutUndo();
                var actual = Appearance(Convert(legacy, moth));
                Assert.That(actual.Parts.Count, Is.EqualTo(expected.Parts.Count));
                for (int i = 0; i < actual.Parts.Count; i++)
                {
                    var oldPart = actual.Parts[i];
                    var authoredPart = expected.Parts[i];
                    Assert.That(Vector2.Distance(oldPart.Start, authoredPart.Start), Is.LessThan(.00001f));
                    Assert.That(Vector2.Distance(oldPart.End, authoredPart.End), Is.LessThan(.00001f));
                    Assert.That(oldPart.Width, Is.EqualTo(authoredPart.Width).Within(.00001f));
                    Assert.That(oldPart.Color, Is.EqualTo(authoredPart.Color));
                }
            }
            finally { Object.DestroyImmediate(legacy); }
        }

        private static KinAppearance Appearance(GridWorld world)
        {
            foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                if (world.TryReadKinAppearance(worker.Id, out var form)) return form;
            throw new AssertionException("Converted prisoner must have a monster form.");
        }

        public static GridWorld ConvertedMarshWarden() =>
            Convert(AssetDatabase.LoadAssetAtPath<ScriptableObject>(Folder + "Marsh warden.asset"));

        // The workshops differ only by their serialized form reference.
        private static GridWorld Convert(ScriptableObject form, ScriptableObject original = null)
        {
            var blueprint = AssetDatabase.LoadAssetAtPath<ScriptableObject>(Folder + "Prison workshop.asset");
            var workshop = AssetDatabase.LoadAssetAtPath<ScriptableObject>(Folder + "Stonecutting and custody.asset");
            Assert.That(form, Is.Not.Null);
            var prison = Object.Instantiate(blueprint);
            var behavior = Object.Instantiate(workshop);
            GridWorld world;
            try
            {
                using var rule = new SerializedObject(behavior);
                rule.FindProperty("monsterForm").objectReferenceValue = form;
                rule.ApplyModifiedPropertiesWithoutUndo();
                using var edits = new SerializedObject(prison);
                Replace(edits.FindProperty("features"), workshop, behavior);
                edits.ApplyModifiedPropertiesWithoutUndo();
                world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine),
                    catalog =>
                    {
                        Replace(catalog.FindProperty("facilities"), blueprint, prison);
                        if (original) Replace(catalog.FindProperty("monsterForms"), original, form);
                    });
            }
            finally { Object.DestroyImmediate(prison); Object.DestroyImmediate(behavior); }

            var cell = new CellCoord(5, 0);
            Assert.That(world.Facilities.TryPlaceForSetup("prison", "prison-workshop", cell, 0, out var why), Is.True, why);
            Assert.That(world.Defense.TryEnter("invader:scout", cell, new CellCoord(16, 0)), Is.True);
            var id = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(id, "prison", out why), Is.True, why);
            for (int i = 0; i < 12; i++)
            {
                Assert.That(world.TryPersuadePrisoner(id, out why), Is.True, why);
                Assert.That(world.Captivity.TryRead(id, out var captive), Is.True);
                if (captive.WillMutate) break;
                world.Tick(captive.InterviewWait + .05, new EnvironmentStepInputs(20, 70));
            }
            Assert.That(world.TryConvertPrisoner(id, out why), Is.True, why);
            return world;
        }

        private static void Replace(SerializedProperty entries, Object oldEntry, Object replacement)
        {
            for (int i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                if (entry.objectReferenceValue != oldEntry) continue;
                entry.objectReferenceValue = replacement;
                return;
            }
            Assert.Fail("Missing serialized reference to " + oldEntry.name);
        }
    }
}
