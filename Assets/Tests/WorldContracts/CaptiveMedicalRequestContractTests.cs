using System;
using System.Collections.Generic;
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
    public static class CaptiveMedicalRequestContractTests
    {
        private const string Doctor = "captive-request-doctor", Store = "captive-medical-stock", Prison = "captive-medical-prison";
        private const string Dressing = "item:wound-dressing", Procedure = "contract:captive-staged-care", Slot = "hand:left";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify() => CaptiveReceivesStagedCareAtItsCustodyLocationAcrossCancellationAndJsonRestore();

        [Test]
        public static void CaptiveReceivesStagedCareAtItsCustodyLocationAcrossCancellationAndJsonRestore()
        {
            var world = World();
            string patient = world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.TryCaptureInvader(patient, Prison, out var reason), Is.True, reason);
            Assert.That(world.Captivity.TryRead(patient, out var captive) && !captive.InTransit, Is.True);
            Assert.That(world.TryReadActorCell(patient, out var heldCell), Is.True);
            Assert.That(world.Bodies.TryInjure(patient, Slot, 4), Is.True);
            Assert.That(world.Medicine.TryRequest(Procedure, patient, Slot, out reason), Is.True, reason);
            Assert.That(world.Medicine.TryRequest(Procedure, patient, Slot, out _), Is.False);
            Until(world, () => world.Construction.Workforce.TryReadWorker(Doctor, out var worker) && worker.Bag.Count(Dressing) == 1,
                "A real medical worker collects the captive's preparation material.");
            world = Reload(world);
            Assert.That(world.Medicine.HasRequest(patient), Is.True);
            Assert.That(world.Medicine.TryCancel(patient), Is.True);
            Assert.That(world.Medicine.HasRequest(patient), Is.False);
            Assert.That(TotalDressings(world), Is.EqualTo(2), "Cancelled preparation cannot consume stock.");
            Assert.That(world.Bodies.TryReadPart(patient, Slot, out var before) && !before.Closed, Is.True);
            Assert.That(world.Medicine.TryRequest(Procedure, patient, Slot, out reason), Is.True, reason);
            Until(world, () => world.Medicine.TryRead(patient, out var order) && order.Progress > .5,
                "The completed preparation hands off to the second stage at the prison.");
            var checkpoint = world.CaptureCheckpoint(true);
            Assert.That(checkpoint.medical.orders.Single(o => o.patient == patient).stage, Is.EqualTo(1));
            Assert.That(checkpoint.medical.rescues.Single(r => r.patient == patient).bed, Is.Null.Or.Empty);
            Assert.That(TotalDressings(world), Is.EqualTo(1));
            world = Reload(world);
            Until(world, () => !world.Medicine.HasRequest(patient), "The saved second stage completes.");
            Assert.That(world.Bodies.TryReadPart(patient, Slot, out var healed) && healed.Closed, Is.True);
            Assert.That(world.TryReadActorCell(patient, out var finalCell), Is.True);
            Assert.That(finalCell, Is.EqualTo(heldCell), "Medical care cannot move a captive out of custody.");
            Assert.That(world.Captivity.TryRead(patient, out captive) && !captive.InTransit, Is.True);
            Assert.That(world.Construction.Workforce.TryReadWorker(patient, out _), Is.False, "A captive must never become a fake resident worker.");
            Assert.That(TotalDressings(world), Is.EqualTo(1));
            Assert.That(world.Medicine.TryCancel(patient), Is.False);
        }

        private static GridWorld World()
        {
            var assets = new List<Object>();
            T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); assets.Add(value); return value; }
            try
            {
                var preparation = New<SurgicalPreparationEffectSO>();
                var repair = New<WoundRepairEffectSO>();
                var operation = New<SurgerySO>();
                Edit(operation, s =>
                {
                    s.FindProperty("id").stringValue = Procedure; s.FindProperty("displayName").stringValue = "Captive staged treatment";
                    var stages = s.FindProperty("stages"); stages.arraySize = 2;
                    for (int i = 0; i < 2; i++)
                    {
                        var stage = stages.GetArrayElementAtIndex(i); stage.FindPropertyRelative("label").stringValue = i == 0 ? "Preparation" : "Repair";
                        stage.FindPropertyRelative("effect").objectReferenceValue = i == 0 ? preparation : repair;
                        stage.FindPropertyRelative("workSeconds").doubleValue = 3;
                        stage.FindPropertyRelative("requiredItemCount").intValue = 1; stage.FindPropertyRelative("baseSuccess").doubleValue = 1;
                    }
                });
                var world = ResidentNeedTests.World(s => ResidentNeedTests.HoldNeedsAtFraction(s), catalog =>
                {
                    var items = catalog.FindProperty("items"); WorldItemSO dressing = null;
                    for (int i = 0; i < items.arraySize; i++) { var item = (WorldItemSO)items.GetArrayElementAtIndex(i).objectReferenceValue; if (item.Id == Dressing) dressing = item; }
                    Assert.That(dressing, Is.Not.Null);
                    Edit(preparation, s => s.FindProperty("dressing").objectReferenceValue = dressing);
                    var surgeries = catalog.FindProperty("surgeries"); int count = surgeries.arraySize; surgeries.arraySize = count + 1; surgeries.GetArrayElementAtIndex(count).objectReferenceValue = operation;
                }, height: 3);
                Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd(Doctor, new CellCoord(9, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Doctor), Is.True);
                PlacePrisonAndSendRaider(world, Prison);
                Assert.That(world.Facilities.TryDepositItem(Store, Dressing, 2), Is.True);
                return world;
            }
            finally { foreach (var asset in assets) Object.DestroyImmediate(asset); }
        }
        internal static void PlacePrisonAndSendRaider(GridWorld world, string prison)
        {
            // A raid resolves its entry on the map edge. The captive must already be inside the workshop.
            var intake = new CellCoord(0, 0);
            Assert.That(world.Facilities.TryPlaceForSetup(Store, "warehouse", new CellCoord(18, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(Store, "wood", 2), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup(prison, "prison-workshop", intake, 0, out reason), Is.True, reason);
            Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", Store, out var notice), Is.True);
            Assert.That(world.Defense.TrySendRaider(notice, "invader:scout", intake), Is.True);
            Assert.That(world.TryReadActorCell(world.Defense.ReadInvader(0).CharacterId, out var entered), Is.True);
            Assert.That(entered, Is.EqualTo(intake));
        }

        private static int TotalDressings(GridWorld world) => world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(Dressing)) + world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Dressing)) + world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Dressing));
        private static GridWorld Reload(GridWorld world) { var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(true))); Assert.That(GridWorld.TryRecreate(data, world, null, out var restored, out var reason), Is.True, reason); return restored; }
        private static void Until(GridWorld world, Func<bool> reached, string message) { for (int i = 0; i < 3000 && !reached(); i++) world.Tick(.1, Air); Assert.That(reached(), Is.True, message); }
        private static void Edit(Object target, Action<SerializedObject> edit) { using var data = new SerializedObject(target); edit(data); data.ApplyModifiedPropertiesWithoutUndo(); }
    }
}
