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
    public static class WorldTransmissionContractTests
    {
        private const string Source = "contact-source", Susceptible = "contact-susceptible", Protected = "contact-protected";
        private const string Pathogen = "test:world-contact", Vaccine = "test:world-vaccine";
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static readonly BoundaryCoord Divider = new(3, 0, BoundaryAxis.Vertical);

        public static void Verify()
        {
            WorldTickTransmitsToAnUnvaccinatedNeighbourAndPreservesFormedProtection();
            WallBlocksActualSightWithinOneConnectedRoom();
            CapturingHalfAContactWindowCommitsOnceAndJsonRecreationContinues();
        }

        [Test]
        public static void WorldTickTransmitsToAnUnvaccinatedNeighbourAndPreservesFormedProtection()
        {
            var world = World();
            Tick(world, 4);
            Assert.That(HasIllness(world, Susceptible), Is.True, "World.Tick must deliver contact exposure to the neighbour.");
            Assert.That(HasIllness(world, Protected), Is.False, "Formed protection must be used by the same body exposure command.");
            Assert.That(Immunity(world, Protected).Protection, Is.EqualTo(1).Within(1e-9));
            Assert.That(HasIllness(world, Source), Is.True);
        }

        [Test]
        public static void WallBlocksActualSightWithinOneConnectedRoom()
        {
            var world = World();
            Assert.That(world.TryChangeBoundary(Divider, new CellBoundary(BoundaryKind.Wall), out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Rooms.AreInSameRoom(new CellCoord(2, 0), new CellCoord(3, 0)), Is.True,
                "The wall leaves an open route around it; room membership cannot substitute for line of sight.");
            Tick(world, 4);
            Assert.That(HasIllness(world, Susceptible), Is.False);
            Assert.That(Immunity(world, Susceptible).Exposure, Is.Zero);
            Assert.That(world.TryChangeBoundary(Divider, new CellBoundary(BoundaryKind.Open), out _, out failure), Is.True, failure.ToString());
            Tick(world, 4);
            Assert.That(HasIllness(world, Susceptible), Is.True, "Removing the sight barrier enables actual exposure.");
        }

        [Test]
        public static void CapturingHalfAContactWindowCommitsOnceAndJsonRecreationContinues()
        {
            var world = World();
            Tick(world, .5);
            Assert.That(HasIllness(world, Susceptible), Is.False);
            world.CaptureCheckpoint(true);
            Assert.That(Immunity(world, Susceptible).Exposure, Is.EqualTo(.2).Within(1e-8));
            var second = world.CaptureCheckpoint(true);
            Assert.That(Immunity(world, Susceptible).Exposure, Is.EqualTo(.2).Within(1e-8), "Repeated capture cannot replay a flushed contact window.");
            var json = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(second));
            Assert.That(GridWorld.TryRecreate(json, world, null, out var restored, out var reason), Is.True, reason);
            Assert.That(Immunity(restored, Susceptible).Exposure, Is.EqualTo(.2).Within(1e-8));
            Tick(world, .5); Tick(restored, .5);
            world.CaptureCheckpoint(true); restored.CaptureCheckpoint(true);
            Assert.That(Immunity(restored, Susceptible).Exposure, Is.EqualTo(.4).Within(1e-8));
            Assert.That(Immunity(restored, Susceptible).Exposure, Is.EqualTo(Immunity(world, Susceptible).Exposure).Within(1e-8));
            Tick(world, 3); Tick(restored, 3);
            Assert.That(HasIllness(restored, Susceptible), Is.True);
            Assert.That(HasIllness(world, Susceptible), Is.True);
            Assert.That(HasIllness(restored, Protected), Is.False);
        }

        private static GridWorld World()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var assets = new List<Object>();
            T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); assets.Add(value); return value; }
            try
            {
                var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset")); assets.Add(catalog);
                var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset")); assets.Add(routine);
                Edit(routine, s => ResidentNeedTests.HoldNeedsAtFraction(s));
                var trigger = New<ContactIllnessTriggerSO>();
                Edit(trigger, s => { s.FindProperty("incubationSeconds").doubleValue = 0; s.FindProperty("recoveryWork").doubleValue = 10000; });
                var illness = New<WoundIllnessSO>();
                var pathogen = New<BodyPathogenSO>();
                Edit(pathogen, s => { s.FindProperty("illness").objectReferenceValue = illness; s.FindProperty("infectiousDose").doubleValue = 1;
                    s.FindProperty("doseClearancePerSecond").doubleValue = 0; s.FindProperty("emissionPerSecond").doubleValue = .4;
                    s.FindProperty("radiusCells").doubleValue = 1; s.FindProperty("memoryDecayPerSecond").doubleValue = 0; });
                var vaccine = New<BodyVaccineSO>();
                Edit(vaccine, s => { s.FindProperty("id").stringValue = Vaccine; s.FindProperty("label").stringValue = "Contact vaccine";
                    s.FindProperty("pathogen").objectReferenceValue = pathogen; s.FindProperty("formationSeconds").doubleValue = 1; s.FindProperty("protection").doubleValue = 1; });
                Edit(catalog, s =>
                {
                    s.FindProperty("residentRoutine").objectReferenceValue = routine;
                    var capacity = s.FindProperty("walkingCapacity").objectReferenceValue;
                    Edit(illness, i => { i.FindProperty("id").stringValue = Pathogen; i.FindProperty("label").stringValue = "Contact illness";
                        i.FindProperty("affectedCapacity").objectReferenceValue = capacity; i.FindProperty("trigger").objectReferenceValue = trigger;
                        i.FindProperty("capacityFactor").floatValue = .99f; });
                    var plans = s.FindProperty("bodyPlans"); var defaultPlan = s.FindProperty("defaultBody").objectReferenceValue;
                    for (int n = 0; n < plans.arraySize; n++)
                    {
                        var original = (BodyPlanSO)plans.GetArrayElementAtIndex(n).objectReferenceValue;
                        var clone = Object.Instantiate(original); assets.Add(clone);
                        Edit(clone, body =>
                        {
                            var originalProfile = body.FindProperty("healthProfile").objectReferenceValue as BodyHealthProfileSO;
                            var profile = originalProfile ? Object.Instantiate(originalProfile) : New<BodyHealthProfileSO>();
                            if (originalProfile) assets.Add(profile);
                            Edit(profile, health => { Append(health, "pathogens", pathogen); Append(health, "vaccines", vaccine); });
                            body.FindProperty("healthProfile").objectReferenceValue = profile;
                            var illnesses = body.FindProperty("woundIllnesses"); int count = illnesses.arraySize; illnesses.arraySize++;
                            illnesses.GetArrayElementAtIndex(count).objectReferenceValue = illness; });
                        plans.GetArrayElementAtIndex(n).objectReferenceValue = clone;
                        if (original == defaultPlan) s.FindProperty("defaultBody").objectReferenceValue = clone;
                    }
                });
                var world = catalog.CreateWorld(8, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
                foreach (var pair in new[] { (Protected, 1), (Source, 2), (Susceptible, 3) })
                {
                    Assert.That(world.Construction.Workforce.TryAdd(pair.Item1, new CellCoord(pair.Item2, 0), 4), Is.True);
                    Assert.That(world.Residents.TryEnroll(pair.Item1), Is.True);
                    Assert.That(world.Construction.Workforce.SetPaused(pair.Item1, true), Is.True);
                }
                // Valid imported initial state: a vaccination is forming; no source is infectious during formation.
                var initial = world.CaptureCheckpoint(true);
                initial.construction.workers.Single(w => w.id == Protected).body.immunity = new[] { new SavedBodyImmunity { pathogen = Pathogen, vaccine = Vaccine } };
                world = Recreate(world, initial); Tick(world, 2);
                Assert.That(Immunity(world, Protected).Protection, Is.EqualTo(1).Within(1e-9));
                // Import one already-active case through the public saved-body schema, then let World.Tick own all exposure.
                var infectious = world.CaptureCheckpoint(true);
                infectious.construction.workers.Single(w => w.id == Source).body.illnesses = new[] { new SavedIllness { id = Pathogen, active = true } };
                return Recreate(world, infectious);
            }
            finally { foreach (var asset in assets) Object.DestroyImmediate(asset); }
        }

        private static GridWorld Recreate(GridWorld source, GridWorldSaveData state) { var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(state)); Assert.That(GridWorld.TryRecreate(data, source, null, out var restored, out var reason), Is.True, reason); return restored; }
        private static void Tick(GridWorld world, double seconds) { int count = (int)Math.Round(seconds * 10); for (int i = 0; i < count; i++) world.Tick(.1, Air); }
        private static bool HasIllness(GridWorld world, string actor) { for (int i = 0; i < world.Bodies.GetIllnessCount(actor); i++) if (world.Bodies.TryReadIllness(actor, i, out var illness) && illness.Id == Pathogen) return true; return false; }
        private static BodyImmunitySnapshot Immunity(GridWorld world, string actor) { var rows = new List<BodyImmunitySnapshot>(); world.Bodies.CollectImmunity(actor, rows); return rows.SingleOrDefault(row => row.Pathogen == Pathogen); }
        private static void Edit(Object target, Action<SerializedObject> edit) { using var data = new SerializedObject(target); edit(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private static void Append(SerializedObject data, string field, Object asset) { var list = data.FindProperty(field); int count = list.arraySize; list.arraySize = count + 1; list.GetArrayElementAtIndex(count).objectReferenceValue = asset; }
    }
}
