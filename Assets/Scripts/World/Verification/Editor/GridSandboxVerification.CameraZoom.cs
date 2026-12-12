using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureCameraZoom(VisualElement root, Action<string> capture)
        {
            var camera = host.WorldCamera;
            var background = InputSystem.settings.backgroundBehavior;
            var editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse = InputSystem.AddDevice<Mouse>("CameraZoomQA");
            Assert.That(mouse.enabled,Is.True,"Synthetic mouse must be enabled before supplying wheel input.");
            var pointer = camera.pixelRect.center + Vector2.right * (camera.pixelWidth * .18f);
            var anchorScreen = new Vector3(pointer.x,pointer.y,camera.nearClipPlane);
            var originalAnchor = camera.ScreenToWorldPoint(anchorScreen);
            float pendingScroll = 0;
            bool overUi = false;
            float unit = InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.KeepPlatformSpecificInputRange ? 120 : 1;
            Action pushMouse = () =>
            {
                if (InputState.currentUpdateType != InputUpdateType.Dynamic) return;
                InputSystem.QueueStateEvent(mouse,new MouseState { position=pointer, scroll=new Vector2(0,pendingScroll) });
            };
            InputSystem.onBeforeUpdate += pushMouse;
            var enabledActions = InputSystem.ListEnabledActions();
            var zoomAction = enabledActions.Single(a=>a.name=="Camera zoom");
            var pointAction = enabledActions.Single(a=>a.name=="Camera pointer");
            var blocks = (Func<Vector2,bool>)typeof(DungeonStory.World.Presentation.GridSelectionInput)
                .GetProperty("BlocksPointer",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(host.Selection);
            using var inputTrace = new StreamWriter(EvidencePath("zoom-input.tsv"));
            inputTrace.WriteLine("type\tmouseScroll\tactionScroll\tpointer\tblocked\tviewport\tsize");
            Action observeMouse = () =>
            {
                if (InputState.currentUpdateType != InputUpdateType.Dynamic) return;
                float scroll = zoomAction.ReadValue<float>();
                if (scroll==0 && mouse.scroll.ReadValue().y==0) return;
                pendingScroll = 0;
                var actual = pointAction.ReadValue<Vector2>();
                inputTrace.WriteLine($"{InputState.currentUpdateType}\t{mouse.scroll.ReadValue().y:R}\t{scroll:R}\t{actual}\t{blocks(actual)}\t{camera.pixelRect.Contains(actual)}\t{camera.orthographicSize:R}");
                inputTrace.Flush();
            };
            InputSystem.onAfterUpdate += observeMouse;
            string folder = EvidencePath("zoom-frames"); Directory.CreateDirectory(folder);
            var times = new List<double>();
            float initial = camera.orthographicSize;
            var checks = new List<string>();
            using var trace = new StreamWriter(EvidencePath("zoom-trace.tsv"));
            trace.WriteLine("frame\tsize\tpointerX\tpointerY\toverUi");
            try
            {
                for (int frame=0; frame<180; frame++)
                {
                    double started = Time.realtimeSinceStartupAsDouble;
                    if (frame==15 || frame==20 || frame==25) pendingScroll=unit;
                    if (frame==45 || frame==50 || frame==55) pendingScroll=-unit;
                    if (frame==75)
                    {
                        var ui = root.Q("facility-controls").worldBound.center;
                        float scale = camera.targetTexture.width / root.panel.visualTree.worldBound.width;
                        pointer = new Vector2(ui.x*scale,camera.targetTexture.height-ui.y*scale);
                        Assert.That(root.Q("facility-controls").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                        overUi = true;
                    }
                    if (frame==80) pendingScroll=unit*3;
                    if (frame==105) { pointer=camera.pixelRect.center; overUi=false; }
                    if (frame==110) pendingScroll=unit*30;
                    if (frame==130) pendingScroll=-unit*100;
                    if (frame==150) pendingScroll=unit;
                    yield return null;
                    if (frame==35)
                    {
                        Assert.That(camera.orthographicSize,Is.EqualTo(initial*Mathf.Pow(.9f,3)).Within(.001f),"Three up wheel ticks must zoom in once each.");
                        Assert.That(Vector3.Distance(originalAnchor,camera.ScreenToWorldPoint(anchorScreen)),Is.LessThan(.001f),"World position under the cursor stays fixed while zooming.");
                        checks.Add("PASS actual wheel up three ticks zooms in once per tick and preserves cursor anchor");
                        capture(EvidencePath("zoom-in.png"));
                    }
                    if (frame==65 || frame==95)
                    {
                        Assert.That(camera.orthographicSize,Is.EqualTo(initial).Within(.001f));
                        checks.Add(frame==65 ? "PASS wheel down reverses zoom" : "PASS wheel over inspection UI does not zoom camera");
                        capture(EvidencePath(frame==65 ? "zoom-out.png" : "zoom-ui.png"));
                    }
                    if (frame==120) { Assert.That(camera.orthographicSize,Is.EqualTo(1)); checks.Add("PASS minimum zoom clamp"); }
                    if (frame==140) { Assert.That(camera.orthographicSize,Is.EqualTo(100)); checks.Add("PASS maximum zoom clamp"); }
                    if (frame==160) { Assert.That(camera.orthographicSize,Is.EqualTo(90).Within(.001f)); checks.Add("PASS can zoom back in from maximum"); }
                    trace.WriteLine($"{frame}\t{camera.orthographicSize:R}\t{pointer.x:R}\t{pointer.y:R}\t{overUi}");
                    if (frame<105) capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                    times.Add(Time.realtimeSinceStartupAsDouble);
                    while (Time.realtimeSinceStartupAsDouble-started<.05)
                    { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                }
                File.WriteAllLines(EvidencePath("zoom-checks.txt"),checks);
            }
            finally
            {
                InputSystem.onBeforeUpdate -= pushMouse;
                InputSystem.onAfterUpdate -= observeMouse;
                InputSystem.RemoveDevice(mouse);
                InputSystem.settings.backgroundBehavior=background;
                InputSystem.settings.editorInputBehaviorInPlayMode=editorInput;
                camera.orthographicSize=initial;
                File.WriteAllLines(Path.Combine(folder,"timestamps.txt"),times.Select(t=>t.ToString("R",CultureInfo.InvariantCulture)));
            }
        }
    }
}
