using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Owns camera movement only; the selection owner supplies the displayed target.
    internal sealed class GridCameraNavigation : IDisposable
    {
        private readonly Camera camera;
        private readonly GridSelectionInput selection;
        private readonly VisualElement root;
        private readonly InputAction move = new("Camera move", InputActionType.Value);
        private readonly InputAction point = new("Camera pointer", InputActionType.Value, "<Pointer>/position");
        private readonly InputAction drag = new("Camera drag", InputActionType.Button, "<Mouse>/middleButton");
        private readonly InputAction zoom = new("Camera zoom", InputActionType.Value, "<Mouse>/scroll/y");
        private bool following, dragging;
        private Vector2 previousPointer;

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
        private void Pan(Vector2 worldDelta)
        {
            if (worldDelta == Vector2.zero) return;
            following = false;
            camera.transform.position += camera.transform.right * worldDelta.x + camera.transform.up * worldDelta.y;
        }
        internal void Update(Vector3? target, bool active)
        {
            if (!active) { following = dragging = false; return; }
            var pointer = point.ReadValue<Vector2>();
            bool blocked = selection.BlocksPointer?.Invoke(pointer) == true;
            bool textFocus = root.panel?.focusController.focusedElement is TextElement;
            var direction = textFocus ? Vector2.zero : move.ReadValue<Vector2>();
            Pan(direction * (camera.orthographicSize * 1.5f * Time.unscaledDeltaTime));
            if (drag.WasPressedThisFrame()) dragging = !blocked && camera.pixelRect.Contains(pointer);
            if (!drag.IsPressed()) dragging = false;
            if (dragging && !drag.WasPressedThisFrame())
                Pan((previousPointer - pointer) * (2 * camera.orthographicSize / Mathf.Max(1,camera.pixelHeight)));
            previousPointer = pointer;
            float scroll = zoom.ReadValue<float>();
            if (!blocked && camera.pixelRect.Contains(pointer) && scroll != 0)
            {
                following = false;
                float units = InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.KeepPlatformSpecificInputRange ? scroll / 120f : scroll;
                var screen = new Vector3(pointer.x,pointer.y,camera.nearClipPlane);
                var anchor = camera.ScreenToWorldPoint(screen);
                camera.orthographicSize = Mathf.Clamp(camera.orthographicSize * Mathf.Pow(.9f,units),1,100);
                camera.transform.position += anchor - camera.ScreenToWorldPoint(screen);
            }
            if (!target.HasValue) following = false;
            if (!following) return;
            var delta = target.Value - camera.transform.position;
            camera.transform.position += camera.transform.right * Vector3.Dot(delta,camera.transform.right) +
                camera.transform.up * Vector3.Dot(delta,camera.transform.up);
        }
        public void Dispose() { move.Dispose(); point.Dispose(); drag.Dispose(); zoom.Dispose(); }
    }
}
