#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VContainer;
using Object = UnityEngine.Object;

/// <summary>Play-mode lifetime checks. The batch owner controls execution and frame advancement.</summary>
public static class ProductionLinkMaterialLifetimeVerifier
{
    private const string RootName = "ProductionWorkshopConnections";
    private const string MaterialName = "ProductionWorkshopConnectionMaterial";

    /// <summary>
    /// Borrows scene contexts and owns only its detached buildings, definitions and test containers.
    /// Workshop links and building initialization ports are controlled; no world registration occurs.
    /// This verifies renderer/DI lifetime, not workshop selection, scene unload or GPU rendering.
    /// </summary>
    public static IEnumerator VerifyControlled(
        ProductionPanelOrderContext orders,
        ProductionPanelFacilityContext facility,
        ProductionPanelEnvironmentContext surroundings,
        ProgressionSceneRuntimeReferences progression,
        Action<string> onCompleted = null)
    {
        Require(Application.isPlaying, "U18 verification requires Play mode and real frame advancement.");
        Require(orders != null && facility != null && surroundings != null && progression != null,
            "Initialized scene contexts and progression references are required.");
        GameObject fixture = new GameObject("U18 Controlled Workshop Fixture");
        fixture.SetActive(false);
        List<BuildingSO> definitions = new();
        IEnumerator checks = null;
        string result = null;
        try
        {
            FixtureBuildingPorts ports = new();
            BuildableObject workstation = CreateBuilding(fixture.transform, definitions, ports, 0, true);
            BuildableObject firstSupport = CreateBuilding(fixture.transform, definitions, ports, 1, false);
            BuildableObject secondSupport = CreateBuilding(fixture.transform, definitions, ports, 2, false);
            ControlledWorkshops workshops = new(workstation, firstSupport, secondSupport);
            ProductionPanelFacilityContext controlledFacility = new(workshops, progression, facility.Power);
            checks = Verify(orders, controlledFacility, surroundings, workstation, value => result = value);
            while (checks.MoveNext())
                yield return checks.Current;
        }
        finally
        {
            try { (checks as IDisposable)?.Dispose(); }
            finally
            {
                Object.Destroy(fixture);
                foreach (BuildingSO definition in definitions)
                    if (definition != null) Object.Destroy(definition);
            }
        }
        yield return null;
        Require(fixture == null && definitions.All(value => value == null),
            "Controlled fixture objects survived their cleanup frame.");
        Require(result != null, "The material lifetime checks did not complete.");
        onCompleted?.Invoke(result + "; controlled workshop links/building ports; "
            + "no workshop-domain, scene-unload, or GPU claim");
    }

