using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Owns camera movement and pixel-perfect integer zoom/snapping; the selection owner supplies the displayed target.
    internal sealed class GridCameraNavigation : IDisposable
    {
        internal const float PixelsPerUnit = 64f;
        private static readonly float[] ZoomScales = { 0.25f, 0.5f, 1f, 2f, 3f, 4f };

        private readonly Camera camera;
        private readonly GridSelectionInput selection;
        private readonly VisualElement root;
        private readonly InputAction move = new("Camera move", InputActionType.Value);
        private readonly InputAction point = new("Camera pointer", InputActionType.Value, "<Pointer>/position");
        private readonly InputAction drag = new("Camera drag", InputActionType.Button, "<Mouse>/middleButton");
        private readonly InputAction zoom = new("Camera zoom", InputActionType.Value, "<Mouse>/scroll/y");
        private bool following, dragging, initialized;
        private Vector2 previousPointer;
        private Vector3 logicalPosition;
        private Vector3 lastSnappedPosition;
        private float lastAppliedOrtho;
        private float scrollAccumulator;
        private int zoomIndex = 2; // Default 1x (64 px/cell)

        internal GridCameraNavigation(Camera camera, GridSelectionInput selection, VisualElement root)
        {
            this.camera = camera; this.selection = selection; this.root = root;
            move.AddCompositeBinding("2DVector").With("Up","<Keyboard>/w").With("Down","<Keyboard>/s")
                .With("Left","<Keyboard>/a").With("Right","<Keyboard>/d");
            move.AddCompositeBinding("2DVector").With("Up","<Keyboard>/upArrow").With("Down","<Keyboard>/downArrow")
                .With("Left","<Keyboard>/leftArrow").With("Right","<Keyboard>/rightArrow");
            move.Enable(); point.Enable(); drag.Enable(); zoom.Enable();
        }
        internal void Follow() => following = true;
        internal void StopFollowing() => following = false;

        internal static float ComputePixelPerfectOrthoSize(int pixelHeight, float scale)
        {
            return Mathf.Max(1, pixelHeight) / (2f * PixelsPerUnit * scale);
        }

        internal static Vector3 SnapWorldPositionToPixelGrid(Camera cam, Vector3 worldPos, float scale)
        {
            float step = 1f / (PixelsPerUnit * scale);
            Vector3 right = cam.transform.right;
            Vector3 up = cam.transform.up;
            Vector3 forward = cam.transform.forward;
            float rx = Vector3.Dot(worldPos, right);
            float ry = Vector3.Dot(worldPos, up);
            float rz = Vector3.Dot(worldPos, forward);
            float halfX = (cam.pixelWidth & 1) != 0 ? 0.5f * step : 0f;
            float halfY = (cam.pixelHeight & 1) != 0 ? 0.5f * step : 0f;
            float sx = Mathf.Round((rx - halfX) / step) * step + halfX;
            float sy = Mathf.Round((ry - halfY) / step) * step + halfY;
            return right * sx + up * sy + forward * rz;
        }

        private static int FindNearestZoomIndex(int pixelHeight, float currentOrtho)
        {
            float currentScale = Mathf.Max(1, pixelHeight) / (2f * PixelsPerUnit * Mathf.Max(0.01f, currentOrtho));
            int best = 2;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < ZoomScales.Length; i++)
            {
                float diff = Mathf.Abs(Mathf.Log(currentScale) - Mathf.Log(ZoomScales[i]));
                if (diff < bestDiff) { bestDiff = diff; best = i; }
            }
            return best;
        }

        private void SyncExternalCameraChanges()
        {
            int pixelH = Mathf.Max(1, camera.pixelHeight);
            if (!initialized)
            {
                zoomIndex = FindNearestZoomIndex(pixelH, camera.orthographicSize);
                logicalPosition = camera.transform.position;
                initialized = true;
                return;
            }
            if (Mathf.Abs(camera.orthographicSize - lastAppliedOrtho) > 0.002f)
                zoomIndex = FindNearestZoomIndex(pixelH, camera.orthographicSize);
            if ((camera.transform.position - lastSnappedPosition).sqrMagnitude > 1e-6f)
                logicalPosition = camera.transform.position;
        }

        private void ApplyPixelPerfectTransform()
        {
            float scale = ZoomScales[zoomIndex];
            lastAppliedOrtho = ComputePixelPerfectOrthoSize(camera.pixelHeight, scale);
            camera.orthographicSize = lastAppliedOrtho;
            lastSnappedPosition = SnapWorldPositionToPixelGrid(camera, logicalPosition, scale);
            camera.transform.position = lastSnappedPosition;
        }

        private void Pan(Vector2 worldDelta)
        {
            if (worldDelta == Vector2.zero) return;
            following = false;
            logicalPosition += camera.transform.right * worldDelta.x + camera.transform.up * worldDelta.y;
        }

        internal void Update(Vector3? target, bool active)
        {
            if (!active) { following = dragging = false; return; }
            SyncExternalCameraChanges();
            var pointer = point.ReadValue<Vector2>();
            bool blocked = selection.BlocksPointer?.Invoke(pointer) == true;
            bool textFocus = root.panel?.focusController.focusedElement is TextElement and not Button;
            var direction = textFocus ? Vector2.zero : move.ReadValue<Vector2>();
            Pan(direction * (camera.orthographicSize * 1.5f * Time.unscaledDeltaTime));
            if (drag.WasPressedThisFrame()) dragging = !blocked && camera.pixelRect.Contains(pointer);
            if (!drag.IsPressed()) dragging = false;
            if (dragging && !drag.WasPressedThisFrame())
                Pan((previousPointer - pointer) * (2f * camera.orthographicSize / Mathf.Max(1, camera.pixelHeight)));
            previousPointer = pointer;
            float scroll = zoom.ReadValue<float>();
            if (!blocked && camera.pixelRect.Contains(pointer) && scroll != 0f &&
                selection.TryConsumeWheel?.Invoke(scroll, pointer) != true)
            {
                following = false;
                float units = InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.KeepPlatformSpecificInputRange ? scroll / 120f : scroll;
                scrollAccumulator += units;
                int stepDelta = 0;
                if (scrollAccumulator >= 0.5f) { stepDelta = 1; scrollAccumulator = 0f; }
                else if (scrollAccumulator <= -0.5f) { stepDelta = -1; scrollAccumulator = 0f; }

                int nextIndex = Mathf.Clamp(zoomIndex + stepDelta, 0, ZoomScales.Length - 1);
                if (nextIndex != zoomIndex)
                {
                    var screen = new Vector3(pointer.x, pointer.y, camera.nearClipPlane);
                    camera.transform.position = logicalPosition;
                    var anchor = camera.ScreenToWorldPoint(screen);
                    zoomIndex = nextIndex;
                    camera.orthographicSize = ComputePixelPerfectOrthoSize(camera.pixelHeight, ZoomScales[zoomIndex]);
                    logicalPosition += anchor - camera.ScreenToWorldPoint(screen);
                }
            }
            if (!target.HasValue) following = false;
            if (following)
            {
                var delta = target.Value - logicalPosition;
                logicalPosition += camera.transform.right * Vector3.Dot(delta, camera.transform.right) +
                    camera.transform.up * Vector3.Dot(delta, camera.transform.up);
            }
            ApplyPixelPerfectTransform();
        }
        public void Dispose() { move.Dispose(); point.Dispose(); drag.Dispose(); zoom.Dispose(); }
    }
}
