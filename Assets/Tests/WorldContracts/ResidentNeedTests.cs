using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentNeedTests
    {
        internal const string Hunger = "need:hunger", Thirst = "need:thirst";
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        internal const string Person = "resident";
        private const string Table = "canteen", Water = "drinking-water";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static void Verify()
        {
            DrinkingRequiresStockAndRelievesOnlyThirst();
            AuthoredNeedsAdvanceIndependentlyAndRestoreById();
            VersionNineMigratesHungerAndInitializesThirst();
            TwoNeedSaveRestoresExistingValuesAndInitializesNewNeeds();
            Version34NeedsBecomeSatisfactionOnceAndContinueToDecline();
            LegacyRoutineFieldsConvertOnlyOnce();
            ComfortUsesAuthoredThresholdAndRestoresFromNeedValues();
            ResidentFacilityNeedTests.Verify();
        }

        [Test]
        public static void ComfortUsesAuthoredThresholdAndRestoresFromNeedValues()
        {
            var world = World(settings => HoldNeedsAtFraction(settings, .8f));
            Assert.That(world.Residents.TryRead(Person, out var baseline), Is.True);
            var save = Save(world);
            var actor = Array.Find(save.residents.actors, row => row.id == Person);
            foreach (var pair in new[] { (Hunger,.04), (Thirst,.03), ("need:sleep",.04),
                ("need:fun",.04), ("need:excretion",.02), ("need:hygiene",.03) })
            {
                var need = Array.Find(actor.needs, row => row.id == pair.Item1);
                need.value = .85f;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var error), Is.True, error);
                Assert.That(loaded.Residents.TryRead(Person, out var comfortable), Is.True);
                Assert.That(comfortable.Mood - baseline.Mood, Is.EqualTo(pair.Item2).Within(1e-6), pair.Item1);
                need.value = .8f;
            }
            var drinking = World(settings =>
            {
                HoldNeedsAtFraction(settings, .8f);
                ConfigureNeed(settings, Thirst, .19f, .05f);
            });
            Assert.That(drinking.Facilities.TryPlaceForSetup(Table, "table", new CellCoord(1, 0), 0, out var reason), Is.True, reason);
            Assert.That(drinking.Facilities.TryDepositItem(Table, Water, 3), Is.True);
            for (int i = 0; i < 80 && Read(drinking, Person, Thirst) < .85f; i++) drinking.Tick(.1, Ambient);
            Assert.That(drinking.Residents.TryRead(Person, out var relieved), Is.True);
            Assert.That(relieved.Mood - baseline.Mood, Is.EqualTo(.03).Within(1e-6));
            for (int i = 0; i < 100 && Read(drinking, Person, Thirst) >= .85f; i++) drinking.Tick(.1, Ambient);
            Assert.That(drinking.Residents.TryRead(Person, out var noLongerComfortable), Is.True);
            Assert.That(noLongerComfortable.Mood, Is.EqualTo(baseline.Mood).Within(1e-6));
        }

        internal static void HoldNeedsAtFraction(SerializedObject routine, float fraction = 1)
        {
            var needs = routine.FindProperty("needs");
            for (int i = 0; i < needs.arraySize; i++)
            {
                var entry = needs.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("initialSatisfaction").floatValue = Mathf.Lerp(
                    entry.FindPropertyRelative("minimum").floatValue, entry.FindPropertyRelative("maximum").floatValue, fraction);
                entry.FindPropertyRelative("perSecond").floatValue = 0;
                entry.FindPropertyRelative("workPerSecond").floatValue = 0;
            }
        }

        internal static void ConfigureNeed(SerializedObject routine, string id, float initial, float perSecond, float workPerSecond = 0)
        {
            var needs = routine.FindProperty("needs");
            for (int i = 0; i < needs.arraySize; i++)
            {
                var entry = needs.GetArrayElementAtIndex(i);
                var definition = (ResidentNeedSO)entry.FindPropertyRelative("definition").objectReferenceValue;
                using var identity = new SerializedObject(definition);
                if (identity.FindProperty("id").stringValue != id) continue;
                entry.FindPropertyRelative("initialSatisfaction").floatValue = initial;
                entry.FindPropertyRelative("perSecond").floatValue = perSecond;
                entry.FindPropertyRelative("workPerSecond").floatValue = workPerSecond;
                return;
            }
            Assert.Fail("Missing authored need " + id);
        }

        internal static double Read(GridWorld world, string person, string id)
        {
            Assert.That(world.Residents.TryReadNeed(person, id, out var value), Is.True, person + " / " + id);
            return value;
        }

        internal static GridWorld World(Action<SerializedObject> configure, Action<SerializedObject> configureCatalog = null, int height = 1, bool regional = false)
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Folder + "WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(Folder + "Daily resident routine.asset"));
            try
            {
                using var settings = new SerializedObject(routine);
                configure(settings);
                settings.ApplyModifiedPropertiesWithoutUndo();
                using var content = new SerializedObject(catalog);
                content.FindProperty("residentRoutine").objectReferenceValue = routine;
                configureCatalog?.Invoke(content);
                content.ApplyModifiedPropertiesWithoutUndo();
                var cell = new CellData(TerrainKind.Ground, CellArea.Interior);
                var world = regional ? catalog.CreateRegionalWorld(20, height, cell, seed: 111) : catalog.CreateWorld(20, height, cell);
                Assert.That(world.Construction.Workforce.TryAdd(Person, new CellCoord(1, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Person), Is.True);
                return world;
            }
            finally
            {
                Object.DestroyImmediate(routine);
                Object.DestroyImmediate(catalog);
            }
        }

        internal static GridWorldSaveData Save(GridWorld world) =>
            JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));

        internal static FortressSiteSO CloneRegionalFort(SerializedObject catalog, string siteId, out WorldMapGenerationSO map)
        {
            var source = (WorldMapGenerationSO)catalog.FindProperty("worldMapGeneration").objectReferenceValue;
            var fort = Object.Instantiate(CampaignContentCompiler.EnumerateFortSites(source).Single(site => site.Id == siteId));
            map = BindRegionalFort(catalog, fort);
            return fort;
        }

        internal static WorldMapGenerationSO BindRegionalFort(SerializedObject catalog, FortressSiteSO fort)
        {
            var source = (WorldMapGenerationSO)catalog.FindProperty("worldMapGeneration").objectReferenceValue;
            var map = Object.Instantiate(source);
            catalog.FindProperty("worldMapGeneration").objectReferenceValue = map;
            using var settings = new SerializedObject(map);
            var placements = settings.FindProperty("placements");
            int replaced = 0;
            for (int i = placements.arraySize - 1; i >= 0; i--)
            {
                var reference = placements.GetArrayElementAtIndex(i).FindPropertyRelative("site");
                if (reference.objectReferenceValue is FortressSiteSO existing && existing.Id == fort.Id)
                { reference.objectReferenceValue = fort; replaced++; }
            }
            Assert.That(replaced, Is.EqualTo(1));
            settings.ApplyModifiedPropertiesWithoutUndo();
            return map;
        }

        internal static void UseEntranceGuards(SerializedObject fort, SerializedObject catalog)
        {
            var species = fort.FindProperty("guardSpecies");
            if (!species.objectReferenceValue)
            {
                var source = fort.FindProperty("garrisonProfile").objectReferenceValue;
                Assert.That(source, Is.Not.Null);
                using var roster = new SerializedObject(source);
                var units = roster.FindProperty("units"); Assert.That(units.arraySize, Is.GreaterThan(0));
                species.objectReferenceValue = units.GetArrayElementAtIndex(0).FindPropertyRelative("species").objectReferenceValue;
            }
            Assert.That(species.objectReferenceValue, Is.Not.Null);
            var registered = catalog.FindProperty("species"); int matches = 0;
            for (int i = 0; i < registered.arraySize; i++) if (registered.GetArrayElementAtIndex(i).objectReferenceValue == species.objectReferenceValue) matches++;
            Assert.That(matches, Is.EqualTo(1));
            foreach (var field in new[] { "garrisonProfile", "recruitmentProfile", "economyProfile" }) fort.FindProperty(field).objectReferenceValue = null;
            fort.FindProperty("recruitmentProfiles").arraySize = 0;
            fort.FindProperty("supplyRoutes").arraySize = 0;
        }

        [Test]
        public static void LegacyRoutineFieldsConvertOnlyOnce()
        {
            string path = AssetDatabase.GenerateUniqueAssetPath("Assets/LegacyRoutineMigrationTest.asset");
            string project = Directory.GetParent(Application.dataPath).FullName;
            string temporary = Path.Combine(project, path);
            string template = File.ReadAllText(Path.Combine(project, Folder, "Daily resident routine.asset"));
            int firstNeed = template.IndexOf("  - definition:", StringComparison.Ordinal);
            Assert.That(firstNeed, Is.GreaterThan(0), "Missing needs array in the authored routine.");
            string legacy = template.Substring(0, firstNeed) +
                "  - minimum: 2\n    maximum: 7\n    initial: 6\n    comfortableThrough: 0.25\n";
            try
            {
                File.WriteAllText(temporary, legacy);
                const ImportAssetOptions import = ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport;
                AssetDatabase.ImportAsset(path, import);
                var migrated = AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(path);
                Check(migrated);
                EditorUtility.SetDirty(migrated);
                AssetDatabase.SaveAssetIfDirty(migrated);
                Assert.That(File.ReadAllText(temporary), Does.Contain("satisfactionValues: 1"));
                Resources.UnloadAsset(migrated);
                AssetDatabase.ImportAsset(path, import);
                Check(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(path));
            }
            finally
            {
                if (File.Exists(temporary)) Assert.That(AssetDatabase.DeleteAsset(path), Is.True, path);
            }

            static void Check(ResidentRoutineSO source)
            {
                Assert.That(source, Is.Not.Null, "Native importer should load the temporary resident routine.");
                using var serialized = new SerializedObject(source);
                var needs = serialized.FindProperty("needs");
                Assert.That(needs.arraySize, Is.EqualTo(1));
                var need = needs.GetArrayElementAtIndex(0);
                Assert.That(need.FindPropertyRelative("initialSatisfaction").floatValue, Is.EqualTo(3));
                Assert.That(need.FindPropertyRelative("comfortAtOrAbove").floatValue, Is.EqualTo(.75f));
            }
        }

        // Older sandbox checkpoints stored the six standard 0..1 needs as deficits.
        internal static void WriteLegacySandboxNeeds(GridWorldSaveData save, int version)
        {
            save.version = version;
            foreach (var actor in save.residents.actors)
                foreach (var need in actor.needs) need.value = 1 - need.value;
        }

        [Test]
        public static void DrinkingRequiresStockAndRelievesOnlyThirst()
        {
            var world = World(settings =>
            {
                ConfigureNeed(settings, Hunger, .9f, 0);
                ConfigureNeed(settings, Thirst, 0f, 0);
            });
            Assert.That(world.Facilities.TryPlaceForSetup(Table, "table", new CellCoord(10, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(Table, "meal", 1), Is.True);
            world.Tick(3, Ambient);
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var before), Is.True);
            Assert.That(before.OccupiedSeats, Is.Zero);
            Assert.That(before.Inventory.Count("meal"), Is.EqualTo(1));
            Assert.That(Read(world, Person, Thirst), Is.Zero);

            Assert.That(world.Facilities.TryDepositItem(Table, Water, 1), Is.True);
            for (int i = 0; i < 150 && Read(world, Person, Thirst) == 0; i++)
                world.Tick(.1, Ambient);
            Assert.That(Read(world, Person, Thirst), Is.GreaterThan(0));
            Assert.That(Read(world, Person, Hunger), Is.EqualTo(.9).Within(1e-6));
            Assert.That(world.Facilities.TryGetSnapshot(Table, out var after), Is.True);
            Assert.That(after.OccupiedSeats, Is.Zero);
            Assert.That(after.Inventory.Count(Water), Is.Zero);
            Assert.That(after.Inventory.Count("meal"), Is.EqualTo(1));
        }

        [Test]
        public static void AuthoredNeedsAdvanceIndependentlyAndRestoreById()
        {
            const string rest = "need:test-rest";
            var definition = ScriptableObject.CreateInstance<ResidentNeedSO>();
            try
            {
                using var identity = new SerializedObject(definition);
                identity.FindProperty("id").stringValue = rest;
                identity.ApplyModifiedPropertiesWithoutUndo();
                var world = World(settings =>
                {
                    ConfigureNeed(settings, Hunger, .9f, .1f);
                    ConfigureNeed(settings, Thirst, .8f, .05f);
                    var entries = settings.FindProperty("needs");
                    int index = entries.arraySize++;
                    var entry = entries.GetArrayElementAtIndex(index);
                    entry.FindPropertyRelative("definition").objectReferenceValue = definition;
                    entry.FindPropertyRelative("minimum").floatValue = 2;
                    entry.FindPropertyRelative("maximum").floatValue = 7;
                    entry.FindPropertyRelative("initialSatisfaction").floatValue = 5;
                    entry.FindPropertyRelative("perSecond").floatValue = .5f;
                });
                world.Tick(3, Ambient);
                var saved = Save(world);
                Array.Reverse(saved.residents.actors[0].needs);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var error), Is.True, error);
                Assert.That(Read(loaded, Person, Hunger), Is.EqualTo(.6).Within(1e-6));
                Assert.That(Read(loaded, Person, Thirst), Is.EqualTo(.65).Within(1e-6));
                Assert.That(Read(loaded, Person, rest), Is.EqualTo(3.5).Within(1e-6));
                loaded.Tick(4, Ambient);
                Assert.That(Read(loaded, Person, rest), Is.EqualTo(2).Within(1e-6));

                var legacy = Save(world);
                legacy.version = 34;
                foreach (var row in legacy.residents.actors[0].needs)
                    row.value = row.id == rest ? 5.5 : 1 - row.value;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var migrated, out error), Is.True, error);
                Assert.That(Read(migrated, Person, rest), Is.EqualTo(3.5).Within(1e-6));

                var rows = saved.residents.actors[0].needs;
                rows[1].id = rows[0].id;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out _), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(Read(world, Person, rest), Is.EqualTo(3.5).Within(1e-6));
            }
            finally { Object.DestroyImmediate(definition); }
        }

        [Test]
        public static void TwoNeedSaveRestoresExistingValuesAndInitializesNewNeeds()
        {
            var world = World(settings =>
            {
                HoldNeedsAtFraction(settings, .7f);
                ConfigureNeed(settings, Hunger, .8f, .1f);
                ConfigureNeed(settings, Thirst, .6f, .05f);
            });
            world.Tick(1, Ambient);
            var old = Save(world);
            old.version = 15;
            var actor = old.residents.actors[0];
            actor.needs = Array.FindAll(actor.needs, row => row.id == Hunger || row.id == Thirst);
            foreach (var need in actor.needs)
                need.value = need.id == Hunger ? .3 : .45;
            Array.Reverse(actor.needs);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(old, world, out var restored, out var error), Is.True, error);
            Assert.That(Read(restored, Person, Hunger), Is.EqualTo(.7).Within(1e-6));
            Assert.That(Read(restored, Person, Thirst), Is.EqualTo(.55).Within(1e-6));
            foreach (string need in new[] { "need:sleep", "need:excretion", "need:hygiene", "need:fun" })
                Assert.That(Read(restored, Person, need), Is.EqualTo(.7).Within(1e-6), need);
        }

        [Test]
        public static void Version34NeedsBecomeSatisfactionOnceAndContinueToDecline()
        {
            string[] ids = { Hunger, Thirst, "need:sleep", "need:excretion", "need:hygiene", "need:fun" };
            var world = World(settings =>
            {
                foreach (string id in ids) ConfigureNeed(settings, id, .8f, .01f);
            });
            var legacy = Save(world);
            legacy.version = 34;
            var rows = legacy.residents.actors[0].needs;
            for (int i = 0; i < ids.Length; i++)
                Array.Find(rows, row => row.id == ids[i]).value = .1 + .05 * i;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var migrated, out var error), Is.True, error);
            var current = Save(migrated);
            Assert.That(current.version, Is.GreaterThanOrEqualTo(35));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(current, migrated, out var resumed, out error), Is.True, error);
            for (int i = 0; i < ids.Length; i++)
            {
                double expected = .9 - .05 * i;
                Assert.That(Array.Find(current.residents.actors[0].needs, row => row.id == ids[i]).value, Is.EqualTo(expected).Within(1e-6));
                Assert.That(Read(resumed, Person, ids[i]), Is.EqualTo(expected).Within(1e-6), ids[i]);
            }
            resumed.Tick(1, Ambient);
            for (int i = 0; i < ids.Length; i++)
                Assert.That(Read(resumed, Person, ids[i]), Is.EqualTo(.89 - .05 * i).Within(1e-6), ids[i]);
        }

        [Test]
        public static void VersionNineMigratesHungerAndInitializesThirst()
        {
            var world = World(settings =>
            {
                ConfigureNeed(settings, Hunger, .9f, .03f);
                ConfigureNeed(settings, Thirst, .75f, .1f);
            });
            world.Tick(2, Ambient);
            var legacy = Save(world);
            legacy.version = 9;
            var row = legacy.residents.actors[0];
            row.needs = null;
            row.hunger = .72;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var loaded, out var error), Is.True, error);
            Assert.That(Read(loaded, Person, Hunger), Is.EqualTo(.28).Within(1e-6));
            Assert.That(Read(loaded, Person, Thirst), Is.EqualTo(.75).Within(1e-6));
        }
    }
}
