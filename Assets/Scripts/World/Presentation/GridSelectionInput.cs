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
        private CellCoord? areaStart;
        private CellCoord areaEnd;
        internal Func<bool> UsesArea { get; set; }
        internal event Action<CellCoord,CellCoord> AreaSelected;
        internal Rect? AreaPreviewScreen
        {
            get
            {
                if (!areaStart.HasValue || grid==null || UsesArea?.Invoke()!=true) return null;
                int minX=Math.Min(areaStart.Value.X,areaEnd.X), minY=Math.Min(areaStart.Value.Y,areaEnd.Y);
                int maxX=Math.Max(areaStart.Value.X,areaEnd.X)+1, maxY=Math.Max(areaStart.Value.Y,areaEnd.Y)+1;
                var bounds=new Rect();
                for (int i=0;i<4;i++)
                {
                    var screen=inputCamera.WorldToScreenPoint(coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(i%2==0 ? minX : maxX,i<2 ? minY : maxY,0)));
                    if (i==0) bounds=new Rect(screen.x,screen.y,0,0);
                    else bounds=Rect.MinMaxRect(Mathf.Min(bounds.xMin,screen.x),Mathf.Min(bounds.yMin,screen.y),Mathf.Max(bounds.xMax,screen.x),Mathf.Max(bounds.yMax,screen.y));
                }
                return bounds;
            }
        }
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
            return TrySelect(ray.GetPoint(distance));
        }

        private bool TryAreaCell(Vector2 screen, out CellCoord cell)
        {
            cell=default;
            if (!inputCamera.pixelRect.Contains(screen)) return false;
            var ray=inputCamera.ScreenPointToRay(screen);
            var plane=new Plane(coordinates.Normal,coordinates.Origin);
            if (!plane.Raycast(ray,out float distance)) return false;
            cell=coordinates.WorldToCell(ray.GetPoint(distance));
            return grid.Contains(cell);
        }

        internal void Unbind() { areaStart=null; grid = null; coordinates = null; view = null; inputCamera = null; }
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
            if (areaStart.HasValue)
            {
                Vector2 pointer=point.ReadValue<Vector2>();
                bool blocked=EventSystem.current != null && EventSystem.current.IsPointerOverGameObject() || BlocksPointer?.Invoke(pointer)==true;
                if (right || UsesArea?.Invoke()!=true) areaStart=null;
                else if (press.WasReleasedThisFrame())
                {
                    var start=areaStart.Value;
                    areaStart=null;
                    if (!blocked && TryAreaCell(pointer, out var finish)) AreaSelected?.Invoke(start,finish);
                    return;
                }
                else
                {
                    if (!blocked && TryAreaCell(pointer,out var finish)) areaEnd=finish;
                    return;
                }
            }
            if (!press.WasPressedThisFrame() && !right) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            Vector2 screen = point.ReadValue<Vector2>();
            if (BlocksPointer?.Invoke(screen) == true) return;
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
                areaStart=areaEnd=areaCell;
                return;
            }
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
        private void OnApplicationFocus(bool focused) { if (!focused) areaStart=null; }
        private void OnDisable() { areaStart=null; point?.Disable(); press?.Disable(); context?.Disable(); }
        private void OnDestroy() { point?.Dispose(); press?.Dispose(); context?.Dispose(); Unbind(); }
    }
}
