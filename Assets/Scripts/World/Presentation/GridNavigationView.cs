using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    // A temporary moving point, independent of the old game's resident/AI controllers.
    public sealed class GridNavigationView : MonoBehaviour
    {
        [SerializeField] private GridWorldBehaviour host;
        [SerializeField] private Material routeMaterial;
        [SerializeField] private Material pointMaterial;
        private TraversalPolicy policy = new TraversalPolicy();
        private GameObject pointObject, routeObject;
        private Mesh pointMesh;
        private LineRenderer line;
        private MeshRenderer pointRenderer;
        private PathResult route;
        private int stepIndex;
        private double stepElapsed, stepDuration;
        public CellCoord? CurrentCell { get; private set; }
        public string Status { get; private set; } = "Place a mover first";
        public bool IsMoving => route != null && stepIndex < route.Steps.Count;
        public PathResult Route => route;

        //////////////////////////////
        // Unity 수명 영역
        //////////////////////////////
        private void Start() => EnsureDrawing();

        private void EnsureDrawing()
        {
            if (line != null) return;
            if (host == null || routeMaterial == null || pointMaterial == null) throw new InvalidOperationException("Navigation view configuration is incomplete.");
            pointObject = new GameObject("Sandbox Mover", typeof(MeshFilter), typeof(MeshRenderer));
            pointObject.transform.SetParent(transform, false);
            pointMesh = new Mesh { name = "World Grid Mover" };
            pointMesh.vertices = new[] { new Vector3(-.18f, -.18f), new Vector3(.18f, -.18f), new Vector3(.18f, .18f), new Vector3(-.18f, .18f) };
            pointMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 }; pointMesh.RecalculateBounds();
            pointObject.GetComponent<MeshFilter>().sharedMesh = pointMesh;
            var renderer = pointObject.GetComponent<MeshRenderer>(); pointRenderer=renderer; renderer.sharedMaterial = pointMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            pointObject.SetActive(false);
            routeObject = new GameObject("Sandbox Route", typeof(LineRenderer)); routeObject.transform.SetParent(transform, false);
            routeObject.SetActive(isActiveAndEnabled);
            line = routeObject.GetComponent<LineRenderer>(); line.sharedMaterial = routeMaterial; line.widthMultiplier = .055f;
            line.useWorldSpace = true; line.positionCount = 0; line.shadowCastingMode = ShadowCastingMode.Off;
        }
        public SavedMover CaptureCheckpoint()
        {
            return new SavedMover { hasCell = CurrentCell.HasValue, cell = new SavedCell(CurrentCell ?? default), policy = SavedTraversalPolicy.Capture(policy),
                hasGoal = IsMoving, goal = new SavedCell(IsMoving ? route.Steps[route.Steps.Count - 1].To : default) };
        }

        internal void ResetBinding()
        {
            policy = new TraversalPolicy();
            route = null; stepIndex = 0; stepElapsed = stepDuration = 0;
            CurrentCell = null; Status = "Place a mover first";
            if (line != null) line.positionCount = 0;
            if (pointObject != null) pointObject.SetActive(false);
        }

        internal static void PrepareRestore(SavedMover saved, int version, GridWorld candidate,
            out TraversalPolicy restoredPolicy, out PathResult restoredRoute)
        {
            if (saved == null || saved.hasCell && !candidate.Grid.Contains(saved.cell.Coordinate)
                || saved.hasGoal && (!saved.hasCell || !candidate.Grid.Contains(saved.goal.Coordinate)))
                throw new ArgumentException("Invalid saved mover.");
            if (version == 1) restoredPolicy = new TraversalPolicy();
            else if (version == 2 && saved.policy != null) restoredPolicy = saved.policy.CreatePolicy();
            else throw new ArgumentException("Missing or unsupported saved mover policy.");
            if (!CanBindPolicy(candidate, restoredPolicy, out var error)) throw new ArgumentException(error);
            // A new obstacle may already have invalidated a saved goal. Keep the logical cell
            // and report the normal blocked/unreachable result when the candidate is applied.
            restoredRoute = saved.hasGoal ? candidate.Navigation.FindPath(saved.cell.Coordinate, saved.goal.Coordinate, restoredPolicy) : null;
        }

        public void RestoreCheckpoint(SavedMover saved)
        {
            PrepareRestore(saved, saved?.policy == null ? 1 : 2, host.World, out var restoredPolicy, out var restoredRoute);
            RestoreCheckpoint(saved, restoredPolicy, restoredRoute);
        }

        internal void RestoreCheckpoint(SavedMover saved, TraversalPolicy restoredPolicy, PathResult restoredRoute)
        {
            EnsureDrawing();
            policy = restoredPolicy;
            route = null; stepIndex = 0; stepElapsed = stepDuration = 0; line.positionCount = 0;
            CurrentCell = saved.hasCell ? saved.cell.Coordinate : (CellCoord?)null;
            pointObject.SetActive(saved.hasCell && isActiveAndEnabled);
            Status = saved.hasCell ? "Ready" : "Place a mover first";
            if (!saved.hasCell) return;
            pointObject.transform.position = Point(CurrentCell.Value);
            if (saved.hasGoal) SetRoute(restoredRoute);
        }

        public bool PlaceMover(CellCoord cell) => PlaceMover(cell, policy);

        public bool PlaceMover(CellCoord cell, TraversalPolicy actorPolicy)
        {
            if (actorPolicy == null) throw new ArgumentNullException(nameof(actorPolicy));
            if (!CanBindPolicy(host.World, actorPolicy, out var error)) { Status = error; return false; }
            if (!host.World.Navigation.CanOccupy(cell, actorPolicy)) { Status = "Mover position blocked"; return false; }
            EnsureDrawing();
            policy = actorPolicy;
            route = null; CurrentCell = cell; stepIndex = 0; stepElapsed = stepDuration = 0;
            line.positionCount = 0; pointObject.SetActive(isActiveAndEnabled); pointObject.transform.position = Point(cell); Status = "Ready"; return true;
        }
        public PathResult MoveTo(CellCoord goal)
        {
            if (!CurrentCell.HasValue) throw new InvalidOperationException("Place the mover before requesting movement.");
            SetRoute(host.World.Navigation.FindPath(CurrentCell.Value, goal, policy));
            return route;
        }

        private static bool CanBindPolicy(GridWorld world, TraversalPolicy actorPolicy, out string error)
            => actorPolicy.CanBind(world.Environment, out error);

        private void SetRoute(PathResult path)
        {
            route = path;
            stepIndex = 0; stepElapsed = stepDuration = 0;
            Status = route.Status == PathStatus.Success ? (route.Steps.Count == 0 ? "Arrived" : $"Moving, cost {route.Cost}") : route.Status.ToString();
            RefreshMapping();
        }

        internal void RefreshMapping()
        {
            if (!CurrentCell.HasValue) return;
            pointObject.transform.position = Point(CurrentCell.Value);
            if (route == null) return;
            line.positionCount = route.Status == PathStatus.Success ? route.Steps.Count + 1 : 0;
            if (line.positionCount > 0)
            {
                line.SetPosition(0, Point(route.Steps.Count > 0 ? route.Steps[0].From : CurrentCell.Value));
                for (int i = 0; i < route.Steps.Count; i++) line.SetPosition(i + 1, Point(route.Steps[i].To));
            }
            if (IsMoving && stepDuration > 0)
            {
                var step = route.Steps[stepIndex];
                pointObject.transform.position = Vector3.Lerp(Point(CurrentCell.Value), Point(step.To),
                    (float)step.PositionFraction(stepElapsed / stepDuration)) + LedgeLift(step);
            }
        }
        //////////////////////////////
        // 내부 처리 영역
        //////////////////////////////
        private void LateUpdate()
        {
            bool visible=host!=null && host.HomePresentationVisible && host.World?.Exploration==null;
            if(pointRenderer!=null) pointRenderer.enabled=visible;
            if(line!=null) line.enabled=visible;
        }
        private void Update()
        {
            if (!IsMoving) return;
            double available = Time.unscaledDeltaTime * host.SimulationSpeed;
            while (available > 0 && IsMoving)
            {
                TraversalStep step = route.Steps[stepIndex];
                var navigation = host.World.Navigation;
                if (stepDuration == 0)
                {
                    if (!navigation.TryGetStepDuration(step, policy, out stepDuration)) { StopInvalidated(); return; }
                }
                else if (!navigation.IsStepCurrent(step, policy)) { StopInvalidated(); return; }
                if (step.Kind == TraversalKind.Walk && !step.IsLedge && !step.IsFall && host.World.Grid.GetBoundary(step.WalkBoundary).Kind == BoundaryKind.ClosedDoor)
                {
                    var openingRoute = route;
                    if (!host.World.TryChangeBoundary(step.WalkBoundary, host.World.Grid.GetBoundary(step.WalkBoundary).WithDoorOpen(true), out _, out _))
                    { StopInvalidated(); return; }
                    if (!ReferenceEquals(route, openingRoute)) return;
                    if (host.World.Grid.GetBoundary(step.WalkBoundary).Kind == BoundaryKind.ClosedDoor ||
                        !navigation.IsStepCurrent(step, policy)) { StopInvalidated(); return; }
                }
                double slice = Math.Min(available, stepDuration - stepElapsed); stepElapsed += slice; available -= slice;
                pointObject.transform.position = Vector3.Lerp(Point(step.From), Point(step.To),
                    (float)step.PositionFraction(stepElapsed / stepDuration)) + LedgeLift(step);
                if (stepElapsed >= stepDuration)
                {
                    CurrentCell = step.To; pointObject.transform.position = Point(step.To);
                    stepIndex++; stepElapsed = stepDuration = 0;
                    if (!IsMoving) Status = "Arrived";
                }
            }
        }
        private void StopInvalidated()
        {
            route = null; line.positionCount = 0; stepElapsed = stepDuration = 0;
            pointObject.transform.position = Point(CurrentCell.Value); Status = "Route invalidated";
        }
        private Vector3 Point(CellCoord cell) => host.Coordinates.GetCellCenterWorld(cell) - host.Coordinates.Normal * .08f;
        private Vector3 LedgeLift(TraversalStep step) => host.Coordinates.CellToWorld.MultiplyVector(
            new Vector3(0, (float)step.PositionLift(stepElapsed / stepDuration), 0));
        private void OnEnable()
        {
            if (routeObject != null) routeObject.SetActive(true);
            if (pointObject != null) pointObject.SetActive(CurrentCell.HasValue);
        }
        private void OnDisable()
        {
            if (routeObject != null) routeObject.SetActive(false);
            if (pointObject != null) pointObject.SetActive(false);
        }
        private void OnDestroy()
        {
            if (pointObject != null) Destroy(pointObject);
            if (routeObject != null) Destroy(routeObject);
            if (pointMesh != null) Destroy(pointMesh);
        }
    }
}
