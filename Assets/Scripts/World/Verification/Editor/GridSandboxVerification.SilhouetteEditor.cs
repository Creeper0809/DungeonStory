using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator VerifySilhouetteEditor()
        {
            const string folder = "Assets/Settings/World/_SilhouetteEditorProof";
            Assert.That(AssetDatabase.IsValidFolder(folder), Is.False);
            var source = AssetDatabase.LoadAssetAtPath<CharacterRenderRigSO>("Assets/Settings/World/SandboxContent/Equipment/Appearance/Rig 1b38408173ba4d641859e69fbf6c02ff.asset");
            Assert.That(source, Is.Not.Null); string before = EditorJsonUtility.ToJson(source);
            AssetDatabase.CreateFolder("Assets/Settings/World", "_SilhouetteEditorProof");
            HealthSilhouetteWindow window = null;
            try
            {
                var copy = Object.Instantiate(source); copy.name = "사람형 건강 실루엣";
                // Leave one organ unbound on the owned fixture to exercise drawing a new region.
                using (var data = new SerializedObject(copy))
                {
                    var entries = data.FindProperty("healthRegions");
                    for (int i = entries.arraySize - 1; i >= 0; i--)
                        if (entries.GetArrayElementAtIndex(i).FindPropertyRelative("slot").objectReferenceValue.name == "stomach") entries.DeleteArrayElementAtIndex(i);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                string path = folder + "/Human.asset"; AssetDatabase.CreateAsset(copy, path);
                window = ScriptableObject.CreateInstance<HealthSilhouetteWindow>();
                window.position = new Rect(0, 0, 1160, 860); window.Show();
                for (int i = 0; i < 12; i++) yield return null;
                window.SelectRig(copy);
                for (int i = 0; i < 12; i++) { RepaintContentWindow(window); yield return null; }
                var root = window.rootVisualElement; var canvas = root.Q<HealthSilhouetteCanvas>();
                void Click(string id)
                {
                    var button = root.Q<Button>(id); Assert.That(button, Is.Not.Null, id); Assert.That(button.enabledInHierarchy, Is.True, id);
                    using var evt = NavigationSubmitEvent.GetPooled(); evt.target = button; button.SendEvent(evt);
                }
                void Down(Vector2 point)
                {
                    using var evt = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = canvas.LocalToWorld(canvas.ToLocal(point)) });
                    evt.target = canvas; canvas.SendEvent(evt);
                }
                void Up(Vector2 point)
                {
                    using var evt = PointerUpEvent.GetPooled(new Event { type = EventType.MouseUp, button = 0, mousePosition = canvas.LocalToWorld(canvas.ToLocal(point)) });
                    evt.target = canvas; canvas.SendEvent(evt);
                }
                Vector2[] Read(int index)
                {
                    using var data = new SerializedObject(copy); var field = data.FindProperty("healthRegions").GetArrayElementAtIndex(index).FindPropertyRelative("outline");
                    var values = new Vector2[field.arraySize]; for (int i = 0; i < values.Length; i++) values[i] = field.GetArrayElementAtIndex(i).vector2Value; return values;
                }
                int Count() { using var data = new SerializedObject(copy); return data.FindProperty("healthRegions").arraySize; }
                var region = root.Q<DropdownField>("silhouette-region"); var tool = root.Q<DropdownField>("silhouette-tool");
                region.index = 1; // Head, from the actual asset ordering.
                var original = Read(0); var moved = original[0] + Vector2.right * 2;
                Undo.IncrementCurrentGroup(); Down(original[0]);
                using (var evt = PointerMoveEvent.GetPooled(new Event { type = EventType.MouseDrag, button = 0, mousePosition = canvas.LocalToWorld(canvas.ToLocal(moved)) }))
                { evt.target = canvas; canvas.SendEvent(evt); }
                Up(moved); Undo.FlushUndoRecordObjects();
                Assert.That(Read(0)[0], Is.EqualTo(moved), "Real pointer drag must edit the asset.");
                Click("silhouette-undo"); Assert.That(Read(0), Is.EqualTo(original));
                Undo.PerformRedo(); Assert.That(Read(0)[0], Is.EqualTo(moved));
                var changed = Read(0);
                tool.index = 1; Down((changed[0] + changed[1]) * .5f);
                Assert.That(Read(0).Length, Is.EqualTo(original.Length + 1));
                tool.index = 2; Down(Read(0)[1]);
                Assert.That(Read(0).Length, Is.EqualTo(original.Length));
                Click("silhouette-save"); Assert.That(EditorUtility.IsDirty(copy), Is.False);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                Assert.That(Read(0)[0], Is.EqualTo(moved));
                int previousCount = Count();
                Click("silhouette-add-region");
                var slot = root.Q<DropdownField>("silhouette-slot"); slot.index = slot.choices.FindIndex(s => s.EndsWith(". 위"));
                Assert.That(slot.index, Is.GreaterThanOrEqualTo(0));
                root.Q<Toggle>("silhouette-internal").value = true;
                Down(new Vector2(56, 103)); Down(new Vector2(74, 103)); Click("silhouette-apply");
                Assert.That(Count(), Is.EqualTo(previousCount), "Incomplete polygons must never change the asset.");
                Assert.That(root.Q<HelpBox>().text, Does.Contain("3개"));
                Down(new Vector2(76, 123)); Down(new Vector2(60, 130)); Click("silhouette-apply");
                Assert.That(Count(), Is.EqualTo(previousCount + 1));
                using (var data = new SerializedObject(copy))
                    Assert.That(data.FindProperty("healthRegions").GetArrayElementAtIndex(previousCount).FindPropertyRelative("slot").objectReferenceValue.name, Is.EqualTo("stomach"));
                Assert.That(root.Q<Label>("silhouette-mapping").text, Does.Contain("위"));
                Click("silhouette-save"); Assert.That(EditorUtility.IsDirty(copy), Is.False);
                // Crossing segments must be rejected while preserving both saved data and the draft.
                using (var data = new SerializedObject(copy))
                    Assert.That(data.FindProperty("healthRegions").GetArrayElementAtIndex(previousCount).FindPropertyRelative("internalOverlay").boolValue, Is.True);
                Undo.IncrementCurrentGroup(); root.Q<Toggle>("silhouette-internal").value = false; Undo.FlushUndoRecordObjects();
                Click("silhouette-undo"); Assert.That(root.Q<Toggle>("silhouette-internal").value, Is.True);
                var saved = Read(previousCount); Click("silhouette-redraw");
                Down(new Vector2(40, 100)); Down(new Vector2(80, 130)); Down(new Vector2(80, 100)); Down(new Vector2(40, 130));
                Click("silhouette-apply"); Assert.That(root.Q<HelpBox>().text, Does.Contain("교차"));
                Assert.That(Read(previousCount), Is.EqualTo(saved)); Click("silhouette-cancel");
                // Rebinding to another already mapped body part is rejected.
                slot.index = slot.choices.FindIndex(s => s.EndsWith(". 머리"));
                Assert.That(root.Q<HelpBox>().text, Does.Contain("이미"));
                Assert.That(Count(), Is.EqualTo(previousCount + 1));
                // Show the authored organ polygon and its body link in the real editor panel.
                region.index = 0; region.index = previousCount + 1;
                tool.index = 0;
                for (int i = 0; i < 12; i++) { RepaintContentWindow(window); yield return null; }
                CaptureContentWindow(window, "silhouette-editor.png");
                Undo.IncrementCurrentGroup(); Click("silhouette-remove-region"); Undo.FlushUndoRecordObjects();
                Assert.That(Count(), Is.EqualTo(previousCount)); Click("silhouette-undo");
                Assert.That(Count(), Is.EqualTo(previousCount + 1));
                Assert.That(EditorJsonUtility.ToJson(source), Is.EqualTo(before));
                File.WriteAllText(EvidencePath("silhouette-editor.txt"), "PASS actual Editor pointer drag, edge insertion, vertex deletion, Undo/Redo, asset save/import, organ region drawing and typed body-slot link, incomplete/crossing polygon rejection, duplicate slot rejection, region removal/Undo, source asset preserved. This report covers the Editor only.\n");
            }
            finally
            {
                if (window) window.Close();
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
            }
        }
    }
}
