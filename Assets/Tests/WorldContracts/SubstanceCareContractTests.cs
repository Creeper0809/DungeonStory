using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Inventory;
using DungeonStory.World.Medicine;
using DungeonStory.World.Residents;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class SubstanceCareContractTests
    {
        public static void Verify()
        {
            AuthoredDetoxificationAndDependenceCareUseOnlyTheirSelectedBurdenAndMaterial();
            InterruptedCareLeavesItsMaterialAndSubstanceUnchanged();
            InvalidAndEmptyCareRequestsAreRejectedWithoutMutation();
        }

        [Test]
        public static void AuthoredDetoxificationAndDependenceCareUseOnlyTheirSelectedBurdenAndMaterial()
        {
            using var f = new Fixture();
            var before = Read(f.People, "target"); var foreign = Read(f.People, "other");
            var detox = f.Procedure(.3, 0);
            Assert.That(detox.IsApplicable(f.People, "patient", "root"), Is.True);
            Complete(f, detox);
            var after = Read(f.People, "target");
            Assert.That(after.Amount, Is.EqualTo(before.Amount - .3).Within(1e-10));
            Assert.That(after.Dependence, Is.EqualTo(before.Dependence));
            Assert.That(after.Tolerance, Is.EqualTo(before.Tolerance));
            AssertSame(foreign, Read(f.People, "other"));
            Assert.That(f.Stock.Count("care-item"), Is.EqualTo(3));
            var care = f.Procedure(0, .25); before = after;
            Complete(f, care); after = Read(f.People, "target");
            Assert.That(after.Amount, Is.EqualTo(before.Amount));
            Assert.That(after.Dependence, Is.EqualTo(Math.Max(0, before.Dependence - .25)).Within(1e-10));
            Assert.That(after.Withdrawal, Is.LessThan(before.Withdrawal));
            Assert.That(after.Tolerance, Is.EqualTo(before.Tolerance));
            AssertSame(foreign, Read(f.People, "other"));
            Assert.That(f.Stock.Count("care-item"), Is.EqualTo(2));
            var restored = new ActorPopulation(); f.People.CopyDefinitionsTo(restored);
            Assert.That(restored.TryRestore("patient", default, f.Patient.CaptureBody(), true, out _), Is.True);
            AssertSame(after, Read(restored, "target"));
            AssertSame(foreign, Read(restored, "other"));
        }

        [Test]
        public static void InterruptedCareLeavesItsMaterialAndSubstanceUnchanged()
        {
            using var f = new Fixture(); var before = Read(f.People, "target");
            var rule = f.Procedure(.3, 0);
            Assert.That(rule.TryPrepare(f.People, "doctor", "patient", "root", 0, f.Doctor.InjuryRevision,
                f.Patient.InjuryRevision, out var treatment), Is.True);
            Assert.That(f.Stock.TryReserve("doctor", "care-item", 1, out var claim), Is.True);
            uint random = 1;
            Assert.That(treatment.Advance(.5, (_, _) => 1, ref random, claim), Is.EqualTo(TreatmentResult.InProgress));
            Assert.That(claim.Release(), Is.True, "The workflow cancels its unused material claim.");
            Assert.That(treatment.Advance(.5, (_, _) => 1, ref random, claim), Is.EqualTo(TreatmentResult.Interrupted));
            AssertSame(before, Read(f.People, "target"));
            Assert.That(f.Stock.Count("care-item"), Is.EqualTo(4));
        }

        [Test]
        public static void InvalidAndEmptyCareRequestsAreRejectedWithoutMutation()
        {
            using var f = new Fixture(); var before = Read(f.People, "target");
            foreach (var amount in new[] { -1d, double.NaN, double.PositiveInfinity })
            {
                Assert.That(f.People.TryTreatSubstance("patient", "target", amount, 0), Is.False);
                Assert.That(f.People.TryTreatSubstance("patient", "target", 0, amount), Is.False);
                Assert.Throws<ArgumentException>(() => f.Procedure(amount, 0));
            }
            Assert.That(f.People.TryTreatSubstance("patient", "target", 0, 0), Is.False);
            Assert.That(f.People.TryTreatSubstance("patient", "missing", 1, 0), Is.False);
            AssertSame(before, Read(f.People, "target"));
            Assert.That(f.People.TryTreatSubstance("patient", "target", 100, 100), Is.True);
            var cleared = Read(f.People, "target");
            Assert.That(cleared.Amount, Is.Zero); Assert.That(cleared.Dependence, Is.Zero);
            Assert.That(cleared.Tolerance, Is.EqualTo(before.Tolerance));
            Assert.That(f.People.CanTreatSubstance("patient", "target", 1, 1), Is.False);
            Assert.That(f.People.TryTreatSubstance("patient", "target", 1, 1), Is.False);
        }

        private static void Complete(Fixture f, MedicalProcedure rule)
        {
            Assert.That(rule.TryPrepare(f.People, "doctor", "patient", "root", 0, f.Doctor.InjuryRevision,
                f.Patient.InjuryRevision, out var treatment), Is.True);
            Assert.That(f.Stock.TryReserve("doctor", "care-item", 1, out var claim), Is.True);
            uint random = 1;
            Assert.That(treatment.Advance(1, (_, _) => 1, ref random, claim), Is.EqualTo(TreatmentResult.Completed));
            Assert.That(claim.State, Is.EqualTo(StockReservationState.Closed));
        }
        private static BodySubstanceSnapshot Read(ActorPopulation people, string substance)
        { var rows = new List<BodySubstanceSnapshot>(); people.Bodies.CollectSubstances("patient", rows); return rows.Single(row => row.Id == substance); }
        private static void AssertSame(BodySubstanceSnapshot expected, BodySubstanceSnapshot actual)
        {
            Assert.That(actual.Amount, Is.EqualTo(expected.Amount)); Assert.That(actual.Tolerance, Is.EqualTo(expected.Tolerance));
            Assert.That(actual.Dependence, Is.EqualTo(expected.Dependence)); Assert.That(actual.Withdrawal, Is.EqualTo(expected.Withdrawal));
        }
        private sealed class Fixture : IDisposable
        {
            internal readonly ActorPopulation People = new();
            internal readonly WorldActor Patient, Doctor;
            internal readonly StockInventory Stock = new(8);
            private readonly List<Object> assets = new();
            internal Fixture()
            {
                BodySubstanceRule Substance(string id) => new(id, id, 1, 1, 20, 1, 0, 1, 0, null,
                    new[] { new BodyCapacityEffect("walk", .8) }, null);
                var profile = new BodyHealthProfile(new[] { Substance("target"), Substance("other") },
                    new[] { new BodyMedicationRule("target-dose", "Target dose", "target-item", false, new[] { new BodySubstanceDose("target", 1) }),
                        new BodyMedicationRule("other-dose", "Other dose", "other-item", false, new[] { new BodySubstanceDose("other", 1) }) });
                var plan = new BodyPlan("care-body", new[] { "root" }, new[] { "Body" }, new[] { -1 }, new[] { 10d },
                    new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } }, healthProfile: profile);
                People.ConfigureBodies(new[] { plan }, "care-body", "walk");
                Assert.That(People.TrySpawn("patient", default, null, out Patient), Is.True);
                Assert.That(People.TrySpawn("doctor", default, null, out Doctor), Is.True);
                Assert.That(People.TryAdministerMedication("patient", "target-dose"), Is.True);
                Assert.That(People.TryAdministerMedication("patient", "other-dose"), Is.True);
                People.AdvancePhysiology(1);
                Assert.That(Stock.TryAdd("care-item", 4), Is.True);
            }
            internal MedicalProcedure Procedure(double amount, double dependence)
            {
                T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); assets.Add(value); return value; }
                var substance = New<BodySubstanceSO>(); Edit(substance, s => s.FindProperty("id").stringValue = "target");
                var material = New<WorldItemSO>(); Edit(material, s => s.FindProperty("id").stringValue = "care-item");
                var effect = New<SubstanceCareEffectSO>();
                Edit(effect, s => { s.FindProperty("substance").objectReferenceValue = substance; s.FindProperty("medicalSupply").objectReferenceValue = material;
                    s.FindProperty("amountReduction").doubleValue = amount; s.FindProperty("dependenceReduction").doubleValue = dependence; });
                var surgery = New<SurgerySO>(); Edit(surgery, s => { s.FindProperty("id").stringValue = "care-operation";
                    s.FindProperty("displayName").stringValue = "Substance care"; s.FindProperty("workSeconds").doubleValue = 1;
                    s.FindProperty("baseSuccess").doubleValue = 1; s.FindProperty("effect").objectReferenceValue = effect; });
                return surgery.Compile(item => item.Id, _ => null, _ => false);
            }
            public void Dispose() { foreach (var asset in assets) Object.DestroyImmediate(asset); }
            private static void Edit(Object target, Action<SerializedObject> edit)
            { using var serialized = new SerializedObject(target); edit(serialized); serialized.ApplyModifiedPropertiesWithoutUndo(); }
        }
    }
}
