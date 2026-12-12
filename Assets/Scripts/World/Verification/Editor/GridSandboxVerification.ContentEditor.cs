using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.World.Content;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator VerifyContentEditor()
        {
            const string folder = "Assets/Settings/World/_ContentEditorProof";
            Assert.That(AssetDatabase.IsValidFolder(folder), Is.False, "Do not overwrite any preexisting assets.");
            AssetDatabase.CreateFolder("Assets/Settings/World", "_ContentEditorProof");
            WorldContentWindow window = null;
            try
            {
                var library = new WorldContentLibrary();
                var clock = System.Diagnostics.Stopwatch.StartNew(); library.Refresh(); clock.Stop();
                File.WriteAllText(EvidencePath("content-editor-load.txt"), $"World assets={library.Entries.Count}; first indexed load={clock.Elapsed.TotalMilliseconds:F2}ms\n");
                var original = library.Entries.First(e => e.Asset is WorldItemSO && !string.IsNullOrEmpty(e.Key) && e.Label != e.Asset.name);
                string originalJson = EditorJsonUtility.ToJson(original.Asset);
                var copy = WorldContentLibrary.Create(original.Type, folder + "/Copied item.asset", original.Asset);
                string copyId = ((WorldItemSO)copy).Id;
                Assert.That(((WorldItemSO)copy).Id, Is.Not.EqualTo(((WorldItemSO)original.Asset).Id));
                Assert.That(WorldContentLibrary.References(copy).Select(r => r.Value), Is.EqualTo(WorldContentLibrary.References(original.Asset).Select(r => r.Value)));
                var recipe = AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>("Assets/Settings/World/SandboxContent/SmeltingRecipe.asset");
                Assert.That(recipe, Is.Not.Null);
                string recipeBefore = EditorJsonUtility.ToJson(recipe);
                var draft = WorldContentLibrary.Create(typeof(FacilityRecipeSO), folder + "/Recipe.asset", recipe);
                const string input = "inputs.Array.data[0].item";
                var prior = WorldContentLibrary.References(draft).Single(r => r.Path == input).Value;
                Undo.IncrementCurrentGroup();
                WorldContentLibrary.Assign(draft, input, copy);
                Undo.FlushUndoRecordObjects();
                Assert.That(WorldContentLibrary.References(draft).Single(r => r.Path == input).Value, Is.SameAs(copy));
                Undo.PerformUndo();
                Assert.That(WorldContentLibrary.References(draft).Single(r => r.Path == input).Value, Is.SameAs(prior));
                Assert.Throws<ArgumentException>(() => WorldContentLibrary.Assign(draft, input, recipe));
                Assert.That(WorldContentLibrary.References(draft).Single(r => r.Path == input).Value, Is.SameAs(prior));
                Assert.Throws<ArgumentException>(() => WorldContentLibrary.Create(original.Type, folder + "/Copied item.asset"));
                Assert.That(AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "/Copied item.asset"), Is.SameAs(copy));
                var body = AssetDatabase.LoadAssetAtPath<BodyPlanSO>("Assets/Settings/World/SandboxContent/Human body.asset");
                var bodyCopy = WorldContentLibrary.Create(typeof(BodyPlanSO), folder + "/Body.asset", body);
                Assert.That(WorldContentLibrary.References(bodyCopy).Any(r => r.Path == "slots.Array.data[0]" && r.Type == typeof(BodySlotSO)), Is.True);
                var surgery = WorldContentLibrary.Create(typeof(SurgerySO), folder + "/Surgery.asset");
                var effect = WorldContentLibrary.Create(typeof(ContraceptionEffectSO), folder + "/Effect.asset");
                Assert.That(WorldContentLibrary.CreatableTypes(typeof(SurgeryEffectSO)), Does.Contain(typeof(ContraceptionEffectSO)));
                WorldContentLibrary.Assign(surgery, "effect", effect); AssetDatabase.SaveAssetIfDirty(surgery);
                AssetDatabase.ImportAsset(folder + "/Surgery.asset", ImportAssetOptions.ForceUpdate);
                Assert.That(WorldContentLibrary.References(surgery).Single(r => r.Path == "effect").Value, Is.SameAs(effect));
                library.Refresh();
                Assert.That(library.Users(effect).Select(e => e.Asset), Does.Contain(surgery));
                Assert.That(library.Validate(copy), Is.Empty);
                using (var serialized = new SerializedObject(copy))
                {
                    serialized.FindProperty("id").stringValue = ((WorldItemSO)original.Asset).Id;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                Assert.That(library.Validate(copy).Any(e => e.Contains("같은 ID")), Is.True);
                using (var serialized = new SerializedObject(copy))
                {
                    serialized.FindProperty("id").stringValue = copyId; serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.SaveAssetIfDirty(copy);
                Assert.That(EditorJsonUtility.ToJson(original.Asset), Is.EqualTo(originalJson));
                Assert.That(EditorJsonUtility.ToJson(recipe), Is.EqualTo(recipeBefore));

                window = ScriptableObject.CreateInstance<WorldContentWindow>();
                window.titleContent = new GUIContent("월드 콘텐츠");
                window.position = new Rect(0, 0, 1280, 960); window.Show();
                for (int i = 0; i < 20; i++) yield return null;
                var root = window.rootVisualElement;
                WorldContentLibrary.Assign(draft, input, copy); AssetDatabase.SaveAssetIfDirty(draft);
                window.Show(draft);
                var inputField = root.Q("content-links").Query<ObjectField>().ToList().Single(f => f.label == input);
                Assert.That(inputField.value, Is.SameAs(copy));
                var editFoldout = inputField.parent.Q<Foldout>();
                editFoldout.value = true;
                // Hidden Editor windows do not receive native repaint events. Run the real
                // panel update so deferred SerializedObject bindings exist before input.
                for (double until = Time.realtimeSinceStartupAsDouble + .4; Time.realtimeSinceStartupAsDouble < until;)
                { RepaintContentWindow(window); yield return null; }
                var nameField = editFoldout.Query<TextField>().ToList().First(f => f.bindingPath == "displayName");
                Assert.That(nameField.panel, Is.Not.Null);
                Assert.That(nameField.enabledInHierarchy, Is.True);
                Assert.That(nameField.value, Is.EqualTo(((WorldItemSO)copy).DisplayName));
                nameField.value = "편집기 저장 검증";
                for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;)
                { RepaintContentWindow(window); yield return null; }
                Assert.That(((WorldItemSO)copy).DisplayName, Is.EqualTo("편집기 저장 검증"));
                var saveButton = root.Q<Button>("content-save");
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = saveButton; saveButton.SendEvent(submit); }
                Assert.That(EditorUtility.IsDirty(copy), Is.False, "Save must include changes made in the linked inline inspector.");
                var search = root.Q<ToolbarSearchField>("content-search"); Assert.That(search, Is.Not.Null);
                search.value = "SmeltingRecipe";
                var list = root.Q<ListView>("content-list");
                Assert.That(list.itemsSource.Count, Is.GreaterThan(0));
                list.SetSelection(0);
                for (int i = 0; i < 12; i++) yield return null;
                Assert.That(root.Q<InspectorElement>(), Is.Not.Null);
                Assert.That(root.Q("content-links").Query<ObjectField>().ToList().Count, Is.GreaterThan(2));
                var inline = root.Q("content-links").Query<Foldout>().ToList().First(f => f.text == "여기서 편집");
                inline.value = true;
                for (int i = 0; i < 12; i++) yield return null;
                Assert.That(inline.Q<InspectorElement>(), Is.Not.Null);
                search.value = ""; root.Q<DropdownField>("content-type").value = "FacilityRecipeSO";
                for (int i = 0; i < list.itemsSource.Count; i++)
                    if (((WorldContentLibrary.Entry)list.itemsSource[i]).Asset == recipe) { list.SetSelectionWithoutNotify(new[] { i }); break; }
                for (int i = 0; i < 8; i++) yield return null;
                CaptureContentWindow(window, "content-editor.png");

                // Real catalog invariant audit + negative boundary tests + HTML QA export + audit panel captures
                var demoCatalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
                Assert.That(demoCatalog, Is.Not.Null, "DemoCatalog.asset must exist.");
                var demoReport = window.RunCatalogAudit(demoCatalog, showPanel: true);
                Assert.That(demoReport, Is.Not.Null);
                Assert.That(demoReport.Passed, Is.True, demoReport.BuildTextSummary());
                Assert.That(demoReport.ItemCount, Is.GreaterThan(0));
                Assert.That(demoReport.FacilityCount, Is.GreaterThan(0));
                Assert.That(demoReport.RecipeCount, Is.GreaterThan(0));
                Assert.That(demoReport.Proofs.Count, Is.EqualTo(6));
                Assert.That(root.Q("content-audit-panel").style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q("content-audit-proofs").Query(className: "audit-proof-card").ToList().Count, Is.EqualTo(6));
                File.WriteAllText(EvidencePath("content-editor-audit.txt"), demoReport.BuildTextSummary());
                for (int i = 0; i < 8; i++) { RepaintContentWindow(window); yield return null; }
                CaptureContentWindow(window, "content-editor-audit.png");

                string htmlQaPath = WorldContentInvariantAuditor.ExportHtmlQaReport(demoCatalog, EvidencePath("demo-catalog-qa.html"));
                Assert.That(File.Exists(htmlQaPath), Is.True, "Exported HTML QA report must exist.");
                string htmlContent = File.ReadAllText(htmlQaPath);
                Assert.That(htmlContent, Does.Contain("DungeonStory Unity SO 무결성 QA"));
                Assert.That(htmlContent, Does.Contain("\"recipes\""));
                Assert.That(htmlContent, Does.Contain("\"items\""));

                // Synthetic negative proof: mass-duplicating recipe + research cycle + deadlock must be caught
                var heavyItem = (WorldItemSO)WorldContentLibrary.Create(typeof(WorldItemSO), folder + "/AuditItem.asset");
                using (var so = new SerializedObject(heavyItem))
                {
                    so.FindProperty("displayName").stringValue = "검증용 철괴";
                    so.FindProperty("unitMassGrams").intValue = 1000;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                var brokenRecipe = (FacilityRecipeSO)WorldContentLibrary.Create(typeof(FacilityRecipeSO), folder + "/BrokenMassRecipe.asset");
                using (var so = new SerializedObject(brokenRecipe))
                {
                    var ins = so.FindProperty("inputs"); ins.arraySize = 1;
                    ins.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = heavyItem;
                    ins.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                    var outs = so.FindProperty("outputs"); outs.arraySize = 1;
                    outs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = heavyItem;
                    outs.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 5;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                var singleIssues = WorldContentInvariantAuditor.AuditSingleAsset(brokenRecipe);
                Assert.That(singleIssues.Any(i => i.ProofId == "mass" && i.Asset == brokenRecipe && i.Message.Contains("+4000g")), Is.True,
                    "Single-asset save audit must catch mass-copying recipes.");

                var brokenFac = (FacilityBlueprintSO)WorldContentLibrary.Create(typeof(FacilityBlueprintSO), folder + "/BrokenFac.asset");
                using (var so = new SerializedObject(brokenFac))
                {
                    so.FindProperty("displayName").stringValue = "검증용 복제 공방";
                    var mats = so.FindProperty("materials"); mats.arraySize = 1;
                    mats.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = heavyItem;
                    mats.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 2;
                    var feats = so.FindProperty("features"); feats.arraySize = 1;
                    feats.GetArrayElementAtIndex(0).objectReferenceValue = brokenRecipe;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                var resA = (ResearchProjectSO)WorldContentLibrary.Create(typeof(ResearchProjectSO), folder + "/CycleResA.asset");
                var resB = (ResearchProjectSO)WorldContentLibrary.Create(typeof(ResearchProjectSO), folder + "/CycleResB.asset");
                using (var so = new SerializedObject(resA))
                {
                    so.FindProperty("label").stringValue = "순환 연구 A";
                    var pre = so.FindProperty("prerequisites"); pre.arraySize = 1; pre.GetArrayElementAtIndex(0).objectReferenceValue = resB;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var so = new SerializedObject(resB))
                {
                    so.FindProperty("label").stringValue = "순환 연구 B";
                    var pre = so.FindProperty("prerequisites"); pre.arraySize = 1; pre.GetArrayElementAtIndex(0).objectReferenceValue = resA;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                var brokenResCat = (ResearchCatalogSO)WorldContentLibrary.Create(typeof(ResearchCatalogSO), folder + "/BrokenResCat.asset");
                using (var so = new SerializedObject(brokenResCat))
                {
                    var ps = so.FindProperty("projects"); ps.arraySize = 2;
                    ps.GetArrayElementAtIndex(0).objectReferenceValue = resA;
                    ps.GetArrayElementAtIndex(1).objectReferenceValue = resB;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                var brokenCatalog = (WorldContentCatalogSO)WorldContentLibrary.Create(typeof(WorldContentCatalogSO), folder + "/BrokenCatalog.asset");
                using (var so = new SerializedObject(brokenCatalog))
                {
                    var itemsProp = so.FindProperty("items"); itemsProp.arraySize = 1; itemsProp.GetArrayElementAtIndex(0).objectReferenceValue = heavyItem;
                    var facsProp = so.FindProperty("facilities"); facsProp.arraySize = 1; facsProp.GetArrayElementAtIndex(0).objectReferenceValue = brokenFac;
                    so.FindProperty("research").objectReferenceValue = brokenResCat;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                var brokenReport = window.RunCatalogAudit(brokenCatalog, showPanel: true);
                Assert.That(brokenReport.Passed, Is.False);
                Assert.That(brokenReport.Proofs.Single(p => p.Id == "dag_refs").Passed, Is.False, "Cycle must fail DAG proof.");
                Assert.That(brokenReport.Proofs.Single(p => p.Id == "mass").Passed, Is.False, "Mass duplication must fail mass proof.");
                Assert.That(brokenReport.Proofs.Single(p => p.Id == "arbitrage").Passed, Is.False, "Self-multiplying recipe must fail arbitrage cycle proof.");
                for (int i = 0; i < 8; i++) { RepaintContentWindow(window); yield return null; }
                CaptureContentWindow(window, "content-editor-audit-fail.png");

                // Also confirm acyclic deadlock detection (unobtainable construction material)
                using (var so = new SerializedObject(brokenCatalog))
                {
                    so.FindProperty("research").objectReferenceValue = null;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                var deadlockReport = WorldContentInvariantAuditor.Audit(brokenCatalog);
                Assert.That(deadlockReport.Proofs.Single(p => p.Id == "dag_refs").Passed, Is.True);
                Assert.That(deadlockReport.Proofs.Single(p => p.Id == "deadlock").Passed, Is.False, "Facility requiring unobtainable item must fail deadlock proof.");
                window.CloseAuditPanel();

                Assert.That(EditorJsonUtility.ToJson(original.Asset), Is.EqualTo(originalJson));
                Assert.That(EditorJsonUtility.ToJson(recipe), Is.EqualTo(recipeBefore));
                File.WriteAllText(EvidencePath("content-editor.txt"), "PASS actual Editor asset library/search/type filter, recipe selection, native inline field edit and Save button, draft creation, unique identity on copy, shared references, array/abstract typed references, wrong-type/overwrite rejection, Undo, asset save/import, reverse references, duplicate-ID candidates, unchanged source assets, 6-proof SO invariant auditor (DAG/deadlock/mass/arbitrage/orphans/quests), single-asset save audit, live audit UI panel and real-catalog HTML QA export. No catalog auto-registration or runtime API changes.\n");
            }
            finally
            {
                if (window) window.Close();
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True, "Owned proof assets must be removed.");
            }
        }

        private static void CaptureContentWindow(EditorWindow window, string file)
        {
            var panel = window.rootVisualElement.panel; Assert.That(panel, Is.Not.Null);
            var type = panel.GetType(); const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            RepaintContentWindow(window);
            float scale = (float)type.GetProperty("scaledPixelsPerPoint", flags).GetValue(panel);
            var size = panel.visualTree.layout.size;
            // Editor UI colours are already in display space. Do not encode sRGB twice.
            var target = new RenderTexture(Mathf.CeilToInt(size.x * scale), Mathf.CeilToInt(size.y * scale), 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear); target.Create();
            var previous = RenderTexture.active; var camera = Camera.current; GL.PushMatrix();
            try
            {
                Camera.SetupCurrent(null); RenderTexture.active = target;
                GL.Viewport(new Rect(0, 0, target.width, target.height)); GL.Clear(true, true, new Color(.18f, .18f, .18f));
                type.GetMethod("Render", flags, null, Type.EmptyTypes, null).Invoke(panel, null);
                WriteDemoTexture(target, file);
            }
            finally { GL.PopMatrix(); Camera.SetupCurrent(camera); RenderTexture.active = previous; target.Release(); Object.DestroyImmediate(target); }
        }

        private static void RepaintContentWindow(EditorWindow window)
        {
            var panel = window.rootVisualElement.panel;
            // Native Editor normally runs this independently from repaint. The isolated
            // driver must also process deferred serialized bindings and scheduled UI work.
            panel.GetType().GetMethod("TickSchedulingUpdaters", BindingFlags.Instance | BindingFlags.Public).Invoke(panel, null);
            panel.GetType().GetMethod("Repaint", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(Event) }, null)
                .Invoke(panel, new object[] { new Event { type = EventType.Repaint } });
        }
    }
}
