using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentTraitTests
    {
        private const string Subject = ResidentNeedTests.Person, Neighbor = "neighbor";
        private const string Hunger = ResidentNeedTests.Hunger, Sleep = "need:sleep", Thirst = ResidentNeedTests.Thirst;
        private const string Appetite = "trait:small-appetite", Sleeper = "trait:light-sleeper";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private const double Epsilon = 1e-6;

        public static void Verify()
        {
            TraitsChangeFutureNeedRatesForTheirOwnerAcrossReloadAndRemoval();
            TheCompiledDescriptionUsesTheSameNeedRateAsPlay();
            RaidObjectivesAndTraitsShareOneDefinitionForEachTaskId();
            LegacyResidentsHaveNoTraitsAndMalformedTraitListsAreRejected();
            OneStockedMealRelievesMoreHungerForTheResidentWithSmallAppetite();
            SleepingInABedRelievesLessSleepPressureForTheLightSleeper();
            PerformanceScaleTraitScalesRealPerformanceQueriesAndRejectsInvalidInputs();
            MoodScaleTraitChangesBaseMoodDistressLossAndBreakdownChance();
            PersonalityAxisBiasStacksClampsAndUpdatesOnTraitChange();
            TraitPresenceConditionCreatesStaticSynergyBetweenTraits();
            LiveContextualConditionsRespondDynamicallyToHourEnvironmentAndRoom();
            TraitPowerValueAndExperienceRequirementCompileFromModularParts();
        }

        [Test]
        public static void RaidObjectivesAndTraitsShareOneDefinitionForEachTaskId()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var originalTask = AssetDatabase.LoadAssetAtPath<ResidentTaskSO>(folder + "Plunder task.asset");
            var otherTask = Object.Instantiate(originalTask);
            var siege = Object.Instantiate(AssetDatabase.LoadAssetAtPath<UnityEngine.ScriptableObject>(folder + "Core siege.asset"));
            var raid = AssetDatabase.LoadAssetAtPath<UnityEngine.ScriptableObject>(folder + "Warehouse raid.asset");
            try
            {
                using var catalogFields = new SerializedObject(catalog);
                var objectives = catalogFields.FindProperty("raidObjectives");
                objectives.arraySize = 2;
                objectives.GetArrayElementAtIndex(0).objectReferenceValue = siege;
                objectives.GetArrayElementAtIndex(1).objectReferenceValue = raid;
                catalogFields.ApplyModifiedPropertiesWithoutUndo();
                using var siegeFields = new SerializedObject(siege);
                var task = siegeFields.FindProperty("workTask");
                task.objectReferenceValue = originalTask;
                siegeFields.ApplyModifiedPropertiesWithoutUndo();
                Assert.DoesNotThrow(CreateWorld, "Multiple objectives and traits can share one task asset.");

                task.objectReferenceValue = otherTask;
                siegeFields.ApplyModifiedPropertiesWithoutUndo();
                var conflict = Assert.Throws<ArgumentException>(CreateWorld);
                Assert.That(conflict.Message, Does.Contain(originalTask.Id));
                objectives.arraySize = 1;
                catalogFields.ApplyModifiedPropertiesWithoutUndo();
                conflict = Assert.Throws<ArgumentException>(CreateWorld, "One objective still conflicts with the trait.");
                Assert.That(conflict.Message, Does.Contain(originalTask.Id));

                using var taskFields = new SerializedObject(otherTask);
                taskFields.FindProperty("id").stringValue = "task:siege-preparation";
                taskFields.ApplyModifiedPropertiesWithoutUndo();
                Assert.DoesNotThrow(CreateWorld, "An objective may use its own task even when no trait modifies it.");
            }
            finally
            {
                Object.DestroyImmediate(siege);
                Object.DestroyImmediate(otherTask);
                Object.DestroyImmediate(catalog);
            }

            void CreateWorld() => catalog.CreateWorld(20, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        }

        [Test]
        public static void TheCompiledDescriptionUsesTheSameNeedRateAsPlay()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var trait = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentTraitSO>(folder + "Small appetite.asset"));
            var effect = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentNeedProgressTraitSO>(folder + "Slower hunger.asset"));
            try
            {
                using (var effectData = new SerializedObject(effect))
                {
                    effectData.FindProperty("factor").doubleValue = .625;
                    effectData.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var traitData = new SerializedObject(trait))
                {
                    traitData.FindProperty("effects").GetArrayElementAtIndex(0).objectReferenceValue = effect;
                    traitData.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = Pair(settings =>
                {
                    var traits = settings.FindProperty("traits");
                    traits.arraySize = 1;
                    traits.GetArrayElementAtIndex(0).objectReferenceValue = trait;
                    ResidentNeedTests.ConfigureNeed(settings, Hunger, .8f, .03f);
                    ResidentNeedTests.ConfigureNeed(settings, Sleep, .8f, .02f);
                    ResidentNeedTests.ConfigureNeed(settings, Thirst, .8f, .01f);
                });
                var catalog = world.Residents.TraitCatalog;
                if (catalog is System.Collections.ICollection collection)
                    Assert.That(collection.SyncRoot, Is.Not.InstanceOf<System.Collections.IList>());
                Assert.That(catalog.Single().Description, Does.Contain("×0.625"));
                Assert.That(catalog.Single().PersonalityAxes, Is.Empty);
                Assert.That(catalog.Single().PersonalityEffects, Is.Empty);
                Assert.That(world.Residents.TryGainTrait(Subject, Appetite), Is.True);
                AssertRates(world, .625, 1);
                Assert.That(world.Residents.TryUnenroll(Subject), Is.True);
                Assert.That(world.Residents.GetTraits(Subject).Single().Id, Is.EqualTo(Appetite));
                Assert.That(world.Residents.CanChangeTraits(Subject), Is.False);
                Assert.That(world.Residents.TryLoseTrait(Subject, Appetite), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(trait);
                Object.DestroyImmediate(effect);
            }
        }

        [Test]
        public static void TraitsChangeFutureNeedRatesForTheirOwnerAcrossReloadAndRemoval()
        {
            var world = Pair(settings =>
            {
                ResidentNeedTests.ConfigureNeed(settings, Hunger, .8f, .03f);
                ResidentNeedTests.ConfigureNeed(settings, Sleep, .8f, .02f);
                ResidentNeedTests.ConfigureNeed(settings, Thirst, .8f, .01f);
            });
            var ids = world.Residents.TraitCatalog.Select(trait => trait.Id).ToArray();
            Assert.That(ids, Does.Contain(Appetite).And.Contain(Sleeper));
            Assert.That(world.Residents.GetTraits(Subject), Is.Empty);
            Assert.That(world.Residents.GetTraits(Neighbor), Is.Empty);
            double hunger = Need(world, Subject, Hunger), sleep = Need(world, Subject, Sleep);
            Assert.That(world.Residents.TryGainTrait(Subject, Appetite), Is.True);
            Assert.That(world.Residents.TryGainTrait(Subject, Sleeper), Is.True);
            Assert.That(world.Residents.TryGainTrait(Subject, Appetite), Is.False);
            Assert.That(world.Residents.TryGainTrait(Subject, "trait:missing"), Is.False);
            Assert.That(world.Residents.TryGainTrait("missing-resident", Sleeper), Is.False);
            Assert.That(world.Residents.TryLoseTrait(Neighbor, Sleeper), Is.False);
            Assert.That(Need(world, Subject, Hunger), Is.EqualTo(hunger));
            Assert.That(Need(world, Subject, Sleep), Is.EqualTo(sleep));
            Assert.That(Changes(world), Is.EqualTo(2));
            AssertRates(world, .75, 1.2);

            hunger = Need(world, Subject, Hunger);
            sleep = Need(world, Subject, Sleep);
            world = Reload(world);
            Assert.That(world.Residents.GetTraits(Subject).Select(trait => trait.Id), Is.EquivalentTo(new[] { Appetite, Sleeper }));
            Assert.That(world.Residents.GetTraits(Neighbor), Is.Empty);
            Assert.That(Changes(world), Is.EqualTo(2));
            Assert.That(Need(world, Subject, Hunger), Is.EqualTo(hunger).Within(Epsilon));
            Assert.That(Need(world, Subject, Sleep), Is.EqualTo(sleep).Within(Epsilon));
            AssertRates(world, .75, 1.2);

            hunger = Need(world, Subject, Hunger);
            Assert.That(world.Residents.TryLoseTrait(Subject, Appetite), Is.True);
            Assert.That(world.Residents.TryLoseTrait(Subject, Appetite), Is.False);
            Assert.That(Need(world, Subject, Hunger), Is.EqualTo(hunger));
            Assert.That(Changes(world), Is.EqualTo(3));
            AssertRates(world, 1, 1.2);
            sleep = Need(world, Subject, Sleep);
            Assert.That(world.Residents.TryLoseTrait(Subject, Sleeper), Is.True);
            Assert.That(Need(world, Subject, Sleep), Is.EqualTo(sleep));
            world = Reload(world);
            Assert.That(world.Residents.GetTraits(Subject), Is.Empty);
            Assert.That(Changes(world), Is.EqualTo(4));
            AssertRates(world, 1, 1);
        }

        [Test]
        public static void LegacyResidentsHaveNoTraitsAndMalformedTraitListsAreRejected()
        {
            var world = Pair();
            var legacy = ResidentNeedTests.Save(world);
            ResidentNeedTests.WriteLegacySandboxNeeds(legacy, 23);
            foreach (var resident in legacy.residents.actors) resident.traits = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var migrated, out var error), Is.True, error);
            Assert.That(migrated.Residents.GetTraits(Subject), Is.Empty);
            Assert.That(Changes(migrated), Is.Zero);

            Assert.That(world.Residents.TryGainTrait(Subject, Appetite), Is.True);
            var saved = ResidentNeedTests.Save(world);
            var row = saved.residents.actors.Single(resident => resident.id == Subject);
            foreach (var invalid in new[] { new[] { Appetite, Appetite }, new[] { "trait:missing" } })
            {
                row.traits = invalid;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out _), Is.False);
                Assert.That(rejected, Is.Null);
            }
            Assert.That(world.Residents.GetTraits(Subject).Single().Id, Is.EqualTo(Appetite));
            Assert.That(Changes(world), Is.EqualTo(1));
        }

        [Test]
        public static void OneStockedMealRelievesMoreHungerForTheResidentWithSmallAppetite()
        {
            // Compare the trait at equal organ function, including for the resident waiting for a seat.
            var world = Pair(settings => ResidentNeedTests.ConfigureNeed(settings, Hunger, .25f, 0));
            Assert.That(world.Residents.TryGainTrait(Subject, Appetite), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("dining", "table", new CellCoord(2, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem("dining", "meal", 2), Is.True);
            double initial = Need(world, Subject, Hunger);
            Until(world, () => Meals(Subject) == 1 && Meals(Neighbor) == 1, "Both residents must eat one stocked meal.");
            Assert.That(world.Facilities.TryGetSnapshot("dining", out var table), Is.True);
            Assert.That(table.Inventory.Count("meal"), Is.Zero);
            Assert.That(table.OccupiedSeats, Is.Zero);
            double regular = Need(world, Neighbor, Hunger) - initial;
            Assert.That(regular, Is.GreaterThan(0).And.LessThan(1 - initial));
            Assert.That(Need(world, Subject, Hunger) - initial, Is.EqualTo(regular * 1.1).Within(Epsilon));

            int Meals(string id)
            {
                Assert.That(world.Residents.TryRead(id, out var actor), Is.True);
                return actor.Meals;
            }
        }

        [Test]
        public static void SleepingInABedRelievesLessSleepPressureForTheLightSleeper()
        {
            var world = Pair(settings => ResidentNeedTests.ConfigureNeed(settings, Sleep, .03f, 0));
            Assert.That(world.Residents.TryGainTrait(Subject, Sleeper), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("west-bed", "bed", new CellCoord(1, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup("east-bed", "bed", new CellCoord(4, 0), 0, out error), Is.True, error);
            Until(world, () => InBed(Subject) && InBed(Neighbor), "Both residents must reach their beds.");
            double subjectStart = Need(world, Subject, Sleep), neighborStart = Need(world, Neighbor, Sleep);
            world.Tick(2, Ambient);
            Assert.That(InBed(Subject) && InBed(Neighbor), Is.True);
            double regular = Need(world, Neighbor, Sleep) - neighborStart;
            Assert.That(regular, Is.GreaterThan(0));
            Assert.That(Need(world, Subject, Sleep) - subjectStart, Is.EqualTo(.9 * regular).Within(Epsilon));

            bool InBed(string id) => world.Residents.TryRead(id, out var actor) && actor.UsingFacility && actor.ActivityId == "activity:sleep";
        }

        [Test]
        public static void PerformanceScaleTraitScalesRealPerformanceQueriesAndRejectsInvalidInputs()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var constructFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(folder + "Construction speed.asset");
            var haulFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(folder + "Hauling speed.asset");
            var unregisteredFormula = Object.Instantiate(constructFormula);
            var fastBuild = ScriptableObject.CreateInstance<ResidentPerformanceScaleSO>();
            var slowHaul = ScriptableObject.CreateInstance<ResidentPerformanceScaleSO>();
            var trait = ScriptableObject.CreateInstance<ResidentTraitSO>();
            try
            {
                Edit(fastBuild, so => { so.FindProperty("formula").objectReferenceValue = constructFormula; so.FindProperty("factor").doubleValue = 1.35; });
                Edit(slowHaul, so => { so.FindProperty("formula").objectReferenceValue = haulFormula; so.FindProperty("factor").doubleValue = .8; });
                Edit(trait, so =>
                {
                    so.FindProperty("id").stringValue = "trait:dexterous-builder";
                    so.FindProperty("label").stringValue = "손재주";
                    SetObjectArray(so, "effects", fastBuild, slowHaul);
                });

                var world = Pair(settings => AppendTraits(settings, trait));
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double baseConstruct), Is.True);
                Assert.That(world.TryReadPerformance(Subject, haulFormula.Id, out double baseHaul), Is.True);
                Assert.That(world.TryReadPerformance(Neighbor, constructFormula.Id, out double neighborConstruct), Is.True);
                Assert.That(baseConstruct, Is.GreaterThan(0));
                Assert.That(baseHaul, Is.GreaterThan(0));

                Assert.That(world.Residents.TryGainTrait(Subject, "trait:dexterous-builder"), Is.True);
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double boostedConstruct), Is.True);
                Assert.That(world.TryReadPerformance(Subject, haulFormula.Id, out double loweredHaul), Is.True);
                Assert.That(world.TryReadPerformance(Neighbor, constructFormula.Id, out double unchangedNeighbor), Is.True);
                Assert.That(boostedConstruct, Is.EqualTo(baseConstruct * 1.35).Within(Epsilon));
                Assert.That(loweredHaul, Is.EqualTo(baseHaul * .8).Within(Epsilon));
                Assert.That(unchangedNeighbor, Is.EqualTo(neighborConstruct).Within(Epsilon));

                world = Reload(world);
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double reloadedConstruct), Is.True);
                Assert.That(reloadedConstruct, Is.EqualTo(baseConstruct * 1.35).Within(Epsilon));

                Assert.That(world.Residents.TryLoseTrait(Subject, "trait:dexterous-builder"), Is.True);
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double restoredConstruct), Is.True);
                Assert.That(restoredConstruct, Is.EqualTo(baseConstruct).Within(Epsilon));

                // Unregistered formula must be rejected at compile time.
                Edit(fastBuild, so => so.FindProperty("formula").objectReferenceValue = unregisteredFormula);
                Assert.Throws<ArgumentException>(() => Pair(settings => AppendTraits(settings, trait)));

                // Non-positive multiplier must be rejected at compile time.
                Edit(fastBuild, so => { so.FindProperty("formula").objectReferenceValue = constructFormula; so.FindProperty("factor").doubleValue = 0; });
                Assert.Throws<ArgumentException>(() => Pair(settings => AppendTraits(settings, trait)));
            }
            finally
            {
                Object.DestroyImmediate(trait);
                Object.DestroyImmediate(fastBuild);
                Object.DestroyImmediate(slowHaul);
                Object.DestroyImmediate(unregisteredFormula);
            }
        }

        [Test]
        public static void MoodScaleTraitChangesBaseMoodDistressLossAndBreakdownChance()
        {
            var calmEffect = ScriptableObject.CreateInstance<ResidentMoodScaleSO>();
            var calmTrait = ScriptableObject.CreateInstance<ResidentTraitSO>();
            var noopEffect = ScriptableObject.CreateInstance<ResidentMoodScaleSO>();
            var noopTrait = ScriptableObject.CreateInstance<ResidentTraitSO>();
            try
            {
                Edit(calmEffect, so =>
                {
                    so.FindProperty("baseMoodOffset").doubleValue = .12;
                    so.FindProperty("distressLossScale").doubleValue = .5;
                    so.FindProperty("breakdownChanceScale").doubleValue = 0;
                });
                Edit(calmTrait, so =>
                {
                    so.FindProperty("id").stringValue = "trait:iron-optimist";
                    so.FindProperty("label").stringValue = "강철 낙관";
                    SetObjectArray(so, "effects", calmEffect);
                });

                var world = Pair(settings =>
                {
                    AppendTraits(settings, calmTrait);
                    ResidentNeedTests.ConfigureNeed(settings, Hunger, .05f, 0);
                });
                Assert.That(world.Residents.TryRead(Subject, out var before), Is.True);
                Assert.That(world.Residents.TryGainTrait(Subject, "trait:iron-optimist"), Is.True);
                Assert.That(world.Residents.TryRead(Subject, out var after), Is.True);
                Assert.That(after.Mood - before.Mood, Is.EqualTo(.12).Within(Epsilon));

                var breakdown = new List<MoodContribution>();
                Assert.That(world.Residents.TryReadMoodBreakdown(Subject, breakdown, out double moodValue), Is.True);
                Assert.That(moodValue, Is.EqualTo(after.Mood).Within(Epsilon));
                Assert.That(breakdown.Any(c => c.Label == "특성 기본 기분" && Math.Abs(c.Amount - .12) < Epsilon), Is.True);

                // Tick long enough for sustained hunger distress stacks to form on both residents.
                for (int i = 0; i < 60; i++) world.Tick(1, Ambient);
                var subjectBreakdown = new List<MoodContribution>();
                var neighborBreakdown = new List<MoodContribution>();
                Assert.That(world.Residents.TryReadMoodBreakdown(Subject, subjectBreakdown, out _), Is.True);
                Assert.That(world.Residents.TryReadMoodBreakdown(Neighbor, neighborBreakdown, out _), Is.True);
                double neighborDistress = neighborBreakdown.Where(c => c.Amount < 0).Sum(c => c.Amount);
                double subjectDistress = subjectBreakdown.Where(c => c.Amount < 0).Sum(c => c.Amount);
                Assert.That(neighborDistress, Is.LessThan(0), "Neighbor must accrue sustained hunger distress.");
                Assert.That(subjectDistress, Is.EqualTo(neighborDistress * .5).Within(Epsilon), "Distress loss scale must halve sustained distress penalty.");

                // No-op mood scale must fail compile validation.
                Edit(noopEffect, so =>
                {
                    so.FindProperty("baseMoodOffset").doubleValue = 0;
                    so.FindProperty("distressLossScale").doubleValue = 1;
                    so.FindProperty("breakdownChanceScale").doubleValue = 1;
                });
                Edit(noopTrait, so =>
                {
                    so.FindProperty("id").stringValue = "trait:noop-mood";
                    so.FindProperty("label").stringValue = "무효과";
                    SetObjectArray(so, "effects", noopEffect);
                });
                Assert.Throws<ArgumentException>(() => Pair(settings => AppendTraits(settings, noopTrait)));
            }
            finally
            {
                Object.DestroyImmediate(calmTrait);
                Object.DestroyImmediate(calmEffect);
                Object.DestroyImmediate(noopTrait);
                Object.DestroyImmediate(noopEffect);
            }
        }

        [Test]
        public static void PersonalityAxisBiasStacksClampsAndUpdatesOnTraitChange()
        {
            var boldAxis = ScriptableObject.CreateInstance<ResidentPersonalityAxisSO>();
            var warmAxis = ScriptableObject.CreateInstance<ResidentPersonalityAxisSO>();
            var bold1 = ScriptableObject.CreateInstance<ResidentPersonalityBiasTraitSO>();
            var bold2 = ScriptableObject.CreateInstance<ResidentPersonalityBiasTraitSO>();
            var moodBonus = ScriptableObject.CreateInstance<ResidentMoodScaleSO>();
            var cold = ScriptableObject.CreateInstance<ResidentPersonalityBiasTraitSO>();
            var traitA = ScriptableObject.CreateInstance<ResidentTraitSO>();
            var traitB = ScriptableObject.CreateInstance<ResidentTraitSO>();
            try
            {
                Edit(boldAxis, so => { so.FindProperty("id").stringValue = "axis:bold"; so.FindProperty("displayName").stringValue = "대담함"; });
                Edit(warmAxis, so => { so.FindProperty("id").stringValue = "axis:warm"; so.FindProperty("displayName").stringValue = "온화함"; });
                Edit(bold1, so => { so.FindProperty("axis").objectReferenceValue = boldAxis; so.FindProperty("delta").doubleValue = .7; });
                Edit(bold2, so => { so.FindProperty("axis").objectReferenceValue = boldAxis; so.FindProperty("delta").doubleValue = .6; });
                Edit(cold, so => { so.FindProperty("axis").objectReferenceValue = warmAxis; so.FindProperty("delta").doubleValue = -.4; });
                Edit(traitA, so => { so.FindProperty("id").stringValue = "trait:brave-a"; so.FindProperty("label").stringValue = "용감"; SetObjectArray(so, "effects", bold1, cold); });
                Edit(moodBonus, so => so.FindProperty("baseMoodOffset").doubleValue = .08);
                Edit(traitB, so => { so.FindProperty("id").stringValue = "trait:reckless-b"; so.FindProperty("label").stringValue = "무모"; SetObjectArray(so, "effects", bold2, moodBonus); });

                var world = Pair(settings => AppendTraits(settings, traitA, traitB));
                Assert.That(world.Residents.ReadPersonalityAxis(Subject, "axis:bold"), Is.EqualTo(0));
                Assert.That(world.Residents.TryGainTrait(Subject, "trait:brave-a"), Is.True);
                Assert.That(world.Residents.ReadPersonalityAxis(Subject, "axis:bold"), Is.EqualTo(.7).Within(Epsilon));
                Assert.That(world.Residents.ReadPersonalityAxis(Subject, "axis:warm"), Is.EqualTo(-.4).Within(Epsilon));

                var pure = world.Residents.GetTraits(Subject).Single(t => t.Id == "trait:brave-a");
                Assert.That(pure.PersonalityAxes, Is.EquivalentTo(new[] { "axis:bold", "axis:warm" }));
                Assert.That(pure.PersonalityEffects, Is.Empty);
                Assert.That(world.Residents.TryGainTrait(Subject, "trait:reckless-b"), Is.True);
                var combined = world.Residents.GetTraits(Subject).Single(t => t.Id == "trait:reckless-b");
                Assert.That(combined.PersonalityAxes, Is.EqualTo(new[] { "axis:bold" }));
                Assert.That(combined.PersonalityEffects, Is.EqualTo("기본 기분 +8점"));
                Assert.That(world.Residents.ReadPersonalityAxis(Subject, "axis:bold"), Is.EqualTo(1.0).Within(Epsilon), "Stacked axis bias must clamp to +1.");

                var copied = new Dictionary<string, double>(StringComparer.Ordinal);
                Assert.That(world.Residents.CopyPersonalityAxes(Subject, copied), Is.True);
                Assert.That(copied["axis:bold"], Is.EqualTo(1.0).Within(Epsilon));
                Assert.That(copied["axis:warm"], Is.EqualTo(-.4).Within(Epsilon));

                world = Reload(world);
                Assert.That(world.Residents.ReadPersonalityAxis(Subject, "axis:bold"), Is.EqualTo(1.0).Within(Epsilon));
                Assert.That(world.Residents.TryLoseTrait(Subject, "trait:brave-a"), Is.True);
                Assert.That(world.Residents.ReadPersonalityAxis(Subject, "axis:bold"), Is.EqualTo(.6).Within(Epsilon));
                Assert.That(world.Residents.ReadPersonalityAxis(Subject, "axis:warm"), Is.EqualTo(0).Within(Epsilon));
            }
            finally
            {
                Object.DestroyImmediate(traitA);
                Object.DestroyImmediate(traitB);
                Object.DestroyImmediate(bold1);
                Object.DestroyImmediate(bold2);
                Object.DestroyImmediate(moodBonus);
                Object.DestroyImmediate(cold);
                Object.DestroyImmediate(boldAxis);
                Object.DestroyImmediate(warmAxis);
            }
        }

        [Test]
        public static void TraitPresenceConditionCreatesStaticSynergyBetweenTraits()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var constructFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(folder + "Construction speed.asset");
            var baseMood = ScriptableObject.CreateInstance<ResidentMoodScaleSO>();
            var synergyBoost = ScriptableObject.CreateInstance<ResidentPerformanceScaleSO>();
            var soloPenalty = ScriptableObject.CreateInstance<ResidentMoodScaleSO>();
            var hasBase = ScriptableObject.CreateInstance<TraitPresenceConditionSO>();
            var lacksBase = ScriptableObject.CreateInstance<TraitPresenceConditionSO>();
            var traitBase = ScriptableObject.CreateInstance<ResidentTraitSO>();
            var traitPair = ScriptableObject.CreateInstance<ResidentTraitSO>();
            var unregisteredTrait = ScriptableObject.CreateInstance<ResidentTraitSO>();
            try
            {
                Edit(baseMood, so => so.FindProperty("baseMoodOffset").doubleValue = .02);
                Edit(synergyBoost, so => { so.FindProperty("formula").objectReferenceValue = constructFormula; so.FindProperty("factor").doubleValue = 1.25; });
                Edit(soloPenalty, so => so.FindProperty("baseMoodOffset").doubleValue = -.05);
                Edit(traitBase, so => { so.FindProperty("id").stringValue = "trait:synergy-base"; so.FindProperty("label").stringValue = "장인 기초"; SetObjectArray(so, "effects", baseMood); });
                Edit(unregisteredTrait, so => { so.FindProperty("id").stringValue = "trait:unregistered"; so.FindProperty("label").stringValue = "미등록"; SetObjectArray(so, "effects", baseMood); });
                Edit(hasBase, so => { so.FindProperty("requiredTrait").objectReferenceValue = traitBase; so.FindProperty("invert").boolValue = false; });
                Edit(lacksBase, so => { so.FindProperty("requiredTrait").objectReferenceValue = traitBase; so.FindProperty("invert").boolValue = true; });
                Edit(traitPair, so =>
                {
                    so.FindProperty("id").stringValue = "trait:synergy-pair";
                    so.FindProperty("label").stringValue = "장인 응용";
                    SetObjectArray(so, "effects");
                    SetConditionalGroups(so, (hasBase, new ResidentTraitEffectSO[] { synergyBoost }), (lacksBase, new ResidentTraitEffectSO[] { soloPenalty }));
                });

                var world = Pair(settings => AppendTraits(settings, traitBase, traitPair));
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double baseConstruct), Is.True);
                Assert.That(world.Residents.TryRead(Subject, out var baseline), Is.True);

                Assert.That(world.Residents.TryGainTrait(Subject, "trait:synergy-pair"), Is.True);
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double withoutSynergy), Is.True);
                Assert.That(world.Residents.TryRead(Subject, out var solo), Is.True);
                Assert.That(withoutSynergy, Is.EqualTo(baseConstruct).Within(Epsilon));
                Assert.That(solo.Mood - baseline.Mood, Is.EqualTo(-.05).Within(Epsilon));

                Assert.That(world.Residents.TryGainTrait(Subject, "trait:synergy-base"), Is.True);
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double withSynergy), Is.True);
                Assert.That(world.Residents.TryRead(Subject, out var paired), Is.True);
                Assert.That(withSynergy, Is.EqualTo(baseConstruct * 1.25).Within(Epsilon));
                Assert.That(paired.Mood - baseline.Mood, Is.EqualTo(.02).Within(Epsilon));

                Assert.That(world.Residents.TryLoseTrait(Subject, "trait:synergy-base"), Is.True);
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double afterLoss), Is.True);
                Assert.That(afterLoss, Is.EqualTo(baseConstruct).Within(Epsilon));

                // Referencing an unregistered trait in TraitPresenceConditionSO must fail compile.
                Edit(hasBase, so => so.FindProperty("requiredTrait").objectReferenceValue = unregisteredTrait);
                Assert.Throws<ArgumentException>(() => Pair(settings => AppendTraits(settings, traitBase, traitPair)));
            }
            finally
            {
                Object.DestroyImmediate(traitPair);
                Object.DestroyImmediate(traitBase);
                Object.DestroyImmediate(unregisteredTrait);
                Object.DestroyImmediate(hasBase);
                Object.DestroyImmediate(lacksBase);
                Object.DestroyImmediate(baseMood);
                Object.DestroyImmediate(synergyBoost);
                Object.DestroyImmediate(soloPenalty);
            }
        }

        [Test]
        public static void LiveContextualConditionsRespondDynamicallyToHourEnvironmentAndRoom()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            ResidentRoutineSO routineSource;
            using (var catalogSo = new SerializedObject(catalog))
                routineSource = (ResidentRoutineSO)catalogSo.FindProperty("residentRoutine").objectReferenceValue;
            var routine = Object.Instantiate(routineSource);
            var calendar = ScriptableObject.CreateInstance<WorldCalendarSO>();
            var constructFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(folder + "Construction speed.asset");
            var haulFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(folder + "Hauling speed.asset");
            var heatChannel = AssetDatabase.LoadAssetAtPath<EnvironmentChannelSO>(folder + "RoomHeat.asset");

            var nightCond = ScriptableObject.CreateInstance<TraitHourRangeConditionSO>();
            var coldCond = ScriptableObject.CreateInstance<TraitEnvironmentRangeConditionSO>();
            var indoorCond = ScriptableObject.CreateInstance<TraitRoomConditionSO>();
            var outdoorCond = ScriptableObject.CreateInstance<TraitRoomConditionSO>();

            var nightConstruct = ScriptableObject.CreateInstance<ResidentPerformanceScaleSO>();
            var nightMood = ScriptableObject.CreateInstance<ResidentMoodScaleSO>();
            var coldHaul = ScriptableObject.CreateInstance<ResidentPerformanceScaleSO>();
            var indoorConstruct = ScriptableObject.CreateInstance<ResidentPerformanceScaleSO>();
            var outdoorHaul = ScriptableObject.CreateInstance<ResidentPerformanceScaleSO>();
            var invalidRake = ScriptableObject.CreateInstance<ResidentRakeEffectSO>();

            var liveTrait = ScriptableObject.CreateInstance<ResidentTraitSO>();
            var invalidLiveTrait = ScriptableObject.CreateInstance<ResidentTraitSO>();
            try
            {
                Edit(calendar, so =>
                {
                    so.FindProperty("secondsPerDay").floatValue = 240f;
                    so.FindProperty("startHour").floatValue = 12f;
                    so.FindProperty("dailyTemperatureSwing").floatValue = 0f;
                });
                Edit(nightCond, so => { so.FindProperty("startHour").intValue = 20; so.FindProperty("endHour").intValue = 5; });
                Edit(coldCond, so => { so.FindProperty("channel").objectReferenceValue = heatChannel; so.FindProperty("minimum").floatValue = -50f; so.FindProperty("maximum").floatValue = 10f; });
                Edit(indoorCond, so => so.FindProperty("requireIndoor").boolValue = true);
                Edit(outdoorCond, so => so.FindProperty("requireIndoor").boolValue = false);

                Edit(nightConstruct, so => { so.FindProperty("formula").objectReferenceValue = constructFormula; so.FindProperty("factor").doubleValue = 1.4; });
                Edit(nightMood, so => so.FindProperty("baseMoodOffset").doubleValue = .1);
                Edit(coldHaul, so => { so.FindProperty("formula").objectReferenceValue = haulFormula; so.FindProperty("factor").doubleValue = .75; });
                Edit(indoorConstruct, so => { so.FindProperty("formula").objectReferenceValue = constructFormula; so.FindProperty("factor").doubleValue = 1.2; });
                Edit(outdoorHaul, so => { so.FindProperty("formula").objectReferenceValue = haulFormula; so.FindProperty("factor").doubleValue = 1.2; });

                Edit(liveTrait, so =>
                {
                    so.FindProperty("id").stringValue = "trait:contextual-bundle";
                    so.FindProperty("label").stringValue = "상황 반응";
                    SetObjectArray(so, "effects");
                    SetConditionalGroups(so,
                        (nightCond, new ResidentTraitEffectSO[] { nightConstruct, nightMood }),
                        (coldCond, new ResidentTraitEffectSO[] { coldHaul }),
                        (indoorCond, new ResidentTraitEffectSO[] { indoorConstruct }),
                        (outdoorCond, new ResidentTraitEffectSO[] { outdoorHaul }));
                });

                Edit(routine, settings =>
                {
                    settings.FindProperty("startingTraitGroups").arraySize = 0;
                    ResidentNeedTests.HoldNeedsAtFraction(settings);
                    settings.FindProperty("workSeconds").floatValue = 120;
                    settings.FindProperty("freeSeconds").floatValue = 0;
                    AppendTraits(settings, liveTrait);
                });
                Edit(catalog, so =>
                {
                    so.FindProperty("residentRoutine").objectReferenceValue = routine;
                    so.FindProperty("calendar").objectReferenceValue = calendar;
                });

                var world = catalog.CreateWorld(8, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
                Assert.That(world.Construction.Workforce.TryAdd(Subject, new CellCoord(1, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Subject), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd(Neighbor, new CellCoord(6, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Neighbor), Is.True);

                // Enclose left room (x = 0..3, y = 0..2) so Subject at (1,0) is indoor and Neighbor at (6,0) is outdoor.
                var enclosure = new List<BoundaryEdit>();
                for (int x = 0; x < 4; x++)
                    enclosure.Add(new BoundaryEdit(new BoundaryCoord(x, 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                for (int y = 0; y < 3; y++)
                {
                    enclosure.Add(new BoundaryEdit(new BoundaryCoord(0, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                    enclosure.Add(new BoundaryEdit(new BoundaryCoord(4, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                }
                Assert.That(world.TryChangeBoundaries(enclosure, out _, out var wallError), Is.True, wallError.ToString());
                Assert.That(world.Rooms.IsExterior(new CellCoord(1, 0)), Is.False, "Subject must be indoors.");
                Assert.That(world.Rooms.IsExterior(new CellCoord(6, 0)), Is.True, "Neighbor must be outdoors.");

                // Warm noon baseline (12:00, 20C).
                world.Tick(.1, new EnvironmentStepInputs(20, 70));
                Assert.That(world.Calendar.Hour, Is.EqualTo(12));
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double baseConstruct), Is.True);
                Assert.That(world.TryReadPerformance(Subject, haulFormula.Id, out double baseHaul), Is.True);
                Assert.That(world.Residents.TryRead(Subject, out var baselineSnap), Is.True);

                Assert.That(world.Residents.TryGainTrait(Subject, "trait:contextual-bundle"), Is.True);
                Assert.That(world.Residents.TryGainTrait(Neighbor, "trait:contextual-bundle"), Is.True);

                // Noon + 20C: indoor Subject gets 1.2x construct only; outdoor Neighbor gets 1.2x haul only.
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double noonIndoorConstruct), Is.True);
                Assert.That(world.TryReadPerformance(Subject, haulFormula.Id, out double noonIndoorHaul), Is.True);
                Assert.That(world.TryReadPerformance(Neighbor, constructFormula.Id, out double noonOutdoorConstruct), Is.True);
                Assert.That(world.TryReadPerformance(Neighbor, haulFormula.Id, out double noonOutdoorHaul), Is.True);
                Assert.That(noonIndoorConstruct, Is.EqualTo(baseConstruct * 1.2).Within(Epsilon));
                Assert.That(noonIndoorHaul, Is.EqualTo(baseHaul).Within(Epsilon));
                Assert.That(noonOutdoorConstruct, Is.EqualTo(baseConstruct).Within(Epsilon));
                Assert.That(noonOutdoorHaul, Is.EqualTo(baseHaul * 1.2).Within(Epsilon));

                // Advance 100s -> 22:00 (night active!) + warm 20C: Subject gets indoor 1.2 * night 1.4 = 1.68x construct and +0.1 mood.
                for (int i = 0; i < 10; i++) world.Tick(10, new EnvironmentStepInputs(20, 70));
                Assert.That(world.Calendar.Hour, Is.EqualTo(22));
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double nightConstructVal), Is.True);
                Assert.That(world.Residents.TryRead(Subject, out var nightSnap), Is.True);
                Assert.That(nightConstructVal, Is.EqualTo(baseConstruct * 1.2 * 1.4).Within(Epsilon));
                Assert.That(nightSnap.Mood - baselineSnap.Mood, Is.EqualTo(.1).Within(Epsilon));

                // Advance 40s -> 02:00 (wrap-around midnight still night!): Subject keeps 1.2 * 1.4 = 1.68x construct.
                for (int i = 0; i < 40; i++) world.Tick(1, new EnvironmentStepInputs(20, 70));
                Assert.That(world.Calendar.Hour, Is.EqualTo(2));
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double wrapNightConstruct), Is.True);
                Assert.That(wrapNightConstruct, Is.EqualTo(baseConstruct * 1.2 * 1.4).Within(Epsilon), "Wrap-around 20..5 hour range must stay active at 02:00.");

                // Advance 40s -> 06:00 (morning, night inactive!): Subject returns to indoor 1.2x construct only.
                for (int i = 0; i < 40; i++) world.Tick(1, new EnvironmentStepInputs(20, 70));
                Assert.That(world.Calendar.Hour, Is.EqualTo(6));
                Assert.That(world.TryReadPerformance(Subject, constructFormula.Id, out double morningConstruct), Is.True);
                Assert.That(morningConstruct, Is.EqualTo(baseConstruct * 1.2).Within(Epsilon));

                // Separate deterministic environment-range check without calendar temperature override.
                var envWorld = Pair(settings => AppendTraits(settings, liveTrait));
                envWorld.Tick(1, new EnvironmentStepInputs(20, 70));
                Assert.That(envWorld.TryReadPerformance(Subject, haulFormula.Id, out double envBaseHaul), Is.True);
                Assert.That(envWorld.Residents.TryGainTrait(Subject, "trait:contextual-bundle"), Is.True);
                Assert.That(envWorld.TryReadPerformance(Subject, haulFormula.Id, out double warmOutdoorHaul), Is.True);
                Assert.That(warmOutdoorHaul, Is.EqualTo(envBaseHaul * 1.2).Within(Epsilon), "At 20C outdoors, only outdoor bonus applies.");
                for (int i = 0; i < 10; i++) envWorld.Tick(1, new EnvironmentStepInputs(5, 70));
                Assert.That(envWorld.TryReadPerformance(Subject, haulFormula.Id, out double coldOutdoorHaul), Is.True);
                Assert.That(coldOutdoorHaul, Is.EqualTo(envBaseHaul * 1.2 * .75).Within(Epsilon), "At 5C outdoors, cold environment condition must activate.");

                // Static-only effect inside a live condition group must fail compile validation.
                Edit(invalidLiveTrait, so =>
                {
                    so.FindProperty("id").stringValue = "trait:invalid-live";
                    so.FindProperty("label").stringValue = "잘못된 동적 효과";
                    SetObjectArray(so, "effects");
                    SetConditionalGroups(so, (nightCond, new ResidentTraitEffectSO[] { invalidRake }));
                });
                Edit(routine, settings => AppendTraits(settings, invalidLiveTrait));
                Assert.Throws<ArgumentException>(() => catalog.CreateWorld(8, 3, new CellData(TerrainKind.Ground, CellArea.Interior)));
            }
            finally
            {
                Object.DestroyImmediate(invalidLiveTrait);
                Object.DestroyImmediate(liveTrait);
                Object.DestroyImmediate(invalidRake);
                Object.DestroyImmediate(outdoorHaul);
                Object.DestroyImmediate(indoorConstruct);
                Object.DestroyImmediate(coldHaul);
                Object.DestroyImmediate(nightMood);
                Object.DestroyImmediate(nightConstruct);
                Object.DestroyImmediate(outdoorCond);
                Object.DestroyImmediate(indoorCond);
                Object.DestroyImmediate(coldCond);
                Object.DestroyImmediate(nightCond);
                Object.DestroyImmediate(calendar);
                Object.DestroyImmediate(routine);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public static void TraitPowerValueAndExperienceRequirementCompileFromModularParts()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var constructFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(folder + "Construction speed.asset");
            var haulFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(folder + "Hauling speed.asset");
            var rareEffect = ScriptableObject.CreateInstance<ResidentPerformanceScaleSO>();
            var drawbackEffect = ScriptableObject.CreateInstance<ResidentMoodScaleSO>();
            var conditionalEffect = ScriptableObject.CreateInstance<ResidentPerformanceScaleSO>();
            var nightCond = ScriptableObject.CreateInstance<TraitHourRangeConditionSO>();
            var trait = ScriptableObject.CreateInstance<ResidentTraitSO>();
            ResidentJournalCatalogSO journalClone = null;
            ResidentJournalEventSO traitChangedEventClone = null;
            try
            {
                Edit(rareEffect, so =>
                {
                    so.FindProperty("formula").objectReferenceValue = constructFormula;
                    so.FindProperty("factor").doubleValue = 1.35;
                    so.FindProperty("powerValue").floatValue = 1.15f;
                });
                Edit(drawbackEffect, so =>
                {
                    so.FindProperty("baseMoodOffset").doubleValue = -.06;
                    so.FindProperty("powerValue").floatValue = -.30f;
                });
                Edit(conditionalEffect, so =>
                {
                    so.FindProperty("formula").objectReferenceValue = haulFormula;
                    so.FindProperty("factor").doubleValue = 1.2;
                    so.FindProperty("powerValue").floatValue = .50f;
                });
                Edit(nightCond, so =>
                {
                    so.FindProperty("startHour").intValue = 20;
                    so.FindProperty("endHour").intValue = 5;
                    so.FindProperty("powerScale").floatValue = .60f;
                });
                Edit(trait, so =>
                {
                    so.FindProperty("id").stringValue = "trait:veteran-budget-check";
                    so.FindProperty("label").stringValue = "베테랑 예산 검증";
                    SetObjectArray(so, "effects", rareEffect, drawbackEffect);
                    SetConditionalGroups(so, (nightCond, new ResidentTraitEffectSO[] { conditionalEffect }));
                });

                var world = Pair(settings =>
                {
                    AppendTraits(settings, trait);
                    var journalSource = (ResidentJournalCatalogSO)settings.FindProperty("journal").objectReferenceValue;
                    journalClone = Object.Instantiate(journalSource);
                    using (var jSo = new SerializedObject(journalClone))
                    {
                        var evtSrc = (ResidentJournalEventSO)jSo.FindProperty("traitChanged").objectReferenceValue;
                        traitChangedEventClone = Object.Instantiate(evtSrc);
                        Edit(traitChangedEventClone, eSo => eSo.FindProperty("experienceIntensity").floatValue = .50f);
                        jSo.FindProperty("traitChanged").objectReferenceValue = traitChangedEventClone;
                        jSo.ApplyModifiedPropertiesWithoutUndo();
                    }
                    settings.FindProperty("journal").objectReferenceValue = journalClone;
                });

                // 1) Trait power value: 1.15 - 0.30 + (0.60 * 0.50) = 1.15
                var compiled = world.Residents.TraitCatalog.Single(t => t.Id == "trait:veteran-budget-check");
                Assert.That(compiled.PowerValue, Is.EqualTo(1.15).Within(1e-5));

                // 2) Journal-derived experience intensity (0 -> 1 - exp(-0.50) after 1 event, persists across reload)
                Assert.That(world.Residents.ReadExperienceIntensity(Subject), Is.EqualTo(0).Within(Epsilon));
                Assert.That(world.Residents.TryGainTrait(Subject, "trait:veteran-budget-check"), Is.True);
                double afterOne = world.Residents.ReadExperienceIntensity(Subject);
                Assert.That(afterOne, Is.EqualTo(1.0 - Math.Exp(-.50)).Within(1e-5));
                Assert.That(world.Residents.ReadExperienceIntensity(Neighbor), Is.EqualTo(0).Within(Epsilon));

                world = Reload(world);
                Assert.That(world.Residents.ReadExperienceIntensity(Subject), Is.EqualTo(afterOne).Within(1e-5));

                // Second event increases intensity with smooth saturation (still < 1.0)
                Assert.That(world.Residents.TryLoseTrait(Subject, "trait:veteran-budget-check"), Is.True);
                double afterTwo = world.Residents.ReadExperienceIntensity(Subject);
                Assert.That(afterTwo, Is.GreaterThan(afterOne).And.LessThan(1.0));

                // 3) Invalid negative powerScale or negative experienceIntensity must fail compile.
                Edit(nightCond, so => so.FindProperty("powerScale").floatValue = -.1f);
                Assert.Throws<ArgumentException>(() => Pair(settings => AppendTraits(settings, trait)));

                Edit(nightCond, so => so.FindProperty("powerScale").floatValue = .6f);
                Edit(traitChangedEventClone, eSo => eSo.FindProperty("experienceIntensity").floatValue = -.2f);
                Assert.Throws<ArgumentException>(() => Pair(settings =>
                {
                    AppendTraits(settings, trait);
                    settings.FindProperty("journal").objectReferenceValue = journalClone;
                }));
            }
            finally
            {
                if (traitChangedEventClone) Object.DestroyImmediate(traitChangedEventClone);
                if (journalClone) Object.DestroyImmediate(journalClone);
                Object.DestroyImmediate(trait);
                Object.DestroyImmediate(nightCond);
                Object.DestroyImmediate(conditionalEffect);
                Object.DestroyImmediate(drawbackEffect);
                Object.DestroyImmediate(rareEffect);
            }
        }

        private static void Edit(Object asset, Action<SerializedObject> configure)
        {
            using var serialized = new SerializedObject(asset);
            configure(serialized);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetObjectArray(SerializedObject so, string property, params Object[] items)
        {
            var list = so.FindProperty(property);
            list.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++)
                list.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        private static void AppendTraits(SerializedObject routineSettings, params ResidentTraitSO[] added)
        {
            var list = routineSettings.FindProperty("traits");
            int start = list.arraySize;
            list.arraySize = start + added.Length;
            for (int i = 0; i < added.Length; i++)
                list.GetArrayElementAtIndex(start + i).objectReferenceValue = added[i];
        }

        private static void SetConditionalGroups(SerializedObject traitSo, params (ResidentTraitConditionSO condition, ResidentTraitEffectSO[] effects)[] groups)
        {
            var list = traitSo.FindProperty("conditionalEffects");
            list.arraySize = groups.Length;
            for (int i = 0; i < groups.Length; i++)
            {
                var entry = list.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("condition").objectReferenceValue = groups[i].condition;
                var effects = entry.FindPropertyRelative("effects");
                effects.arraySize = groups[i].effects.Length;
                for (int j = 0; j < groups[i].effects.Length; j++)
                    effects.GetArrayElementAtIndex(j).objectReferenceValue = groups[i].effects[j];
            }
        }

        private static void AssertRates(GridWorld world, double hunger, double sleep)
        {
            var needs = new[] { Hunger, Sleep, Thirst };
            var subjectStart = needs.Select(id => Need(world, Subject, id)).ToArray();
            var neighborStart = needs.Select(id => Need(world, Neighbor, id)).ToArray();
            world.Tick(2, Ambient);
            var expected = new[] { hunger, sleep, 1 };
            for (int i = 0; i < needs.Length; i++)
            {
                double baseline = Need(world, Neighbor, needs[i]) - neighborStart[i];
                Assert.That(baseline, Is.LessThan(0), needs[i]);
                Assert.That(Need(world, Subject, needs[i]) - subjectStart[i], Is.EqualTo(expected[i] * baseline).Within(Epsilon), needs[i]);
            }
        }

        private static GridWorld Pair(Action<SerializedObject> configure = null)
        {
            var world = ResidentNeedTests.World(settings =>
            {
                settings.FindProperty("startingTraitGroups").arraySize = 0;
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                settings.FindProperty("workSeconds").floatValue = 120;
                settings.FindProperty("freeSeconds").floatValue = 0;
                configure?.Invoke(settings);
            });
            Assert.That(world.Construction.Workforce.TryAdd(Neighbor, new CellCoord(4, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Neighbor), Is.True);
            return world;
        }

        private static int Changes(GridWorld world) => world.Residents.GetRecentActivity(Subject)
            .Where(entry => entry.KindId == "journal:trait-change").Sum(entry => entry.Count);

        private static double Need(GridWorld world, string actor, string id) => ResidentNeedTests.Read(world, actor, id);

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        private static void Until(GridWorld world, Func<bool> done, string expectation)
        {
            for (int i = 0; i < 400 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, expectation);
        }
    }
}
