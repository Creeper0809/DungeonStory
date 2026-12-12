#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;
using VContainer.Internal;
using VContainer.Unity;

internal static class DurableLifecycleQueryVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_DURABLE_LIFECYCLE_QA") == "1";
    internal static readonly string[] MarkerNames = { "Audit.DurableLifecycle.Climate", "Audit.DurableLifecycle.RunInvasion",
        "Audit.DurableLifecycle.DefenseKit", "Audit.DurableLifecycle.Circus", "Audit.DurableLifecycle.Research" };
    private static readonly Type[] Types = { typeof(ClimateDurableEquipmentLifecycleRuntime), typeof(RunInvasionDurableEquipmentLifecycleRuntime),
        typeof(InvasionDefenseKitSupplyLifecycleRuntime), typeof(CircusPerformanceSupplyLifecycleRuntime), typeof(ResearchDurableEquipmentLifecycleRuntime) };
    private static readonly string[] DuplicateReasons = { "climate-durable-equipment-live-facility-id-duplicate",
        "run-invasion-durable-equipment-live-facility-id-duplicate", "invasion-defense-kit-live-facility-id-duplicate",
        "circus-performance-supply-live-stage-id-duplicate" };
    private static readonly string[] LostReasons = { "climate-observation-tower-lost", "durable-event-tool-facility-lost",
        "invasion-defense-kit-signal-post-lost", "circus-performance-stage-lost", "research-facility-lost" };
    private static readonly string[] CapabilityReasons = { "climate-observation-capability-removed", "durable-event-tool-capability-removed",
        "invasion-defense-kit-capability-removed", "circus-performance-stage-capability-removed", "research-facility-capability-removed" };
    private static readonly IDurableFacilityEquipmentPolicySource[] Sources = { new ClimateDurableEquipmentPolicySource(),
        new RunAdministrativeSealDurableEquipmentPolicySource(), new InvasionDefenseKitSupplyPolicySource(),
        new CircusPerformanceSupplyPolicySource(), new ResearchArcaneIndexEquipmentPolicySource() };
    private static ITickable[] actual;
    private static readonly int[] Calls = new int[5];

    internal static JObject Verify(IObjectResolver container)
    {
        container.Resolve<IGameSpeedController>().SetPaused(true);
        var world = container.Resolve<IBuildingWorldQuery>();
        var slots = container.Resolve<IDurableFacilityEquipmentSlotQuery>();
        Check(slots.CaptureAll().Count == 0, "Actual idle lifecycle measurement requires no equipment slots.");
        var ticks = container.Resolve<ContainerLocal<IReadOnlyList<ITickable>>>().Value;
        actual = Types.Select(type => ticks.Single(value => value.GetType() == type)).ToArray();
        foreach (var tick in actual) for (int warm = 0; warm < 3; warm++) tick.Tick();
        var policies = container.Resolve<IResearchDurableEquipmentWorkPolicyQuery>();
        Check(policies.IsRegisteredEquipmentPolicy(Sources[4].CapturePolicies().Single().PolicyId), "Research fixture policy is not registered.");
        var first = Facility("first"); var second = Facility("second");
        try
        {
            var cases = new JArray(); var idleReads = new JArray(); var captureReads = new JArray();
            for (int kind = 0; kind < Types.Length; kind++)
            {
                var empty = new Slots(); var controlWorld = new World { Current = new[] { first, second } };
                var runtime = Runtime(kind, controlWorld, empty, policies);
                ((IStartable)runtime).Start(); controlWorld.Reads = 0; runtime.Tick(); idleReads.Add(controlWorld.Reads);
                controlWorld.Reads = 0; var capture = Capture(runtime); captureReads.Add(controlWorld.Reads);
                Check(capture.Allowed && controlWorld.Reads > 0, "Empty-slot save capture skipped world validation.");

                controlWorld.Current = new[] { first, first }; bool duplicateBlocked = false;
                try { capture = Capture(runtime); duplicateBlocked = kind < 4 && !capture.Allowed && capture.Failure == DuplicateReasons[kind]; }
                catch (TargetInvocationException error) when (kind == 4 && error.InnerException is ArgumentException) { duplicateBlocked = true; }
                Check(duplicateBlocked && empty.Closed.Count == 0, "Duplicate world identity no longer blocks capture.");

                var policy = Sources[kind].CapturePolicies().Single();
                var one = Snapshot(policy, first, 1); var two = Snapshot(policy, second, 2);
                var pending = new Slots(); pending.Rows.AddRange(new[] { two, one });
                controlWorld = new World(); runtime = Runtime(kind, controlWorld, pending, policies);
                runtime.Tick();
                Check(pending.Closed.SequenceEqual(new long[] { 1, 2 }) && pending.Reasons.All(value => value == LostReasons[kind]),
                    "Lost-owner close order or reason changed.");
                Check(Capture(runtime).Allowed, "Completed logical closes still block capture.");

                pending = new Slots(); pending.Rows.Add(one);
                controlWorld = new World { Current = new[] { first } }; runtime = Runtime(kind, controlWorld, pending, policies);
                runtime.Tick();
                Check(pending.Closed.Count == 1 && pending.Reasons.Single() == CapabilityReasons[kind], "Capability loss did not close the slot.");

                pending = new Slots { RejectClose = true }; pending.Rows.Add(one);
                runtime = Runtime(kind, new World(), pending, policies);
                capture = Capture(runtime);
                Check(!capture.Allowed && capture.Failure == "qa:lifecycle-close-conflict" && pending.Rows.Count == 1,
                    "Close conflict did not block capture or changed the pending slot.");
                bool validationBlocked = false;
                try { ((IDungeonSaveCaptureGuard)runtime).ValidateBeforeCapture(); }
                catch (InvalidOperationException error) { validationBlocked = error.Message.Contains("qa:lifecycle-close-conflict", StringComparison.Ordinal); }
                Check(validationBlocked, "Save preflight ignored the close conflict.");
                pending.RejectClose = false;
                Check(Capture(runtime).Allowed && pending.Rows.Count == 0, "Resolved close could not retry capture.");
                cases.Add(new JObject { ["runtime"] = Types[kind].Name, ["duplicateCaptureBlocked"] = true,
                    ["lostOwnerOrder"] = new JArray(1, 2), ["lostReason"] = LostReasons[kind],
                    ["capabilityReason"] = CapabilityReasons[kind], ["conflictBlocksAndRetrySucceeds"] = true });
            }
            return new JObject { ["status"] = "PASS_DURABLE_LIFECYCLE_QUERIES", ["actualBuildings"] = world.Buildings.Count,
                ["actualSlots"] = 0, ["cases"] = cases, ["idleWorldReads"] = idleReads, ["captureWorldReads"] = captureReads,
                ["scope"] = "Actual injected idle Ticks; controlled inactive facilities and recording close commands. Checks guard/close selection and retry, not physical drain or whole-world save/restore." };
        }
        finally { UnityEngine.Object.DestroyImmediate(first.gameObject); UnityEngine.Object.DestroyImmediate(second.gameObject); }
    }

    internal static Action CreateRawProbe()
    {
        Array.Clear(Calls, 0, Calls.Length);
        var markers = MarkerNames.Select(name => new ProfilerMarker(name)).ToArray();
        return () => { for (int index = 0; index < actual.Length; index++) using (markers[index].Auto()) { Calls[index]++; actual[index].Tick(); } };
    }
    internal static JObject Counters() => new() { ["calls"] = new JArray(Calls), ["ticksPerMarker"] = 1 };

    private static ITickable Runtime(int kind, World world, Slots slots, IResearchDurableEquipmentWorkPolicyQuery policies) => kind switch
    {
        0 => new ClimateDurableEquipmentLifecycleRuntime(world, slots, slots),
        1 => new RunInvasionDurableEquipmentLifecycleRuntime(world, slots, slots),
        2 => new InvasionDefenseKitSupplyLifecycleRuntime(world, slots, slots),
        3 => new CircusPerformanceSupplyLifecycleRuntime(world, slots, slots),
        4 => new ResearchDurableEquipmentLifecycleRuntime(world, policies, slots, slots),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
    private static (bool Allowed, string Failure) Capture(ITickable runtime)
    {
        object[] args = { null };
        bool allowed = (bool)runtime.GetType().GetMethod("CanCapture").Invoke(runtime, args);
        return (allowed, (string)args[0]);
    }
    private static BuildableObject Facility(string name)
    {
        var host = new GameObject("QA lifecycle " + name); host.SetActive(false);
        var facility = host.AddComponent<BuildableObject>(); facility.ConstructPersistentIdentity(new GuidPersistentIdGenerator()); return facility;
    }
    private static DurableFacilityEquipmentSlotSnapshot Snapshot(DurableFacilityEquipmentPolicy policy, BuildableObject facility, long sequence)
    {
        var id = facility.RequirePersistentInstanceId(); var assignment = policy.CreateAssignment(id.Value, id, Vector2Int.zero);
        return new DurableFacilityEquipmentSlotSnapshot(assignment, sequence,
            DurableFacilityEquipmentSlotIdentity.BuildDestinationId(assignment.Key, sequence),
            DurableFacilityEquipmentSlotIdentity.BuildOwnerOperationId(assignment.Key, sequence),
            DurableFacilityEquipmentFingerprint.CreateAssignment(assignment),
            new DurableFacilityEquipmentCapacityProjection(DurableFacilityEquipmentSlotIdentity.DefinitionMassPolicyKind,
                new PhysicalMassGrams(1300), 1, new string('a', 64)),
            assignment.Requirements.Select(value => new DurableFacilityEquipmentRequirementStatus(value, 0, value.RequiredQuantity)));
    }
    private sealed class World : IBuildingWorldQuery
    {
        internal BuildableObject[] Current = Array.Empty<BuildableObject>(); internal int Reads;
        public int BuildingVersion => 0;
        public IReadOnlyList<BuildableObject> Buildings { get { Reads++; return Current; } }
    }
    private sealed class Slots : IDurableFacilityEquipmentSlotQuery, IDurableFacilityEquipmentSlotCommand
    {
        internal readonly List<DurableFacilityEquipmentSlotSnapshot> Rows = new();
        internal readonly List<long> Closed = new(); internal readonly List<string> Reasons = new(); internal bool RejectClose;
        public IReadOnlyList<DurableFacilityEquipmentSlotSnapshot> CaptureAll() => Rows;
        public bool TryCapture(DurableFacilityEquipmentSlotKey key, out DurableFacilityEquipmentSlotSnapshot snapshot)
        { snapshot = Rows.FirstOrDefault(value => value.Key.Equals(key)); return snapshot != null; }
        public DurableFacilityEquipmentSlotResult TryClose(DurableFacilityEquipmentSlotKey key, string reason)
        {
            var snapshot = Rows.Single(value => value.Key.Equals(key));
            if (RejectClose) return new(DurableFacilityEquipmentSlotStatus.Conflict, snapshot, "qa:lifecycle-close-conflict");
            Rows.Remove(snapshot); Closed.Add(snapshot.AssignmentSequence); Reasons.Add(reason);
            return new(DurableFacilityEquipmentSlotStatus.Applied, snapshot, string.Empty);
        }
        public DurableFacilityEquipmentSlotResult TryReconcile(DurableFacilityEquipmentAssignment assignment) => throw new NotSupportedException();
        public DurableFacilityEquipmentSlotResult TryEnsureSupply(DurableFacilityEquipmentSlotKey key) => throw new NotSupportedException();
        public IReadOnlyList<DurableFacilityEquipmentSlotResult> TryAdvancePending() => throw new NotSupportedException();
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