    /// <summary>
    /// Requires a stable workstation with at least two valid links. Contexts and world buildings are
    /// borrowed. Do not operate other production link UI while this coroutine advances frames.
    /// </summary>
    public static IEnumerator Verify(
        ProductionPanelOrderContext orders,
        ProductionPanelFacilityContext facility,
        ProductionPanelEnvironmentContext surroundings,
        BuildableObject workstation,
        Action<string> onCompleted = null)
    {
        Require(Application.isPlaying, "U18 verification requires Play mode.");
        Require(orders != null && facility != null && surroundings != null,
            "Initialized production panel contexts are required.");
        Require(workstation != null && workstation.BuildingData != null
                && workstation.BuildingData.GetProductionWorkstationAbility() != null,
            "A workstation definition with its production ability is required.");
        IReadOnlyList<ProductionSupportLinkSnapshot> links = facility.Workshops.GetLinks(workstation);
        Require(links != null && links.Count(IsValidLink) >= 2,
            "At least two live workshop links are required; an empty fixture cannot pass U18.");

        IObjectResolver activeOwner = null;
        IObjectResolver hiddenOwner = null;
        List<LinkCapture> captures = new();
        try
        {
            activeOwner = CreateOwner(orders, facility, surroundings);
            IProductionBuildingPanelPresenter active = activeOwner.Resolve<IProductionBuildingPanelPresenter>();
            Require(ReferenceEquals(active, activeOwner.Resolve<IProductionBuildingPanelPresenter>()),
                "The fixture did not resolve a singleton presenter.");
            active.ClearWorldLinks();
            LinkCapture first = ShowAndCapture(active, workstation, links, captures);
            active.ClearWorldLinks();
            yield return null;
            RequireDestroyedView(first);
            Require(first.Material != null && first.Shader != null,
                "Clear destroyed the reusable owned Material or its borrowed shader.");

            LinkCapture reused = ShowAndCapture(active, workstation, links, captures);
            Require(reused.MaterialId == first.MaterialId, "Show after Clear created a second Material.");
            activeOwner.Dispose();
            yield return null;
            RequireDestroyedView(reused);
            Require(first.Material == null && reused.Material == null && first.Shader != null,
                "Active owner disposal did not destroy its Material or destroyed the borrowed shader.");
            VerifyLateCalls(active, workstation);
            activeOwner.Dispose();

            hiddenOwner = CreateOwner(orders, facility, surroundings);
            IProductionBuildingPanelPresenter hidden = hiddenOwner.Resolve<IProductionBuildingPanelPresenter>();
            LinkCapture hiddenView = ShowAndCapture(hidden, workstation, links, captures);
            Require(hiddenView.MaterialId != first.MaterialId, "A new owner reused the disposed Material.");
            hidden.ClearWorldLinks();
            yield return null;
            RequireDestroyedView(hiddenView);
            Require(hiddenView.Material != null, "Hidden owner lost its reusable Material before disposal.");
            hiddenOwner.Dispose();
            yield return null;
            Require(hiddenView.Material == null && hiddenView.Shader != null,
                "Hidden owner disposal did not release its Material or destroyed the borrowed shader.");
            VerifyLateCalls(hidden, workstation);
            hiddenOwner.Dispose();
            yield return null;
            Require(captures.All(value => value.Root == null && value.Material == null),
                "A captured owner resource survived disposal.");
            onCompleted?.Invoke($"U18: {links.Count(IsValidLink)} observed shared-material links; "
                + $"Material IDs {first.MaterialId}/{hiddenView.MaterialId}; "
                + "Clear reuse; active/hidden container disposal; double disposal; late Clear/Show; "
                + "destroyed captured instances after frames; GPU rendering unmeasured");
        }
        finally
        {
            try { activeOwner?.Dispose(); }
            finally
            {
                try { hiddenOwner?.Dispose(); }
                finally
                {
                    // Also clean up after an assertion against a broken implementation. Never destroy
                    // borrowed/persistent materials or any pre-existing link root.
                    HashSet<int> releasedMaterials = new();
                    foreach (LinkCapture capture in captures)
                    {
                        if (capture.Root != null) Object.Destroy(capture.Root);
                        foreach (Material material in capture.OwnedMaterials)
                            if (material != null && releasedMaterials.Add(material.GetInstanceID()))
                                Object.Destroy(material);
                    }
                }
            }
        }
    }

    private static IObjectResolver CreateOwner(
        ProductionPanelOrderContext orders,
        ProductionPanelFacilityContext facility,
        ProductionPanelEnvironmentContext surroundings)
    {
        ContainerBuilder builder = new();
        builder.RegisterInstance(orders);
        builder.RegisterInstance(facility);
        builder.RegisterInstance(surroundings);
        builder.Register<ProductionBuildingPanelPresenter>(Lifetime.Singleton)
            .As<IProductionBuildingPanelPresenter>();
        return builder.Build();
    }

