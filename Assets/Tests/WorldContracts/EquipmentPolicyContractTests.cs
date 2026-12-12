using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed partial class EquipmentPolicyContractTests
    {
        private const string A = "worker-a", B = "worker-b", Stock = "stock";
        private static EquipmentDefinition Clothing(string item) => new(item, item, item, new EquipmentLayer("outer", 1),
            new[] { new EquipmentMountRequirement("torso") }, new[] { "torso" }, Array.Empty<EquipmentFeature>(), 1);
        private static EquipmentDefinition Held(string item, int hands) => new(item, item, item, new EquipmentLayer("held-" + item, 2),
            new[] { new EquipmentMountRequirement("hand", hands) }, Array.Empty<string>(), Array.Empty<EquipmentFeature>(), 1, true);
        private static readonly EquipmentDefinition[] Definitions = { Clothing("shirt"), Clothing("coat"), Held("sword", 1), Held("shield", 1), Held("greatsword", 2) };
        private static EquipmentPolicyDefinition Policy(string id, string item) => new(id, id, .5, new EquipmentPolicyRule("Required equipment", item));
        private sealed class Body : IBodyAttachments
        {
            public long AttachmentRevision(string actor) => 0;
            public string ReadBodyPlan(string actor) => "body";
            public bool HasAttachment(string actor, string slot, string kind) => kind == "torso" && slot == "chest" || kind == "hand" && (slot == "left" || slot == "right");
            public bool CanUseAttachment(string actor, string slot, double minimumFunction) => slot == "chest" || slot == "left" || slot == "right";
            public void CollectCompatibleAttachments(string actor, string kind, double minimumFunction, List<BodyAttachmentPoint> output)
            { output.Clear(); foreach (var slot in new[] { "left", "right", "chest" }) if (HasAttachment(actor, slot, kind)) output.Add(new BodyAttachmentPoint(slot, 1)); }
        }
        private sealed class Routes : IEquipmentSupplyRoutes
        {
            private readonly ItemInstances items;
            internal Routes(ItemInstances items) => this.items = items;
            public (long World, long Position) Revision(string actor) => (0, 0);
            public bool TryPickupCost(string actor, string container, out long cost)
            { cost = 1; return container == Stock || container == Bag(actor); }
            public bool TryFindStorage(string actor, string item, out string container, out long cost)
            { container = Stock; cost = 1; return items.CanReceive(Stock, item); }
        }
        private static string Bag(string actor) => "bag:" + actor;
        [Serializable] private sealed class Saved
        { public SavedItemInstance[] items; public EquipmentCheckpoint equipment; }
        private sealed class Fixture
        {
            internal readonly ItemInstances Items = new(_ => true);
            internal readonly EquipmentRuntime Runtime;
            internal readonly List<string> Logs;
            private readonly EquipmentPolicyDefinition[] policies;
            private readonly int bagCapacity;
            internal Fixture(EquipmentPolicyDefinition[] policies, int bagCapacity = 8, List<string> logs = null)
            {
                this.policies = policies; this.bagCapacity = bagCapacity; Logs = logs ?? new List<string>();
                Items.RegisterContainer(Stock, new StockInventory(20, requiresIdentity: _ => true));
                foreach (var actor in new[] { A, B }) Items.RegisterContainer(Bag(actor), new StockInventory(bagCapacity, requiresIdentity: _ => true));
                Runtime = new EquipmentRuntime(Items, new Body(), Bag, () => true, (actor, message) => Logs.Add(actor + "|" + message),
                    acceptsSource: (actor, item) => item.Container == Stock || item.Container == Bag(actor), controlledActor: actor => actor == A || actor == B);
                Runtime.Configure(Definitions); Runtime.ConfigurePolicies(policies); Runtime.BindSupplyRoutes(new Routes(Items));
            }
            internal string Create(string item, string container = Stock)
            { Assert.That(Items.TryCreate(container, item, out var id), Is.True); return id; }
            internal ItemInstanceView Read(string id)
            { Assert.That(Items.Query.TryRead(id, out var view), Is.True); return view; }
            internal void Assign(string policy, double minimum = .5, params string[] actors)
            { Assert.That(Runtime.Commands.TryAssignPolicy(actors.Length == 0 ? new[] { A } : actors, policy, minimum, out var reason), Is.True, reason); }
            internal EquipmentTask Begin(string actor = A)
            {
                Assert.That(Runtime.Work.HasWork(actor), Is.True);
                Assert.That(Runtime.Work.TryBeginWork(actor, out var reason), Is.True, reason);
                Assert.That(Runtime.Work.TryReadTask(actor, out var task), Is.True); return task;
            }
            internal void Finish(EquipmentTask task)
            {
                Assert.That(Runtime.Work.Collect(task.Id, task.Actor, 1, out var reason), Is.True, reason);
                Assert.That(Runtime.Work.AdvanceWear(task.Id, task.Actor, 1, out bool done, out reason), Is.True, reason);
                Assert.That(done, Is.True);
            }
            internal void Manual(string id, string actor = A)
            {
                Assert.That(Runtime.Commands.TryRequestEquip(actor, id, out var reason), Is.True, reason);
                Assert.That(Runtime.Work.TryReadTask(actor, out var task), Is.True); Finish(task);
            }
            internal Fixture Reload()
            {
                var saved = JsonUtility.FromJson<Saved>(JsonUtility.ToJson(new Saved { items = Items.Capture(), equipment = Runtime.Capture() }));
                int before = Logs.Count;
                var next = new Fixture(policies, bagCapacity, Logs); next.Items.Restore(saved.items); next.Runtime.Restore(saved.equipment);
                Assert.That(Logs.Count, Is.EqualTo(before), "Restoring ownership must not repeat completion records."); return next;
            }
        }

        [Test]
        public void TwoResidents_CompeteForOnePhysicalItem_AndPickupReservesBagSpaceUntilCancellation()
        {
            var f = new Fixture(new[] { Policy("work", "shirt") }, 1); var shirt = f.Create("shirt");
            f.Assign("work", .5, A, B); var first = f.Begin();
            Assert.That(first.Instance, Is.EqualTo(shirt));
            Assert.That(f.Items.CanReceive(Bag(A), "shirt"), Is.False, "The claimed pickup must reserve the receiving bag's space.");
            Assert.That(f.Runtime.Work.TryBeginWork(B, out _), Is.False);
            Assert.That(f.Runtime.Query.TryReadTask(B, out _), Is.False);
            Assert.That(f.Runtime.Commands.TryCancelEquipOrder(A, out var reason), Is.True, reason);
            Assert.That(f.Read(shirt).Reserved, Is.False); Assert.That(f.Read(shirt).Container, Is.EqualTo(Stock));
            Assert.That(f.Items.CanReceive(Bag(A), "shirt"), Is.True);
            var second = f.Begin(B); f.Finish(second);
            Assert.That(f.Runtime.Query.ReadLoadout(B).Single().Instance, Is.EqualTo(shirt));
            Assert.That(f.Items.Capture().Length, Is.EqualTo(1));
        }

        [Test]
        public void WornItemBelowMinimum_StaysEquippedUntilAvailableReplacementFinishesWearing()
        {
            var f = new Fixture(new[] { Policy("work", "shirt") }); var old = f.Create("shirt"); f.Manual(old);
            Assert.That(f.Items.TryWear(old, .7), Is.True); f.Assign("work", .7);
            Assert.That(f.Runtime.Work.HasWork(A), Is.False); Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(old));
            var fresh = f.Create("shirt"); var task = f.Begin();
            Assert.That(task.Instance, Is.EqualTo(fresh)); Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(old));
            Assert.That(f.Runtime.Work.Collect(task.Id, A, 1, out var reason), Is.True, reason);
            Assert.That(f.Runtime.Work.AdvanceWear(task.Id, A, .4, out bool done, out reason), Is.True, reason);
            Assert.That(done, Is.False); Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(old));
            Assert.That(f.Runtime.Work.AdvanceWear(task.Id, A, .6, out done, out reason), Is.True, reason); Assert.That(done, Is.True);
            Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(fresh));
            Assert.That(f.Read(old).Container, Is.EqualTo(Bag(A))); Assert.That(f.Read(old).Reserved, Is.False);
        }

        [Test]
        public void TwoHandedPolicy_ReplacesSwordAndShieldTogether_WithoutLosingEitherPhysicalItem()
        {
            var f = new Fixture(new[] { Policy("guard", "greatsword") });
            var sword = f.Create("sword"); f.Manual(sword); var shield = f.Create("shield"); f.Manual(shield);
            Assert.That(f.Runtime.Query.ReadLoadout(A).Count, Is.EqualTo(2));
            var greatsword = f.Create("greatsword"); f.Assign("guard"); var task = f.Begin();
            Assert.That(f.Runtime.Query.ReadLoadout(A).Count, Is.EqualTo(2)); f.Finish(task);
            var worn = f.Runtime.Query.ReadLoadout(A).Single(); Assert.That(worn.Instance, Is.EqualTo(greatsword)); Assert.That(worn.Bindings.Count, Is.EqualTo(2));
            foreach (var old in new[] { sword, shield }) { Assert.That(f.Read(old).Container, Is.EqualTo(Bag(A))); Assert.That(f.Read(old).Reserved, Is.False); }
            Assert.That(f.Items.Capture().Length, Is.EqualTo(3));
        }

        [Test]
        public void ManualWear_SuspendsPolicy_ReapplyResumes_AndCancelAfterPickupPreservesOldAndNewItems()
        {
            var f = new Fixture(new[] { Policy("work", "shirt") }); f.Assign("work");
            var coat = f.Create("coat"); f.Manual(coat); var shirt = f.Create("shirt");
            Assert.That(f.Runtime.Query.ReadPolicy(A).ManualOverride, Is.True); Assert.That(f.Runtime.Work.HasWork(A), Is.False);
            f.Assign("work"); Assert.That(f.Runtime.Query.ReadPolicy(A).ManualOverride, Is.False); var task = f.Begin();
            Assert.That(f.Runtime.Work.Collect(task.Id, A, 1, out var reason), Is.True, reason);
            Assert.That(f.Runtime.Commands.TryCancelEquipOrder(A, out reason), Is.True, reason);
            Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(coat));
            Assert.That(f.Read(shirt).Container, Is.EqualTo(Bag(A))); Assert.That(f.Read(shirt).Reserved, Is.False);
            Assert.That(f.Runtime.Query.ReadPolicy(A).ManualOverride, Is.True);
            f.Assign("work"); f.Finish(f.Begin()); Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(shirt));
            // Re-wearing cargo awaiting return replaces that intent with a wear claim.
            Assert.That(f.Runtime.Commands.TryRequestEquip(A, coat, out reason, shirt), Is.True, reason);
            f = f.Reload(); Assert.That(f.Runtime.Work.TryReadTask(A, out task), Is.True); f.Finish(task);
            f = f.Reload(); Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(coat));
        }

        [Test]
        public void JsonReload_DuringWearingAndReturn_PreservesPhysicalIdsReservationsAndSingleCompletionRecords()
        {
            var f = new Fixture(new[] { Policy("work", "shirt") }); var old = f.Create("shirt"); f.Manual(old); Assert.That(f.Items.TryWear(old, .7), Is.True);
            var fresh = f.Create("shirt"); f.Assign("work", .7); var task = f.Begin();
            Assert.That(f.Runtime.Work.Collect(task.Id, A, 1, out var reason), Is.True, reason);
            Assert.That(f.Runtime.Work.AdvanceWear(task.Id, A, .4, out _, out reason), Is.True, reason);
            f = f.Reload(); Assert.That(f.Runtime.Work.TryReadTask(A, out task), Is.True); Assert.That(task.Instance, Is.EqualTo(fresh));
            Assert.That(f.Runtime.Work.AdvanceWear(task.Id, A, .6, out bool done, out reason), Is.True, reason); Assert.That(done, Is.True);
            Assert.That(f.Logs.Count(log => log.Contains("착용 완료")), Is.EqualTo(2));
            var returning = f.Begin(); Assert.That(returning.Kind, Is.EqualTo(EquipmentTaskKind.Return)); Assert.That(returning.Instance, Is.EqualTo(old));
            Assert.That(f.Read(old).Reserved, Is.True); f = f.Reload();
            Assert.That(f.Runtime.Work.TryReadTask(A, out returning), Is.True); Assert.That(returning.Instance, Is.EqualTo(old)); f.Finish(returning);
            Assert.That(f.Read(old).Container, Is.EqualTo(Stock)); Assert.That(f.Read(old).Reserved, Is.False);
            Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(fresh));
            Assert.That(f.Logs.Count(log => log.Contains("장비 반환 완료")), Is.EqualTo(1));
            f = f.Reload(); Assert.That(f.Runtime.Work.HasWork(A), Is.False);
            Assert.That(f.Items.Capture().Select(item => item.id), Is.EquivalentTo(new[] { old, fresh }));
            Assert.That(f.Logs.Count(log => log.Contains("착용 완료")), Is.EqualTo(2)); Assert.That(f.Logs.Count(log => log.Contains("장비 반환 완료")), Is.EqualTo(1));
        }

        [Test]
        public void RejectedPolicyOrReturnRestore_LeavesRuntimeEmptyAndAllowsValidCheckpointRetry()
        {
            var policies = new[] { Policy("work", "shirt") };
            var source = new Fixture(policies);
            var old = source.Create("shirt"); source.Manual(old);
            Assert.That(source.Items.TryWear(old, .7), Is.True);
            var fresh = source.Create("shirt"); source.Assign("work", .7); source.Finish(source.Begin());
            var returning = source.Begin();
            Assert.That(returning.Kind, Is.EqualTo(EquipmentTaskKind.Return));
            var json = JsonUtility.ToJson(new Saved { items = source.Items.Capture(), equipment = source.Runtime.Capture() });
            foreach (bool invalidPolicy in new[] { true, false })
            {
                var valid = JsonUtility.FromJson<Saved>(json);
                var invalid = JsonUtility.FromJson<Saved>(json);
                if (invalidPolicy) invalid.equipment.policies.Single().policy = "unregistered-policy";
                else invalid.equipment.returns.Single().destination = Bag(B);
                var target = new Fixture(policies); target.Items.Restore(valid.items);
                Assert.Throws<ArgumentException>(() => target.Runtime.Restore(invalid.equipment),
                    invalidPolicy ? "Unknown policy must reject restoration." : "A destination differing from the physical claim must reject restoration.");
                Assert.That(target.Runtime.Query.ReadLoadout(A), Is.Empty);
                Assert.That(target.Runtime.Work.TryReadTask(A, out _), Is.False);
                Assert.That(target.Logs, Is.Empty);
                Assert.DoesNotThrow(() => target.Runtime.Restore(valid.equipment), "Rejected restoration must allow retry on the same runtime.");
                Assert.That(target.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(fresh));
                Assert.That(target.Runtime.Work.TryReadTask(A, out var resumed), Is.True);
                Assert.That(resumed.Id, Is.EqualTo(returning.Id)); Assert.That(resumed.Instance, Is.EqualTo(old));
                Assert.That(target.Read(old).Reserved, Is.True); target.Finish(resumed);
                Assert.That(target.Read(old).Container, Is.EqualTo(Stock)); Assert.That(target.Read(old).Reserved, Is.False);
                Assert.That(target.Items.Capture().Select(item => item.id), Is.EquivalentTo(new[] { old, fresh }));
                Assert.That(target.Logs.Count(log => log.Contains("장비 반환 완료")), Is.EqualTo(1));
                Assert.That(target.Logs.Count(log => log.Contains("착용 완료")), Is.Zero);
            }
        }

        [Test]
        public void ReapplyingPolicyDuringWork_DoesNotBlockNewPlanWhenExpiredExecutorReportsFailure()
        {
            var f=new Fixture(new[]{Policy("work","shirt")});var item=f.Create("shirt");f.Assign("work");f.Begin();
            f.Assign("work");Assert.That(f.Runtime.Work.HasWork(A),Is.True);
            Assert.That(f.Runtime.Work.TryReadTask(A,out _),Is.False);
            f.Runtime.Work.FailWork(A,"Previous task expired after policy replacement");
            Assert.That(f.Runtime.Work.HasWork(A),Is.True,"An expired task must not block the replacement policy at unchanged revisions.");
            f.Finish(f.Begin());Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance,Is.EqualTo(item));
            Assert.That(f.Logs.Count(log=>log.Contains("착용 완료")),Is.EqualTo(1));
        }

        private static void WritePolicy(EquipmentPolicySO policy, params EquipmentDefinitionSO[][] rules)
        {
            using var data = new SerializedObject(policy); data.FindProperty("id").stringValue = "policy:test"; data.FindProperty("label").stringValue = "Test policy";
            data.FindProperty("minimumCondition").floatValue = .5f; var rows = data.FindProperty("rules"); rows.arraySize = rules.Length;
            for (int i = 0; i < rules.Length; i++)
            {
                var row = rows.GetArrayElementAtIndex(i); row.FindPropertyRelative("label").stringValue = "Rule " + i; var choices = row.FindPropertyRelative("choices"); choices.arraySize = rules[i].Length;
                for (int j = 0; j < rules[i].Length; j++) choices.GetArrayElementAtIndex(j).objectReferenceValue = rules[i][j];
            }
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        [Test]
        public void MinimumAndAuthoringRelationships_RejectInvalidOrUnregisteredChoices_AndCompileItemKeys()
        {
            Assert.Throws<ArgumentException>(() => new EquipmentPolicyDefinition("bad", "Bad", double.NaN, new EquipmentPolicyRule("Rule", "shirt")));
            var f = new Fixture(new[] { Policy("work", "shirt") }); f.Assign("work");
            Assert.That(f.Runtime.Commands.TryAssignPolicy(new[] { A }, "work", 1.1, out _), Is.False); Assert.That(f.Runtime.Query.ReadPolicy(A).MinimumCondition, Is.EqualTo(.5));
            Assert.Throws<ArgumentException>(() => new Fixture(new[] { Policy("unknown", "missing-item") }));
            var shirt = AssetDatabase.LoadAssetAtPath<EquipmentDefinitionSO>("Assets/Settings/World/SandboxContent/Equipment/Shirt.asset"); Assert.That(shirt, Is.Not.Null);
            var foreign = Object.Instantiate(shirt); var policy = ScriptableObject.CreateInstance<EquipmentPolicySO>(); var catalog = ScriptableObject.CreateInstance<EquipmentCatalogSO>();
            try
            {
                using (var data = new SerializedObject(catalog))
                {
                    var definitions = data.FindProperty("definitions"); definitions.arraySize = 1; definitions.GetArrayElementAtIndex(0).objectReferenceValue = shirt;
                    var policies = data.FindProperty("policies"); policies.arraySize = 1; policies.GetArrayElementAtIndex(0).objectReferenceValue = policy; data.ApplyModifiedPropertiesWithoutUndo();
                }
                WritePolicy(policy, new[] { shirt }); var compiled = catalog.CompilePolicies().Single();
                Assert.That(compiled.Rules[0].Items.Single(), Is.EqualTo(shirt.Item.Id)); Assert.That(compiled.Rules[0].Items.Single(), Is.Not.EqualTo(shirt.Id));
                WritePolicy(policy, new[] { foreign }); Assert.Throws<ArgumentException>(() => catalog.CompilePolicies());
                WritePolicy(policy, new EquipmentDefinitionSO[] { null }); Assert.Throws<ArgumentException>(() => catalog.CompilePolicies());
                WritePolicy(policy, new[] { shirt }, new[] { shirt }); Assert.Throws<ArgumentException>(() => catalog.CompilePolicies());
                WritePolicy(policy, new[] { shirt });
                using (var data = new SerializedObject(catalog)) { var policies = data.FindProperty("policies"); policies.arraySize = 2; policies.GetArrayElementAtIndex(1).objectReferenceValue = policy; data.ApplyModifiedPropertiesWithoutUndo(); }
                Assert.Throws<ArgumentException>(() => catalog.CompilePolicies());
            }
            finally { Object.DestroyImmediate(foreign); Object.DestroyImmediate(policy); Object.DestroyImmediate(catalog); }
        }
    }
}
