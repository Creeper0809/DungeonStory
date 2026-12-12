using System;
using DungeonStory.World.Content;
using DungeonStory.World.Research;
using DungeonStory.World.Residents;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ResearchUnlockGrantContractTests
    {
        [Test]
        public void ExtractionUnlock_RequiresTheRecipeAuthoredOnTheFacility()
        {
            const string folder = "Assets/Settings/World/Demo/NaturalTerrain/";
            var facility = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder + "SiteExtractor.asset");
            var recipe = AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>(folder + "ExtractionRecipe.asset");
            var other = Object.Instantiate(recipe);
            var project = ScriptableObject.CreateInstance<ResearchProjectSO>();
            var catalog = ScriptableObject.CreateInstance<ResearchCatalogSO>();
            try
            {
                using var projectData = new SerializedObject(project);
                projectData.FindProperty("id").stringValue = "research:extraction";
                projectData.FindProperty("label").stringValue = "Extraction";
                var unlocks = projectData.FindProperty("unlockedRecipes");
                unlocks.arraySize = 1;
                var target = unlocks.GetArrayElementAtIndex(0);
                target.FindPropertyRelative("facility").objectReferenceValue = facility;
                target.FindPropertyRelative("recipe").objectReferenceValue = recipe;
                projectData.ApplyModifiedPropertiesWithoutUndo();
                using var catalogData = new SerializedObject(catalog);
                var projects = catalogData.FindProperty("projects");
                projects.arraySize = 1;
                projects.GetArrayElementAtIndex(0).objectReferenceValue = project;
                catalogData.ApplyModifiedPropertiesWithoutUndo();

                var simulation = new ResearchSimulation(() => true, () => 0, _ => default,
                    (_, _) => 1, (_, _, _) => { }, (_, _) => { });
                simulation.Configure(catalog.Compile(new[] { facility }), null);
                Assert.That(simulation.IsRecipeUnlocked(facility.Id, recipe.OrderKey), Is.False);
                Assert.That(simulation.TryGrantUnlock("quest:extraction", project.Id, out _), Is.True);
                Assert.That(simulation.IsRecipeUnlocked(facility.Id, recipe.OrderKey), Is.True);

                Assert.That(other.OrderKey, Is.EqualTo(recipe.OrderKey));
                target.FindPropertyRelative("recipe").objectReferenceValue = other;
                projectData.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<ArgumentException>(() => catalog.Compile(new[] { facility }));
            }
            finally
            {
                Object.DestroyImmediate(catalog);
                Object.DestroyImmediate(project);
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void ExternalGrant_UnlocksOwnedPermissions_WithoutCompletingResearch_AndIsIdempotent()
        {
            bool editable = true;
            var simulation = Create(() => editable);
            Assert.That(simulation.IsFacilityUnlocked("facility:granted"), Is.False);
            Assert.That(simulation.IsRecipeUnlocked("facility:workshop", "recipe:granted"), Is.False);
            Assert.That(simulation.TryGrantUnlock("quest:one/reward:unlock", "research:first", out _), Is.True);
            Assert.That(simulation.IsFacilityUnlocked("facility:granted"), Is.True);
            Assert.That(simulation.IsRecipeUnlocked("facility:workshop", "recipe:granted"), Is.True);
            Assert.That(simulation.Research.TryRead("research:first", out var project), Is.True);
            Assert.That(project.Work, Is.Zero);
            Assert.That(project.IsCompleted, Is.False);
            Assert.That(project.IsQueued, Is.False);
            Assert.That(simulation.Research.CompletionLog, Is.Empty);
            Assert.That(simulation.Research.CanQueue("research:second", out _), Is.False,
                "Permission grants must not satisfy research-work prerequisites.");
            int revision = simulation.Research.Revision;
            Assert.That(simulation.TryGrantUnlock("quest:one/reward:unlock", "research:first", out _), Is.True);
            Assert.That(simulation.Research.Revision, Is.EqualTo(revision));
            Assert.That(simulation.TryGrantUnlock("quest:one/reward:unlock", "research:second", out _), Is.False);
            Assert.That(simulation.TryGrantUnlock("quest:other", "research:missing", out _), Is.False);
            Assert.That(simulation.TryGrantUnlock("", "research:first", out _), Is.False);
            editable = false;
            Assert.That(simulation.TryGrantUnlock("quest:blocked", "research:second", out _), Is.False);
            Assert.That(simulation.Research.Revision, Is.EqualTo(revision));
        }

        [Test]
        public void Grants_RestoreWithoutDuplicateRewards_AndRejectMalformedSourcesAtomically()
        {
            var simulation = Create(() => true);
            simulation.TryGrantUnlock("quest:one/reward:unlock", "research:first", out _);
            var saved = simulation.Capture();
            var restored = Create(() => true);
            restored.Restore(saved, Array.Empty<SavedResident>(), _ => false);
            Assert.That(restored.IsFacilityUnlocked("facility:granted"), Is.True);
            int revision = restored.Research.Revision;
            Assert.That(restored.TryGrantUnlock("quest:one/reward:unlock", "research:first", out _), Is.True);
            Assert.That(restored.Research.Revision, Is.EqualTo(revision));
            Assert.That(restored.Capture().grants.Length, Is.EqualTo(1));

            var invalid = simulation.Capture();
            invalid.grants = new[]
            {
                new ResearchCheckpoint.UnlockGrant { source = "duplicate", project = "research:first" },
                new ResearchCheckpoint.UnlockGrant { source = "duplicate", project = "research:second" }
            };
            Assert.Throws<ArgumentException>(() => restored.Restore(invalid, Array.Empty<SavedResident>(), _ => false));
            Assert.That(restored.IsFacilityUnlocked("facility:granted"), Is.True);
            Assert.That(restored.Research.Revision, Is.EqualTo(revision));
            Assert.That(restored.Capture().grants[0].source, Is.EqualTo("quest:one/reward:unlock"));
            invalid.grants = new[] { new ResearchCheckpoint.UnlockGrant { source = "quest:invalid", project = "research:unknown" } };
            Assert.Throws<ArgumentException>(() => restored.Restore(invalid, Array.Empty<SavedResident>(), _ => false));
            Assert.That(restored.IsFacilityUnlocked("facility:granted"), Is.True);

            saved.grants = null;
            restored.Restore(saved, Array.Empty<SavedResident>(), _ => false);
            Assert.That(restored.IsFacilityUnlocked("facility:granted"), Is.False);
            Assert.That(restored.Capture().grants, Is.Empty);
        }

        private static ResearchSimulation Create(Func<bool> canEdit)
        {
            var simulation = new ResearchSimulation(canEdit, () => 0, _ => default,
                (_, _) => 1, (_, _, _) => { }, (_, _) => { });
            simulation.Configure(new[]
            {
                new ResearchDefinition("research:first", "First", 10, Array.Empty<string>(),
                    new[] { "facility:granted" }, new[] { new ResearchRecipeTarget("facility:workshop", "recipe:granted") }),
                new ResearchDefinition("research:second", "Second", 10, new[] { "research:first" },
                    Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>())
            }, null);
            return simulation;
        }
    }
}
