using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    internal sealed class HealthSilhouetteWindow : EditorWindow
    {
        [SerializeField] private CharacterRenderRigSO rig;
        [SerializeField] private int regionIndex = -1;
        private readonly List<BodySlotSO> slots = new();
        private readonly List<BodySlotSO> regions = new();
        private readonly List<Vector2[]> shapes = new();
        private ObjectField rigField;
        private DropdownField regionField, slotField, toolField;
        private Toggle internalOverlay;
        private HealthSilhouetteCanvas canvas;
        private HelpBox error;
        private Label mapping;
        private Button apply, cancel, remove;
        private Vector2 canvasSize;
        private Vector2[] outline;
        private bool drawing, adding;

        [MenuItem("DungeonStory/건강 실루엣 편집기")]
        private static void OpenMenu() => Open(Selection.activeObject as CharacterRenderRigSO);

        internal static void Open(CharacterRenderRigSO asset)
        { var window = GetWindow<HealthSilhouetteWindow>(); window.SelectRig(asset); }

        private void OnEnable() { titleContent = new GUIContent("건강 실루엣"); minSize = new Vector2(740, 600); Undo.undoRedoPerformed += Reload; }
        private void OnDisable() => Undo.undoRedoPerformed -= Reload;

        public void CreateGUI()
        {
            var root = rootVisualElement; root.Clear();
            root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>("Assets/Scripts/World/Editor/HealthSilhouetteWindow.uss"));
            var toolbar = new VisualElement { name = "silhouette-toolbar" }; root.Add(toolbar);
            rigField = new ObjectField("리그") { name = "silhouette-rig", objectType = typeof(CharacterRenderRigSO), allowSceneObjects = false };
            rigField.RegisterValueChangedCallback(evt =>
            {
                if (drawing) { Tell("그리는 윤곽을 적용하거나 취소해 주세요."); rigField.SetValueWithoutNotify(rig); return; }
                SelectRig(evt.newValue as CharacterRenderRigSO);
            }); toolbar.Add(rigField);
            toolbar.Add(new Button(Save) { name = "silhouette-save", text = "저장" });
            toolbar.Add(new Button(() => Undo.PerformUndo()) { name = "silhouette-undo", text = "되돌리기" });
            toolbar.Add(new Button(() => Undo.PerformRedo()) { text = "다시 실행" });
            var main = new VisualElement { name = "silhouette-main" }; root.Add(main);
            var side = new ScrollView { name = "silhouette-sidebar" }; main.Add(side);
            side.Add(new Label("건강 실루엣") { name = "silhouette-title" });
            regionField = new DropdownField("영역") { name = "silhouette-region" }; side.Add(regionField);
            regionField.RegisterValueChangedCallback(_ =>
            {
                if (drawing) { Tell("그리는 윤곽을 적용하거나 취소해 주세요."); regionField.SetValueWithoutNotify(regionField.choices[regionIndex + 1]); return; }
                regionIndex = regionField.index - 1; Reload();
            });
            slotField = new DropdownField("신체 부위") { name = "silhouette-slot" }; side.Add(slotField);
            slotField.RegisterValueChangedCallback(_ => Rebind());
            internalOverlay = new Toggle("내부 장기 · 이상 시 표시") { name = "silhouette-internal" }; side.Add(internalOverlay);
            internalOverlay.RegisterValueChangedCallback(_ => SetInternalOverlay());
            toolField = new DropdownField("도구", new List<string> { "점 이동", "점 추가", "점 삭제" }, 0) { name = "silhouette-tool" }; side.Add(toolField);
            toolField.RegisterValueChangedCallback(_ => canvas.Tool = (HealthSilhouetteCanvas.EditTool)toolField.index);
            var snap = new Toggle("격자에 맞추기") { value = true }; side.Add(snap);
            snap.RegisterValueChangedCallback(evt => canvas.Snap = evt.newValue);
            side.Add(new Label("점을 드래그해 이동합니다. 점 추가는 선을, 점 삭제는 점을 누르세요.") { name = "silhouette-help" });
            side.Add(new Button(() => BeginDrawing(false)) { name = "silhouette-redraw", text = "윤곽 다시 그리기" });
            side.Add(new Button(() => BeginDrawing(true)) { name = "silhouette-add-region", text = "부위 영역 추가" });
            remove = new Button(RemoveRegion) { name = "silhouette-remove-region", text = "부위 영역 삭제" }; side.Add(remove);
            apply = new Button(() => Commit(canvas.Points)) { name = "silhouette-apply", text = "윤곽 적용" }; side.Add(apply);
            cancel = new Button(() => { drawing = adding = false; Reload(); }) { name = "silhouette-cancel", text = "그리기 취소" }; side.Add(cancel);
            mapping = new Label { name = "silhouette-mapping" }; side.Add(mapping);
            canvas = new HealthSilhouetteCanvas(Commit); main.Add(canvas);
            error = new HelpBox { name = "silhouette-error" }; root.Add(error);
            SelectRig(rig);
        }

        internal void SelectRig(CharacterRenderRigSO value)
        { rig = value; regionIndex = -1; drawing = adding = false; if (canvas != null) Reload(); }

        private void Reload()
        {
            if (canvas == null) return;
            drawing = adding = false; Tell(null); slots.Clear(); regions.Clear(); shapes.Clear();
            rigField.SetValueWithoutNotify(rig);
            rootVisualElement.Q("silhouette-main").SetEnabled(rig);
            if (!rig) { canvas.Load(new Vector2(128, 256), Array.Empty<Vector2>(), shapes, Array.Empty<Vector2>()); return; }
            using var data = new SerializedObject(rig);
            canvasSize = data.FindProperty("healthCanvas").vector2Value;
            if (!float.IsFinite(canvasSize.x) || !float.IsFinite(canvasSize.y) || canvasSize.x <= 0 || canvasSize.y <= 0)
            { Tell("리그의 Health Canvas는 양수여야 합니다."); rootVisualElement.Q("silhouette-main").SetEnabled(false); return; }
            var body = data.FindProperty("bodyPlan").objectReferenceValue;
            if (body)
            {
                using var bodyData = new SerializedObject(body); var list = bodyData.FindProperty("slots");
                for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue is BodySlotSO slot) slots.Add(slot);
            }
            outline = ReadPoints(data.FindProperty("healthOutline"));
            var entries = data.FindProperty("healthRegions");
            for (int i = 0; i < entries.arraySize; i++)
            { var entry = entries.GetArrayElementAtIndex(i); regions.Add(entry.FindPropertyRelative("slot").objectReferenceValue as BodySlotSO); shapes.Add(ReadPoints(entry.FindPropertyRelative("outline"))); }
            regionIndex = Mathf.Clamp(regionIndex, -1, regions.Count - 1);
            regionField.choices = new[] { "전체 외곽" }.Concat(regions.Select((s, i) => $"{i + 1}. {Label(s)}")).ToList();
            regionField.SetValueWithoutNotify(regionField.choices[regionIndex + 1]);
            slotField.choices = slots.Select((s, i) => $"{i + 1}. {Label(s)}").ToList();
            int selected = regionIndex >= 0 ? slots.IndexOf(regions[regionIndex]) : -1;
            slotField.SetValueWithoutNotify(selected >= 0 ? slotField.choices[selected] : "");
            internalOverlay.SetValueWithoutNotify(regionIndex >= 0 && entries.GetArrayElementAtIndex(regionIndex).FindPropertyRelative("internalOverlay").boolValue);
            canvas.Load(canvasSize, outline, shapes, regionIndex < 0 ? outline : shapes[regionIndex]);
            canvas.Tool = (HealthSilhouetteCanvas.EditTool)toolField.index;
            UpdateControls(); UpdateMapping();
        }

        private void UpdateControls()
        {
            apply.style.display = cancel.style.display = drawing ? DisplayStyle.Flex : DisplayStyle.None;
            toolField.SetEnabled(!drawing); regionField.SetEnabled(!drawing);
            slotField.SetEnabled(adding || (regionIndex >= 0 && !drawing));
            internalOverlay.SetEnabled(adding || (regionIndex >= 0 && !drawing));
            remove.SetEnabled(regionIndex >= 0 && !drawing);
            rootVisualElement.Q<Button>("silhouette-redraw").SetEnabled(!drawing);
            rootVisualElement.Q<Button>("silhouette-add-region").SetEnabled(!drawing && slots.Any(s => !regions.Contains(s)));
        }

        private void BeginDrawing(bool newRegion)
        {
            if (!rig || drawing) return;
            if (newRegion)
            {
                int free = slots.FindIndex(s => !regions.Contains(s)); if (free < 0) return;
                slotField.SetValueWithoutNotify(slotField.choices[free]);
                internalOverlay.SetValueWithoutNotify(false);
            }
            adding = newRegion; drawing = true;
            canvas.Load(canvasSize, outline, shapes, Array.Empty<Vector2>()); canvas.Tool = HealthSilhouetteCanvas.EditTool.Draw;
            Tell("순서대로 점을 찍은 뒤 ‘윤곽 적용’을 누르세요.", false); UpdateControls();
        }

        private void Commit(Vector2[] points)
        {
            string invalid = Validate(points, canvasSize);
            if (invalid != null) { if (!drawing) Reload(); Tell(invalid); return; }
            int slot = slotField.index;
            if (adding && (slot < 0 || slot >= slots.Count || regions.Contains(slots[slot]))) { Tell("아직 연결되지 않은 신체 부위를 선택해 주세요."); return; }
            using var data = new SerializedObject(rig);
            Undo.RecordObject(rig, "건강 실루엣 윤곽 편집");
            SerializedProperty target;
            if (adding)
            {
                var entries = data.FindProperty("healthRegions"); regionIndex = entries.arraySize; entries.arraySize++;
                var entry = entries.GetArrayElementAtIndex(regionIndex); entry.FindPropertyRelative("slot").objectReferenceValue = slots[slot];
                entry.FindPropertyRelative("internalOverlay").boolValue = internalOverlay.value;
                target = entry.FindPropertyRelative("outline");
            }
            else target = regionIndex < 0 ? data.FindProperty("healthOutline") : data.FindProperty("healthRegions").GetArrayElementAtIndex(regionIndex).FindPropertyRelative("outline");
            WritePoints(target, points); data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(rig); Reload();
        }

        private void Rebind()
        {
            if (adding || regionIndex < 0 || slotField.index < 0) return;
            var slot = slots[slotField.index];
            if (regions.Where((s, i) => i != regionIndex).Contains(slot)) { Reload(); Tell("이미 다른 영역에 연결된 부위입니다."); return; }
            using var data = new SerializedObject(rig); Undo.RecordObject(rig, "건강 실루엣 부위 연결");
            data.FindProperty("healthRegions").GetArrayElementAtIndex(regionIndex).FindPropertyRelative("slot").objectReferenceValue = slot;
            data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(rig); Reload();
        }

        private void SetInternalOverlay()
        {
            if (adding || regionIndex < 0 || drawing) return;
            using var data = new SerializedObject(rig); Undo.RecordObject(rig, "건강 실루엣 표시층 변경");
            data.FindProperty("healthRegions").GetArrayElementAtIndex(regionIndex).FindPropertyRelative("internalOverlay").boolValue = internalOverlay.value;
            data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(rig); Reload();
        }

        private void RemoveRegion()
        {
            if (!rig || regionIndex < 0 || drawing) return;
            using var data = new SerializedObject(rig); Undo.RecordObject(rig, "건강 실루엣 영역 삭제");
            data.FindProperty("healthRegions").DeleteArrayElementAtIndex(regionIndex);
            data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(rig); regionIndex = -1; Reload();
        }

        private void Save()
        {
            if (!rig) return;
            if (drawing) { Tell("그리는 윤곽을 적용하거나 취소해 주세요."); return; }
            string invalid = Validate(outline, canvasSize);
            if (invalid == null && regions.Count == 0) invalid = "부위 영역이 필요합니다.";
            var used = new HashSet<BodySlotSO>();
            for (int i = 0; invalid == null && i < regions.Count; i++)
                invalid = !slots.Contains(regions[i]) || !used.Add(regions[i]) ? "누락되거나 중복된 신체 연결입니다." : Validate(shapes[i], canvasSize);
            if (invalid != null) { Tell(invalid); return; }
            AssetDatabase.SaveAssetIfDirty(rig); Tell(null);
        }

        private void UpdateMapping()
        {
            if (regionIndex < 0) { mapping.text = "전체 외곽은 테두리입니다. 색칠할 영역은 신체 부위에 연결합니다."; return; }
            var represented = new List<string>();
            foreach (var slot in slots)
            {
                var current = slot; var visited = new HashSet<BodySlotSO>();
                while (current && visited.Add(current))
                {
                    int mapped = regions.IndexOf(current);
                    if (mapped >= 0) { if (mapped == regionIndex) represented.Add(Label(slot)); break; }
                    using var data = new SerializedObject(current); current = data.FindProperty("parent").objectReferenceValue as BodySlotSO;
                }
            }
            mapping.text = "이 영역에 표시\n" + string.Join(" · ", represented);
        }

        private void Tell(string text, bool failure = true)
        { error.text = text ?? ""; error.messageType = failure ? HelpBoxMessageType.Error : HelpBoxMessageType.Info; error.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex; }
        private static string Label(BodySlotSO slot)
        { if (!slot) return "미연결"; using var data = new SerializedObject(slot); string label = data.FindProperty("displayName").stringValue; return string.IsNullOrEmpty(label) ? slot.name : label; }
        private static Vector2[] ReadPoints(SerializedProperty array)
        { var points = new Vector2[array.arraySize]; for (int i = 0; i < points.Length; i++) points[i] = array.GetArrayElementAtIndex(i).vector2Value; return points; }
        private static void WritePoints(SerializedProperty array, Vector2[] points)
        { array.arraySize = points.Length; for (int i = 0; i < points.Length; i++) array.GetArrayElementAtIndex(i).vector2Value = points[i]; }

        private static string Validate(Vector2[] points, Vector2 size)
        {
            if (points.Length < 3) return "윤곽에는 점이 3개 이상 필요합니다.";
            double area = 0;
            for (int i = 0; i < points.Length; i++)
            {
                var a = points[i]; var b = points[(i + 1) % points.Length];
                if (!float.IsFinite(a.x) || !float.IsFinite(a.y) || a.x < 0 || a.y < 0 || a.x > size.x || a.y > size.y) return "점은 캔버스 안에 있어야 합니다.";
                if ((a - b).sqrMagnitude < .001f) return "겹친 점을 제거해 주세요.";
                area += a.x * b.y - b.x * a.y;
                for (int j = i + 2; j < points.Length; j++)
                {
                    if (i == 0 && j == points.Length - 1) continue;
                    var c = points[j]; var d = points[(j + 1) % points.Length];
                    float Cross(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;
                    float ab = Cross(b - a, c - a), ac = Cross(b - a, d - a), cd = Cross(d - c, a - c), ce = Cross(d - c, b - c);
                    if (ab * ac < 0 && cd * ce < 0) return "윤곽의 선이 서로 교차합니다.";
                }
            }
            return Math.Abs(area) < .01 ? "면적이 있는 윤곽을 그려 주세요." : null;
        }
    }

    [CustomEditor(typeof(CharacterRenderRigSO))]
    internal sealed class CharacterRenderRigInspector : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            root.Add(new Button(() => HealthSilhouetteWindow.Open((CharacterRenderRigSO)target)) { text = "건강 실루엣 편집" });
            InspectorElement.FillDefaultInspector(root, serializedObject, this); return root;
        }
    }
}
