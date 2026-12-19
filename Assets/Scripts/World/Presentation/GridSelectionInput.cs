using System;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public sealed class GridSelectionInput : MonoBehaviour
    {
        private WorldGrid grid;
        private GridCoordinates coordinates;
        private GridView view;
        private Camera inputCamera;
        private InputAction point, press, context;
        private CellCoord? areaStart, selectionStart;
        private Vector2 pressPoint;
        private bool draggingSelection, adding;
        internal Func<bool> UsesSelectionBox { get; set; }
        internal event Action<CellCoord,CellCoord,bool> BoxSelected;
        internal bool AddingSingle { get; private set; }

        internal bool CancelBox()
        {
            bool active = selectionStart.HasValue;
            selectionStart = null;
            draggingSelection = false;
            return active;
        }

        internal bool TryGetSelectionBox(out CellCoord start, out CellCoord end, out bool additive)
        {
            start = selectionStart.GetValueOrDefault();
            end = default;
            additive = adding;
            return selectionStart.HasValue && draggingSelection && press.IsPressed() && TryAreaEnd(out end);
        }
        internal Func<bool> UsesArea { get; set; }
        internal Func<bool> UsesSurface { get; set; }
        internal Vector3 AreaOffset => UsesSurface?.Invoke() == true ? view.SurfaceOffset : Vector3.zero;
        internal Func<bool> TryDismissOnRightClick { get; set; }
        internal Func<bool> TryDismissBeforeWorldClick { get; set; }
        internal Func<float, Vector2, bool> TryConsumeWheel { get; set; }
        internal event Action<CellCoord,CellCoord> AreaSelected;
        internal Vector2 PointerScreen => point.ReadValue<Vector2>();
        internal event Action<CellCoord> CellClicked;
        internal event Action<CellCoord,Vector2> CellRightClicked;
        internal Func<Vector2, bool> BlocksPointer { get; set; }
        internal Vector3? LastClickWorld { get; private set; }
        internal int PointerScreenHeight => inputCamera != null && inputCamera.targetTexture != null ? inputCamera.targetTexture.height : Screen.height;
        public CellCoord? SelectedCell => view != null ? view.SelectedCell : null;

        //////////////////////////////
        // 연결 API 영역
        //////////////////////////////
        internal void Bind(WorldGrid target, GridCoordinates mapping, GridView targetView, Camera camera)
        {
            if (target == null || mapping == null || targetView == null || camera == null)
                throw new ArgumentNullException();
            areaStart = null; CancelBox();
            grid = target;
            coordinates = mapping;
            view = targetView;
            inputCamera = camera;
        }

        //////////////////////////////
        // 입력 API 영역
        //////////////////////////////
        public bool TrySelect(Vector3 worldPoint)
        {
            if (grid == null) throw new InvalidOperationException("Selection input is not bound.");
            LastClickWorld=worldPoint;
            var cell = coordinates.WorldToCell(worldPoint);
            return TrySelectCell(cell);
        }

        internal bool TrySelectCell(CellCoord cell)
        {
            if (!grid.Contains(cell) || !view.CanInspect(cell)) { view.ShowSelection(null); return false; }
            view.ShowSelection(cell);
            return true;
        }

        private bool TrySelectScreenPoint(Vector2 screenPoint)
        {
            if (grid == null) throw new InvalidOperationException("Selection input is not bound.");
            if (!inputCamera.pixelRect.Contains(screenPoint)) { view.ShowSelection(null); return false; }
            var plane = new Plane(coordinates.Normal, coordinates.Origin);
            Ray ray = inputCamera.ScreenPointToRay(screenPoint);
            if (!plane.Raycast(ray, out float distance)) { view.ShowSelection(null); return false; }
            var hit = ray.GetPoint(distance);
            if (UsesSurface?.Invoke() == true && view.TryPickGround(hit, out var resource))
            {
                LastClickWorld = hit;
                return TrySelectCell(resource);
            }
            return TrySelect(hit);
        }

        internal bool TryGetOrderArea(bool allowHover, out CellCoord start, out CellCoord end, out bool hovering)
        {
            start = end = default;
            hovering = !areaStart.HasValue;
            if (grid == null || !isActiveAndEnabled || context.IsPressed() || context.WasPressedThisFrame() ||
                UsesArea?.Invoke() != true) return false;
            if (hovering)
            {
                if (!allowHover || press.IsPressed() || press.WasReleasedThisFrame() || !TryAreaEnd(out end)) return false;
                start = end;
                return true;
            }
            start = areaStart.Value;
            return press.IsPressed() && TryAreaEnd(out end);
        }

        private bool IsBlocked(Vector2 screen) =>
            EventSystem.current != null && EventSystem.current.IsPointerOverGameObject() || BlocksPointer?.Invoke(screen) == true;

        private bool TryAreaEnd(out CellCoord cell)
        {
            var screen = PointerScreen;
            cell = default;
            return !IsBlocked(screen) && TryAreaCell(screen, out cell);
        }

        internal bool TryGetPlacementCell(out CellCoord cell)
        {
            cell = default;
            return grid != null && isActiveAndEnabled && TryAreaEnd(out cell) && view.CanInspect(cell);
        }

        private bool TryAreaCell(Vector2 screen, out CellCoord cell)
        {
            cell=default;
            if (!inputCamera.pixelRect.Contains(screen)) return false;
            var ray=inputCamera.ScreenPointToRay(screen);
            var plane=new Plane(coordinates.Normal,coordinates.Origin);
            if (!plane.Raycast(ray,out float distance)) return false;
            cell=coordinates.WorldToCell(ray.GetPoint(distance) - AreaOffset);
            return grid.Contains(cell);
        }

        internal void Unbind() { areaStart=null; CancelBox(); grid = null; coordinates = null; view = null; inputCamera = null; }
        private void OnEnable()
        {
            point ??= new InputAction("Grid Point", InputActionType.Value, "<Pointer>/position");
            press ??= new InputAction("Grid Select", InputActionType.Button, "<Pointer>/press");
            context ??= new InputAction("Grid Context", InputActionType.Button, "<Mouse>/rightButton");
            context.Enable();
            point.Enable();
            press.Enable();
        }
        //////////////////////////////
        // 내부 처리 영역
        //////////////////////////////
        private void Update()
        {
            bool right=context?.WasPressedThisFrame()==true;
            if (grid == null) return;
            if (selectionStart.HasValue)
            {
                if (right || Keyboard.current?.escapeKey.wasPressedThisFrame == true)
                {
                    CancelBox();
                    TryDismissOnRightClick?.Invoke();
                    return;
                }
                if (UsesSelectionBox?.Invoke() != true) { CancelBox(); return; }
                var pointNow = PointerScreen;
                draggingSelection |= (pointNow - pressPoint).sqrMagnitude >= 25f;
                if (press.WasReleasedThisFrame()) FinishSelection(pointNow);
                else if (!press.IsPressed()) CancelBox();
                return;
            }
            if (areaStart.HasValue)
            {
                if (right || UsesArea?.Invoke()!=true) areaStart=null;
                else if (press.WasReleasedThisFrame())
                {
                    var start=areaStart.Value;
                    areaStart=null;
                    if (TryAreaEnd(out var finish)) AreaSelected?.Invoke(start,finish);
                    return;
                }
                else
                {
                    if (!press.IsPressed()) areaStart = null;
                    return;
                }
            }
            if (!press.WasPressedThisFrame() && !right) return;
            // Dismissing an open command does not require an inspectable map cell.
            if (right && TryDismissOnRightClick?.Invoke()==true) return;
            Vector2 screen = PointerScreen;
            if (IsBlocked(screen)) return;
            if (!right && TryDismissBeforeWorldClick?.Invoke() == true) return;
            if(right)
            {
                if(!inputCamera.pixelRect.Contains(screen))return;
                var plane=new Plane(coordinates.Normal,coordinates.Origin);
                var ray=inputCamera.ScreenPointToRay(screen);
                if(plane.Raycast(ray,out float distance))
                {var target=coordinates.WorldToCell(ray.GetPoint(distance));if(grid.Contains(target) && view.CanInspect(target))CellRightClicked?.Invoke(target,screen);}
                return;
            }
            if (UsesArea?.Invoke()==true)
            {
                if (!TryAreaCell(screen,out var areaCell)) return;
                if (press.IsPressed()) areaStart = areaCell;
                else if (press.WasReleasedThisFrame()) AreaSelected?.Invoke(areaCell, areaCell);
                return;
            }
            if (UsesSelectionBox?.Invoke() == true)
            {
                if (!TryAreaCell(screen, out var first)) return;
                selectionStart = first;
                pressPoint = screen;
                adding = Keyboard.current?.shiftKey.isPressed == true;
                draggingSelection = false;
                if (press.WasReleasedThisFrame()) FinishSelection(screen);
                return;
            }
            Click(screen);
        }

        private void FinishSelection(Vector2 screen)
        {
            var first = selectionStart.Value;
            bool box = draggingSelection;
            CancelBox();
            if (IsBlocked(screen)) return;
            if (box)
            {
                if (TryAreaCell(screen, out var last)) BoxSelected?.Invoke(first, last, adding);
                return;
            }
            AddingSingle = adding;
            try { Click(screen); }
            finally { AddingSingle = false; }
        }

        private void Click(Vector2 screen)
        {
            if (!TrySelectScreenPoint(screen)) return;
            if (CellClicked == null) return;
            var clickedGrid = grid;
            var cell = SelectedCell.Value;
            foreach (Action<CellCoord> observer in CellClicked.GetInvocationList())
            {
                if (!ReferenceEquals(grid, clickedGrid)) break;
                observer(cell);
            }
        }
        private void OnApplicationFocus(bool focused) { if (!focused) { areaStart=null; CancelBox(); } }
        private void OnDisable() { areaStart=null; CancelBox(); point?.Disable(); press?.Disable(); context?.Disable(); }
        private void OnDestroy() { point?.Dispose(); press?.Dispose(); context?.Dispose(); Unbind(); }
    }
}