    private static LinkCapture ShowAndCapture(
        IProductionBuildingPanelPresenter presenter,
        BuildableObject workstation,
        IReadOnlyList<ProductionSupportLinkSnapshot> links,
        ICollection<LinkCapture> captures)
    {
        HashSet<int> rootsBefore = RootIds();
        HashSet<int> materialsBefore = MaterialIds();
        presenter.ShowWorldLinks(workstation);
        GameObject[] newRoots = LinkRoots().Where(value => !rootsBefore.Contains(value.GetInstanceID())).ToArray();
        foreach (GameObject root in newRoots)
            captures.Add(new LinkCapture(root, materialsBefore));
        Require(newRoots.Length == 1, "Show did not create exactly one owned link root.");
        LinkCapture capture = captures.Last();
        Require(capture.Lines.Length == links.Count(IsValidLink) && capture.Lines.Length >= 2,
            "The fixture did not actually create its two or more valid connection lines.");
        Require(capture.Material != null && capture.Shader != null,
            "No Material/shader was created. Shader unavailability cannot pass this fixture.");
        Require(capture.Material.name == MaterialName && !EditorUtility.IsPersistent(capture.Material),
            "The connection Material must be the renderer's runtime instance, not a project asset.");
        for (int index = 0; index < links.Count; index++)
        {
            ProductionSupportLinkSnapshot link = links[index];
            if (!IsValidLink(link)) continue;
            LineRenderer line = capture.Lines.Single(value => value.name == "Connection_" + index);
            Require(line.sharedMaterial == capture.Material, "Connection lines do not share their owner's Material.");
            Vector3 start = link.Workstation.transform.position;
            Vector3 end = link.Support.transform.position;
            start.z = end.z = -0.5f;
            // LineRenderer round-trips its gradient through Color32. play-r6
            // records the native readback; compare that representation explicitly.
            Color expectedStart = (Color)(Color32)new Color(0.96f, 0.72f, 0.22f, 0.9f);
            Color expectedEnd = (Color)(Color32)new Color(0.4f, 0.85f, 0.95f, 0.9f);
            Require(line.useWorldSpace && line.positionCount == 2
                    && line.GetPosition(0) == start && line.GetPosition(1) == end
                    && Mathf.Approximately(line.startWidth, 0.07f) && Mathf.Approximately(line.endWidth, 0.07f)
                    && line.numCapVertices == 3 && line.sortingOrder == 60
                    && line.startColor == expectedStart
                    && line.endColor == expectedEnd,
                $"Connection geometry or presentation changed: world={line.useWorldSpace}; count={line.positionCount}; "
                + $"start={line.GetPosition(0)}/{start}; end={line.GetPosition(1)}/{end}; "
                + $"width={line.startWidth:R}/{line.endWidth:R}; caps={line.numCapVertices}; sorting={line.sortingOrder}; "
                + $"colors={line.startColor}/{line.endColor}; expected={expectedStart}/{expectedEnd}");
        }
        return capture;
    }

    private static void VerifyLateCalls(IProductionBuildingPanelPresenter presenter, BuildableObject workstation)
    {
        Require(presenter is IDisposable, "The concrete presenter must expose IDisposable to its container.");
        HashSet<int> rootsBefore = RootIds();
        HashSet<int> materialsBefore = MaterialIds();
        ((IDisposable)presenter).Dispose();
        ((IDisposable)presenter).Dispose();
        presenter.ClearWorldLinks();
        presenter.ClearWorldLinks();
        bool rejected = false;
        try { presenter.ShowWorldLinks(workstation); }
        catch (ObjectDisposedException) { rejected = true; }
        Require(rejected, "Show after owner disposal must reject use instead of recreating resources.");
        Require(rootsBefore.SetEquals(RootIds()) && materialsBefore.SetEquals(MaterialIds()),
            "Late calls created or removed a link root/Material.");
    }

    private static void RequireDestroyedView(LinkCapture capture) =>
        Require(capture.Root == null && capture.Lines.All(value => value == null),
            "Captured link root/lines survived a cleanup frame.");

    private static bool IsValidLink(ProductionSupportLinkSnapshot link) =>
        link?.Workstation != null && link.Support != null;

    private static GameObject[] LinkRoots() => Object.FindObjectsByType<Transform>(
            FindObjectsInactive.Include, FindObjectsSortMode.None)
        .Where(value => value.parent == null && value.name == RootName)
        .Select(value => value.gameObject).ToArray();

    private static HashSet<int> RootIds() => new(LinkRoots().Select(value => value.GetInstanceID()));
    private static HashSet<int> MaterialIds() => new(Resources.FindObjectsOfTypeAll<Material>()
        .Select(value => value.GetInstanceID()));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class LinkCapture
    {
        public readonly GameObject Root;
        public readonly LineRenderer[] Lines;
        public readonly Material Material;
        public readonly Shader Shader;
        public readonly int MaterialId;
        public readonly Material[] OwnedMaterials;

        public LinkCapture(GameObject root, HashSet<int> materialsBefore)
        {
            Root = root;
            Lines = root.GetComponentsInChildren<LineRenderer>(true);
            Material = Lines.Length > 0 ? Lines[0].sharedMaterial : null;
            Shader = Material != null ? Material.shader : null;
            MaterialId = Material != null ? Material.GetInstanceID() : 0;
            OwnedMaterials = Lines.Select(value => value.sharedMaterial)
                .Where(value => value != null && !materialsBefore.Contains(value.GetInstanceID())
                    && !EditorUtility.IsPersistent(value))
                .Distinct().ToArray();
        }
    }

