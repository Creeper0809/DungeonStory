#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public static class FluidFacilityInputOwnerDebugContract
{
    public static string VerifyOwnerScopedManualQuery()
    {
        Verify();
        var host = new GameObject("fluid-owner-query-fixture");
        var otherHost = new GameObject("fluid-owner-query-other");
        host.SetActive(false);
        otherHost.SetActive(false);
        var data = ScriptableObject.CreateInstance<BuildingSO>();
        try
        {
            data.id = 9241;
            data.objectName = "Fluid owner query fixture";
            var abilities = new BuildingAbilityCollection();
            abilities.Add(new BuildingWaterFixtureAbility { cleanWaterPerUse = 2f, allowsManualWaterFallback = true });
            abilities.Add(new BuildingWaterContainerTransferAbility { waterPerBatch = 3f });
            abilities.Add(new BuildingProcessFluidAbility { cleanWaterPerCycle = 4f,
                allowsManualWaterFallback = true, workTypeIds = new[] { BuiltInWorkTypeIds.Craft.Value } });
            data.ReplaceAbilities(abilities);
            BuildableObject Create(GameObject root, string id, Vector2Int position)
            {
                var building = root.AddComponent<BuildableObject>();
                building.ConstructPersistentIdentity(new GuidPersistentIdGenerator());
                building.RestorePersistentIdentity(new BuildingInstanceId(id));
                typeof(BuildableObject).GetProperty(nameof(BuildableObject.BuildingData)).SetValue(building, data);
                typeof(BuildableObject).GetProperty(nameof(BuildableObject.centerPos)).SetValue(building, position);
                return building;
            }
            var building = Create(host, "building:fluid-owner-query", new Vector2Int(3, 0));
            var other = Create(otherHost, "building:fluid-owner-query-other", new Vector2Int(4, 0));
            string nodeId = IndustrialInfrastructureIdentity.GetNodeId(building);
            var topology = new IndustrialTopologySnapshot();
            topology.Nodes.Add(nodeId, new IndustrialNodeDescriptor { NodeId = nodeId, Building = building });
            string[] destinations = { "plumbing:manual-water:" + nodeId,
                "plumbing:water-transfer:" + nodeId,
                "plumbing:process-water:" + nodeId + ":" + BuiltInWorkTypeIds.Craft.Value };
            var cases = new List<object>();
            foreach (bool scoped in new[] { false, true })
            {
                var claims = new ClaimQuery(Array.Empty<FacilityBufferDestinationClaim>());
                var profiles = new CapacityQuery(Array.Empty<FacilityBufferCapacityProfile>());
                var events = new List<string>();
                IFacilityBufferDestinationClaimAuthorityQuery claimPort = scoped ? claims : new LegacyClaimQuery(claims);
                IFacilityBufferMassCapacityAuthorityQuery profilePort = scoped ? profiles : new LegacyCapacityQuery(profiles);
                var owner = new FluidFacilityInputOwnerAuthority(new MassQuery(), claimPort, profilePort,
                    new Lifecycle(claims, profiles, events), new Releases(events));
                claims.FailGlobalCapture = profiles.FailGlobalCapture = scoped;
                Require(!owner.TryValidateManualDestination(building, destinations[0], 1f, out _)
                    && events.Count == 0, "Unprepared validation created destination authorities.");
                Require(owner.TryReconcile(topology, out string failure), failure);
                foreach (string destination in destinations)
                {
                    Require(owner.TryEnsureManualDestination(building, destination, 1f, out failure), failure);
                    Require(owner.TryValidateManualDestination(building, destination, 1f, out failure), failure);
                    Require(!owner.TryEnsureManualDestination(other, destination, 1f, out failure)
                        && failure.StartsWith("fluid-input-owner-pair-missing-or-mismatched:", StringComparison.Ordinal),
                        "Foreign fixture was accepted by manual authority.");
                    Require(!owner.TryValidateManualDestination(other, destination, 1f, out failure),
                        "Direct validation accepted a foreign facility.");
                }
                Require(!owner.TryEnsureManualDestination(building, "plumbing:manual-water:missing", 1f, out failure),
                    "Missing manual destination was accepted.");
                Require(!owner.TryEnsureManualDestination(building, destinations[0], float.NaN, out failure)
                    && failure == "fluid-input-owner-ensure-invalid", "Invalid requested quantity changed.");
                Require(!owner.TryValidateManualDestination(building, destinations[0], float.NaN, out failure),
                    "Direct validation accepted invalid quantity.");
                int profileIndex = profiles.Values.FindIndex(value => value.DestinationId == destinations[0]);
                var expectedProfile = profiles.Values[profileIndex];
                int eventCount = events.Count;
                profiles.Values.RemoveAt(profileIndex);
                Require(!owner.TryValidateManualDestination(building, destinations[0], 1f, out failure)
                    && events.Count == eventCount, "Missing capacity was accepted or silently repaired.");
                Require(!owner.TryEnsureManualDestination(building, destinations[0], 1f, out failure)
                    && failure.StartsWith("fluid-input-owner-pair-set-torn:", StringComparison.Ordinal),
                    "Full reconciliation hid a torn claim/profile pair.");
                profiles.Values.Insert(profileIndex, new FacilityBufferCapacityProfile(expectedProfile.DestinationId,
                    expectedProfile.DropPosition + Vector2Int.right, expectedProfile.OwnerDomain,
                    expectedProfile.OwnerOperationId, expectedProfile.OwnerFacilityId,
                    new PhysicalMassGrams(expectedProfile.MaxMassGrams), expectedProfile.CapacityRevision));
                Require(!owner.TryValidateManualDestination(building, destinations[0], 1f, out failure),
                    "Direct validation accepted a mismatched profile position.");
                profiles.Values[profileIndex] = expectedProfile;
                Require(owner.TryValidateManualDestination(building, destinations[0], 1f, out failure), failure);
                Require(claims.Values.Count == 3 && profiles.Values.Count == 3
                    && claims.Values.Count(value => value.OwnerDomain == FluidFacilityInputOwnerProjectionAuthority.FluidOwnerDomain) == 2,
                    "Owner scope removed another fluid domain.");
                Require(!scoped || claims.GlobalCaptures == 0 && profiles.GlobalCaptures == 0,
                    "Scoped manual query still captured the entire registry.");
                Require(scoped || claims.GlobalCaptures > 0 && profiles.GlobalCaptures > 0,
                    "Legacy provider path was not exercised.");

                double Measure(bool direct)
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    for (int call = 0; call < 32; call++)
                        foreach (string destination in destinations)
                            Require(direct
                                ? owner.TryValidateManualDestination(building, destination, 1f, out failure)
                                : owner.TryEnsureManualDestination(building, destination, 1f, out failure), failure);
                    timer.Stop();
                    return timer.Elapsed.TotalMilliseconds;
                }
                for (int warm = 0; warm < 2; warm++) { Measure(false); Measure(true); }
                var pairs = new List<object>();
                for (int pair = 0; pair < 6; pair++)
                {
                    double before, after;
                    if ((pair & 1) == 0) { before = Measure(false); after = Measure(true); }
                    else { after = Measure(true); before = Measure(false); }
                    pairs.Add(new { beforeMs = before, afterMs = after });
                }
                cases.Add(new { scoped, validDestinations = destinations.Length, foreignFacilityRejected = true,
                    missingRejected = true, invalidQuantityRejected = true, pairedOwnersRetained = true,
                    directMissingAndMismatchedCapacityRejected = true, callsPerSample = 96, pairs,
                    globalClaimCaptures = claims.GlobalCaptures, globalProfileCaptures = profiles.GlobalCaptures });
            }
            return Newtonsoft.Json.JsonConvert.SerializeObject(new { passed = true, cases,
                existingReleaseBeforeReplacementPassed = true,
                scope = "Manual/transfer/process lookup with owner-scoped and legacy providers. Full reconciliation versus direct validation after prior reconciliation; both timing paths already omit the unused projection hash. Controlled CPU comparison, not whole-frame or allocation measurement. Release-before-replacement and current ownership/position/capacity failures retained." },
                Newtonsoft.Json.Formatting.Indented);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(otherHost);
            UnityEngine.Object.DestroyImmediate(data);
        }
    }

    private sealed class LegacyClaimQuery : IFacilityBufferDestinationClaimAuthorityQuery
    {
        private readonly ClaimQuery inner;
        internal LegacyClaimQuery(ClaimQuery inner) { this.inner = inner; }
        public bool TryGetAuthorityClaim(string id, Vector2Int position, out FacilityBufferDestinationClaim claim) =>
            inner.TryGetAuthorityClaim(id, position, out claim);
        public IReadOnlyList<FacilityBufferDestinationClaim> CaptureAuthorityClaims() => inner.CaptureAuthorityClaims();
    }

    private sealed class LegacyCapacityQuery : IFacilityBufferMassCapacityAuthorityQuery
    {
        private readonly CapacityQuery inner;
        internal LegacyCapacityQuery(CapacityQuery inner) { this.inner = inner; }
        public IReadOnlyList<FacilityBufferCapacityProfile> CaptureAuthorityProfiles() => inner.CaptureAuthorityProfiles();
    }

    public static void Verify()
    {
        var descriptors = new[]
        {
            new FluidFacilityInputOwnerDescriptor(
                FluidFacilityInputOwnerProjectionAuthority.FluidOwnerDomain,
                "plumbing:manual-water:fixture:test",
                "manual-water-input-owner:fixture:test",
                "fixture:test",
                new Vector2Int(3, 4),
                FacilityBufferDestinationAnchorKind.LiveBuilding,
                2,
                500L,
                17L),
            new FluidFacilityInputOwnerDescriptor(
                FluidFacilityInputOwnerProjectionAuthority.ProcessFluidOwnerDomain,
                "plumbing:process-water:facility:test:work:craft",
                "process-fluid-input-owner:facility:test:work:craft",
                "facility:test",
                new Vector2Int(5, 6),
                FacilityBufferDestinationAnchorKind.LiveFacility,
                3,
                500L,
                17L)
        };
        FluidFacilityInputOwnerProjection fluid =
            FluidFacilityInputOwnerProjectionAuthority.Build(
                FluidFacilityInputOwnerProjectionAuthority.FluidOwnerDomain,
                descriptors);
        FluidFacilityInputOwnerProjection process =
            FluidFacilityInputOwnerProjectionAuthority.Build(
                FluidFacilityInputOwnerProjectionAuthority.ProcessFluidOwnerDomain,
                descriptors);
        Require(fluid.Claims.Count == 1
                && fluid.Claims[0].AnchorKind
                    == FacilityBufferDestinationAnchorKind.LiveBuilding
                && fluid.Claims[0].AdmissionPolicy
                    == FacilityBufferDestinationAdmissionPolicy.ExactGramRequired
                && fluid.Profiles[0].MaxMassGrams == 1000L
                && fluid.MassAuthorityRevision == 17L
                && fluid.OwnerDomain == FluidFacilityInputOwnerProjectionAuthority.FluidOwnerDomain,
            "fluid owner did not project exact positive-gram authority");
        Require(process.Claims.Count == 1
                && process.Claims[0].AnchorKind
                    == FacilityBufferDestinationAnchorKind.LiveFacility
                && process.Profiles[0].MaxMassGrams == 1500L
                && process.OwnerDomain == FluidFacilityInputOwnerProjectionAuthority.ProcessFluidOwnerDomain,
            "process-fluid owner did not project exact positive-gram authority");

        var events = new List<string>();
        var claimQuery = new ClaimQuery(fluid.Claims);
        var capacityQuery = new CapacityQuery(fluid.Profiles);
        var lifecycle = new Lifecycle(
            claimQuery, capacityQuery, events);
        var releases = new Releases(events);
        var owner = new FluidFacilityInputOwnerAuthority(
            new MassQuery(),
            claimQuery,
            capacityQuery,
            lifecycle,
            releases);
        bool reconciled = owner.TryReconcile(new IndustrialTopologySnapshot(), out string failureReason);
        int releasedAt = events.IndexOf("release:plumbing:manual-water:fixture:test");
        int replacedAt = events.IndexOf("replace:infrastructure.fluid");
        Require(reconciled && failureReason.Length == 0
                && releasedAt >= 0 && replacedAt > releasedAt
                && claimQuery.Values.Count == 0 && capacityQuery.Values.Count == 0,
            "fluid owner did not release carried-aware custody before paired revoke: "
                + failureReason + ":" + string.Join(",", events));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class ClaimQuery :
        IFacilityBufferDestinationClaimAuthorityQuery
    {
        internal ClaimQuery(IEnumerable<FacilityBufferDestinationClaim> values) =>
            Values = values.ToList();
        internal List<FacilityBufferDestinationClaim> Values { get; }
        public bool TryGetAuthorityClaim(
            string destinationId,
            Vector2Int dropPosition,
            out FacilityBufferDestinationClaim claim)
        {
            claim = Values.SingleOrDefault(value =>
                value.DestinationId == destinationId
                && value.DropPosition == dropPosition);
            return claim != null;
        }
        internal int GlobalCaptures;
        internal bool FailGlobalCapture;
        public IReadOnlyList<FacilityBufferDestinationClaim> CaptureAuthorityClaims()
        {
            GlobalCaptures++;
            if (FailGlobalCapture) throw new InvalidOperationException("qa:unexpected-full-claim-capture");
            return Values.ToArray();
        }
        public IReadOnlyList<FacilityBufferDestinationClaim> CaptureAuthorityClaims(string ownerDomain) =>
            Values.Where(value => value.OwnerDomain == ownerDomain)
                .OrderBy(value => value.DestinationId, StringComparer.Ordinal).ToArray();
    }

    private sealed class CapacityQuery :
        IFacilityBufferMassCapacityAuthorityQuery
    {
        internal CapacityQuery(IEnumerable<FacilityBufferCapacityProfile> values) =>
            Values = values.ToList();
        internal List<FacilityBufferCapacityProfile> Values { get; }
        internal int GlobalCaptures;
        internal bool FailGlobalCapture;
        public IReadOnlyList<FacilityBufferCapacityProfile> CaptureAuthorityProfiles()
        {
            GlobalCaptures++;
            if (FailGlobalCapture) throw new InvalidOperationException("qa:unexpected-full-profile-capture");
            return Values.ToArray();
        }
        public IReadOnlyList<FacilityBufferCapacityProfile> CaptureAuthorityProfiles(string ownerDomain) =>
            Values.Where(value => value.OwnerDomain == ownerDomain)
                .OrderBy(value => value.DestinationId, StringComparer.Ordinal).ToArray();
    }

    private sealed class Lifecycle :
        IFacilityBufferDestinationLifecycleCommand
    {
        private readonly ClaimQuery claims;
        private readonly CapacityQuery profiles;
        private readonly List<string> events;
        internal Lifecycle(
            ClaimQuery claims,
            CapacityQuery profiles,
            List<string> events)
        {
            this.claims = claims;
            this.profiles = profiles;
            this.events = events;
        }
        public bool TryReplaceOwnedAuthorities(
            string ownerDomain,
            IReadOnlyList<FacilityBufferDestinationClaim> desiredClaims,
            IReadOnlyList<FacilityBufferCapacityProfile> desiredProfiles,
            out string failureReason)
        {
            events.Add("replace:" + ownerDomain);
            claims.Values.RemoveAll(value => value.OwnerDomain == ownerDomain);
            profiles.Values.RemoveAll(value => value.OwnerDomain == ownerDomain);
            claims.Values.AddRange(desiredClaims);
            profiles.Values.AddRange(desiredProfiles);
            failureReason = string.Empty;
            return true;
        }
    }

    private sealed class Releases : IFacilityBufferDestinationReleaseService
    {
        private readonly List<string> events;
        internal Releases(List<string> events) => this.events = events;
        public bool TryReleaseAtOwnerPosition(
            string destinationId,
            Vector2Int ownerPosition,
            string reason,
            out int releasedQuantity,
            out string failureReason)
        {
            events.Add("release:" + destinationId);
            releasedQuantity = 1;
            failureReason = string.Empty;
            return true;
        }
    }

    private sealed class MassQuery : IPhysicalItemMassQuery
    {
        public long AuthorityRevision => 17L;
        public PhysicalMassGrams GetDefinitionUnitMass(ItemDefinitionId itemId) =>
            new(500L);
        public PhysicalMassGrams GetPreparedStackUnitMass(
            PhysicalItemMassSubject subject) => new(500L);
        public PhysicalMassGrams GetStackUnitMass(
            ItemDefinitionId itemId,
            PhysicalItemMassSubject subject) => new(500L);
        public PhysicalMassGrams GetStackTotalMass(
            PhysicalItemLotSnapshot lot) => new(500L);
        public PhysicalMassGrams GetQuantityMass(
            ItemDefinitionId itemId,
            PhysicalItemMassSubject subject,
            int quantity) => new(checked(500L * quantity));
    }
}
#endif
