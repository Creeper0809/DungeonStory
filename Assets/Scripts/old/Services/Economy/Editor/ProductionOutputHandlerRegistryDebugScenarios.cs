using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class ProductionOutputHandlerRegistryDebugScenarios
{
    private const string CanaryItemA = "item:qa:output-canary-a";
    private const string CanaryItemB = "item:qa:output-canary-b";

    [MenuItem(
        "DungeonStory/V27/Production/Verify Output Capability Registry")]
    public static void RunAll()
    {
        FakeHandler alpha = new(
            "production-output:qa-alpha",
            new[] { CanaryItemA, CanaryItemB });
        FakeHandler omega = new(
            "production-output:qa-omega",
            new[] { "item:qa:output-omega" });
        FakeStandardCapability standard = new(
            new[] { "item:qa:ordinary-definition-only" });

        ProductionOutputHandlerRegistry forward = new(
            new IProductionOutputCapability[] { alpha, omega, standard });
        ProductionOutputHandlerRegistry reverse = new(
            new IProductionOutputCapability[] { standard, omega, alpha });

        Require(
            forward.CapabilityIds.SequenceEqual(
                new[]
                {
                    "production-output:qa-alpha",
                    "production-output:qa-omega",
                    ProductionOutputCapabilityIds.StandardDefinition
                },
                StringComparer.Ordinal),
            "capability IDs were not ordinally frozen");
        Require(
            string.Equals(
                forward.RegistryFingerprint,
                reverse.RegistryFingerprint,
                StringComparison.Ordinal),
            "registry fingerprint depended on DI enumeration order");
        Require(
            forward.TryResolve(CanaryItemA, out IProductionOutputHandler first)
            && ReferenceEquals(first, alpha)
            && forward.TryResolve(
                CanaryItemB,
                out IProductionOutputHandler composed)
            && ReferenceEquals(composed, alpha),
            "parameter canary items did not join the declared capability");
        Require(
            !forward.TryResolve(
                "item:qa:ordinary-definition-only",
                out _),
            "descriptor-only standard capability was exposed as a legacy executable handler");
        ProductionOutputCapabilityDescriptor ordinaryFrozen =
            forward.CaptureDescriptor(
                "output:qa-ordinary",
                "item:qa:ordinary-definition-only");
        Require(
            forward.TryValidateExact(
                ordinaryFrozen,
                out IProductionOutputCapability ordinary,
                out DomainFailure ordinaryFailure)
            && ReferenceEquals(ordinary, standard)
            && !ordinaryFailure.IsFailure
            && !forward.TryResolveExact(
                ordinaryFrozen,
                out _,
                out DomainFailure standardExecutionFailure)
            && standardExecutionFailure.IsFailure,
            "ordinary definition-only capability was not descriptor-only and exact");

        FakeAutomaticPreparedCapability automaticPrepared = new(
            "production-output:qa-automatic-prepared",
            "production-output-codec:qa-automatic-prepared",
            new[] { "item:qa:automatic-prepared" });
        ProductionOutputHandlerRegistry automaticPreparedRegistry = new(
            new IProductionOutputCapability[]
            {
                standard,
                automaticPrepared
            });
        ProductionOutputCapabilityDescriptor automaticPreparedFrozen =
            automaticPreparedRegistry.CaptureDescriptor(
                "output:qa-automatic-prepared",
                "item:qa:automatic-prepared");
        Require(
            string.Equals(
                automaticPreparedFrozen.CapabilityId,
                automaticPrepared.CapabilityId,
                StringComparison.Ordinal)
            && !automaticPreparedRegistry.TryResolve(
                automaticPreparedFrozen.ItemId,
                out _)
            && ProductionPreparedOutputCapabilitySelection
                .ClassifyPhysicalCapabilities(
                    new[] { automaticPreparedFrozen },
                    automaticPreparedRegistry.CapabilityContracts)
                == ProductionOutputCapabilityRoute.PreparedBatch,
            "automatic descriptor-only prepared capability was not selected without becoming a legacy handler");
        ProductionOutputHandlerRegistry ambiguousPrepared = new(
            new IProductionOutputCapability[]
            {
                standard,
                automaticPrepared,
                new FakeAutomaticPreparedCapability(
                    "production-output:qa-automatic-prepared-overlap",
                    "production-output-codec:qa-automatic-prepared-overlap",
                    new[] { automaticPreparedFrozen.ItemId })
            });
        RequireThrows(
            () => ambiguousPrepared.CaptureDescriptor(
                automaticPreparedFrozen.OutputLineId,
                automaticPreparedFrozen.ItemId),
            "overlapping automatic prepared capabilities were accepted");

        VerifyMetadataRouteQueries(forward, automaticPreparedRegistry, ambiguousPrepared, alpha);

        ProductionOutputCapabilityDescriptor frozen =
            forward.CaptureDescriptor("output:qa-canary", CanaryItemA);
        Require(
            reverse.TryResolveExact(frozen, out IProductionOutputHandler exact,
                out DomainFailure exactFailure)
            && ReferenceEquals(exact, alpha)
            && !exactFailure.IsFailure,
            "frozen output capability did not survive registry reordering");
        ProductionOutputCapabilityDescriptor drifted = new(
            frozen.OutputLineId,
            frozen.ItemId,
            frozen.CapabilityId,
            frozen.CapabilityVersion + 1,
            frozen.ComponentCodecId,
            frozen.ComponentCodecVersion,
            frozen.Fingerprint);
        Require(
            !reverse.TryResolveExact(drifted, out _, out DomainFailure drift)
            && drift.IsFailure,
            "frozen output capability version drift was accepted");

        FakeDeclaredCapability declared = new(
            "production-output:qa-declared",
            new[] { CanaryItemA });
        ProductionOutputHandlerRegistry declaredRegistry = new(
            new IProductionOutputCapability[]
            {
                standard,
                alpha,
                declared
            });
        Require(
            declaredRegistry.TryResolve(
                CanaryItemA,
                out IProductionOutputHandler automatic)
            && ReferenceEquals(automatic, alpha),
            "declared-only capability polluted generic auto-selection");
        ProductionOutputCapabilityDescriptor declaredFrozen =
            declaredRegistry.CaptureDeclaredDescriptor(
                "output:qa-declared",
                CanaryItemA,
                declared.CapabilityId);
        Require(
            declaredRegistry.TryValidateExact(
                declaredFrozen,
                out IProductionOutputCapability declaredExact,
                out DomainFailure declaredFailure)
            && ReferenceEquals(declaredExact, declared)
            && !declaredFailure.IsFailure,
            "declared-only capability did not preserve exact provenance");
        Require(
            !declaredRegistry.TryResolveExact(
                declaredFrozen,
                out _,
                out DomainFailure executionFailure)
            && executionFailure.IsFailure,
            "declared-only capability was executable as a generic bill handler");

        Require(
            ProductionPreparedOutputCapabilitySelection
                .ClassifyPhysicalCapabilities(
                    new[] { ordinaryFrozen },
                    forward.CapabilityContracts)
                == ProductionOutputCapabilityRoute.PreparedBatch,
            "standard descriptor vector was not routed to prepared output");
        Require(
            ProductionPreparedOutputCapabilitySelection
                .ClassifyPhysicalCapabilities(
                    new[] { frozen },
                    forward.CapabilityContracts)
                == ProductionOutputCapabilityRoute.ExactCapability,
            "special descriptor vector was not routed to exact capability execution");
        RequireThrows(
            () => ProductionPreparedOutputCapabilitySelection
                .ClassifyPhysicalCapabilities(
                    new[] { ordinaryFrozen, frozen },
                    forward.CapabilityContracts),
            "mixed standard and special output vector was accepted");

        RequireThrows(
            () => new ProductionOutputHandlerRegistry(
                new IProductionOutputCapability[]
                {
                    standard,
                    alpha,
                    new FakeHandler(
                        alpha.CapabilityId,
                        new[] { "item:qa:duplicate-capability" })
                }),
            "duplicate capability ID was accepted");
        RequireThrows(
            () => new ProductionOutputHandlerRegistry(
                new IProductionOutputCapability[]
                {
                    standard,
                    new NonIdempotentHandler()
                }),
            "non-idempotent output capability was accepted");
        RequireThrows(
            () => new ProductionOutputHandlerRegistry(
                new IProductionOutputCapability[]
                {
                    standard,
                    new FakePreparedHandler(
                        "production-output:qa-dual-owner",
                        new[] { CanaryItemA })
                }),
            "prepared capability with per-line execution ownership was accepted");
        RequireThrows(
            () => new ProductionOutputHandlerRegistry(
                new IProductionOutputCapability[]
                {
                    standard,
                    new FakeHandler(
                        " production-output:qa-invalid",
                        new[] { CanaryItemA })
                }),
            "noncanonical capability ID was accepted");

        ProductionOutputHandlerRegistry ambiguous = new(
            new IProductionOutputCapability[]
            {
                standard,
                new FakeHandler(
                    "production-output:qa-overlap-a",
                    new[] { CanaryItemA }),
                new FakeHandler(
                    "production-output:qa-overlap-b",
                    new[] { CanaryItemA })
            });
        RequireThrows(
            () => ambiguous.TryResolve(CanaryItemA, out _),
            "overlapping output capability claims were accepted");

        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            CultureInfo.CurrentUICulture =
                CultureInfo.GetCultureInfo("tr-TR");
            ProductionOutputHandlerRegistry culture = new(
                new IProductionOutputCapability[] { omega, standard, alpha });
            Require(
                string.Equals(
                    forward.RegistryFingerprint,
                    culture.RegistryFingerprint,
                    StringComparison.Ordinal),
                "registry fingerprint depended on locale");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }

        Debug.Log(
            "Production output capability registry contracts passed."
            + " capabilities="
            + forward.CapabilityIds.Count.ToString(CultureInfo.InvariantCulture)
            + " fingerprint="
            + forward.RegistryFingerprint);
    }

    private static void VerifyMetadataRouteQueries(
        ProductionOutputHandlerRegistry registry,
        ProductionOutputHandlerRegistry preparedRegistry,
        ProductionOutputHandlerRegistry ambiguousRegistry,
        FakeHandler mutableHandler)
    {
        ProductionOutputDefinition Output(string id, string item) =>
            new(id, ProductionOutputRole.Main, item, 1);
        var standard = new[] { Output("output:route-standard", "item:qa:ordinary-definition-only") };
        var prepared = new[] { Output("output:route-prepared", "item:qa:automatic-prepared") };
        var exact = new[] { Output("output:route-a", CanaryItemA), Output("output:route-b", CanaryItemB) };
        var unknown = new[] { Output("output:route-unknown", "item:qa:unregistered-route") };
        var mixed = new[] { exact[0], standard[0] };
        VerifyRouteParity(registry, Array.Empty<ProductionOutputDefinition>(), true, ProductionOutputCapabilityRoute.None);
        VerifyRouteParity(registry, standard, true, ProductionOutputCapabilityRoute.PreparedBatch);
        VerifyRouteParity(preparedRegistry, prepared, true, ProductionOutputCapabilityRoute.PreparedBatch);
        VerifyRouteParity(registry, exact, true, ProductionOutputCapabilityRoute.ExactCapability);
        VerifyRouteParity(registry, unknown, false, ProductionOutputCapabilityRoute.None);
        VerifyRouteParity(ambiguousRegistry, prepared, false, ProductionOutputCapabilityRoute.None);
        VerifyRouteFailure(registry, mixed, "mixed-prepared-output-capability-route-unsupported");
        int version = mutableHandler.ContractVersion;
        try
        {
            mutableHandler.ContractVersion++;
            VerifyRouteFailure(registry, exact, "output-capability-contract-missing-or-drifted");
            // An unavailable output still ends selection before contract classification.
            VerifyRouteParity(registry, new[] { exact[0], unknown[0] }, false, ProductionOutputCapabilityRoute.None);
        }
        finally { mutableHandler.ContractVersion = version; }
        Debug.Log("PRODUCTION_ROUTE_METADATA_PARITY=PASS; empty; standard; automatic-prepared; multi-exact; unavailable; ambiguous; mixed; drift; unavailable-after-drift");
        MeasureRouteAllocation("prepared", registry, standard);
        MeasureRouteAllocation("multi-exact", registry, exact);
    }

    private static bool TryDescriptorRoute(
        ProductionOutputHandlerRegistry registry,
        IReadOnlyList<ProductionOutputDefinition> physical,
        out ProductionOutputCapabilityRoute route)
    {
        route = ProductionOutputCapabilityRoute.None;
        var descriptors = new ProductionOutputCapabilityDescriptor[physical.Count];
        for (int i = 0; i < physical.Count; i++)
        {
            try { descriptors[i] = registry.CaptureDescriptor(physical[i].OutputLineId, physical[i].ItemId); }
            catch (InvalidOperationException) { return false; }
        }
        route = ProductionPreparedOutputCapabilitySelection.ClassifyPhysicalCapabilities(
            descriptors, registry.CapabilityContracts);
        return true;
    }

    private static void VerifyRouteParity(
        ProductionOutputHandlerRegistry registry,
        IReadOnlyList<ProductionOutputDefinition> physical,
        bool expectedSuccess,
        ProductionOutputCapabilityRoute expectedRoute)
    {
        bool before = TryDescriptorRoute(registry, physical, out ProductionOutputCapabilityRoute beforeRoute);
        bool after = registry.TryClassifyPhysicalOutputs(physical, out ProductionOutputCapabilityRoute afterRoute);
        Require(before == expectedSuccess && after == before
            && beforeRoute == expectedRoute && afterRoute == beforeRoute,
            "Metadata route query changed the descriptor-based result.");
    }

    private static void VerifyRouteFailure(
        ProductionOutputHandlerRegistry registry,
        IReadOnlyList<ProductionOutputDefinition> physical,
        string expected)
    {
        string Failure(Action action)
        {
            try { action(); return string.Empty; }
            catch (InvalidOperationException exception) { return exception.Message; }
        }
        Require(Failure(() => TryDescriptorRoute(registry, physical, out _)) == expected
            && Failure(() => registry.TryClassifyPhysicalOutputs(physical, out _)) == expected,
            "Metadata route query changed the contract failure.");
    }

    private static void MeasureRouteAllocation(
        string id, ProductionOutputHandlerRegistry registry,
        IReadOnlyList<ProductionOutputDefinition> physical)
    {
        const int iterations = 64;
        long calibrationStart = GC.GetAllocatedBytesForCurrentThread();
        var calibration = new byte[4096];
        long calibrationBytes = GC.GetAllocatedBytesForCurrentThread() - calibrationStart;
        GC.KeepAlive(calibration);
        for (int i = 0; i < 8; i++)
        {
            TryDescriptorRoute(registry, physical, out _);
            registry.TryClassifyPhysicalOutputs(physical, out _);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++) TryDescriptorRoute(registry, physical, out _);
        long beforeTicks = System.Diagnostics.Stopwatch.GetTimestamp() - started;
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        bytes = GC.GetAllocatedBytesForCurrentThread();
        started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++) registry.TryClassifyPhysicalOutputs(physical, out _);
        long afterTicks = System.Diagnostics.Stopwatch.GetTimestamp() - started;
        long afterBytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Debug.Log(FormattableString.Invariant($"PRODUCTION_ROUTE_METADATA_COST case={id};iterations={iterations};calibrationBytes={calibrationBytes};beforeBytes={beforeBytes};afterBytes={afterBytes};beforeTicks={beforeTicks};afterTicks={afterTicks};frequency={System.Diagnostics.Stopwatch.Frequency}"));
        if (calibrationBytes < 4096)
        {
            Debug.Log("PRODUCTION_ROUTE_METADATA_ALLOCATION=UNAVAILABLE; known4096ByteAllocationWasNotMeasured; use operational raw Profiler allocation evidence");
            return;
        }
        Require(afterBytes < beforeBytes, "Metadata-only route query did not reduce allocation.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void RequireThrows(Action action, string message)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private class FakeHandler :
        IProductionOutputHandler,
        IIdempotentProductionOutputHandler
    {
        private readonly HashSet<string> itemIds;

        internal FakeHandler(
            string capabilityId,
            IEnumerable<string> itemIds,
            int contractVersion = 1,
            string componentCodecId = "production-output-codec:qa",
            int componentCodecVersion = 1)
        {
            CapabilityId = capabilityId;
            ContractVersion = contractVersion;
            ComponentCodecId = componentCodecId;
            ComponentCodecVersion = componentCodecVersion;
            this.itemIds = new HashSet<string>(
                itemIds ?? Array.Empty<string>(),
                StringComparer.Ordinal);
        }

        public string CapabilityId { get; }
        public int ContractVersion { get; set; }
        public string ComponentCodecId { get; }
        public int ComponentCodecVersion { get; }
        public bool SupportsAutomaticSelection => true;

        public bool CanHandle(string itemId) => itemIds.Contains(itemId);

        public bool TryProduce(
            ProductionOutputContext context,
            out string failureReason)
        {
            failureReason = string.Empty;
            return true;
        }

        public bool TryProduceIdempotent(
            ProductionOutputContext context,
            out DomainFailure failure)
        {
            failure = DomainFailure.None;
            return true;
        }

        public bool TryAcknowledge(
            string commitId,
            out DomainFailure failure)
        {
            failure = DomainFailure.None;
            return true;
        }

        public bool TryCaptureCommittedOutput(
            ProductionOutputContext context,
            out ProductionCommittedOutputSnapshot snapshot,
            out DomainFailure failure)
        {
            snapshot = null;
            failure = new DomainFailure(
                FailureCode.ProductionOutputUnavailable,
                context.CommitId,
                "registry-fixture-has-no-physical-publication");
            return false;
        }
    }

    private sealed class FakePreparedHandler :
        FakeHandler,
        IProductionPreparedOutputParticipantCapability
    {
        internal FakePreparedHandler(
            string capabilityId,
            IEnumerable<string> itemIds)
            : base(capabilityId, itemIds)
        {
        }
    }

    private sealed class FakeStandardCapability :
        IProductionOutputCapability,
        IProductionPreparedOutputParticipantCapability
    {
        private readonly HashSet<string> itemIds;

        internal FakeStandardCapability(IEnumerable<string> itemIds)
        {
            this.itemIds = new HashSet<string>(
                itemIds ?? Array.Empty<string>(),
                StringComparer.Ordinal);
        }

        public string CapabilityId =>
            ProductionOutputCapabilityIds.StandardDefinition;
        public int ContractVersion =>
            ProductionOutputCapabilityIds.StandardDefinitionVersion;
        public string ComponentCodecId =>
            ProductionOutputCapabilityIds.DefinitionOnlyCodec;
        public int ComponentCodecVersion =>
            ProductionOutputCapabilityIds.DefinitionOnlyCodecVersion;
        public bool SupportsAutomaticSelection => true;
        public bool CanHandle(string itemId) => itemIds.Contains(itemId);
    }

    private sealed class NonIdempotentHandler : IProductionOutputHandler
    {
        public string CapabilityId => "production-output:qa-non-idempotent";
        public int ContractVersion => 1;
        public string ComponentCodecId => "production-output-codec:qa";
        public int ComponentCodecVersion => 1;
        public bool SupportsAutomaticSelection => true;

        public bool CanHandle(string itemId) => false;

        public bool TryProduce(
            ProductionOutputContext context,
            out string failureReason)
        {
            failureReason = string.Empty;
            return false;
        }
    }

    private sealed class FakeDeclaredCapability : IProductionOutputCapability
    {
        private readonly HashSet<string> itemIds;

        internal FakeDeclaredCapability(
            string capabilityId,
            IEnumerable<string> itemIds)
        {
            CapabilityId = capabilityId;
            this.itemIds = new HashSet<string>(
                itemIds ?? Array.Empty<string>(),
                StringComparer.Ordinal);
        }

        public string CapabilityId { get; }
        public int ContractVersion => 1;
        public string ComponentCodecId => "production-output-codec:qa-declared";
        public int ComponentCodecVersion => 1;
        public bool SupportsAutomaticSelection => false;
        public bool CanHandle(string itemId) => itemIds.Contains(itemId);
    }

    private sealed class FakeAutomaticPreparedCapability :
        IProductionOutputCapability,
        IProductionPreparedOutputParticipantCapability
    {
        private readonly HashSet<string> itemIds;

        internal FakeAutomaticPreparedCapability(
            string capabilityId,
            string componentCodecId,
            IEnumerable<string> itemIds)
        {
            CapabilityId = capabilityId;
            ComponentCodecId = componentCodecId;
            this.itemIds = new HashSet<string>(
                itemIds ?? Array.Empty<string>(),
                StringComparer.Ordinal);
        }

        public string CapabilityId { get; }
        public int ContractVersion => 1;
        public string ComponentCodecId { get; }
        public int ComponentCodecVersion => 1;
        public bool SupportsAutomaticSelection => true;
        public bool CanHandle(string itemId) => itemIds.Contains(itemId);
    }
}