    private static BuildableObject CreateBuilding(
        Transform parent, ICollection<BuildingSO> definitions, FixtureBuildingPorts ports, int index, bool workstation)
    {
        BuildingSO definition = ScriptableObject.CreateInstance<BuildingSO>();
        definitions.Add(definition);
        definition.name = "U18 Controlled Definition " + index;
        definition.id = 99180 + index;
        definition.width = definition.height = 1;
        definition.category = BuildingCategory.Production;
        if (workstation)
        {
            BuildingAbilityCollection abilities = new();
            abilities.Add(new BuildingProductionWorkstationAbility
            {
                workstationTag = "workstation:u18-controlled",
                lanePolicy = ProductionWorkstationLanePolicy.ManualWithDetachedBatchProcessors,
                manualWorkLaneCount = 1,
                automaticWorkLaneCount = 0
            });
            definition.ReplaceAbilities(abilities);
        }
        GameObject item = new GameObject("U18 Controlled Building " + index);
        item.transform.SetParent(parent, false);
        item.transform.position = new Vector3(index * 2f, index, 0f);
        BuildableObject building = item.AddComponent<BuildableObject>();
        building.PrepareForDetachedRestore();
        building.RestorePersistentIdentity((BuildingInstanceId)("building:u18-controlled:" + index));
        building.ConstructBuildableObject(ports, ports, ports,
            combatEquipmentRuntime: null, worldRegistry: null, worldItemStackRuntime: null,
            abilityRuntimeDispatcher: ports, gameClock: null, paidFacilityContracts: null, evolutionState: ports);
        building.Initialization(definition, new Vector2Int(index * 2, index));
        return building;
    }

    private sealed class ControlledWorkshops : IProductionWorkshopRuntime
    {
        private readonly BuildableObject workstation;
        private readonly IReadOnlyList<ProductionSupportLinkSnapshot> links;
        public int Version => 1;

        public ControlledWorkshops(BuildableObject workstation, BuildableObject first, BuildableObject second)
        {
            this.workstation = workstation;
            links = Array.AsReadOnly(new[]
            {
                new ProductionSupportLinkSnapshot(workstation, first, "workstation:u18-controlled", "u18:first", Array.Empty<string>()),
                new ProductionSupportLinkSnapshot(workstation, second, "workstation:u18-controlled", "u18:second", Array.Empty<string>())
            });
        }

        public IReadOnlyList<ProductionSupportLinkSnapshot> GetLinks(BuildableObject value) =>
            value == workstation ? links : Array.Empty<ProductionSupportLinkSnapshot>();

        public bool TryGetLinkForSupport(BuildableObject support, out ProductionSupportLinkSnapshot link)
        {
            link = links.FirstOrDefault(value => value.Support == support);
            return link != null;
        }

        public bool HasRequiredSupports(BuildableObject value, IReadOnlyList<string> required, out string failure) =>
            throw new NotSupportedException("U18 fixture does not execute production eligibility.");

        public bool TryResolveSupport(BuildableObject value, string tag, ProductionSupportKind? kind,
            out BuildableObject support, out BuildingProductionSupportAbility ability) =>
            throw new NotSupportedException("U18 fixture does not execute production support selection.");
    }

    // Public initialization requires these ports; the renderer only reads definition and transform.
    // Keep local initialization independent of all scene registries, work and evolution services.
    private sealed class FixtureBuildingPorts : IBuildingResearchWorkPort, IBuildingFacilityStateChangePort,
        IBuildingRoomPolicyPort, IBuildingAbilityRuntimeDispatcher, IBuildingEvolutionStatePort
    {
        public void MarkDynamicStateDirty() { }
        public void EnsureInitialized(IBuildingWorldEntryPort facility) { }
        public IReadOnlyList<object> BindRuntimeAbilities(IReadOnlyList<BuildingAbility> definitions) => Array.Empty<object>();
        public bool HasResearchWorkFor(IBuildingWorldEntryPort facility) => throw new NotSupportedException();
        public bool IsFacilityRoleAvailable(IBuildingWorldEntryPort building, FacilityRole role, out string reason) =>
            throw new NotSupportedException();
        public float GetRoomUtilityScore(IBuildingWorldEntryPort building, FacilityRole role) => throw new NotSupportedException();
        public int GetEffectiveCapacity(IBuildingWorldEntryPort building) => throw new NotSupportedException();
        public BuildingRoomOperationalSnapshot GetOperationalProfile(IBuildingWorldEntryPort building) => throw new NotSupportedException();
        public int ApplyWorkCompleted(IBuildingVisitorPort actor, BuildableObject building, WorkTypeId work, float amount) =>
            throw new NotSupportedException();
    }
}
#endif
